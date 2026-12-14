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
[Authorize(Policy = Policies.AnyAuthenticated)]
public class CouponController(CouponService svc) : ControllerBase
{
    private readonly CouponService _svc = svc;
    private int CurrentUserId => int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    [HttpGet]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> GetCoupons() => Ok(new ApiResponse<List<CouponDto>> { Data = await _svc.GetAllAsync() });

    [HttpPost]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> CreateCoupon([FromBody] CouponInput input)
    {
        try { return Ok(new ApiResponse<CouponDto> { Data = await _svc.CreateAsync(input), Message = "优惠券已创建" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("image")]
    [Authorize(Policy = Policies.AdminOnly)]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> UploadImage(IFormFile file)
    {
        try
        {
            var url = await _svc.SaveImageAsync(file);
            return Ok(new ApiResponse<object> { Data = new { url }, Message = "图片已上传" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex))
        {
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false });
        }
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> UpdateCoupon(int id, [FromBody] CouponInput input)
    {
        try { return Ok(new ApiResponse<CouponDto> { Data = await _svc.UpdateAsync(id, input), Message = "优惠券已更新" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("{id:int}/status")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> SetCouponStatus(int id, [FromBody] ChangeStatusDto dto)
    {
        try { await _svc.SetStatusAsync(id, dto.Status); return Ok(new ApiResponse<object> { Message = "状态已更新" }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("grant")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> GrantCoupon([FromBody] GrantCouponInput input)
    {
        try
        {
            var count = await _svc.GrantAsync(input);
            return Ok(new ApiResponse<object> { Data = new { count }, Message = $"已发放 {count} 张优惠券" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("mine")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> MyCoupons() => Ok(new ApiResponse<List<MyCouponDto>> { Data = await _svc.MineAsync(CurrentUserId) });

    [HttpGet("customer/{customerId:int}")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> CustomerCoupons(int customerId) =>
        Ok(new ApiResponse<List<MyCouponDto>> { Data = await _svc.MineAsync(customerId) });

    [HttpPost("redeem")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> Redeem([FromBody] CouponRedeemInput input)
    {
        try
        {
            var coupon = await _svc.RedeemAsync(CurrentUserId, input.Code);
            return Ok(new ApiResponse<MyCouponDto> { Data = coupon, Message = $"已领取「{coupon.Name}」" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("{id:int}/qr")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> CreateQrToken(int id)
    {
        try
        {
            var token = await _svc.CreateQrTokenAsync(CurrentUserId, id);
            return Ok(new ApiResponse<CouponQrTokenDto> { Data = token });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("verify")]
    [Authorize(Policy = Policies.ReceptionOnly)]
    public async Task<IActionResult> Verify([FromQuery] string code)
    {
        try { return Ok(new ApiResponse<CouponVerifyDto> { Data = await _svc.VerifyByCodeAsync(code) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("consume")]
    [Authorize(Policy = Policies.ReceptionOnly)]
    public async Task<IActionResult> Consume([FromBody] CouponRedeemInput input)
    {
        try
        {
            var info = await _svc.ConsumeByCodeAsync(input.Code);
            return Ok(new ApiResponse<CouponVerifyDto> { Data = info, Message = $"券「{info.Name}」已核销" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }
}
