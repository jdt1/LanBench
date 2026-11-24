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

        await Test("High-rate pacing tolerates coarse Windows timer wakeups", async () =>
        {
            double now = 0;
            const double quantum = .015625;
            var cap = new RateLimiter(() => now, (delay, token) =>
            {
                token.ThrowIfCancellationRequested();
                now = Math.Ceiling((now + delay.TotalSeconds) / quantum) * quantum;
                return Task.CompletedTask;
            }) { Mbps = 500 };
            long bytes = 0;
            while (now < 5) { await cap.WaitAsync(65536, default); bytes += 65536; }
            double actual = bytes * 8 / now / 1e6;
            Require(actual is > 490 and < 510, $"500 Mb/s cap achieved only {actual:F2} Mb/s with 15.625 ms timer wakeups");
            return $"500 Mb/s target -> {actual:F2} Mb/s with deterministic 15.625 ms wakeups";
        });
        await Test("Pacing bounds idle credit and resets it on a live cap change", async () =>
        {
            double now = 0;
            var cap = new RateLimiter(() => now, (delay, _) => { now += delay.TotalSeconds; return Task.CompletedTask; }) { Mbps = 500 };
            await cap.WaitAsync(65536, default);
            now = 100; long bytes = 0;
            while (now == 100) { await cap.WaitAsync(65536, default); bytes += 65536; }
            Require(bytes <= 500e6 / 8 * RateLimiter.MaxCatchUpSeconds + 2 * 65536, "Idle time became an unbounded catch-up burst");
            cap.Mbps = 100; double start = now; long changedBytes = 0;
            while (now - start < 2) { await cap.WaitAsync(65536, default); changedBytes += 65536; }
            double actual = changedBytes * 8 / (now - start) / 1e6;
            Require(actual is > 99 and < 102, $"Live cap reset failed: {actual:F2}");
            using var stop = new CancellationTokenSource(); stop.Cancel(); cap.Mbps = 0;
            try { await cap.WaitAsync(65536, stop.Token); throw new Exception("Uncapped canceled wait ignored cancellation"); }
            catch (OperationCanceledException) { }
            return $"100 s idle limited to {bytes} bytes including boundary block; changed cap {actual:F2} Mb/s; uncapped cancellation honored";
        });
        await Test("TCP caps remain accurate at high rates with one and eight streams", async () =>
        {
            var measured = new List<string>();
            foreach (var (streams, target) in new[] { (1, 500), (8, 100), (8, 500), (8, 900) })
            {
                await using var receiver = new TransferNode(IPAddress.Loopback, 0); receiver.Start(); receiver.SetReceiving(true);
                await using var sender = new TransferNode(IPAddress.Loopback, 0);
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var sending = sender.SendAsync(IPAddress.Loopback, receiver.Port, streams, new() { Mbps = target }, null, stop.Token);
                double actual;
                try
                {
                    // Measure steady-state payload rather than charging first-use
                    // JIT, socket setup and handshake time against a two-second cap.
                    await Task.Delay(1000);
                    long before = receiver.Snapshot().ReceivedBytes;
                    var watch = Stopwatch.StartNew();
                    await Task.Delay(2000);
                    actual = (receiver.Snapshot().ReceivedBytes - before) * 8 / watch.Elapsed.TotalSeconds / 1e6;
                }
                finally { stop.Cancel(); await sending; }
                Require(actual > target * .9 && actual < target * 1.1, $"{streams} streams, {target} Mb/s target -> {actual:F2} Mb/s");
                measured.Add($"{streams} streams: {target} -> {actual:F2} Mb/s");
            }
            return string.Join("; ", measured);
        });
        await Test("Handshake rejects oversized input", async () =>
        {
            byte[] header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, 9000);
            using var stream = new MemoryStream(header);
            try { await Wire.ReadJsonAsync<TransferHello>(stream, default); throw new Exception("Accepted oversized input"); }
            catch (InvalidDataException) { return "Rejected before payload allocation"; }
        });
        await Test("Discovery validates protocol and source address", () =>
        {
            var hello = new Announcement("lanbench.hello", Defaults.Protocol, "peer", "test", 45872, 45873, true, false, 1_000_000_000);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(hello);
            var source = new IPEndPoint(IPAddress.Loopback, 45871);
            Require(DiscoveryService.Parse(bytes, source, "self")?.Address == "127.0.0.1", "Wrong source");
            Require(DiscoveryService.Parse(bytes, source, "peer") is null, "Self not filtered");
            Require(DiscoveryService.Parse([0, 1, 2], source, "self") is null, "Malformed accepted");
            Require(DiscoveryService.Parse(JsonSerializer.SerializeToUtf8Bytes(hello with { Protocol = 999 }), source, "self") is null, "Wrong version accepted");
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
            await using var first = new DiscoveryService(adapter, () => new("lanbench.hello", Defaults.Protocol, "first", "First", 45872, 45873, true, false, 0), port);
            await using var second = new DiscoveryService(adapter, () => new("lanbench.hello", Defaults.Protocol, "second", "Second", 45874, 45875, false, false, 0), port);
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
        await Test("Pull runs the peer sender with an aggregate cap", async () =>
        {
            await using var requester = new TransferNode(IPAddress.Loopback, 0); requester.Start(); requester.SetReceiving(true);
            await using var peer = new TransferNode(IPAddress.Loopback, 0); peer.Start(); peer.SetReceiving(true);
            var watch = Stopwatch.StartNew();
            await requester.PullAsync(IPAddress.Loopback, peer.Port, 4, new() { Mbps = 12 }, TimeSpan.FromSeconds(2), default);
            double rate = requester.Snapshot().ReceivedBytes * 8 / watch.Elapsed.TotalSeconds / 1e6;
            Require(rate is > 8 and < 15, $"Pull rate {rate:F2} outside tolerance");
            Require(requester.Snapshot().SentBytes == 0 && peer.Snapshot().SentBytes > 1_000_000 && peer.Snapshot().ConfirmedBytes > 1_000_000, "Pull direction or delivery incorrect");
            return $"Requester received, peer sent and confirmed: {rate:F2} Mb/s at 12 Mb/s combined cap";
        });
        await Test("Pull cap changes live and disconnect cancels the peer", async () =>
        {
            await using var requester = new TransferNode(IPAddress.Loopback, 0); requester.Start(); requester.SetReceiving(true);
            await using var peer = new TransferNode(IPAddress.Loopback, 0); peer.Start(); peer.SetReceiving(true);
            var cap = new RateLimiter { Mbps = 4 };
            using var stop = new CancellationTokenSource();
            var pull = requester.PullAsync(IPAddress.Loopback, peer.Port, 2, cap, null, stop.Token);
            await Task.Delay(1000);
            long slow = requester.Snapshot().ReceivedBytes;
            cap.Mbps = 16; await Task.Delay(700);
            long before = requester.Snapshot().ReceivedBytes; await Task.Delay(1000);
            long fast = requester.Snapshot().ReceivedBytes - before;
            Require(slow is > 200000 and < 800000 && fast > slow * 2, $"Live cap not applied: {slow}/{fast}");
            stop.Cancel(); try { await pull; } catch (OperationCanceledException) { }
            for (int i = 0; i < 40 && peer.Sending; i++) await Task.Delay(50);
            Require(!peer.Sending, "Remote sender remained active after requester disconnected");
            return $"Live 4 -> 16 Mb/s cap applied; one-second payload {slow} -> {fast} bytes; remote sender stopped";
        });
        await Test("Pause rejects pulls and stops a remotely requested sender", async () =>
        {
            await using var requester = new TransferNode(IPAddress.Loopback, 0); requester.Start(); requester.SetReceiving(true);
            await using var peer = new TransferNode(IPAddress.Loopback, 0); peer.Start();
            try { await requester.PullAsync(IPAddress.Loopback, peer.Port, 1, new() { Mbps = 5 }, null, default); throw new Exception("Paused peer accepted pull"); }
            catch (IOException ex) when (ex.Message.Contains("paused")) { }
            peer.SetReceiving(true);
            var pull = requester.PullAsync(IPAddress.Loopback, peer.Port, 1, new() { Mbps = 5 }, null, default);
            await Task.Delay(600); Require(peer.Sending, "Remote sender never started");
            peer.SetReceiving(false); peer.StopOutgoing();
            try { await pull.WaitAsync(TimeSpan.FromSeconds(3)); } catch (IOException) { }
            Require(!peer.Sending, "Pause did not stop remote sender");
            return "Paused peer rejects pull; remote pause stops active sender and ends request";
        });
        await Test("Every peer measures every other peer at fixed 10 Hz", async () =>
        {
            await using var echoA = new EchoService(IPAddress.Loopback, 0);
            await using var echoB = new EchoService(IPAddress.Loopback, 0);
            await using var echoC = new EchoService(IPAddress.Loopback, 0);
            var peers = new[] { echoA, echoB, echoC }.Select((e, i) => new Peer(i.ToString(), $"peer-{i}", "127.0.0.1", 45872, e.Port, true, false, 0, DateTime.UtcNow)).ToArray();
            await using var a = new PeerLatency(IPAddress.Loopback);
            await using var b = new PeerLatency(IPAddress.Loopback);
            await using var c = new PeerLatency(IPAddress.Loopback);
            var fleet = new[] { a, b, c };
            for (int i = 0; i < 3; i++) await fleet[i].UpdateAsync(peers.Where((_, j) => i != j));
            await Task.Delay(1700);
            var counts = new List<int>();
            for (int i = 0; i < 3; i++)
                foreach (var peer in peers.Where((_, j) => i != j))
                {
                    var stats = fleet[i].Snapshot(PeerLatency.Key(peer)); counts.Add(stats.Count);
                    Require(stats.Count is >= 13 and <= 19 && stats.Loss == 0, $"Missing peer monitoring: {stats.Count} probes, {stats.Loss}% loss");
                }
            await a.UpdateAsync([peers[1]]);
            Require(a.Count == 1 && a.History(PeerLatency.Key(peers[2])).Length == 0, "Departed peer not removed");
            Require(LatencyMonitor.IntervalMilliseconds == 100, "Cadence changed");
            return $"Three peers, all six directed paths, counts in 1.7s: {string.Join(",", counts)}; stale monitor removed";
        });
        await Test("Unresponsive peers do not reduce other peers' probe cadence", async () =>
        {
            await using var echo = new EchoService(IPAddress.Loopback, 0);
            using var silent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            int silentPort = ((IPEndPoint)silent.Client.LocalEndPoint!).Port;
            var live = new Peer("live", "Live", "127.0.0.1", 45872, echo.Port, true, false, 0, DateTime.UtcNow);
            var dead = live with { Id = "silent", EchoPort = silentPort };
            await using var all = new PeerLatency(IPAddress.Loopback); await all.UpdateAsync([live, dead]);
            await Task.Delay(2100);
            var good = all.Snapshot(PeerLatency.Key(live)); var bad = all.Snapshot(PeerLatency.Key(dead));
            Require(good.Count is >= 17 and <= 23 && good.Loss == 0 && bad.Count >= 10 && bad.Loss == 100, $"Cadence/loss wrong: live {good.Count}, silent {bad.Count}/{bad.Loss}%");
            return $"Live {good.Count} replies; silent {bad.Count} timeouts (800 ms deadline), 100% loss";
        });
        return results;
    }
}
