using System.Globalization;
using System.Security.Cryptography;
using ERental.Data;

namespace ERental.Services;

internal static class BusinessNumber
{
    public const int DefaultHexLength = 8;

    public static string New(string prefix, int hexLength = DefaultHexLength, string stampFormat = "yyyyMMddHHmmss", DateTime? stamp = null)
    {
        if (string.IsNullOrWhiteSpace(prefix)) throw new BusinessException("单号前缀不能为空");
        if (hexLength is < 4 or > 32) throw new BusinessException("随机段长度需在 4 ~ 32 之间");

        return prefix
            + (stamp ?? AppClock.Now).ToString(stampFormat, CultureInfo.InvariantCulture)
            + RandomNumberGenerator.GetHexString(hexLength);
    }

    public static string NewComposite(string prefix, string middle, string separator, int hexLength = DefaultHexLength, string stampFormat = "yyyyMMddHHmmssfff")
    {
        if (string.IsNullOrWhiteSpace(middle)) throw new BusinessException("复合单号缺少业务键");

        return prefix + separator + middle + separator
            + AppClock.Now.ToString(stampFormat, CultureInfo.InvariantCulture)
            + separator + RandomNumberGenerator.GetHexString(hexLength);
    }
}
