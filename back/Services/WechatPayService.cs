using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ERental.Data;
using ERental.DTOs;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public class WechatPayService(AppDbContext db, PayConfigService payConfig, AlipayService alipay, PayNotifyDeduplicator dedup, IHttpClientFactory httpFactory, ILogger<WechatPayService> logger)
{
    private readonly AppDbContext _db = db;
    private readonly PayConfigService _payConfig = payConfig;
    private readonly AlipayService _alipay = alipay;
    private readonly PayNotifyDeduplicator _dedup = dedup;
    private readonly IHttpClientFactory _httpFactory = httpFactory;
    private readonly ILogger<WechatPayService> _logger = logger;

    private const string DefaultGateway = "https://api.mch.weixin.qq.com";

    private const string WxParamOutTradeNo = "out_trade_no";
    private const string WxParamAmount = "amount";
    private const string WxParamTotal = "total";

    private const string AuthorizationHeader = "Authorization";

    public const string HeaderTimestamp = "Wechatpay-Timestamp";

    public const string HeaderNonce = "Wechatpay-Nonce";

    public const string HeaderSignature = "Wechatpay-Signature";

    public const string HeaderSerial = "Wechatpay-Serial";

    public static readonly IReadOnlyList<string> NotifyHeaders = [HeaderTimestamp, HeaderNonce, HeaderSignature, HeaderSerial];

    public sealed record WechatRuntime(string AppId, string MchId, string ApiV3Key, string CertSerial, string PrivateKey, string NotifyUrl, string Gateway, string PayMode, bool Enabled)
    {
        public bool CredentialsComplete => !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(MchId) && !string.IsNullOrWhiteSpace(ApiV3Key) && !string.IsNullOrWhiteSpace(CertSerial) && !string.IsNullOrWhiteSpace(PrivateKey);

        public bool BalanceCredentialsComplete => !string.IsNullOrWhiteSpace(MchId) && !string.IsNullOrWhiteSpace(CertSerial) && !string.IsNullOrWhiteSpace(PrivateKey);
    }

    public sealed record WechatPayResult(string PayUrl, string QrCode, bool Real, string PayMode);

    public async Task<(WechatRuntime Rt, bool Real)> ResolveAsync()
    {
        var raw = await _payConfig.GetRawAsync();
        string Get(string key) => raw.GetValueOrDefault(key, "").Trim();
        string Secret(string key) => _payConfig.Secret(key, Get(key));

        var enabled = Get(PayConfigService.KeyWechatEnabled) is "1" or "true" or "True";
        var rt = new WechatRuntime(
            Get(PayConfigService.KeyWechatAppId),
            Get(PayConfigService.KeyWechatMchId),
            Secret(PayConfigService.KeyWechatApiV3Key),
            Get(PayConfigService.KeyWechatCertSerial),
            Secret(PayConfigService.KeyWechatPrivateKey),
            _payConfig.FallbackChannelUrl(Get(PayConfigService.KeyWechatNotifyUrl), "api/payment/wechat/notify"), Get(PayConfigService.KeyWechatGateway).Length > 0 ? Get(PayConfigService.KeyWechatGateway) : DefaultGateway,
            PayConfigService.NormalizeWechatPayMode(Get(PayConfigService.KeyWechatPayMode)),
            enabled);

        return (rt, enabled && rt.CredentialsComplete);
    }

    public async Task<WechatPayResult> CreatePayAsync(string orderNo, string subject, decimal amount, string returnUrl)
    {
        var (rt, real) = await ResolveAsync();
        if (!real)
        {
            _logger.LogInformation("微信支付凭证不全，订单 {OrderNo} 使用内置模拟收银台", orderNo);
            return new WechatPayResult(_alipay.BuildMockUrl(orderNo, amount, subject, "微信"), "", false, rt.PayMode);
        }

        var totalFen = (int)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

        return rt.PayMode == PayConfigService.WechatPayModeNative ? await CreateNativeAsync(rt, orderNo, subject, totalFen) : await CreateH5Async(rt, orderNo, subject, totalFen, returnUrl);
    }

    private async Task<WechatPayResult> CreateNativeAsync(WechatRuntime rt, string orderNo, string subject, int totalFen)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["appid"] = rt.AppId,
            ["mchid"] = rt.MchId,
            ["description"] = subject,
            [WxParamOutTradeNo] = orderNo,
            ["notify_url"] = rt.NotifyUrl,
            [WxParamAmount] = new Dictionary<string, object?> { [WxParamTotal] = totalFen, ["currency"] = "CNY" }
        });

        var url = $"{rt.Gateway.TrimEnd('/')}/v3/pay/transactions/native";
        var respBody = await PostSignedAsync(rt, url, body, "扫码下单");

        string? codeUrl = null;
        try
        {
            using var doc = JsonDocument.Parse(respBody);
            if (doc.RootElement.TryGetProperty("code_url", out var el))
                codeUrl = el.GetString();
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "微信 Native 下单响应解析失败（{ExType}）", ex.GetType().Name);
        }

        if (string.IsNullOrWhiteSpace(codeUrl))
        {
            throw new BusinessException("微信扫码下单未返回二维码内容，请检查商户凭证、网关配置与 Native 支付权限");
        }

        _logger.LogInformation("已为订单 {OrderNo} 生成微信扫码支付二维码（金额 {Amount}）", orderNo, totalFen / 100m);
        return new WechatPayResult("", codeUrl, true, PayConfigService.WechatPayModeNative);
    }

    private async Task<WechatPayResult> CreateH5Async(WechatRuntime rt, string orderNo, string subject, int totalFen, string returnUrl)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["appid"] = rt.AppId,
            ["mchid"] = rt.MchId,
            ["description"] = subject,
            [WxParamOutTradeNo] = orderNo,
            ["notify_url"] = rt.NotifyUrl,
            [WxParamAmount] = new Dictionary<string, object?> { [WxParamTotal] = totalFen, ["currency"] = "CNY" },
            ["scene_info"] = new Dictionary<string, object?>
            {
                ["payer_client_ip"] = ClientIp(),
                ["h5_info"] = new Dictionary<string, object?> { ["type"] = "Wap" }
            }
        });

        var url = $"{rt.Gateway.TrimEnd('/')}/v3/pay/transactions/h5";
        var respBody = await PostSignedAsync(rt, url, body, "H5 下单");

        string? h5Url = null;
        try
        {
            using var doc = JsonDocument.Parse(respBody);
            if (doc.RootElement.TryGetProperty("h5_url", out var el)) h5Url = el.GetString();
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "微信 H5 下单响应解析失败（{ExType}）", ex.GetType().Name);
        }

        if (string.IsNullOrWhiteSpace(h5Url))
        {
            throw new BusinessException("微信下单未返回收银台地址，请检查商户凭证与网关配置");
        }

        var sep = h5Url.Contains('?') ? "&" : "?";
        var payUrl = $"{h5Url}{sep}redirect_url={Uri.EscapeDataString(returnUrl)}";
        _logger.LogInformation("已为订单 {OrderNo} 生成微信 H5 收银台链接（金额 {Amount}）", orderNo, totalFen / 100m);
        return new WechatPayResult(payUrl, "", true, PayConfigService.WechatPayModeH5);
    }

    public async Task<string> QueryTradeStatusAsync(string orderNo)
    {
        var isSupplement = orderNo.StartsWith("SP-");
        var order = isSupplement ? null : await _db.RentalOrders.FirstOrDefaultAsync(o => o.OrderNo == orderNo);
        var suppl = isSupplement ? await _db.PaymentRecords.FirstOrDefaultAsync(p => p.OutTradeNo == orderNo) : null;
        if (!isSupplement && order == null) return "订单不存在";
        if (isSupplement && suppl == null) return "补缴单不存在";
        var localStatus = isSupplement ? suppl!.PayStatus : order!.OrderStatus;

        var (rt, real) = await ResolveAsync();
        if (!real) return localStatus;

        string tradeState, transactionId; int totalFen;
        try
        {
            (tradeState, transactionId, totalFen) = await QueryRawAsync(rt, orderNo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "查询微信订单 {OrderNo} 失败（{ExType}），回退本地状态", orderNo, ex.GetType().Name);
            return localStatus;
        }

        if (tradeState == "SUCCESS")
        {
            var (ok, msg) = await _alipay.ApplyTradeResultAsync(new Dictionary<string, string>
            {
                [WxParamOutTradeNo] = orderNo,
                ["trade_status"] = "TRADE_SUCCESS",
                ["trade_no"] = transactionId,
                ["total_amount"] = (totalFen / 100m).ToString("0.00")
            }, "微信");
            _logger.LogInformation("微信查单兜底入账 {OrderNo}：{Result}（{Message}）", orderNo, ok ? "成功" : "拒绝", msg);
            return ok ? "已支付" : localStatus;
        }
        return tradeState == "CLOSED" ? "已关闭" : localStatus;
    }

    public async Task<(bool Ok, decimal? Available, decimal? Pending, string? Error)> QueryBalanceAsync()
    {
        var (rt, _) = await ResolveAsync();
        if (!rt.BalanceCredentialsComplete) return (false, null, null, "微信支付余额查询凭证不完整（商户号 / 证书序列号 / 商户私钥）");
        if (!rt.Enabled) return (false, null, null, "微信支付开关未启用");

        string? lastError = null;
        foreach (var accountType in new[] { "BASIC", "OPERATION" })
        {
            var (ok, available, pending, error) = await QueryBalanceOfAsync(rt, accountType);
            if (ok) return (true, available, pending, null);
            lastError = error;
        }

        return (false, null, null, lastError ?? "微信余额查询失败");
    }

    private async Task<(bool Ok, decimal? Available, decimal? Pending, string? Error)> QueryBalanceOfAsync(WechatRuntime rt, string accountType)
    {
        var url = $"{rt.Gateway.TrimEnd('/')}/v3/merchant/fund/balance/{accountType}";
        try
        {
            var http = _httpFactory.CreateClient();
            http.DefaultRequestHeaders.Remove(AuthorizationHeader);
            http.DefaultRequestHeaders.TryAddWithoutValidation(AuthorizationHeader, BuildAuthorization(rt, "GET", url, ""));
            http.Timeout = TimeSpan.FromSeconds(10);

            var resp = await http.GetAsync(url);
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
                return (false, null, null, $"{accountType} 账户返回 HTTP {(int)resp.StatusCode}{ReadWechatErrorCode(body)}");

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("available_amount", out var avail) || !avail.TryGetInt64(out var fen))
                return (false, null, null, $"{accountType} 账户响应无可用余额字段");

            decimal? pending = null;
            if (doc.RootElement.TryGetProperty("pending_amount", out var pend) && pend.TryGetInt64(out var pfen)) pending = pfen / 100m;

            return (true, fen / 100m, pending, null);
        }
        catch (Exception ex)
        {
            return (false, null, null, ex is TaskCanceledException or OperationCanceledException ? $"{accountType} 账户查询超时" : $"{accountType} 账户查询异常（{ex.GetType().Name}）");
        }
    }

    private static string ReadWechatErrorCode(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String)
            {
                var v = code.GetString();
                return string.IsNullOrWhiteSpace(v) ? "" : $"（{v}）";
            }
        }
        catch
        {
        }
        return "";
    }

    public async Task<ChannelSelfCheckDto> SelfCheckAsync()
    {
        var (rt, _) = await ResolveAsync();
        var enabled = (await _payConfig.GetRawAsync()).GetValueOrDefault(PayConfigService.KeyWechatEnabled, "").Trim() is "1" or "true" or "True";

        var dto = new ChannelSelfCheckDto
        {
            Channel = "wechat",
            ChannelName = "微信支付",
            Enabled = enabled,
            Configured = rt.CredentialsComplete,
            MerchantId = rt.MchId,
            Gateway = rt.Gateway
        };

        if (!rt.CredentialsComplete)
        {
            dto.Message = "微信支付凭证不完整：AppId、商户号、APIv3 密钥、证书序列号、商户私钥 五项缺一不可，请补全后再自检。";
            return dto;
        }
        if (!enabled)
        {
            dto.Message = "微信支付开关未启用，自检跳过联网探测。如需验证配置，请先打开「启用微信支付」。";
            return dto;
        }

        try { dto.KeyFormat = AlipaySigner.DetectPrivateKeyFormat(rt.PrivateKey); }
        catch { dto.KeyFormat = "无法解析（私钥可能不完整）"; }

        var outTradeNo = "__SELFCHECK__";
        var url = $"{rt.Gateway.TrimEnd('/')}/v3/pay/transactions/out-trade-no/{Uri.EscapeDataString(outTradeNo)}?mchid={Uri.EscapeDataString(rt.MchId)}";
        try
        {
            var http = _httpFactory.CreateClient();
            http.DefaultRequestHeaders.Remove(AuthorizationHeader);
            http.DefaultRequestHeaders.TryAddWithoutValidation(AuthorizationHeader, BuildAuthorization(rt, "GET", url, ""));
            http.Timeout = TimeSpan.FromSeconds(15);
            var resp = await http.GetAsync(url);
            var body = await resp.Content.ReadAsStringAsync();
            dto.RawResponse = SecretMasker.Truncate(SecretMasker.Scrub(body, rt.PrivateKey, rt.ApiV3Key), 800);

            var status = (int)resp.StatusCode;
            if (status == 401 || body.Contains("SIGN_ERROR") || body.Contains("签名错误") || body.Contains("验签失败"))
            {
                dto.SignatureAccepted = false;
                dto.Message = "微信网关拒绝请求：签名或证书序列号不配对。请核对商户 API 私钥与商户 API 证书序列号" + "（cert_serial 应填商户 API 证书序列号，而非 PUB 开头的微信支付公钥序号）。";
            }
            else
            {
                dto.SignatureAccepted = true;
                dto.Message = "微信网关已接受本次签名，配置正确（返回的业务错误属正常，因为订单号是探测用的假号）。";
            }
            return dto;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "微信自检请求异常：{ExType}", ex.GetType().Name);
            dto.Message = ex is TaskCanceledException or OperationCanceledException ? "自检请求超时：网关在 15 秒内未响应，请检查网络或网关地址。" : $"自检请求异常（{ex.GetType().Name}），请检查网络与网关地址是否正确。";
            return dto;
        }
    }

    public async Task<(bool Ok, string Message)> HandleNotifyAsync(IDictionary<string, string> headers, string body)
    {
        var (rt, real) = await ResolveAsync();
        if (!real) return (false, "微信支付未配置凭证，不接受回调。");

        var platformKey = _payConfig.Secret(PayConfigService.KeyWechatPlatformKey, (await _payConfig.GetRawAsync()).TryGetValue(PayConfigService.KeyWechatPlatformKey, out var pk) ? pk.Trim() : "");
        if (string.IsNullOrWhiteSpace(platformKey)) return (false, "未配置微信支付公钥，无法验签回调。");

        var ts = headers.TryGetValue(HeaderTimestamp, out var v1) ? v1 : "";
        var nonce = headers.TryGetValue(HeaderNonce, out var v2) ? v2 : "";
        var sign = headers.TryGetValue(HeaderSignature, out var v3) ? v3 : "";
        var serial = headers.TryGetValue(HeaderSerial, out var v4) ? v4 : "";
        var message = $"{ts}\n{nonce}\n{body}\n";
        if (!AlipaySigner.Verify(message, sign, platformKey))
        {
            _logger.LogWarning("微信回调验签失败（serial {Serial}）", serial);
            return (false, "回调验签失败。");
        }

        if (!long.TryParse(ts, NumberStyles.None, CultureInfo.InvariantCulture, out var tsSeconds))
        {
            _logger.LogWarning("微信回调缺少合法 Wechatpay-Timestamp，已拒绝（serial {Serial}）", serial);
            return (false, "回调时间戳缺失或非法，已拒绝。");
        }
        if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - tsSeconds) > 300)
        {
            _logger.LogWarning("微信回调时间戳超出 ±5 分钟窗口，已拒绝（serial {Serial}）", serial);
            return (false, "回调已过期，拒绝处理。");
        }

        var replayKey = PayNotifyDeduplicator.BuildKey("wechat", ts, nonce, serial, sign, body);
        if (!await _dedup.TryRegisterAsync("wechat", null, replayKey))
        {
            _logger.LogInformation("微信回调重复投递已忽略（serial {Serial}）", serial);
            return (true, "重复通知已忽略。");
        }

        var (parsed, error, outTradeNo, tradeNo, tradeState, totalFen) = DecryptNotifyResource(rt, body);
        if (!parsed) return (false, error);

        return await _alipay.ApplyTradeResultAsync(new Dictionary<string, string>
        {
            [WxParamOutTradeNo] = outTradeNo,
            ["trade_status"] = tradeState == "SUCCESS" ? "TRADE_SUCCESS" : tradeState,
            ["trade_no"] = tradeNo,
            ["total_amount"] = (totalFen / 100m).ToString("0.00")
        }, "微信");
    }

    private (bool Ok, string Error, string OutTradeNo, string TradeNo, string TradeState, int TotalFen) DecryptNotifyResource(WechatRuntime rt, string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var res = doc.RootElement.GetProperty("resource");
            var cipher = res.GetProperty("ciphertext").GetString() ?? "";
            var resNonce = res.GetProperty("nonce").GetString() ?? "";
            var ad = res.TryGetProperty("associated_data", out var adEl) ? adEl.GetString() ?? "" : "";
            var plain = AesGcmDecrypt(rt.ApiV3Key, resNonce, ad, cipher);

            using var r = JsonDocument.Parse(plain);
            string G(string n) => r.RootElement.TryGetProperty(n, out var e) ? e.GetString() ?? "" : "";
            var outTradeNo = G(WxParamOutTradeNo);
            var tradeNo = G("transaction_id");
            var tradeState = G("trade_state");
            var totalFen = r.RootElement.TryGetProperty(WxParamAmount, out var amt) && amt.TryGetProperty(WxParamTotal, out var t) && t.TryGetInt32(out var ti) ? ti : 0;
            return (true, "", outTradeNo, tradeNo, tradeState, totalFen);
        }
        catch (CryptographicException)
        {
            return (false, "回调报文解密失败：请核对 APIv3 密钥。", "", "", "", 0);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "微信回调解析失败（{ExType}）", ex.GetType().Name);
            return (false, "回调报文解析失败。", "", "", "", 0);
        }
    }

    public async Task<(bool Ok, string Message)> RefundAsync(string outTradeNo, string outRefundNo, decimal amount, decimal totalAmount, string? reason = null)
    {
        if (string.IsNullOrWhiteSpace(outTradeNo)) return (false, "缺少微信支付订单号，无法原路退款；请到微信商户平台按订单号手工退款。");
        if (amount <= 0) return (false, "退款金额必须大于 0。");

        var (rt, real) = await ResolveAsync();
        if (!real) return (false, "微信支付未配置凭证，未发生真实资金划转。");

        var refundFen = (int)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
        var totalFen = (int)Math.Round(totalAmount * 100m, MidpointRounding.AwayFromZero);
        if (refundFen > totalFen) return (false, "退款金额不能超过原订单实付金额。");

        var payload = new Dictionary<string, object?>
        {
            [WxParamOutTradeNo] = outTradeNo,
            ["out_refund_no"] = outRefundNo,
            ["reason"] = string.IsNullOrWhiteSpace(reason) ? null : SecretMasker.Truncate(reason.Trim(), 80),
            [WxParamAmount] = new Dictionary<string, object?>
            {
                ["refund"] = refundFen,
                [WxParamTotal] = totalFen,
                ["currency"] = "CNY"
            }
        };

        var url = $"{rt.Gateway.TrimEnd('/')}/v3/refund/domestic/refunds";
        string respBody;
        try
        {
            respBody = await PostSignedAsync(rt, url, JsonSerializer.Serialize(payload), "退款");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "微信退款失败：{Message}", ex.Message);
            return (false, ex.Message);
        }

        try
        {
            using var doc = JsonDocument.Parse(respBody);
            string G(string n) => doc.RootElement.TryGetProperty(n, out var e) ? e.GetString() ?? "" : "";
            var status = G("status");
            var refundId = G("refund_id");

            return status switch
            {
                "SUCCESS" => (true, $"微信退款成功（退款单 {refundId}）"),
                "PROCESSING" => (true, $"微信退款已受理，资金在途（退款单 {refundId}）"),
                "CLOSED" => (false, "微信退款被关闭：原订单状态或退款金额不满足退款条件，请到商户平台核实。"),
                "ABNORMAL" => (false, "微信退款异常：请到微信商户平台查看该退款单的处理结果。"),
                _ => (false, $"微信退款返回未知状态（{(status.Length == 0 ? "空" : status)}），请到商户平台核实。")
            };
        }
        catch (JsonException)
        {
            return (false, "微信退款响应解析失败，请到商户平台核实退款状态后再重试。");
        }
    }

    private async Task<(string TradeState, string TransactionId, int TotalFen)> QueryRawAsync(WechatRuntime rt, string outTradeNo)
    {
        var url = $"{rt.Gateway.TrimEnd('/')}/v3/pay/transactions/out-trade-no/{Uri.EscapeDataString(outTradeNo)}?mchid={Uri.EscapeDataString(rt.MchId)}";
        var http = _httpFactory.CreateClient();
        http.DefaultRequestHeaders.Remove(AuthorizationHeader);
        http.DefaultRequestHeaders.TryAddWithoutValidation(AuthorizationHeader, BuildAuthorization(rt, "GET", url, ""));
        http.Timeout = TimeSpan.FromSeconds(10);

        var resp = await http.GetAsync(url);
        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"微信查询返回 {(int)resp.StatusCode}");

        using var doc = JsonDocument.Parse(body);
        string G(string n) => doc.RootElement.TryGetProperty(n, out var e) ? e.GetString() ?? "" : "";
        var totalFen = doc.RootElement.TryGetProperty(WxParamAmount, out var amt) && amt.TryGetProperty(WxParamTotal, out var t) && t.TryGetInt32(out var ti) ? ti : 0;
        return (G("trade_state"), G("transaction_id"), totalFen);
    }

    private static string BuildAuthorization(WechatRuntime rt, string method, string url, string body)
    {
        var timestamp = DateTimeOffset.Now.ToUnixTimeSeconds().ToString();
        var nonce = Guid.NewGuid().ToString("N");
        var message = $"{method}\n{url}\n{timestamp}\n{nonce}\n{body}\n";
        var signature = AlipaySigner.Sign(message, rt.PrivateKey);
        return $"WECHATPAY2-SHA256-RSA2048 mchid=\"{rt.MchId}\",nonce_str=\"{nonce}\"," + $"timestamp=\"{timestamp}\",serial_no=\"{rt.CertSerial}\",signature=\"{signature}\"";
    }

    private async Task<string> PostSignedAsync(WechatRuntime rt, string url, string body, string operation = "下单")
    {
        var http = _httpFactory.CreateClient();
        http.DefaultRequestHeaders.Remove(AuthorizationHeader);
        http.DefaultRequestHeaders.TryAddWithoutValidation(AuthorizationHeader, BuildAuthorization(rt, "POST", url, body));
        http.Timeout = TimeSpan.FromSeconds(15);

        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        var resp = await http.PostAsync(url, content);
        var respBody = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
        {
            _logger.LogWarning("微信{Operation}失败：HTTP {Status}", operation, (int)resp.StatusCode);
            throw new BusinessException($"微信{operation}被网关拒绝（HTTP {(int)resp.StatusCode}），请核对商户凭证");
        }
        return respBody;
    }

    private static byte[] AesGcmDecrypt(string apiV3Key, string nonce, string associatedData, string cipherBase64)
    {
        var key = Encoding.UTF8.GetBytes(apiV3Key);
        if (key.Length != 32) throw new CryptographicException("APIv3 密钥长度须为 32 字节");
        var cipher = Convert.FromBase64String(cipherBase64);
        const int tagLen = 16;
        var data = cipher[..^tagLen];
        var tag = cipher[^tagLen..];

        using var aes = new AesGcm(key, tagLen);
        var plain = new byte[data.Length];
        aes.Decrypt(Encoding.UTF8.GetBytes(nonce), data, tag, plain, string.IsNullOrEmpty(associatedData) ? null : Encoding.UTF8.GetBytes(associatedData));
        return plain;
    }

    private static string ClientIp() => System.Net.Dns.GetHostEntry(System.Net.Dns.GetHostName()).AddressList.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.ToString() ?? "127.0.0.1";
}
