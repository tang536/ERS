using System.Data;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public class PointService(AppDbContext db, ILogger<PointService> logger)
{
    public const int PointsPerYuan = 100;
    public const decimal MaxRedeemRatio = 0.10m;

    private readonly AppDbContext _db = db;
    private readonly ILogger<PointService> _logger = logger;

    public static int MaxUsablePoints(int balance, decimal rent) =>
        Math.Max(0, Math.Min(balance, (int)Math.Floor(rent * MaxRedeemRatio * PointsPerYuan)));

    public static decimal AmountOf(int points) => Math.Round(points / (decimal)PointsPerYuan, 2);

    public async Task<PointSummaryDto> GetSummaryAsync(int customerId, decimal? rent = null)
    {
        var balance = await _db.Customers.AsNoTracking().Where(c => c.CustomerId == customerId).Select(c => c.Points).FirstOrDefaultAsync();
        var logs = await _db.PointLogs.AsNoTracking().Where(p => p.CustomerId == customerId)
            .OrderByDescending(p => p.Id).Take(50)
            .Select(p => new PointLogDto
            {
                ChangeAmount = p.ChangeAmount,
                Balance = p.Balance,
                Source = p.Source,
                Remark = p.Remark,
                OrderId = p.OrderId,
                CreateTime = p.CreateTime,
            }).ToListAsync();

        var maxPoints = rent.HasValue ? MaxUsablePoints(balance, rent.Value) : balance;
        return new PointSummaryDto
        {
            Balance = balance,
            MaxRedeem = maxPoints,
            MaxRedeemAmount = AmountOf(maxPoints),
            Logs = logs,
        };
    }

    public async Task<PointRedeemPreviewDto> PreviewAsync(int customerId, decimal rent)
    {
        var balance = await _db.Customers.AsNoTracking().Where(c => c.CustomerId == customerId).Select(c => c.Points).FirstOrDefaultAsync();
        var max = MaxUsablePoints(balance, rent);
        return new PointRedeemPreviewDto { Points = 0, Amount = 0m, MaxPoints = max, MaxAmount = AmountOf(max) };
    }

    public async Task<(int Points, decimal Amount)> ValidateAsync(int customerId, int points, decimal rent)
    {
        if (points <= 0) return (0, 0m);
        var balance = await _db.Customers.AsNoTracking().Where(c => c.CustomerId == customerId).Select(c => c.Points).FirstOrDefaultAsync();
        var max = MaxUsablePoints(balance, rent);
        if (points > max) throw new BusinessException($"本单最多可用 {max} 积分（余额 {balance} 分，单笔最多抵租金 10%）");
        return (points, AmountOf(points));
    }

    public async Task DeductAsync(int customerId, int points, int orderId)
    {
        if (points <= 0) return;
        var affected = await _db.Customers
            .Where(c => c.CustomerId == customerId && c.Points >= points)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Points, c => c.Points - points));
        if (affected == 0) throw new BusinessException("积分不足，请重新选择抵扣数量");

        var balance = await _db.Customers.AsNoTracking().Where(c => c.CustomerId == customerId).Select(c => c.Points).FirstAsync();
        _db.PointLogs.Add(PointLog.Create(customerId, -points, balance, PointLog.SourceRedeem, orderId, "下单抵扣租金"));
        await _db.SaveChangesAsync();
    }

    public async Task AwardAsync(int customerId, decimal paidRent, int orderId)
    {
        var points = (int)Math.Floor(Math.Max(0m, paidRent));
        if (points <= 0) return;

        await _db.Customers.Where(c => c.CustomerId == customerId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Points, c => c.Points + points));
        var balance = await _db.Customers.AsNoTracking().Where(c => c.CustomerId == customerId).Select(c => c.Points).FirstAsync();
        _db.PointLogs.Add(PointLog.Create(customerId, points, balance, PointLog.SourceSettle, orderId, $"订单结算实付 ¥{paidRent:0.00}"));
        await _db.SaveChangesAsync();

        await AutoUpgradeAsync(customerId);
    }

    public async Task RefundByOrderAsync(int orderId)
    {
        if (await _db.PointLogs.AnyAsync(p => p.OrderId == orderId && p.Source == PointLog.SourceRefund)) return;

        var used = await _db.PointLogs.AsNoTracking()
            .Where(p => p.OrderId == orderId && p.Source == PointLog.SourceRedeem)
            .SumAsync(p => -p.ChangeAmount);
        if (used <= 0) return;

        var customerId = await _db.PointLogs.AsNoTracking()
            .Where(p => p.OrderId == orderId && p.Source == PointLog.SourceRedeem)
            .Select(p => p.CustomerId).FirstAsync();

        await RefundCoreAsync(customerId, orderId, used);
    }

    public async Task RefundCancelledAsync()
    {
        var rows = await _db.PointLogs.AsNoTracking()
            .Where(p => p.Source == PointLog.SourceRedeem && p.OrderId != null
                        && _db.RentalOrders.Any(o => o.OrderId == p.OrderId && o.OrderStatus == "已取消")
                        && !_db.PointLogs.Any(q => q.OrderId == p.OrderId && q.Source == PointLog.SourceRefund))
            .Select(p => new { p.CustomerId, OrderId = p.OrderId!.Value, Points = -p.ChangeAmount })
            .Take(Paging.MaxUnpagedRows)
            .ToListAsync();

        foreach (var row in rows)
        {
            if (row.Points > 0) await RefundCoreAsync(row.CustomerId, row.OrderId, row.Points);
        }
    }

    private async Task RefundCoreAsync(int customerId, int orderId, int points)
    {
        var ownsTx = _db.Database.CurrentTransaction == null;
        await using var tx = ownsTx ? await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted) : null;
        try
        {
            if (ownsTx) await DbRowLock.PrepareAsync(_db);

            if (await DbRowLock.LockCustomerAsync(_db, customerId) == null) return;
            if (await _db.PointLogs.AnyAsync(p => p.OrderId == orderId && p.Source == PointLog.SourceRefund))
            {
                if (tx != null) await tx.CommitAsync();
                return;
            }

            await _db.Customers.Where(c => c.CustomerId == customerId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Points, c => c.Points + points));
            var balance = await _db.Customers.AsNoTracking().Where(c => c.CustomerId == customerId).Select(c => c.Points).FirstAsync();
            _db.PointLogs.Add(PointLog.Create(customerId, points, balance, PointLog.SourceRefund, orderId, "订单取消退回抵扣积分"));
            await _db.SaveChangesAsync();

            if (tx != null) await tx.CommitAsync();
        }
        catch (DbUpdateException ex) when (ownsTx && DbConcurrency.IsDuplicateKey(ex))
        {
            if (tx != null) await tx.RollbackAsync();
            _logger.LogInformation(ex, "订单 {OrderId} 的抵扣积分已由并发请求退回，本次忽略", orderId);
        }
        catch
        {
            if (tx != null) await tx.RollbackAsync();
            throw;
        }
    }

    private async Task AutoUpgradeAsync(int customerId)
    {
        var customer = await _db.Customers.AsNoTracking().Where(c => c.CustomerId == customerId)
            .Select(c => new { c.MemberLevel }).FirstOrDefaultAsync();
        if (customer == null) return;

        var completed = await _db.RentalOrders.CountAsync(o => o.CustomerId == customerId && o.OrderStatus == "已完结");
        var target = await _db.MemberRights.AsNoTracking()
            .Where(r => r.MinRentCount != null && r.MinRentCount <= completed && r.MemberLevel != customer.MemberLevel)
            .OrderBy(r => r.Discount).ThenByDescending(r => r.MinRentCount)
            .FirstOrDefaultAsync();
        if (target == null) return;

        var currentDiscount = await MemberDiscountLookup.OfLevelAsync(_db, customer.MemberLevel);
        if (target.Discount >= currentDiscount) return;

        await _db.Customers.Where(c => c.CustomerId == customerId).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.MemberLevel, target.MemberLevel));
        _logger.LogInformation("顾客 {CustomerId} 完成 {Count} 单，自动升级为 {Level}", customerId, completed, target.MemberLevel);
    }
}
