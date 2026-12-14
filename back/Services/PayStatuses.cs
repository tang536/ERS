namespace ERental.Services;

internal static class PayStatuses
{
    public static string[] MoneyArrived { get; } = ["已支付", "部分退款", "已退款"];

    public const string ChannelPlaceholder = "待定";

    public static bool IsMoneyArrived(string? status) => status is "已支付" or "部分退款" or "已退款";
}
