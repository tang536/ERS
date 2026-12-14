using System.Data;
using System.Globalization;
using System.Text;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using ERental.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ERental.Services;

public class AlipayService(AppDbContext db, PayConfigService payConfig, IOptions<AlipayOptions> opt, MemberService member, MessageService messages, PayNotifyDeduplicator dedup, ILogger<AlipayService> logger, IHttpClientFactory httpFactory, IConfiguration configuration)
{
    private readonly AppDbContext _db = db;
    private readonly PayConfigService _payConfig = payConfig;
    private readonly MemberService _member = member;
    private readonly MessageService _messages = messages;
    private readonly PayNotifyDeduplicator _dedup = dedup;
    private readonly ILogger<AlipayService> _logger = logger;
    private readonly IHttpClientFactory _httpFactory = httpFactory;
    private readonly IConfiguration _configuration = configuration;

    private AlipayOptions Options => opt.Value;

    private const string AlipayParamOutTradeNo = "out_trade_no";
    private const string AlipayParamTotalAmount = "total_amount";
    private const string AlipayParamAppId = "app_id";
    private const string AlipayParamMethod = "method";
    private const string AlipayParamFormat = "format";
    private const string AlipayParamCharset = "charset";
    private const string AlipayCharsetUtf8 = "utf-8";
    private const string AlipayParamSignType = "sign_type";
    private const string AlipayParamTimestamp = "timestamp";
    private const string AlipayParamVersion = "version";
    private const string AlipayParamBizContent = "biz_content";
    private const string AlipayParamTradeStatus = "trade_status";
    private const string AlipayParamTradeNo = "trade_no";
    private const string AlipayFormatJson = "JSON";
    private const string AlipayVersionV1 = "1.0";

    private const string DateFormatMinute = "yyyy-MM-dd HH:mm:ss";

    public async Task<string> CreatePagePayAsync(string orderNo, string subject, decimal amount, string? returnUrl = null, string? notifyUrl = null)
    {
        var rt = await _payConfig.ResolveAsync();

        if (!rt.IsReal || !rt.CredentialsComplete)
        {
            _logger.LogWarning("当前支付模式为「{Mode}」，订单 {OrderNo} 使用内置模拟收银台", rt.Mode, orderNo);
            return BuildMockUrl(orderNo, amount, subject);
        }

        var bizContent = new Dictionary<string, string?>
        {
            [AlipayParamOutTradeNo] = orderNo,
            [AlipayParamTotalAmount] = amount.ToString("0.00"),
            ["subject"] = subject,
            ["product_code"] = "FAST_INSTANT_TRADE_PAY"
        };

        var parameters = new Dictionary<string, string?>
        {
            [AlipayParamAppId] = rt.AppId,
            [AlipayParamMethod] = "alipay.trade.page.pay",
            [AlipayParamFormat] = AlipayFormatJson,
            [AlipayParamCharset] = AlipayCharsetUtf8,
            [AlipayParamSignType] = Options.SignType,
            [AlipayParamTimestamp] = AppClock.Now.ToString(DateFormatMinute),
            [AlipayParamVersion] = AlipayVersionV1,
            ["notify_url"] = string.IsNullOrWhiteSpace(notifyUrl) ? rt.NotifyUrl : notifyUrl.Trim(),
            ["return_url"] = string.IsNullOrWhiteSpace(returnUrl) ? rt.ReturnUrl : returnUrl.Trim(),
            [AlipayParamBizContent] = ToJson(bizContent)
        };

        var signContent = AlipaySigner.BuildSignContent(parameters);
        var sign = AlipaySigner.Sign(signContent, rt.PrivateKey);
        parameters["sign"] = sign;

        var url = rt.Gateway.TrimEnd('?') + "?" + BuildQueryString(parameters);
        _logger.LogInformation("已为订单 {OrderNo} 生成支付宝收银台链接（模式 {Mode}，金额 {Amount}）", orderNo, rt.Mode, amount);
        return url;
    }

