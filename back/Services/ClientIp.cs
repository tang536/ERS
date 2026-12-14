using System.Net;

namespace ERental.Services;

public static class ClientIp
{
    public static string? Resolve(HttpContext? http) => Resolve(http?.Connection.RemoteIpAddress);

    public static string ResolveOrUnknown(HttpContext? http) => Resolve(http) ?? "unknown";

    public static string? Resolve(IPAddress? address)
    {
        if (address is null) return null;
        return address.IsIPv4MappedToIPv6
            ? address.MapToIPv4().ToString()
            : address.ToString();
    }
}
