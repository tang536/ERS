using System.Security.Claims;
using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using ERental.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERental.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = Policies.AnyAuthenticated)]
public class VehicleController(VehicleService svc, AuthService auth) : ControllerBase
{
    private readonly VehicleService _svc = svc;
    private readonly AuthService _auth = auth;

    [HttpGet]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> QueryVehicleInfo(string? status, string? keyword, string? brand, string? sortBy = null, bool sortDesc = true, int page = 0, int pageSize = 0)
    {
        if (pageSize > 0)
        {
            var (items, total) = await _svc.GetPaged(status, keyword, brand, sortBy, sortDesc, page, pageSize);
            var (p, size, _, _) = Paging.Normalize(page, pageSize);
            return Ok(new ApiResponse<PagedResult<VehicleDto>>
            {
                Data = new PagedResult<VehicleDto>(items, total, p, size)
            });
        }
        return Ok(new ApiResponse<List<VehicleDto>>
        {
            Data = await _svc.GetAll(status, keyword)
        });
    }

    [HttpGet("stats")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> GetVehicleStats(string? keyword, string? brand) => Ok(new ApiResponse<Dictionary<string, int>> { Data = await _svc.GetStatusCountsAsync(keyword, brand) });

    [HttpGet("{id:int}")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> QueryVehicleInfoById(int id)
    {
        try
        {
            var vehicle = await _svc.GetById(id);
            return Ok(new ApiResponse<VehicleDto> { Data = vehicle });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("qr")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> GetVehicleByQrCode([FromQuery] string? code)
    {
        try { return Ok(new ApiResponse<VehicleQrDetailDto> { Data = await _svc.GetByQrCode(code) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("{id:int}/orders")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> GetVehicleOrderHistory(int id)
    {
        try { return Ok(new ApiResponse<List<VehicleOrderBriefDto>> { Data = await _svc.GetOrderHistory(id) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("{id:int}/archive")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> GetVehicleArchive(int id)
    {
        try { return Ok(new ApiResponse<VehicleArchiveDto> { Data = await _svc.GetArchiveAsync(id) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("popular")]
    [Authorize(Policy = Policies.AdminOrReceptionOrCustomer)]
    public async Task<IActionResult> GetPopularVehicles(int days = 30, int limit = 6) => Ok(new ApiResponse<List<PopularVehicleDto>> { Data = await _svc.GetPopular(days, limit) });

    [HttpGet("catalog")]
    [Authorize(Policy = Policies.AdminOrReceptionOrCustomer)]
    public async Task<IActionResult> BrowseVehicleCatalog([FromQuery] string? keyword) => Ok(new ApiResponse<List<PopularVehicleDto>> { Data = await _svc.GetCatalog(keyword) });

    [HttpPost("{id:int}/image")]
    [Authorize(Policy = Policies.AdminOnly)]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> UploadCarImage(int id, IFormFile? file)
    {
        try
        {
            var url = await _svc.SetImage(id, file);
            return Ok(new ApiResponse<object> { Data = new { url }, Message = "车辆图片已上传" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("{id:int}/image-url")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> SetCarImageUrl(int id, [FromBody] SetVehicleImageUrlDto dto)
    {
        try
        {
            await _svc.SetImageUrl(id, dto.Url);
            return Ok(new ApiResponse<object> { Message = string.IsNullOrWhiteSpace(dto.Url) ? "车辆图片已清除" : "车辆图片已更新" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpDelete("{id:int}/image")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> DeleteCarImage(int id)
    {
        try
        {
            await _svc.SetImage(id, null);
            return Ok(new ApiResponse<object> { Message = "车辆图片已清除" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> AddCarInfo([FromBody] VehicleSaveDto dto)
    {
        try
        {
            var created = await _svc.Create(dto);
            return Ok(new ApiResponse<VehicleDto> { Data = created });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("batch")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> BatchAddCar([FromBody] List<VehicleSaveDto> vehicles)
    {
        try
        {
            var data = await _svc.CreateBatch(vehicles);
            return Ok(new ApiResponse<BatchVehicleResultDto>
            {
                Data = data,
                Message = data.SuccessCount == data.Total ? $"成功新增 {data.SuccessCount} 辆" : $"成功 {data.SuccessCount} / 共 {data.Total} 辆"
            });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("batch")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> BatchEditCar([FromBody] BatchVehicleUpdateDto dto, [FromHeader(Name = "X-Op-Password")] string? opPassword)
    {
        try
        {
            var uid = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
            if (dto.ApplyStatus)
                await _auth.VerifyStaffPassword(uid, opPassword);
            var data = await _svc.UpdateBatch(dto, uid);
            return Ok(new ApiResponse<BatchVehicleResultDto>
            {
                Data = data,
                Message = data.SuccessCount == data.Total ? $"成功更新 {data.SuccessCount} 辆" : $"成功 {data.SuccessCount} / 共 {data.Total} 辆"
            });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> EditCarInfo(int id, [FromBody] VehicleSaveDto dto, [FromHeader(Name = "X-Op-Password")] string? opPassword)
    {
        try
        {
            var uid = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
            var current = await _svc.GetById(id);
            if (!string.Equals(current.VehicleStatus, dto.VehicleStatus, StringComparison.Ordinal)) await _auth.VerifyStaffPassword(uid, opPassword);
            await _svc.Update(id, dto, uid);
            return Ok(new ApiResponse<object> { Message = "更新成功" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> DeleteCarInfo(int id)
    {
        try { await _svc.Delete(id); return Ok(new ApiResponse<object> { Message = "删除成功" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("{id:int}/status")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> UpdateCarStatus(int id, [FromBody] ChangeVehicleStatusDto dto)
    {
        try
        {
            var uid = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
            await _auth.VerifyStaffPassword(uid, dto.Password);
            await _svc.UpdateStatus(id, dto.Status, uid);
            return Ok(new ApiResponse<object> { Message = "状态更新成功" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }
}