    public async Task<string> HandleNotifyAsync(IDictionary<string, string> form)
    {
        var rt = await _payConfig.ResolveAsync();

        var sign = form.TryGetValue("sign", out var s) ? s : "";
        var signContent = AlipaySigner.BuildSignContentForVerify(
            form.ToDictionary(kv => kv.Key, kv => (string?)kv.Value));

        if (string.IsNullOrWhiteSpace(rt.AlipayPublicKey))
        {
            _logger.LogWarning("当前模式「{Mode}」未配置支付宝公钥，无法验签，已拒绝回调（模拟支付请走 /api/payment/mock/notify）", rt.Mode);
            return "failure";
        }

        if (!AlipaySigner.Verify(signContent, sign, rt.AlipayPublicKey))
        {
            form.TryGetValue(AlipayParamOutTradeNo, out var badOrderNo);
            _logger.LogWarning("支付宝回调验签失败（模式 {Mode}，订单 {OrderNo}，回调参数键：{Keys}）", rt.Mode, badOrderNo ?? "(无)", string.Join(",", form.Keys.OrderBy(k => k, StringComparer.Ordinal)));
            return "failure";
        }

        if (!ValidateCallbackIdentity(form, rt))
            return "failure";

        form.TryGetValue("notify_id", out var notifyId);
        form.TryGetValue(AlipayParamOutTradeNo, out var outTradeNo);
        form.TryGetValue(AlipayParamTradeStatus, out var tradeStatus);
        form.TryGetValue(AlipayParamTradeNo, out var tradeNo);
        form.TryGetValue(AlipayParamTotalAmount, out var totalAmount);
        var replayKey = PayNotifyDeduplicator.BuildKey("alipay", sign, notifyId, outTradeNo, tradeStatus, tradeNo, totalAmount);
        if (!await _dedup.TryRegisterAsync("alipay", outTradeNo, replayKey))
        {
            _logger.LogInformation("支付宝回调重复投递已忽略（订单 {OrderNo}）", outTradeNo ?? "(无)");
            return "success";
        }

        var (ok, _) = await ApplyTradeResultAsync(form, "支付宝");
        return ok ? "success" : "failure";
    }

    private bool ValidateCallbackIdentity(IDictionary<string, string> form, PayRuntime rt)
    {
        form.TryGetValue("app_id", out var callbackAppId);
        form.TryGetValue(AlipayParamOutTradeNo, out var orderNo);

        if (string.IsNullOrWhiteSpace(rt.AppId)
            || !string.Equals(callbackAppId?.Trim(), rt.AppId?.Trim(), StringComparison.Ordinal))
        {
            _logger.LogWarning("支付宝回调 app_id 与当前应用不一致，已拒绝（订单 {OrderNo}）", orderNo ?? "(无)");
            return false;
        }

        var expectedSellerId = rt.Pid?.Trim() ?? "";
        if (expectedSellerId.Length > 0)
        {
            form.TryGetValue("seller_id", out var callbackSellerId);
            if (!string.Equals(callbackSellerId?.Trim(), expectedSellerId, StringComparison.Ordinal))
            {
                _logger.LogWarning("支付宝回调 seller_id 与当前商户不一致，已拒绝（订单 {OrderNo}）", orderNo ?? "(无)");
                return false;
            }
        }

        return true;
    }

    public string BuildMockUrl(string orderNo, decimal amount, string subject, string payType = "支付宝")
    {
        var token = MockPayToken.Sign(_configuration, orderNo, amount, payType);
        return $"/mock-pay?orderNo={Uri.EscapeDataString(orderNo)}&amount={amount:0.00}" +
               $"&payType={Uri.EscapeDataString(payType)}&subject={Uri.EscapeDataString(subject)}" +
               $"&token={Uri.EscapeDataString(token)}";
    }

