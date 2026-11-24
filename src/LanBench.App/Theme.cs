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
    private static readonly string Family = FontFamily.Families.Any(f => f.Name == "Panton") ? "Panton" : "Segoe UI";
    public static Font Font(float size = 10, FontStyle style = FontStyle.Regular) => new(Family, size, style);
    public static Label Label(string text, float size = 10, bool bold = false) => new() { Text = text, Font = Font(size, bold ? FontStyle.Bold : FontStyle.Regular), ForeColor = Ink, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
    public static Button Button(string text, bool primary = false) => new()
    {
        Text = text, FlatStyle = FlatStyle.Flat, BackColor = primary ? Violet : Color.White,
        ForeColor = primary ? Color.White : Ink, Font = Font(10, FontStyle.Bold),
        Height = 38, AutoSize = false, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 8, 0),
        FlatAppearance = { BorderColor = Line, BorderSize = primary ? 0 : 1 }
    };
}
