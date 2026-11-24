using System.Diagnostics;

namespace LanBench.Core;

// One scheduler shared by every sending stream: target is aggregate, not per stream.
public sealed class RateLimiter
{
    private readonly object gate = new();
    private double bytesPerSecond;
    private double next;
    public double Mbps { get { lock (gate) return bytesPerSecond * 8 / 1e6; } set { lock (gate) { bytesPerSecond = Math.Max(0, value) * 1e6 / 8; next = Now; } } }
    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    public int ChunkSize { get { lock (gate) return bytesPerSecond <= 0 ? 65536 : (int)Math.Clamp(bytesPerSecond / 100, 512, 65536); } }
    public async ValueTask WaitAsync(int bytes, CancellationToken token)
    {
        double delay;
        lock (gate)
        {
            if (bytesPerSecond <= 0) return;
            double now = Now;
            next = Math.Max(next, now); // no accumulated idle credit or initial multi-stream burst
            delay = next - now;
            next += bytes / bytesPerSecond;
        }
        if (delay > 0) await Task.Delay(TimeSpan.FromSeconds(delay), token);
        token.ThrowIfCancellationRequested();
    }
}
