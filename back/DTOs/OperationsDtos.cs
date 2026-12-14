using System.Text.Json.Serialization;

namespace ERental.DTOs;

public class CouponDto
{
    public int CouponId { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public decimal MinAmount { get; init; }
    public DateTime ValidFrom { get; init; }
    public DateTime ValidTo { get; init; }
    public int TotalQty { get; init; }
    public int IssuedQty { get; init; }
    public int PerLimit { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTime CreateTime { get; init; }
    public string? RedeemCode { get; init; }
    public bool RedeemOpen { get; init; }
    public string? ImageUrl { get; init; }
}

public class CouponInput
{
    [JsonRequired] public string Name { get; init; } = string.Empty;
    [JsonRequired] public decimal Amount { get; init; }
    public decimal MinAmount { get; init; }
    [JsonRequired] public DateTime ValidFrom { get; init; }
    [JsonRequired] public DateTime ValidTo { get; init; }
    public int TotalQty { get; init; }
    public int PerLimit { get; init; } = 1;
    public string? RedeemCode { get; init; }
    public bool RedeemOpen { get; init; }
    public string? ImageUrl { get; init; }
}

public class CouponRedeemInput
{
    [JsonRequired] public string Code { get; init; } = string.Empty;
}

public class CouponQrTokenDto
{
    public string Token { get; init; } = string.Empty;
    public DateTime ExpiresAt { get; init; }
}

public class CouponVerifyDto
{
    public int CustomerCouponId { get; init; }
    public int CouponId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public decimal MinAmount { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTime ExpireTime { get; init; }
    public DateTime? UseTime { get; init; }
    public int? OrderId { get; init; }
    public int CustomerId { get; init; }
    public string CustomerName { get; init; } = string.Empty;
    public string? ContactPhone { get; init; }
    public string? IdCardMasked { get; init; }
    public string MemberLevel { get; init; } = string.Empty;
    public string? ImageUrl { get; init; }
    public bool Usable { get; init; }
}

public class GrantCouponInput
{
    [JsonRequired] public int CouponId { get; init; }
    public List<int> CustomerIds { get; init; } = [];
}

public class MyCouponDto
{
    public int Id { get; init; }
    public int CouponId { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public decimal MinAmount { get; init; }
    public DateTime ExpireTime { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTime ReceiveTime { get; init; }
    public int? OrderId { get; init; }
    public string? Code { get; init; }
    public string? ImageUrl { get; init; }
}

public class AddonDto
{
    public int AddonId { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal Price { get; init; }
    public string Unit { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string Status { get; init; } = string.Empty;
    public int SortNo { get; init; }
    public string? ImageUrl { get; init; }
    public int StockQty { get; init; }
    public int LowStockThreshold { get; init; }
    public bool LowStock { get; init; }
}

public class AddonInput
{
    [JsonRequired] public string Name { get; init; } = string.Empty;
    [JsonRequired] public decimal Price { get; init; }
    [JsonRequired] public string Unit { get; init; } = "一次性";
    public string? Description { get; init; }
    public int SortNo { get; init; }
    public string? ImageUrl { get; init; }
    public int StockQty { get; init; } = -1;
    public int LowStockThreshold { get; init; }
}

public class OrderAddonDto
{
    public string Name { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public decimal Price { get; init; }
    public int Qty { get; init; }
    public decimal Amount { get; init; }
}

public class PointSummaryDto
{
    public int Balance { get; init; }
    public int MaxRedeem { get; init; }
    public decimal MaxRedeemAmount { get; init; }
    public string Rule { get; init; } = "结算实付租金 1 元得 1 分；100 分抵 1 元，单笔最多抵租金的 10%";
    public List<PointLogDto> Logs { get; init; } = [];
}

public class PointLogDto
{
    public int ChangeAmount { get; init; }
    public int Balance { get; init; }
    public string Source { get; init; } = string.Empty;
    public string? Remark { get; init; }
    public int? OrderId { get; init; }
    public DateTime CreateTime { get; init; }
}

public class PointRedeemPreviewDto
{
    public int Points { get; init; }
    public decimal Amount { get; init; }
    public int MaxPoints { get; init; }
    public decimal MaxAmount { get; init; }
}

public class ShiftDto
{
    public int ShiftId { get; init; }
    public string ShiftNo { get; init; } = string.Empty;
    public string OperatorName { get; init; } = string.Empty;
    public DateTime OpenTime { get; init; }
    public DateTime? CloseTime { get; init; }
    public decimal OpeningCash { get; init; }
    public decimal CashCollected { get; init; }
    public decimal CashActual { get; init; }
    public decimal Difference { get; init; }
    public decimal AlipayAmount { get; init; }
    public decimal WechatAmount { get; init; }
    public decimal BankAmount { get; init; }
    public int OrderCount { get; init; }
    public int SettleCount { get; init; }
    public string Status { get; init; } = string.Empty;
    public string? Note { get; init; }
    public bool IsCurrent { get; init; }
}

public class OpenShiftInput
{
    public decimal OpeningCash { get; init; }
}

public class CloseShiftInput
{
    [JsonRequired] public int ShiftId { get; init; }
    [JsonRequired] public decimal CashActual { get; init; }
    public string? Note { get; init; }
}

public class ChangeVehicleInput
{
    [JsonRequired] public int OrderId { get; init; }
    [JsonRequired] public int NewVehicleId { get; init; }
    public string? Reason { get; init; }
}

public class RescheduleInput
{
    [JsonRequired] public int OrderId { get; init; }
    [JsonRequired] public DateTime LeaseStart { get; init; }
    [JsonRequired] public DateTime LeaseEnd { get; init; }
    public string? Reason { get; init; }
}

public class OrderChangeDto
{
    public int ChangeId { get; init; }
    public int OrderId { get; init; }
    public string ChangeType { get; init; } = string.Empty;
    public int? OldVehicleId { get; init; }
    public int? NewVehicleId { get; init; }
    public DateTime? OldStart { get; init; }
    public DateTime? OldEnd { get; init; }
    public DateTime? NewStart { get; init; }
    public DateTime? NewEnd { get; init; }
    public decimal OldRent { get; init; }
    public decimal NewRent { get; init; }
    public decimal DiffAmount { get; init; }
    public string? Reason { get; init; }
    public DateTime CreateTime { get; init; }
}

public class OrderChangePreviewDto
{
    public int OrderId { get; init; }
    public string ChangeType { get; init; } = string.Empty;
    public decimal OldRent { get; init; }
    public decimal NewRent { get; init; }
    public decimal DiffAmount { get; init; }
    public decimal NewDailyRent { get; init; }
    public decimal NewPriceFactor { get; init; }
    public decimal NewHourlyRent { get; init; }
    public int BillableHours { get; init; }
    public string SettleMode { get; init; } = string.Empty;
}

public class VehicleArchiveDto
{
    public int VehicleId { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public string? Brand { get; init; }
    public string VehicleStatus { get; init; } = string.Empty;
    public string? ImageUrl { get; init; }
    public string? FrameNumber { get; init; }
    public DateTime? BuyTime { get; init; }
    public decimal? BuyPrice { get; init; }
    public decimal? DailyRent { get; init; }
    public decimal? Deposit { get; init; }
    public decimal TotalRevenue { get; init; }
    public decimal MaintenanceCost { get; init; }
    public int OrderCount { get; init; }
    public List<VehicleArchiveEventDto> Events { get; init; } = [];
}

public class VehicleArchiveEventDto
{
    public DateTime Time { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? Detail { get; init; }
    public decimal? Amount { get; init; }
    public string? Status { get; init; }
}

public class ContractDto
{
    public int ContractId { get; init; }
    public string ContractNo { get; init; } = string.Empty;
    public int OrderId { get; init; }
    public string Version { get; init; } = string.Empty;
    public string ContentHash { get; init; } = string.Empty;
    public string? SignatureUrl { get; init; }
    public DateTime SignTime { get; init; }
    public string Status { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
}

public class SignContractInput
{
    [JsonRequired] public int OrderId { get; init; }
    [JsonRequired] public string SignatureData { get; init; } = string.Empty;
}

public class ChangeStatusDto
{
    [JsonRequired] public string Status { get; init; } = string.Empty;
}
