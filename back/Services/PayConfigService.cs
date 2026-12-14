using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using ERental.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ERental.Services;

public partial class PayConfigService(
    AppDbContext db,
    IOptions<LanOptions> lan,
    SecretProvider secrets,
    IConfiguration configuration,
    IHttpContextAccessor httpContext)
{
    private readonly AppDbContext _db = db;
    private readonly SecretProvider _secrets = secrets;
    private readonly IHttpContextAccessor _httpContext = httpContext;

    private readonly string[] _allowedReturnOrigins =
        configuration.GetSection("Payment:AllowedOrigins").Get<string[]>()
        ?? configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
        ?? [];

    private readonly Regex[] _allowedReturnOriginPatterns =
    [
        .. (configuration.GetSection("Payment:AllowedOriginPatterns").Get<string[]>()
            ?? configuration.GetSection("Cors:AllowedOriginPatterns").Get<string[]>()
            ?? [])
            .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200)))
    ];

    [GeneratedRegex(@"^https?://(localhost|127\.0\.0\.1)(:|/|$)")]
    private static partial Regex LocalHostUrlRegex();

    [GeneratedRegex(@"^https?://(localhost|127\.0\.0\.1)(:\d+)?")]
    private static partial Regex LocalHostPrefixRegex();

    private readonly LanOptions _lan = lan.Value;

    public const string Prefix = "pay.";

    public const string KeyProdEnabled = Prefix + "prod_enabled";
    public const string KeyProdAppId = Prefix + "prod_appid";
    public const string KeyProdPrivateKey = Prefix + "prod_private_key";
    public const string KeyProdGateway = Prefix + "prod_gateway";

    public const string KeySandboxAppId = Prefix + "sandbox_appid";
    public const string KeySandboxPrivateKey = Prefix + "sandbox_private_key";
    public const string KeySandboxGateway = Prefix + "sandbox_gateway";

    public const string KeyProdAlipayPublicKey = Prefix + "prod_alipay_public_key";
    public const string KeySandboxAlipayPublicKey = Prefix + "sandbox_alipay_public_key";

    private const string KeyProdPid = Prefix + "prod_pid";
    private const string KeySandboxPid = Prefix + "sandbox_pid";

    public const string KeyNotifyUrl = Prefix + "notify_url";
    public const string KeyReturnUrl = Prefix + "return_url";

    public const string KeyWechatEnabled = Prefix + "wechat_enabled";
    public const string KeyWechatAppId = Prefix + "wechat_appid";
    public const string KeyWechatMchId = Prefix + "wechat_mchid";
    public const string KeyWechatApiV3Key = Prefix + "wechat_apiv3_key";
    public const string KeyWechatCertSerial = Prefix + "wechat_cert_serial";
    public const string KeyWechatPrivateKey = Prefix + "wechat_private_key";
    public const string KeyWechatNotifyUrl = Prefix + "wechat_notify_url";
    public const string KeyWechatGateway = Prefix + "wechat_gateway";
    public const string KeyWechatPlatformKey = Prefix + "wechat_platform_key";
    public const string KeyWechatPayMode = Prefix + "wechat_pay_mode";

    public const string WechatPayModeH5 = "h5";

    public const string WechatPayModeNative = "native";

    public const string KeyBankEnabled = Prefix + "bank_enabled";
    public const string KeyBankMerchantNo = Prefix + "bank_merchant_no";
    public const string KeyBankGateway = Prefix + "bank_gateway";
    public const string KeyBankSignKey = Prefix + "bank_sign_key";
    public const string KeyBankNotifyUrl = Prefix + "bank_notify_url";
    public const string KeyBankRefundUrl = Prefix + "bank_refund_url";

    public const string KeyBankQueryUrl = Prefix + "bank_query_url";
    public const string KeyBankBalanceUrl = Prefix + "bank_balance_url";

    public const string ModeProd = "生产";
    private const string ModeSandbox = "沙箱";
    public const string ModeMock = "模拟";

    public static string NormalizeWechatPayMode(string? value) => string.Equals(value?.Trim(), WechatPayModeNative, StringComparison.OrdinalIgnoreCase) ? WechatPayModeNative : WechatPayModeH5;

    private const string DefaultProdGateway = "https://openapi.alipay.com/gateway.do";
    private const string DefaultSandboxGateway = "https://openapi-sandbox.dl.alipaydev.com/gateway.do";

    private string FallbackLocalUrl(string configured, string path)
    {
        var value = configured.Trim();
        string? ip = null;
        if (_lan.Enabled) ip = string.IsNullOrWhiteSpace(_lan.Host) ? NetworkHelper.ResolveLanIp() : _lan.Host.Trim();

        if (string.IsNullOrWhiteSpace(ip)) return value;

        var notifyBase = $"http://{ip}:5105";
        var isNotify = path.Contains("notify");
        var frontBase = $"{NormalizeFrontScheme(_lan.FrontScheme)}://{ip}:{_lan.CustomerPort}";

        if (string.IsNullOrWhiteSpace(value)) return isNotify ? $"{notifyBase}/{path}" : $"{frontBase}/{path}";

        if (LocalHostUrlRegex().IsMatch(value)) return LocalHostPrefixRegex().Replace(value, isNotify ? notifyBase : frontBase);

        return value.Replace("localhost", ip).Replace("127.0.0.1", ip);
    }

    private static string NormalizeFrontScheme(string? scheme) => string.Equals(scheme?.Trim(), "http", StringComparison.OrdinalIgnoreCase) ? "http" : "https";

    public string FallbackChannelUrl(string configured, string path) => FallbackLocalUrl(configured, path);

    public static string? ResolveClientOrigin(string? explicitOrigin, string? referer)
    {
        if (!string.IsNullOrWhiteSpace(explicitOrigin)) return explicitOrigin.Trim();
        if (string.IsNullOrWhiteSpace(referer)) return null;
        return Uri.TryCreate(referer.Trim(), UriKind.Absolute, out var uri) ? $"{uri.Scheme}://{uri.Authority}" : null;
    }

    public async Task<string> BuildReturnUrlAsync(string? origin, string path)
    {
        var normalized = NormalizeOrigin(origin);
        if (normalized != null) return $"{normalized}/{path.TrimStart('/')}";

        var raw = await GetRawAsync();
        var configured = raw.TryGetValue(KeyReturnUrl, out var v) ? v.Trim() : "";
        return FallbackChannelUrl(configured, path);
    }

    public async Task<string> BuildNotifyUrlAsync(string path)
    {
        var raw = await GetRawAsync();
        var configured = raw.TryGetValue(KeyNotifyUrl, out var v) ? v.Trim() : "";
        return FallbackChannelUrl(configured, path);
    }

    private string? NormalizeOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin)) return null;
        if (!Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        if (uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return null;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return null;

        var normalized = uri.GetLeftPart(UriPartial.Authority);
        return IsAllowedOrigin(normalized, uri) ? normalized : null;
    }

    private bool IsAllowedOrigin(string normalized, Uri uri)
    {
        if (_allowedReturnOrigins.Contains(normalized, StringComparer.OrdinalIgnoreCase)) return true;
        if (_allowedReturnOriginPatterns.Any(r => r.IsMatch(normalized))) return true;

        var request = _httpContext.HttpContext?.Request;
        if (request is not null)
        {
            var requestOrigin = $"{request.Scheme}://{request.Host}";
            if (string.Equals(normalized, requestOrigin, StringComparison.OrdinalIgnoreCase)) return true;
        }

        if (uri.IsLoopback) return true;

        if (_lan.Enabled)
        {
            var host = string.IsNullOrWhiteSpace(_lan.Host) ? NetworkHelper.ResolveLanIp() : _lan.Host.Trim();
            var frontOrigin = $"{NormalizeFrontScheme(_lan.FrontScheme)}://{host}:{_lan.CustomerPort}";
            if (string.Equals(normalized, frontOrigin, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    public string Secret(string key, string dbValue) => _secrets.Resolve(key, dbValue, out _);

    public async Task<Dictionary<string, string>> GetRawAsync()
    {
        var rows = await _db.SystemConfigs.AsNoTracking().Where(c => c.ConfigKey.StartsWith(Prefix)).ToListAsync();

        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
            dict[r.ConfigKey] = r.ConfigValue ?? string.Empty;
        return dict;
    }

    internal async Task<PayRuntime> ResolveAsync()
    {
        var raw = await GetRawAsync();

        string Get(string key) => raw.GetValueOrDefault(key, "").Trim();
        string SecretOf(string key) => _secrets.Resolve(key, Get(key), out _);
        bool ProdSwitchOn() => Get(KeyProdEnabled) is "1" or "true" or "True";

        if (ProdSwitchOn())
        {
            var appId = Get(KeyProdAppId);
            var priv = SecretOf(KeyProdPrivateKey);
            var aliPub = SecretOf(KeyProdAlipayPublicKey);
            if (!string.IsNullOrWhiteSpace(appId) && !string.IsNullOrWhiteSpace(priv) && !string.IsNullOrWhiteSpace(aliPub))
            {
                return new PayRuntime
                {
                    Mode = ModeProd,
                    AppId = appId,
                    PrivateKey = priv,
                    AlipayPublicKey = aliPub,
                    Gateway = string.IsNullOrWhiteSpace(Get(KeyProdGateway)) ? DefaultProdGateway : Get(KeyProdGateway),
                    NotifyUrl = FallbackLocalUrl(Get(KeyNotifyUrl), "api/payment/alipay/notify"),
                    ReturnUrl = FallbackLocalUrl(Get(KeyReturnUrl), "pay-result"),
                    Pid = Get(KeyProdPid)
                };
            }
        }

        var sbAppId = Get(KeySandboxAppId);
        var sbPriv = SecretOf(KeySandboxPrivateKey);
        var sbPub = SecretOf(KeySandboxAlipayPublicKey);
        if (!string.IsNullOrWhiteSpace(sbAppId) && !string.IsNullOrWhiteSpace(sbPriv) && !string.IsNullOrWhiteSpace(sbPub))
        {
            return new PayRuntime
            {
                Mode = ModeSandbox,
                AppId = sbAppId,
                PrivateKey = sbPriv,
                AlipayPublicKey = sbPub,
                Gateway = string.IsNullOrWhiteSpace(Get(KeySandboxGateway)) ? DefaultSandboxGateway : Get(KeySandboxGateway),
                NotifyUrl = FallbackLocalUrl(Get(KeyNotifyUrl), "api/payment/alipay/notify"),
                ReturnUrl = FallbackLocalUrl(Get(KeyReturnUrl), "pay-result"),
                Pid = Get(KeySandboxPid)
            };
        }

        return new PayRuntime { Mode = ModeMock };
    }

    private async Task<Dictionary<string, string>> ResolveSecretSourcesAsync(IEnumerable<string> keys)
    {
        var raw = await GetRawAsync();
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys)
        {
            var dbValue = raw.GetValueOrDefault(key, "");
            _secrets.Resolve(key, dbValue, out var source);
            result[key] = source;
        }
        return result;
    }

    public async Task<PublicPaymentChannelsDto> GetPublicChannelsAsync()
    {
        var admin = await GetChannelsAsync();
        var items = admin.Items.Select(c =>
        {
            var real = c.Enabled && c.Configured;
            return new PublicPaymentChannelDto
            {
                Key = c.Key,
                Name = c.Name,
                Real = real,
                Status = real ? "正式" : (c.Configured ? "模拟" : "未配置"),
                Detail = real
                    ? "真实支付通道，支付成功会实际扣款。"
                    : (c.Configured
                        ? "通道已配置但未启用，当前使用模拟收银台，不会扣款。"
                        : "通道尚未配置，当前使用模拟收银台，不会扣款。")
            };
        }).ToList();
        return new PublicPaymentChannelsDto { Items = items };
    }

    public async Task<PaymentChannelsDto> GetChannelsAsync()
    {
        var raw = await GetRawAsync();
        string Get(string key) => raw.GetValueOrDefault(key, "").Trim();

        var rt = await ResolveAsync();
        var alipay = BuildAlipayChannel(rt);
        var wechat = BuildWechatChannel(Get);
        var bank = BuildBankChannel(Get);

        return new PaymentChannelsDto { Items = [alipay, wechat, bank] };
    }

    private static PaymentChannelDto BuildAlipayChannel(PayRuntime rt) => new()
    {
        Key = "alipay",
        Name = "支付宝",
        Integrated = true,
        Enabled = rt.IsReal,
        Configured = rt.CredentialsComplete,
        Status = rt.Mode,
        Detail = rt.Mode switch
        {
            ModeProd => "生产凭证齐全，真实收款已生效。",
            ModeSandbox => "走支付宝沙箱，不产生真实资金。",
            _ => "凭证不完整，已内退到模拟收银台。"
        }
    };

    private static PaymentChannelDto BuildWechatChannel(Func<string, string> get)
    {
        string[] required = [KeyWechatAppId, KeyWechatMchId, KeyWechatApiV3Key, KeyWechatCertSerial, KeyWechatPrivateKey];
        var filled = required.Count(k => get(k).Length > 0);
        var on = get(KeyWechatEnabled) is "1" or "true" or "True";
        var configured = filled == required.Length;

        return new PaymentChannelDto
        {
            Key = "wechat",
            Name = "微信支付",
            Integrated = true,
            Enabled = on,
            Configured = configured,
            Status = ChannelStatus(on, configured),
            Detail = ChannelDetail(on, configured,
                "正式通道已生效：微信支付 APIv3（H5 收银台），回调验签 + 查单兜底入账，支持原路退款。",
                "凭证齐全但开关未打开，打开后即走微信支付 APIv3 正式通道。",
                $"凭证 {filled}/{required.Length} 项已填；不齐全期间自动退回内置模拟收银台。")
        };
    }

    private static PaymentChannelDto BuildBankChannel(Func<string, string> get)
    {
        string[] required = [KeyBankMerchantNo, KeyBankGateway, KeyBankSignKey];
        var filled = required.Count(k => get(k).Length > 0);
        var on = get(KeyBankEnabled) is "1" or "true" or "True";
        var configured = filled == required.Length;

        return new PaymentChannelDto
        {
            Key = "bank",
            Name = "银行卡",
            Integrated = true,
            Enabled = on,
            Configured = configured,
            Status = ChannelStatus(on, configured),
            Detail = ChannelDetail(on, configured,
                "正式通道已生效：收银网关签名跳转，入账依赖异步回调（回调地址须公网可达），支持原路退款。",
                "凭证齐全但开关未打开，打开后即走银行卡收银网关正式通道。",
                $"凭证 {filled}/{required.Length} 项已填；不齐全期间自动退回内置模拟收银台。")
        };
    }

    private static string ChannelStatus(bool on, bool configured)
    {
        if (on && configured) return "已启用";
        return configured ? "已配置未启用" : "未配置";
    }

    private static string ChannelDetail(bool on, bool configured, string activeText, string readyText, string incompleteText)
    {
        if (on && configured) return activeText;
        return configured ? readyText : incompleteText;
    }

    private async Task SaveAsync(IEnumerable<(string Key, string Value, string Desc)> items)
    {
        var list = items.ToList();
        var keys = list.Select(i => i.Key).ToList();
        var existing = await _db.SystemConfigs.Where(c => keys.Contains(c.ConfigKey)).ToListAsync();

        foreach (var (key, value, desc) in list)
        {
            var row = existing.FirstOrDefault(c => c.ConfigKey == key);
            if (row == null)
            {
                _db.SystemConfigs.Add(SystemConfig.Create(key, value, desc));
            }
            else
            {
                row.SetValue(value);
            }
        }
        await _db.SaveChangesAsync();
    }

    public static readonly IReadOnlyDictionary<string, string> SecretFieldKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["prodPrivateKey"] = KeyProdPrivateKey,
        ["prodAlipayPublicKey"] = KeyProdAlipayPublicKey,
        ["sandboxPrivateKey"] = KeySandboxPrivateKey,
        ["sandboxAlipayPublicKey"] = KeySandboxAlipayPublicKey,
        ["wechatApiV3Key"] = KeyWechatApiV3Key,
        ["wechatPrivateKey"] = KeyWechatPrivateKey,
        ["wechatPlatformKey"] = KeyWechatPlatformKey,
        ["wechatCertSerial"] = KeyWechatCertSerial,
        ["bankSignKey"] = KeyBankSignKey,
    };

    public sealed record SecretFingerprint(string Field, string Fingerprint, int Length);

    public async Task<SecretFingerprint?> GetSecretFingerprintAsync(string? field)
    {
        var name = (field ?? "").Trim();
        if (!SecretFieldKeys.TryGetValue(name, out var key)) return null;

        var raw = await GetRawAsync();
        var value = raw.TryGetValue(key, out var v) ? (v ?? "").Trim() : "";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
        var fingerprint = value.Length == 0 ? "" : $"{hash[..12]}…";
        return new SecretFingerprint(name, fingerprint, value.Length);
    }

    private static string Mask(string? value, int head = 6, int tail = 6)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return "";
        if (v.Length <= head + tail) return new string('*', v.Length);
        return v[..head] + new string('*', Math.Min(20, v.Length - head - tail)) + v[^tail..];
    }

    public async Task<PayConfigViewDto> GetViewAsync()
    {
        var raw = await GetRawAsync();
        string Get(string key) => raw.GetValueOrDefault(key, "").Trim();

        var prodPriv = Get(KeyProdPrivateKey);
        var prodPub = Get(KeyProdAlipayPublicKey);
        var sbPriv = Get(KeySandboxPrivateKey);
        var sbPub = Get(KeySandboxAlipayPublicKey);
        var wxV3Key = Get(KeyWechatApiV3Key);
        var wxPriv = Get(KeyWechatPrivateKey);
        var bankKey = Get(KeyBankSignKey);

        var secretKeys = new[]
        {
            KeyProdPrivateKey,KeyProdAlipayPublicKey,
            KeySandboxPrivateKey,KeySandboxAlipayPublicKey,
            KeyWechatApiV3Key,KeyWechatPrivateKey,KeyWechatPlatformKey,KeyBankSignKey
        };
        var sources = await ResolveSecretSourcesAsync(secretKeys);

        var dto = new PayConfigViewDto
        {
            ProdEnabled = Get(KeyProdEnabled) is "1" or "true" or "True",
            ProdAppId = Get(KeyProdAppId),
            ProdPid = Get(KeyProdPid),
            ProdPrivateKeyMasked = Mask(prodPriv),
            ProdAlipayPublicKeyMasked = Mask(prodPub),
            ProdGateway = Get(KeyProdGateway),
            ProdPrivateKeySet = prodPriv.Length > 0,
            ProdAlipayPublicKeySet = prodPub.Length > 0,

            SandboxAppId = Get(KeySandboxAppId),
            SandboxPid = Get(KeySandboxPid),
            SandboxPrivateKeyMasked = Mask(sbPriv),
            SandboxAlipayPublicKeyMasked = Mask(sbPub),
            SandboxGateway = Get(KeySandboxGateway),
            SandboxPrivateKeySet = sbPriv.Length > 0,
            SandboxAlipayPublicKeySet = sbPub.Length > 0,

            WechatEnabled = Get(KeyWechatEnabled) is "1" or "true" or "True",
            WechatAppId = Get(KeyWechatAppId),
            WechatMchId = Get(KeyWechatMchId),
            WechatApiV3KeyMasked = Mask(wxV3Key),
            WechatCertSerialMasked = Mask(Get(KeyWechatCertSerial)),
            WechatPrivateKeyMasked = Mask(wxPriv),
            WechatNotifyUrl = FallbackLocalUrl(Get(KeyWechatNotifyUrl), "api/payment/wechat/notify"),
            WechatGateway = Get(KeyWechatGateway),
            WechatPlatformKeyMasked = Mask(Get(KeyWechatPlatformKey)),
            WechatPayMode = NormalizeWechatPayMode(Get(KeyWechatPayMode)),
            WechatApiV3KeySet = wxV3Key.Length > 0,
            WechatPrivateKeySet = wxPriv.Length > 0,

            BankEnabled = Get(KeyBankEnabled) is "1" or "true" or "True",
            BankMerchantNo = Get(KeyBankMerchantNo),
            BankGateway = Get(KeyBankGateway),
            BankSignKeyMasked = Mask(bankKey),
            BankNotifyUrl = FallbackLocalUrl(Get(KeyBankNotifyUrl), "api/payment/bank/notify"),
            BankRefundUrl = Get(KeyBankRefundUrl),
            BankQueryUrl = Get(KeyBankQueryUrl),
            BankBalanceUrl = Get(KeyBankBalanceUrl),
            BankSignKeySet = bankKey.Length > 0,

            SecretSources = sources,

            NotifyUrl = FallbackLocalUrl(Get(KeyNotifyUrl), "api/payment/alipay/notify"),
            ReturnUrl = FallbackLocalUrl(Get(KeyReturnUrl), "pay-result"),
            NotifyUrlAuto = Get(KeyNotifyUrl).Length == 0,
            ReturnUrlAuto = Get(KeyReturnUrl).Length == 0
        };

        var rt = await ResolveAsync();
        dto.Mode = rt.Mode;
        dto.ModeReason = rt.Mode switch
        {
            ModeProd => "已启用生产支付，且生产 AppId / 应用私钥 / 支付宝公钥 三件套齐全 → 走支付宝生产网关。",
            ModeSandbox => dto.ProdEnabled ? "生产支付开关已打开，但生产凭证不全 → 自动降级到沙箱。" : "沙箱 AppId / 应用私钥 / 支付宝公钥 三件套齐全 → 走支付宝沙箱网关。",
            _ => "生产与沙箱凭证均不完整 → 自动降级到模拟收银台（不联网、不验签，链路仍完整）。"
        };
        return dto;
    }

    public async Task SaveViewAsync(SavePayConfigDto dto)
    {
        var raw = await GetRawAsync();
        string KeepIfEmpty(string? incoming, string key)
        {
            var v = (incoming ?? "").Trim();
            if (v.Length == 0) return raw.GetValueOrDefault(key, "");
            return v == "CLEAR" ? "" : v;
        }

        string KeepEnabled(bool? incoming, string key)
        {
            if (incoming is not bool b) return raw.GetValueOrDefault(key, "0");
            return b ? "1" : "0";
        }

        var items = new List<(string Key, string Value, string Desc)>
        {
            (KeyProdEnabled,KeepEnabled(dto.ProdEnabled,KeyProdEnabled),"支付-启用生产环境（1开0关）"),
            (KeyProdAppId,KeepIfEmpty(dto.ProdAppId,KeyProdAppId),"支付-生产 AppId"),
            (KeyProdPid,KeepIfEmpty(dto.ProdPid,KeyProdPid),"支付-生产支付宝会员 ID（PID，查余额用）"),
            (KeyProdPrivateKey,KeepIfEmpty(dto.ProdPrivateKey,KeyProdPrivateKey),"支付-生产应用私钥"),
            (KeyProdAlipayPublicKey,KeepIfEmpty(dto.ProdAlipayPublicKey,KeyProdAlipayPublicKey),"支付-生产支付宝公钥"),
            (KeyProdGateway,KeepIfEmpty(dto.ProdGateway,KeyProdGateway),"支付-生产网关"),

            (KeySandboxAppId,KeepIfEmpty(dto.SandboxAppId,KeySandboxAppId),"支付-沙箱 AppId"),
            (KeySandboxPid,KeepIfEmpty(dto.SandboxPid,KeySandboxPid),"支付-沙箱支付宝会员 ID（PID，查余额用）"),
            (KeySandboxPrivateKey,KeepIfEmpty(dto.SandboxPrivateKey,KeySandboxPrivateKey),"支付-沙箱应用私钥"),
            (KeySandboxAlipayPublicKey,KeepIfEmpty(dto.SandboxAlipayPublicKey,KeySandboxAlipayPublicKey),"支付-沙箱支付宝公钥"),
            (KeySandboxGateway,KeepIfEmpty(dto.SandboxGateway,KeySandboxGateway),"支付-沙箱网关"),

            (KeyWechatEnabled,KeepEnabled(dto.WechatEnabled,KeyWechatEnabled),"支付-启用微信支付"),
            (KeyWechatAppId,KeepIfEmpty(dto.WechatAppId,KeyWechatAppId),"支付-微信 AppId"),
            (KeyWechatMchId,KeepIfEmpty(dto.WechatMchId,KeyWechatMchId),"支付-微信商户号 MchId"),
            (KeyWechatApiV3Key,KeepIfEmpty(dto.WechatApiV3Key,KeyWechatApiV3Key),"支付-微信 APIv3 密钥（回调解密用）"),
            (KeyWechatCertSerial,KeepIfEmpty(dto.WechatCertSerial,KeyWechatCertSerial),"支付-微信商户 API 证书序列号（请求签名用）"),
            (KeyWechatPrivateKey,KeepIfEmpty(dto.WechatPrivateKey,KeyWechatPrivateKey),"支付-微信商户私钥（请求签名用）"),
            (KeyWechatNotifyUrl,KeepIfEmpty(dto.WechatNotifyUrl,KeyWechatNotifyUrl),"支付-微信异步回调地址"),
            (KeyWechatGateway,KeepIfEmpty(dto.WechatGateway,KeyWechatGateway),"支付-微信 APIv3 网关（留空用官方默认）"),
            (KeyWechatPlatformKey,KeepIfEmpty(dto.WechatPlatformKey,KeyWechatPlatformKey),"支付-微信支付公钥（回调验签用）"),
            (KeyWechatPayMode,string.IsNullOrWhiteSpace(dto.WechatPayMode)
                ? raw.GetValueOrDefault(KeyWechatPayMode,WechatPayModeH5)
                : NormalizeWechatPayMode(dto.WechatPayMode),"支付-微信支付方式（h5 跳转 / native 扫码）"),

            (KeyBankEnabled,KeepEnabled(dto.BankEnabled,KeyBankEnabled),"支付-启用银行卡支付"),
            (KeyBankMerchantNo,KeepIfEmpty(dto.BankMerchantNo,KeyBankMerchantNo),"支付-银行卡商户号"),
            (KeyBankGateway,KeepIfEmpty(dto.BankGateway,KeyBankGateway),"支付-银行卡网关"),
            (KeyBankSignKey,KeepIfEmpty(dto.BankSignKey,KeyBankSignKey),"支付-银行卡签名密钥"),
            (KeyBankNotifyUrl,KeepIfEmpty(dto.BankNotifyUrl,KeyBankNotifyUrl),"支付-银行卡异步回调地址"),
            (KeyBankRefundUrl,KeepIfEmpty(dto.BankRefundUrl,KeyBankRefundUrl),"支付-银行卡退款地址（留空按网关推导）"),
            (KeyBankQueryUrl,KeepIfEmpty(dto.BankQueryUrl,KeyBankQueryUrl),"支付-银行卡查单地址（留空按网关推导）"),
            (KeyBankBalanceUrl,KeepIfEmpty(dto.BankBalanceUrl,KeyBankBalanceUrl),"支付-银行卡余额地址（留空按网关推导）"),

            (KeyNotifyUrl,KeepIfEmpty(dto.NotifyUrl,KeyNotifyUrl),"支付-异步回调地址（须公网可达）"),
            (KeyReturnUrl,KeepIfEmpty(dto.ReturnUrl,KeyReturnUrl),"支付-同步跳转地址")
        };

        foreach (var (key, value, _) in items.ToList())
        {
            if (key == KeyProdGateway && value.Length == 0) items[items.FindIndex(i => i.Key == key)] = (key, DefaultProdGateway, "支付-生产网关");
            if (key == KeySandboxGateway && value.Length == 0) items[items.FindIndex(i => i.Key == key)] = (key, DefaultSandboxGateway, "支付-沙箱网关");
        }

        await SaveAsync(items);
    }
}

internal sealed class PayRuntime
{
    public string Mode { get; init; } = PayConfigService.ModeMock;

    public string AppId { get; init; } = string.Empty;
    public string PrivateKey { get; init; } = string.Empty;
    public string AlipayPublicKey { get; init; } = string.Empty;
    public string Gateway { get; init; } = string.Empty;
    public string NotifyUrl { get; init; } = string.Empty;
    public string ReturnUrl { get; init; } = string.Empty;

    public string Pid { get; init; } = string.Empty;

    public bool IsReal => Mode != PayConfigService.ModeMock;

    public bool CredentialsComplete => !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(PrivateKey) && !string.IsNullOrWhiteSpace(AlipayPublicKey);
}
