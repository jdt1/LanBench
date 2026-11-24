namespace LanBench.App;

internal static class Licenses
{
    public static IEnumerable<(string Name, string Text)> Read()
    {
        var assembly = typeof(Licenses).Assembly;
        const string prefix = "LanBench.Licenses.";
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix)).Order())
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            yield return (name[prefix.Length..], reader.ReadToEnd());
        }
    }
    public static void Export(string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (var (name, text) in Read()) File.WriteAllText(Path.Combine(directory, name), text);
    }
    public static void Show(IWin32Window owner)
    {
        using var dialog = new Form { Text = "LanBench · third-party licenses", Size = new Size(900, 650), StartPosition = FormStartPosition.CenterParent, Font = Theme.Font(), MinimizeBox = false };
        var tabs = new TabControl { Dock = DockStyle.Fill };
        foreach (var (name, text) in Read())
        {
            var tab = new TabPage(name.Replace(".txt", ""));
            tab.Controls.Add(new TextBox { Text = text, Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9) });
            tabs.TabPages.Add(tab);
        }
        dialog.Controls.Add(tabs); dialog.ShowDialog(owner);
    }
}
