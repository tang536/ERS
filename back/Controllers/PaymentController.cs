using System.Globalization;
using System.Net;
using System.Security.Claims;
using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using ERental.Authorization;
using ERental.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ERental.Data;

namespace ERental.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = Policies.AnyRole)]
public class PaymentController(PaymentService svc, AlipayService alipay, WechatPayService wechat, BankPayService bank, PayConfigService payConfig, BalanceService balance, OrderService orders, LogService logs, MemberService member, PaymentReconcileService reconcile, ILogger<PaymentController> logger) : ControllerBase
{
    private readonly PaymentService _svc = svc;
    private readonly AlipayService _alipay = alipay;
    private readonly WechatPayService _wechat = wechat;
    private readonly BankPayService _bank = bank;
    private readonly PayConfigService _payConfig = payConfig;
    private readonly BalanceService _balance = balance;
    private readonly OrderService _orders = orders;
    private readonly LogService _logs = logs;
    private readonly MemberService _member = member;
    private readonly PaymentReconcileService _reconcile = reconcile;
    private readonly ILogger<PaymentController> _logger = logger;

    private const string ContentTypeText = "text/plain";

    private bool IsCustomer => User.IsInRole(AuthService.RoleCustomer);
    private bool IsAnonymous => User.Identity?.IsAuthenticated != true;
    private int CurrentUserId => int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    private int? CurrentUserIdOrNull => int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;

    private string? ClientIp => Services.ClientIp.Resolve(HttpContext);

    private string? ClientOrigin => PayConfigService.ResolveClientOrigin(Request.Headers["X-Client-Origin"].ToString(), Request.Headers.Referer.ToString());

    private async Task<string> BuildReturnUrl(string orderNo, string payType)
    {
        var baseUrl = await _payConfig.BuildReturnUrlAsync(ClientOrigin, "pay-result");
        if (string.IsNullOrWhiteSpace(baseUrl)) return string.Empty;
        return $"{baseUrl}{(baseUrl.Contains('?') ? "&" : "?")}orderNo={Uri.EscapeDataString(orderNo)}&payType={Uri.EscapeDataString(payType)}";
    }

    private Task AuditAsync(string action, bool ok, string? detail = null, int? actorId = null)
    {
        var content = detail == null ? action : $"{action}（{detail}）";
        return _logs.WriteLog(actorId ?? CurrentUserIdOrNull, content, "支付管理", ok ? "成功" : "失败", ClientIp);
    }

    private static string DescribeSelfCheck(bool signatureAccepted, bool enabled)
    {
        if (signatureAccepted) return "签名通过";
        if (enabled) return "签名未通过";
        return "未启用/未配置";
    }

    [HttpGet("alipay/selfcheck")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> CheckPayChannel()
    {
        try
        {
            var dto = await _alipay.SelfCheckAsync();
            await AuditAsync("支付宝接线自检", dto.SignatureAccepted || dto.Mode == PayConfigService.ModeMock, $"模式 {dto.Mode}，签名{(dto.SignatureAccepted ? "通过" : "未通过")}");
            return Ok(new ApiResponse<AlipaySelfCheckDto> { Data = dto });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "支付宝自检异常（{ExType}）", ex.GetType().Name);
            await AuditAsync("支付宝接线自检", false, "执行异常");
            return Ok(new ApiResponse<AlipaySelfCheckDto>
            {
                Data = new AlipaySelfCheckDto { Message = "自检执行异常，请查看服务端日志" }
            });
        }
    }

    [HttpGet("wechat/selfcheck")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> CheckWechatChannel()
    {
        try
        {
            var dto = await _wechat.SelfCheckAsync();
            var ok = dto.SignatureAccepted || !dto.Enabled;
            await AuditAsync("微信支付接线自检", ok, DescribeSelfCheck(dto.SignatureAccepted, dto.Enabled));
            return Ok(new ApiResponse<ChannelSelfCheckDto> { Data = dto });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "微信自检异常（{ExType}）", ex.GetType().Name);
            await AuditAsync("微信支付接线自检", false, "执行异常");
            return Ok(new ApiResponse<ChannelSelfCheckDto>
            {
                Data = new ChannelSelfCheckDto { Channel = "wechat", ChannelName = "微信支付", Message = "自检执行异常，请查看服务端日志" }
            });
        }
    }

