namespace ERental.DTOs;

public class DrillRowDto
{
    public string Key { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public int OrderCount { get; init; }
    public int PayCount { get; init; }
    public decimal Rent { get; init; }
    public decimal Deposit { get; init; }
    public decimal Received { get; init; }
    public decimal Refund { get; init; }
    public decimal Net { get; init; }
    public decimal Share { get; init; }
    public string Ext { get; init; } = string.Empty;
}

public class FinanceDrillDto
{
    public string Dimension { get; init; } = "time";
    public string DimensionName { get; init; } = string.Empty;
    public string From { get; init; } = string.Empty;
    public string To { get; init; } = string.Empty;

    public decimal TotalRent { get; init; }
    public decimal TotalDeposit { get; init; }
    public decimal TotalReceived { get; init; }
    public decimal TotalRefund { get; init; }
    public decimal NetIncome { get; set; }
    public int OrderCount { get; init; }
    public int PayCount { get; init; }

    public List<string> Columns { get; set; } = [];
    public List<DrillRowDto> Rows { get; set; } = [];
}

public class VehicleStatRowDto
{
    public int VehicleId { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public string? Brand { get; init; }
    public string VehicleStatus { get; init; } = string.Empty;
    public int OrderCount { get; init; }
    public decimal RentHours { get; init; }
    public decimal Revenue { get; init; }
    public int MaintenanceCount { get; init; }
    public decimal MaintenanceFee { get; init; }
    public string? LastRentTime { get; init; }
}

public class VehicleStatDto
{
    public string From { get; init; } = string.Empty;
    public string To { get; init; } = string.Empty;
    public int TotalVehicles { get; init; }
    public int IdleVehicles { get; init; }
    public decimal TotalRentHours { get; init; }
    public decimal TotalRevenue { get; init; }
    public int TotalMaintenanceCount { get; init; }
    public decimal TotalMaintenanceFee { get; init; }
    public List<VehicleStatRowDto> Rows { get; init; } = [];
}

public class FaultTypeStatDto
{
    public string FaultType { get; init; } = string.Empty;
    public int Count { get; init; }
    public decimal Fee { get; init; }
    public decimal Share { get; set; }
}

public class MaintenanceRankDto
{
    public int VehicleId { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public string? Brand { get; init; }
    public int Count { get; init; }
    public decimal Fee { get; init; }
}

public class MaintenanceStatDto
{
    public string From { get; init; } = string.Empty;
    public string To { get; init; } = string.Empty;
    public int TotalCount { get; init; }
    public decimal TotalFee { get; init; }
    public Dictionary<string, decimal> MonthlyFee { get; init; } = new();
    public List<FaultTypeStatDto> FaultTypes { get; init; } = [];
    public List<MaintenanceRankDto> TopVehicles { get; init; } = [];
}

public class DamageCostMonthDto
{
    public string Month { get; init; } = string.Empty;
    public decimal DamageIncome { get; init; }
    public decimal RepairCost { get; init; }
    public decimal Gap { get; init; }
}

public class DamageCostDto
{
    public string From { get; init; } = string.Empty;
    public string To { get; init; } = string.Empty;
    public decimal DamageIncome { get; init; }
    public int DamageSettleCount { get; init; }
    public decimal RepairCost { get; init; }
    public int RepairOrderCount { get; init; }
    public decimal Gap { get; init; }
    public decimal Coverage { get; init; }
    public List<DamageCostMonthDto> Monthly { get; init; } = [];
}
