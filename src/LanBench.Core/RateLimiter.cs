using System.Diagnostics;

namespace LanBench.Core;

// One scheduler shared by every sending stream: target is aggregate, not per stream.
public sealed class RateLimiter
{
    // Task.Delay can wake substantially later than its requested interval. Keep
    // that timing credit so the sender catches up, but never bank an idle period
    // into an unlimited burst. No spinning or system timer changes are needed.
    internal const double MaxCatchUpSeconds = .05;
    private readonly object gate = new();
    private double bytesPerSecond;
    private double next;
    private readonly Func<double> clock;
    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    public RateLimiter() : this(() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, Task.Delay) { }
    internal RateLimiter(Func<double> clock, Func<TimeSpan, CancellationToken, Task> delayAsync)
    {
        this.clock = clock;
        this.delayAsync = delayAsync;
    }
    public double Mbps { get { lock (gate) return bytesPerSecond * 8 / 1e6; } set { lock (gate) { bytesPerSecond = Math.Max(0, value) * 1e6 / 8; next = Now; } } }
    private double Now => clock();
    public int ChunkSize { get { lock (gate) return bytesPerSecond <= 0 ? 65536 : (int)Math.Clamp(bytesPerSecond / 100, 512, 65536); } }
    public async ValueTask WaitAsync(int bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        double delay;
        lock (gate)
        {
            if (bytesPerSecond <= 0) return;
            double now = Now;
            next = Math.Max(next, now - MaxCatchUpSeconds);
            delay = next - now;
            next += bytes / bytesPerSecond;
        }
        if (delay > 0) await delayAsync(TimeSpan.FromSeconds(delay), token);
        token.ThrowIfCancellationRequested();
    }
}
