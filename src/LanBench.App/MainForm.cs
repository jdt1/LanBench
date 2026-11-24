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
    private readonly CheckBox uncapped = new() { Text = "Maximum available bandwidth", Checked = true, AutoSize = true };
    private readonly CheckBox reconnect = new() { Text = "Reconnect automatically", Checked = true, AutoSize = true };
    private readonly Button start = Theme.Button("Start receiving", true);
    private readonly Button stop = Theme.Button("Stop / pause");
    private readonly Button firewall = Theme.Button("Enable LAN access");
    private readonly Label status = Theme.Label("Starting local discovery…");
    private readonly Label connection = Theme.Label("All peers · UDP round trip · fixed 10 Hz each", 9);
    private readonly Label totals = Theme.Label("No session yet", 9);
    private readonly TextBox events = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Theme.Mist };
    private readonly Label txValue = Theme.Label("0.0", 27, true), rxValue = Theme.Label("0.0", 27, true), pingValue = Theme.Label("—", 27, true), lossValue = Theme.Label("—", 27, true);
    private readonly Label txDetail = Theme.Label("Peer confirmed: —", 8.5f), rxDetail = Theme.Label("Mb/s received", 8.5f), pingDetail = Theme.Label("P95 —  ·  jitter —", 8.5f), lossDetail = Theme.Label("Last 60 seconds", 8.5f);
    private readonly TimeChart throughput = new() { Title = "Throughput", Unit = "Mb/s" };
    private readonly TimeChart latencyChart = new() { Title = "Ping latency · 10 Hz", Unit = "ms", SeriesNames = ["Round-trip time"] };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 250 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Process process = Process.GetCurrentProcess();
    private PeerLatency? latency;
    private readonly Label availability = Theme.Label("Available for peer tests", 9, true);
    private readonly Label direction = Theme.Label("This PC → selected peer", 9);
    private readonly List<MetricSample> samples = [];
    private readonly string instanceId = Guid.NewGuid().ToString("N");
    private readonly bool preview;
    private readonly bool isolatedSmoke;
    private TransferNode? node;
    private EchoService? echo;
    private DiscoveryService? discovery;
    private CancellationTokenSource? sendStop;
    private Task? sendingTask;
    private RateLimiter limiter = new();
    private TransferSnapshot previous = new(0, 0, 0, 0, "");
    private double lastSampleTime;
    private TimeSpan previousCpu;
    private int ticks;
    private bool rebuilding, closing, closeReady, updatingPeers, changingMonitor;
    private string? monitoredKey;
    private string peerSignature = "";
    private string lastEvent = "";
    private AdapterInfo? CurrentAdapter => adapters.SelectedItem as AdapterInfo;
    private Peer? SelectedPeer => peers.SelectedItems.Count > 0 ? peers.SelectedItems[0].Tag as Peer : null;

    public MainForm(bool preview = false, bool isolatedSmoke = false)
    {
        this.preview = preview;
        this.isolatedSmoke = isolatedSmoke;
        Text = $"LanBench {Defaults.Version} · {Environment.MachineName}";
        Font = Theme.Font(); ForeColor = Theme.Ink; BackColor = Theme.Mist;
        ClientSize = new Size(1480, 1000); MinimumSize = new Size(1100, 720);
        AutoScaleMode = AutoScaleMode.Dpi; StartPosition = FormStartPosition.CenterScreen;
        using var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("LanBench.jdt.ico")!;
        Icon = new Icon(iconStream);
        BuildLayout();
        mode.Items.AddRange(["Wait for peer", "Push · this PC → peer", "Pull · peer → this PC"]); mode.SelectedIndex = 1;
        duration.Items.AddRange(["Continuous", "30 seconds", "60 seconds", "5 minutes", "10 minutes"]); duration.SelectedIndex = 0;
        mode.SelectedIndexChanged += (_, _) => UpdateControls();
        uncapped.CheckedChanged += (_, _) => { UpdateRate(); UpdateControls(); };
        rate.ValueChanged += (_, _) => UpdateRate();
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
            if (ShowInTaskbar)
            {
                var area = Screen.FromControl(this).WorkingArea;
                Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
                Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right - Width)), Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)));
            }
            if (preview) { FillPreview(); return; }
            rebuilding = true;
            adapters.Items.AddRange(isolatedSmoke ? [new AdapterInfo("Isolated GUI smoke", IPAddress.Loopback, IPAddress.Parse("255.0.0.0"), 1_000_000_000, true)] : AdapterInfo.Enumerate());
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
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 92)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        Controls.Add(root);
        var header = new Panel { Dock = DockStyle.Fill };
        using var brandStream = typeof(MainForm).Assembly.GetManifestResourceStream("LanBench.logo.png")!;
        var brand = new PictureBox { Image = new Bitmap(brandStream), SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(0, 8), Size = new Size(180, 52) }; header.Controls.Add(brand);
        var title = Theme.Label("LanBench", 26, true); title.Font = Theme.Heading(26); title.Location = new Point(212, -4); title.AutoSize = false; title.Size = new Size(300, 52); header.Controls.Add(title);
        var subtitle = Theme.Label("Network throughput & latency", 10); subtitle.Location = new Point(214, 47); subtitle.ForeColor = Theme.Muted; header.Controls.Add(subtitle);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 8, 0, 0) };
        var help = Theme.Button("Help"); help.Width = 70;
        var helpMenu = new ContextMenuStrip(); helpMenu.Items.Add("User guide", null, (_, _) => ShowHelp()); helpMenu.Items.Add("Third-party licenses", null, (_, _) => Licenses.Show(this));
        help.Click += (_, _) => helpMenu.Show(help, new Point(0, help.Height));
        var export = Theme.Button("Export CSV"); export.Width = 135; export.Click += (_, _) => ExportCsv();
        var clear = Theme.Button("Clear graphs"); clear.Width = 130; clear.Click += (_, _) => { throughput.Clear(); latencyChart.Clear(); latency?.Clear(); samples.Clear(); };
        firewall.Width = 190;
        toolbar.Controls.AddRange([help, export, clear, firewall]); header.Controls.Add(toolbar);
        header.Controls.Add(new SpectrumLine { Dock = DockStyle.Bottom, Height = 3 });
        root.Controls.Add(header, 0, 0);
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 450)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 18)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.Controls.Add(body, 0, 1);
        var left = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(16), Margin = Padding.Empty };
        var leftHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty };
        var leftFooter = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 162, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16, 0, 16, 8) };
        leftHost.Controls.Add(left); leftHost.Controls.Add(leftFooter); body.Controls.Add(leftHost, 0, 0);
        void Caption(string text) { var label = Theme.Label(text.ToUpperInvariant(), 8.5f, true); label.ForeColor = Theme.Muted; label.Margin = new Padding(0, 10, 0, 5); left.Controls.Add(label); }
        void Add(Control control, int height = 30) { control.Width = 402; control.Height = height; control.Margin = new Padding(0, 0, 0, 7); left.Controls.Add(control); }
        Caption("Local interface"); Add(adapters);
        Caption("Peers · latency measured on every device"); peers.ShowItemToolTips = true; peers.Font = Theme.Font(9); peers.Columns.Add("Device / IPv4", 200); peers.Columns.Add("State", 58); peers.Columns.Add("RTT ms", 70); peers.Columns.Add("Loss %", 68); Add(peers, 152);
        Caption("Manual IPv4 · optional"); Add(manual);
        Caption("Test direction"); Add(mode);
        direction.AutoSize = false; direction.ForeColor = Theme.Muted; Add(direction, 44);
        Caption("Target bandwidth · Mb/s"); Add(rate); Add(uncapped, 24);
        var pair = new TableLayoutPanel { ColumnCount = 2, Width = 402, Height = 58, Margin = new Padding(0, 3, 0, 7) };
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38)); pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        pair.Controls.Add(Theme.Label("Streams", 9), 0, 0); pair.Controls.Add(Theme.Label("Duration", 9), 1, 0);
        streams.Dock = duration.Dock = DockStyle.Fill; pair.Controls.Add(streams, 0, 1); pair.Controls.Add(duration, 1, 1); left.Controls.Add(pair);
        Add(reconnect, 22);
        var buttons = new FlowLayoutPanel { Width = 402, Height = 42, Margin = new Padding(0, 9, 0, 4), WrapContents = false };
        start.Width = 242; stop.Width = 152; stop.Margin = Padding.Empty; buttons.Controls.AddRange([start, stop]); leftFooter.Controls.Add(buttons);
        connection.AutoSize = false; connection.Width = 402; connection.Height = 50; connection.ForeColor = Theme.Muted; leftFooter.Controls.Add(connection);
        availability.AutoSize = false; availability.Width = 402; availability.Height = 42; leftFooter.Controls.Add(availability);
        var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, Margin = Padding.Empty };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 108)); right.RowStyles.Add(new RowStyle(SizeType.Percent, 56)); right.RowStyles.Add(new RowStyle(SizeType.Percent, 44)); right.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); right.RowStyles.Add(new RowStyle(SizeType.Absolute, 214));
        Resize += (_, _) => right.RowStyles[4].Height = (ClientSize.Height < 900f * DeviceDpi / 96 ? 130 : 214) * DeviceDpi / 96f;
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
        var console = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Ink, Padding = new Padding(14, 10, 14, 10), Margin = Padding.Empty };
        var consoleHeader = new Panel { Dock = DockStyle.Top, Height = 26 };
        var consoleTitle = Theme.Label("CONSOLE LOG", 9, true); consoleTitle.ForeColor = Theme.Cyan; consoleHeader.Controls.Add(consoleTitle);
        var consoleActions = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 130, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        foreach (var name in new[] { "Clear", "Copy" })
        {
            var action = new LinkLabel { Text = name, AutoSize = true, LinkColor = Color.White, ActiveLinkColor = Theme.Cyan, Margin = new Padding(12, 0, 0, 0) };
            action.Click += (_, _) => { if (name == "Clear") { events.Clear(); lastEvent = ""; } else if (events.TextLength > 0) Clipboard.SetText(events.Text); };
            consoleActions.Controls.Add(action);
        }
        consoleHeader.Controls.Add(consoleActions);
        events.Dock = DockStyle.Fill; events.Font = new Font("Consolas", 9.5f); events.ForeColor = Theme.Mist; events.BackColor = Theme.Ink; events.WordWrap = false;
        console.Controls.Add(events); console.Controls.Add(consoleHeader); right.Controls.Add(console, 0, 4);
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
            node = new TransferNode(adapter.Address, isolatedSmoke ? 0 : Defaults.DataPort); node.Status += message => Ui(() => { Log(message); UpdateControls(); }); node.Start(); node.SetReceiving(true);
            latency = new PeerLatency(adapter.Address);
            latency.Sample += (peer, sample) => Ui(() => { if (PeerLatency.Key(peer) == monitoredKey) latencyChart.Add(sample.TimeUtc, sample.Milliseconds); });
            echo = new EchoService(adapter.Address, isolatedSmoke ? 0 : Defaults.EchoPort);
            if (!isolatedSmoke)
            {
                discovery = new DiscoveryService(adapter, () => new("lanbench.hello", Defaults.Protocol, instanceId, Environment.MachineName, node.Port, echo.Port, node.Receiving, node.Busy || node.Sending, adapter.Speed));
                discovery.Error += error => Ui(() => Log($"Discovery: {error}"));
            }
            previous = node.Snapshot();
            Log($"Ready on {adapter.Address} · {adapter.Name}. Click Enable LAN access on each device if discovery or receiving is blocked.");
        }
        catch (Exception ex) { Log($"Network startup failed: {ex.Message}"); await DisposeNetworkAsync(); }
        finally { rebuilding = false; UpdateControls(); }
    }
    private void UpdateRate() { double cap = uncapped.Checked ? 0 : (double)rate.Value; if (limiter.Mbps != cap) limiter.Mbps = cap; throughput.Target = uncapped.Checked || mode.SelectedIndex == 0 ? 0 : (double)rate.Value; }
    private void UpdateControls()
    {
        bool active = sendStop is not null || node?.Sending == true;
        bool incoming = node?.Busy == true;
        bool isTest = mode.SelectedIndex > 0;
        start.Text = mode.SelectedIndex == 1 ? "Start push" : mode.SelectedIndex == 2 ? "Start pull" : "Resume availability";
        start.Enabled = !active && !(incoming && mode.SelectedIndex == 2) && !rebuilding && (node is not null || preview) && (isTest || node?.Receiving != true);
        stop.Enabled = active || node?.Receiving == true;
        mode.Enabled = !active && !rebuilding; adapters.Enabled = !active && !incoming && !rebuilding;
        streams.Enabled = duration.Enabled = isTest && !active && !rebuilding;
        uncapped.Enabled = isTest; rate.Enabled = isTest && !uncapped.Checked;
        reconnect.Enabled = isTest;
        manual.Enabled = sendStop is null;
        direction.Text = mode.SelectedIndex == 1 ? "This PC → peer. Start here to send data.\nThe peer must be available; no click there needed." : mode.SelectedIndex == 2 ? "Peer → this PC. Start here to request data.\nThe peer runs the sender with your bandwidth cap." : "Accept pushes and pull requests from peers.\nUse Stop / pause to refuse new tests.";
        availability.Text = node?.Receiving == true ? (active || incoming) ? "ACTIVE · Stop / pause ends local traffic" : "AVAILABLE · peers can push to or pull from this PC" : "PAUSED · resume or start a test to become available";
        availability.ForeColor = node?.Receiving == true ? Theme.Violet : Theme.Muted;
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
        if (!node.Receiving) node.SetReceiving(true);
        if (mode.SelectedIndex == 0) { Log("Available: peers can push data here or request a sender here."); UpdateControls(); return; }
        var target = Destination();
        if (target is null) { Log("Select a nearby device or enter a valid IPv4 address."); manual.Focus(); return; }
        if (target.Value.Address.Equals(CurrentAdapter!.Address) && target.Value.Port == node.Port) { Log("Choose another device; this is your own address."); return; }
        if (manual.Text.Length == 0 && SelectedPeer is { Receiving: false }) { Log("Peer is paused. Resume availability on that device first."); return; }
        int streamCount = (int)streams.Value;
        int seconds = new[] { 0, 30, 60, 300, 600 }[duration.SelectedIndex];
        sendStop = new CancellationTokenSource();
        var token = sendStop.Token;
        UpdateRate(); UpdateControls();
        await RefreshMonitorAsync();
        sendingTask = RunSenderAsync(target.Value.Address, target.Value.Port, streamCount, seconds, mode.SelectedIndex == 2, token);
        try { await sendingTask; }
        finally
        {
            sendStop?.Dispose(); sendStop = null; sendingTask = null;
            UpdateControls();
        }
    }
    private async Task RunSenderAsync(IPAddress address, int port, int streamCount, int seconds, bool pull, CancellationToken token)
    {
        do
        {
            try
            {
                Log($"{(pull ? "PULL: peer -> this PC" : "PUSH: this PC -> peer")} / {address} · {streamCount} streams · {(seconds == 0 ? "continuous" : seconds + " seconds")}");
                if (pull) await node!.PullAsync(address, port, streamCount, limiter, seconds == 0 ? null : TimeSpan.FromSeconds(seconds), token);
                else await node!.SendAsync(address, port, streamCount, limiter, seconds == 0 ? null : TimeSpan.FromSeconds(seconds), token);
                Log(token.IsCancellationRequested ? "Test stopped" : seconds > 0 ? "Timed test completed" : "Peer ended test"); return;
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
        sendStop?.Cancel(); node?.SetReceiving(false); node?.StopOutgoing();
        var task = sendingTask;
        if (task is not null) { try { await task; } catch (OperationCanceledException) { } }
        UpdateControls();
    }
    private async Task RefreshMonitorAsync(bool force = false)
    {
        if (changingMonitor || rebuilding || closing || preview || latency is null) return;
        changingMonitor = true;
        try
        {
            var found = (discovery?.Peers ?? []).ToList();
            var target = Destination();
            if (target is not null && !found.Any(p => p.Address == target.Value.Address.ToString() && p.EchoPort == target.Value.EchoPort))
                found.Add(new("manual", "Manual peer", target.Value.Address.ToString(), target.Value.Port, target.Value.EchoPort, true, false, 0, DateTime.UtcNow));
            await latency.UpdateAsync(found);
            string? key = target is null ? null : $"{target.Value.Address}:{target.Value.EchoPort}";
            if (force || key != monitoredKey)
            {
                monitoredKey = key; latencyChart.Clear();
                foreach (var sample in latency.History(key)) latencyChart.Add(sample.TimeUtc, sample.Milliseconds);
            }
            latencyChart.Title = key is null ? "Peer latency · select a device" : $"Latency · {target!.Value.Address} · 10 Hz";
            connection.Text = $"Monitoring {latency.Count} peer(s) · fixed 10 Hz each\n{(key is null ? "Select a peer to inspect its chart" : "Chart: " + target!.Value.Address + " · UDP app echo")}";
        }
        catch (Exception ex) { Log($"Latency monitor: {ex.Message}"); }
        finally { changingMonitor = false; }
    }
    private void RefreshPeers()
    {
        var found = discovery?.Peers ?? [];
        string signature = string.Join('|', found.Select(p => $"{p.Id}:{p.Address}:{p.EchoPort}:{p.Receiving}:{p.Busy}"));
        if (signature != peerSignature)
        {
            peerSignature = signature; string? selected = SelectedPeer?.Id; updatingPeers = true;
            peers.BeginUpdate(); peers.Items.Clear();
            foreach (var peer in found)
            {
                var item = new ListViewItem($"{peer.Name} / {peer.Address}") { Tag = peer, ToolTipText = $"{peer.Name}\n{peer.Address}:{peer.Port}\nLink {peer.LinkSpeed / 1e6:0} Mb/s\nUDP RTT · 10 Hz, loss over 60s" };
                item.SubItems.Add(peer.Busy ? "Active" : peer.Receiving ? "Ready" : "Paused");
                item.SubItems.Add("—"); item.SubItems.Add("—");
                peers.Items.Add(item); if (peer.Id == selected) item.Selected = true;
            }
            peers.EndUpdate(); updatingPeers = false;
            if (selected is null && found.Length > 0) peers.Items[0].Selected = true;
        }
        foreach (ListViewItem item in peers.Items)
        {
            var ping = latency?.Snapshot(PeerLatency.Key((Peer)item.Tag!)) ?? default;
            item.SubItems[2].Text = ping.Latest?.ToString("0.00") ?? "—";
            item.SubItems[3].Text = ping.Count > 0 ? ping.Loss.ToString("0.0") : "—";
        }
        _ = RefreshMonitorAsync();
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
        var ping = latency?.Snapshot(monitoredKey) ?? default;
        var time = DateTime.UtcNow;
        throughput.Add(time, tx, rx, confirmed);
        samples.Add(new(time, tx, rx, confirmed, ping.Latest, ping.Loss, cpuPercent, monitoredKey ?? ""));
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
            UpdateControls();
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
            var lines = new List<string> { "utc,sent_mbps,received_mbps,peer_confirmed_mbps,ping_ms,ping_loss_pct,cpu_pct,ping_peer_endpoint" };
            foreach (var s in samples) lines.Add(FormattableString.Invariant($"{s.TimeUtc:O},{s.SentMbps:F4},{s.ReceivedMbps:F4},{s.ConfirmedMbps:F4},{s.PingMs?.ToString("F4", CultureInfo.InvariantCulture)},{s.LossPercent:F2},{s.CpuPercent:F2},{s.PeerEndpoint}"));
            File.WriteAllLines(dialog.FileName, lines, new UTF8Encoding(true)); Log($"Exported {samples.Count} samples to {dialog.FileName}");
        }
        catch (Exception ex) { Log($"Export failed: {ex.Message}"); }
    }
    private void ShowHelp() => MessageBox.Show(this,
        "Run the same LanBench version on every device and select Ethernet. Enable LAN access if needed. Opening the app makes this PC AVAILABLE for tests.\n\nPUSH: this PC sends payload to the selected peer.\nPULL: the selected peer sends payload to this PC on your request.\nBoth are initiated here. The other device needs only an open, available LanBench. A paused peer refuses both. You cannot force a paused, closed or firewall-blocked device.\n\nStart push/pull sets the sender's aggregate bandwidth cap, stream count and duration. Continuous runs until stopped; targets can change live. For two-way load, start a Push on each device.\n\nSTOP / PAUSE stops traffic in both directions and refuses new tests. Choose Wait for peer, then Resume availability to accept tests again. Automatic retries may resume when a paused peer becomes available again; Stop cancels retries on the initiating PC.\n\nLATENCY: all discovered peers are measured with UDP app echo at fixed 100 ms intervals (10 Hz per peer), even when paused or idle. Selection only changes the chart and cards. Failed probes are gaps; loss, P95 and jitter cover 60s. Windows scheduling can add timing jitter. Graphs show 120s; CSV throughput retains up to one hour.\n\nTrusted LAN, memory-to-memory TCP payload only. No user files or remote commands. Portable EXE; no installer or external runtime.",
        $"LanBench {Defaults.Version} · Help", MessageBoxButtons.OK, MessageBoxIcon.Information);
    private void Log(string message)
    {
        if (message == lastEvent) return;
        lastEvent = message; status.Text = message;
        events.AppendText($"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
        if (events.Lines.Length > 1000) events.Lines = events.Lines.TakeLast(800).ToArray();
    }
    private void Ui(Action action)
    {
        if (closing || IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(() => { if (!closing && !IsDisposed) action(); }); } catch (InvalidOperationException) { }
    }
    private async Task DisposeNetworkAsync()
    {
        while (changingMonitor) await Task.Delay(10);
        if (latency is not null) { await latency.DisposeAsync(); latency = null; }
        monitoredKey = null;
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
        var item = new ListViewItem("workstation / 192.168.1.20") { Tag = peer }; item.SubItems.Add("Ready"); item.SubItems.Add("1.24"); item.SubItems.Add("0.0"); peers.Items.Add(item); item.Selected = true;
        foreach (var extra in new[] { ("studio / 192.168.1.21", "0.92"), ("laptop / 192.168.1.22", "1.56") })
        {
            var row = new ListViewItem(extra.Item1); row.SubItems.AddRange(["Ready", extra.Item2, "0.0"]); peers.Items.Add(row);
        }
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
        connection.Text = "Monitoring 3 peers · fixed 10 Hz each\nChart: 192.168.1.20 · UDP app echo";
        status.Text = "PREVIEW — simulated data for layout verification";
        events.Text = "[12:00:00.000] Available for peer tests\r\n[12:00:00.012] Discovery listening on Ethernet\r\n[12:00:01.101] Found workstation / 192.168.1.20\r\n[12:00:01.102] Latency: 10 Hz per peer / UDP app echo\r\n[12:00:02.010] PUSH: this PC -> peer / 192.168.1.20\r\n[12:00:02.011] 8 streams / continuous / target 800 Mb/s\r\n[12:00:02.029] Receiver accepted test\r\n[12:00:02.280] Receiver confirmation active";
        UpdateControls(); availability.Text = "AVAILABLE · peers can push to or pull from this PC"; availability.ForeColor = Theme.Violet;
        latencyChart.Title = "Latency · 192.168.1.20 · 10 Hz"; stop.Enabled = true;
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
        if (node is null || rebuilding || !node.Receiving) throw new Exception("UI did not initialize available network services");
        await using var peerNode = new TransferNode(CurrentAdapter!.Address, 0); peerNode.Start(); peerNode.SetReceiving(true);
        await peerNode.SendAsync(CurrentAdapter.Address, node.Port, 2, new() { Mbps = 8 }, TimeSpan.FromSeconds(1), default);
        await StopTestAsync();
        if (node.Receiving || node.Snapshot().ReceivedBytes < 100000) throw new Exception("Incoming push or pause failed");
        uncapped.Checked = false; rate.Value = 8;
        var peer = new Peer("smoke", "Local smoke test", CurrentAdapter.Address.ToString(), peerNode.Port, echo!.Port, true, false, CurrentAdapter.Speed, DateTime.UtcNow);
        async Task TestDirection(int index)
        {
            mode.SelectedIndex = index;
            updatingPeers = true; peers.Items.Clear();
            var item = new ListViewItem(peer.Name) { Tag = peer }; item.SubItems.AddRange(["Available", "—", "—"]); peers.Items.Add(item); item.Selected = true; updatingPeers = false;
            long before = index == 1 ? node.Snapshot().SentBytes : node.Snapshot().ReceivedBytes;
            var test = StartTestAsync(); await Task.Delay(1200); await StopTestAsync(); await test;
            long after = index == 1 ? node.Snapshot().SentBytes : node.Snapshot().ReceivedBytes;
            if (after - before < 100000 || sendStop is not null || node.Receiving) throw new Exception($"Direction {index} did not transfer and pause");
            for (int i = 0; i < 30 && (peerNode.Busy || peerNode.Sending); i++) await Task.Delay(50);
        }
        await TestDirection(1); await TestDirection(2);
        mode.SelectedIndex = 0; start.PerformClick();
        if (!node.Receiving) throw new Exception("Resume availability failed");
        await StopTestAsync();
        return new { passed = true, push = true, pull = true, pauseAndResume = true, receivedBytes = node.Snapshot().ReceivedBytes, sentBytes = node.Snapshot().SentBytes, plottedSamples = samples.Count, iconPresent = Icon is not null, note = "GUI controls and engine on the same host; no physical LAN throughput claim" };
    }
}
