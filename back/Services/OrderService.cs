using System.Globalization;
using System.Security.Cryptography;
using System.Data;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;

// 订单域：下单占车、支付、取车、归还、取消、续租的状态流转与分页查询。
// 写路径统一走行锁 + 存储过程，列表读取走 v_order_overview 视图。
namespace ERental.Services;

public class OrderService(AppDbContext db, CreditPolicy credit, MessageService messages,
    CouponService coupons, PointService points, AddonService addons, OpsExtService ops, ILogger<OrderService> logger)
{
    private const string MsgOrderNotFound = "订单不存在";

    private readonly AppDbContext _db = db;
    private readonly CreditPolicy _credit = credit;
    private readonly MessageService _messages = messages;
    private readonly CouponService _coupons = coupons;
    private readonly PointService _points = points;
    private readonly AddonService _addons = addons;
    private readonly OpsExtService _ops = ops;
    private readonly ILogger<OrderService> _logger = logger;

    private readonly record struct OrderBenefits(int? CouponId, int PointsUsed, IReadOnlyList<int> AddonIds);

    private const int CleanupBatchSize = 200;

    private const string RealNameRequiredMessage = "该客户尚未完成实名认证（缺身份证号或手机号），请先补录资料后再租车";

    private const int DefaultPendingPayTimeoutMinutes = 15;

    private const string KeyPendingPayTimeout = "pending_pay_timeout_minutes";

    private const int PendingPayGraceMinutes = 10;

    private const string DepositKey = "deposit";

    private const string PayTypePlaceholder = PayStatuses.ChannelPlaceholder;

    private static int _orderSeq = Random.Shared.Next(0, 10_000);

    private static string NormalizeOfflineChannel(string? raw) => (raw?.Trim() ?? "") switch
    {
        "" or "现金" or "线下" or "cash" or "CASH" => "现金",
        "微信" or "微信支付" or "wechat" or "Wechat" or "WECHAT" => "微信",
        "支付宝" or "alipay" or "Alipay" => "支付宝",
        "银行卡" or "银联" or "bank" or "Bank" => "银行卡",
        var other => throw new BusinessException($"不支持的支付方式「{other}」"),
    };

    private const int LazyReleaseIntervalSeconds = 30;

    private static long _lastLazyReleaseTicks;

    public async Task<int> ReleaseExpiredPendingOrders()
    {
        var timeoutMinutes = await PendingPayTimeoutMinutesAsync();
        var deadline = AppClock.Now.AddMinutes(-timeoutMinutes);

        if (!await _db.RentalOrders.AsNoTracking().AnyAsync(o => o.OrderStatus == "待支付" && o.CreateTime < deadline))
            return 0;

        var total = 0;
        for (var batch = 0; batch < 20; batch++)
        {
            var released = await DbConcurrency.RunAsync(
                () => StoredProcedures.CancelExpiredPendingOrdersAsync(_db, timeoutMinutes, PendingPayGraceMinutes, CleanupBatchSize),
                _logger, "超时订单回收", reset: () => _db.ChangeTracker.Clear());
            total += released;
            if (released < CleanupBatchSize) break;
        }
        if (total > 0) await ReleaseCancelledBenefitsAsync();
        return total;
    }

    private async Task ReleaseCancelledBenefitsAsync()
    {
        await _coupons.ReleaseOrphanedAsync();
        await _points.RefundCancelledAsync();
        await _addons.RestoreCancelledAsync();
    }

    private async Task<int> PendingPayTimeoutMinutesAsync()
    {
        var raw = await _db.SystemConfigs.AsNoTracking()
            .Where(c => c.ConfigKey == KeyPendingPayTimeout)
            .Select(c => c.ConfigValue)
            .FirstOrDefaultAsync();
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) && minutes > 0
            ? minutes
            : DefaultPendingPayTimeoutMinutes;
    }

    private async Task ThrottledRelease()
    {
        var now = AppClock.UtcNow.Ticks;
        var last = Interlocked.Read(ref _lastLazyReleaseTicks);
        if (now - last < TimeSpan.TicksPerSecond * LazyReleaseIntervalSeconds) return;
        if (Interlocked.CompareExchange(ref _lastLazyReleaseTicks, now, last) != last) return;
        await ReleaseExpiredPendingOrders();
    }

    public async Task CancelByCustomer(int orderId, int customerId)
    {
        await ReleaseExpiredPendingOrders();

        await StoredProcedures.CancelPendingOrderAsync(_db, orderId, customerId);
        await _coupons.ReleaseByOrderAsync(orderId);
        await _points.RefundByOrderAsync(orderId);
    }

    public async Task<List<OrderDto>> GetAll((string? Status, string? Keyword, int? CustomerId, DateTime? DateFrom, DateTime? DateTo, string? SortBy, bool SortDesc) query)
    {
        var (status, keyword, customerId, dateFrom, dateTo, sortBy, sortDesc) = query;
        return (await QueryAsync((status, keyword, customerId, dateFrom, dateTo, sortBy, sortDesc, 0, 0))).Rows;
    }

    public async Task<(List<OrderDto> Rows, int Total)> GetPaged((string? Status, string? Keyword, int? CustomerId, DateTime? DateFrom, DateTime? DateTo, string? SortBy, bool SortDesc, int Page, int PageSize) query)
    {
        var (status, keyword, customerId, dateFrom, dateTo, sortBy, sortDesc, page, pageSize) = query;
        return await QueryAsync((status, keyword, customerId, dateFrom, dateTo, sortBy, sortDesc, page, pageSize));
    }

    private async Task<(List<OrderDto> Rows, int Total)> QueryAsync((string? Status, string? Keyword, int? CustomerId, DateTime? DateFrom, DateTime? DateTo, string? SortBy, bool SortDesc, int Page, int PageSize) query)
    {
        var (status, keyword, customerId, dateFrom, dateTo, sortBy, sortDesc, page, pageSize) = query;
        await ThrottledRelease();

        var q = ApplyOrderFilters(BuildOrderQuery(), status, keyword, customerId, dateFrom, dateTo);
        var ordered = ApplyOrderSort(q, sortBy, sortDesc);
        var total = await CountOrdersAsync(status, keyword, customerId, dateFrom, dateTo);
        var rows = await ProjectOrderRowsAsync(ordered, page, pageSize);

        ApplyPayDeadline(rows, await PendingPayTimeoutMinutesAsync());
        return (rows, total);
    }

    private IQueryable<OrderOverviewView> BuildOrderQuery() => _db.OrderOverviews.AsNoTracking();

    private static readonly System.Linq.Expressions.Expression<Func<OrderOverviewView, OrderDto>> OrderRowProjection = o => new OrderDto
    {
        OrderId = o.OrderId,
        OrderNo = o.OrderNo,
        CustomerName = o.CustomerName ?? string.Empty,
        VehicleNo = o.VehicleNo ?? string.Empty,
        VehicleBrand = o.VehicleBrand,
        VehicleImageUrl = o.VehicleImageUrl,
        LeaseStart = o.LeaseStart,
        LeaseEnd = o.LeaseEnd,
        TotalRent = o.TotalRent,
        DiscountAmount = o.DiscountAmount,
        AddonFee = o.AddonFee,
        PointsUsed = o.PointsUsed,
        CustomerCouponId = o.CustomerCouponId,
        RentDiscount = o.RentDiscount,
        DailyRent = o.DailyRent,
        PriceFactor = o.PriceFactor,
        ActualRent = o.ActualRent,
        Deposit = o.Deposit,
        OrderStatus = o.OrderStatus,
        CreateTime = o.CreateTime,
        EarlyReturnStatus = o.EarlyReturnStatus,
        PayType = o.PayType,
        IsOverdue = o.IsOverdue == 1
    };

    private static IQueryable<OrderOverviewView> ApplyOrderFilters(IQueryable<OrderOverviewView> q, string? status, string? keyword, int? customerId, DateTime? dateFrom, DateTime? dateTo)
    {
        if (customerId.HasValue) q = q.Where(o => o.CustomerId == customerId.Value);
        if (!string.IsNullOrEmpty(status)) q = q.Where(o => o.OrderStatus == status);

        q = ApplyOrderKeywordFilter(q, keyword);

        if (dateFrom.HasValue) q = q.Where(o => o.LeaseStart >= dateFrom.Value.Date);
        if (dateTo.HasValue) q = q.Where(o => o.LeaseStart < dateTo.Value.Date.AddDays(1));
        return q;
    }

    private static IQueryable<OrderOverviewView> ApplyOrderKeywordFilter(IQueryable<OrderOverviewView> q, string? keyword)
    {
        if (string.IsNullOrEmpty(keyword)) return q;
        var k = keyword.Trim();
        return q.Where(o => o.OrderNo.Contains(k)
            || (o.CustomerName != null && o.CustomerName.Contains(k))
            || (o.CustomerIdCard != null && o.CustomerIdCard.Contains(k))
            || (o.CustomerPhone != null && o.CustomerPhone.Contains(k))
            || (o.VehicleNo != null && o.VehicleNo.Contains(k)));
    }

    private static IOrderedQueryable<OrderOverviewView> ApplyOrderSort(IQueryable<OrderOverviewView> q, string? sortBy, bool sortDesc)
    {
        var field = sortBy?.ToLowerInvariant();
        return sortDesc ? SortDescending(q, field) : SortAscending(q, field);
    }

    private static IOrderedQueryable<OrderOverviewView> SortAscending(IQueryable<OrderOverviewView> q, string? field) => field switch
    {
        "leasestart" => q.OrderBy(o => o.LeaseStart),
        "leaseend" => q.OrderBy(o => o.LeaseEnd),
        "totalrent" => q.OrderBy(o => o.TotalRent),
        DepositKey => q.OrderBy(o => o.Deposit),
        "orderno" => q.OrderBy(o => o.OrderNo),
        _ => q.OrderBy(o => o.CreateTime),
    };

    private static IOrderedQueryable<OrderOverviewView> SortDescending(IQueryable<OrderOverviewView> q, string? field) => field switch
    {
        "leasestart" => q.OrderByDescending(o => o.LeaseStart),
        "leaseend" => q.OrderByDescending(o => o.LeaseEnd),
        "totalrent" => q.OrderByDescending(o => o.TotalRent),
        DepositKey => q.OrderByDescending(o => o.Deposit),
        "orderno" => q.OrderByDescending(o => o.OrderNo),
        _ => q.OrderByDescending(o => o.CreateTime),
    };

    private static async Task<List<OrderDto>> ProjectOrderRowsAsync(IQueryable<OrderOverviewView> ordered, int page, int pageSize)
    {
        var (_, _, skip, take) = Paging.Normalize(page, pageSize);
        var pageQuery = take > 0 ? ordered.Skip(skip).Take(take) : ordered.Take(Paging.MaxUnpagedRows);

        return await pageQuery.Select(OrderRowProjection).ToListAsync();
    }

    // 无关键词时直接数基表：视图里的 LATERAL 派生表会让 COUNT(*) 先物化全量支付记录，
    // 12 万单的合成数据下从 2.7 秒降到 3~10 毫秒。
    private async Task<int> CountOrdersAsync(string? status, string? keyword, int? customerId, DateTime? dateFrom, DateTime? dateTo)
    {
        if (!string.IsNullOrEmpty(keyword))
            return await ApplyOrderFilters(BuildOrderQuery(), status, keyword, customerId, dateFrom, dateTo).CountAsync();

        var q = _db.RentalOrders.AsNoTracking();
        if (customerId.HasValue) q = q.Where(o => o.CustomerId == customerId.Value);
        if (!string.IsNullOrEmpty(status)) q = q.Where(o => o.OrderStatus == status);
        if (dateFrom.HasValue) q = q.Where(o => o.LeaseStart >= dateFrom.Value.Date);
        if (dateTo.HasValue) q = q.Where(o => o.LeaseStart < dateTo.Value.Date.AddDays(1));
        return await q.CountAsync();
    }

    private static void ApplyPayDeadline(List<OrderDto> rows, int timeoutMinutes)
    {
        var now = AppClock.Now;
        foreach (var dto in rows)
        {
            if (dto.OrderStatus != "待支付") continue;

            dto.PayDeadline = dto.CreateTime.AddMinutes(timeoutMinutes);
            dto.PayRemainSeconds = (int)Math.Max(0, (dto.PayDeadline.Value - now).TotalSeconds);
        }
    }

    public async Task<OrderDto> GetById(int id) =>
        await _db.OrderOverviews.AsNoTracking().Where(o => o.OrderId == id).Select(OrderRowProjection).FirstOrDefaultAsync()
        ?? throw new BusinessException(MsgOrderNotFound);

    public Task<int?> GetOwnerCustomerId(int id) =>
        _db.RentalOrders.AsNoTracking().Where(o => o.OrderId == id).Select(o => (int?)o.CustomerId).FirstOrDefaultAsync();

    public async Task<List<RentableVehicleDto>> GetRentableVehicles()
    {
        var vehicles = await _db.Vehicles.AsNoTracking()
            .Where(v => v.VehicleStatus == "空闲")
            .OrderBy(v => v.VehicleNo)
            .Take(Paging.MaxUnpagedRows)
            .Select(v => new { v.VehicleId, v.VehicleNo, v.Brand, v.VehicleStatus, v.DailyRent, v.Deposit, v.ImageUrl, v.BuyTime })
            .ToListAsync();

        var since = AppClock.Now.AddDays(-90);
        var orders = await _db.RentalOrders.AsNoTracking()
            .Where(o => o.CreateTime >= since && o.OrderStatus != "已取消")
            .GroupBy(o => o.VehicleId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        var cfgs = await _db.SystemConfigs.Where(c => c.ConfigKey == "daily_rent" || c.ConfigKey == DepositKey).ToListAsync();
        var globalRent = ConfigValue.Decimal(cfgs, "daily_rent", PricingResolver.FallbackDailyRent);
        var globalDeposit = ConfigValue.Decimal(cfgs, DepositKey, PricingResolver.FallbackDeposit);

        return [.. vehicles.Select(v=>new RentableVehicleDto
        {
            VehicleId=v.VehicleId,
            VehicleNo=v.VehicleNo,
            Brand=v.Brand,
            VehicleStatus=v.VehicleStatus,
            DailyRent=v.DailyRent??globalRent,
            HourlyRent=PricingResolver.HourlyRent(v.DailyRent??globalRent),
            Deposit=v.Deposit??globalDeposit,
            CustomPriced=v.DailyRent.HasValue||v.Deposit.HasValue,
            ImageUrl=v.ImageUrl,
            BuyTime=v.BuyTime,
            OrderCount=orders.GetValueOrDefault(v.VehicleId),
        })];
    }

    public async Task<RentEstimateDto> Estimate(int customerId, DateTime start, DateTime end, int? vehicleId = null)
    {
        var customer = customerId > 0 ? await _db.Customers.FindAsync(customerId) ?? throw new BusinessException("客户不存在") : null;
        var hours = CalcHours(start, end);
        var (dailyRent, hourlyRent, deposit) = await PricingResolver.ResolveHourlyAsync(_db, vehicleId);
        var discount = customer == null ? 1.00m : await MemberDiscountLookup.OfLevelAsync(_db, customer.MemberLevel);
        var priceFactor = await _ops.CurrentPriceFactorAsync();
        var totalRent = Math.Round(hours * hourlyRent * priceFactor * discount, 2);
        var verdict = await _credit.EvaluateAsync(customerId);
        var waiver = customerId > 0 ? await _ops.DepositWaiverAsync(customerId) : 0m;
        var chargedDeposit = Math.Max(0m, verdict.ApplyToDeposit(deposit) - waiver);
        var note = verdict.Note;
        if (waiver > 0) note = string.IsNullOrWhiteSpace(note)
            ? $"已按信用额度免押 ¥{Math.Min(waiver, verdict.ApplyToDeposit(deposit)):0.00}"
            : $"{note}；另免押 ¥{Math.Min(waiver, verdict.ApplyToDeposit(deposit)):0.00}";
        return new RentEstimateDto
        {
            Hours = hours,
            Days = hours,
            DailyRent = dailyRent,
            HourlyRent = hourlyRent,
            DepositBase = deposit,
            Deposit = chargedDeposit,
            Discount = discount,
            PriceFactor = priceFactor,
            TotalRent = totalRent,
            Payable = totalRent + chargedDeposit,
            CreditNote = note,
            MaxLeaseDays = verdict.MaxLeaseDays
        };
    }

    public async Task<OrderCreatedDto> Create(CreateOrderDto dto, int operatorId)
    {
        var reused = await TryReuseOrderAsync(dto.RequestId, dto.CustomerId, dto.VehicleId,
            dto.LeaseStart, dto.LeaseEnd, dto.NewCustomerIdCard ?? dto.IdCard);
        if (reused is not null) return reused;

        var vehicle = await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.VehicleId == dto.VehicleId) ?? throw new BusinessException("车辆不存在");

        if (vehicle.VehicleStatus != "空闲") throw new BusinessException("该车辆当前不可租赁，请重新选择");

        var customer = await ResolveOfflineCustomer(dto);

        await EnsureCustomerProfile(customer, dto);
        if (!customer.ProfileCompleted) throw new BusinessException(RealNameRequiredMessage);

        return await PlaceOrder(customer, vehicle, dto.LeaseStart, dto.LeaseEnd, dto.PayType, operatorId, paidImmediately: true,
            new OrderBenefits(dto.CustomerCouponId, dto.PointsUsed, dto.AddonIds), dto.RequestId);
    }

    public async Task<OrderCreatedDto> CreateOnline(int customerId, OnlineOrderDto dto)
    {
        var customer = await _db.Customers.FindAsync(customerId) ?? throw new BusinessException("账号不存在");
        if (customer.AccountStatus == "已注销") throw new BusinessException("该账号已注销，无法线上下单");
        if (!customer.ProfileCompleted) throw new BusinessException(RealNameRequiredMessage);

        var reused = await TryReuseOrderAsync(dto.RequestId, customerId, dto.VehicleId, dto.LeaseStart, dto.LeaseEnd, null);
        if (reused is not null) return reused;

        var vehicle = await _db.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.VehicleId == dto.VehicleId) ?? throw new BusinessException("车辆不存在");
        if (vehicle.VehicleStatus != "空闲") throw new BusinessException($"车辆 {vehicle.VehicleNo} 已被他人租走，请重新选择");

        return await PlaceOrder(customer, vehicle, dto.LeaseStart, dto.LeaseEnd, dto.PayType, null, paidImmediately: false,
            new OrderBenefits(dto.CustomerCouponId, dto.PointsUsed, dto.AddonIds), dto.RequestId);
    }

    private async Task<Customer> ResolveOfflineCustomer(CreateOrderDto dto)
    {
        if (dto.CustomerId > 0) return await _db.Customers.FindAsync(dto.CustomerId) ?? throw new BusinessException("客户不存在");

        var name = (dto.NewCustomerName ?? dto.FullName ?? string.Empty).Trim();
        var idCard = (dto.NewCustomerIdCard ?? dto.IdCard ?? string.Empty).Trim();
        var phone = (dto.NewCustomerPhone ?? dto.ContactPhone ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(name)) throw new BusinessException("请填写客户姓名");
        if (string.IsNullOrWhiteSpace(idCard)) throw new BusinessException("请填写客户身份证号（租车实名登记必备）");
        if (!Validators.IsIdCard(idCard)) throw new BusinessException("身份证号需为 18 位");
        if (!Validators.IsPhoneOrEmpty(phone)) throw new BusinessException("手机号需为 11 位有效号码");

        var exist = await _db.Customers.FirstOrDefaultAsync(c => c.IdCard == idCard);
        if (exist != null) return exist;

        var created = Customer.WalkIn(name, idCard, phone);
        _db.Customers.Add(created);
        await _db.SaveChangesAsync();
        return created;
    }

    private async Task<OrderCreatedDto?> TryReuseOrderAsync(
        string? requestKey, int customerId, int vehicleId, DateTime leaseStart, DateTime leaseEnd, string? idCard)
    {
        if (string.IsNullOrWhiteSpace(requestKey)) return null;

        var key = requestKey.Trim();
        if (key.Length > 64) throw new BusinessException("幂等键不能超过 64 位");

        var existing = await _db.RentalOrders.AsNoTracking()
            .Include(o => o.Customer)
            .FirstOrDefaultAsync(o => o.RequestKey == key);
        if (existing is null) return null;

        if (leaseStart.Kind == DateTimeKind.Utc) leaseStart = leaseStart.ToLocalTime();
        if (leaseEnd.Kind == DateTimeKind.Utc) leaseEnd = leaseEnd.ToLocalTime();

        var now = AppClock.Now;
        var nowMinute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Local);
        var startWasPast = leaseStart < nowMinute;
        if (startWasPast) leaseStart = now;

        var startMatches = startWasPast || Math.Abs((existing.LeaseStart - leaseStart).TotalMinutes) <= 2;
        if (existing.VehicleId != vehicleId
            || !startMatches
            || existing.LeaseEnd != leaseEnd)
        {
            throw new BusinessException("该幂等键已用于另一笔订单，请刷新页面后重新提交");
        }

        if (customerId > 0 && existing.CustomerId != customerId)
            throw new BusinessException("该幂等键已用于另一位顾客的订单，请刷新页面后重新提交");

        var expectedIdCard = string.IsNullOrWhiteSpace(idCard) ? null : idCard.Trim();
        if (expectedIdCard is not null
            && !string.Equals(existing.Customer?.IdCard, expectedIdCard, StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessException("该幂等键已用于另一位顾客的订单，请刷新页面后重新提交");
        }

        return ToCreatedDto(existing);
    }

    private async Task<OrderCreatedDto> PlaceOrder(Customer customer, Vehicle vehicle, DateTime leaseStart, DateTime leaseEnd, string payType, int? operatorId, bool paidImmediately, OrderBenefits benefits, string? requestKey = null)
    {
        if (leaseStart.Kind == DateTimeKind.Utc) leaseStart = leaseStart.ToLocalTime();
        if (leaseEnd.Kind == DateTimeKind.Utc) leaseEnd = leaseEnd.ToLocalTime();

        var now = AppClock.Now;
        var nowMinute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Local);
        if (leaseStart < nowMinute) leaseStart = now;
        if (leaseEnd <= leaseStart) throw new BusinessException("还车时间必须晚于起租时间");

        var normalizedRequestKey = string.IsNullOrWhiteSpace(requestKey) ? null : requestKey.Trim();
        if (normalizedRequestKey is { Length: > 64 })
            throw new BusinessException("幂等键不能超过 64 位");

        if (normalizedRequestKey is not null)
        {
            var existing = await _db.RentalOrders.AsNoTracking()
                .FirstOrDefaultAsync(o => o.RequestKey == normalizedRequestKey);
            if (existing is not null)
            {
                if (existing.CustomerId != customer.CustomerId
                    || existing.VehicleId != vehicle.VehicleId
                    || existing.LeaseStart != leaseStart
                    || existing.LeaseEnd != leaseEnd)
                {
                    throw new BusinessException("该幂等键已用于另一笔订单，请刷新页面后重新提交");
                }
                return ToCreatedDto(existing);
            }
        }

        var hours = CalcHours(leaseStart, leaseEnd);
        var (dailyRent, hourlyRent, depositBase) = await PricingResolver.ResolveHourlyAsync(_db, vehicle.VehicleId);
        var discount = await MemberDiscountLookup.OfLevelAsync(_db, customer.MemberLevel);
        var priceFactor = await _ops.CurrentPriceFactorAsync();
        var rentAfterDiscount = Math.Round(hours * hourlyRent * priceFactor * discount, 2);

        var billableDays = Math.Max(1, (int)Math.Ceiling(hours / 24m));
        var (addonQuotes, addonFee) = await _addons.QuoteAsync(benefits.AddonIds, billableDays);

        var couponAmount = 0m;
        if (benefits.CouponId is int couponId)
        {
            var (_, amount) = await _coupons.ValidateAsync(customer.CustomerId, couponId, rentAfterDiscount);
            couponAmount = amount;
        }
        var pointsRentBase = Math.Max(0m, rentAfterDiscount - couponAmount);
        var (pointsUsed, pointsAmount) = await _points.ValidateAsync(customer.CustomerId, benefits.PointsUsed, pointsRentBase);
        var discountAmount = Math.Round(couponAmount + pointsAmount, 2);
        var totalRent = Math.Round(rentAfterDiscount + addonFee, 2);

        var verdict = await _credit.EvaluateAsync(customer.CustomerId);
        if (verdict.BlockReason != null) throw new BusinessException(verdict.BlockReason);
        if (verdict.MaxLeaseDays > 0 && hours > verdict.MaxLeaseDays * 24)
            throw new BusinessException($"该客户信用受限（{verdict.Note}），单次租期不能超过 {verdict.MaxLeaseDays} 天，请先缩短还车时间或结清历史账款");
        var deposit = verdict.ApplyToDeposit(depositBase);
        var depositWaiver = await _ops.DepositWaiverAsync(customer.CustomerId);
        if (depositWaiver > 0) deposit = Math.Max(0m, deposit - depositWaiver);

        var channel = paidImmediately ? NormalizeOfflineChannel(payType) : PayTypePlaceholder;

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);

            if (!await VehicleLeaseGuard.TryClaimAsync(_db, vehicle.VehicleId)) throw new BusinessException($"车辆 {vehicle.VehicleNo} 刚被他人租走，请重新选择车辆");

            var orderNo = "ZL" + AppClock.Now.ToString("yyyyMMddHHmmss")
                + (Interlocked.Increment(ref _orderSeq) % 10_000).ToString("D4")
                + RandomNumberGenerator.GetHexString(8);
            var order = RentalOrder.Create(
                (orderNo, customer.CustomerId, vehicle.VehicleId, operatorId),
                (leaseStart, leaseEnd),
                (totalRent, deposit),
                paidImmediately ? "已支付" : "待支付");
            order.SetRequestKey(normalizedRequestKey);
            order.SetPricingSnapshot(dailyRent, priceFactor);
            order.ApplyBenefits(discountAmount, discount, addonFee, benefits.CouponId, pointsUsed);
            _db.RentalOrders.Add(order);
            await _db.SaveChangesAsync();

            try
            {
                await _ops.EnqueueNotificationAsync("站内信", "customer", customer.CustomerId, "order_created",
                    $"订单 {order.OrderNo} 已创建：{vehicle.VehicleNo}，租期 {leaseStart:MM-dd HH:mm} 至 {leaseEnd:MM-dd HH:mm}，应付 ¥{Math.Round(order.PrepaidRent + order.Deposit, 2):0.00}。");
            }
            catch {  }

            if (benefits.CouponId is int usedCouponId) await _coupons.ConsumeAsync(usedCouponId, order.OrderId);
            if (pointsUsed > 0) await _points.DeductAsync(customer.CustomerId, pointsUsed, order.OrderId);

            foreach (var addon in _addons.Snapshot(order.OrderId, addonQuotes)) _db.OrderAddons.Add(addon);
            await _addons.ConsumeAsync(addonQuotes);

            var payAmount = Math.Round(order.PrepaidRent + deposit, 2);
            var pay = PaymentRecord.Create(order.OrderId, payAmount, channel, "order", null, paidImmediately ? "已支付" : "待支付");
            if (paidImmediately) pay.MarkPaid(channel, AppClock.Now, "TX" + order.OrderNo);
            _db.PaymentRecords.Add(pay);
            await _db.SaveChangesAsync();

            await tx.CommitAsync();
            return ToCreatedDto(order);
        }
        catch (DbUpdateException ex) when (normalizedRequestKey is not null && DbConcurrency.IsDuplicateKey(ex))
        {
            await tx.RollbackAsync();
            _db.ChangeTracker.Clear();
            var existing = await _db.RentalOrders.AsNoTracking()
                .FirstOrDefaultAsync(o => o.RequestKey == normalizedRequestKey);
            if (existing is not null) return ToCreatedDto(existing);
            throw;
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    private static OrderCreatedDto ToCreatedDto(RentalOrder o) => new()
    {
        OrderId = o.OrderId,
        OrderNo = o.OrderNo,
        LeaseStart = o.LeaseStart,
        LeaseEnd = o.LeaseEnd,
        TotalRent = o.TotalRent,
        Deposit = o.Deposit,
        OrderStatus = o.OrderStatus,
        DiscountAmount = o.DiscountAmount,
        AddonFee = o.AddonFee,
        Payable = Math.Round(o.PrepaidRent + o.Deposit, 2)
    };

    private static int CalcHours(DateTime start, DateTime end)
    {
        return end < start ? throw new BusinessException("租期不正确，到期时间不能早于起租时间") : PricingResolver.CalcHours(start, end);
    }

    private async Task EnsureCustomerProfile(Customer customer, CreateOrderDto dto)
    {
        if (!string.IsNullOrWhiteSpace(dto.IdCard))
        {
            var idCard = dto.IdCard.Trim();
            if (!Validators.IsIdCard(idCard)) throw new BusinessException("身份证号格式不正确，应为 18 位");
            if (await _db.Customers.AnyAsync(c => c.IdCard == idCard && c.CustomerId != customer.CustomerId)) throw new BusinessException("该身份证号已被其他客户使用");
        }
        if (!string.IsNullOrWhiteSpace(dto.ContactPhone) && !Validators.IsPhone(dto.ContactPhone.Trim())) throw new BusinessException("手机号格式不正确，应为 11 位");

        customer.UpdateProfile(dto.FullName, dto.IdCard, dto.ContactPhone);
        if (_db.Entry(customer).State == EntityState.Modified) customer.BumpVersion();
    }

    public async Task Cancel(int id, string reason)
    {
        await StoredProcedures.CancelOrderAsync(_db, id, reason);
        await _coupons.ReleaseByOrderAsync(id);
        await _points.RefundByOrderAsync(id);
    }

    public async Task RequestEarlyReturn(int orderId, int customerId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);
            var order = await DbRowLock.LockOrderAsync(_db, orderId) ?? throw new BusinessException(MsgOrderNotFound);
            if (order.CustomerId != customerId) throw new BusinessException("无权操作该订单");
            if (order.OrderStatus is not ("已支付" or "租赁中")) throw new BusinessException("当前订单状态不可申请还车");
            if (order.EarlyReturnStatus == "待审核") throw new BusinessException("已提交还车申请，请等待门店审核");

            order.RequestEarlyReturn();
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public Task<bool> HasPendingEarlyReturn(int orderId) => _db.RentalOrders.AnyAsync(o => o.OrderId == orderId && o.EarlyReturnStatus == "待审核");

    public async Task ReviewEarlyReturn(int orderId, bool approve, string? rejectReason)
    {
        if (!approve && string.IsNullOrWhiteSpace(rejectReason)) throw new BusinessException("驳回时请填写原因，便于顾客了解后续处理方式");

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);
            var order = await DbRowLock.LockOrderAsync(_db, orderId) ?? throw new BusinessException(MsgOrderNotFound);

            if (order.OrderStatus is not ("已支付" or "租赁中")) throw new BusinessException($"订单当前状态为「{order.OrderStatus}」，还车申请已随订单结束，无需再审核");

            if (order.EarlyReturnStatus != "待审核") throw new BusinessException("该订单没有待审核的还车申请");

            order.ReviewEarlyReturn(approve, rejectReason);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task<string> Pickup(int orderId, int operatorId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);
            var order = await DbRowLock.LockOrderAsync(_db, orderId) ?? throw new BusinessException(MsgOrderNotFound);
            if (order.OrderStatus != "已支付")
                throw new BusinessException($"订单当前状态为「{order.OrderStatus}」，只有「已支付」的订单可以取车");

            var snap = await _db.OrderHandovers
                .FirstOrDefaultAsync(h => h.OrderId == orderId && h.Phase == OrderHandover.PhasePickup)
                ?? throw new BusinessException("请先登记取车验车（整车照 + 电量）再确认取车");
            if (string.IsNullOrWhiteSpace(snap.PhotoPaths))
                throw new BusinessException("取车验车至少需要 1 张整车照，请拍照后再确认取车");
            if (snap.BatteryLevel == null)
                throw new BusinessException("请登记交车时电量（0-100），这是还车电量的对照基准");

            order.ChangeStatus("租赁中");
            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            _logger.LogInformation("订单 {OrderNo} 由操作员 {OperatorId} 确认取车，状态转「租赁中」", order.OrderNo, operatorId);

            await _messages.SendAsync(
                ("customer", order.CustomerId),
                ("pickup", order.OrderNo),
                ("取车成功", $"订单 {order.OrderNo} 已交车，计费自 {AppClock.Now:yyyy-MM-dd HH:mm} 起。请按约定时间还车，逾期部分按小时租金倍数计收逾期费。"),
                ("success", "/my-orders", false));

            return "取车成功，已开始计费";
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task<OrderWarningListDto> GetWarnings(int warnDays = 3)
    {
        var now = AppClock.Now;
        var warnThreshold = now.AddDays(warnDays);

        var active = await _db.OrderOverviews.AsNoTracking()
            .Where(o => (o.OrderStatus == "租赁中" || o.OrderStatus == "已支付") && o.LeaseEnd <= warnThreshold)
            .OrderBy(o => o.LeaseEnd)
            .Select(o => new { o.OrderId, o.OrderNo, o.CustomerName, o.CustomerPhone, o.VehicleNo, o.LeaseEnd, o.OrderStatus })
            .ToListAsync();

        var warnings = active.Select(o =>
        {
            var isOverdue = o.LeaseEnd < now;
            return new OrderWarningDto
            {
                OrderId = o.OrderId,
                OrderNo = o.OrderNo,
                CustomerName = o.CustomerName ?? "未知",
                ContactPhone = o.CustomerPhone,
                VehicleNo = o.VehicleNo ?? "未知",
                LeaseEnd = o.LeaseEnd,
                OrderStatus = o.OrderStatus,
                WarningType = isOverdue ? "已逾期" : "即将到期",
                OverdueHours = isOverdue ? Math.Round((now - o.LeaseEnd).TotalHours, 1) : 0,
                RemainingHours = isOverdue ? 0 : Math.Round((o.LeaseEnd - now).TotalHours, 1)
            };
        }).ToList();

        return new OrderWarningListDto
        {
            Total = warnings.Count,
            OverdueCount = warnings.Count(w => w.WarningType == "已逾期"),
            SoonCount = warnings.Count(w => w.WarningType == "即将到期"),
            WarnDays = warnDays,
            Items = warnings
        };
    }
}
