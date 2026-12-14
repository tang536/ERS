namespace ERental.DTOs;

public class CreatePayDto
{
    public string OrderNo { get; init; } = string.Empty;

    public string PayType { get; init; } = "支付宝";
}

public class CreatePayResultDto
{
    public int PayId { get; init; }
    public string OrderNo { get; init; } = string.Empty;
    public string PayType { get; init; } = string.Empty;
    public decimal Amount { get; init; }

    public string PayUrl { get; init; } = string.Empty;

    public string QrCode { get; init; } = string.Empty;

    public string PayMode { get; init; } = string.Empty;

    public bool RealPay { get; init; }
}

public class PayStatusDto
{
    public string OrderNo { get; init; } = string.Empty;

    public int OrderId { get; init; }

    public string OrderStatus { get; init; } = string.Empty;
    public bool Paid { get; init; }
    public decimal Amount { get; init; }
    public string TransactionNo { get; init; } = string.Empty;

    public string BizType { get; init; } = "order";

    public int PayId { get; init; }
}

public class AlipaySelfCheckDto
{
    public string Mode { get; init; } = string.Empty;

    public bool Enabled { get; init; }

    public bool Configured { get; set; }

    public string AppId { get; init; } = string.Empty;
    public string Gateway { get; init; } = string.Empty;

    public bool SignatureAccepted { get; set; }

    public string ExpectedAppPublicKey { get; set; } = string.Empty;

    public string ExpectedAppPublicKeyFingerprint { get; set; } = string.Empty;

    public string PrivateKeyFormat { get; set; } = string.Empty;

    public string? AppPublicKeyError { get; set; }

    public string Message { get; set; } = string.Empty;

    public string RawResponse { get; set; } = string.Empty;
}

public class ChannelSelfCheckDto
{
    public string Channel { get; set; } = string.Empty;

    public string ChannelName { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public bool Configured { get; set; }

    public bool SignatureAccepted { get; set; }

    public string MerchantId { get; set; } = string.Empty;

    public string Gateway { get; set; } = string.Empty;

    public string KeyFormat { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public string RawResponse { get; set; } = string.Empty;
}

public class PaymentChannelDto
{
    public string Key { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public bool Integrated { get; init; }

    public bool Enabled { get; init; }

    public bool Configured { get; init; }

    public string Status { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;
}

public class PaymentChannelsDto
{
    public List<PaymentChannelDto> Items { get; init; } = [];
}

public class PublicPaymentChannelDto
{
    public string Key { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public bool Real { get; init; }

    public string Status { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;
}

public class PublicPaymentChannelsDto
{
    public List<PublicPaymentChannelDto> Items { get; init; } = [];
}

public class BalanceDto
{
    public string Channel { get; init; } = string.Empty;

    public string ChannelName { get; init; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public decimal? AvailableAmount { get; set; }

    public decimal? TotalAmount { get; set; }

    public decimal? FrozenAmount { get; set; }

    public string Currency { get; init; } = "CNY";

    public string Source { get; set; } = string.Empty;

    public DateTime? FetchedAt { get; set; }

    public int CacheTtlSeconds { get; set; }

    public int RetryCount { get; set; }

    public string Message { get; set; } = string.Empty;
}

public class BalanceOverviewDto
{
    public List<BalanceDto> Items { get; init; } = [];

    public decimal LocalPaidTotal { get; init; }

    public decimal LocalUnpaidTotal { get; init; }

    public int CacheMinutes { get; init; }

    public bool Forced { get; init; }
}

public class PayConfigViewDto
{
    public string Mode { get; set; } = string.Empty;

    public string ModeReason { get; set; } = string.Empty;

    public bool ProdEnabled { get; init; }
    public string ProdAppId { get; init; } = string.Empty;
    public string ProdPid { get; init; } = string.Empty;
    public string ProdPrivateKeyMasked { get; init; } = string.Empty;
    public string ProdAlipayPublicKeyMasked { get; init; } = string.Empty;
    public string ProdGateway { get; init; } = string.Empty;
    public bool ProdPrivateKeySet { get; init; }
    public bool ProdAlipayPublicKeySet { get; init; }

    public string SandboxAppId { get; init; } = string.Empty;
    public string SandboxPid { get; init; } = string.Empty;
    public string SandboxPrivateKeyMasked { get; init; } = string.Empty;
    public string SandboxAlipayPublicKeyMasked { get; init; } = string.Empty;
    public string SandboxGateway { get; init; } = string.Empty;
    public bool SandboxPrivateKeySet { get; init; }
    public bool SandboxAlipayPublicKeySet { get; init; }

    public bool WechatEnabled { get; init; }
    public string WechatAppId { get; init; } = string.Empty;
    public string WechatMchId { get; init; } = string.Empty;
    public string WechatApiV3KeyMasked { get; init; } = string.Empty;
    public string WechatCertSerialMasked { get; init; } = string.Empty;
    public string WechatPrivateKeyMasked { get; init; } = string.Empty;
    public string WechatNotifyUrl { get; init; } = string.Empty;
    public string WechatGateway { get; init; } = string.Empty;
    public string WechatPlatformKeyMasked { get; init; } = string.Empty;
    public string WechatPayMode { get; init; } = string.Empty;
    public bool WechatApiV3KeySet { get; init; }
    public bool WechatPrivateKeySet { get; init; }

    public bool BankEnabled { get; init; }
    public string BankMerchantNo { get; init; } = string.Empty;
    public string BankGateway { get; init; } = string.Empty;
    public string BankSignKeyMasked { get; init; } = string.Empty;
    public string BankNotifyUrl { get; init; } = string.Empty;
    public string BankRefundUrl { get; init; } = string.Empty;
    public string BankQueryUrl { get; init; } = string.Empty;
    public string BankBalanceUrl { get; init; } = string.Empty;
    public bool BankSignKeySet { get; init; }

    public string NotifyUrl { get; init; } = string.Empty;
    public string ReturnUrl { get; init; } = string.Empty;

    public bool NotifyUrlAuto { get; init; }

    public bool ReturnUrlAuto { get; init; }

    public Dictionary<string, string> SecretSources { get; init; } = new();
}

public class SavePayConfigDto
{
    public bool? ProdEnabled { get; init; }

    public string? ProdAppId { get; init; }
    public string? ProdPid { get; init; }
    public string? ProdPrivateKey { get; init; }
    public string? ProdAlipayPublicKey { get; init; }
    public string? ProdGateway { get; init; }

    public string? SandboxAppId { get; init; }
    public string? SandboxPid { get; init; }
    public string? SandboxPrivateKey { get; init; }
    public string? SandboxAlipayPublicKey { get; init; }
    public string? SandboxGateway { get; init; }

    public bool? WechatEnabled { get; init; }
    public string? WechatAppId { get; init; }
    public string? WechatMchId { get; init; }
    public string? WechatApiV3Key { get; init; }
    public string? WechatCertSerial { get; init; }
    public string? WechatPrivateKey { get; init; }
    public string? WechatNotifyUrl { get; init; }
    public string? WechatGateway { get; init; }
    public string? WechatPlatformKey { get; init; }
    public string? WechatPayMode { get; init; }

    public bool? BankEnabled { get; init; }
    public string? BankMerchantNo { get; init; }
    public string? BankGateway { get; init; }
    public string? BankSignKey { get; init; }
    public string? BankNotifyUrl { get; init; }
    public string? BankRefundUrl { get; init; }
    public string? BankQueryUrl { get; init; }
    public string? BankBalanceUrl { get; init; }

    public string? NotifyUrl { get; init; }
    public string? ReturnUrl { get; init; }
}
