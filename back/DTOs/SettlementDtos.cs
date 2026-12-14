namespace ERental.DTOs;

public static class SupplementPayMethods
{
    public const string CustomerChoice = "待顾客选择";
    public const string Cash = "现金";
}

public class MySettleDto
{
    public int SettleId { get; set; }
    public int OrderId { get; set; }
    public string OrderNo { get; set; } = "";
    public string VehicleNo { get; set; } = "";
    public DateTime SettleTime { get; set; }
    public decimal ActualRent { get; set; }
    public decimal OverdueFee { get; set; }
    public decimal DamageFee { get; set; }
    public decimal RefundAmount { get; set; }
    public decimal SupplementAmount { get; set; }
    public decimal SupplementPaid { get; set; }
    public bool SupplementCollected { get; set; }
    public string? PaidChannel { get; set; }
    public int? PendingPayId { get; set; }
    public string? Remark { get; set; }
}

public class SettleListDto
{
    public int SettleId { get; set; }
    public int OrderId { get; set; }
    public decimal ActualRent { get; set; }
    public decimal OverdueFee { get; set; }
    public decimal DamageFee { get; set; }
    public decimal RefundAmount { get; set; }
    public decimal SupplementAmount { get; set; }
    public decimal SupplementPaid { get; set; }
    public bool SupplementCollected { get; set; }
    public string? SupplementChannel { get; set; }
    public int? SupplementPendingPayId { get; set; }
    public DateTime SettleTime { get; set; }
    public int? OperatorId { get; set; }
    public string? Remark { get; set; }
    public SettleOrderBriefDto? RentalOrder { get; set; }
}

public class SettleOrderBriefDto
{
    public string? OrderNo { get; set; }
    public string? VehicleNo { get; set; }
    public string? CustomerName { get; set; }
}

public class ReconcileDto
{
    public string StartDate { get; init; } = "";
    public string EndDate { get; init; } = "";
    public int OrderCount { get; init; }
    public int PaidCount { get; init; }
    public int SettleCount { get; init; }
    public decimal ExpectedRent { get; init; }
    public decimal ExpectedDeposit { get; init; }
    public decimal ExpectedTotal { get; init; }
    public decimal ActualReceived { get; init; }
    public decimal TotalRefund { get; init; }
    public decimal TotalSupplement { get; init; }
    public decimal NetIncome { get; init; }
    public decimal Difference { get; init; }
    public bool IsBalanced { get; init; }
    public string Remark { get; init; } = "";

    public List<ReconcileChannelDto> Channels { get; init; } = [];

    public List<ReconcileIssueDto> Issues { get; init; } = [];
}

public class ReconcileChannelDto
{
    public string Channel { get; init; } = "";
    public bool IsElectronic { get; init; }
    public int SystemCount { get; init; }
    public decimal SystemAmount { get; init; }
    public int FlowCount { get; init; }
    public decimal FlowAmount { get; init; }
    public decimal RefundAmount { get; init; }
    public decimal NetAmount { get; init; }
    public decimal Difference { get; init; }
    public string Note { get; init; } = "";
}

public class ReconcileIssueDto
{
    public string OrderNo { get; init; } = "";
    public string Channel { get; init; } = "";
    public string Kind { get; init; } = "";
    public decimal Amount { get; init; }
    public decimal Expected { get; init; }
    public string Detail { get; init; } = "";
}

public class SettlePageDto
{
    public int Total { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public List<SettleListDto> Items { get; set; } = [];
}

public class HandoverDto
{
    public int HandoverId { get; set; }
    public int OrderId { get; set; }
    public string Phase { get; set; } = string.Empty;
    public int? BatteryLevel { get; set; }
    public List<string> Photos { get; set; } = [];
    public string? ConditionNote { get; set; }
    public int? OperatorId { get; set; }
    public DateTime CreateTime { get; set; }
}

public class SaveHandoverDto
{
    public int OrderId { get; set; }
    public string Phase { get; set; } = string.Empty;
    public int? BatteryLevel { get; set; }
    public string? PhotoPaths { get; set; }
    public string? ConditionNote { get; set; }
}

public class SettleResultDto
{
    public int SettleId { get; init; }
    public int OrderId { get; init; }
    public decimal ActualRent { get; init; }
    public decimal OverdueFee { get; init; }
    public decimal DamageFee { get; init; }
    public decimal RefundAmount { get; init; }
    public decimal SupplementAmount { get; init; }
    public bool NeedCollect { get; init; }
}

public class SupplementBillDto
{
    public int SettleId { get; set; }
    public int OrderId { get; set; }
    public string OrderNo { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string VehicleNo { get; set; } = "";

    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    public bool Collected { get; set; }
    public string? Channel { get; set; }
    public int? PendingPayId { get; set; }
    public string? PendingChannel { get; set; }

    public decimal OverdueFee { get; set; }
    public int OverdueHours { get; set; }
    public DateTime SettleTime { get; set; }
    public DateTime? PaidTime { get; set; }
}

public class SupplementCollectDto
{
    public string Channel { get; set; } = "现金";
}

public class SupplementCollectResultDto
{
    public int SettleId { get; set; }
    public int? PayId { get; set; }
    public string Channel { get; set; } = "";
    public decimal Amount { get; set; }
    public bool Paid { get; set; }
    public string PayUrl { get; set; } = "";
    public string QrCode { get; set; } = "";
    public string PayMode { get; set; } = "";
    public bool RealPay { get; set; }
    public string Message { get; set; } = "";
}
