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
public class SettlementController(SettlementService svc) : ControllerBase
{
    private readonly SettlementService _svc = svc;

    private int CurrentUserId => int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    [HttpGet("mine")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> GetMySettlements()
    {
        try { return Ok(new ApiResponse<List<MySettleDto>> { Data = await _svc.GetMineAsync(CurrentUserId) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("{settleId:int}/pay-online")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> PaySettlementOnline(int settleId, [FromBody] string? channel)
    {
        try { return Ok(new ApiResponse<CreatePayResultDto> { Data = await _svc.PayOnlineAsync(settleId, CurrentUserId, channel) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet]
    [Authorize(Policy = Policies.SettleRead)]
    public async Task<IActionResult> QuerySettleRecords(DateTime? from, DateTime? to, string? keyword, int page = 1, int pageSize = 20)
        => Ok(new ApiResponse<object> { Data = await _svc.GetPaged(from, to, page, pageSize, keyword) });

    [HttpGet("handover/{orderId:int}")]
    [Authorize(Policy = Policies.SettleRead)]
    public async Task<IActionResult> GetHandovers(int orderId)
        => Ok(new ApiResponse<object> { Data = await _svc.ListHandovers(orderId) });

    [HttpPost("handover")]
    [Authorize(Policy = Policies.ReceptionOnly)]
    public async Task<IActionResult> SaveHandover([FromBody] SaveHandoverDto dto)
    {
        try { return Ok(new ApiResponse<object> { Data = await _svc.SaveHandover(dto, CurrentUserId), Message = "验车记录已保存" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("handover/upload")]
    [Authorize(Policy = Policies.ReceptionOnly)]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> UploadHandoverPhoto(IFormFile? file, int orderId = 0, string? phase = null)
    {
        try { return Ok(new ApiResponse<object> { Data = new { url = await _svc.SaveHandoverPhoto(file, orderId, phase) }, Message = "照片上传成功" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("preview/{orderId:int}")]
    [Authorize(Policy = Policies.ReceptionOnly)]
    public async Task<IActionResult> CalcSettleAmount(int orderId)
    {
        try { return Ok(new ApiResponse<SettlePreviewDto> { Data = await _svc.Preview(orderId) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("settle")]
    [Authorize(Policy = Policies.ReceptionOnly)]
    public async Task<IActionResult> ConfirmSettle([FromBody] SettleOrderDto dto)
    {
        try
        {
            var opId = int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
            var result = await _svc.Settle(dto, opId);
            return Ok(new ApiResponse<SettleResultDto> { Data = result.Record, Message = result.Message });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }
}
