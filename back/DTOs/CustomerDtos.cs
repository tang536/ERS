using System.Text.Json.Serialization;

namespace ERental.DTOs;

public class CustomerCreateDto
{
    public string? LoginAccount { get; init; }
    public string? IdCard { get; init; }
    public string? FullName { get; init; }
    public string? ContactPhone { get; init; }
    public string? MemberLevel { get; init; }
}

public class CustomerUpdateDto
{
    public string? FullName { get; init; }
    public string? IdCard { get; init; }
    public string? ContactPhone { get; init; }
    public string? MemberLevel { get; init; }
    [JsonRequired]
    public int Version { get; init; }
}

public class CustomerRecordRowDto
{
    public int OrderId { get; init; }
    public string OrderNo { get; init; } = string.Empty;
    public string VehicleNo { get; init; } = string.Empty;
    public string? Brand { get; init; }
    public DateTime LeaseStart { get; init; }
    public DateTime LeaseEnd { get; init; }
    public DateTime? ActualReturn { get; init; }
    public decimal TotalRent { get; init; }
    public decimal Deposit { get; init; }
    public string OrderStatus { get; init; } = string.Empty;
    public decimal PaidAmount { get; init; }
    public decimal RefundAmount { get; init; }
    public string PayTypes { get; init; } = string.Empty;
    public DateTime CreateTime { get; init; }
}

public class CustomerRecordsDto
{
    public int CustomerId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string MemberLevel { get; init; } = string.Empty;
    public decimal MemberDiscount { get; init; }
    public int OrderCount { get; init; }
    public decimal TotalRent { get; init; }
    public decimal TotalDeposit { get; init; }
    public decimal TotalPaid { get; init; }
    public decimal TotalRefund { get; init; }
    public List<CustomerRecordRowDto> Rows { get; init; } = [];
}
