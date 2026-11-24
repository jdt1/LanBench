using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace LanBench.Core;

public sealed record TestResult(string Name, bool Passed, string Detail);
public static class SelfTests
{
    public static async Task<List<TestResult>> RunAsync()
    {
        var results = new List<TestResult>();
        async Task Test(string name, Func<Task<string>> body)
        {
            try { results.Add(new(name, true, await body())); }
            catch (Exception ex) { results.Add(new(name, false, ex.ToString())); }
        }
        static void Require(bool ok, string detail) { if (!ok) throw new Exception(detail); }

        await Test("Handshake rejects oversized input", async () =>
        {
            byte[] header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, 9000);
            using var stream = new MemoryStream(header);
            try { await Wire.ReadJsonAsync<TransferHello>(stream, default); throw new Exception("Accepted oversized input"); }
            catch (InvalidDataException) { return "Rejected before payload allocation"; }
        });
        await Test("Discovery validates protocol and source address", () =>
        {
            var hello = new Announcement("lanbench.hello", 1, "peer", "test", 45872, 45873, true, false, 1_000_000_000);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(hello);
            var source = new IPEndPoint(IPAddress.Loopback, 45871);
            Require(DiscoveryService.Parse(bytes, source, "self")?.Address == "127.0.0.1", "Wrong source");
            Require(DiscoveryService.Parse(bytes, source, "peer") is null, "Self not filtered");
            Require(DiscoveryService.Parse([0, 1, 2], source, "self") is null, "Malformed accepted");
            Require(DiscoveryService.Parse(JsonSerializer.SerializeToUtf8Bytes(hello with { Protocol = 2 }), source, "self") is null, "Wrong version accepted");
            return Task.FromResult("Source address used; malformed, self and incompatible packets ignored");
        });
        await Test("Statistics retain failed pings and compute percentiles", () =>
        {
            var stats = new LatencyStatistics();
            stats.Add(new(DateTime.UtcNow, 1, "test")); stats.Add(new(DateTime.UtcNow, 3, "test")); stats.Add(new(DateTime.UtcNow, null, "test"));
            var s = stats.Snapshot();
            Require(s.Count == 3 && Math.Abs(s.Loss - 100d / 3) < .001 && s.P95 == 3 && s.Jitter == 2, "Wrong metrics");
            return Task.FromResult("Loss, P95 and mean successive RTT difference correct");
        });
        await Test("Receiver opt-in enforced", async () =>
        {
            await using var receiver = new TransferNode(IPAddress.Loopback, 0); receiver.Start();
            await using var sender = new TransferNode(IPAddress.Loopback, 0);
            try { await sender.SendAsync(IPAddress.Loopback, receiver.Port, 1, new() { Mbps = 5 }, TimeSpan.FromSeconds(2), default); throw new Exception("Receiver accepted while disabled"); }
            catch (IOException ex) when (ex.Message.Contains("not receiving")) { return "Disabled receiver rejected sender with actionable reason"; }
        });
        await Test("Parallel aggregate cap and receiver confirmation", async () =>
        {
            await using var receiver = new TransferNode(IPAddress.Loopback, 0); receiver.Start(); receiver.SetReceiving(true);
            await using var sender = new TransferNode(IPAddress.Loopback, 0);
            var watch = Stopwatch.StartNew();
            await sender.SendAsync(IPAddress.Loopback, receiver.Port, 4, new() { Mbps = 20 }, TimeSpan.FromSeconds(3), default);
            double rate = receiver.Snapshot().ReceivedBytes * 8 / watch.Elapsed.TotalSeconds / 1e6;
            Require(rate is > 14 and < 24, $"Aggregate rate {rate:F2} Mb/s outside tolerance");
            Require(sender.Snapshot().ConfirmedBytes > 3_000_000, "Receiver feedback missing");
            Require(receiver.Snapshot().ReceivedBytes <= sender.Snapshot().SentBytes, "Receiver bytes exceed sender");
            return $"Four streams combined {rate:F2} Mb/s at 20 Mb/s target; receiver feedback present";
        });
        await Test("Continuous sender cancels and receiver can restart", async () =>
        {
            await using var receiver = new TransferNode(IPAddress.Loopback, 0); receiver.Start(); receiver.SetReceiving(true);
            await using var sender = new TransferNode(IPAddress.Loopback, 0);
            using var stop = new CancellationTokenSource();
            var send = sender.SendAsync(IPAddress.Loopback, receiver.Port, 2, new() { Mbps = 5 }, null, stop.Token);
            await Task.Delay(500); Require(!send.IsCompleted, "Continuous sender stopped");
            stop.Cancel(); await send.WaitAsync(TimeSpan.FromSeconds(2));
            for (int i = 0; i < 20 && receiver.Busy; i++) await Task.Delay(50);
            Require(!receiver.Busy, "Receiver session remained busy after disconnect");
            receiver.SetReceiving(false); receiver.SetReceiving(true);
            await sender.SendAsync(IPAddress.Loopback, receiver.Port, 1, new() { Mbps = 5 }, TimeSpan.FromMilliseconds(400), default);
            return "Cancellation completed; second receive session succeeded";
        });
        await Test("App echo and ICMP latency", async () =>
        {
            await using var echo = new EchoService(IPAddress.Loopback, 0);
            var udp = await LatencyMonitor.ProbeAsync(IPAddress.Loopback, IPAddress.Loopback, false, echo.Port, default);
            var icmp = await LatencyMonitor.ProbeAsync(IPAddress.Loopback, IPAddress.Loopback, true, echo.Port, default);
            Require(udp.HasValue && icmp.HasValue, "Missing local ping response");
            return $"UDP {udp:F3} ms, ICMP {icmp:F3} ms (loopback only)";
        });
        await Test("Latency scheduler runs near 10 Hz", async () =>
        {
            await using var echo = new EchoService(IPAddress.Loopback, 0);
            await using var monitor = new LatencyMonitor(IPAddress.Loopback, IPAddress.Loopback, false, echo.Port);
            int count = 0; monitor.Sample += _ => Interlocked.Increment(ref count);
            await Task.Delay(1600);
            Require(count is >= 12 and <= 18, $"Unexpected sample count {count}");
            return $"{count} responses in 1.6 seconds";
        });
        await Test("Real multicast discovery between two instances", async () =>
        {
            var adapter = new AdapterInfo("loopback", IPAddress.Loopback, IPAddress.Parse("255.0.0.0"), 0, false);
            using var reserve = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            int port = ((IPEndPoint)reserve.Client.LocalEndPoint!).Port; reserve.Close();
            await using var first = new DiscoveryService(adapter, () => new("lanbench.hello", 1, "first", "First", 45872, 45873, true, false, 0), port);
            await using var second = new DiscoveryService(adapter, () => new("lanbench.hello", 1, "second", "Second", 45874, 45875, false, false, 0), port);
            for (int i = 0; i < 40 && (first.Peers.Length == 0 || second.Peers.Length == 0); i++) await Task.Delay(100);
            Require(first.Peers.Any(p => p.Id == "second") && second.Peers.Any(p => p.Id == "first"), "Instances did not discover each other");
            return "Both instances discovered each other through real UDP multicast sockets";
        });
        await Test("Simultaneous sending and receiving", async () =>
        {
            await using var first = new TransferNode(IPAddress.Loopback, 0); first.Start(); first.SetReceiving(true);
            await using var second = new TransferNode(IPAddress.Loopback, 0); second.Start(); second.SetReceiving(true);
            await Task.WhenAll(first.SendAsync(IPAddress.Loopback, second.Port, 2, new() { Mbps = 8 }, TimeSpan.FromSeconds(1), default), second.SendAsync(IPAddress.Loopback, first.Port, 2, new() { Mbps = 12 }, TimeSpan.FromSeconds(1), default));
            Require(first.Snapshot().ReceivedBytes > 500000 && second.Snapshot().ReceivedBytes > 500000, "Bidirectional traffic missing");
            return "Both nodes sent and received concurrently with independent rate limits";
        });
        await Test("Receiver interruption faults sender and releases session", async () =>
        {
            await using var receiver = new TransferNode(IPAddress.Loopback, 0); receiver.Start(); receiver.SetReceiving(true);
            await using var sender = new TransferNode(IPAddress.Loopback, 0);
            var send = sender.SendAsync(IPAddress.Loopback, receiver.Port, 2, new() { Mbps = 10 }, null, default);
            await Task.Delay(300); receiver.SetReceiving(false);
            bool failed = false;
            try { await send.WaitAsync(TimeSpan.FromSeconds(3)); } catch (IOException) { failed = true; }
            Require(failed, "Sender did not report the receiver disconnect");
            for (int i = 0; i < 20 && receiver.Busy; i++) await Task.Delay(50);
            Require(!receiver.Busy, "Receiver did not release its interrupted session");
            return "Sender failed promptly; receiver released all streams";
        });
        return results;
    }
}
