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
        string key = _plan is { } q ? Report.Key(q, c.Manifest.Version?.ToString() ?? "") : "";
        try
        {
            SummaryWindow.Register(c, text, key);
        }
        catch (Exception e)
        {
            c.LogError($"summary window not available: {e.GetBaseException().Message}");
        }
        c.Log($"ready {c.Manifest.Version}: {_summary}");
    }
}
