namespace ERental.Services;

internal static class VehicleStatuses
{
    public const string Idle = "空闲";
    public const string Rented = "在租";
    public const string Maintenance = "维保";
    public const string Scrapped = "报废";

    private static readonly string[] All = [Idle, Rented, Maintenance, Scrapped];

    public static bool IsValid(string? status) => !string.IsNullOrWhiteSpace(status) && All.Contains(status);

    public static string InvalidMessage(string field = "车辆状态") => $"{field}不合法，只能是：{string.Join("/", All)}";
}
