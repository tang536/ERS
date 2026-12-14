// 结算金额的唯一实现：net 为正表示退给顾客，为负表示需要补缴。
namespace ERental.Services;

internal static class SettlementMath
{
    public static (decimal RentTotal, decimal RentDiff, decimal Refund, decimal Supplement) Settle(decimal prepaidRent, decimal deposit, decimal damageFee, decimal actualRent, decimal overdueFee)
    {
        var rentTotal = Math.Round(actualRent + overdueFee, 2);
        var rentDiff = Math.Round(prepaidRent - rentTotal, 2);
        var net = Math.Round(rentDiff + deposit - damageFee, 2);

        return (rentTotal, rentDiff, Math.Max(0m, net), net < 0 ? -net : 0m);
    }
}
