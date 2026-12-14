using System.Security.Claims;
using ERental.DTOs;
using ERental.Services;
using ERental.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ApiResponse = ERental.Models.ApiResponse<object>;
using CreateReq = ERental.DTOs.CreateMaintenanceRequest;
using CompleteReq = ERental.DTOs.CompleteMaintenanceRequest;
using UpdateReq = ERental.DTOs.UpdateMaintenanceRequest;

namespace ERental.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = Policies.AdminOrReception)]
public class MaintenanceController(MaintenanceService svc) : ControllerBase
{
    private readonly MaintenanceService _svc = svc;

    [HttpGet]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> QueryMaintenanceOrders(string? status) => Ok(new ApiResponse { Data = await _svc.GetAll(status) });

    [HttpPost]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> CreateMaintainOrder([FromBody] CreateReq req)
    {
        try
        {
            var dto = await _svc.Create(req, CurrentOperatorId());
            return Ok(new ApiResponse { Data = dto, Message = "工单创建成功" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("upload")]
    [Authorize(Policy = Policies.AdminOrReception)]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> UploadMaintainImage(IFormFile? file)
    {
        try
        {
            var url = await _svc.SaveImage(file);
            return Ok(new ApiResponse { Data = new { url }, Message = "照片上传成功" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("{id:int}/complete")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> CompleteMaintenance(int id, [FromBody] CompleteReq req)
    {
        try { await _svc.Complete(id, req.Fee); return Ok(new ApiResponse { Message = "工单已完成" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> UpdateMaintainOrder(int id, [FromBody] UpdateReq req)
    {
        try { await _svc.Update(id, req); return Ok(new ApiResponse { Message = "工单已更新" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("{id:int}/withdraw")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> WithdrawMaintenance(int id)
    {
        try { await _svc.Withdraw(id); return Ok(new ApiResponse { Message = "工单已撤回，车辆已释放" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("scraps")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> QueryScrapRecords() => Ok(new ApiResponse { Data = await _svc.GetScraps() });

    [HttpPost("scrap")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> ScrapCar([FromBody] ScrapRequest req)
    {
        try
        {
            await _svc.ScrapVehicle(req.VehicleId, req.Reason, CurrentOperatorId() ?? 0);
            return Ok(new ApiResponse { Message = "车辆已报废" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    private int? CurrentOperatorId() => int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
}
