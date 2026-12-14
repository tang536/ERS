using System.ComponentModel.DataAnnotations.Schema;

namespace ERental.Models;

public class OrderOverviewView
{
    [Column("order_id")]
    public int OrderId { get; init; }

    [Column("order_no")]
    public string OrderNo { get; init; } = string.Empty;

    [Column("customer_id")]
    public int CustomerId { get; init; }

    [Column("customer_name")]
    public string? CustomerName { get; init; }

    [Column("customer_phone")]
    public string? CustomerPhone { get; init; }

    [Column("customer_id_card")]
    public string? CustomerIdCard { get; init; }

    [Column("vehicle_id")]
    public int VehicleId { get; init; }

    [Column("vehicle_no")]
    public string? VehicleNo { get; init; }

    [Column("vehicle_brand")]
    public string? VehicleBrand { get; init; }

    [Column("vehicle_image_url")]
    public string? VehicleImageUrl { get; init; }

    [Column("lease_start")]
    public DateTime LeaseStart { get; init; }

    [Column("lease_end")]
    public DateTime LeaseEnd { get; init; }

    [Column("actual_return")]
    public DateTime? ActualReturn { get; init; }

    [Column("total_rent")]
    public decimal TotalRent { get; init; }

    [Column("discount_amount")]
    public decimal DiscountAmount { get; init; }

    [Column("addon_fee")]
    public decimal AddonFee { get; init; }

    [Column("points_used")]
    public int PointsUsed { get; init; }

    [Column("customer_coupon_id")]
    public int? CustomerCouponId { get; init; }

    [Column("rent_discount")]
    public decimal RentDiscount { get; init; }

    [Column("daily_rent")]
    public decimal? DailyRent { get; init; }

    [Column("price_factor")]
    public decimal? PriceFactor { get; init; }

    [Column("deposit")]
    public decimal Deposit { get; init; }

    [Column("order_status")]
    public string OrderStatus { get; init; } = string.Empty;

    [Column("create_time")]
    public DateTime CreateTime { get; init; }

    [Column("cancel_reason")]
    public string? CancelReason { get; init; }

    [Column("early_return_status")]
    public string? EarlyReturnStatus { get; init; }

    [Column("operator_id")]
    public int? OperatorId { get; init; }

    [Column("actual_rent")]
    public decimal? ActualRent { get; init; }

    [Column("pay_type")]
    public string? PayType { get; init; }

    [Column("is_overdue")]
    public int IsOverdue { get; init; }

    [Column("billable_hours")]
    public int BillableHours { get; init; }
}

public class SettlementBillView
{
    [Column("settle_id")]
    public int SettleId { get; init; }

    [Column("order_id")]
    public int OrderId { get; init; }

    [Column("actual_rent")]
    public decimal ActualRent { get; init; }

    [Column("overdue_fee")]
    public decimal OverdueFee { get; init; }

    [Column("damage_fee")]
    public decimal DamageFee { get; init; }

    [Column("refund_amount")]
    public decimal RefundAmount { get; init; }

    [Column("supplement_amount")]
    public decimal SupplementAmount { get; init; }

    [Column("settle_time")]
    public DateTime SettleTime { get; init; }

    [Column("operator_id")]
    public int? OperatorId { get; init; }

    [Column("remark")]
    public string? Remark { get; init; }

    [Column("order_no")]
    public string? OrderNo { get; init; }

    [Column("customer_id")]
    public int? CustomerId { get; init; }

    [Column("customer_name")]
    public string? CustomerName { get; init; }

    [Column("vehicle_no")]
    public string? VehicleNo { get; init; }

    [Column("supplement_paid")]
    public decimal SupplementPaid { get; init; }

    [Column("supplement_collected")]
    public int SupplementCollected { get; init; }

    [Column("supplement_channel")]
    public string? SupplementChannel { get; init; }

    [Column("supplement_pending_pay_id")]
    public int? SupplementPendingPayId { get; init; }
}

public class VehicleMaintenanceDueView
{
    [Column("vehicle_id")]
    public int VehicleId { get; init; }

    [Column("vehicle_no")]
    public string VehicleNo { get; init; } = string.Empty;

    [Column("brand")]
    public string? Brand { get; init; }

    [Column("vehicle_status")]
    public string VehicleStatus { get; init; } = string.Empty;

    [Column("buy_time")]
    public DateTime? BuyTime { get; init; }

    [Column("last_finish_time")]
    public DateTime? LastFinishTime { get; init; }

    [Column("basis_time")]
    public DateTime? BasisTime { get; init; }

    [Column("days_since")]
    public int? DaysSince { get; init; }

    [Column("cycle_days")]
    public int CycleDays { get; init; }

    [Column("is_due")]
    public int IsDue { get; init; }
}
