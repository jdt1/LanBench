using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using LanBench.Core;

namespace LanBench.App;

internal sealed class MainForm : Form
{
    private readonly ComboBox adapters = new() { DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 600 };
    private readonly ListView peers = new() { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Height = 130, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox manual = new() { PlaceholderText = "Manual IPv4 address (optional)" };
    private readonly ComboBox mode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly NumericUpDown rate = new() { Minimum = .1m, Maximum = 1_000_000, Value = 1000, DecimalPlaces = 1, Increment = 100 };
    private readonly NumericUpDown streams = new() { Minimum = 1, Maximum = 32, Value = 8 };
    private readonly ComboBox duration = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox pingMode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox uncapped = new() { Text = "Maximum available bandwidth", Checked = true, AutoSize = true };
    private readonly CheckBox reconnect = new() { Text = "Reconnect automatically", Checked = true, AutoSize = true };
    private readonly CheckBox alsoReceive = new() { Text = "Also allow incoming tests", AutoSize = true };
    private readonly Button start = Theme.Button("Start receiving", true);
    private readonly Button stop = Theme.Button("Stop");
    private readonly Button firewall = Theme.Button("Enable LAN access");
    private readonly Label status = Theme.Label("Starting local discovery…");
    private readonly Label connection = Theme.Label("Select a peer to monitor its latency", 9);
    private readonly Label totals = Theme.Label("No session yet", 9);
    private readonly TextBox events = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Theme.Mist };
    private readonly Label txValue = Theme.Label("0.0", 27, true), rxValue = Theme.Label("0.0", 27, true), pingValue = Theme.Label("—", 27, true), lossValue = Theme.Label("—", 27, true);
    private readonly Label txDetail = Theme.Label("Peer confirmed: —", 8.5f), rxDetail = Theme.Label("Mb/s received", 8.5f), pingDetail = Theme.Label("P95 —  ·  jitter —", 8.5f), lossDetail = Theme.Label("Last 60 seconds", 8.5f);
    private readonly TimeChart throughput = new() { Title = "Throughput", Unit = "Mb/s" };
    private readonly TimeChart latencyChart = new() { Title = "Ping latency · 10 Hz", Unit = "ms", SeriesNames = ["Round-trip time"] };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 250 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Process process = Process.GetCurrentProcess();
    private readonly LatencyStatistics latency = new();
    private readonly List<MetricSample> samples = [];
    private readonly string instanceId = Guid.NewGuid().ToString("N");
    private readonly bool preview;
    private TransferNode? node;
    private EchoService? echo;
    private DiscoveryService? discovery;
    private LatencyMonitor? monitor;
    private CancellationTokenSource? sendStop;
    private Task? sendingTask;
    private RateLimiter limiter = new();
    private TransferSnapshot previous = new(0, 0, 0, 0, "");
    private double lastSampleTime;
    private TimeSpan previousCpu;
    private int ticks;
    private bool rebuilding, closing, closeReady, updatingPeers, changingMonitor;
    private string? monitoredAddress;
    private string peerSignature = "";
    private string lastEvent = "";
    private AdapterInfo? CurrentAdapter => adapters.SelectedItem as AdapterInfo;
    private Peer? SelectedPeer => peers.SelectedItems.Count > 0 ? peers.SelectedItems[0].Tag as Peer : null;

