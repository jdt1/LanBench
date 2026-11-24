using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace LanBench.Core;

public sealed class EchoService : IAsyncDisposable
{
    private readonly UdpClient udp;
    private readonly CancellationTokenSource stop = new();
    private readonly Task loop;
    public int Port { get; }
    public EchoService(IPAddress address, int port = Defaults.EchoPort)
    {
        udp = new UdpClient(new IPEndPoint(address, port));
        Port = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
        loop = RunAsync();
    }
    private async Task RunAsync()
    {
        var clock = Stopwatch.StartNew();
        int replies = 0;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var packet = await udp.ReceiveAsync(stop.Token);
                if (clock.ElapsedMilliseconds >= 1000) { clock.Restart(); replies = 0; }
                if (packet.Buffer.Length == 16 && packet.Buffer.AsSpan(0, 8).SequenceEqual("LBNPING1"u8) && replies++ < 4096)
                    await udp.SendAsync(packet.Buffer, packet.RemoteEndPoint, stop.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) when (stop.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (stop.IsCancellationRequested) { }
    }
    public async ValueTask DisposeAsync() { stop.Cancel(); udp.Dispose(); await loop; stop.Dispose(); }
}

public sealed class LatencyMonitor : IAsyncDisposable
{
    public const int IntervalMilliseconds = 100;
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentDictionary<int, Task> probes = new();
    private readonly Task loop;
    private readonly IPAddress local, remote;
    private readonly bool icmp;
    private readonly int echoPort;
    public event Action<PingSample>? Sample;
    public LatencyMonitor(IPAddress local, IPAddress remote, bool icmp, int echoPort = Defaults.EchoPort)
    {
        this.local = local; this.remote = remote; this.icmp = icmp; this.echoPort = echoPort;
        loop = RunAsync();
    }
    public static async Task<double?> ProbeAsync(IPAddress local, IPAddress remote, bool icmp, int echoPort, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(800);
        var watch = Stopwatch.StartNew();
        try
        {
            if (icmp)
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(remote, TimeSpan.FromMilliseconds(800), new byte[32], new PingOptions(64, true), timeout.Token);
                return reply.Status == IPStatus.Success ? watch.Elapsed.TotalMilliseconds : null;
            }
            using var udp = new UdpClient(new IPEndPoint(local, 0));
            udp.Connect(remote, echoPort);
            var packet = new byte[16];
            "LBNPING1"u8.CopyTo(packet);
            RandomNumberGenerator.Fill(packet.AsSpan(8));
            await udp.SendAsync(packet, timeout.Token);
            while (true)
            {
                var response = await udp.ReceiveAsync(timeout.Token);
                if (response.Buffer.AsSpan().SequenceEqual(packet)) return watch.Elapsed.TotalMilliseconds;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or PingException) { return null; }
    }
    private async Task RunAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(IntervalMilliseconds));
        int id = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(stop.Token))
            {
                // Bound work during scheduler stalls, but count a missed probe as
                // loss instead of silently reducing the configured sample rate.
                if (probes.Count >= 16) { Sample?.Invoke(new(DateTime.UtcNow, null, icmp ? "ICMP" : "App echo")); continue; }
                int key = ++id;
                var task = Task.Run(async () =>
                {
                    var started = DateTime.UtcNow;
                    double? ms = await ProbeAsync(local, remote, icmp, echoPort, stop.Token);
                    if (!stop.IsCancellationRequested) Sample?.Invoke(new(started, ms, icmp ? "ICMP" : "App echo"));
                });
                probes[key] = task;
                _ = task.ContinueWith(_ => probes.TryRemove(key, out var ignored), TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) { }
    }
    public async ValueTask DisposeAsync() { stop.Cancel(); await loop; await Task.WhenAll(probes.Values); stop.Dispose(); }
}

public sealed class LatencyStatistics
{
    private readonly object gate = new();
    private readonly List<PingSample> samples = [];
    public void Add(PingSample sample)
    {
        lock (gate)
        {
            samples.Add(sample);
            samples.RemoveAll(s => sample.TimeUtc - s.TimeUtc > TimeSpan.FromSeconds(60));
            if (samples.Count > 1000) samples.RemoveRange(0, samples.Count - 1000);
        }
    }
    public (double? Latest, double Average, double P95, double Jitter, double Loss, int Count) Snapshot()
    {
        lock (gate)
        {
            var ordered = samples.OrderBy(s => s.TimeUtc).ToArray();
            var good = ordered.Where(s => s.Milliseconds.HasValue).Select(s => s.Milliseconds!.Value).ToArray();
            var sorted = good.Order().ToArray();
            double jitter = good.Length < 2 ? 0 : good.Zip(good.Skip(1), (a, b) => Math.Abs(a - b)).Average();
            return (ordered.LastOrDefault()?.Milliseconds, good.Length > 0 ? good.Average() : 0, sorted.Length > 0 ? sorted[(int)Math.Ceiling(sorted.Length * .95) - 1] : 0, jitter, ordered.Length == 0 ? 0 : 100d * (ordered.Length - good.Length) / ordered.Length, ordered.Length);
        }
    }
    public void Clear() { lock (gate) samples.Clear(); }
}
