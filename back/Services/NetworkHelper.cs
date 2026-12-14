using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ERental.Services;

internal static class NetworkHelper
{
    public static string? ResolveLanIp()
    {
        var candidates = new List<(int Priority, string Ip)>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!IsCandidateInterface(nic)) continue;
            CollectCandidateAddresses(nic, candidates);
        }

        return candidates.OrderBy(c => c.Priority).Select(c => c.Ip).FirstOrDefault();
    }

    private static bool IsCandidateInterface(NetworkInterface nic) =>
        nic.OperationalStatus == OperationalStatus.Up
        && nic.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel);

    private static void CollectCandidateAddresses(NetworkInterface nic, List<(int Priority, string Ip)> candidates)
    {
        foreach (var address in nic.GetIPProperties().UnicastAddresses
                     .Select(a => a.Address)
                     .Where(a => a.AddressFamily == AddressFamily.InterNetwork))
        {
            if (!IsLanAddress(address)) continue;

            var priority = nic.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 ? 0 : 1;
            candidates.Add((priority, address.ToString()));
        }
    }

    private static bool IsLanAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return false;
        return !address.ToString().StartsWith("169.254.", StringComparison.Ordinal);
    }
}
