using System.Text.Json.Serialization;

namespace ERental.DTOs;

public class VehicleQrDetailDto
{
    public int VehicleId { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public string? Brand { get; init; }
    public string? FrameNumber { get; init; }
    public string VehicleStatus { get; init; } = string.Empty;
    public DateTime? BuyTime { get; init; }
    public decimal? BuyPrice { get; init; }
    public decimal? DailyRent { get; init; }
    public decimal? Deposit { get; init; }
    public string? QrCode { get; init; }
    public bool Rented { get; init; }
    public VehicleOrderBriefDto? CurrentOrder { get; init; }
    public List<VehicleOrderBriefDto> Orders { get; init; } = [];
}

public class VehicleOrderBriefDto
{
    public int OrderId { get; init; }
    public string OrderNo { get; init; } = string.Empty;
    public string? CustomerName { get; init; }
    public string? ContactPhone { get; init; }
    public DateTime LeaseStart { get; init; }
    public DateTime LeaseEnd { get; init; }
    public DateTime? ActualReturn { get; init; }
    public string OrderStatus { get; init; } = string.Empty;
    public decimal TotalRent { get; init; }
    public decimal Deposit { get; init; }
}

public class PopularVehicleDto
{
    public int VehicleId { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public string? Brand { get; init; }
    public string? ImageUrl { get; init; }
    public string VehicleStatus { get; init; } = string.Empty;
    public decimal DailyRent { get; init; }
    public decimal HourlyRent { get; init; }
    public decimal Deposit { get; init; }
    public int OrderCount { get; init; }
}

public class SetVehicleImageUrlDto
{
    public string? Url { get; init; }
}

public class ChangeVehicleStatusDto
{
    public string Status { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
}

public class BatchVehicleItemResult
{
    public int Index { get; init; }
    public string? VehicleNo { get; set; }
    public bool Success { get; set; }
    public string? Error { get; set; }
    public int? VehicleId { get; set; }
}

public class BatchVehicleResultDto
{
    public int Total { get; init; }
    public int SuccessCount { get; set; }
    public List<BatchVehicleItemResult> Items { get; init; } = [];
}

public class BatchVehicleUpdateDto
{
    public List<int> Ids { get; init; } = [];

    [JsonRequired]
    public bool ApplyStatus { get; init; }
    public string? VehicleStatus { get; init; }

    [JsonRequired]
    public bool ApplyDailyRent { get; init; }
    public decimal? DailyRent { get; init; }

    [JsonRequired]
    public bool ApplyDeposit { get; init; }
    public decimal? Deposit { get; init; }

    [JsonRequired]
    public bool ApplyBrand { get; init; }
    public string? Brand { get; init; }
}

public class VehicleSaveDto
{
    public string VehicleNo { get; init; } = string.Empty;
    public string? FrameNumber { get; init; }
    public string? Brand { get; init; }
    public DateTime? BuyTime { get; init; }
    public decimal? BuyPrice { get; init; }
    public string VehicleStatus { get; init; } = "空闲";
    public decimal? DailyRent { get; init; }
    public decimal? Deposit { get; init; }
    public string? ImageUrl { get; init; }

    public Models.Vehicle ToEntity() => Models.Vehicle.Create((VehicleNo, FrameNumber, Brand), (BuyTime, BuyPrice), (DailyRent, Deposit), (VehicleStatus, ImageUrl));
}
