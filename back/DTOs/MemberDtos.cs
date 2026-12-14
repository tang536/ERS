using System.Text.Json.Serialization;

namespace ERental.DTOs;

public class MemberCenterDto
{
    public string MemberLevel { get; init; } = string.Empty;
    public decimal MemberDiscount { get; init; }
    public List<MemberOptionDto> Options { get; init; } = [];
    public List<MemberPurchaseDto> History { get; init; } = [];
}

public class MemberOptionDto
{
    public string MemberLevel { get; init; } = string.Empty;
    public decimal Discount { get; init; }
    public decimal Price { get; init; }
    public string? RightsDesc { get; init; }
    public bool IsCurrent { get; init; }
    public bool CanBuy { get; init; }
}

public class MemberPurchaseDto
{
    public string Action { get; init; } = string.Empty;
    public DateTime LogTime { get; init; }
}

public class MemberBuyRequest
{
    public string MemberLevel { get; init; } = string.Empty;
    public string? PayType { get; init; }
}

public class MemberRightsDto
{
    public int RightsId { get; init; }
    public string MemberLevel { get; init; } = string.Empty;
    public decimal Discount { get; init; }
    public int? MinRentCount { get; init; }
    public decimal? PurchasePrice { get; init; }
    public string? RightsDesc { get; init; }
    public int MemberCount { get; init; }
}

public class MemberRightSaveRequest
{
    public string? MemberLevel { get; init; }
    [JsonRequired]
    public decimal Discount { get; init; }
    public int? MinRentCount { get; init; }
    public decimal? PurchasePrice { get; init; }
    public string? RightsDesc { get; init; }
}
