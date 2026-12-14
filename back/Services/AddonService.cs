using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public class AddonService(AppDbContext db, ImageStorage images)
{
    private readonly AppDbContext _db = db;
    private readonly ImageStorage _images = images;

    public sealed record AddonQuote(AddonItem Item, int Qty, decimal Amount);

    private static readonly System.Linq.Expressions.Expression<Func<AddonItem, AddonDto>> Projection = a => new AddonDto
    {
        AddonId = a.AddonId,
        Name = a.Name,
        Price = a.Price,
        Unit = a.Unit,
        Description = a.Description,
        Status = a.Status,
        SortNo = a.SortNo,
        ImageUrl = a.ImageUrl,
        StockQty = a.StockQty,
        LowStockThreshold = a.LowStockThreshold,
        LowStock = a.StockQty >= 0 && a.LowStockThreshold > 0 && a.StockQty <= a.LowStockThreshold,
    };

    public Task<List<AddonDto>> GetAllAsync(bool onlyEnabled = false)
    {
        var q = _db.AddonItems.AsNoTracking();
        if (onlyEnabled) q = q.Where(a => a.Status == "启用");
        return q.OrderBy(a => a.SortNo).ThenBy(a => a.AddonId).Take(Paging.MaxUnpagedRows).Select(Projection).ToListAsync();
    }

    public async Task<AddonDto> CreateAsync(AddonInput input)
    {
        var item = AddonItem.Create(input.Name, input.Price, input.Unit, input.Description, input.SortNo,
            input.StockQty, input.LowStockThreshold);
        item.SetImage(input.ImageUrl);
        _db.AddonItems.Add(item);
        await _db.SaveChangesAsync();
        return await _db.AddonItems.AsNoTracking().Where(a => a.AddonId == item.AddonId).Select(Projection).FirstAsync();
    }

    public async Task<AddonDto> UpdateAsync(int addonId, AddonInput input)
    {
        var item = await _db.AddonItems.FindAsync(addonId) ?? throw new BusinessException("增值服务不存在");
        var oldImage = item.ImageUrl;
        item.Update(input.Name, input.Price, input.Unit, input.Description, input.SortNo,
            input.StockQty, input.LowStockThreshold);
        item.SetImage(input.ImageUrl);
        await _db.SaveChangesAsync();
        if (!string.Equals(oldImage, item.ImageUrl, StringComparison.OrdinalIgnoreCase)) _images.Delete(oldImage);
        return await _db.AddonItems.AsNoTracking().Where(a => a.AddonId == addonId).Select(Projection).FirstAsync();
    }

    public Task<string> SaveImageAsync(IFormFile file) => _images.SaveAsync(file, "addon", "addon");

    public async Task SetStatusAsync(int addonId, string status)
    {
        var item = await _db.AddonItems.FindAsync(addonId) ?? throw new BusinessException("增值服务不存在");
        item.SetStatus(status);
        await _db.SaveChangesAsync();
    }

    public async Task<(List<AddonQuote> Quotes, decimal Total)> QuoteAsync(IEnumerable<int>? addonIds, int billableDays)
    {
        var ids = (addonIds ?? []).Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0) return ([], 0m);

        var items = await _db.AddonItems.AsNoTracking().Where(a => ids.Contains(a.AddonId)).ToListAsync();
        if (items.Count != ids.Count) throw new BusinessException("部分增值服务不存在，请刷新后重新选择");
        if (items.Any(a => a.Status != "启用")) throw new BusinessException("所选增值服务已下架，请刷新后重新选择");

        var quotes = items.Select(a => new AddonQuote(a, a.IsDaily ? Math.Max(1, billableDays) : 1, a.AmountFor(billableDays))).ToList();
        return (quotes, Math.Round(quotes.Sum(q => q.Amount), 2));
    }

    public IEnumerable<OrderAddon> Snapshot(int orderId, IReadOnlyCollection<AddonQuote> quotes) =>
        quotes.Select(q => OrderAddon.Snapshot(orderId, q.Item, q.Qty));

    public async Task ConsumeAsync(IEnumerable<AddonQuote> quotes)
    {
        var ids = quotes.Select(q => q.Item.AddonId).Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0) return;
        var items = await _db.AddonItems.Where(a => ids.Contains(a.AddonId)).ToListAsync();
        foreach (var item in items) item.ConsumeOne();
    }

    public async Task RestoreCancelledAsync()
    {
        var rows = await (from a in _db.OrderAddons
                          join o in _db.RentalOrders on a.OrderId equals o.OrderId
                          where o.OrderStatus == "已取消" && !a.StockRestored
                          select a).Take(Paging.MaxUnpagedRows).ToListAsync();
        if (rows.Count == 0) return;

        var ids = rows.Select(a => a.AddonId).Distinct().ToList();
        var items = await _db.AddonItems.Where(a => ids.Contains(a.AddonId)).ToDictionaryAsync(a => a.AddonId);
        foreach (var row in rows)
        {
            if (items.TryGetValue(row.AddonId, out var item)) item.RestoreOne();
            row.MarkStockRestored();
        }
        await _db.SaveChangesAsync();
    }

    public Task<List<OrderAddonDto>> OfOrderAsync(int orderId) =>
        _db.OrderAddons.AsNoTracking().Where(a => a.OrderId == orderId)
            .OrderBy(a => a.Id)
            .Select(a => new OrderAddonDto { Name = a.Name, Unit = a.Unit, Price = a.Price, Qty = a.Qty, Amount = a.Amount })
            .ToListAsync();
}
