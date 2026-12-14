namespace ERental.Models;

public record VisualReport
{
    public decimal TotalRevenue { get; init; }
    public int TotalOrders { get; init; }
    public int TotalCustomers { get; init; }
    public decimal TotalMaintenanceFee { get; init; }
    public Dictionary<string, decimal>? MonthlyRevenue { get; init; }
    public Dictionary<string, int>? VehicleStatusStats { get; init; }
    public Dictionary<string, int>? OrderStatusStats { get; init; }

    public decimal TodayRevenue { get; init; }
    public int TodayOrders { get; init; }
    public int RentedCount { get; init; }
    public int FreeCount { get; init; }
    public int ActiveOrderCount { get; init; }
    public int OverdueCount { get; init; }
    public int ExpiringCount { get; init; }
    public int PendingPayCount { get; init; }
    public int MaintenanceCount { get; init; }
    public int IncompleteProfileCount { get; init; }
    public int MaintenanceDueCount { get; init; }

    public decimal VehicleUsageRate { get; init; }

    public int RentedVehicleCount { get; init; }

    public int TotalVehicleCount { get; init; }

    public decimal AvgRentHours { get; init; }

    public decimal RevenuePerVehicle { get; init; }

    public decimal CancelRate { get; init; }

    public Dictionary<string, int>? OrderTrend { get; init; }
}
