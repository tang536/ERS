namespace ERental.DTOs;

public class PaymentDto
{
    public int PayId { get; init; }
    public int OrderId { get; init; }
    public string OrderNo { get; init; } = string.Empty;
    public string CustomerName { get; init; } = string.Empty;
    public string VehicleNo { get; init; } = string.Empty;
    public decimal PayAmount { get; init; }
    public string PayType { get; init; } = string.Empty;
    public string PayStatus { get; init; } = string.Empty;
    public decimal RefundAmount { get; init; }
    public string TransactionNo { get; init; } = string.Empty;
    public DateTime? PayTime { get; init; }
}

public class MockNotifyResult
{
    public bool Accepted { get; init; }
    public string Message { get; init; } = string.Empty;

    public static MockNotifyResult Ok(string msg) => new() { Accepted = true, Message = msg };
    public static MockNotifyResult Fail(string msg) => new() { Accepted = false, Message = msg };
}
