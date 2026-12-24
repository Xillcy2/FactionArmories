using System.Numerics;
using FactionArmories;
using Meitou.Content;
using Meitou.Data.Ui;
using Meitou.Game.Ui;

/// <summary>The window laid out by the game's own code without starting it: each tab shows its own text and nothing else's; long text gets a scroll
/// bar and really moves, down to its last line; short text gets none; at several screen sizes and interface scales.</summary>
static class WindowCheck
{
    const string Screen = "mod:FactionArmories:summary";

    internal static void Run(Action<bool, string> check, bool dump)
    {
        string gui = Path.Combine(GameInstall.Locate()!.DataDirectory, "gui");
        var files = Directory.EnumerateFiles(gui, "*", SearchOption.AllDirectories).GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key!, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var resources = MyGuiResources.Load("kenshi_init.xml", n => files.GetValueOrDefault(Path.GetFileName(n)), "kenshi_fonts.xml");
        var layout = MyGuiReader.ParseLayout(SummaryWindow.Layout());
        string[] boxes = [SummaryWindow.Body, SummaryWindow.Left, SummaryWindow.Mods];
        foreach (var (w, h, user) in new[] { (1920, 1080, 1f), (1280, 720, 1f), (3840, 2160, 1f), (2560, 1080, 1.5f), (1280, 720, 2f) })
            for (int tab = 0; tab < boxes.Length; tab++)
                foreach (bool isLong in new[] { true, false })
                {
                    if (!isLong && w != 1920) continue;
                    float ui = h / 1080f * user;
                    var host = new MyGuiScreenHost(resources);
                    host.Register(Screen, layout);
                    host.Open(Screen);
                    host.SetTab(Screen, SummaryWindow.Tabs, tab);
                    string[] texts = boxes.Select(b => b + "\n" + string.Concat(Enumerable.Range(0, isLong ? 200 : 3).Select(i => $"#E0D6BDline {i}\n"))).ToArray();
                    float asked = 0;
                    UiBindings Bound(string _)
                    {
                        var b = new UiBindings { TemplateScale = ui };
                        b.TextHeight = c => { asked = c.Bounds.Width; return c.Caption.Split('\n').Length * 17 * ui; };
                        SummaryWindow.Fill(b, w, h, ui, texts[0], texts[1], texts[2]);
                        return b;
                    }
                    IReadOnlyList<UiControl> Frame() => host.Arrange(w, h, Bound).Single(f => f.Id == Screen).Controls;
                    string at = $"{w}x{h} x{user} tab {tab} {(isLong ? "long" : "short")}";
                    var before = Frame();
                    if (dump) foreach (var c in before.Where(c => c.Name.StartsWith(boxes[tab], StringComparison.Ordinal)))
                        Console.WriteLine($"  {c.Name} {c.Type} {c.Bounds} clip {c.Clip} skin '{c.Skin}' text {c.Caption.Length} scale {c.TextScale}");
                    var shown = before.Where(c => boxes.Any(x => c.Caption.StartsWith(x, StringComparison.Ordinal))).ToList();
                    if (shown.Count != 1 || shown[0].Name != boxes[tab]) { check(false, $"{at}: shows {string.Join(", ", shown.Select(c => c.Name))}"); continue; }
                    var text = shown[0];
                    var view = text.Clip ?? text.Bounds;
                    float need = texts[tab].Split('\n').Length * 17 * ui;
                    bool bar = before.Any(c => c.Name.StartsWith(boxes[tab] + SummaryWindow.View + "@VScroll", StringComparison.Ordinal) && c.Type == "ScrollBar");
                    for (int i = 0; i < 400; i++) { host.Wheel(new Vector2(view.X + view.Width / 2, view.Y + view.Height / 2), -2); if (i % 20 == 0) Frame(); }
                    var end = Frame().First(c => c.Name == boxes[tab]);
                    float moved = text.Bounds.Y - end.Bounds.Y, last = end.Bounds.Y + need;
                    check(asked > 0 && asked <= text.Bounds.Width + 0.5f && asked > text.Bounds.Width - 24 * ui, $"{at}: text measured at {asked:0} px, laid out at {text.Bounds.Width:0}");
                    check(isLong ? bar && moved > 100 && last <= view.Y + view.Height + 0.5f && last > view.Y + view.Height / 2 : !bar && moved == 0,
                        $"{at}: bar {bar}, wheel moved the text {moved:0} px, its last line ends {view.Y + view.Height - last:0} px above the bottom");
                }
    }
}
