using System.Net;
using System.Text.Json;
using LanBench.Core;

namespace LanBench.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Contains("--licenses")) { Licenses.Export(Value(args, "--licenses") ?? "licenses"); return 0; }
            if (args.Contains("--self-test"))
            {
                var results = SelfTests.RunAsync().GetAwaiter().GetResult();
                WriteReport(Value(args, "--self-test") ?? "LanBench-self-test.json", results);
                return results.All(r => r.Passed) ? 0 : 1;
            }
            if (args.Contains("--receive") || args.Contains("--send") || args.Contains("--pull")) return RunHeadlessAsync(args).GetAwaiter().GetResult();
            ApplicationConfiguration.Initialize();
            if (args.Contains("--firewall-enable")) return Firewall.Configure(false);
            if (args.Contains("--firewall-remove")) return Firewall.Configure(true);
            string? preview = Value(args, "--render-preview");
            string? uiSmoke = Value(args, "--ui-smoke");
            using var form = new MainForm(preview is not null, uiSmoke is not null);
            if (preview is not null || uiSmoke is not null)
            {
                form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-30000, -30000); form.ShowInTaskbar = false;
                form.Shown += async (_, _) =>
                {
                    try
                    {
                        await Task.Delay(500);
                        if (uiSmoke is not null) WriteReport(uiSmoke, await form.RunUiSmokeAsync());
                        if (preview is not null) form.RenderTo(preview);
                    }
                    catch (Exception ex) { WriteReport(uiSmoke ?? preview! + ".error.json", new { passed = false, error = ex.ToString() }); }
                    finally { form.Close(); }
                };
            }
            Application.ThreadException += (_, e) => ReportError(e.Exception, args);
            Application.Run(form);
            return 0;
        }
        catch (Exception ex) { ReportError(ex, args); return 1; }
    }
    private static string? Value(string[] args, string key)
    {
        int i = Array.IndexOf(args, key);
        return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : null;
    }
    private static async Task<int> RunHeadlessAsync(string[] args)
    {
        var bind = IPAddress.Parse(Value(args, "--bind") ?? AdapterInfo.Enumerate().First().Address.ToString());
        int port = int.Parse(Value(args, "--port") ?? Defaults.DataPort.ToString());
        int echoPort = int.Parse(Value(args, "--echo-port") ?? Defaults.EchoPort.ToString());
        int seconds = int.Parse(Value(args, "--duration") ?? "0");
        int streams = int.Parse(Value(args, "--streams") ?? "8");
        double rate = double.Parse(Value(args, "--rate") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        bool pull = args.Contains("--pull");
        string? target = Value(args, pull ? "--pull" : "--send");
        string path = Value(args, "--report") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LanBench", "headless-report.json");
        var id = Guid.NewGuid().ToString("N");
        await using var node = new TransferNode(bind, port); node.Start();
        await using var echo = new EchoService(bind, echoPort);
        node.SetReceiving(true);
        var adapter = AdapterInfo.Enumerate().FirstOrDefault(a => a.Address.Equals(bind)) ?? new AdapterInfo("Loopback", bind, IPAddress.Parse("255.0.0.0"), 0, false);
        await using var discovery = args.Contains("--no-discovery") ? null : new DiscoveryService(adapter, () => new("lanbench.hello", Defaults.Protocol, id, Environment.MachineName, node.Port, echo.Port, node.Receiving, node.Busy || node.Sending, adapter.Speed));
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        await using var latency = new PeerLatency(bind);
        var monitoring = Task.Run(async () =>
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    await latency.UpdateAsync(discovery?.Peers ?? []);
                    await Task.Delay(500, stop.Token);
                }
            }
            catch (OperationCanceledException) { }
        });
        DateTime started = DateTime.UtcNow;
        try
        {
        if (target is not null)
        {
            int peerPort = int.Parse(Value(args, "--peer-port") ?? Defaults.DataPort.ToString());
            if (pull) await node.PullAsync(IPAddress.Parse(target), peerPort, streams, new() { Mbps = rate }, seconds > 0 ? TimeSpan.FromSeconds(seconds) : null, stop.Token);
            else await node.SendAsync(IPAddress.Parse(target), peerPort, streams, new() { Mbps = rate }, seconds > 0 ? TimeSpan.FromSeconds(seconds) : null, stop.Token);
        }
        else
        {
            try { await Task.Delay(seconds > 0 ? seconds * 1000 : Timeout.Infinite, stop.Token); } catch (OperationCanceledException) { }
        }
        }
        finally { stop.Cancel(); await monitoring; }
        var peerLatency = (discovery?.Peers ?? []).Select(peer => { var stats = latency.Snapshot(PeerLatency.Key(peer)); return new { peer.Name, peer.Address, probes = stats.Count, lossPercent = stats.Loss, latestMs = stats.Latest }; }).ToArray();
        WriteReport(path, new { peerLatency, success = true, version = Defaults.Version, startedUtc = started, endedUtc = DateTime.UtcNow, bind = bind.ToString(), port = node.Port, snapshot = node.Snapshot(), peers = discovery?.Peers ?? [] });
        return 0;
    }
    internal static void WriteReport<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
    }
    private static void ReportError(Exception ex, string[] args)
    {
        string path = Value(args, "--report") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LanBench", "last-error.json");
        try { WriteReport(path, new { success = false, version = Defaults.Version, error = ex.ToString() }); } catch { }
        if (!args.Contains("--self-test") && !args.Contains("--receive") && !args.Contains("--send") && !args.Contains("--pull") && !args.Contains("--render-preview") && !args.Contains("--ui-smoke"))
            MessageBox.Show($"{ex.Message}\n\nDetails: {path}", "LanBench", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
