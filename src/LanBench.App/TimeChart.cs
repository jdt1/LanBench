using System.Drawing.Drawing2D;
using System.ComponentModel;

namespace LanBench.App;

internal sealed class TimeChart : Control
{
    private readonly List<(DateTime Time, double? A, double? B, double? C)> points = [];
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string Title { get; set; } = "Throughput";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string Unit { get; set; } = "Mb/s";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string[] SeriesNames { get; set; } = ["Sent", "Received", "Confirmed at peer"];
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public double Target { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int HorizonSeconds { get; set; } = 120;
    public TimeChart()
    {
        DoubleBuffered = true; BackColor = Color.White; Dock = DockStyle.Fill;
        SetStyle(ControlStyles.ResizeRedraw, true);
        AccessibleName = "Live time series chart";
    }
    public void Add(DateTime time, double? a, double? b = null, double? c = null)
    {
        points.Add((time, a, b, c));
        points.RemoveAll(p => time - p.Time > TimeSpan.FromSeconds(HorizonSeconds + 5));
        if (points.Count > 10000) points.RemoveRange(0, points.Count - 10000);
        Invalidate();
    }
    public void Clear() { points.Clear(); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using var titleFont = Theme.Font(12, FontStyle.Bold);
        using var smallFont = Theme.Font(8.5f);
        using var ink = new SolidBrush(Theme.Ink); using var muted = new SolidBrush(Theme.Muted);
        g.DrawString(Title, titleFont, ink, 18, 14);
        Color[] colors = [Theme.Violet, Theme.Cyan, Theme.Muted];
        float legendX = 18;
        for (int i = 0; i < SeriesNames.Length; i++)
        {
            using var pen = new Pen(colors[i], 2);
            if (i == 2) pen.DashStyle = DashStyle.Dash;
            g.DrawLine(pen, legendX, 48, legendX + 18, 48);
            g.DrawString(SeriesNames[i], smallFont, muted, legendX + 24, 40);
            legendX += 34 + g.MeasureString(SeriesNames[i], smallFont).Width;
        }
        var plot = new RectangleF(65, 72, Width - 88, Height - 108);
        if (plot.Width < 20 || plot.Height < 20) return;
        double peak = Math.Max(Target, points.SelectMany(p => new[] { p.A ?? 0, p.B ?? 0, p.C ?? 0 }).DefaultIfEmpty().Max());
        double maximum = NiceMax(Math.Max(Unit == "ms" ? 2 : 10, peak * 1.15));
        using var grid = new Pen(Theme.Line);
        for (int i = 0; i <= 4; i++)
        {
            float y = plot.Bottom - plot.Height * i / 4;
            g.DrawLine(grid, plot.Left, y, plot.Right, y);
            string text = (maximum * i / 4).ToString(maximum < 10 ? "0.0" : "0");
            var size = g.MeasureString(text, smallFont);
            g.DrawString(text, smallFont, muted, plot.Left - size.Width - 8, y - 7);
            float x = plot.Left + plot.Width * i / 4;
            g.DrawString(i == 4 ? "now" : $"−{HorizonSeconds * (4 - i) / 4}s", smallFont, muted, x - 12, plot.Bottom + 9);
        }
        g.DrawString(Unit, smallFont, muted, Width - 65, 20);
        if (Target > 0)
        {
            using var targetPen = new Pen(Theme.Pink) { DashStyle = DashStyle.Dash };
            float y = plot.Bottom - (float)(Target / maximum) * plot.Height;
            g.DrawLine(targetPen, plot.Left, y, plot.Right, y);
            g.DrawString($"Target {Target:0.#} {Unit}", smallFont, muted, plot.Left + 5, y - 17);
        }
        DateTime now = DateTime.UtcNow;
        var clip = g.Save(); g.SetClip(plot);
        for (int series = 0; series < SeriesNames.Length; series++)
        {
            using var pen = new Pen(colors[series], series == 2 ? 1.5f : 2);
            if (series == 2) pen.DashStyle = DashStyle.Dash;
            PointF? previous = null;
            foreach (var point in points)
            {
                double? value = series == 0 ? point.A : series == 1 ? point.B : point.C;
                if (!value.HasValue) { previous = null; continue; }
                float x = plot.Right - (float)((now - point.Time).TotalSeconds / HorizonSeconds) * plot.Width;
                float y = plot.Bottom - (float)(value.Value / maximum) * plot.Height;
                var current = new PointF(x, y);
                if (previous.HasValue) g.DrawLine(pen, previous.Value, current);
                previous = current;
            }
        }
        g.Restore(clip);
        if (points.Count < 2) g.DrawString("Waiting for samples", smallFont, muted, plot.Left + 12, plot.Top + 15);
        g.DrawRectangle(grid, 0, 0, Width - 1, Height - 1);
    }
    private static double NiceMax(double value)
    {
        double scale = Math.Pow(10, Math.Floor(Math.Log10(value)));
        double normalized = value / scale;
        return (normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10) * scale;
    }
}