    public async Task<MockNotifyResult> HandleMockNotifyAsync(IDictionary<string, string> form, bool isLoopback = false)
    {
        var rt = await _payConfig.ResolveAsync();
        form.TryGetValue(AlipayParamOutTradeNo, out var mockOrderNo);

        var allowRaw = _configuration["Pay:AllowMockNotify"];
        var allowMock = allowRaw is "1" or "true" or "True" or "TRUE";
        if (!allowMock)
        {
            _logger.LogWarning("收到模拟支付通知，但服务端未开启 Pay:AllowMockNotify，已拒绝（订单 {OrderNo}）", mockOrderNo ?? "(无)");
            return MockNotifyResult.Fail("服务端未开启模拟支付通知（Pay:AllowMockNotify），已拒绝。");
        }

        if (!isLoopback)
        {
            _logger.LogWarning("模拟支付通知来源非本机，已拒绝（订单 {OrderNo}）", mockOrderNo ?? "(无)");
            return MockNotifyResult.Fail("模拟支付通知仅允许本机访问，已拒绝。");
        }

        if (rt.Mode == PayConfigService.ModeProd)
        {
            _logger.LogWarning("生产模式下收到模拟支付通知，已拒绝（订单 {OrderNo}）", mockOrderNo ?? "(无)");
            return MockNotifyResult.Fail("当前为生产模式，不接受模拟支付通知。请改用真实通道支付，或在「支付配置 → 生产环境」关闭生产开关后重试。");
        }

        form.TryGetValue("trade_type", out var tradeType);
        if (!string.Equals(tradeType, "MOCK", StringComparison.OrdinalIgnoreCase)) return MockNotifyResult.Fail("模拟通知缺少 trade_type=MOCK 标记，已拒绝。");

        var payType = form.TryGetValue("_mock_pay_type", out var t) && !string.IsNullOrWhiteSpace(t) ? t.Trim() : "支付宝";
        if (payType is not ("支付宝" or "微信" or "微信支付" or "银行卡")) return MockNotifyResult.Fail($"不支持的模拟支付方式「{payType}」。");

        form.TryGetValue("mock_token", out var mockToken);
        form.TryGetValue(AlipayParamTotalAmount, out var mockAmountText);
        if (!decimal.TryParse(mockAmountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var mockAmount)
            || !MockPayToken.Validate(_configuration, mockOrderNo ?? "", mockAmount, payType, mockToken))
        {
            _logger.LogWarning("模拟支付通知签名无效，已拒绝（订单 {OrderNo}）", mockOrderNo ?? "(无)");
            return MockNotifyResult.Fail("模拟支付通知签名无效，已拒绝。");
        }

        var (ok, msg) = await ApplyTradeResultAsync(form, payType);
        return ok ? MockNotifyResult.Ok(msg) : MockNotifyResult.Fail(msg);
    }

    public async Task<(bool Ok, string Message)> ApplyTradeResultAsync(IDictionary<string, string> form, string payType)
    {
        form.TryGetValue(AlipayParamOutTradeNo, out var outTradeNo);
        form.TryGetValue(AlipayParamTradeStatus, out var tradeStatus);
        form.TryGetValue(AlipayParamTradeNo, out var tradeNo);
        form.TryGetValue(AlipayParamTotalAmount, out var totalAmount);
        outTradeNo ??= ""; tradeStatus ??= ""; tradeNo ??= ""; totalAmount ??= "";

        if (string.IsNullOrWhiteSpace(outTradeNo))
        {
            _logger.LogWarning("支付通知缺少 out_trade_no");
            return (false, "支付通知缺少订单号（out_trade_no）。");
        }

        if (tradeStatus is not ("TRADE_SUCCESS" or "TRADE_FINISHED"))
        {
            _logger.LogInformation("订单 {OrderNo} 收到非成功状态通知：{Status}", outTradeNo, tradeStatus);
            return (true, "该通知为「" + tradeStatus + "」，非付款成功状态，已忽略。");
        }

        if (outTradeNo.StartsWith("HY"))
        {
            var memberPaid = PayNotifyDeduplicator.TryParseAmount(totalAmount, out var pa) ? pa : 0m;
            var (mOk, mMsg, _, _) = await _member.ApplyPaidPurchaseAsync(outTradeNo, tradeNo, payType, memberPaid);
            _logger.LogInformation("会员购买 {TradeNo} 入账：{Result}（{Message}）", outTradeNo, mOk ? "成功" : "拒绝", mMsg);
            return (mOk, mMsg);
        }

        if (outTradeNo.StartsWith("SP-"))
        {
            return await ApplySupplementPaidAsync(outTradeNo, tradeNo, totalAmount, payType);
        }

        return await DbConcurrency.RunAsync(() => ApplyOrderPaidAsync(outTradeNo, tradeNo, totalAmount, payType), _logger, "支付通知入账", reset: () => _db.ChangeTracker.Clear());
    }

