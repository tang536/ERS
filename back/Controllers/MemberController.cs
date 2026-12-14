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
public class MemberController(MemberService svc, AlipayService alipay, PayConfigService payConfig) : ControllerBase
{
    private readonly MemberService _svc = svc;
    private readonly AlipayService _alipay = alipay;
    private readonly PayConfigService _payConfig = payConfig;

    private int CurrentUserId => int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    private string? ClientOrigin =>
        PayConfigService.ResolveClientOrigin(Request.Headers["X-Client-Origin"].ToString(), Request.Headers.Referer.ToString());

    [HttpGet("center")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> GetMemberCenter()
    {
        try { return Ok(new ApiResponse<MemberCenterDto> { Data = await _svc.GetCenter(CurrentUserId) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("pay/create")]
    [Authorize(Policy = Policies.CustomerOnly)]
    public async Task<IActionResult> CreateMemberPay([FromBody] MemberBuyRequest dto)
    {
        try
        {
            var (tradeNo, price) = await _svc.CreatePurchase(CurrentUserId, dto.MemberLevel, dto.PayType);
            var payType = string.IsNullOrWhiteSpace(dto.PayType) ? "支付宝" : dto.PayType.Trim();
            var rt = await _payConfig.ResolveAsync();
            var realAlipay = rt is { IsReal: true, CredentialsComplete: true };

            string payUrl;
            if (payType == "支付宝")
            {
                var returnUrl = await _payConfig.BuildReturnUrlAsync(ClientOrigin, "pay-result");
                var notifyUrl = await _payConfig.BuildNotifyUrlAsync("api/payment/alipay/notify");
                payUrl = await _alipay.CreatePagePayAsync(tradeNo, $"会员购买 {dto.MemberLevel}", price, returnUrl, notifyUrl);
            }
            else
            {
                payUrl = _alipay.BuildMockUrl(tradeNo, price, "会员购买 " + dto.MemberLevel, payType);
            }

            return Ok(new ApiResponse<CreatePayResultDto>
            {
                Data = new CreatePayResultDto
                {
                    OrderNo = tradeNo,
                    PayType = payType,
                    Amount = price,
                    PayUrl = payUrl,
                    RealPay = payType == "支付宝" && realAlipay
                }
            });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("rights")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> QueryMemberRights()
    {
        try { return Ok(new ApiResponse<List<MemberRightsDto>> { Data = await _svc.GetRights() }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPost("rights")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> AddMemberRight([FromBody] MemberRightSaveRequest dto)
    {
        try
        {
            var r = await _svc.CreateRight(dto, CurrentUserId);
            return Ok(new ApiResponse<MemberRightsDto> { Data = r, Message = $"会员类型「{r.MemberLevel}」已创建" });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpPut("rights/{id:int}")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> UpdateMemberRight(int id, [FromBody] MemberRightSaveRequest dto)
    {
        try
        {
            await _svc.UpdateRight(id, dto, CurrentUserId);
            return Ok(new ApiResponse<object>
            {
                Message = "会员类型已更新，全体挂靠客户即刻按新折扣计价"
            });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }

    [HttpGet("history/{customerId:int}")]
    [Authorize(Policy = Policies.AdminOrReception)]
    public async Task<IActionResult> GetMemberHistory(int customerId)
    {
        try { return Ok(new ApiResponse<List<MemberPurchaseDto>> { Data = await _svc.GetMemberHistory(customerId) }); }
        catch (Exception ex) when (ErrorText.IsHandled(ex)) { return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false }); }
    }
}
