namespace ERental.DTOs;

public class OrderTimelineEventDto
{
    public string Kind { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? Detail { get; init; }
    public DateTime? Time { get; init; }
    public decimal? Amount { get; init; }
}

public class OrderTimelineDto
{
    public int OrderId { get; init; }
    public string OrderNo { get; init; } = string.Empty;
    public string OrderStatus { get; init; } = string.Empty;
    public List<OrderTimelineEventDto> Events { get; init; } = [];
}

public class VehicleCalendarSlotDto
{
    public int OrderId { get; init; }
    public string OrderNo { get; init; } = string.Empty;
    public string CustomerName { get; init; } = string.Empty;
    public DateTime LeaseStart { get; init; }
    public DateTime LeaseEnd { get; init; }
    public string OrderStatus { get; init; } = string.Empty;
}

public class VehicleCalendarDto
{
    public int VehicleId { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string VehicleStatus { get; init; } = string.Empty;
    public List<VehicleCalendarSlotDto> Slots { get; init; } = [];
}

public class VehicleCalendarResultDto
{
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public List<VehicleCalendarDto> Vehicles { get; init; } = [];
}
