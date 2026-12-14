using System.Security.Cryptography;
using System.Text;
using ERental.DTOs;

namespace ERental.Services;

public class BankPayService(PayConfigService payConfig, AlipayService alipay, PayNotifyDeduplicator dedup, IHttpClientFactory httpFactory, ILogger<BankPayService> logger)
{
    private readonly PayConfigService _payConfig = payConfig;
    private readonly AlipayService _alipay = alipay;
    private readonly PayNotifyDeduplicator _dedup = dedup;
    private readonly IHttpClientFactory _httpFactory = httpFactory;
    private readonly ILogger<BankPayService> _logger = logger;

    private const string BankParamMerchantNo = "merchant_no";
    private const string BankParamOutTradeNo = "out_trade_no";
    private const string BankParamTotalAmount = "total_amount";
    private const string BankParamTimestamp = "timestamp";
    private const string BankParamTradeStatus = "trade_status";
    private const string BankParamTradeNo = "trade_no";

    private static readonly string[] PayActionSuffixes = ["/pay.do", "/pay"];

    public sealed record BankRuntime(string MerchantNo, string Gateway, string SignKey, string NotifyUrl, string ReturnUrl, string RefundUrl, string QueryUrl, string BalanceUrl)
    {
        public bool CredentialsComplete => !string.IsNullOrWhiteSpace(MerchantNo) && !string.IsNullOrWhiteSpace(Gateway) && !string.IsNullOrWhiteSpace(SignKey);
    }

    public async Task<(BankRuntime Rt, bool Real)> ResolveAsync()
    {
        var raw = await _payConfig.GetRawAsync();
        string Get(string key) => raw.GetValueOrDefault(key, "").Trim();
        string Secret(string key) => _payConfig.Secret(key, Get(key));

        var enabled = Get(PayConfigService.KeyBankEnabled) is "1" or "true" or "True";
        var gateway = Get(PayConfigService.KeyBankGateway);
        var rt = new BankRuntime(
            Get(PayConfigService.KeyBankMerchantNo), gateway,
            Secret(PayConfigService.KeyBankSignKey),
            _payConfig.FallbackChannelUrl(Get(PayConfigService.KeyBankNotifyUrl), "api/payment/bank/notify"),
            _payConfig.FallbackChannelUrl(Get(PayConfigService.KeyReturnUrl), "pay-result"),
            DeriveEndpointUrl(Get(PayConfigService.KeyBankRefundUrl), gateway, "refund"),
            DeriveEndpointUrl(Get(PayConfigService.KeyBankQueryUrl), gateway, "query"),
            DeriveEndpointUrl(Get(PayConfigService.KeyBankBalanceUrl), gateway, "balance"));

        return (rt, enabled && rt.CredentialsComplete);
    }

