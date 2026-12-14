namespace ERental.Services;

internal static class RefundKey
{
    public static string For(int payId, decimal cumulativeAmount)
    {
        var cents = (int)decimal.Round(cumulativeAmount * 100m, 0, MidpointRounding.AwayFromZero);
        return $"{payId}R{cents}";
    }
}
