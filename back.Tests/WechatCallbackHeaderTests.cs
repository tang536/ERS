using ERental.Services;

namespace ERental.Tests;

public class WechatCallbackHeaderTests
{
    [Fact]
    public void NotifyHeaders_MatchOfficialApiV3Names()
    {
        Assert.Equal(
            ["Wechatpay-Timestamp", "Wechatpay-Nonce", "Wechatpay-Signature", "Wechatpay-Serial"],
            WechatPayService.NotifyHeaders);
    }
}
