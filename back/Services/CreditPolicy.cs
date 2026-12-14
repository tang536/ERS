using ERental.Data;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public sealed record CreditVerdict(
    int OverdueCount,
    decimal DamageTotal,
    int UnpaidSupplementCount,
    decimal DepositMultiplier,
    int MaxLeaseDays,
    string? BlockReason,
    string? Note)
{
    public decimal ApplyToDeposit(decimal deposit) =>
        DepositMultiplier == 1m ? deposit : Math.Round(deposit * DepositMultiplier, 2);

    public static CreditVerdict Clean => new(0, 0m, 0, 1m, 0, null, null);
}

public class CreditPolicy(AppDbContext db)
{
    private const string KeyMultiplier = "credit_deposit_multiplier";

    private const string KeyOverdueThreshold = "credit_overdue_threshold";

    private const string KeyMaxLeaseDays = "credit_max_lease_days";

    private const decimal DamageRiskLine = 300m;

    private readonly AppDbContext _db = db;

    public async Task<CreditVerdict> EvaluateAsync(int customerId)
    {
        if (customerId <= 0) return CreditVerdict.Clean;

        var bills = await _db.SettlementBills.AsNoTracking()
            .Where(b => b.CustomerId == customerId)
            .Select(b => new { b.OverdueFee, b.DamageFee, b.SupplementAmount, b.SupplementCollected })
            .ToListAsync();

        var overdue = bills.Count(b => b.OverdueFee > 0);
        var damage = bills.Sum(b => b.DamageFee);
        var unpaid = bills.Count(b => b.SupplementAmount > 0 && b.SupplementCollected != 1);

        var keys = new[] { KeyMultiplier, KeyOverdueThreshold, KeyMaxLeaseDays };
        var cfgs = await _db.SystemConfigs.Where(c => keys.Contains(c.ConfigKey)).ToListAsync();
        var multiplier = ConfigValue.Decimal(cfgs, KeyMultiplier, 2m);
        var threshold = ConfigValue.Int(cfgs, KeyOverdueThreshold, 3);
        var maxDays = ConfigValue.Int(cfgs, KeyMaxLeaseDays, 7);

        if (unpaid > 0)
        {
            return new CreditVerdict(overdue, damage, unpaid, 1m, 0,
                $"有 {unpaid} 笔补缴款未结清，请先结清后再开单", null);
        }

        var riskyByOverdue = threshold > 0 && overdue >= threshold;
        var riskyByDamage = damage >= DamageRiskLine;
        if (riskyByOverdue || riskyByDamage)
        {
            var note = $"根据信用记录，押金按 {multiplier:0.##} 倍收取";
            if (maxDays > 0) note += $"，单次租期不超过 {maxDays} 天";
            return new CreditVerdict(overdue, damage, unpaid, multiplier,
                maxDays > 0 ? maxDays : 0, null, note);
        }

        return new CreditVerdict(overdue, damage, unpaid, 1m, 0, null, null);
    }
}
