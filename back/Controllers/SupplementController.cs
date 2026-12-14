using System.Security.Claims;
using ERental.Authorization;
using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERental.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SupplementController(SupplementService svc) : ControllerBase
{
    private readonly SupplementService _svc = svc;

    private int CurrentUserId => int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    [HttpGet("mine")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> GetMySupplementBills()
    {
        try { return Ok(new ApiResponse<object> { Data = await _svc.GetMineAsync(CurrentUserId) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("{payId:int}/pay")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> PaySupplement(int payId, [FromBody] string? payTypeRaw)
    {
        try
        {
            var data = await _svc.PayAsync(payId, CurrentUserId, payTypeRaw);
            return Ok(new ApiResponse<CreatePayResultDto> { Data = data });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("{payId:int}/status")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> GetSupplementPayStatus(int payId)
    {
        try { return Ok(new ApiResponse<object> { Data = await _svc.GetStatusAsync(payId, CurrentUserId) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("bills")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> ListSupplementBills([FromQuery] bool outstanding = true)
    {
        try { return Ok(new ApiResponse<object> { Data = await _svc.GetBillsAsync(outstanding) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("settle/{settleId:int}/collect")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> CollectSupplement(int settleId, [FromBody] SupplementCollectDto dto)
    {
        try
        {
            var r = await _svc.CollectAsync(settleId, dto.Channel);
            return Ok(new ApiResponse<SupplementCollectResultDto> { Data = r, Message = r.Message });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("settle/{settleId:int}/status")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> GetCollectStatus(int settleId)
    {
        try { return Ok(new ApiResponse<SupplementBillDto> { Data = await _svc.GetStatusBySettleAsync(settleId) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("settle/{settleId:int}/remind")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> RemindSupplement(int settleId)
    {
        try
        {
            var amount = await _svc.RemindAsync(settleId);
            return Ok(new ApiResponse<object> { Message = $"已提醒顾客补缴 ¥{amount:0.00}，顾客端消息中心会立刻出现未读提醒" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }
}