    private async Task NotifyCancelledPaidAsync(RentalOrder order, string tradeNo, string payType)
    {
        try
        {
            var staffIds = await _db.SystemUsers.AsNoTracking()
                .Where(u => u.UserStatus != 0 && u.Role != null
                    && (u.Role.RoleName == "管理员" || u.Role.RoleName == "财务"))
                .Select(u => u.UserId)
                .ToListAsync();
            if (staffIds.Count == 0) return;

            var amount = order.TotalRent + order.Deposit;
            var title = $"订单 {order.OrderNo} 已取消但收到支付成功通知";
            var content = $"渠道：{payType}　金额：¥{amount:0.00}　交易号：{tradeNo}。"
                + "订单已取消，这笔收款不会自动入账，请财务核实后原路退款，并在支付流水中登记退款结果。";
            var link = $"/reports?orderNo={Uri.EscapeDataString(order.OrderNo)}";

            foreach (var staffId in staffIds)
            {
                await _messages.SendAsync(
                    ("staff", staffId),
                    ("refund", order.OrderNo),
                    (title, content),
                    ("danger", link, true));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "已取消订单 {OrderNo} 的退款待办通知写入失败（{ExType}）", order.OrderNo, ex.GetType().Name);
        }
    }

    private async Task<(bool Ok, string Message)> ApplyOrderPaidAsync(string outTradeNo, string tradeNo, string totalAmount, string payType)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);

            var order = await DbRowLock.LockOrderByNoAsync(_db, outTradeNo);
            if (order == null)
            {
                _logger.LogWarning("支付通知的订单号 {OrderNo} 在系统中不存在", outTradeNo);
                await tx.RollbackAsync();
                return (false, "订单 " + outTradeNo + " 不存在，请确认订单号后重试。");
            }

            if (order.OrderStatus is "已支付" or "租赁中")
            {
                _logger.LogInformation("订单 {OrderNo} 已是 {Status}，重复通知忽略", outTradeNo, order.OrderStatus);
                await tx.CommitAsync();
                return (true, "订单已是「" + order.OrderStatus + "」，无需重复支付。");
            }
            if (order.OrderStatus == "已取消")
            {
                _logger.LogWarning("订单 {OrderNo} 已取消，仍收到支付通知，需人工退款。交易号 {TradeNo}", outTradeNo, tradeNo);
                await tx.CommitAsync();
                await NotifyCancelledPaidAsync(order, tradeNo, payType);
                return (true, "订单已取消，该笔收款需人工退款处理。");
            }
            if (order.OrderStatus != "待支付")
            {
                _logger.LogWarning("订单 {OrderNo} 当前状态「{Status}」，不接受支付通知", outTradeNo, order.OrderStatus);
                await tx.CommitAsync();
                return (false, "订单当前状态为「" + order.OrderStatus + "」，不可支付。");
            }

            var expect = order.TotalRent + order.Deposit;
            if (!PayNotifyDeduplicator.TryParseAmount(totalAmount, out var paid))
            {
                _logger.LogWarning("订单 {OrderNo} 支付通知缺少合法金额（total_amount={Amount}），拒绝入账", outTradeNo, totalAmount);
                await tx.RollbackAsync();
                return (false, "支付通知缺少合法金额（total_amount），拒绝入账。");
            }
            if (Math.Abs(paid - expect) > 0.01m)
            {
                _logger.LogWarning("订单 {OrderNo} 金额不符：通知 {Paid}，应付款 {Expect}", outTradeNo, paid, expect);
                await tx.RollbackAsync();
                return (false, $"支付金额不符：通知 ¥{paid:0.00}，订单应付 ¥{expect:0.00}。");
            }

            order.ChangeStatus("已支付");

            var record = await _db.PaymentRecords.Where(p => p.OrderId == order.OrderId && p.PayStatus != "已支付").OrderByDescending(p => p.PayId).FirstOrDefaultAsync();

            if (record == null)
            {
                var fresh = PaymentRecord.Create(order.OrderId, order.TotalRent + order.Deposit, payType, "order", null, "已支付");
                fresh.MarkPaid(payType, AppClock.Now, tradeNo);
                _db.PaymentRecords.Add(fresh);
            }
            else
            {
                record.MarkPaid(payType, AppClock.Now, tradeNo, expect);
            }

            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            _logger.LogInformation("订单 {OrderNo} 支付成功入账（{PayType}），交易号 {TradeNo}", outTradeNo, payType, tradeNo);
            return (true, $"支付成功，订单 {outTradeNo} 已置为已支付。");
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            _logger.LogError(ex, "订单 {OrderNo} 支付入账失败", outTradeNo);
            throw;
        }
    }

    private async Task<(bool Ok, string Message)> ApplySupplementPaidAsync(string outTradeNo, string tradeNo, string totalAmount, string payType)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);

            var pending = await _db.PaymentRecords.FirstOrDefaultAsync(p => p.OutTradeNo == outTradeNo && p.BizType == "supplement" && p.PayStatus == "待支付");
            if (pending == null)
            {
                await tx.CommitAsync();
                return (true, "补缴单不存在或已支付，忽略重复通知。");
            }

            var p = await DbRowLock.LockPaymentAsync(_db, pending.PayId);
            if (p == null || p.PayStatus != "待支付")
            {
                await tx.CommitAsync();
                return (true, "补缴单已处理，忽略重复通知。");
            }

            if (!PayNotifyDeduplicator.TryParseAmount(totalAmount, out var paid))
            {
                _logger.LogWarning("补缴单 {OutTradeNo} 支付通知缺少合法金额（total_amount={Amount}），拒绝入账", outTradeNo, totalAmount);
                await tx.RollbackAsync();
                return (false, "支付通知缺少合法金额（total_amount），拒绝补缴入账。");
            }
            if (Math.Abs(paid - p.PayAmount) > 0.01m)
            {
                _logger.LogWarning("补缴单 {OutTradeNo} 金额不符：通知 {Paid}，应收 {Expect}", outTradeNo, paid, p.PayAmount);
                await tx.RollbackAsync();
                return (false, $"支付金额不符：通知 ¥{paid:0.00}，补缴应付 ¥{p.PayAmount:0.00}。");
            }

            p.MarkPaid(payType, AppClock.Now, tradeNo);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            var orderNo = await _db.RentalOrders.Where(o => o.OrderId == p.OrderId).Select(o => o.OrderNo).FirstOrDefaultAsync() ?? "";
            var cust = await _db.RentalOrders.Where(o => o.OrderId == p.OrderId).Select(o => o.CustomerId).FirstOrDefaultAsync();
            if (cust > 0) await _messages.SendAsync(
                ("customer", cust),
                ("supplement_paid", orderNo),
                ("补缴成功通知", $"订单 {orderNo} 的逾期补缴 ¥{p.PayAmount:0.00} 已成功支付，感谢您的配合。"));

            _logger.LogInformation("补缴单 {OutTradeNo} 支付成功入账（{PayType}），金额 ¥{Amount}", outTradeNo, payType, p.PayAmount);
            return (true, $"补缴成功，订单 {orderNo} 补缴 ¥{p.PayAmount:0.00} 已收讫。");
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            _logger.LogError(ex, "补缴单 {OutTradeNo} 入账异常", outTradeNo);
            return (false, "补缴入账处理异常，请稍后重试。");
        }
    }

    public async Task<AlipaySelfCheckDto> SelfCheckAsync()
    {
        var rt = await _payConfig.ResolveAsync();
        var dto = new AlipaySelfCheckDto
        {
            Mode = rt.Mode,
            Enabled = rt.IsReal,
            Configured = rt.CredentialsComplete,
            AppId = rt.AppId,
            Gateway = rt.Gateway
        };

        if (rt.Mode == PayConfigService.ModeMock)
        {
            dto.Message = "当前为「模拟」支付模式：未配置可用的沙箱/生产凭证，走内置模拟收银台（链路完整，无需联网）。" + "如需切换真实支付，请在下方填写沙箱或生产凭证。";
            return dto;
        }

        if (string.IsNullOrWhiteSpace(rt.PrivateKey))
        {
            dto.Message = "未配置应用私钥";
            return dto;
        }

        try
        {
            dto.ExpectedAppPublicKey = AlipaySigner.DeriveApplicationPublicKey(rt.PrivateKey);
            dto.ExpectedAppPublicKeyFingerprint = AlipaySigner.PublicKeyFingerprint(dto.ExpectedAppPublicKey);
            dto.PrivateKeyFormat = AlipaySigner.DetectPrivateKeyFormat(rt.PrivateKey);
        }
        catch (Exception ex)
        {
            dto.AppPublicKeyError = $"私钥解析失败（{ex.GetType().Name}），请检查是否为完整的 PKCS#8 / PKCS#1 私钥";
            dto.Configured = false;
            _logger.LogWarning(ex, "自检：由私钥推导应用公钥失败（{ExType}）", ex.GetType().Name);
        }

        try
        {
            var parameters = BuildCommonParameters(rt, "alipay.trade.query",
                ToJson(new Dictionary<string, string?> { [AlipayParamOutTradeNo] = "__SELFCHECK__" }));
            parameters["sign"] = AlipaySigner.Sign(AlipaySigner.BuildSignContent(parameters), rt.PrivateKey);

            var http = _httpFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(15);
            var resp = await http.PostAsync(rt.Gateway.TrimEnd('?') + "?charset=utf-8", new FormUrlEncodedContent(parameters.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value!)));
            var body = await ReadBodyAsync(resp);
            dto.RawResponse = SecretMasker.Truncate(SecretMasker.Scrub(body, rt.PrivateKey, rt.AlipayPublicKey), 800);

            if (body.Contains("isv.invalid-signature"))
            {
                dto.SignatureAccepted = false;
                dto.Message = "签名被沙箱拒绝：沙箱后台登记的「应用公钥」与你本地私钥不配对。" + $"请核对——本地私钥（{dto.PrivateKeyFormat}）对应的应用公钥指纹为 " + $"{dto.ExpectedAppPublicKeyFingerprint}，把它整段重新上传到沙箱「接口加签方式→自定义密钥→应用公钥」。";
            }
            else if (body.Contains("isv.missing-signature"))
            {
                dto.SignatureAccepted = false;
                dto.Message = "沙箱未收到签名，检查请求构造";
            }
            else if (body.Contains("TRADE_NOT_EXIST") || body.Contains("40004") || body.Contains("\"code\":\"40002\""))
            {
                dto.SignatureAccepted = true;
                dto.Message = "签名已被沙箱接受，配置正确（返回的业务错误属正常，因为订单号是探测用的假号）";
            }
            else
            {
                dto.SignatureAccepted = true;
                dto.Message = "沙箱已响应且未报签名错误，配置可用";
            }
            return dto;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "自检请求异常：{ExType} {Message}", ex.GetType().Name,
                SecretMasker.Scrub(ex.Message, rt.PrivateKey, rt.AlipayPublicKey));
            dto.Message = ex is TaskCanceledException or OperationCanceledException ? "自检请求超时：网关在 15 秒内未响应，请检查网络或网关地址" : $"自检请求异常（{ex.GetType().Name}），请检查网络与网关地址是否正确";
            return dto;
        }
    }

    public async Task QueryTradeStatusAsync(string orderNo)
    {
        var exists = orderNo.StartsWith("SP-") ? await _db.PaymentRecords.AnyAsync(p => p.OutTradeNo == orderNo) : await _db.RentalOrders.AnyAsync(o => o.OrderNo == orderNo);
        if (!exists) return;

        var rt = await _payConfig.ResolveAsync();
        if (!rt.IsReal || !rt.CredentialsComplete) return;

        string code, tradeStatus, tradeNo, totalAmount;
        try
        {
            (code, tradeStatus, tradeNo, totalAmount) = await QueryAlipayAsync(orderNo, rt);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "查询支付宝订单 {OrderNo} 状态失败（{ExType}），回退本地状态", orderNo, ex.GetType().Name);
            return;
        }

        if (code != "10000")
        {
            if (code == "40004") return;
            _logger.LogWarning("查询订单 {OrderNo} 未成功：code={Code}（40004=交易不存在，40002=验签失败/参数错误）", orderNo, code);
            return;
        }

        if (tradeStatus is "TRADE_SUCCESS" or "TRADE_FINISHED")
        {
            var (ok, msg) = await ApplyTradeResultAsync(new Dictionary<string, string>
            {
                [AlipayParamOutTradeNo] = orderNo,
                [AlipayParamTradeStatus] = tradeStatus,
                [AlipayParamTradeNo] = tradeNo,
                [AlipayParamTotalAmount] = totalAmount
            }, "支付宝");
            _logger.LogInformation("订单 {OrderNo} 查单兜底入账：{Result}（{Message}）", orderNo, ok ? "成功" : "拒绝", msg);
        }
    }

    public async Task<(string Code, string TradeStatus, string TradeNo, string TotalAmount)> QueryTradeRawAsync(string outTradeNo)
    {
        var rt = await _payConfig.ResolveAsync();
        if (!rt.IsReal || !rt.CredentialsComplete) return ("MOCK", "", "", "");
        return await QueryAlipayAsync(outTradeNo, rt);
    }

    public async Task<(bool Ok, string Message)> RefundAsync(string outTradeNo, string? tradeNo, string outRequestNo, decimal amount, string? reason = null)
    {
        if (string.IsNullOrWhiteSpace(outTradeNo) && string.IsNullOrWhiteSpace(tradeNo)) return (false, "缺少支付宝订单号/交易号，无法原路退款；请在支付宝商户后台按订单号手工退款。");
        if (amount <= 0) return (false, "退款金额必须大于 0。");

        var rt = await _payConfig.ResolveAsync();
        if (!rt.IsReal || !rt.CredentialsComplete) return (false, "当前为模拟支付模式，未发生真实资金划转。");

        var bizContent = new Dictionary<string, string?>
        {
            [AlipayParamOutTradeNo] = string.IsNullOrWhiteSpace(outTradeNo) ? null : outTradeNo,
            [AlipayParamTradeNo] = string.IsNullOrWhiteSpace(tradeNo) ? null : tradeNo,
            ["refund_amount"] = amount.ToString("0.00"),
            ["out_request_no"] = outRequestNo,
            ["refund_reason"] = string.IsNullOrWhiteSpace(reason) ? null : SecretMasker.Truncate(reason.Trim(), 200)
        };

        var parameters = BuildCommonParameters(rt, "alipay.trade.refund", ToJson(bizContent));
        parameters["sign"] = AlipaySigner.Sign(AlipaySigner.BuildSignContent(parameters), rt.PrivateKey);

        try
        {
            var http = _httpFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(15);
            var resp = await http.PostAsync(rt.Gateway.TrimEnd('?') + "?charset=utf-8", new FormUrlEncodedContent(parameters.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value!)));
            resp.EnsureSuccessStatusCode();
            var body = await ReadBodyAsync(resp);

            return ParseRefundResponse(body, outTradeNo, outRequestNo, amount);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "支付宝退款请求异常：交易号 {TradeNo}，{ExType}", outTradeNo, ex.GetType().Name);
            return (false, ex is TaskCanceledException or OperationCanceledException ? "支付宝退款请求超时，结果未知；请先在商户后台核实，切勿直接重复提交。" : $"支付宝退款请求异常（{ex.GetType().Name}），结果未知；请先核实再重试。");
        }
    }

    private (bool Ok, string Message) ParseRefundResponse(string body, string outTradeNo, string outRequestNo, decimal amount)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("alipay_trade_refund_response", out var el)) return (false, "支付宝退款响应格式异常，请到商户后台核实退款状态后再重试。");

        string Get(string name) => el.ValueKind == System.Text.Json.JsonValueKind.Object && el.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";

        var code = Get("code");
        var fundChange = Get("fund_change");
        var refundFee = Get("refund_fee");

        if (code == "10000" && (fundChange is "Y" or "" || !string.IsNullOrWhiteSpace(refundFee)))
        {
            _logger.LogInformation("支付宝退款受理成功：交易号 {TradeNo}，本次 ¥{Amount}，请求号 {RequestNo}", outTradeNo, amount, outRequestNo);
            return (true, $"支付宝已受理退款 ¥{amount:0.00}（请求号 {outRequestNo}）。");
        }

        var raw = $"{Get("msg")} {Get("sub_msg")}".Trim();
        var detail = string.IsNullOrWhiteSpace(raw) ? $"code={code}" : SecretMasker.Truncate(raw, 200);
        _logger.LogWarning("支付宝退款未成功：交易号 {TradeNo}，code={Code}，原因 {Detail}", outTradeNo, code, detail);
        return (false, $"支付宝退款未成功：{detail}");
    }

    private Dictionary<string, string?> BuildCommonParameters(PayRuntime rt, string method, string bizContent) => new()
    {
        [AlipayParamAppId] = rt.AppId,
        [AlipayParamMethod] = method,
        [AlipayParamFormat] = AlipayFormatJson,
        [AlipayParamCharset] = AlipayCharsetUtf8,
        [AlipayParamSignType] = Options.SignType,
        [AlipayParamTimestamp] = AppClock.Now.ToString(DateFormatMinute),
        [AlipayParamVersion] = AlipayVersionV1,
        [AlipayParamBizContent] = bizContent
    };

    private async Task<(string Code, string TradeStatus, string TradeNo, string TotalAmount)> QueryAlipayAsync(string outTradeNo, PayRuntime rt)
    {
        var bizContent = ToJson(new Dictionary<string, string?> { [AlipayParamOutTradeNo] = outTradeNo });
        var parameters = BuildCommonParameters(rt, "alipay.trade.query", bizContent);
        parameters["sign"] = AlipaySigner.Sign(AlipaySigner.BuildSignContent(parameters), rt.PrivateKey);

        var http = _httpFactory.CreateClient();
        http.Timeout = TimeSpan.FromSeconds(10);
        var resp = await http.PostAsync(rt.Gateway.TrimEnd('?') + "?charset=utf-8", new FormUrlEncodedContent(parameters.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value!)));
        resp.EnsureSuccessStatusCode();
        var body = await ReadBodyAsync(resp);

        using var doc = System.Text.Json.JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("alipay_trade_query_response", out var respEl))
        {
            respEl = doc.RootElement.GetProperty("alipay_trade_query").GetProperty("response");
            if (respEl.ValueKind == System.Text.Json.JsonValueKind.String) respEl = System.Text.Json.JsonDocument.Parse(respEl.GetString() ?? "{}").RootElement.Clone();
        }
        string Get(string name) => respEl.ValueKind == System.Text.Json.JsonValueKind.Object && respEl.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
        return (Get("code"), Get(AlipayParamTradeStatus), Get(AlipayParamTradeNo), Get(AlipayParamTotalAmount));
    }

    private static string BuildQueryString(IDictionary<string, string?> parameters) => string.Join("&", parameters.Where(kv => kv.Value != null).Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value!)}"));

    private static string ToJson(IDictionary<string, string?> dict)
    {
        var sb = new StringBuilder("{");
        var first = true;
        foreach (var (k, v) in dict)
        {
            if (v == null) continue;
            if (!first) sb.Append(',');
            sb.Append('"').Append(k).Append("\":\"").Append(Escape(v)).Append('"');
            first = false;
        }
        return sb.Append('}').ToString();
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static async Task<string> ReadBodyAsync(HttpResponseMessage resp)
    {
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        var charset = resp.Content.Headers.ContentType?.CharSet?.Trim('"', ' ');
        if (!string.IsNullOrEmpty(charset))
        {
            try { return Encoding.GetEncoding(charset).GetString(bytes); }
            catch {}
        }
        try { return Encoding.GetEncoding("GBK").GetString(bytes); }
        catch { return Encoding.UTF8.GetString(bytes); }
    }
}
