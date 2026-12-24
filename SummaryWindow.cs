using System.Globalization;
using System.Text;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;

namespace FactionArmories;

/// <summary>The mod's settings: a button that opens the summary, and whether it opens by itself.</summary>
public sealed class FactionArmoriesSettings
{
    [Setting("Summary", Button = "Show", Hint = "Shows what Faction Armories found in your mods, who it gave it to, what it left out and why, and how much of each mod's gear is used.")]
    public Action ShowSummary { get; }

    [Setting("Open the summary by itself", Hint = "Opens the summary once when you first play with the mod, and again when your mods' armour or weapons change.")]
    public bool AutoShow { get; set; } = true;

    /// <summary>Which summary the player has seen (kept, never shown on the page).</summary>
    [Setting("Summary seen", VisibleWhen = nameof(Never))]
    public string Seen { get; set; } = "";

    public bool Never => false;

    public FactionArmoriesSettings(Action show) => ShowSummary = show;
}

/// <summary>
/// The summary window: opens by itself the first time a world is shown after the handed-out gear changed (once), or from the settings button.
/// Host thread only.
/// </summary>
internal static class SummaryWindow
{
    internal const string WindowId = "summary";
    const string Screen = "mod:" + FactionArmoriesMod.Id + ":" + WindowId;
    internal const string Root = "FaRoot", Body = "FaText", Left = "FaLeft", Mods = "FaMods", Tabs = "FaTabs";
    const float Width = 720, Height = 600, InsideWidth = 714, InsideHeight = 556;

    static ModContext? s_context;
    static FactionArmoriesSettings? s_settings;
    static ModSetting? s_seen;
    static bool s_wanted, s_autoDone;
    static string s_text = "", s_left = "", s_mods = "", s_key = "";

    internal static void Register(ModContext c, string text, string left, string mods, string key)
    {
        s_context = c;
        s_text = text;
        s_left = left;
        s_mods = mods;
        s_key = key;
        s_settings = new FactionArmoriesSettings(() => s_wanted = true);
        var group = c.AddSettings(s_settings);
        s_seen = group.Settings.FirstOrDefault(s => s.Key == nameof(FactionArmoriesSettings.Seen));
        c.AddWindow(WindowId, MyGuiReader.ParseLayout(Layout()), Bind);
        c.AddFrame(Frame);
        c.AddUi(new Extension());
    }

    static void Frame(ModFrame f)
    {
        if (s_context is not { } c || s_settings is not { } settings) return;
        if (f.TitleOpen || f.ModalOpen || f.DialogueOpen || f.BuildModeActive) return;
        if (!s_autoDone)
        {
            s_autoDone = true;
            if (settings.AutoShow && settings.Seen != s_key && s_key.Length != 0) s_wanted = true;
        }
        if (!s_wanted) return;
        s_wanted = false;
        if (!c.Interface.IsWindowOpen(WindowId)) c.Interface.OpenWindow(WindowId);
        if (settings.Seen != s_key && s_seen is not null) s_seen.Set(s_key);
    }

    static void Bind(UiWindowBind w) => Fill(w.Bindings, w.ScreenSize.X, w.ScreenSize.Y, w.UiScale, s_text, s_left, s_mods);

    static readonly Dictionary<string, (string Text, float Width, float Scale, float Height)> s_heights = [];

    /// <summary>Each page is one text inside a ScrollView, which the game scrolls by moving the text. (An EditBox with its own bar does not scroll in
    /// the Meitou theme: 0.47.0's MeitouControlPainter never reads the box's TextScroll, only the classic theme's painter does.)</summary>
    internal static void Fill(UiBindings b, float screenWidth, float screenHeight, float scale, string text, string left, string mods)
    {
        var (width, height) = Size(screenWidth, screenHeight, scale);
        b.Positions[Root] = new UiRect(MathF.Floor((screenWidth - width) / 2), MathF.Floor((screenHeight - height) / 2), width, height);
        b.Text[Root] = "Faction Armories";
        Page(Body, text);
        Page(Left, left);
        Page(Mods, mods);

        void Page(string name, string page)
        {
            b.Text[name] = page;
            float wide = TextWidth(width, scale);
            // Measured once per text, width and scale: this runs every frame.
            if (!s_heights.TryGetValue(name, out var known) || !ReferenceEquals(known.Text, page) || known.Width != wide || known.Scale != scale)
            {
                float tall = b.TextHeight?.Invoke(new UiControl(name, "TextBox", new UiRect(0, 0, wide, 100), page, "", TextSkin, true, TextLook, default)) ?? 0;
                s_heights[name] = known = (page, wide, scale, tall);
            }
            b.Canvas[name + View] = (0, MathF.Ceiling(known.Height + 12 * scale));   // (0 wide: as wide as the view)
        }
    }

