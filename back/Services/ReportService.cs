using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public class ReportService(AppDbContext db, MessageService messages) : INotificationSource
{
    private const string DateFormatDay = "yyyy-MM-dd";

    private const string DateFormatMonth = "yyyy-MM";

    private const string AlertTypeMaintenance = "maintenance";

    private readonly AppDbContext _db = db;
    private readonly MessageService _messages = messages;

    public async Task<VisualReport> GetDashboard(DateTime? from = null, DateTime? to = null)
    {
        var today = AppClock.Now.Date;
        var tomorrow = today.AddDays(1);
        var now = AppClock.Now;
        var soon = now.AddHours(24);

        var (rangeFrom, rangeTo, hasRange) = ResolveDateRange(from, to);

        var payQ = _db.PaymentRecords.Where(p => PayStatuses.MoneyArrived.Contains(p.PayStatus));
        var orderQ = _db.RentalOrders.AsQueryable();
        if (hasRange)
        {
            payQ = payQ.Where(p => p.PayTime.HasValue && p.PayTime >= rangeFrom && p.PayTime < rangeTo);
            orderQ = orderQ.Where(o => o.CreateTime >= rangeFrom && o.CreateTime < rangeTo);
        }

        var monthlyRevenue = new Dictionary<string, decimal>();
        var orderTrend = new Dictionary<string, int>();

        if (hasRange)
        {
            var days = (int)(rangeTo!.Value.Date - rangeFrom!.Value.Date).TotalDays;
            if (days <= 31) await FillDailyTrendAsync(rangeFrom.Value.Date, rangeTo.Value.Date, monthlyRevenue, orderTrend);
            else await FillMonthlyTrendAsync(rangeFrom.Value.Date, rangeTo.Value.Date, monthlyRevenue, orderTrend);
        }
        else
        {
            await FillDailyTrendAsync(AppClock.Now.AddDays(-6).Date, AppClock.Now.Date.AddDays(1), monthlyRevenue, orderTrend);
        }

        var vehicleStatusStats = await _db.Vehicles
            .GroupBy(v => v.VehicleStatus).ToDictionaryAsync(g => g.Key, g => g.Count());

        var draft = new VisualReport
        {
            TotalRevenue = await payQ.SumAsync(p => p.PayAmount - p.RefundAmount),
            TotalOrders = await orderQ.CountAsync(),
            TotalCustomers = await _db.Customers.CountAsync(),
            TotalMaintenanceFee = await _db.MaintenanceOrders.Where(m => m.Status == "已完成").SumAsync(m => m.MaintainFee),
            VehicleStatusStats = vehicleStatusStats,
            OrderStatusStats = await orderQ.GroupBy(o => o.OrderStatus).ToDictionaryAsync(g => g.Key, g => g.Count()),

            TodayRevenue = await _db.PaymentRecords.Where(p => PayStatuses.MoneyArrived.Contains(p.PayStatus) && p.PayTime.HasValue && p.PayTime >= today && p.PayTime < tomorrow).SumAsync(p => p.PayAmount - p.RefundAmount),
            TodayOrders = await _db.RentalOrders.CountAsync(o => o.CreateTime >= today && o.CreateTime < tomorrow),
            RentedCount = vehicleStatusStats.GetValueOrDefault("在租"),
            FreeCount = vehicleStatusStats.GetValueOrDefault("空闲"),
            ActiveOrderCount = await _db.RentalOrders.CountAsync(o => o.OrderStatus == "已支付" || o.OrderStatus == "租赁中"),
            OverdueCount = await _db.RentalOrders.CountAsync(o => o.LeaseEnd < now && o.OrderStatus != "已完结" && o.OrderStatus != "已取消"),
            ExpiringCount = await _db.RentalOrders.CountAsync(o => o.LeaseEnd >= now && o.LeaseEnd <= soon && o.OrderStatus != "已完结" && o.OrderStatus != "已取消"),
            PendingPayCount = await _db.RentalOrders.CountAsync(o => o.OrderStatus == "待支付"),
            MaintenanceCount = vehicleStatusStats.GetValueOrDefault("维保"),
            IncompleteProfileCount = await _db.Customers.CountAsync(c => c.IdCard == null || c.IdCard == "" || c.ContactPhone == null || c.ContactPhone == ""),
            MaintenanceDueCount = (await GetMaintenanceDueAsync()).Count,
            MonthlyRevenue = monthlyRevenue,
            OrderTrend = orderTrend
        };

        var metrics = await ComputeOperationMetrics(orderQ, draft);
        return draft with
        {
            TotalVehicleCount = metrics.TotalVehicleCount,
            RentedVehicleCount = metrics.RentedVehicleCount,
            VehicleUsageRate = metrics.VehicleUsageRate,
            AvgRentHours = metrics.AvgRentHours,
            RevenuePerVehicle = metrics.RevenuePerVehicle,
            CancelRate = metrics.CancelRate
        };
    }

    private static async Task<OperationMetrics> ComputeOperationMetrics(IQueryable<RentalOrder> orderQ, VisualReport report)
    {
        var orders = await orderQ.Select(o => new { o.OrderStatus, o.VehicleId, o.LeaseStart, o.LeaseEnd }).ToListAsync();

        var totalVehicleCount = report.VehicleStatusStats?.Values.Sum() ?? 0;

        var rentedVehicleCount = orders.Select(x => x.VehicleId).Distinct().Count();
        var vehicleUsageRate = totalVehicleCount == 0 ? 0m : Math.Round(rentedVehicleCount * 100m / totalVehicleCount, 1);

        var statusTotal = report.OrderStatusStats?.Values.Sum() ?? 0;
        var canceled = report.OrderStatusStats?.GetValueOrDefault("已取消") ?? 0;
        var cancelRate = statusTotal == 0 ? 0m : Math.Round(canceled * 100m / statusTotal, 1);

        var durations = orders.Where(x => x.LeaseEnd > x.LeaseStart).Select(x => (x.LeaseEnd - x.LeaseStart).TotalHours).ToList();
        var avgRentHours = durations.Count == 0 ? 0m : Math.Round((decimal)durations.Average(), 1);

        var revenuePerVehicle = totalVehicleCount == 0 ? 0m : Math.Round(report.TotalRevenue / totalVehicleCount, 2);

        return new OperationMetrics(totalVehicleCount, rentedVehicleCount, vehicleUsageRate, avgRentHours, revenuePerVehicle, cancelRate);
    }

    private sealed record OperationMetrics(
        int TotalVehicleCount,
        int RentedVehicleCount,
        decimal VehicleUsageRate,
        decimal AvgRentHours,
        decimal RevenuePerVehicle,
        decimal CancelRate);

    public const string DimTime = "time";
    public const string DimOrder = "order";
    public const string DimMerchant = "merchant";

    public async Task<FinanceDrillDto> GetFinanceDrillAsync(DateTime? from, DateTime? to, string? dim)
    {
        var dimension = NormalizeDimension(dim);

        var (rangeFrom, rangeTo, hasRange) = ResolveDateRange(from, to);

        var payQ = _db.PaymentRecords.Where(p => p.BizType == "order" && PayStatuses.MoneyArrived.Contains(p.PayStatus) && p.PayTime.HasValue);
        var orderQ = _db.RentalOrders.AsQueryable();
        if (hasRange)
        {
            payQ = payQ.Where(p => p.PayTime >= rangeFrom && p.PayTime < rangeTo);
            orderQ = orderQ.Where(o => o.CreateTime >= rangeFrom && o.CreateTime < rangeTo);
        }

        var pays = await payQ.ToListAsync();
        var orders = await orderQ.ToListAsync();
        var orderExtras = dimension == DimOrder
            ? await LoadOrderExtrasAsync(orderQ)
            : new Dictionary<int, (string Customer, string Vehicle, string Status)>();

        var dto = new FinanceDrillDto
        {
            Dimension = dimension,
            DimensionName = DimensionDisplayName(dimension),
            From = from?.Date.ToString(DateFormatDay) ?? "",
            To = to?.Date.ToString(DateFormatDay) ?? "",
            TotalReceived = pays.Sum(p => p.PayAmount),
            TotalRefund = pays.Sum(p => p.RefundAmount),
            PayCount = pays.Count,
            OrderCount = orders.Count,
            TotalRent = orders.Sum(o => o.TotalRent),
            TotalDeposit = orders.Sum(o => o.Deposit)
        };
        dto.NetIncome = Math.Round(dto.TotalReceived - dto.TotalRefund, 2);

        var payByOrder = AggregatePayByOrder(pays);

        switch (dimension)
        {
            case DimOrder:
                dto.Columns = ["订单号", "客户 / 车辆 / 状态", "应收租金", "应收押金", "实收", "退款", "净额"];
                dto.Rows = BuildOrderDrillRows(orders, payByOrder, orderExtras);
                break;

            case DimMerchant:
                dto.Columns = ["收单渠道", "关联订单", "支付笔数", "实收", "退款", "净额", "占比"];
                dto.Rows = BuildMerchantDrillRows(pays, dto.TotalReceived);
                break;

            default:
                var (timeColumns, timeRows) = BuildTimeDrillSection(pays, hasRange, rangeFrom, rangeTo);
                dto.Columns = timeColumns;
                dto.Rows = timeRows;
                break;
        }

        return dto;
    }

    private static string NormalizeDimension(string? dim)
    {
        var dimension = (dim ?? DimTime).Trim().ToLowerInvariant();
        return dimension is DimTime or DimOrder or DimMerchant ? dimension : DimTime;
    }

    private static (DateTime? From, DateTime? To, bool HasRange) ResolveDateRange(DateTime? from, DateTime? to)
    {
        var rangeFrom = from?.Date;
        var rangeTo = to?.Date.AddDays(1);
        return (rangeFrom, rangeTo, rangeFrom.HasValue && rangeTo.HasValue);
    }

    private static string DimensionDisplayName(string dimension) => dimension switch
    {
        DimOrder => "按订单",
        DimMerchant => "按商户（收单渠道）",
        _ => "按时间"
    };

    private static async Task<Dictionary<int, (string Customer, string Vehicle, string Status)>> LoadOrderExtrasAsync(IQueryable<RentalOrder> orderQ)
    {
        var extra = await orderQ.Select(o => new
        {
            o.OrderId,
            o.OrderNo,
            o.OrderStatus,
            Customer = o.Customer != null ? o.Customer.FullName : "",
            Vehicle = o.Vehicle != null ? o.Vehicle.VehicleNo : ""
        })
            .ToListAsync();

        var orderExtras = new Dictionary<int, (string Customer, string Vehicle, string Status)>();
        foreach (var x in extra)
            orderExtras[x.OrderId] = (x.Customer, x.Vehicle, x.OrderStatus);
        return orderExtras;
    }

    private static Dictionary<int, PayAgg> AggregatePayByOrder(List<PaymentRecord> pays) =>
        pays.GroupBy(p => p.OrderId)
            .ToDictionary(g => g.Key, g => new PayAgg
            {
                Received = g.Sum(x => x.PayAmount),
                Refund = g.Sum(x => x.RefundAmount)
            });

    private static List<DrillRowDto> BuildOrderDrillRows(
        List<RentalOrder> orders,
        Dictionary<int, PayAgg> payByOrder,
        Dictionary<int, (string Customer, string Vehicle, string Status)> orderExtras)
    {
        var rows = new List<DrillRowDto>();
        foreach (var o in orders.OrderByDescending(o => o.CreateTime))
        {
            var got = payByOrder.TryGetValue(o.OrderId, out var v) ? v : new PayAgg();
            orderExtras.TryGetValue(o.OrderId, out var ex);
            rows.Add(new DrillRowDto
            {
                Key = o.OrderNo,
                Label = o.OrderNo,
                OrderCount = 1,
                PayCount = got.Received > 0 ? 1 : 0,
                Rent = o.TotalRent,
                Deposit = o.Deposit,
                Received = got.Received,
                Refund = got.Refund,
                Net = Math.Round(got.Received - got.Refund, 2),
                Ext = $"{ex.Customer} / {ex.Vehicle} / {ex.Status}"
            });
        }
        return rows;
    }

    private static List<DrillRowDto> BuildMerchantDrillRows(List<PaymentRecord> pays, decimal totalReceived)
    {
        var rows = new List<DrillRowDto>();
        var byChannel = pays.GroupBy(p => string.IsNullOrWhiteSpace(p.PayType) ? "未标注" : p.PayType);
        foreach (var g in byChannel.OrderByDescending(g => g.Sum(x => x.PayAmount)))
        {
            var recv = g.Sum(x => x.PayAmount);
            var refund = g.Sum(x => x.RefundAmount);
            rows.Add(new DrillRowDto
            {
                Key = g.Key,
                Label = g.Key,
                PayCount = g.Count(),
                OrderCount = g.Select(x => x.OrderId).Distinct().Count(),
                Received = recv,
                Refund = refund,
                Net = Math.Round(recv - refund, 2),
                Share = totalReceived == 0 ? 0 : Math.Round(recv * 100m / totalReceived, 1)
            });
        }
        return rows;
    }

    private static (List<string> Columns, List<DrillRowDto> Rows) BuildTimeDrillSection(List<PaymentRecord> pays, bool hasRange, DateTime? rangeFrom, DateTime? rangeTo)
    {
        var spanDays = hasRange ? (int)(rangeTo!.Value.Date - rangeFrom!.Value.Date).TotalDays : 7;
        var byMonth = spanDays > 31;
        var buckets = pays
            .GroupBy(p => byMonth ? p.PayTime!.Value.ToString(DateFormatMonth) : p.PayTime!.Value.ToString("MM-dd"))
            .OrderBy(g => g.Key);

        var rows = new List<DrillRowDto>();
        foreach (var g in buckets)
        {
            var recv = g.Sum(x => x.PayAmount);
            var refund = g.Sum(x => x.RefundAmount);
            rows.Add(new DrillRowDto
            {
                Key = g.Key,
                Label = g.Key,
                PayCount = g.Count(),
                OrderCount = g.Select(x => x.OrderId).Distinct().Count(),
                Received = recv,
                Refund = refund,
                Net = Math.Round(recv - refund, 2)
            });
        }

        List<string> columns = [byMonth ? "月份" : "日期", "关联订单", "支付笔数", "实收", "退款", "净额"];
        return (columns, rows);
    }

    private sealed class PayAgg
    {
        public decimal Received { get; init; }
        public decimal Refund { get; init; }
    }

    public async Task SyncAsync(string receiverType, int receiverId)
    {
        if (receiverType != "staff") return;

        var alerts = await BuildNotifications();
        var liveGlobal = new HashSet<string>();
        foreach (var a in alerts)
        {
            var (refType, refId) = SplitAlertId(a.Id);
            if (GlobalAlertTypes.Contains(refType)) liveGlobal.Add(refType);
            await _messages.SendAsync(
                ("staff", receiverId),
                (refType, refId),
                (a.Title, a.Description),
                (a.Level, a.Link, true));
        }

        var liveKeys = await AlertLiveKeysAsync(liveGlobal);

        var realtimeRows = await _db.Messages.AsNoTracking().Where(m => m.ReceiverType == "staff" && m.ReceiverId == receiverId && RealtimeAlertTypes.Contains(m.RefType)).Select(m => new { m.MessageId, m.RefType, m.RefId }).ToListAsync();

        var deadIds = realtimeRows.Where(m => !liveKeys.Contains(AlertKey(m.RefType, m.RefId))).Select(m => m.MessageId).ToList();

        if (deadIds.Count > 0)
        {
            await _db.Messages.Where(m => deadIds.Contains(m.MessageId)).ExecuteDeleteAsync();
        }
    }

    private const string GlobalRefId = "global";

    private static string AlertKey(string? refType, string? refId) => $"{refType}-{refId ?? string.Empty}";

    private async Task<HashSet<string>> AlertLiveKeysAsync(HashSet<string> liveGlobal)
    {
        var now = AppClock.Now;
        var soon = now.AddHours(24);
        var live = new HashSet<string>();

        var orders = await _db.RentalOrders.AsNoTracking().Where(o => o.OrderStatus != "已完结" && o.OrderStatus != "已取消").Select(o => new { o.OrderId, o.LeaseEnd, o.OrderStatus }).ToListAsync();

        foreach (var o in orders)
        {
            var id = o.OrderId.ToString();
            if (o.LeaseEnd < now) live.Add(AlertKey("overdue", id));
            else if (o.LeaseEnd <= soon) live.Add(AlertKey("expiring", id));
            if (o.OrderStatus == "待支付") live.Add(AlertKey("pending", id));
        }

        foreach (var t in liveGlobal) live.Add(AlertKey(t, GlobalRefId));
        return live;
    }

    private static readonly HashSet<string> GlobalAlertTypes = [AlertTypeMaintenance, "maintain_due", "profile_incomplete"];

    private static readonly HashSet<string> RealtimeAlertTypes = ["overdue", "expiring", "pending", AlertTypeMaintenance, "maintain_due", "profile_incomplete"];

    private static (string RefType, string RefId) SplitAlertId(string id) => id switch
    {
        AlertTypeMaintenance => (AlertTypeMaintenance, GlobalRefId),
        "profile-incomplete" => ("profile_incomplete", GlobalRefId),
        "maintain-due" => ("maintain_due", GlobalRefId),
        _ => SplitPrefixedId(id)
    };

    private static (string RefType, string RefId) SplitPrefixedId(string id)
    {
        var i = id.IndexOf('-');
        return i > 0 ? (id[..i], id[(i + 1)..]) : (id, "");
    }

    private async Task<List<NotificationDto>> BuildNotifications()
    {
        var now = AppClock.Now;
        var list = new List<NotificationDto>();

        list.AddRange(await BuildOverdueNotificationsAsync(now));
        list.AddRange(await BuildExpiringNotificationsAsync(now));
        list.AddRange(await BuildPendingNotificationsAsync());

        var maintaining = await BuildMaintainingNotificationAsync(now);
        if (maintaining != null) list.Add(maintaining);
        var incomplete = await BuildIncompleteProfileNotificationAsync(now);
        if (incomplete != null) list.Add(incomplete);
        var maintainDue = await BuildMaintenanceDueNotificationAsync(now);
        if (maintainDue != null) list.Add(maintainDue);

        return [.. list.OrderByDescending(n => n.Time)];
    }

    private async Task<List<NotificationDto>> BuildOverdueNotificationsAsync(DateTime now)
    {
        var overdue = await _db.OrderOverviews.AsNoTracking()
            .Where(o => o.LeaseEnd < now && o.OrderStatus != "已完结" && o.OrderStatus != "已取消")
            .OrderBy(o => o.LeaseEnd)
            .Take(20)
            .Select(o => new { o.OrderId, o.OrderNo, o.CustomerName, o.VehicleNo, o.LeaseEnd })
            .ToListAsync();

        var list = new List<NotificationDto>();
        foreach (var o in overdue)
        {
            list.Add(new NotificationDto
            {
                Id = $"overdue-{o.OrderId}",
                Level = "danger",
                Category = "逾期预警",
                Title = $"订单 {o.OrderNo} 已逾期 {DescribeOverdueSpan(now - o.LeaseEnd)}",
                Description = $"客户：{o.CustomerName}\u3000车辆：{o.VehicleNo}\u3000到期：{o.LeaseEnd:MM-dd HH:mm}，请尽快联系客户跟进",
                Time = o.LeaseEnd,
                Link = "/orders"
            });
        }
        return list;
    }

    private static string DescribeOverdueSpan(TimeSpan span)
    {
        var fullDays = (int)span.TotalDays;
        var restHours = span.Hours;
        return fullDays switch
        {
            > 0 when restHours > 0 => $"{fullDays} 天 {restHours} 小时",
            > 0 => $"{fullDays} 天",
            _ when span.TotalHours >= 1 => $"{(int)span.TotalHours} 小时",
            _ => $"{Math.Max(1, (int)Math.Round(span.TotalMinutes))} 分钟"
        };
    }

    private async Task<List<NotificationDto>> BuildExpiringNotificationsAsync(DateTime now)
    {
        var soon = now.AddHours(24);
        var expiring = await _db.OrderOverviews.AsNoTracking()
            .Where(o => o.LeaseEnd >= now && o.LeaseEnd <= soon && o.OrderStatus != "已完结" && o.OrderStatus != "已取消")
            .OrderBy(o => o.LeaseEnd)
            .Take(20)
            .Select(o => new { o.OrderId, o.OrderNo, o.CustomerName, o.VehicleNo, o.LeaseEnd })
            .ToListAsync();

        var list = new List<NotificationDto>();
        foreach (var o in expiring)
        {
            list.Add(new NotificationDto
            {
                Id = $"expiring-{o.OrderId}",
                Level = "warning",
                Category = "到期提醒",
                Title = $"订单 {o.OrderNo} 即将到期",
                Description = $"客户：{o.CustomerName}\u3000车辆：{o.VehicleNo}\u3000到期：{o.LeaseEnd:MM-dd HH:mm}",
                Time = o.LeaseEnd,
                Link = "/orders"
            });
        }
        return list;
    }

    private async Task<List<NotificationDto>> BuildPendingNotificationsAsync()
    {
        var pending = await _db.OrderOverviews.AsNoTracking()
            .Where(o => o.OrderStatus == "待支付")
            .OrderByDescending(o => o.CreateTime)
            .Take(20)
            .Select(o => new { o.OrderId, o.OrderNo, o.CustomerName, o.TotalRent, o.Deposit, o.CreateTime })
            .ToListAsync();

        var list = new List<NotificationDto>();
        foreach (var o in pending)
        {
            list.Add(new NotificationDto
            {
                Id = $"pending-{o.OrderId}",
                Level = "info",
                Category = "待支付",
                Title = $"订单 {o.OrderNo} 待支付",
                Description = $"客户：{o.CustomerName}\u3000金额：¥{o.TotalRent + o.Deposit:F2}",
                Time = o.CreateTime,
                Link = "/orders"
            });
        }
        return list;
    }

    private async Task<NotificationDto?> BuildMaintainingNotificationAsync(DateTime now)
    {
        var maintaining = await _db.Vehicles.AsNoTracking()
            .Where(v => v.VehicleStatus == "维保")
            .OrderBy(v => v.VehicleNo)
            .Take(20)
            .Select(v => v.VehicleNo)
            .ToListAsync();
        if (maintaining.Count == 0) return null;

        return new NotificationDto
        {
            Id = AlertTypeMaintenance,
            Level = "warning",
            Category = "维保提醒",
            Title = $"有 {maintaining.Count} 台车辆处于维保中",
            Description = string.Join("、", maintaining),
            Time = now,
            Link = "/maintenance"
        };
    }

    private async Task<NotificationDto?> BuildIncompleteProfileNotificationAsync(DateTime now)
    {
        var incompleteCount = await _db.Customers.CountAsync(c => c.IdCard == null || c.IdCard == "" || c.ContactPhone == null || c.ContactPhone == "");
        if (incompleteCount == 0) return null;

        return new NotificationDto
        {
            Id = "profile-incomplete",
            Level = "info",
            Category = "资料待完善",
            Title = $"有 {incompleteCount} 位客户待完善租车资料",
            Description = "注册时仅采集用户名与密码，租车下单前需补录身份证号与手机号",
            Time = now,
            Link = "/customers"
        };
    }

    private async Task<NotificationDto?> BuildMaintenanceDueNotificationAsync(DateTime now)
    {
        var maintainCycleDays = ConfigValue.Int(await _db.SystemConfigs.ToListAsync(), "maintain_cycle_days", 90);
        if (maintainCycleDays <= 0) return null;

        var due = await GetMaintenanceDueAsync();
        if (due.Count == 0) return null;

        return new NotificationDto
        {
            Id = "maintain-due",
            Level = "warning",
            Category = "保养提醒",
            Title = $"有 {due.Count} 台车辆已超过 {maintainCycleDays} 天保养周期",
            Description = string.Join("、", due.Take(10).Select(d => $"{d.VehicleNo}（已 {d.Days} 天）"))
                + (due.Count > 10 ? $" 等 {due.Count} 台" : ""),
            Time = now,
            Link = "/maintenance"
        };
    }

    private async Task<List<(string VehicleNo, int Days)>> GetMaintenanceDueAsync()
    {
        var due = await _db.VehicleMaintenanceDues.AsNoTracking()
            .Where(v => v.IsDue == 1)
            .OrderByDescending(v => v.DaysSince)
            .Select(v => new { v.VehicleNo, Days = v.DaysSince })
            .ToListAsync();

        return due.Select(v => (v.VehicleNo, v.Days ?? 0)).ToList();
    }

    public async Task<VehicleStatDto> GetVehicleStatsAsync(DateTime? from, DateTime? to, string? keyword, string? status)
    {
        var (rangeFrom, rangeTo, hasRange) = ResolveDateRange(from, to);

        var usage = await AggregateOrderUsageAsync(rangeFrom, rangeTo, hasRange);
        var revenue = await AggregateRevenueByVehicleAsync(rangeFrom, rangeTo, hasRange, usage.OrderVehicle);
        var maint = await AggregateMaintenanceByVehicleAsync(rangeFrom, rangeTo, hasRange);

        var rows = FilterVehicleStatRows(await BuildVehicleStatRowsAsync(usage, revenue, maint), keyword, status)
            .OrderByDescending(r => r.Revenue).ThenBy(r => r.VehicleNo)
            .ToList();

        return new VehicleStatDto
        {
            From = rangeFrom?.ToString(DateFormatDay) ?? "",
            To = to?.ToString(DateFormatDay) ?? "",
            TotalVehicles = rows.Count,
            IdleVehicles = rows.Count(r => r.OrderCount == 0),
            TotalRentHours = Math.Round(rows.Sum(r => r.RentHours), 1),
            TotalRevenue = Math.Round(rows.Sum(r => r.Revenue), 2),
            TotalMaintenanceCount = rows.Sum(r => r.MaintenanceCount),
            TotalMaintenanceFee = Math.Round(rows.Sum(r => r.MaintenanceFee), 2),
            Rows = rows
        };
    }

    private async Task<(Dictionary<int, int> OrderCount, Dictionary<int, decimal> Hours, Dictionary<int, DateTime> LastRent, Dictionary<int, int> OrderVehicle)> AggregateOrderUsageAsync(
        DateTime? rangeFrom, DateTime? rangeTo, bool hasRange)
    {
        var orderQ = _db.RentalOrders.AsNoTracking().AsQueryable();
        if (hasRange) orderQ = orderQ.Where(o => o.CreateTime >= rangeFrom && o.CreateTime < rangeTo);
        var orders = await orderQ.Select(o => new { o.OrderId, o.VehicleId, o.LeaseStart, o.LeaseEnd }).ToListAsync();

        var orderCount = new Dictionary<int, int>();
        var hours = new Dictionary<int, decimal>();
        var lastRent = new Dictionary<int, DateTime>();
        foreach (var o in orders)
        {
            orderCount[o.VehicleId] = orderCount.GetValueOrDefault(o.VehicleId) + 1;
            if (o.LeaseEnd > o.LeaseStart) hours[o.VehicleId] = hours.GetValueOrDefault(o.VehicleId) + (decimal)(o.LeaseEnd - o.LeaseStart).TotalHours;
            if (!lastRent.TryGetValue(o.VehicleId, out var t) || o.LeaseStart > t) lastRent[o.VehicleId] = o.LeaseStart;
        }

        var orderVehicle = orders.ToDictionary(o => o.OrderId, o => o.VehicleId);
        return (orderCount, hours, lastRent, orderVehicle);
    }

    private async Task<Dictionary<int, decimal>> AggregateRevenueByVehicleAsync(DateTime? rangeFrom, DateTime? rangeTo, bool hasRange, Dictionary<int, int> orderVehicle)
    {
        var payQ = _db.PaymentRecords.AsNoTracking().Where(p => PayStatuses.MoneyArrived.Contains(p.PayStatus) && p.PayTime.HasValue);
        if (hasRange) payQ = payQ.Where(p => p.PayTime >= rangeFrom && p.PayTime < rangeTo);
        var pays = await payQ.Select(p => new { p.OrderId, p.PayAmount, p.RefundAmount }).ToListAsync();

        var revenue = new Dictionary<int, decimal>();
        foreach (var p in pays)
        {
            if (orderVehicle.TryGetValue(p.OrderId, out var vid)) revenue[vid] = revenue.GetValueOrDefault(vid) + p.PayAmount - p.RefundAmount;
        }
        return revenue;
    }

    private async Task<(Dictionary<int, int> Count, Dictionary<int, decimal> Fee)> AggregateMaintenanceByVehicleAsync(DateTime? rangeFrom, DateTime? rangeTo, bool hasRange)
    {
        var maintQ = _db.MaintenanceOrders.AsNoTracking().AsQueryable();
        if (hasRange) maintQ = maintQ.Where(m => m.CreateTime >= rangeFrom && m.CreateTime < rangeTo);
        var maints = await maintQ.Select(m => new { m.VehicleId, m.Status, m.MaintainFee }).ToListAsync();

        var maintCount = new Dictionary<int, int>();
        var maintFee = new Dictionary<int, decimal>();
        foreach (var m in maints)
        {
            maintCount[m.VehicleId] = maintCount.GetValueOrDefault(m.VehicleId) + 1;
            if (m.Status == "已完成") maintFee[m.VehicleId] = maintFee.GetValueOrDefault(m.VehicleId) + m.MaintainFee;
        }
        return (maintCount, maintFee);
    }

    private async Task<List<VehicleStatRowDto>> BuildVehicleStatRowsAsync(
        (Dictionary<int, int> OrderCount, Dictionary<int, decimal> Hours, Dictionary<int, DateTime> LastRent, Dictionary<int, int> OrderVehicle) usage,
        Dictionary<int, decimal> revenue,
        (Dictionary<int, int> Count, Dictionary<int, decimal> Fee) maint)
    {
        var vehicles = await _db.Vehicles.AsNoTracking().Select(v => new { v.VehicleId, v.VehicleNo, v.Brand, v.VehicleStatus }).ToListAsync();

        return vehicles.Select(v => new VehicleStatRowDto
        {
            VehicleId = v.VehicleId,
            VehicleNo = v.VehicleNo,
            Brand = v.Brand,
            VehicleStatus = v.VehicleStatus,
            OrderCount = usage.OrderCount.GetValueOrDefault(v.VehicleId),
            RentHours = Math.Round(usage.Hours.GetValueOrDefault(v.VehicleId), 1),
            Revenue = Math.Round(revenue.GetValueOrDefault(v.VehicleId), 2),
            MaintenanceCount = maint.Count.GetValueOrDefault(v.VehicleId),
            MaintenanceFee = Math.Round(maint.Fee.GetValueOrDefault(v.VehicleId), 2),
            LastRentTime = usage.LastRent.TryGetValue(v.VehicleId, out var t) ? t.ToString("yyyy-MM-dd HH:mm") : null
        })
            .ToList();
    }

    private static IEnumerable<VehicleStatRowDto> FilterVehicleStatRows(IEnumerable<VehicleStatRowDto> rows, string? keyword, string? status) =>
        rows.Where(r => string.IsNullOrWhiteSpace(status) || r.VehicleStatus == status)
            .Where(r => MatchesVehicleKeyword(r, keyword));

    private static bool MatchesVehicleKeyword(VehicleStatRowDto row, string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return true;
        var k = keyword.Trim();
        return row.VehicleNo.Contains(k, StringComparison.OrdinalIgnoreCase)
            || (row.Brand != null && row.Brand.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<MaintenanceStatDto> GetMaintenanceStatsAsync(DateTime? from, DateTime? to)
    {
        var (rangeFrom, rangeTo, hasRange) = ResolveDateRange(from, to);
        var rows = await LoadMaintenanceOrdersAsync(rangeFrom, rangeTo, hasRange);

        var monthly = SeedMonthlyBuckets(hasRange, rangeFrom, rangeTo);

        var totalFee = AccumulateMonthlyFee(rows, monthly);

        var faultTypes = BuildFaultTypeStats(rows);
        ApplyFaultTypeShare(faultTypes, totalFee);
        var topVehicles = BuildTopMaintenanceVehicles(rows);

        return new MaintenanceStatDto
        {
            From = rangeFrom?.ToString(DateFormatDay) ?? "",
            To = to?.ToString(DateFormatDay) ?? "",
            TotalCount = rows.Count,
            TotalFee = totalFee,
            MonthlyFee = monthly.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value, 2)),
            FaultTypes = faultTypes,
            TopVehicles = topVehicles
        };
    }

    public async Task<DamageCostDto> GetDamageCostAsync(DateTime? from, DateTime? to)
    {
        var (rangeFrom, rangeTo, hasRange) = ResolveDateRange(from, to);

        var settleQ = _db.SettleRecords.AsNoTracking().Where(s => s.DamageFee > 0);
        if (hasRange) settleQ = settleQ.Where(s => s.SettleTime >= rangeFrom && s.SettleTime < rangeTo);
        var incomeRows = await settleQ.Select(s => new { s.SettleTime, s.DamageFee }).ToListAsync();

        var costQ = _db.MaintenanceOrders.AsNoTracking()
            .Where(m => m.Status == "已完成" && m.FaultType == "归还损坏" && m.FinishTime != null);
        if (hasRange) costQ = costQ.Where(m => m.FinishTime >= rangeFrom && m.FinishTime < rangeTo);
        var costRows = await costQ.Select(m => new { m.FinishTime, m.MaintainFee }).ToListAsync();

        var incomeByMonth = incomeRows
            .GroupBy(r => r.SettleTime.ToString("yyyy-MM"))
            .ToDictionary(g => g.Key, g => Math.Round(g.Sum(x => x.DamageFee), 2));
        var costByMonth = costRows
            .GroupBy(r => r.FinishTime!.Value.ToString("yyyy-MM"))
            .ToDictionary(g => g.Key, g => Math.Round(g.Sum(x => x.MaintainFee), 2));

        var income = Math.Round(incomeRows.Sum(r => r.DamageFee), 2);
        var cost = Math.Round(costRows.Sum(r => r.MaintainFee), 2);

        var months = incomeByMonth.Keys.Union(costByMonth.Keys).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var monthly = months.Select(m =>
        {
            var inc = incomeByMonth.GetValueOrDefault(m, 0m);
            var cst = costByMonth.GetValueOrDefault(m, 0m);
            return new DamageCostMonthDto { Month = m, DamageIncome = inc, RepairCost = cst, Gap = Math.Round(inc - cst, 2) };
        }).ToList();

        return new DamageCostDto
        {
            From = rangeFrom?.ToString(DateFormatDay) ?? "",
            To = to?.ToString(DateFormatDay) ?? "",
            DamageIncome = income,
            DamageSettleCount = incomeRows.Count,
            RepairCost = cost,
            RepairOrderCount = costRows.Count,
            Gap = Math.Round(income - cost, 2),
            Coverage = cost > 0 ? Math.Round(income / cost * 100, 1) : 100m,
            Monthly = monthly
        };
    }

    private async Task<List<MaintenanceOrder>> LoadMaintenanceOrdersAsync(DateTime? rangeFrom, DateTime? rangeTo, bool hasRange)
    {
        var q = _db.MaintenanceOrders.AsNoTracking().AsQueryable();
        if (hasRange) q = q.Where(m => m.CreateTime >= rangeFrom && m.CreateTime < rangeTo);
        return await q.Include(m => m.Vehicle).ToListAsync();
    }

    private static Dictionary<string, decimal> SeedMonthlyBuckets(bool hasRange, DateTime? rangeFrom, DateTime? rangeTo)
    {
        var monthly = new Dictionary<string, decimal>();
        if (!hasRange) return monthly;

        for (var m = new DateTime(rangeFrom!.Value.Year, rangeFrom.Value.Month, 1, 0, 0, 0, DateTimeKind.Local);
             m < rangeTo!.Value;
             m = m.AddMonths(1))
            monthly[m.ToString(DateFormatMonth)] = 0m;
        return monthly;
    }

    private static decimal AccumulateMonthlyFee(List<MaintenanceOrder> rows, Dictionary<string, decimal> monthly)
    {
        var totalFee = 0m;
        foreach (var r in rows)
        {
            var month = r.CreateTime.ToString(DateFormatMonth);
            monthly.TryAdd(month, 0m);
            if (r.Status != "已完成") continue;
            totalFee += r.MaintainFee;
            monthly[month] += r.MaintainFee;
        }
        return Math.Round(totalFee, 2);
    }

    private static List<FaultTypeStatDto> BuildFaultTypeStats(List<MaintenanceOrder> rows) =>
        rows.GroupBy(r => string.IsNullOrWhiteSpace(r.FaultType) ? "未归类" : r.FaultType)
            .Select(g => new FaultTypeStatDto
            {
                FaultType = g.Key,
                Count = g.Count(),
                Fee = Math.Round(g.Where(x => x.Status == "已完成").Sum(x => x.MaintainFee), 2)
            })
            .OrderByDescending(x => x.Fee).ThenBy(x => x.FaultType)
            .ToList();

    private static void ApplyFaultTypeShare(List<FaultTypeStatDto> faultTypes, decimal totalFee)
    {
        foreach (var f in faultTypes)
            f.Share = totalFee == 0m ? 0m : Math.Round(f.Fee * 100m / totalFee, 1);
    }

    private static List<MaintenanceRankDto> BuildTopMaintenanceVehicles(List<MaintenanceOrder> rows) =>
        rows.GroupBy(r => new { r.VehicleId, VehicleNo = r.Vehicle?.VehicleNo ?? "", Brand = BrandOf(r.Vehicle) })
            .Select(g => new MaintenanceRankDto
            {
                VehicleId = g.Key.VehicleId,
                VehicleNo = g.Key.VehicleNo,
                Brand = g.Key.Brand,
                Count = g.Count(),
                Fee = Math.Round(g.Where(x => x.Status == "已完成").Sum(x => x.MaintainFee), 2)
            })
            .OrderByDescending(x => x.Fee).ThenBy(x => x.VehicleNo)
            .Take(10)
            .ToList();

    private static string? BrandOf(Vehicle? vehicle) => vehicle?.Brand;

    private async Task FillDailyTrendAsync(DateTime start, DateTime end, Dictionary<string, decimal> revenue, Dictionary<string, int> orders)
    {
        var revenueRows = await _db.PaymentRecords.Where(p => PayStatuses.MoneyArrived.Contains(p.PayStatus) && p.PayTime.HasValue && p.PayTime >= start && p.PayTime < end).GroupBy(p => p.PayTime!.Value.Date).Select(g => new { Day = g.Key, Total = g.Sum(x => x.PayAmount - x.RefundAmount) }).ToListAsync();

        var orderRows = await _db.RentalOrders.Where(o => o.CreateTime >= start && o.CreateTime < end).GroupBy(o => o.CreateTime.Date).Select(g => new { Day = g.Key, Count = g.Count() }).ToListAsync();

        var revenueByDay = revenueRows.ToDictionary(r => r.Day, r => r.Total);
        var ordersByDay = orderRows.ToDictionary(r => r.Day, r => r.Count);

        for (var d = start.Date; d < end.Date; d = d.AddDays(1))
        {
            var key = d.ToString("MM-dd");
            revenue[key] = revenueByDay.GetValueOrDefault(d, 0m);
            orders[key] = ordersByDay.GetValueOrDefault(d, 0);
        }
    }

    private async Task FillMonthlyTrendAsync(DateTime start, DateTime end, Dictionary<string, decimal> revenue, Dictionary<string, int> orders)
    {
        var revenueRows = await _db.PaymentRecords.Where(p => PayStatuses.MoneyArrived.Contains(p.PayStatus) && p.PayTime.HasValue && p.PayTime >= start && p.PayTime < end).GroupBy(p => new { p.PayTime!.Value.Year, p.PayTime.Value.Month }).Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(x => x.PayAmount - x.RefundAmount) }).ToListAsync();

        var orderRows = await _db.RentalOrders.Where(o => o.CreateTime >= start && o.CreateTime < end).GroupBy(o => new { o.CreateTime.Year, o.CreateTime.Month }).Select(g => new { g.Key.Year, g.Key.Month, Count = g.Count() }).ToListAsync();

        var revenueByMonth = revenueRows.ToDictionary(r => (r.Year, r.Month), r => r.Total);
        var ordersByMonth = orderRows.ToDictionary(r => (r.Year, r.Month), r => r.Count);

        for (var m = new DateTime(start.Year, start.Month, 1, 0, 0, 0, DateTimeKind.Local); m < end; m = m.AddMonths(1))
        {
            var key = m.ToString(DateFormatMonth);
            revenue[key] = revenueByMonth.GetValueOrDefault((m.Year, m.Month), 0m);
            orders[key] = ordersByMonth.GetValueOrDefault((m.Year, m.Month), 0);
        }
    }
}
