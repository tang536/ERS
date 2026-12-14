using System.Text.Json.Serialization;
using ERental.Data;

namespace ERental.DTOs;

public class CreateOrderDto
{
    [JsonRequired]
    public int CustomerId { get; init; }
    [JsonRequired]
    public int VehicleId { get; init; }
    [JsonRequired]
    public DateTime LeaseStart { get; init; }
    [JsonRequired]
    public DateTime LeaseEnd { get; init; }
    public string PayType { get; init; } = "微信";

    public string? IdCard { get; init; }
    public string? ContactPhone { get; init; }
    public string? FullName { get; init; }

    public string? NewCustomerName { get; init; }
    public string? NewCustomerIdCard { get; init; }
    public string? NewCustomerPhone { get; init; }

    public int? CustomerCouponId { get; init; }
    public int PointsUsed { get; init; }
    public List<int> AddonIds { get; init; } = [];

    public string? RequestId { get; init; }
}

public class OnlineOrderDto
{
    [JsonRequired]
    public int VehicleId { get; init; }
    [JsonRequired]
    public DateTime LeaseStart { get; init; }
    [JsonRequired]
    public DateTime LeaseEnd { get; init; }
    public string PayType { get; init; } = "";

    public int? CustomerCouponId { get; init; }
    public int PointsUsed { get; init; }
    public List<int> AddonIds { get; init; } = [];

    public string? RequestId { get; init; }
}

public class SettleOrderDto
{
    [JsonRequired]
    public int OrderId { get; init; }
    [JsonRequired]
    public decimal DamageFee { get; init; }
    public string? Remark { get; init; }

    public string SupplementPayMethod { get; init; } = "线下";

    public bool RefundConfirmed { get; init; }
}

public class SettlePreviewDto
{
    public int OrderId { get; init; }
    public string OrderNo { get; init; } = string.Empty;
    public string CustomerName { get; init; } = string.Empty;
    public string VehicleNo { get; init; } = string.Empty;

    public DateTime LeaseStart { get; init; }
    public DateTime LeaseEnd { get; init; }

    public decimal PrepaidRent { get; init; }
    public decimal Deposit { get; init; }

    public decimal DailyRent { get; init; }
    public decimal PriceFactor { get; init; }
    public bool PriceFromSnapshot { get; init; }

    public decimal HourlyRent { get; init; }
    public decimal Multiplier { get; init; }

    public bool IsOverdue { get; init; }
    public int OverdueHours { get; init; }
    public decimal OverdueFee { get; init; }

    public decimal ActualRent { get; init; }
    public decimal RentTotal { get; init; }
    public int ActualHours { get; init; }

    public decimal RentDiff { get; init; }
    public decimal RefundAmount { get; init; }

    public decimal DamageMaintenanceThreshold { get; init; }

    public decimal SupplementAmount { get; init; }

    public string? PayType { get; init; }
}

public class OrderDto
{
    public int OrderId { get; init; }
    public string OrderNo { get; init; } = string.Empty;
    public string CustomerName { get; init; } = string.Empty;
    public string VehicleNo { get; init; } = string.Empty;
    public string? VehicleBrand { get; init; }
    public string? VehicleImageUrl { get; init; }
    public DateTime LeaseStart { get; init; }
    public DateTime LeaseEnd { get; init; }
    public decimal TotalRent { get; init; }

    public decimal DiscountAmount { get; init; }
    public decimal AddonFee { get; init; }
    public int PointsUsed { get; init; }
    public int? CustomerCouponId { get; init; }
    public decimal RentDiscount { get; init; }
    public decimal? DailyRent { get; init; }
    public decimal? PriceFactor { get; init; }

    public decimal? ActualRent { get; init; }

    public decimal Deposit { get; init; }
    public string OrderStatus { get; init; } = string.Empty;
    public DateTime CreateTime { get; init; }

    public string? EarlyReturnStatus { get; init; }

    public bool IsOverdue { get; init; }

    public DateTime? PayDeadline { get; set; }

    public int PayRemainSeconds { get; set; }

    public string? PayType { get; init; }
}

public class RentableVehicleDto
{
    public int VehicleId { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public string? Brand { get; init; }
    public string VehicleStatus { get; init; } = string.Empty;
    public decimal DailyRent { get; init; }
    public decimal HourlyRent { get; init; }
    public decimal Deposit { get; init; }
    public bool CustomPriced { get; init; }

    public string? ImageUrl { get; init; }

    public DateTime? BuyTime { get; init; }

    public int OrderCount { get; init; }
}

public class RentEstimateDto
{
    public int Hours { get; init; }

    public int Days { get; init; }

    public decimal DailyRent { get; init; }

    public decimal HourlyRent { get; init; }

    public decimal Deposit { get; init; }
    public decimal Discount { get; init; }

    public decimal PriceFactor { get; init; } = 1.00m;

    public decimal TotalRent { get; init; }
    public decimal Payable { get; init; }

    public decimal DepositBase { get; init; }

    public string? CreditNote { get; init; }

    public int MaxLeaseDays { get; init; }
}

public class NotificationDto
{
    public int MessageId { get; init; }
    public string Id { get; init; } = string.Empty;
    public string Level { get; init; } = "info";
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public DateTime Time { get; init; } = AppClock.Now;
    public string? Link { get; init; }
    public bool IsRead { get; set; }
    public DateTime? ReadTime { get; set; }
}

public class EarlyReturnReviewDto
{
    [JsonRequired]
    public bool Approve { get; init; }
    public string? RejectReason { get; init; }
    [JsonRequired]
    public decimal DamageFee { get; init; }
    public string? Remark { get; init; }
}

public class NotificationListDto
{
    public List<NotificationDto> Items { get; init; } = [];
    public int Unread { get; init; }
    public int Total { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
}

public class NotificationReadRequest
{
    public List<int>? Ids { get; init; }
}

public class RenewalRequest
{
    [JsonRequired]
    public int OrderId { get; init; }
    [JsonRequired]
    public int Days { get; init; }
}

public class OrderCreatedDto
{
    public int OrderId { get; init; }
    public string OrderNo { get; init; } = string.Empty;
    public DateTime LeaseStart { get; init; }
    public DateTime LeaseEnd { get; init; }
    public decimal TotalRent { get; init; }
    public decimal Deposit { get; init; }
    public string OrderStatus { get; init; } = string.Empty;
    public decimal DiscountAmount { get; init; }
    public decimal AddonFee { get; init; }
    public decimal Payable { get; init; }
}

public class OrderWarningDto
{
    public int OrderId { get; init; }
    public string OrderNo { get; init; } = string.Empty;
    public string CustomerName { get; init; } = string.Empty;
    public string? ContactPhone { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public DateTime LeaseEnd { get; init; }
    public string OrderStatus { get; init; } = string.Empty;
    public string WarningType { get; init; } = string.Empty;
    public double OverdueHours { get; init; }
    public double RemainingHours { get; init; }
}

public class OrderWarningListDto
{
    public int Total { get; init; }
    public int OverdueCount { get; init; }
    public int SoonCount { get; init; }
    public int WarnDays { get; init; }
    public List<OrderWarningDto> Items { get; init; } = [];
}

public class RenewalDto
{
    public int RenewalId { get; init; }
    public int OrderId { get; init; }
    public int RenewalDays { get; init; }
    public decimal RenewalFee { get; init; }
    public DateTime OldEndTime { get; init; }
    public DateTime NewEndTime { get; init; }
    public DateTime RenewalTime { get; init; }
}