    private static string DeriveEndpointUrl(string configured, string gateway, string action)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
        var g = (gateway ?? "").Trim().TrimEnd('/');
        if (g.Length == 0) return "";
        var suffix = PayActionSuffixes.FirstOrDefault(s => g.EndsWith(s, StringComparison.OrdinalIgnoreCase));
        return suffix != null ? g[..^suffix.Length] + "/" + action : g + "/" + action;
    }

    public async Task<ChannelSelfCheckDto> SelfCheckAsync()
    {
        var (rt, _) = await ResolveAsync();
        var enabled = (await _payConfig.GetRawAsync()).GetValueOrDefault(PayConfigService.KeyBankEnabled, "").Trim() is "1" or "true" or "True";

        var dto = new ChannelSelfCheckDto
        {
            Channel = "bank",
            ChannelName = "银行卡支付",
            Enabled = enabled,
            Configured = rt.CredentialsComplete,
            MerchantId = rt.MerchantNo,
            Gateway = rt.Gateway,
            KeyFormat = "HMAC-SHA256"
        };

        if (!rt.CredentialsComplete)
        {
            dto.Message = "银行卡支付凭证不完整：商户号、收单网关地址、签名密钥 三项缺一不可，请补全后再自检。";
            return dto;
        }
        if (!enabled)
        {
            dto.Message = "银行卡支付开关未启用，自检跳过联网探测。如需验证配置，请先打开「启用银行卡支付」。";
            return dto;
        }

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [BankParamMerchantNo] = rt.MerchantNo,
            [BankParamOutTradeNo] = "__SELFCHECK__",
            ["subject"] = "支付通道自检探测",
            [BankParamTotalAmount] = "0.01",
            ["currency"] = "CNY",
            ["notify_url"] = rt.NotifyUrl,
            ["return_url"] = rt.ReturnUrl,
            [BankParamTimestamp] = DateTimeOffset.Now.ToUnixTimeSeconds().ToString()
        };
        parameters["sign"] = BuildSign(parameters, rt.SignKey);

        try
        {
            var http = _httpFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(15);
            var target = rt.Gateway.TrimEnd('/') + (rt.Gateway.Contains('?') ? "&" : "?") + "selfcheck=1";
            var resp = await http.PostAsync(target, new FormUrlEncodedContent(parameters.ToDictionary(kv => kv.Key, kv => kv.Value)));
            var body = await resp.Content.ReadAsStringAsync();
            dto.RawResponse = SecretMasker.Truncate(SecretMasker.Scrub(body, rt.SignKey), 800);

            var lower = body.ToLowerInvariant();
            var signRejected = lower.Contains("sign_error") || lower.Contains("signerror") || lower.Contains("sign error") || lower.Contains("invalidsign") || lower.Contains("invalid_sign") || lower.Contains("sign_invalid") || body.Contains("签名错误") || body.Contains("验签失败") || body.Contains("签名失败") || body.Contains("签名无效") || body.Contains("验签不通过");

            if (signRejected)
            {
                dto.SignatureAccepted = false;
                dto.Message = "收单网关拒绝请求：签名密钥不配对或报文构造不符。请核对签名密钥与收单网关地址是否来自同一家机构。";
            }
            else
            {
                dto.SignatureAccepted = true;
                dto.Message = "收单网关已响应且未报签名错误，签名配置可用（因通用网关无统一查询协议，" +
                              "建议再用一笔小额真实交易最终确认入账无误）。";
            }
            return dto;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "银行卡自检请求异常：{ExType}", ex.GetType().Name);
            dto.Message = ex is TaskCanceledException or OperationCanceledException ? "自检请求超时：网关在 15 秒内未响应，请检查网络或网关地址。" : $"自检请求异常（{ex.GetType().Name}），请检查网络与网关地址是否正确。";
            return dto;
        }
    }

    public async Task<(string PayUrl, bool Real)> CreatePayAsync(string orderNo, string subject, decimal amount)
    {
        var (rt, real) = await ResolveAsync();
        if (!real)
        {
            _logger.LogInformation("银行卡凭证不全，订单 {OrderNo} 使用内置模拟收银台", orderNo);
            return (_alipay.BuildMockUrl(orderNo, amount, subject, "银行卡"), false);
        }

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [BankParamMerchantNo] = rt.MerchantNo,
            [BankParamOutTradeNo] = orderNo,
            ["subject"] = subject,
            [BankParamTotalAmount] = amount.ToString("0.00"),
            ["currency"] = "CNY",
            ["notify_url"] = rt.NotifyUrl,
            ["return_url"] = rt.ReturnUrl,
            [BankParamTimestamp] = DateTimeOffset.Now.ToUnixTimeSeconds().ToString()
        };
        var sign = BuildSign(parameters, rt.SignKey);
        parameters["sign"] = sign;

        var query = string.Join("&", parameters.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));
        var payUrl = rt.Gateway.TrimEnd('/') + (rt.Gateway.Contains('?') ? "&" : "?") + query;
        _logger.LogInformation("已为订单 {OrderNo} 生成银行卡网关跳转链接（金额 {Amount}）", orderNo, amount);
        return (payUrl, true);
    }

    public async Task<string> QueryTradeStatusAsync(string orderNo)
    {
        if (string.IsNullOrWhiteSpace(orderNo)) return "";

        var (rt, real) = await ResolveAsync();
        if (!real || string.IsNullOrWhiteSpace(rt.QueryUrl)) return "";

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [BankParamMerchantNo] = rt.MerchantNo,
            [BankParamOutTradeNo] = orderNo,
            [BankParamTimestamp] = DateTimeOffset.Now.ToUnixTimeSeconds().ToString()
        };
        parameters["sign"] = BuildSign(parameters, rt.SignKey);

        var (ok, body) = await PostAsync(rt.QueryUrl, parameters, "查单");
        if (!ok) return "";

        var (status, amount, tradeNo) = ParseQueryResponse(body);
        if (!IsPaidStatus(status)) return "";

        if (amount == null)
        {
            _logger.LogWarning("银行卡查单 {OrderNo} 已成功但响应未含金额，跳过入账", orderNo);
            return "";
        }

        var (applied, msg) = await _alipay.ApplyTradeResultAsync(new Dictionary<string, string>
        {
            [BankParamOutTradeNo] = orderNo,
            [BankParamTradeStatus] = "TRADE_SUCCESS",
            [BankParamTradeNo] = string.IsNullOrWhiteSpace(tradeNo) ? $"BANK-{orderNo}" : tradeNo,
            [BankParamTotalAmount] = amount.Value.ToString("0.00")
        }, "银行卡");
        _logger.LogInformation("银行卡查单入账 {OrderNo}：{Result}（{Message}）", orderNo, applied ? "成功" : "拒绝", msg);
        return applied ? "已支付" : "";
    }

    public async Task<(bool Ok, decimal? Available, decimal? Total, string? Error)> QueryBalanceAsync()
    {
        var (rt, real) = await ResolveAsync();
        if (!rt.CredentialsComplete) return (false, null, null, "银行卡余额查询凭证不完整（商户号 / 收单网关 / 签名密钥）");
        if (!real) return (false, null, null, "银行卡支付开关未启用");
        if (string.IsNullOrWhiteSpace(rt.BalanceUrl)) return (false, null, null, "未配置银行卡余额查询地址（可由支付网关自动推导）");

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [BankParamMerchantNo] = rt.MerchantNo,
            [BankParamTimestamp] = DateTimeOffset.Now.ToUnixTimeSeconds().ToString()
        };
        parameters["sign"] = BuildSign(parameters, rt.SignKey);

        var (ok, body) = await PostAsync(rt.BalanceUrl, parameters, "余额查询");
        if (!ok) return (false, null, null, "余额查询被网关拒绝（请核对签名密钥与余额地址）");

        var (available, total) = ParseBalanceResponse(body);
        if (available == null && total == null) return (false, null, null, "网关响应中未找到余额字段（可在配置中改用该机构的余额地址）");
        return (true, available ?? total, total, null);
    }

    private async Task<(bool Ok, string Body)> PostAsync(string url, SortedDictionary<string, string> parameters, string operation)
    {
        try
        {
            var http = _httpFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(15);
            var resp = await http.PostAsync(url, new FormUrlEncodedContent(parameters.ToDictionary(kv => kv.Key, kv => kv.Value)));
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("银行卡{Operation}失败：HTTP {Status}", operation, (int)resp.StatusCode);
                return (false, "");
            }
            return (true, body);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "银行卡{Operation}请求异常（{ExType}）", operation, ex.GetType().Name);
            return (false, "");
        }
    }

    private static (string Status, decimal? Amount, string TradeNo) ParseQueryResponse(string body)
    {
        var text = (body ?? "").Trim();
        if (text.Length == 0) return ("", null, "");

        var map = FlattenBody(text);
        string? Pick(params string[] names) => names.Select(n => map.TryGetValue(n, out var v) ? v : null).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        var status = Pick(BankParamTradeStatus, "trade_state", "order_status", "status", "pay_status", "result") ?? "";
        var tradeNo = Pick(BankParamTradeNo, "transaction_id", "bank_trade_no", "gateway_trade_no", "pay_no") ?? "";
        var amountText = Pick(BankParamTotalAmount, "pay_amount", "trade_amount", "amount", "real_amount");
        decimal? amount = null;
        if (!string.IsNullOrWhiteSpace(amountText) && decimal.TryParse(amountText, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var av)) amount = av;
        return (status, amount, tradeNo);
    }

    private static bool IsPaidStatus(string status)
    {
        var s = (status ?? "").Trim().ToUpperInvariant();
        return s is "SUCCESS" or "SUCCEED" or "PAID" or "TRADE_SUCCESS" or "PAY_SUCCESS" or "TRADE_FINISHED" or "FINISHED" or "PAYED" or "OK" || s.Contains("成功");
    }

    private static (decimal? Available, decimal? Total) ParseBalanceResponse(string body)
    {
        var map = FlattenBody((body ?? "").Trim());
        decimal? Num(string key, bool isFen)
        {
            if (!map.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw)) return null;
            if (!decimal.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v)) return null;
            return isFen ? Math.Round(v / 100m, 2) : v;
        }

        var available = Num("available_amount", false) ?? Num("available_balance", false) ?? Num("usable_amount", false) ?? Num("balance", false) ?? Num("available_fen", true) ?? Num("balance_fen", true) ?? Num("amount", false);
        var total = Num(BankParamTotalAmount, false) ?? Num("total_balance", false) ?? Num("account_balance", false) ?? available;
        return (available, total);
    }

    private static Dictionary<string, string> FlattenBody(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (text.Length == 0) return map;

        if (text.StartsWith('{') || text.StartsWith('['))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(text);
                FlattenJson(doc.RootElement, map);
                return map;
            }
            catch (System.Text.Json.JsonException)
            {
            }
        }

        foreach (var pair in text.Split('&', '\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            var key = pair[..eq].Trim();
            var value = Uri.UnescapeDataString(pair[(eq + 1)..].Trim());
            if (key.Length > 0) map[key] = value;
        }
        return map;
    }

    private static void FlattenJson(System.Text.Json.JsonElement el, Dictionary<string, string> map)
    {
        if (el.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            foreach (var p in el.EnumerateObject()) FlattenJsonProperty(p, map);
            return;
        }
        if (el.ValueKind != System.Text.Json.JsonValueKind.Array) return;
        foreach (var item in el.EnumerateArray()) FlattenJson(item, map);
    }

    private static void FlattenJsonProperty(System.Text.Json.JsonProperty p, Dictionary<string, string> map)
    {
        var kind = p.Value.ValueKind;
        if (kind is System.Text.Json.JsonValueKind.Object or System.Text.Json.JsonValueKind.Array)
        {
            FlattenJson(p.Value, map);
            return;
        }
        map.TryAdd(p.Name, JsonScalarText(p.Value, kind));
    }

    private static string JsonScalarText(System.Text.Json.JsonElement el, System.Text.Json.JsonValueKind kind)
    {
        if (kind == System.Text.Json.JsonValueKind.String) return el.GetString() ?? "";
        if (kind == System.Text.Json.JsonValueKind.Null) return "";
        return el.GetRawText();
    }

    public async Task<(bool Ok, string Message)> HandleNotifyAsync(IDictionary<string, string> form)
    {
        var (rt, real) = await ResolveAsync();
        if (!real) return (false, "银行卡通道未配置凭证，不接受回调。");

        var expected = BuildSign(new SortedDictionary<string, string>(form.ToDictionary(kv => kv.Key, kv => kv.Value ?? ""), StringComparer.Ordinal), rt.SignKey);
        var actual = form.TryGetValue("sign", out var s) ? s : "";
        if (string.IsNullOrEmpty(actual) || !FixedTimeEquals(expected, actual))
        {
            form.TryGetValue(BankParamOutTradeNo, out var bad);
            _logger.LogWarning("银行卡回调验签失败（订单 {OrderNo}，回调参数键：{Keys}）", bad ?? "(无)", string.Join(",", form.Keys.OrderBy(k => k, StringComparer.Ordinal)));
            return (false, "回调验签失败。");
        }

        form.TryGetValue(BankParamOutTradeNo, out var outTradeNo);
        form.TryGetValue(BankParamTradeStatus, out var tradeStatus);
        form.TryGetValue(BankParamTradeNo, out var tradeNo);
        form.TryGetValue(BankParamTotalAmount, out var amt);
        form.TryGetValue(BankParamTimestamp, out var ts);

        var replayKey = PayNotifyDeduplicator.BuildKey("bank", actual, outTradeNo, tradeStatus, tradeNo, amt, ts);
        if (!await _dedup.TryRegisterAsync("bank", outTradeNo, replayKey))
        {
            _logger.LogInformation("银行卡回调重复投递已忽略（订单 {OrderNo}）", outTradeNo ?? "(无)");
            return (true, "重复通知已忽略。");
        }

        if (!PayNotifyDeduplicator.TryParseAmount(amt, out _))
        {
            _logger.LogWarning("银行卡回调缺少合法金额（订单 {OrderNo}，total_amount={Amount}），已拒绝", outTradeNo ?? "(无)", amt ?? "");
            return (false, "回调缺少合法金额（total_amount），已拒绝。");
        }

        return await _alipay.ApplyTradeResultAsync(new Dictionary<string, string>
        {
            [BankParamOutTradeNo] = outTradeNo ?? "",
            [BankParamTradeStatus] = tradeStatus ?? "",
            [BankParamTradeNo] = tradeNo ?? "",
            [BankParamTotalAmount] = amt ?? ""
        }, "银行卡");
    }

    public async Task<(bool Ok, string Message)> RefundAsync(string outTradeNo, string outRefundNo, decimal amount, decimal totalAmount, string? reason = null)
    {
        if (string.IsNullOrWhiteSpace(outTradeNo)) return (false, "缺少银行卡支付流水号，无法原路退款；请到收单机构后台按订单号手工退款。");
        if (amount <= 0) return (false, "退款金额必须大于 0。");

        var (rt, real) = await ResolveAsync();
        if (!real) return (false, "银行卡通道未配置凭证，未发生真实资金划转。");
        if (string.IsNullOrWhiteSpace(rt.RefundUrl)) return (false, "未配置银行卡退款地址，无法发起退款。");

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [BankParamMerchantNo] = rt.MerchantNo,
            [BankParamOutTradeNo] = outTradeNo,
            ["out_refund_no"] = outRefundNo,
            ["refund_amount"] = amount.ToString("0.00"),
            [BankParamTotalAmount] = totalAmount.ToString("0.00"),
            ["reason"] = string.IsNullOrWhiteSpace(reason) ? "" : SecretMasker.Truncate(reason.Trim(), 100),
            [BankParamTimestamp] = DateTimeOffset.Now.ToUnixTimeSeconds().ToString()
        };
        parameters["sign"] = BuildSign(parameters, rt.SignKey);

        try
        {
            var http = _httpFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(15);
            var resp = await http.PostAsync(rt.RefundUrl, new FormUrlEncodedContent(parameters.ToDictionary(kv => kv.Key, kv => kv.Value)));
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("银行卡退款失败：HTTP {Status}", (int)resp.StatusCode);
                return (false, $"银行卡退款被网关拒绝（HTTP {(int)resp.StatusCode}），请核对商户凭证与退款地址。");
            }

            var (accepted, status) = IsAcceptedResponse(body);
            if (!accepted)
            {
                _logger.LogWarning("银行卡退款未获受理：{Status}", status);
                return (false, $"银行卡退款未获受理（{status}），请到收单机构后台核实。");
            }
            _logger.LogInformation("银行卡退款已受理：{Status}", status);
            return (true, $"银行卡退款已受理（{status}）");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "银行卡退款请求异常（{ExType}）", ex.GetType().Name);
            return (false, "银行卡退款网关不可达，请检查网络与退款地址配置。");
        }
        catch (TaskCanceledException)
        {
            return (false, "银行卡退款请求超时，结果未知：请到收单机构后台核实后再重试。");
        }
    }

    private static (bool Accepted, string Status) IsAcceptedResponse(string body)
    {
        var text = (body ?? "").Trim();
        if (text.Length == 0) return (false, "网关返回空响应");

        if (text.StartsWith('{') || text.StartsWith('[')) return ParseAcceptedJson(text);

        var lower = text.ToLowerInvariant();
        if (lower.Contains("success") || lower.Contains("succeed") || lower == "ok") return (true, SecretMasker.Truncate(text, 30));
        return (false, SecretMasker.Truncate(text, 30));
    }

    private static (bool Accepted, string Status) ParseAcceptedJson(string text)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(text);
            foreach (var name in new[] { "code", "status", "result", "ret_code", "return_code" })
            {
                if (!doc.RootElement.TryGetProperty(name, out var el)) continue;
                var value = JsonStatusText(el, el.ValueKind);
                if (value.Length > 0) return (IsAcceptedWord(value), $"{name}={value}");
            }
            return (false, "网关响应中无状态字段");
        }
        catch (System.Text.Json.JsonException)
        {
            return (false, "网关响应不是合法 JSON");
        }
    }

    private static bool IsAcceptedWord(string value) =>
        value.ToUpperInvariant() is "0" or "0000" or "00" or "200" or "SUCCESS" or "SUCCEED" or "PROCESSING" or "TRUE";

    private static string JsonStatusText(System.Text.Json.JsonElement el, System.Text.Json.JsonValueKind kind)
    {
        if (kind == System.Text.Json.JsonValueKind.String) return el.GetString() ?? "";
        if (kind == System.Text.Json.JsonValueKind.Number) return el.GetRawText();
        if (kind == System.Text.Json.JsonValueKind.True) return "true";
        return "";
    }

    private static string BuildSign(SortedDictionary<string, string> parameters, string signKey)
    {
        var content = string.Join("&", parameters.Where(kv => kv.Key != "sign" && !string.IsNullOrEmpty(kv.Value)).Select(kv => $"{kv.Key}={kv.Value}")) + signKey;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(signKey));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(content)));
    }

    private static bool FixedTimeEquals(string a, string b)
    {
        var ba = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        return CryptographicOperations.FixedTimeEquals(ba, bb);
    }
}
