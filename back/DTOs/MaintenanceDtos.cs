using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;

namespace ERental.DTOs;

public class MaintenanceOrderDto
{
    public int WorkOrderId { get; init; }
    public string WorkOrderNo { get; init; } = string.Empty;
    public int VehicleId { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public string? Brand { get; init; }
    public string? FaultType { get; init; }
    public string? FaultDescription { get; init; }
    public decimal MaintainFee { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTime CreateTime { get; init; }
    public DateTime? FinishTime { get; init; }
    public int? OperatorId { get; init; }
    public string? FaultImage { get; init; }
}

public class ScrapRecordDto
{
    public int ScrapId { get; init; }
    public int VehicleId { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public string? Brand { get; init; }
    public string? ScrapReason { get; init; }
    public DateTime ScrapTime { get; init; }
    public int? OperatorId { get; init; }
}

public class CreateMaintenanceRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "请选择故障车辆")]
    public int VehicleId { get; init; }

    [MaxLength(50, ErrorMessage = "故障类型过长")]
    public string? FaultType { get; init; }

    [Required(ErrorMessage = "请填写故障描述")]
    [MaxLength(200, ErrorMessage = "故障描述不得超过 200 字")]
    public string FaultDescription { get; init; } = string.Empty;

    [MaxLength(500, ErrorMessage = "照片路径过长")]
    public string? FaultImage { get; init; }
}

public class CompleteMaintenanceRequest
{
    [Range(0, 999999.99, ErrorMessage = "维修费用不能为负数")]
    public decimal Fee { get; init; }
}

public class UpdateMaintenanceRequest
{
    [MaxLength(50, ErrorMessage = "故障类型过长")]
    public string? FaultType { get; init; }

    [Required(ErrorMessage = "请填写故障描述")]
    [MaxLength(200, ErrorMessage = "故障描述不得超过 200 字")]
    public string FaultDescription { get; init; } = string.Empty;

    [MaxLength(500, ErrorMessage = "照片路径过长")]
    public string? FaultImage { get; init; }
}

public class ScrapRequest
{
    [JsonRequired]
    public int VehicleId { get; init; }
    public string Reason { get; init; } = "";
}
