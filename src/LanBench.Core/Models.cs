using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace LanBench.Core;

public static class Defaults
{
    public const int DataPort = 45872;
    public const int DiscoveryPort = 45871;
    public const int EchoPort = 45873;
    public const string Version = "1.1.0";
    public const int Protocol = 2;
}

public sealed record AdapterInfo(string Name, IPAddress Address, IPAddress Mask, long Speed, bool Wired)
{
    public IPAddress Broadcast => new(Address.GetAddressBytes().Zip(Mask.GetAddressBytes(), (a, b) => (byte)(a | ~b)).ToArray());
    public override string ToString() => $"{Name} · {Address} · {(Speed >= 1_000_000_000 ? $"{Speed / 1e9:0.#} Gb/s" : $"{Speed / 1e6:0} Mb/s")}";
    public static AdapterInfo[] Enumerate() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254.")).Select(a => new AdapterInfo(n.Name, a.Address, a.IPv4Mask, n.Speed, n.NetworkInterfaceType == NetworkInterfaceType.Ethernet)))
        .OrderByDescending(n => n.Wired).ThenBy(n => n.Name.Contains("vEthernet", StringComparison.OrdinalIgnoreCase)).ToArray();
}

public sealed record Peer(string Id, string Name, string Address, int Port, int EchoPort, bool Receiving, bool Busy, long LinkSpeed, DateTime SeenUtc)
{
    public override string ToString() => $"{Name} · {Address}";
}
public sealed record TransferHello(string Magic, int Version, Guid Session, string Name, int Stream, int Streams,
    string Operation = "push", int ReturnPort = 0, double RateMbps = 0, int DurationSeconds = 0);
public sealed record PullHeartbeat(double RateMbps);
public sealed record TransferReply(bool Accepted, string Message);
public sealed record TransferSnapshot(long SentBytes, long ReceivedBytes, long ConfirmedBytes, int Connections, string RemoteName);
public sealed record PingSample(DateTime TimeUtc, double? Milliseconds, string Method);
public sealed record MetricSample(DateTime TimeUtc, double SentMbps, double ReceivedMbps, double ConfirmedMbps, double? PingMs, double LossPercent, double CpuPercent, string PeerEndpoint = "");
