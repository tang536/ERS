using ERental.Models;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public static class MemberDiscountLookup
{
    public static async Task<decimal> OfLevelAsync(Data.AppDbContext db, string? level)
    {
        if (string.IsNullOrWhiteSpace(level)) return 1.00m;
        return await db.MemberRights.AsNoTracking().Where(m => m.MemberLevel == level).Select(m => (decimal?)m.Discount).FirstOrDefaultAsync() ?? 1.00m;
    }

    public static async Task FillAsync(Data.AppDbContext db, IEnumerable<Customer> customers)
    {
        var list = customers.ToList();
        if (list.Count == 0) return;
        var levels = list.Select(c => c.MemberLevel).Distinct().ToList();
        var map = await db.MemberRights.AsNoTracking().Where(m => levels.Contains(m.MemberLevel)).ToDictionaryAsync(m => m.MemberLevel, m => m.Discount);
        foreach (var c in list)
            c.SetMemberDiscount(map.GetValueOrDefault(c.MemberLevel, 1.00m));
    }
}
