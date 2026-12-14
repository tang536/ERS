using System.Text.Json.Serialization;
using ERental.Data;

namespace ERental.DTOs;

public class CheckRequest
{
    [JsonRequired]
    public int VehicleId { get; init; }
    public string ActualStatus { get; init; } = string.Empty;
    public string? DiffDesc { get; init; }
}

public class GenReportRequest
{
    public DateTime Date { get; init; } = AppClock.Now;
}
