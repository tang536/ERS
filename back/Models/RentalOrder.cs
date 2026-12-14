using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using ERental.Services;
using ERental.Data;

namespace ERental.Models;

[Table("rental_order")]
public class RentalOrder
{
    private const int OrderNoMaxLength = 30;

    private static readonly string[] LegalStatuses = ["待支付", "已支付", "租赁中", "已完结", "已取消"];

    private static readonly Dictionary<string, string[]> NextStatuses = new(StringComparer.Ordinal)
    {
        ["待支付"] = ["已支付", "已取消"],
        ["已支付"] = ["租赁中", "已取消"],
        ["租赁中"] = ["已完结"],
        ["已完结"] = [],
        ["已取消"] = [],
    };

    private static bool IsValidStatus(string? value) => value is not null && Array.IndexOf(LegalStatuses, value) >= 0;

    [Key]
    [Column("order_id")]
    public int OrderId { get; init; }

    [Required, MaxLength(30)]
    [Column("order_no")]
    public string OrderNo { get; private set; } = string.Empty;

    [Column("customer_id")]
    public int CustomerId { get; private set; }

    [ForeignKey("CustomerId")]
    public Customer? Customer { get; init; }

    [Column("vehicle_id")]
    public int VehicleId { get; private set; }

    [ForeignKey("VehicleId")]
    public Vehicle? Vehicle { get; init; }

    [Column("lease_start")]
    public DateTime LeaseStart { get; private set; }

    [Column("lease_end")]
    public DateTime LeaseEnd { get; private set; }

    [Column("actual_return")]
    public DateTime? ActualReturn { get; private set; }

    [Column("total_rent", TypeName = "decimal(10,2)")]
    public decimal TotalRent { get; private set; }

    [Column("deposit", TypeName = "decimal(10,2)")]
    public decimal Deposit { get; private set; }

    [Column("discount_amount", TypeName = "decimal(10,2)")]
    public decimal DiscountAmount { get; private set; }

    [Column("rent_discount", TypeName = "decimal(3,2)")]
    public decimal RentDiscount { get; private set; } = 1.00m;

    [Column("addon_fee", TypeName = "decimal(10,2)")]
    public decimal AddonFee { get; private set; }

    [Column("daily_rent", TypeName = "decimal(10,2)")]
    public decimal? DailyRent { get; private set; }

    [Column("price_factor", TypeName = "decimal(5,2)")]
    public decimal? PriceFactor { get; private set; }

    [Column("customer_coupon_id")]
    public int? CustomerCouponId { get; private set; }

    [Column("points_used")]
    public int PointsUsed { get; private set; }

    [NotMapped]
    public decimal PrepaidRent => Math.Round(TotalRent - DiscountAmount, 2);

    [ConcurrencyCheck]
    [MaxLength(10)]
    [Column("order_status")]
    public string OrderStatus { get; private set; } = "待支付";

    [Column("create_time")]
    public DateTime CreateTime { get; init; } = AppClock.Now;

    [MaxLength(64)]
    [Column("request_key")]
    public string? RequestKey { get; private set; }

    [MaxLength(200)]
    [Column("cancel_reason")]
    public string? CancelReason { get; private set; }

    [MaxLength(20)]
    [Column("early_return_status")]
    public string? EarlyReturnStatus { get; private set; }

    [Column("operator_id")]
    public int? OperatorId { get; private set; }

    private readonly List<PaymentRecord> _paymentRecords = [];
    [JsonIgnore] public IReadOnlyCollection<PaymentRecord> PaymentRecords => _paymentRecords;
    private readonly List<SettleRecord> _settleRecords = [];
    [JsonIgnore] public IReadOnlyCollection<SettleRecord> SettleRecords => _settleRecords;
    public static RentalOrder Create(
        (string OrderNo, int CustomerId, int VehicleId, int? OperatorId) basic,
        (DateTime LeaseStart, DateTime LeaseEnd) lease,
        (decimal TotalRent, decimal Deposit) pricing,
        string orderStatus = "待支付")
    {
        var (orderNo, customerId, vehicleId, operatorId) = basic;
        var (leaseStart, leaseEnd) = lease;
        var (totalRent, deposit) = pricing;

        if (string.IsNullOrWhiteSpace(orderNo)) throw new BusinessException("订单号不能为空");
        if (orderNo.Trim().Length > OrderNoMaxLength)
            throw new BusinessException($"订单号不能超过 {OrderNoMaxLength} 位");
        if (customerId <= 0 || vehicleId <= 0) throw new BusinessException("订单必须关联有效的顾客与车辆");
        if (leaseEnd < leaseStart) throw new BusinessException("租期结束时间不能早于开始时间");
        if (totalRent < 0 || deposit < 0) throw new BusinessException("租金与押金不能为负数");
        if (!IsValidStatus(orderStatus)) throw new BusinessException("订单状态值非法：" + orderStatus);

        return new RentalOrder
        {
            OrderNo = orderNo.Trim(),
            CustomerId = customerId,
            VehicleId = vehicleId,
            LeaseStart = leaseStart,
            LeaseEnd = leaseEnd,
            TotalRent = totalRent,
            Deposit = deposit,
            OperatorId = operatorId,
            OrderStatus = orderStatus,
        };
    }

