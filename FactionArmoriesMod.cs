using Meitou.Modding;

namespace FactionArmories;

/// <summary>
/// Faction Armories: after every mod's data is loaded, gives each faction armour and weapons of its own from what the mod list holds but
/// no ordinary NPC uses, spreads the rest among people with no faction, and stocks shops with them. Nothing is saved: the same mod list
/// gives the same result at every start. See README.txt.
/// </summary>
public sealed class FactionArmoriesMod : IMod, IModDataPhase
{
    internal const string Id = "FactionArmories";
    static string _summary = "no plan made";
    static Plan? _plan;

    /// <summary>Nothing to do here: the work is done once all data is loaded (the late data pass).</summary>
    public void EditData(ModDataContext d) { }

    /// <summary>Runs after every mod's data and data-phase changes are merged, so armour other code mods add is seen too.</summary>
    public void EditLateData(ModDataContext d)
    {
        if (Meitou.Content.GameInstall.Locate() is not { } install)
        {
            _summary = "the Kenshi folder was not found: nothing handed out";
            _plan = null;
            d.LogError(_summary);
            return;
        }
        var plan = Planner.Make(d.Data, install.Root, Meitou.Data.LoadOrder.FindMods(install));
        foreach (var e in plan.Edits)
        {
            if (d.Data.Find(e.Record) is null) continue;
            var r = d.Edit(e.Record);
            r.References[e.List] = e.Refs;
        }
        _plan = plan;
        _summary = plan.Summary();
        d.Log(_summary);
    }

    public void Initialize(ModContext c)
    {
        string text = _plan is { } p ? Report.Text(p)
            : "Faction Armories is installed, but it could not read your Kenshi folder, so nothing was handed out. The game log says why.";
        string? file = _plan is { } f ? WriteList(c, f) : null;
        string left = _plan is { } l ? Report.LeftOutText(l, file) : text, mods = _plan is { } m ? Report.ByModText(m) : text;
        string key = _plan is { } q ? Report.Key(q, c.Manifest.Version?.ToString() ?? "") : "";
        try
        {
            SummaryWindow.Register(c, text, left, mods, key);
        }
        catch (Exception e)
        {
            c.LogError($"summary window not available: {e.GetBaseException().Message}");
        }
        c.Log($"ready {c.Manifest.Version}: {_summary}");
    }

    /// <summary>Writes the whole list as a text file in Meitou's own data folder; null when that fails (the window works without it).</summary>
    static string? WriteList(ModContext c, Plan plan)
    {
        try
        {
            string folder = Path.Combine(Meitou.Content.DataFolder.Root, Id), path = Path.Combine(folder, "gear-list.txt");
            string text = Report.FileText(plan, c.Manifest.Version?.ToString() ?? "");
            Directory.CreateDirectory(folder);
            if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text, new System.Text.UTF8Encoding(true));
            c.Log($"gear list: {path}");
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            c.LogError($"the gear list could not be written: {e.Message}");
            return null;
        }
    }
}