    [HttpGet("bank/selfcheck")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> CheckBankChannel()
    {
        try
        {
            var dto = await _bank.SelfCheckAsync();
            var ok = dto.SignatureAccepted || !dto.Enabled;
            await AuditAsync("银行卡支付接线自检", ok, DescribeSelfCheck(dto.SignatureAccepted, dto.Enabled));
            return Ok(new ApiResponse<ChannelSelfCheckDto> { Data = dto });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "银行卡自检异常（{ExType}）", ex.GetType().Name);
            await AuditAsync("银行卡支付接线自检", false, "执行异常");
            return Ok(new ApiResponse<ChannelSelfCheckDto>
            {
                Data = new ChannelSelfCheckDto { Channel = "bank", ChannelName = "银行卡支付", Message = "自检执行异常，请查看服务端日志" }
            });
        }
    }

    [HttpGet("channels/public")]
    [AllowAnonymous]
    public async Task<IActionResult> GetPublicPayChannels() => Ok(new ApiResponse<PublicPaymentChannelsDto> { Data = await _payConfig.GetPublicChannelsAsync() });

    [HttpGet("channels")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> GetPayChannels() => Ok(new ApiResponse<PaymentChannelsDto> { Data = await _payConfig.GetChannelsAsync() });

    [HttpGet("balances")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> GetPayBalances([FromQuery] bool force = false)
    {
        try
        {
            var data = await _balance.GetOverviewAsync(force);
            var okCount = data.Items.Count(i => i.Status == "ok");
            await AuditAsync(force ? "强制刷新支付账户余额" : "查询支付账户余额", okCount > 0, $"成功 {okCount}/{data.Items.Count} 个渠道");
            return Ok(new ApiResponse<BalanceOverviewDto> { Data = data });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "余额查询接口异常（{ExType}）", ex.GetType().Name);
            await AuditAsync("查询支付账户余额", false, "执行异常");
            return Ok(new ApiResponse<BalanceOverviewDto>
            {
                Data = new BalanceOverviewDto { CacheMinutes = BalanceService.CacheMinutes, Forced = force },
                Message = "余额查询暂时不可用，请稍后重试"
            });
        }
    }

    [HttpGet("config")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> GetPayConfig() => Ok(new ApiResponse<PayConfigViewDto> { Data = await _payConfig.GetViewAsync() });

    [HttpGet("config/secret")]
    [Authorize(Policy = Policies.AdminOnly)]
    [SkipAudit]
    public async Task<IActionResult> GetPayConfigSecret([FromQuery] string field)
    {
        var fingerprint = await _payConfig.GetSecretFingerprintAsync(field);
        if (fingerprint is null) return BadRequest(new ApiResponse<object> { Code = 400, Message = "不支持的配置项", Success = false });

        await AuditAsync("查看支付密钥指纹", true, $"字段 {field}，长度 {fingerprint.Length}");
        return Ok(new ApiResponse<object>
        {
            Data = new
            {
                field = fingerprint.Field,
                fingerprint = fingerprint.Fingerprint,
                length = fingerprint.Length,
                set = fingerprint.Length > 0,
                message = "出于安全考虑，服务端不返回密钥明文；如需更换，请直接在表单输入新值后保存。"
            }
        });
    }

    [HttpPut("config")]
    [Authorize(Policy = Policies.AdminOnly)]
    [SkipAudit]
    public async Task<IActionResult> SavePayConfig([FromBody] SavePayConfigDto dto)
    {
        try
        {
            await _payConfig.SaveViewAsync(dto);
            BalanceService.InvalidateCache();
            var view = await _payConfig.GetViewAsync();
            await AuditAsync("保存支付配置", true, $"生效模式 {view.Mode}");
            return Ok(new ApiResponse<PayConfigViewDto>
            {
                Data = view,
                Message = $"支付配置已保存，当前生效模式：{view.Mode}"
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "保存支付配置失败（{ExType}）", ex.GetType().Name);
            await AuditAsync("保存支付配置", false, "保存失败");
            var safe = SecretMasker.Scrub(ErrorText.Safe(ex), dto.ProdPrivateKey, dto.ProdAlipayPublicKey, dto.SandboxPrivateKey, dto.SandboxAlipayPublicKey, dto.WechatApiV3Key, dto.WechatPrivateKey, dto.BankSignKey);
            return BadRequest(new ApiResponse<object> { Code = 400, Message = safe, Success = false });
        }
    }

    [HttpGet]
    [Authorize(Policy = Policies.AnyStaff)]
    public async Task<IActionResult> QueryPaymentRecords(string? status, DateTime? from, DateTime? to, int page = 1, int size = 50)
    {
        try
        {
            var data = await DbConcurrency.RetryTransientAsync(
                () => _svc.GetAll(status, from, to, page, size),
                _logger,
                "支付流水列表");
            return Ok(new ApiResponse<PagedResult<PaymentDto>> { Data = data });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "支付流水列表查询失败（{ExType}）", ex.GetType().Name);
            return StatusCode(500, new ApiResponse<PagedResult<PaymentDto>> { Code = 500, Success = false, Message = ErrorText.Safe(ex), Data = null });
        }
    }

    [HttpPost("reconcile")]
    [Authorize(Policy = Policies.AdminOnly)]
    public async Task<IActionResult> RunReconcile(string? orderNo = null)
    {
        try
        {
            var r = await _reconcile.RunAsync(orderNo);
            await AuditAsync("支付渠道对账", true, r.Message);
            return Ok(new ApiResponse<PaymentReconcileSummary> { Data = r, Message = r.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "支付渠道对账失败（{ExType}）", ex.GetType().Name);
            await AuditAsync("支付渠道对账", false, "执行异常");
            return BadRequest(new ApiResponse<object> { Code = 400, Success = false, Message = ErrorText.Safe(ex) });
        }
    }

    [HttpGet("reconcile/logs")]
    [Authorize(Policy = Policies.FinanceOnly)]
    public async Task<IActionResult> QueryReconcileLogs(int days = 30, int page = 1, int size = 50)
    {
        try
        {
            var data = await _reconcile.ListAsync(days, page, size);
            return Ok(new ApiResponse<PagedResult<PayReconcileLogDto>> { Data = data });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "支付渠道对账差异查询失败（{ExType}）", ex.GetType().Name);
            return StatusCode(500, new ApiResponse<PagedResult<PayReconcileLogDto>> { Code = 500, Success = false, Message = ErrorText.Safe(ex), Data = null });
        }
    }

    [HttpPost("create")]
    [Authorize(Policy = Policies.AdminOrReceptionOrCustomer)]
    public async Task<IActionResult> CreatePayment([FromBody] CreatePayDto dto)
    {
        try
        {
            await _orders.ReleaseExpiredPendingOrders();

            var order = await _svc.FindOrderAsync(dto.OrderNo) ?? throw new BusinessException("订单不存在");

            if (IsCustomer && order.CustomerId != CurrentUserId) return StatusCode(403, new ApiResponse<object> { Code = 403, Message = "无权支付该订单", Success = false });

            if (order.OrderStatus is "已支付" or "租赁中")
            {
                var rtm = await _payConfig.ResolveAsync();
                return Ok(new ApiResponse<CreatePayResultDto>
                {
                    Data = new CreatePayResultDto
                    {
                        OrderNo = order.OrderNo,
                        PayType = "支付宝",
                        Amount = order.TotalRent + order.Deposit,
                        PayUrl = "",
                        RealPay = rtm is { IsReal: true, CredentialsComplete: true }
                    },
                    Message = "订单已支付，无需重复支付"
                });
            }

            if (order.OrderStatus != "待支付") throw new BusinessException($"当前订单状态为「{order.OrderStatus}」，不可支付");
            var amount = order.TotalRent + order.Deposit;
            var payType = string.IsNullOrWhiteSpace(dto.PayType) ? "支付宝" : dto.PayType.Trim();

            await _svc.SetPendingChannelAsync(order.OrderId, payType);

            var rt = await _payConfig.ResolveAsync();
            var realAlipay = rt is { IsReal: true, CredentialsComplete: true };

            string payUrl;
            string qrCode = "";
            string payMode = "";
            bool realPay;
            switch (payType)
            {
                case "支付宝":
                    payUrl = await _alipay.CreatePagePayAsync(
                        order.OrderNo, $"电动车租赁订单 {order.OrderNo}", amount,
                        await BuildReturnUrl(order.OrderNo, "支付宝"),
                        await _payConfig.BuildNotifyUrlAsync("api/payment/alipay/notify"));
                    realPay = realAlipay;
                    break;

                case "微信":
                    {
                        var wx = await _wechat.CreatePayAsync(
                            order.OrderNo, $"电动车租赁订单 {order.OrderNo}", amount,
                            await BuildReturnUrl(order.OrderNo, "微信"));
                        payUrl = wx.PayUrl;
                        qrCode = wx.QrCode;
                        payMode = wx.PayMode;
                        realPay = wx.Real;
                        break;
                    }

                case "银行卡":
                    (payUrl, realPay) = await _bank.CreatePayAsync(
                        order.OrderNo, $"电动车租赁订单 {order.OrderNo}", amount);
                    break;

                default:
                    throw new BusinessException($"不支持的支付方式「{payType}」");
            }

            return Ok(new ApiResponse<CreatePayResultDto>
            {
                Data = new CreatePayResultDto
                {
                    OrderNo = order.OrderNo,
                    PayType = payType,
                    Amount = amount,
                    PayUrl = payUrl,
                    QrCode = qrCode,
                    PayMode = payMode,
                    RealPay = realPay
                }
            });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex))
        {
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false });
        }
    }

    [HttpPost("alipay/notify")]
    [AllowAnonymous]
    public async Task<IActionResult> AlipayNotify()
    {
        try
        {
            var form = Request.Form.ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
            var result = await _alipay.HandleNotifyAsync(form);
            return Content(result, ContentTypeText);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "支付宝回调处理异常（{ExType}）", ex.GetType().Name);
            return Content("failure", ContentTypeText);
        }
    }

    [HttpPost("mock/notify")]
    [AllowAnonymous]
    public async Task<IActionResult> MockNotify()
    {
        try
        {
            var form = Request.Form.ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
            var remoteIp = HttpContext.Connection.RemoteIpAddress;
            var isLoopback = remoteIp is not null && IPAddress.IsLoopback(remoteIp);
            var r = await _alipay.HandleMockNotifyAsync(form, isLoopback);
            form.TryGetValue("out_trade_no", out var orderNo);
            await AuditAsync("模拟收银台支付通知", r.Accepted, $"订单 {orderNo}：{r.Message}");

            return Ok(new ApiResponse<MockNotifyResult>
            {
                Data = r,
                Success = r.Accepted,
                Message = r.Message,
                Code = r.Accepted ? 200 : 400
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "模拟支付通知处理异常（{ExType}）", ex.GetType().Name);
            return Ok(new ApiResponse<MockNotifyResult>
            {
                Data = MockNotifyResult.Fail("服务端处理支付通知时发生异常，请稍后重试。"),
                Success = false,
                Message = "服务端处理支付通知时发生异常，请稍后重试。",
                Code = 500
            });
        }
    }

    [HttpPost("wechat/notify")]
    [AllowAnonymous]
    public async Task<IActionResult> WechatNotify()
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(HttpContext.RequestAborted);

        var headers = new Dictionary<string, string>();
        foreach (var h in WechatPayService.NotifyHeaders)
            if (Request.Headers.TryGetValue(h, out var v))
                headers[h] = v.ToString();

        try
        {
            var (ok, msg) = await _wechat.HandleNotifyAsync(headers, body);
            return ok ? Ok(new { code = "SUCCESS", message = "成功" }) : BadRequest(new { code = "FAIL", message = msg });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "微信回调处理异常（{ExType}）", ex.GetType().Name);
            return BadRequest(new { code = "FAIL", message = "处理异常" });
        }
    }

    [HttpPost("bank/notify")]
    [AllowAnonymous]
    public async Task<IActionResult> BankNotify()
    {
        try
        {
            var form = Request.Form.ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
            var (ok, msg) = await _bank.HandleNotifyAsync(form);
            form.TryGetValue("out_trade_no", out var orderNo);
            await AuditAsync("银行卡回调", ok, $"订单 {orderNo}：{msg}");
            return Content(ok ? "success" : "failure", ContentTypeText);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "银行卡回调处理异常（{ExType}）", ex.GetType().Name);
            return Content("failure", ContentTypeText);
        }
    }

    [HttpGet("{orderNo}/status")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.PayStatus)]
    public async Task<IActionResult> GetPayStatus(string orderNo)
    {
        if (orderNo.StartsWith("HY")) return await MemberPayStatus(orderNo);

        var order = await _svc.FindOrderAsync(orderNo);
        if (order == null)
        {
            var supplementPayId = await _svc.FindSupplementPayIdAsync(orderNo);
            if (supplementPayId == null)
                return NotFound(new ApiResponse<object> { Code = 404, Message = "订单不存在（补缴单亦无此交易号）", Success = false });
            return await SupplementPayStatus(supplementPayId.Value);
        }

        if (IsCustomer && order.CustomerId != CurrentUserId) return StatusCode(403, new ApiResponse<object> { Code = 403, Message = "无权查看该订单", Success = false });

        await RefreshPendingOrderAsync(order);

        var record = await _svc.LatestArrivedAsync(order.OrderId);

        var paid = order.OrderStatus is "已支付" or "租赁中" or "已完结" || PayStatuses.IsMoneyArrived(record?.PayStatus);

        var anonStatus = paid ? "已支付" : (order.OrderStatus == "已取消" ? "已取消" : "待支付");

        return Ok(new ApiResponse<PayStatusDto>
        {
            Data = new PayStatusDto
            {
                OrderNo = order.OrderNo,
                OrderId = IsAnonymous ? 0 : order.OrderId,
                OrderStatus = IsAnonymous ? anonStatus : order.OrderStatus,
                Paid = paid,
                Amount = IsAnonymous ? 0m : order.TotalRent + order.Deposit,
                TransactionNo = IsAnonymous ? "" : (record?.TransactionNo ?? "")
            }
        });
    }

    private async Task RefreshPendingOrderAsync(RentalOrder order)
    {
        if (order.OrderStatus != "待支付") return;

        var latestType = await _svc.LatestPayTypeAsync(order.OrderId);

        if (latestType.Length == 0 || latestType == PayStatuses.ChannelPlaceholder) return;

        if (latestType == "微信") await _wechat.QueryTradeStatusAsync(order.OrderNo);
        else if (latestType == "银行卡") await _bank.QueryTradeStatusAsync(order.OrderNo);
        else await _alipay.QueryTradeStatusAsync(order.OrderNo);

        await _svc.ReloadAsync(order);
    }

    private async Task<IActionResult> SupplementPayStatus(int payId)
    {
        var rec = await _svc.FindPayRecordAsync(payId, "supplement");
        if (rec == null) return NotFound(new ApiResponse<object> { Code = 404, Message = "补缴单不存在", Success = false });

        if (IsCustomer)
        {
            var own = await _svc.IsOrderOwnedByAsync(rec.OrderId, CurrentUserId);
            if (!own) return StatusCode(403, new ApiResponse<object> { Code = 403, Message = "无权查看该补缴单", Success = false });
        }

        if (rec.PayStatus == "待支付" && rec.OutTradeNo is { Length: > 0 } tradeNo)
        {
            if (rec.PayType == "微信") await _wechat.QueryTradeStatusAsync(tradeNo);
            else if (rec.PayType == "银行卡") await _bank.QueryTradeStatusAsync(tradeNo);
            else if (rec.PayType == "支付宝") await _alipay.QueryTradeStatusAsync(tradeNo);

            rec = await _svc.FindPayRecordAsync(payId) ?? rec;
        }

        var paid = PayStatuses.IsMoneyArrived(rec.PayStatus);

        return Ok(new ApiResponse<PayStatusDto>
        {
            Data = new PayStatusDto
            {
                OrderNo = rec.OutTradeNo ?? "",
                OrderId = IsAnonymous ? 0 : rec.OrderId,
                OrderStatus = paid ? "已支付" : rec.PayStatus,
                Paid = paid,
                Amount = IsAnonymous ? 0m : rec.PayAmount,
                TransactionNo = IsAnonymous ? "" : (rec.TransactionNo ?? ""),
                BizType = "supplement",
                PayId = IsAnonymous ? 0 : rec.PayId
            }
        });
    }

    private async Task<IActionResult> MemberPayStatus(string tradeNo)
    {
        var view = await _member.GetPurchaseView(tradeNo);
        if (!view.Exists) return NotFound(new ApiResponse<object> { Code = 404, Message = "会员购买记录不存在", Success = false });

        if (IsCustomer && view.CustomerId != CurrentUserId)
            return StatusCode(403, new ApiResponse<object> { Code = 403, Message = "无权查看该笔会员购买", Success = false });

        var paid = view.Done;
        var statusText = view.Done ? "已支付" : "待支付";
        var alipayNo = view.AlipayTradeNo;

        if (!paid && AppClock.Now - view.CreateTime > TimeSpan.FromHours(MemberService.PendingExpireHours))
            statusText = "已过期";

        if (!paid && statusText == "待支付")
            (paid, statusText, alipayNo) = await QueryMemberPurchaseAsync(tradeNo, statusText, alipayNo);

        return Ok(new ApiResponse<PayStatusDto>
        {
            Data = new PayStatusDto
            {
                OrderNo = tradeNo,
                OrderStatus = statusText,
                Paid = paid,
                Amount = IsAnonymous ? 0m : view.Amount,
                TransactionNo = IsAnonymous ? "" : alipayNo,
                BizType = "member"
            }
        });
    }

    private async Task<(bool Paid, string StatusText, string AlipayNo)> QueryMemberPurchaseAsync(string tradeNo, string statusText, string alipayNo)
    {
        try
        {
            var (_, tradeStatus, tNo, totalAmount) = await _alipay.QueryTradeRawAsync(tradeNo);
            if (tradeStatus is not ("TRADE_SUCCESS" or "TRADE_FINISHED")) return (false, statusText, alipayNo);

            var paidAmt = decimal.TryParse(totalAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var pa) ? pa : 0m;
            var (ok, msg, _, no) = await _member.ApplyPaidPurchaseAsync(tradeNo, tNo, "支付宝", paidAmt);
            _logger.LogInformation("会员购买 {TradeNo} 查单兜底入账：{Result}（{Message}）", tradeNo, ok ? "成功" : "拒绝", msg);
            if (ok) return (true, "已支付", no);
            return (false, msg.Contains("过期") ? "已过期" : statusText, alipayNo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "查询会员购买 {TradeNo} 状态失败（{ExType}）", tradeNo, ex.GetType().Name);
            return (false, statusText, alipayNo);
        }
    }

    [HttpPut("{id:int}/refund")]
    [Authorize(Policy = Policies.FinanceOnly)]
    public async Task<IActionResult> RefundPayment(int id, [FromBody] decimal amount, [FromQuery] string? reason = null)
    {
        var detail = $"支付流水 {id}，金额 ¥{amount:0.00}" + (string.IsNullOrWhiteSpace(reason) ? "" : $"，原因：{reason.Trim()}");
        try
        {
            var r = await _svc.Refund(id, amount, reason);
            await AuditAsync("手工退款", true, detail);
            return Ok(new ApiResponse<object> { Message = r.Message, Data = r });
        }
        catch (Exception ex) when (ErrorText.IsHandled(ex))
        {
            await AuditAsync("手工退款", false, $"{detail}；失败：{ErrorText.Safe(ex)}");
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false });
        }
    }
}