    internal const string View = "View";
    const string TextSkin = "Kenshi_TextBoxEmptySkin";
    static readonly Dictionary<string, string> TextLook = new(StringComparer.Ordinal)
        { ["FontName"] = "Kenshi_StandardFont_Medium", ["TextAlign"] = "Left Top", ["TextColour"] = "0.88 0.84 0.74", ["WordWrap"] = "true", ["MultiLine"] = "true" };

    /// <summary>The width a page's text has beside its scroll bar (the window check compares it with the game's own layout).</summary>
    internal static float TextWidth(float window, float scale) => window * TextPart - TextLess * scale;
    const float TextPart = 0.9514f, TextLess = 22;

    /// <summary>Esc closes the summary when it is the front window.</summary>
    static bool Key(UiKeyInput key)
    {
        if (!key.Cancel || s_context is not { } c || !c.Interface.IsWindowOpen(WindowId)) return false;
        if (key.OpenScreens.Count == 0 || key.OpenScreens[^1] != Screen) return false;
        c.Interface.CloseWindow(WindowId);
        return true;
    }

    static (float Width, float Height) Size(float screenWidth, float screenHeight, float scale)
    {
        scale = MathF.Max(0.1f, scale);
        float side = (Width - InsideWidth) * scale, bar = (Height - InsideHeight) * scale;
        float fit = MathF.Min(1, MathF.Min((screenWidth - 24 - side) / (InsideWidth * scale), (screenHeight - 24 - bar) / (InsideHeight * scale)));
        return (MathF.Floor(InsideWidth * scale * fit + side), MathF.Floor(InsideHeight * scale * fit + bar));
    }

    internal static string Layout()
    {
        static string F(float v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        var x = new StringBuilder();
        x.Append("<MyGUI type=\"Layout\" version=\"3.2.0\">\n");
        x.Append($"<Widget type=\"Window\" skin=\"Kenshi_WindowCX\" position=\"0 0 {F(Width)} {F(Height)}\" layer=\"Window\" name=\"{Root}\">\n");
        // The game switches the pages itself; every page is one text that scrolls.
        x.Append($"<Widget type=\"TabControl\" skin=\"Kenshi_TabControl\" position_real=\"0 0.012 1 0.982\" name=\"{Tabs}\">\n");
        foreach (var (caption, body) in new[] { ("Summary", Body), ("Left out", Left), ("By mod", Mods) })
        {
            x.Append("<Widget type=\"TabItem\" skin=\"\" position_real=\"0.01 0.08 0.98 0.91\">\n");
            x.Append($"<Property key=\"Caption\" value=\"{caption}\"/>\n");
            x.Append($"<Widget type=\"ScrollView\" skin=\"Kenshi_ScrollViewEmpty\" position_real=\"0.015 0.012 0.98 0.976\" name=\"{body}{View}\">\n");
            x.Append("<Property key=\"CanvasAlign\" value=\"Left Top\"/>\n<Property key=\"VisibleHScroll\" value=\"false\"/>\n");
            x.Append($"<Widget type=\"TextBox\" skin=\"{TextSkin}\" position_real=\"0 0 1 1\" align=\"Stretch\" name=\"{body}\">\n");
            foreach (var (key, value) in TextLook) x.Append($"<Property key=\"{key}\" value=\"{value}\"/>\n");
            x.Append("</Widget>\n");
            x.Append("</Widget>\n</Widget>\n");
        }
        x.Append("</Widget>\n</Widget>\n</MyGUI>\n");
        return x.ToString();
    }

    sealed class Extension : IUiExtension
    {
        public string Id => FactionArmoriesMod.Id + ".summary";
        public void Register(UiRegistration registration) => registration.AddKeyInput(Key);
    }
}
