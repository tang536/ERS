using ERental.Models;

namespace ERental.DTOs;

public class VehicleDto
{
    public int VehicleId { get; init; }
    public string VehicleNo { get; init; } = string.Empty;
    public string? FrameNumber { get; init; }
    public string? Brand { get; init; }
    public DateTime? BuyTime { get; init; }
    public decimal? BuyPrice { get; init; }
    public string VehicleStatus { get; init; } = string.Empty;
    public string? QrCode { get; init; }
    public decimal? DailyRent { get; init; }
    public decimal? Deposit { get; init; }
    public string? ImageUrl { get; init; }

    public static VehicleDto From(Vehicle v) => new()
    {
        VehicleId = v.VehicleId,
        VehicleNo = v.VehicleNo,
        FrameNumber = v.FrameNumber,
        Brand = v.Brand,
        BuyTime = v.BuyTime,
        BuyPrice = v.BuyPrice,
        VehicleStatus = v.VehicleStatus,
        QrCode = v.QrCode,
        DailyRent = v.DailyRent,
        Deposit = v.Deposit,
        ImageUrl = v.ImageUrl,
    };
}

public class CustomerDto
{
    public int CustomerId { get; init; }
    public string? LoginAccount { get; init; }
    public string? IdCard { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string? ContactPhone { get; init; }
    public string? AvatarUrl { get; init; }
    public string MemberLevel { get; init; } = string.Empty;
    public decimal MemberDiscount { get; init; } = 1.00m;
    public string AccountStatus { get; init; } = string.Empty;
    public DateTime CreateTime { get; init; }
    public int Version { get; init; }
    public bool ProfileCompleted { get; init; }

    public int OverdueCount { get; set; }

    public decimal DamageTotal { get; set; }

    public int UnpaidSupplementCount { get; set; }

    public static CustomerDto From(Customer c) => new()
    {
        CustomerId = c.CustomerId,
        LoginAccount = c.LoginAccount,
        IdCard = c.IdCard,
        FullName = c.FullName,
        ContactPhone = c.ContactPhone,
        AvatarUrl = c.AvatarUrl,
        MemberLevel = c.MemberLevel,
        MemberDiscount = c.MemberDiscount,
        AccountStatus = c.AccountStatus,
        CreateTime = c.CreateTime,
        Version = c.Version,
        ProfileCompleted = c.ProfileCompleted,
    };
}

public class SystemConfigDto
{
    public int ConfigId { get; init; }
    public string ConfigKey { get; init; } = string.Empty;
    public string? ConfigValue { get; init; }
    public string? ConfigDesc { get; init; }
    public DateTime UpdateTime { get; init; }

    public static SystemConfigDto From(SystemConfig c) => new()
    {
        ConfigId = c.ConfigId,
        ConfigKey = c.ConfigKey,
        ConfigValue = c.ConfigValue,
        ConfigDesc = c.ConfigDesc,
        UpdateTime = c.UpdateTime,
    };
}

public class CarCheckListDto
{
    public int CheckId { get; init; }
    public string CheckNo { get; init; } = string.Empty;
    public DateTime CheckDate { get; init; }
    public int VehicleId { get; init; }
    public string? VehicleNo { get; init; }
    public string SystemStatus { get; init; } = string.Empty;
    public string ActualStatus { get; init; } = string.Empty;
    public bool IsMatch { get; init; }
    public string? DifferenceDesc { get; init; }
    public int? OperatorId { get; init; }

    public static CarCheckListDto From(CarCheckList c) => new()
    {
        CheckId = c.CheckId,
        CheckNo = c.CheckNo,
        CheckDate = c.CheckDate,
        VehicleId = c.VehicleId,
        VehicleNo = c.Vehicle?.VehicleNo,
        SystemStatus = c.SystemStatus,
        ActualStatus = c.ActualStatus,
        IsMatch = c.IsMatch,
        DifferenceDesc = c.DifferenceDesc,
        OperatorId = c.OperatorId,
    };
}

public class CheckReportDto
{
    public int ReportId { get; init; }
    public string ReportNo { get; init; } = string.Empty;
    public DateTime CheckDate { get; init; }
    public int TotalCount { get; init; }
    public int MatchCount { get; init; }
    public int DiffCount { get; init; }
    public string? ReportContent { get; init; }
    public DateTime GenerateTime { get; init; }
    public int? OperatorId { get; init; }

    public static CheckReportDto From(CheckReport r) => new()
    {
        ReportId = r.ReportId,
        ReportNo = r.ReportNo,
        CheckDate = r.CheckDate,
        TotalCount = r.TotalCount,
        MatchCount = r.MatchCount,
        DiffCount = r.DiffCount,
        ReportContent = r.ReportContent,
        GenerateTime = r.GenerateTime,
        OperatorId = r.OperatorId,
    };
}