    public void SetRequestKey(string? requestKey)
    {
        if (string.IsNullOrWhiteSpace(requestKey))
        {
            RequestKey = null;
            return;
        }

        var key = requestKey.Trim();
        if (key.Length > 64) throw new BusinessException("幂等键不能超过 64 位");
        RequestKey = key;
    }

    public void SetPricingSnapshot(decimal dailyRent, decimal priceFactor)
    {
        if (dailyRent < 0) throw new BusinessException("日租金不能为负数");
        if (priceFactor is < 0.01m or > 10m) throw new BusinessException("动态定价系数需在 0.01 ~ 10 之间");

        DailyRent = Math.Round(dailyRent, 2);
        PriceFactor = Math.Round(priceFactor, 2);
    }

    public void ApplyBenefits(decimal discountAmount, decimal rentDiscount, decimal addonFee, int? customerCouponId, int pointsUsed)
    {
        if (discountAmount < 0 || addonFee < 0) throw new BusinessException("优惠与增值服务金额不能为负数");
        if (rentDiscount is < 0.5m or > 1m) throw new BusinessException("会员折扣需在 0.5 ~ 1 之间");
        if (pointsUsed < 0) throw new BusinessException("抵扣积分不能为负数");

        var rentOnly = Math.Round(TotalRent - addonFee, 2);
        if (rentOnly < 0) throw new BusinessException("增值服务费不能超过订单总额");
        if (discountAmount > rentOnly + 0.01m) throw new BusinessException("优惠抵扣不能超过租金");

        DiscountAmount = Math.Round(discountAmount, 2);
        RentDiscount = rentDiscount;
        AddonFee = Math.Round(addonFee, 2);
        CustomerCouponId = customerCouponId;
        PointsUsed = pointsUsed;
    }

    public void Reschedule(DateTime start, DateTime end, decimal rentBeforeAddon)
    {
        if (end <= start) throw new BusinessException("还车时间必须晚于起租时间");
        LeaseStart = start;
        LeaseEnd = end;
        ApplyRent(rentBeforeAddon);
    }

    public void SwapVehicle(int vehicleId, decimal rentBeforeAddon)
    {
        if (vehicleId <= 0) throw new BusinessException("换车必须指定有效车辆");
        VehicleId = vehicleId;
        ApplyRent(rentBeforeAddon);
    }

    private void ApplyRent(decimal rentBeforeAddon)
    {
        if (rentBeforeAddon < 0) throw new BusinessException("租金不能为负数");
        TotalRent = Math.Round(rentBeforeAddon + AddonFee, 2);
        var rentOnly = Math.Round(TotalRent - AddonFee, 2);
        if (DiscountAmount > rentOnly) DiscountAmount = rentOnly;
    }

    public void ChangeStatus(string status)
    {
        if (!IsValidStatus(status)) throw new BusinessException("订单状态值非法：" + status);
        if (status == OrderStatus) return;
        var allowed = NextStatuses.GetValueOrDefault(OrderStatus) ?? [];
        if (!allowed.Contains(status, StringComparer.Ordinal))
            throw new BusinessException($"订单不能从「{OrderStatus}」直接变为「{status}」");
        OrderStatus = status;
    }

    public void Cancel(string? reason)
    {
        OrderStatus = "已取消";
        CancelReason = string.IsNullOrWhiteSpace(reason) ? CancelReason : reason.Trim();
    }

    public void MarkReturned(DateTime actualReturn)
    {
        ActualReturn = actualReturn;
        OrderStatus = "已完结";
    }

    public void RequestEarlyReturn() => EarlyReturnStatus = "待审核";

    public void ReviewEarlyReturn(bool approve, string? rejectReason = null)
    {
        EarlyReturnStatus = approve ? string.Empty : null;
        if (!approve && !string.IsNullOrWhiteSpace(rejectReason)) CancelReason = rejectReason.Trim();
    }

    public void ClearEarlyReturnFlag() => EarlyReturnStatus = string.Empty;
}
