using ERental.Data;
using Microsoft.EntityFrameworkCore;

// 定价解析：车辆日租金优先，为空回退 system_config，再回退常量默认值；
// 计费小时数向上取整且至少 1 小时。
namespace ERental.Services;

internal static class PricingResolver
{
    public const decimal FallbackDailyRent = 30m;
    public const decimal FallbackDeposit = 500m;

    private const int HoursPerDay = 24;

    public static decimal HourlyRent(decimal dailyRent) => Math.Round(dailyRent / HoursPerDay, 2);

    public static int CalcHours(DateTime start, DateTime end)
    {
        var hours = (int)Math.Ceiling((end - start).TotalHours);
        return hours < 1 ? 1 : hours;
    }

    private static async Task<(decimal DailyRent, decimal Deposit)> ResolveAsync(AppDbContext db, int? vehicleId)
    {
        decimal? vehicleRent = null, vehicleDeposit = null;

        if (vehicleId.HasValue)
        {
            var v = await db.Vehicles.AsNoTracking().Where(x => x.VehicleId == vehicleId.Value).Select(x => new { x.DailyRent, x.Deposit }).FirstOrDefaultAsync();
            if (v != null)
            {
                vehicleRent = v.DailyRent;
                vehicleDeposit = v.Deposit;
            }
        }

        decimal globalRent = FallbackDailyRent, globalDeposit = FallbackDeposit;
        if (vehicleRent == null || vehicleDeposit == null)
        {
            var cfgs = await db.SystemConfigs.Where(c => c.ConfigKey == "daily_rent" || c.ConfigKey == "deposit").ToListAsync();
            globalRent = ConfigValue.Decimal(cfgs, "daily_rent", FallbackDailyRent);
            globalDeposit = ConfigValue.Decimal(cfgs, "deposit", FallbackDeposit);
        }

        return (vehicleRent ?? globalRent, vehicleDeposit ?? globalDeposit);
    }

    public static async Task<(decimal DailyRent, decimal HourlyRent, decimal Deposit)> ResolveHourlyAsync(AppDbContext db, int? vehicleId)
    {
        var (dailyRent, deposit) = await ResolveAsync(db, vehicleId);
        return (dailyRent, HourlyRent(dailyRent), deposit);
    }
}
