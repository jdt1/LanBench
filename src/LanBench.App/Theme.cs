namespace LanBench.App;

internal static class Theme
{
    public static readonly Color Ink = ColorTranslator.FromHtml("#1b1a1d");
    public static readonly Color Muted = ColorTranslator.FromHtml("#5c6068");
    public static readonly Color Mist = ColorTranslator.FromHtml("#f1f4f8");
    public static readonly Color Line = ColorTranslator.FromHtml("#dfe5ed");
    public static readonly Color Violet = ColorTranslator.FromHtml("#5b4a9e");
    public static readonly Color Cyan = ColorTranslator.FromHtml("#62cdf0");
    public static readonly Color Pink = ColorTranslator.FromHtml("#f07db0");
    private static readonly HashSet<string> Families = FontFamily.Families.Select(f => f.Name).ToHashSet();
    public static Font Font(float size = 10, FontStyle style = FontStyle.Regular)
    {
        string preferred = style == FontStyle.Bold ? "Panton SemiBold" : "Panton Light";
        return Families.Contains(preferred) ? new(preferred, size) : new(Families.Contains("Panton") ? "Panton" : "Segoe UI", size, style);
    }
    public static Font Heading(float size) => Families.Contains("Panton Narrow ExtraBold") ? new("Panton Narrow ExtraBold", size) : Font(size, FontStyle.Bold);
    public static Label Label(string text, float size = 10, bool bold = false) => new() { Text = text, Font = Font(size, bold ? FontStyle.Bold : FontStyle.Regular), ForeColor = Ink, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
    public static Button Button(string text, bool primary = false) => new BrandButton(primary)
    {
        Text = text, FlatStyle = FlatStyle.Flat, BackColor = primary ? Ink : Color.White,
        ForeColor = primary ? Color.White : Ink, Font = Font(10, FontStyle.Bold),
        Height = 38, AutoSize = false, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 8, 0),
        FlatAppearance = { BorderColor = Line, BorderSize = primary ? 0 : 1, MouseOverBackColor = primary ? Violet : Mist }
    };
}

internal sealed class BrandButton(bool primary) : Button
{
    private bool hover;
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Mist);
        float diameter = 8f * DeviceDpi / 96;
        var box = new RectangleF(.5f, .5f, Width - 1, Height - 1);
        using var shape = new System.Drawing.Drawing2D.GraphicsPath();
        shape.AddArc(box.Left, box.Top, diameter, diameter, 180, 90);
        shape.AddArc(box.Right - diameter, box.Top, diameter, diameter, 270, 90);
        shape.AddArc(box.Right - diameter, box.Bottom - diameter, diameter, diameter, 0, 90);
        shape.AddArc(box.Left, box.Bottom - diameter, diameter, diameter, 90, 90); shape.CloseFigure();
        using var fill = new SolidBrush(!Enabled ? Theme.Mist : primary ? hover ? Theme.Violet : Theme.Ink : hover ? Theme.Mist : Color.White);
        using var border = new Pen(primary && Enabled ? hover ? Theme.Violet : Theme.Ink : Theme.Line);
        g.FillPath(fill, shape); g.DrawPath(border, shape);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, !Enabled ? Theme.Muted : primary ? Color.White : Theme.Ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -5, -5), primary ? Color.White : Theme.Ink, primary ? Theme.Ink : Color.White);
    }
}

internal sealed class SpectrumLine : Control
{
    public SpectrumLine() { SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;
        using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle, Theme.Cyan, Theme.Pink, 0f);
        brush.InterpolationColors = new System.Drawing.Drawing2D.ColorBlend { Colors = [Theme.Cyan, ColorTranslator.FromHtml("#7e6cc4"), Theme.Pink], Positions = [0f, .52f, 1f] };
        e.Graphics.FillRectangle(brush, ClientRectangle);
    }
}
