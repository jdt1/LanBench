using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace LanBench.Core;

public sealed record Announcement(string Kind, int Protocol, string Id, string Name, int Port, int EchoPort, bool Receiving, bool Busy, long LinkSpeed);

public sealed class DiscoveryService : IAsyncDisposable
{
    public static readonly IPAddress Group = IPAddress.Parse("239.255.77.71");
    private readonly UdpClient udp;
    private readonly AdapterInfo adapter;
    private readonly Func<Announcement> announce;
    private readonly int discoveryPort;
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentDictionary<string, Peer> peers = new();
    private readonly Task receiver, sender;
    public event Action<string>? Error;
    public Peer[] Peers => peers.Values.Where(p => DateTime.UtcNow - p.SeenUtc < TimeSpan.FromSeconds(8)).OrderBy(p => p.Name).ToArray();

    public DiscoveryService(AdapterInfo adapter, Func<Announcement> announce, int port = Defaults.DiscoveryPort)
    {
        this.adapter = adapter;
        this.announce = announce;
        discoveryPort = port;
        udp = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            udp.ExclusiveAddressUse = false;
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
            udp.EnableBroadcast = true;
            udp.JoinMulticastGroup(Group, adapter.Address);
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, adapter.Address.GetAddressBytes());
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
            udp.MulticastLoopback = true;
        }
        catch { udp.Dispose(); throw; }
        receiver = ReceiveAsync();
        sender = AnnounceAsync();
    }
    public static Peer? Parse(byte[] bytes, IPEndPoint source, string ownId)
    {
        if (bytes.Length > 2048) return null;
        try
        {
            var data = JsonSerializer.Deserialize<Announcement>(bytes);
            if (data is null || data.Kind != "lanbench.hello" || data.Protocol != Defaults.Protocol || string.IsNullOrEmpty(data.Id) || data.Id == ownId || data.Id.Length > 64 || string.IsNullOrWhiteSpace(data.Name) || data.Name.Length > 128 || data.Port is < 1024 or > 65535 || data.EchoPort is < 1024 or > 65535) return null;
            return new Peer(data.Id, data.Name, source.Address.ToString(), data.Port, data.EchoPort, data.Receiving, data.Busy, data.LinkSpeed, DateTime.UtcNow);
        }
        catch (JsonException) { return null; }
    }
    private async Task ReceiveAsync()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var data = await udp.ReceiveAsync(stop.Token);
                var peer = Parse(data.Buffer, data.RemoteEndPoint, announce().Id);
                if (peer is not null)
                {
                    if (peers.Count < 256 || peers.ContainsKey(peer.Id)) peers[peer.Id] = peer;
                }
                foreach (var stale in peers.Where(p => DateTime.UtcNow - p.Value.SeenUtc > TimeSpan.FromSeconds(12))) peers.TryRemove(stale.Key, out _);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { if (!stop.IsCancellationRequested) Error?.Invoke(ex.Message); }
    }
    private async Task AnnounceAsync()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(announce());
                foreach (var endpoint in new[] { new IPEndPoint(Group, discoveryPort), new IPEndPoint(adapter.Broadcast, discoveryPort) })
                {
                    try { await udp.SendAsync(bytes, endpoint, stop.Token); }
                    catch (SocketException ex) { Error?.Invoke(ex.Message); }
                }
                await Task.Delay(1500, stop.Token);
            }
        }
        catch (OperationCanceledException) { }
    }
    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        udp.Dispose();
        await Task.WhenAll(receiver, sender);
        stop.Dispose();
    }
}
