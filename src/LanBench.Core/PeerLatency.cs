using System.Net;

namespace LanBench.Core;

// Every discovered peer gets its own fixed 100 ms scheduler. UI selection only
// chooses which history to display; it never starts or stops measurements.
public sealed class PeerLatency(IPAddress local) : IAsyncDisposable
{
    private sealed class Entry(Peer peer, LatencyMonitor monitor)
    {
        public Peer Peer = peer;
        public readonly LatencyMonitor Monitor = monitor;
        public readonly LatencyStatistics Statistics = new();
        public readonly Queue<PingSample> History = new();
    }
    private readonly Dictionary<string, Entry> entries = [];
    private readonly object gate = new();
    private readonly SemaphoreSlim updateGate = new(1, 1);
    private bool disposed;
    public event Action<Peer, PingSample>? Sample;
    public int Count { get { lock (gate) return entries.Count; } }
    public static string Key(Peer peer) => $"{peer.Address}:{peer.EchoPort}";

    public async Task UpdateAsync(IEnumerable<Peer> peers)
    {
        await updateGate.WaitAsync();
        try
        {
            if (disposed) return;
            var wanted = peers.DistinctBy(Key).ToDictionary(Key);
            List<Entry> removed;
            lock (gate)
            {
                removed = entries.Where(e => !wanted.ContainsKey(e.Key)).Select(e => e.Value).ToList();
                foreach (var entry in removed) entries.Remove(Key(entry.Peer));
                foreach (var pair in wanted)
                {
                    if (entries.TryGetValue(pair.Key, out var existing)) { existing.Peer = pair.Value; continue; }
                    var monitor = new LatencyMonitor(local, IPAddress.Parse(pair.Value.Address), false, pair.Value.EchoPort);
                    var entry = new Entry(pair.Value, monitor);
                    monitor.Sample += sample =>
                    {
                        Peer peer;
                        lock (gate)
                        {
                            if (disposed || !entries.TryGetValue(pair.Key, out var current) || current != entry) return;
                            entry.Statistics.Add(sample);
                            entry.History.Enqueue(sample);
                            while (entry.History.Count > 1250) entry.History.Dequeue();
                            peer = entry.Peer;
                        }
                        Sample?.Invoke(peer, sample);
                    };
                    entries.Add(pair.Key, entry);
                }
            }
            await Task.WhenAll(removed.Select(async e => await e.Monitor.DisposeAsync()));
        }
        finally { updateGate.Release(); }
    }
    public (double? Latest, double Average, double P95, double Jitter, double Loss, int Count) Snapshot(string? key)
    {
        lock (gate) return key is not null && entries.TryGetValue(key, out var entry) ? entry.Statistics.Snapshot() : default;
    }
    public PingSample[] History(string? key)
    {
        lock (gate) return key is not null && entries.TryGetValue(key, out var entry) ? entry.History.OrderBy(s => s.TimeUtc).ToArray() : [];
    }
    public void Clear()
    {
        lock (gate) foreach (var entry in entries.Values) { entry.Statistics.Clear(); entry.History.Clear(); }
    }
    public async ValueTask DisposeAsync()
    {
        await updateGate.WaitAsync();
        try
        {
            Entry[] remaining;
            lock (gate) { disposed = true; remaining = entries.Values.ToArray(); entries.Clear(); }
            await Task.WhenAll(remaining.Select(async e => await e.Monitor.DisposeAsync()));
        }
        finally { updateGate.Release(); }
    }
}
