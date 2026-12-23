using System.Globalization;
using System.Text;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;

namespace FactionArmories;

/// <summary>The mod's settings: a button that opens the summary, and whether it opens by itself.</summary>
public sealed class FactionArmoriesSettings
{
    [Setting("Summary", Button = "Show", Hint = "Shows what Faction Armories found in your mods and who it gave it to.")]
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
    const string Root = "FaRoot", Body = "FaText";
    const float Width = 720, Height = 600, InsideWidth = 714, InsideHeight = 556;

    static ModContext? s_context;
    static FactionArmoriesSettings? s_settings;
    static ModSetting? s_seen;
    static bool s_wanted, s_autoDone;
    static string s_text = "", s_key = "";

    internal static void Register(ModContext c, string text, string key)
    {
        s_context = c;
        s_text = text;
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

    static void Bind(UiWindowBind w)
    {
        var (width, height) = Size(w.ScreenSize.X, w.ScreenSize.Y, w.UiScale);
        w.Bindings.Positions[Root] = new UiRect(MathF.Floor((w.ScreenSize.X - width) / 2), MathF.Floor((w.ScreenSize.Y - height) / 2), width, height);
        w.Bindings.Text[Root] = "Faction Armories";
        w.Bindings.Text[Body] = s_text;
    }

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

    static string Layout()
    {
        static string F(float v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        var x = new StringBuilder();
        x.Append("<MyGUI type=\"Layout\" version=\"3.2.0\">\n");
        x.Append($"<Widget type=\"Window\" skin=\"Kenshi_WindowCX\" position=\"0 0 {F(Width)} {F(Height)}\" layer=\"Window\" name=\"{Root}\">\n");
        float left = 16, top = 10, w = InsideWidth - 32, h = InsideHeight - 20;
        x.Append($"<Widget type=\"EditBox\" skin=\"Kenshi_EditBoxStrechEmpty\" position_real=\"{F(left / InsideWidth)} {F(top / InsideHeight)} {F(w / InsideWidth)} {F(h / InsideHeight)}\" name=\"{Body}\">\n");
        foreach (string key in (string[])["MultiLine", "Static", "ReadOnly", "WordWrap", "VisibleVScroll"]) x.Append($"<Property key=\"{key}\" value=\"true\"/>\n");
        x.Append("<Property key=\"TextColour\" value=\"0.88 0.84 0.74\"/>\n");
        x.Append("<Property key=\"TextAlign\" value=\"Left Top\"/>\n");
        x.Append("</Widget>\n</Widget>\n</MyGUI>\n");
        return x.ToString();
    }

    sealed class Extension : IUiExtension
    {
        public string Id => FactionArmoriesMod.Id + ".summary";
        public void Register(UiRegistration registration) => registration.AddKeyInput(Key);
    }
}