    public MainForm(bool preview = false)
    {
        this.preview = preview;
        Text = $"LanBench {Defaults.Version} · {Environment.MachineName}";
        Font = Theme.Font(); ForeColor = Theme.Ink; BackColor = Theme.Mist;
        ClientSize = new Size(1380, 900); MinimumSize = new Size(1160, 820);
        AutoScaleMode = AutoScaleMode.Dpi; StartPosition = FormStartPosition.CenterScreen;
        using var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("LanBench.jdt.ico")!;
        Icon = new Icon(iconStream);
        BuildLayout();
        mode.Items.AddRange(["Receive", "Send"]); mode.SelectedIndex = 0;
        duration.Items.AddRange(["Continuous", "30 seconds", "60 seconds", "5 minutes", "10 minutes"]); duration.SelectedIndex = 0;
        pingMode.Items.AddRange(["ICMP ping · 10 Hz", "App echo · 10 Hz"]); pingMode.SelectedIndex = 0;
        mode.SelectedIndexChanged += (_, _) => UpdateControls();
        uncapped.CheckedChanged += (_, _) => { UpdateRate(); UpdateControls(); };
        rate.ValueChanged += (_, _) => UpdateRate();
        pingMode.SelectedIndexChanged += async (_, _) => await RefreshMonitorAsync(true);
        peers.SelectedIndexChanged += async (_, _) => { if (!updatingPeers) await RefreshMonitorAsync(); };
        manual.Leave += async (_, _) => await RefreshMonitorAsync();
        start.Click += async (_, _) => await StartTestAsync();
        stop.Click += async (_, _) => await StopTestAsync();
        adapters.SelectedIndexChanged += async (_, _) => { if (!rebuilding && IsHandleCreated && !preview) await RebuildNetworkAsync(); };
        firewall.Click += async (_, _) => await ConfigureFirewallAsync(false);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Remove LanBench firewall rules", null, async (_, _) => await ConfigureFirewallAsync(true));
        firewall.ContextMenuStrip = menu;
        timer.Tick += (_, _) => SampleTick();
        Shown += async (_, _) =>
        {
            if (preview) { FillPreview(); return; }
            rebuilding = true;
            adapters.Items.AddRange(AdapterInfo.Enumerate());
            if (adapters.Items.Count > 0) adapters.SelectedIndex = 0;
            rebuilding = false;
            await RebuildNetworkAsync();
            previousCpu = process.TotalProcessorTime; lastSampleTime = clock.Elapsed.TotalSeconds;
            timer.Start();
        };
        FormClosing += OnClosing;
        UpdateControls();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 18, 24, 12), RowCount = 3, ColumnCount = 1 };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 74)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        Controls.Add(root);
        var header = new Panel { Dock = DockStyle.Fill };
        var title = Theme.Label("LanBench", 26, true); title.Location = new Point(0, -4); title.AutoSize = false; title.Size = new Size(300, 52); header.Controls.Add(title);
        var subtitle = Theme.Label("Network throughput & latency", 10); subtitle.Location = new Point(2, 47); subtitle.ForeColor = Theme.Muted; header.Controls.Add(subtitle);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 8, 0, 0) };
        var help = Theme.Button("Help"); help.Width = 70;
        var helpMenu = new ContextMenuStrip(); helpMenu.Items.Add("User guide", null, (_, _) => ShowHelp()); helpMenu.Items.Add("Third-party licenses", null, (_, _) => Licenses.Show(this));
        help.Click += (_, _) => helpMenu.Show(help, new Point(0, help.Height));
        var export = Theme.Button("Export CSV"); export.Width = 135; export.Click += (_, _) => ExportCsv();
        var clear = Theme.Button("Clear graphs"); clear.Width = 130; clear.Click += (_, _) => { throughput.Clear(); latencyChart.Clear(); latency.Clear(); samples.Clear(); };
        firewall.Width = 190;
        toolbar.Controls.AddRange([help, export, clear, firewall]); header.Controls.Add(toolbar);
        root.Controls.Add(header, 0, 0);
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 18)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.Controls.Add(body, 0, 1);
        var left = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(16), Margin = Padding.Empty };
        body.Controls.Add(left, 0, 0);
        void Caption(string text) { var label = Theme.Label(text.ToUpperInvariant(), 8.5f, true); label.ForeColor = Theme.Muted; label.Margin = new Padding(0, 10, 0, 5); left.Controls.Add(label); }
        void Add(Control control, int height = 30) { control.Width = 252; control.Height = height; control.Margin = new Padding(0, 0, 0, 7); left.Controls.Add(control); }
        Caption("Local interface"); Add(adapters);
        Caption("Nearby devices"); peers.Columns.Add("Device / address", 165); peers.Columns.Add("State", 72); Add(peers, 130);
        Add(manual);
        Caption("This device"); Add(mode);
        Caption("Target bandwidth · Mb/s"); Add(rate); Add(uncapped, 24);
        var pair = new TableLayoutPanel { ColumnCount = 2, Width = 252, Height = 58, Margin = new Padding(0, 3, 0, 7) };
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38)); pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        pair.Controls.Add(Theme.Label("Streams", 9), 0, 0); pair.Controls.Add(Theme.Label("Duration", 9), 1, 0);
        streams.Dock = duration.Dock = DockStyle.Fill; pair.Controls.Add(streams, 0, 1); pair.Controls.Add(duration, 1, 1); left.Controls.Add(pair);
        Add(reconnect, 22); Add(alsoReceive, 22);
        Caption("Latency monitor"); Add(pingMode);
        var buttons = new FlowLayoutPanel { Width = 252, Height = 42, Margin = new Padding(0, 9, 0, 4), WrapContents = false };
        start.Width = 174; stop.Width = 66; stop.Margin = Padding.Empty; buttons.Controls.AddRange([start, stop]); left.Controls.Add(buttons);
        connection.AutoSize = false; connection.Width = 252; connection.Height = 45; connection.ForeColor = Theme.Muted; left.Controls.Add(connection);
        var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, Margin = Padding.Empty };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 108)); right.RowStyles.Add(new RowStyle(SizeType.Percent, 56)); right.RowStyles.Add(new RowStyle(SizeType.Percent, 44)); right.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); right.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        body.Controls.Add(right, 2, 0);
        var cards = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Margin = Padding.Empty };
        for (int i = 0; i < 4; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        void Card(int column, string caption, Label value, Label detail)
        {
            var card = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(14, 10, 10, 8), Margin = new Padding(0, 0, column == 3 ? 0 : 10, 12) };
            var label = Theme.Label(caption.ToUpperInvariant(), 8.5f, true); label.Location = new Point(14, 10); label.ForeColor = Theme.Muted;
            value.Location = new Point(10, 28); detail.Location = new Point(14, 73); detail.ForeColor = Theme.Muted;
            card.Controls.AddRange([label, value, detail]); cards.Controls.Add(card, column, 0);
        }
        Card(0, "Sent · Mb/s", txValue, txDetail); Card(1, "Received · Mb/s", rxValue, rxDetail); Card(2, "Ping · ms", pingValue, pingDetail); Card(3, "Ping loss · %", lossValue, lossDetail);
        right.Controls.Add(cards, 0, 0); throughput.Margin = new Padding(0, 0, 0, 12); latencyChart.Margin = Padding.Empty;
        right.Controls.Add(throughput, 0, 1); right.Controls.Add(latencyChart, 0, 2);
        totals.Dock = DockStyle.Fill; totals.TextAlign = ContentAlignment.MiddleLeft; totals.AutoSize = false; totals.Margin = Padding.Empty; right.Controls.Add(totals, 0, 3);
        events.Dock = DockStyle.Fill; events.Font = Theme.Font(8.5f); events.ForeColor = Theme.Muted; right.Controls.Add(events, 0, 4);
        status.Dock = DockStyle.Fill; status.AutoSize = false; status.AutoEllipsis = true; status.TextAlign = ContentAlignment.BottomLeft; status.ForeColor = Theme.Muted; status.Margin = Padding.Empty; root.Controls.Add(status, 0, 2);
    }

    private async Task RebuildNetworkAsync()
    {
        if (rebuilding || closing) return;
        rebuilding = true; UpdateControls();
        try
        {
            await StopTestAsync(); await DisposeNetworkAsync();
            var adapter = CurrentAdapter;
            if (adapter is null) { Log("No IPv4 network interface available. Connect Ethernet and restart LanBench."); return; }
            node = new TransferNode(adapter.Address); node.Status += message => Ui(() => Log(message)); node.Start();
            echo = new EchoService(adapter.Address);
            discovery = new DiscoveryService(adapter, () => new("lanbench.hello", 1, instanceId, Environment.MachineName, node.Port, echo.Port, node.Receiving, node.Busy, adapter.Speed));
            discovery.Error += error => Ui(() => Log($"Discovery: {error}"));
            previous = node.Snapshot();
            Log($"Ready on {adapter.Address} · {adapter.Name}. Click Enable LAN access on each device if discovery or receiving is blocked.");
        }
        catch (Exception ex) { Log($"Network startup failed: {ex.Message}"); await DisposeNetworkAsync(); }
        finally { rebuilding = false; UpdateControls(); }
    }
    private void UpdateRate() { limiter.Mbps = uncapped.Checked ? 0 : (double)rate.Value; throughput.Target = uncapped.Checked || mode.SelectedIndex != 1 ? 0 : (double)rate.Value; }
    private void UpdateControls()
    {
        bool active = sendStop is not null || node?.Receiving == true;
        bool isSend = mode.SelectedIndex == 1;
        start.Text = isSend ? "Start sending" : "Start receiving";
        start.Enabled = !active && !rebuilding && (node is not null || preview);
        stop.Enabled = active;
        adapters.Enabled = mode.Enabled = streams.Enabled = duration.Enabled = !active && !rebuilding;
        streams.Enabled = duration.Enabled = isSend && !active && !rebuilding;
        uncapped.Enabled = isSend; rate.Enabled = isSend && !uncapped.Checked;
        alsoReceive.Enabled = isSend && !active; reconnect.Enabled = isSend;
        peers.Enabled = manual.Enabled = sendStop is null;
        UpdateRate();
    }
    private (IPAddress Address, int Port, int EchoPort)? Destination()
    {
        if (!string.IsNullOrWhiteSpace(manual.Text))
            return IPAddress.TryParse(manual.Text.Trim(), out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? (ip, Defaults.DataPort, Defaults.EchoPort) : null;
        var peer = SelectedPeer;
        return peer is null ? null : (IPAddress.Parse(peer.Address), peer.Port, peer.EchoPort);
    }
    private async Task StartTestAsync()
    {
        if (node is null) return;
        if (mode.SelectedIndex == 0) { node.SetReceiving(true); Log("Receiving enabled. Choose this device on a sender."); UpdateControls(); return; }
        var target = Destination();
        if (target is null) { Log("Select a nearby device or enter a valid IPv4 address."); manual.Focus(); return; }
        if (target.Value.Address.Equals(CurrentAdapter!.Address) && target.Value.Port == node.Port) { Log("Choose another device; this is your own address."); return; }
        if (manual.Text.Length == 0 && SelectedPeer is { Receiving: false } && !alsoReceive.Checked) { Log("The selected peer is idle. Click Start receiving on that device first."); return; }
        int streamCount = (int)streams.Value;
        int seconds = new[] { 0, 30, 60, 300, 600 }[duration.SelectedIndex];
        node.SetReceiving(alsoReceive.Checked);
        sendStop = new CancellationTokenSource();
        var token = sendStop.Token;
        UpdateRate(); UpdateControls();
        await RefreshMonitorAsync();
        sendingTask = RunSenderAsync(target.Value.Address, target.Value.Port, streamCount, seconds, token);
        try { await sendingTask; }
        finally
        {
            sendStop?.Dispose(); sendStop = null; sendingTask = null;
            node?.SetReceiving(false); UpdateControls();
        }
    }
    private async Task RunSenderAsync(IPAddress address, int port, int streamCount, int seconds, CancellationToken token)
    {
        do
        {
            try
            {
                Log($"Sending to {address} · {streamCount} streams · {(seconds == 0 ? "continuous" : seconds + " seconds")}");
                await node!.SendAsync(address, port, streamCount, limiter, seconds == 0 ? null : TimeSpan.FromSeconds(seconds), token);
                Log(token.IsCancellationRequested ? "Sending stopped" : "Timed test completed"); return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (token.IsCancellationRequested) return;
                Log($"Connection: {ex.Message}");
                if (seconds != 0 || !reconnect.Checked) return;
                Log("Retrying in 3 seconds. Stop cancels retries.");
                try { await Task.Delay(3000, token); } catch (OperationCanceledException) { return; }
            }
        } while (!token.IsCancellationRequested);
    }
    private async Task StopTestAsync()
    {
        sendStop?.Cancel(); node?.SetReceiving(false);
        var task = sendingTask;
        if (task is not null) { try { await task; } catch (OperationCanceledException) { } }
        UpdateControls();
    }
    private async Task RefreshMonitorAsync(bool force = false)
    {
        if (changingMonitor || rebuilding || closing || preview || CurrentAdapter is null) return;
        var target = Destination();
        if ((target is null || (mode.SelectedIndex == 0 && node?.Busy == true)) && node?.Snapshot().RemoteName is string name)
        {
            string candidate = name.Split('·').Last().Trim();
            if (IPAddress.TryParse(candidate, out var ip)) target = (ip, Defaults.DataPort, Defaults.EchoPort);
        }
        string? address = target?.Address.ToString();
        if (!force && address == monitoredAddress) return;
        changingMonitor = true;
        try
        {
            if (monitor is not null) { await monitor.DisposeAsync(); monitor = null; }
            if (closing || rebuilding) return;
            monitoredAddress = address; latency.Clear(); latencyChart.Clear();
            if (target is null) return;
            bool icmp = pingMode.SelectedIndex == 0;
            monitor = new LatencyMonitor(CurrentAdapter.Address, target.Value.Address, icmp, target.Value.EchoPort);
            monitor.Sample += sample =>
            {
                latency.Add(sample);
                Ui(() => latencyChart.Add(sample.TimeUtc, sample.Milliseconds));
            };
            connection.Text = $"Monitoring {address}\n{(icmp ? "ICMP · follows Windows routing" : "App echo · selected interface")} · 10 Hz";
        }
        catch (Exception ex) { Log($"Latency monitor: {ex.Message}"); }
        finally { changingMonitor = false; }
    }
    private void RefreshPeers()
    {
        var found = discovery?.Peers ?? [];
        string signature = string.Join('|', found.Select(p => $"{p.Id}:{p.Address}:{p.Receiving}:{p.Busy}"));
        if (signature == peerSignature) return;
        peerSignature = signature; string? selected = SelectedPeer?.Id; updatingPeers = true;
        peers.BeginUpdate(); peers.Items.Clear();
        foreach (var peer in found)
        {
            var item = new ListViewItem($"{peer.Name} / {peer.Address}") { Tag = peer, ToolTipText = $"{peer.Name}\n{peer.Address}:{peer.Port}\nLink {peer.LinkSpeed / 1e6:0} Mb/s" };
            item.SubItems.Add(peer.Busy ? "Busy" : peer.Receiving ? "Ready" : "Idle");
            peers.Items.Add(item); if (peer.Id == selected) item.Selected = true;
        }
        peers.EndUpdate(); updatingPeers = false;
        if (selected is null && found.Length == 1) peers.Items[0].Selected = true;
    }
    private void SampleTick()
    {
        if (closing || node is null) return;
        double now = clock.Elapsed.TotalSeconds, elapsed = now - lastSampleTime;
        if (elapsed <= 0) return;
        lastSampleTime = now;
        var current = node.Snapshot();
        double tx = Math.Max(0, current.SentBytes - previous.SentBytes) * 8 / elapsed / 1e6;
        double rx = Math.Max(0, current.ReceivedBytes - previous.ReceivedBytes) * 8 / elapsed / 1e6;
        double confirmed = Math.Max(0, current.ConfirmedBytes - previous.ConfirmedBytes) * 8 / elapsed / 1e6;
        var cpu = process.TotalProcessorTime;
        double cpuPercent = Math.Clamp((cpu - previousCpu).TotalSeconds / elapsed / Environment.ProcessorCount * 100, 0, 100);
        previousCpu = cpu; previous = current;
        var ping = latency.Snapshot();
        var time = DateTime.UtcNow;
        throughput.Add(time, tx, rx, confirmed);
        samples.Add(new(time, tx, rx, confirmed, ping.Latest, ping.Loss, cpuPercent));
        if (samples.Count > 14400) samples.RemoveRange(0, samples.Count - 14400);
        txValue.Text = tx.ToString("0.0"); rxValue.Text = rx.ToString("0.0");
        txDetail.Text = $"Peer confirmed: {confirmed:0.0} Mb/s";
        rxDetail.Text = $"{current.ReceivedBytes / 1e9:0.000} GB received";
        pingValue.Text = ping.Latest?.ToString("0.00") ?? "—";
        lossValue.Text = ping.Count > 0 ? ping.Loss.ToString("0.0") : "—";
        pingDetail.Text = $"P95 {ping.P95:0.0} · jitter {ping.Jitter:0.0}";
        lossDetail.Text = $"{ping.Count} probes · last 60s";
        double utilization = CurrentAdapter?.Speed > 0 ? Math.Max(tx, rx) * 1e6 / CurrentAdapter.Speed * 100 : 0;
        totals.Text = $"Sent {current.SentBytes / 1e9:0.000} GB   ·   Received {current.ReceivedBytes / 1e9:0.000} GB   ·   Link {utilization:0}%   ·   CPU {cpuPercent:0.0}%   ·   {(int)(now / 3600):00}:{(int)(now / 60) % 60:00}:{(int)now % 60:00}";
        if (++ticks % 4 == 0)
        {
            RefreshPeers();
            if (node.Busy && (monitor is null || mode.SelectedIndex == 0)) _ = RefreshMonitorAsync();
        }
    }
    private async Task ConfigureFirewallAsync(bool remove)
    {
        string message = remove ? "Remove the three LanBench firewall rules?" : "Allow LanBench discovery and TCP tests from your local subnet, plus ICMP ping replies? Windows will ask for administrator permission. Rules apply to this EXE path; repeat this after moving it.";
        if (MessageBox.Show(this, message, "LAN access", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
        try { int code = await Firewall.LaunchAsync(remove); Log(code == 0 ? remove ? "LanBench firewall rules removed" : "LAN access enabled" : "Firewall setup failed; see the setup message"); }
        catch (Exception ex) { Log($"Firewall setup: {ex.Message}"); }
    }
    private void ExportCsv()
    {
        using var dialog = new SaveFileDialog { Filter = "CSV files|*.csv", FileName = $"LanBench-{DateTime.Now:yyyyMMdd-HHmmss}.csv" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var lines = new List<string> { "utc,sent_mbps,received_mbps,peer_confirmed_mbps,ping_ms,ping_loss_pct,cpu_pct" };
            foreach (var s in samples) lines.Add(FormattableString.Invariant($"{s.TimeUtc:O},{s.SentMbps:F4},{s.ReceivedMbps:F4},{s.ConfirmedMbps:F4},{s.PingMs?.ToString("F4", CultureInfo.InvariantCulture)},{s.LossPercent:F2},{s.CpuPercent:F2}"));
            File.WriteAllLines(dialog.FileName, lines, new UTF8Encoding(true)); Log($"Exported {samples.Count} samples to {dialog.FileName}");
        }
        catch (Exception ex) { Log($"Export failed: {ex.Message}"); }
    }
    private void ShowHelp() => MessageBox.Show(this,
        "1. Run this EXE on both devices and select the Ethernet interface.\n2. Click Enable LAN access on both if needed.\n3. Choose Receive, then Start receiving on the destination.\n4. Choose Send and select that peer on the source. Set a target or maximum bandwidth, then Start sending.\n\nContinuous is the default. Stop cancels traffic and reconnects. The bandwidth target is shared across all streams and can change live. To load both directions, select Send and Also allow incoming tests on both devices.\n\nDiscovery stays within the local network. For routed networks, enter the peer IPv4 address. ICMP follows the Windows route; App echo binds to the selected interface and works when ICMP is blocked. Failed pings appear as gaps. P95, jitter and loss cover the last 60 seconds. Graphs show 120 seconds; CSV retains up to one hour.\n\nThis is a LAN memory-to-memory TCP test, not an internet or disk benchmark. Use only trusted networks. No data files are transmitted. No installer or external runtime is required.",
        $"LanBench {Defaults.Version} · Help", MessageBoxButtons.OK, MessageBoxIcon.Information);
    private void Log(string message)
    {
        if (message == lastEvent) return;
        lastEvent = message; status.Text = message;
        events.AppendText($"{DateTime.Now:HH:mm:ss}  {message}{Environment.NewLine}");
        if (events.Lines.Length > 100) events.Lines = events.Lines.TakeLast(80).ToArray();
    }
    private void Ui(Action action)
    {
        if (closing || IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(() => { if (!closing && !IsDisposed) action(); }); } catch (InvalidOperationException) { }
    }
    private async Task DisposeNetworkAsync()
    {
        while (changingMonitor) await Task.Delay(10);
        if (monitor is not null) { await monitor.DisposeAsync(); monitor = null; }
        monitoredAddress = null;
        if (discovery is not null) { await discovery.DisposeAsync(); discovery = null; }
        if (echo is not null) { await echo.DisposeAsync(); echo = null; }
        if (node is not null) { await node.DisposeAsync(); node = null; }
        peerSignature = ""; peers.Items.Clear();
    }
    private async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (closeReady) return;
        e.Cancel = true;
        if (closing) return;
        closing = true; timer.Stop(); Enabled = false;
        try { await StopTestAsync(); await DisposeNetworkAsync(); }
        finally { closeReady = true; timer.Dispose(); process.Dispose(); Close(); }
    }
    private void FillPreview()
    {
        adapters.Items.Add(new AdapterInfo("Ethernet", IPAddress.Parse("192.168.1.10"), IPAddress.Parse("255.255.255.0"), 1_000_000_000, true)); adapters.SelectedIndex = 0;
        var peer = new Peer("demo", "workstation", "192.168.1.20", Defaults.DataPort, Defaults.EchoPort, true, false, 1_000_000_000, DateTime.UtcNow);
        var item = new ListViewItem("workstation / 192.168.1.20") { Tag = peer }; item.SubItems.Add("Ready"); peers.Items.Add(item); item.Selected = true;
        mode.SelectedIndex = 1; uncapped.Checked = false; rate.Value = 800;
        for (int i = 0; i <= 480; i++)
        {
            var t = DateTime.UtcNow.AddSeconds(-120 + i * .25);
            double speed = i < 50 ? i * 16 : 797 + Math.Sin(i * .31) * 8 + Math.Cos(i * .08) * 5;
            throughput.Add(t, speed, 0, Math.Max(0, speed - 2.5));
            latencyChart.Add(t, .8 + Math.Abs(Math.Sin(i * .18)) * .6 + (i is > 290 and < 310 ? 4 : 0));
        }
        txValue.Text = "798.4"; rxValue.Text = "0.0"; pingValue.Text = "1.24"; lossValue.Text = "0.0";
        txDetail.Text = "Peer confirmed: 796.1 Mb/s"; pingDetail.Text = "P95 1.4 · jitter 0.2"; lossDetail.Text = "600 probes · last 60s";
        totals.Text = "Sent 11.72 GB   ·   Received 0.00 GB   ·   Link 80%   ·   CPU 3.2%   ·   00:02:00";
        connection.Text = "Monitoring 192.168.1.20\nICMP · 10 Hz";
        status.Text = "PREVIEW — simulated data for layout verification";
        events.Text = "12:00:00  Receiver ready: workstation\r\n12:00:01  Sending · 8 streams · continuous · target 800 Mb/s";
        UpdateControls();
    }
    public void RenderTo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var bitmap = new Bitmap(Width, Height); DrawToBitmap(bitmap, new Rectangle(0, 0, Width, Height)); bitmap.Save(path);
    }
    public async Task<object> RunUiSmokeAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while ((node is null || rebuilding) && DateTime.UtcNow < deadline) await Task.Delay(100);
        if (node is null || rebuilding) throw new Exception("UI did not initialize its network services");
        start.PerformClick();
        if (!node.Receiving) throw new Exception("Start receiving button did not enable the receiver");
        await using var peerNode = new TransferNode(CurrentAdapter!.Address, 0); peerNode.Start(); peerNode.SetReceiving(true);
        await peerNode.SendAsync(CurrentAdapter.Address, node.Port, 2, new() { Mbps = 8 }, TimeSpan.FromSeconds(1), default);
        await StopTestAsync();
        if (node.Receiving || node.Snapshot().ReceivedBytes < 100000) throw new Exception("UI receiver did not transfer and stop");
        mode.SelectedIndex = 1; uncapped.Checked = false; rate.Value = 8;
        updatingPeers = true; peers.Items.Clear();
        var peer = new Peer("smoke", "Local smoke test", CurrentAdapter.Address.ToString(), peerNode.Port, echo!.Port, true, false, CurrentAdapter.Speed, DateTime.UtcNow);
        var item = new ListViewItem(peer.Name) { Tag = peer }; item.SubItems.Add("Ready"); peers.Items.Add(item); item.Selected = true; updatingPeers = false;
        var send = StartTestAsync();
        await Task.Delay(1200);
        await StopTestAsync(); await send;
        if (node.Snapshot().SentBytes < 100000 || peerNode.Snapshot().ReceivedBytes < 100000 || sendStop is not null) throw new Exception("UI sender did not transfer and stop");
        return new { passed = true, receivedBytes = node.Snapshot().ReceivedBytes, sentBytes = node.Snapshot().SentBytes, plottedSamples = samples.Count, iconPresent = Icon is not null, note = "GUI controls and engine on the same host; no physical LAN throughput claim" };
    }
}
