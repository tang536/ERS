using System.Data;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;

// 结算域：按实际租金 + 超时费 + 损坏费算退补差额，并维护交接单与照片。
// 补缴是否收齐由 v_settlement_bill 的 supplement_collected 统一判定。
namespace ERental.Services;

public class SettlementService(AppDbContext db, PaymentService payment, MessageService messages, SupplementService supplement,
    ImageStorage images, PointService points, LogService logs, ILogger<SettlementService> logger)
{
    private const string BizTypeSupplement = "supplement";

    private const string KeyDamageMaintThreshold = "damage_maintenance_threshold";

    private readonly AppDbContext _db = db;
    private readonly PaymentService _payment = payment;
    private readonly MessageService _messages = messages;
    private readonly SupplementService _supplement = supplement;
    private readonly ImageStorage _images = images;
    private readonly PointService _points = points;
    private readonly LogService _logs = logs;
    private readonly ILogger<SettlementService> _logger = logger;

    public async Task<SettlePageDto> GetPaged(DateTime? from, DateTime? to, int page, int pageSize, string? keyword = null)
    {
        var q = _db.SettlementBills.AsNoTracking();
        if (from is { } f) { var start = f.Date; q = q.Where(b => b.SettleTime >= start); }
        if (to is { } t) { var end = t.Date.AddDays(1); q = q.Where(b => b.SettleTime < end); }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            var raw = k.StartsWith("JS", StringComparison.OrdinalIgnoreCase) ? k[2..] : k;
            var sid = raw.Length > 0 && raw.All(char.IsDigit) && int.TryParse(raw, out var parsed) ? parsed : (int?)null;

            q = q.Where(b =>
                (b.OrderNo != null && b.OrderNo.Contains(k)) ||
                (b.VehicleNo != null && b.VehicleNo.Contains(k)) ||
                (b.CustomerName != null && b.CustomerName.Contains(k)) ||
                (sid != null && b.SettleId == sid));
        }

        var total = await CountSettlementsAsync(from, to, keyword);
        var (pageNo, size, skip, take) = Paging.Normalize(page, pageSize);
        var ordered = q.OrderByDescending(b => b.SettleTime).ThenByDescending(b => b.SettleId);
        var rows = take > 0 ? await ordered.Skip(skip).Take(take).ToListAsync() : await ordered.Take(Paging.MaxUnpagedRows).ToListAsync();

        return new SettlePageDto
        {
            Total = total,
            Page = pageNo,
            PageSize = size,
            Items = rows.Select(b => new SettleListDto
            {
                SettleId = b.SettleId,
                OrderId = b.OrderId,
                ActualRent = b.ActualRent,
                OverdueFee = b.OverdueFee,
                DamageFee = b.DamageFee,
                RefundAmount = b.RefundAmount,
                SupplementAmount = b.SupplementAmount,
                SupplementPaid = b.SupplementPaid,
                SupplementCollected = b.SupplementCollected == 1,
                SupplementChannel = b.SupplementChannel,
                SupplementPendingPayId = b.SupplementPendingPayId,
                SettleTime = b.SettleTime,
                OperatorId = b.OperatorId,
                Remark = b.Remark,
                RentalOrder = new SettleOrderBriefDto
                {
                    OrderNo = b.OrderNo,
                    VehicleNo = b.VehicleNo,
                    CustomerName = b.CustomerName,
                }
            }).ToList()
        };
    }

    // 同上：无关键词时数基表，避免对视图整体求 COUNT。
    private async Task<int> CountSettlementsAsync(DateTime? from, DateTime? to, string? keyword)
    {
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var view = _db.SettlementBills.AsNoTracking();
            if (from is { } f) view = view.Where(b => b.SettleTime >= f.Date);
            if (to is { } t) view = view.Where(b => b.SettleTime < t.Date.AddDays(1));
            var k = keyword.Trim();
            var raw = k.StartsWith("JS", StringComparison.OrdinalIgnoreCase) ? k[2..] : k;
            var sid = raw.Length > 0 && raw.All(char.IsDigit) && int.TryParse(raw, out var parsed) ? parsed : (int?)null;
            return await view.CountAsync(b =>
                (b.OrderNo != null && b.OrderNo.Contains(k)) ||
                (b.VehicleNo != null && b.VehicleNo.Contains(k)) ||
                (b.CustomerName != null && b.CustomerName.Contains(k)) ||
                (sid != null && b.SettleId == sid));
        }

        var q = _db.SettleRecords.AsNoTracking();
        if (from is { } fromDate) q = q.Where(s => s.SettleTime >= fromDate.Date);
        if (to is { } toDate) q = q.Where(s => s.SettleTime < toDate.Date.AddDays(1));
        return await q.CountAsync();
    }

    public async Task<List<HandoverDto>> ListHandovers(int orderId)
    {
        var rows = await _db.OrderHandovers.AsNoTracking()
            .Where(h => h.OrderId == orderId)
            .OrderBy(h => h.HandoverId)
            .ToListAsync();
        return rows.Select(ToHandoverDto).ToList();
    }

    public async Task<HandoverDto> SaveHandover(SaveHandoverDto dto, int operatorId)
    {
        if (!await _db.RentalOrders.AnyAsync(o => o.OrderId == dto.OrderId))
            throw new BusinessException("订单不存在，无法登记验车");

        var existing = await _db.OrderHandovers
            .FirstOrDefaultAsync(h => h.OrderId == dto.OrderId && h.Phase == dto.Phase);
        if (existing == null)
        {
            existing = OrderHandover.Create(dto.OrderId, dto.Phase, dto.BatteryLevel, dto.PhotoPaths, dto.ConditionNote, operatorId);
            _db.OrderHandovers.Add(existing);
        }
        else
        {
            var before = $"电量 {existing.BatteryLevel?.ToString() ?? "未记"}%、照片 {CountPhotos(existing.PhotoPaths)} 张";
            existing.Overwrite(dto.BatteryLevel, dto.PhotoPaths, dto.ConditionNote, operatorId);
            var after = $"电量 {dto.BatteryLevel?.ToString() ?? "未记"}%、照片 {CountPhotos(dto.PhotoPaths ?? existing.PhotoPaths)} 张";
            if (before != after)
            {
                await _db.SaveChangesAsync();
                await _logs.WriteLog(operatorId, $"覆盖订单 {dto.OrderId} 的{dto.Phase}验车：{before} → {after}", "验车审计", "成功");
                return ToHandoverDto(existing);
            }
        }
        await _db.SaveChangesAsync();
        return ToHandoverDto(existing);
    }

    private static int CountPhotos(string? paths) =>
        string.IsNullOrWhiteSpace(paths) ? 0 : paths.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;

    public async Task<string> SaveHandoverPhoto(IFormFile? file, int orderId, string? phase) =>
        await _images.SaveAsync(file, "handover", $"Handover_{orderId}_{(string.IsNullOrWhiteSpace(phase) ? "unknown" : phase)}");

    private static HandoverDto ToHandoverDto(OrderHandover h) => new()
    {
        HandoverId = h.HandoverId,
        OrderId = h.OrderId,
        Phase = h.Phase,
        BatteryLevel = h.BatteryLevel,
        Photos = string.IsNullOrWhiteSpace(h.PhotoPaths)
            ? []
            : h.PhotoPaths.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList(),
        ConditionNote = h.ConditionNote,
        OperatorId = h.OperatorId,
        CreateTime = h.CreateTime,
    };

    public async Task<List<MySettleDto>> GetMineAsync(int customerId)
    {
        return await _db.SettlementBills
            .AsNoTracking()
            .Where(b => b.CustomerId == customerId)
            .OrderByDescending(b => b.SettleTime)
            .Take(Paging.MaxUnpagedRows)
            .Select(b => new MySettleDto
            {
                SettleId = b.SettleId,
                OrderId = b.OrderId,
                OrderNo = b.OrderNo ?? "",
                VehicleNo = b.VehicleNo ?? "",
                SettleTime = b.SettleTime,
                ActualRent = b.ActualRent,
                OverdueFee = b.OverdueFee,
                DamageFee = b.DamageFee,
                RefundAmount = b.RefundAmount,
                SupplementAmount = b.SupplementAmount,
                SupplementPaid = b.SupplementPaid,
                SupplementCollected = b.SupplementCollected == 1,
                PaidChannel = b.SupplementChannel,
                PendingPayId = b.SupplementPendingPayId,
                Remark = b.Remark,
            })
            .ToListAsync();
    }

    public async Task<CreatePayResultDto> PayOnlineAsync(int settleId, int customerId, string? channelRaw)
    {
        var payId = await _supplement.EnsurePendingSupplementAsync(settleId, customerId);
        if (string.IsNullOrWhiteSpace(channelRaw)) return new CreatePayResultDto { PayId = payId };

        var r = await _supplement.PayAsync(payId, customerId, channelRaw);
        return new CreatePayResultDto
        {
            PayId = payId,
            OrderNo = r.OrderNo,
            PayType = r.PayType,
            Amount = r.Amount,
            PayUrl = r.PayUrl,
            QrCode = r.QrCode,
            PayMode = r.PayMode,
            RealPay = r.RealPay,
        };
    }

    private sealed record SettleCalc(decimal DailyRent, decimal PriceFactor, decimal HourlyRent, decimal Multiplier, int ActualHours, decimal ActualRent, int OverdueHours, decimal OverdueFee, decimal RentTotal, decimal RentDiff, decimal Refund, decimal Supplement, bool UsedSnapshot);

    private readonly record struct SettleSnapshot(int VehicleId, DateTime LeaseStart, DateTime LeaseEnd,
        decimal TotalRent, decimal Deposit, decimal RentDiscount, decimal AddonFee, decimal DiscountAmount,
        decimal? DailyRent, decimal? PriceFactor);

    private async Task<string> NextDamageWorkOrderNoAsync()
    {
        for (var i = 0; i < 5; i++)
        {
            var no = "WB" + AppClock.Now.ToString("yyyyMMddHHmmssfff");
            if (!await _db.MaintenanceOrders.AnyAsync(x => x.WorkOrderNo == no)) return no;
            await Task.Delay(2);
        }
        return "WB" + Guid.NewGuid().ToString("N")[..17];
    }

    private async Task<decimal> DamageThresholdAsync()
    {
        var cfgs = await _db.SystemConfigs.Where(c => c.ConfigKey == KeyDamageMaintThreshold).ToListAsync();
        return ConfigValue.Decimal(cfgs, KeyDamageMaintThreshold, 100m);
    }

    private async Task<SettleCalc> CalculateAsync(SettleSnapshot order, decimal damageFee)
    {
        var now = AppClock.Now;

        decimal dailyRent, priceFactor;
        var usedSnapshot = order.DailyRent.HasValue;
        if (usedSnapshot)
        {
            dailyRent = order.DailyRent!.Value;
            priceFactor = order.PriceFactor ?? 1m;
        }
        else
        {
            var (currentDaily, _, _) = await PricingResolver.ResolveHourlyAsync(_db, order.VehicleId);
            dailyRent = currentDaily;
            priceFactor = 1m;
        }

        var hourlyRent = PricingResolver.HourlyRent(dailyRent) * priceFactor;

        var normalEnd = order.LeaseEnd < now ? order.LeaseEnd : now;
        var actualHours = PricingResolver.CalcHours(order.LeaseStart, normalEnd);
        var grossRent = Math.Round(actualHours * hourlyRent * order.RentDiscount, 2);

        var originalRent = Math.Round(order.TotalRent - order.AddonFee, 2);
        var discountRatio = originalRent > 0 ? Math.Min(1m, order.DiscountAmount / originalRent) : 0m;
        var actualDiscount = Math.Round(grossRent * discountRatio, 2);
        var actualRent = Math.Round(grossRent - actualDiscount + order.AddonFee, 2);

        var overdueHours = order.LeaseEnd < now ? PricingResolver.CalcHours(order.LeaseEnd, now) : 0;
        var multiplierCfgs = await _db.SystemConfigs.Where(c => c.ConfigKey == "overdue_multiplier").ToListAsync();
        var multiplier = ConfigValue.Decimal(multiplierCfgs, "overdue_multiplier", 1.5m);
        var overdueFee = Math.Round(overdueHours * hourlyRent * multiplier, 2);

        var prepaidRent = Math.Round(order.TotalRent - order.DiscountAmount, 2);
        var (rentTotal, rentDiff, refund, supplementFee) = SettlementMath.Settle(prepaidRent, order.Deposit, damageFee, actualRent, overdueFee);

        return new SettleCalc(dailyRent, priceFactor, hourlyRent, multiplier, actualHours, actualRent, overdueHours, overdueFee, rentTotal, rentDiff, refund, supplementFee, usedSnapshot);
    }

    public async Task<SettlePreviewDto> Preview(int orderId)
    {
        var order = await _db.RentalOrders.AsNoTracking()
            .Where(o => o.OrderId == orderId)
            .Select(o => new
            {
                o.OrderId,
                o.OrderNo,
                o.Customer!.FullName,
                o.Vehicle!.VehicleNo,
                o.VehicleId,
                o.LeaseStart,
                o.LeaseEnd,
                o.TotalRent,
                o.Deposit,
                o.RentDiscount,
                o.AddonFee,
                o.DiscountAmount,
                o.DailyRent,
                o.PriceFactor,
            })
            .FirstOrDefaultAsync()
            ?? throw new BusinessException("订单不存在");

        var c = await CalculateAsync(
            new SettleSnapshot(order.VehicleId, order.LeaseStart, order.LeaseEnd, order.TotalRent, order.Deposit,
                order.RentDiscount, order.AddonFee, order.DiscountAmount, order.DailyRent, order.PriceFactor),
            0m);
        return new SettlePreviewDto
        {
            OrderId = order.OrderId,
            OrderNo = order.OrderNo,
            CustomerName = order.FullName ?? "",
            VehicleNo = order.VehicleNo ?? "",
            LeaseStart = order.LeaseStart,
            LeaseEnd = order.LeaseEnd,
            PrepaidRent = Math.Round(order.TotalRent - order.DiscountAmount, 2),
            Deposit = order.Deposit,
            DailyRent = c.DailyRent,
            PriceFactor = c.PriceFactor,
            PriceFromSnapshot = c.UsedSnapshot,
            HourlyRent = c.HourlyRent,
            Multiplier = c.Multiplier,
            IsOverdue = c.OverdueHours > 0,
            OverdueHours = c.OverdueHours,
            OverdueFee = c.OverdueFee,
            ActualRent = c.ActualRent,
            RentTotal = c.RentTotal,
            ActualHours = c.ActualHours,
            RentDiff = c.RentDiff,
            RefundAmount = c.Refund,
            DamageMaintenanceThreshold = await DamageThresholdAsync(),
            SupplementAmount = c.Supplement,
            PayType = await _payment.LatestPayTypeAsync(orderId)
        };
    }

    public sealed record SettleResult(SettleResultDto Record, string Message);

    private static SettleResultDto ToResultDto(SettleRecord s) => new()
    {
        SettleId = s.SettleId,
        OrderId = s.OrderId,
        ActualRent = s.ActualRent,
        OverdueFee = s.OverdueFee,
        DamageFee = s.DamageFee,
        RefundAmount = s.RefundAmount,
        SupplementAmount = s.SupplementAmount,
        NeedCollect = s.SupplementAmount > 0
    };

    public async Task<SettleResult> Settle(SettleOrderDto dto, int operatorId)
    {
        return await DbConcurrency.RunAsync(() => SettleOnce(dto, operatorId), _logger, "订单结算", reset: () => _db.ChangeTracker.Clear());
    }

    private async Task<SettleResult> SettleOnce(SettleOrderDto dto, int operatorId)
    {
        if (dto.DamageFee < 0) throw new BusinessException("损坏费不能为负数");

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);

            var order = await DbRowLock.LockOrderAsync(_db, dto.OrderId) ?? throw new BusinessException("订单不存在");
            if (order.OrderStatus is not ("已支付" or "租赁中")) throw new BusinessException($"订单当前状态为「{order.OrderStatus}」，不可结算" +
                                                                               "（可能已被其他同事结算或取消，请刷新后查看）");

            var c = await CalculateAsync(
                new SettleSnapshot(order.VehicleId, order.LeaseStart, order.LeaseEnd, order.TotalRent, order.Deposit,
                    order.RentDiscount, order.AddonFee, order.DiscountAmount, order.DailyRent, order.PriceFactor),
                dto.DamageFee);

            if (c.Refund > 0 && !dto.RefundConfirmed)
                throw new BusinessException($"本单应退 ¥{c.Refund:0.00}，请先确认退款去向（原路退回 / 当面现金退还）后再结算");

            var now = AppClock.Now;

            var paid = await _db.PaymentRecords.Where(p => p.OrderId == order.OrderId && (p.PayStatus == "已支付" || p.PayStatus == "部分退款")).OrderByDescending(p => p.PayId).FirstOrDefaultAsync();

            var settle = SettleRecord.Create(
                (dto.OrderId, operatorId),
                (c.ActualRent, c.OverdueFee, dto.DamageFee),
                (c.Refund, c.Supplement, dto.Remark),
                now);
            _db.SettleRecords.Add(settle);

            order.MarkReturned(now);

            if (order.EarlyReturnStatus == "待审核") order.ClearEarlyReturnFlag();

            await _db.SaveChangesAsync();

            await VehicleLeaseGuard.TryReleaseAsync(_db, order.VehicleId, order.OrderId);

            if (dto.DamageFee > 0)
            {
                var damageOrder = MaintenanceOrder.Report(
                    await NextDamageWorkOrderNoAsync(),
                    order.VehicleId,
                    "归还损坏",
                    $"归还结算 JS{settle.SettleId:D6} · 订单 {order.OrderNo}，损坏费 ¥{dto.DamageFee:0.00}"
                    + (string.IsNullOrWhiteSpace(dto.Remark) ? "" : $"；备注：{dto.Remark.Trim()}"),
                    null,
                    operatorId);
                _db.MaintenanceOrders.Add(damageOrder);
                await _db.SaveChangesAsync();

                var threshold = await DamageThresholdAsync();
                if (threshold > 0 && dto.DamageFee >= threshold
                    && !await VehicleStateGuard.TryEnterMaintenanceAsync(_db, order.VehicleId))
                {
                    _logger.LogWarning("损坏费转维保：车辆 {VehicleId} 未能进入「维保中」（已有在途工单或状态已变更）", order.VehicleId);
                }
            }

            string note;
            if (c.Supplement > 0)
            {
                var channel = string.IsNullOrWhiteSpace(dto.SupplementPayMethod) ? SupplementPayMethods.Cash : dto.SupplementPayMethod;
                note = channel switch
                {
                    SupplementPayMethods.Cash => await SettleNoteAsync(order, c, paid),
                    SupplementPayMethods.CustomerChoice => await _supplement.NotifySupplementChoiceAsync(order, c.Supplement),
                    _ => await _supplement.CreateOnlineSupplementAsync(order, c.Supplement, channel),
                };
            }
            else
            {
                note = await SettleNoteAsync(order, c, paid);
            }

            await tx.CommitAsync();

            try
            {
                await _logs.WriteLog(operatorId,
                    $"结算 JS{settle.SettleId:D6} · 订单 {order.OrderNo}：实际租金 ¥{c.ActualRent:0.00}（{c.ActualHours} 小时）、"
                    + $"逾期费 ¥{c.OverdueFee:0.00}（{c.OverdueHours} 小时×{c.Multiplier}）、损坏费 ¥{dto.DamageFee:0.00}、"
                    + $"退款 ¥{c.Refund:0.00}、补缴 ¥{c.Supplement:0.00}",
                    "结算审计", "成功");

                await _points.AwardAsync(order.CustomerId, c.RentTotal, order.OrderId);

                if (dto.DamageFee > 0 || c.OverdueFee > 0)
                {
                    var parts = new List<string>();
                    if (c.OverdueFee > 0) parts.Add($"逾期 {c.OverdueHours} 小时，逾期费 ¥{c.OverdueFee:0.00}");
                    if (dto.DamageFee > 0) parts.Add($"车辆损坏赔付 ¥{dto.DamageFee:0.00}");
                    var tail = c.Supplement > 0
                        ? $"本次需补缴 ¥{c.Supplement:0.00}"
                        : (c.Refund > 0 ? $"应退 ¥{c.Refund:0.00}" : "无需退款或补缴");
                    await _messages.SendAsync(
                        ("customer", order.CustomerId),
                        ("settle-detail", settle.SettleId.ToString()),
                        ("结算费用明细", $"订单 {order.OrderNo} 已结算：{string.Join("；", parts)}。{tail}。如对损坏费有异议，可到门店调取取车/还车验车照片核对。"),
                        ("warning", "/my-orders", false));
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "结算 {SettleId} 的审计/通知写入失败（结算本身已成功）", settle.SettleId);
            }

            return new SettleResult(ToResultDto(settle), note);
        }
        catch (DbUpdateException ex) when (DbConcurrency.IsDuplicateKey(ex))
        {
            await tx.RollbackAsync();
            _logger.LogWarning(ex, "订单 {OrderId} 重复结算被唯一索引拦截", dto.OrderId);
            throw new BusinessException("该订单已完成结算，请勿重复提交（如确需调整请走财务冲正流程）");
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    private async Task<string> SettleNoteAsync(RentalOrder order, SettleCalc c, PaymentRecord? paid)
    {
        if (c.Refund <= 0) return c.Supplement > 0 ? $"结算完成 · 顾客需补缴 ¥{c.Supplement:0.00}，请选择收款方式（现金 / 支付宝 / 微信 / 银行卡）" : "结算完成 · 无需退款或补缴";

        if (paid == null)
        {
            await _messages.SendAsync(
                ("customer", order.CustomerId),
                ("refund", order.OrderNo),
                ("结算退款通知", $"订单 {order.OrderNo} 已结算，应退 ¥{c.Refund:0.00}，前台已确认由门店当面退还，请到店领取。"));
            return $"结算完成 · 应退 ¥{c.Refund:0.00}，但无有效支付记录，请联系财务核实";
        }

        var r = await _payment.Refund(paid.PayId, c.Refund, $"订单 {order.OrderNo} 归还结算");

        var dest = r.RealMoney ? $"将按原支付渠道（{paid.PayType}）原路退回，预计到账 1-3 个工作日，请注意查收。" : $"前台已确认由门店当面退还 ¥{c.Refund:0.00}（模拟收银台未发生真实划款），请凭本单到店领取。";
        await _messages.SendAsync(
            ("customer", order.CustomerId),
            ("refund", order.OrderNo),
            ("结算退款通知", $"订单 {order.OrderNo} 已结算，应退 ¥{c.Refund:0.00}。{dest}"));

        return r.RealMoney ? $"结算完成 · 已退 ¥{c.Refund:0.00} 至原支付渠道（{paid.PayType}）" : $"结算完成 · 前台已确认当面退还 ¥{c.Refund:0.00}";
    }

    public async Task<ReconcileDto> Reconcile(DateTime startDate, DateTime endDate)
    {
        if (endDate < startDate) throw new BusinessException("结束日期不能早于开始日期");
        var end = endDate.Date.AddDays(1).AddSeconds(-1);

        var orders = await _db.RentalOrders.Where(o => o.CreateTime >= startDate.Date && o.CreateTime <= end && o.OrderStatus != "已取消").ToListAsync();

        var payments = await _db.PaymentRecords.Where(p => p.BizType == "order" && PayStatuses.MoneyArrived.Contains(p.PayStatus) && _db.RentalOrders.Any(o => o.OrderId == p.OrderId && o.CreateTime >= startDate.Date && o.CreateTime <= end && o.OrderStatus != "已取消")).ToListAsync();

        var paidSupplement = await _db.PaymentRecords.Where(p => p.BizType == BizTypeSupplement && p.PayStatus == "已支付" && _db.RentalOrders.Any(o => o.OrderId == p.OrderId && o.CreateTime >= startDate.Date && o.CreateTime <= end && o.OrderStatus != "已取消")).SumAsync(p => p.PayAmount);

        var settles = await _db.SettleRecords.Where(s => s.SettleTime >= startDate.Date && s.SettleTime <= end).ToListAsync();

        var cancelledPaid = await _db.PaymentRecords
            .Where(p => PayStatuses.MoneyArrived.Contains(p.PayStatus)
                && p.PayTime.HasValue && p.PayTime >= startDate.Date && p.PayTime <= end
                && _db.RentalOrders.Any(o => o.OrderId == p.OrderId && o.OrderStatus == "已取消"))
            .Select(p => new
            {
                Pay = p,
                OrderNo = _db.RentalOrders.Where(o => o.OrderId == p.OrderId).Select(o => o.OrderNo).FirstOrDefault() ?? ""
            })
            .ToListAsync();

        return ReconcileBuilder.Build(
            orders,
            payments,
            paidSupplement,
            cancelledPaid.Select(x => (x.Pay, x.OrderNo)),
            settles.Count,
            startDate.Date,
            endDate.Date);
    }
}
