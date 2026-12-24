using Meitou.Data;
using Meitou.Data.Fcs;

namespace FactionArmories;

/// <summary>Why a piece was not handed out.</summary>
public enum Why { Vanilla, Belt, Slot, NotMelee, NoModel, NoTexture, Nobody, SameLook, Name, Free, Dear, Locked, OtherWorld }

/// <summary>What became of a piece: people already had it, this mod handed it out, or it was left out.</summary>
public enum Fate { InUse, HandedOut, LeftOut }

/// <summary>One piece of gear. <see cref="Where"/>: other ways it turns up in the game ("sold in shops", ...), whatever its fate.</summary>
public sealed record AuditItem(string Id, string Name, string Mod, bool Weapon, Fate Fate, Why? Why, IReadOnlyList<string> Where);

/// <summary>One mod that adds gear. <see cref="AlsoAdds"/>: what else it brings (most first); <see cref="Changes"/>: how many records of others it edits;
/// <see cref="NeededBy"/>: enabled mods that list it as required.</summary>
public sealed record AuditMod(string Name, IReadOnlyList<AuditItem> Items, IReadOnlyList<string> AlsoAdds, int Changes, IReadOnlyList<string> NeededBy)
{
    public int Count(Fate f) => Items.Count(i => i.Fate == f);
    /// <summary>Nobody wears or carries any of it and nothing was handed out.</summary>
    public bool Unworn => Items.All(i => i.Fate == Fate.LeftOut);
    /// <summary>No piece of it turns up anywhere in the game that this mod can see.</summary>
    public bool Unseen => Items.All(i => i.Fate == Fate.LeftOut && i.Where.Count == 0);
}

/// <summary><see cref="NameOnly"/>: leftovers of mods the player does not have enabled (another mod mentions them, but nothing in the game
/// uses them): counted, never listed as left out.</summary>
public sealed record Audit(IReadOnlyList<AuditItem> Items, IReadOnlyList<AuditMod> Mods, IReadOnlyList<AuditItem> NameOnly);

public static partial class Planner
{
    /// <summary>Record types that only serve gear: having them does not make a mod more than a gear mod.</summary>
    static readonly HashSet<FcsRecordType> GearTypes =
        [FcsRecordType.Armour, FcsRecordType.Weapon, FcsRecordType.MaterialSpecsClothing, FcsRecordType.ColorData, FcsRecordType.VendorList, FcsRecordType.Research,
         FcsRecordType.BuildingFunctionality, FcsRecordType.WeaponManufacturer, FcsRecordType.MaterialSpecsWeapon];

    static string Kind(FcsRecordType t) => t switch
    {
        FcsRecordType.Race => "races",
        FcsRecordType.Character or FcsRecordType.Stats => "people",
        FcsRecordType.AnimalCharacter => "animals",
        FcsRecordType.SquadTemplate => "squads",
        FcsRecordType.Town => "towns",
        FcsRecordType.Faction or FcsRecordType.FactionCampaign => "factions",
        FcsRecordType.Building or FcsRecordType.BuildingPart => "buildings",
        FcsRecordType.Dialogue or FcsRecordType.DialogueLine or FcsRecordType.DialoguePackage or FcsRecordType.DialogAction => "dialogue",
        FcsRecordType.NewGameStartoff => "game starts",
        FcsRecordType.Item => "items",
        FcsRecordType.Container => "backpacks",
        FcsRecordType.LimbReplacement => "robot limbs",
        _ => "other data",
    };

    const string Creatures = "used by creatures";

    static Audit MakeAudit(Ctx x, Plan plan)
    {
        var loaded = x.Db.Files.Select(f => Path.GetFileName(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var placed = plan.Rows.Select(r => r.ItemId).ToHashSet();
        var gear = x.A.Keys.Concat(x.W.Keys).ToHashSet(StringComparer.Ordinal);

        // Who wears or carries it, and where else it turns up.
        var had = new HashSet<string>(StringComparer.Ordinal);
        var where = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var usedLists = new HashSet<string>(StringComparer.Ordinal);
        void Turns(string id, string place) => (where.TryGetValue(id, out var set) ? set : where[id] = new SortedSet<string>(StringComparer.Ordinal)).Add(place);
        // One pass over all the data (a few hundred thousand records on a big list); trader and loot lists wait until it is known who uses them.
        foreach (var r in x.Db.Records.Values)
        {
            if (r.Type == FcsRecordType.VendorList)
            {
                foreach (var l in r.ReferenceLists) foreach (var t in Refs(r, l)) if (x.V.ContainsKey(t)) usedLists.Add(t);
                continue;
            }
            string place;
            switch (r.Type)
            {
                case FcsRecordType.Armour or FcsRecordType.Weapon or FcsRecordType.MaterialSpecsClothing or FcsRecordType.LocationalDamage: continue;
                case FcsRecordType.Character:
                    if (x.Owners.ContainsKey(r.StringId) || r.GetBool("unique"))
                    {
                        foreach (var l in new[] { "clothing", "inventory", "weapons" }) foreach (var t in Refs(r, l)) had.Add(t);
                        foreach (var l in r.ReferenceLists) foreach (var t in Refs(r, l)) if (x.V.ContainsKey(t)) usedLists.Add(t);
                        continue;
                    }
                    place = x.Protected.Contains(r.StringId) ? "given by a game start" : "";   // else nobody places this character
                    break;
                case FcsRecordType.Race or FcsRecordType.AnimalCharacter: place = Creatures; break;
                case FcsRecordType.Research or FcsRecordType.BuildingFunctionality: place = "can be crafted"; break;
                case FcsRecordType.NewGameStartoff: place = "given by a game start"; break;
                default: place = Kind(r.Type) is "other data" ? "used elsewhere" : "used by " + Kind(r.Type); break;
            }
            foreach (var l in r.ReferenceLists)
            {
                bool counts = place.Length > 0 && (r.Type != FcsRecordType.Race || l.Contains("weapon", StringComparison.Ordinal));   // (a race's other lists name armour it cannot wear)
                foreach (var e in r.GetReferences(l))
                    if (counts && gear.Contains(e.TargetStringId)) Turns(e.TargetStringId, place);
                    else if (x.V.ContainsKey(e.TargetStringId)) usedLists.Add(e.TargetStringId);
            }
        }
        foreach (var v in x.V.Values)
        {
            if (!x.Vendors.ContainsKey(v.StringId) && !usedLists.Contains(v.StringId)) continue;
            string place = x.Vendors.ContainsKey(v.StringId) ? "sold in shops" : "found as loot";
            foreach (var l in v.ReferenceLists) foreach (var t in Refs(v, l)) if (gear.Contains(t)) Turns(t, place);
        }

        var items = new List<AuditItem>();
        var nameOnly = new List<AuditItem>();
        foreach (var a in x.A.Values.Concat(x.W.Values).OrderBy(a => a.StringId, StringComparer.Ordinal))
        {
            if (IsCore(a)) continue;
            bool weapon = a.Type == FcsRecordType.Weapon;
            string origin = Suffix(a.StringId);
            // The mod that made it; a pack that merged other mods owns what those mods (not enabled themselves) made.
            string mod = origin.Length > 0 && loaded.Contains(origin) ? origin : By(a);
            var places = where.TryGetValue(a.StringId, out var w) ? w.ToList() : [];
            var fate = placed.Contains(a.StringId) ? Fate.HandedOut : had.Contains(a.StringId) ? Fate.InUse : Fate.LeftOut;
            Why? why = fate != Fate.LeftOut ? null
                : plan.Unplaced.TryGetValue(a.StringId, out var u) ? u
                : (weapon ? WhyNotWeapon(x, a) : WhyNotArmour(x, a)) ?? Why.Nobody;
            // Fists, bites and turret shots are weapon records too, but nobody's gear.
            if (why == Why.NotMelee && (places.Contains(Creatures) || new[] { "mesh", "bare sword", "sheath" }.All(k => a.GetPath(k).Length == 0))) continue;
            var item = new AuditItem(a.StringId, a.BaseName.Trim(), Path.GetFileNameWithoutExtension(mod), weapon, fate, why, places);
            if (fate == Fate.LeftOut && places.Count == 0 && origin.Length > 0 && !loaded.Contains(origin)) nameOnly.Add(item);
            else items.Add(item);
        }

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        string Mod(string file) => names.TryGetValue(file, out var n) ? n : names[file] = Path.GetFileNameWithoutExtension(file);
        var mods = items.GroupBy(i => i.Mod, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var adds = mods.Keys.ToDictionary(m => m, _ => new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
        var changes = mods.Keys.ToDictionary(m => m, _ => 0, StringComparer.OrdinalIgnoreCase);
        foreach (var r in x.Db.Records.Values)
        {
            if (GearTypes.Contains(r.Type)) continue;
            string by = Mod(r.DefinedBy);
            if (adds.TryGetValue(by, out var d)) d[Kind(r.Type)] = d.GetValueOrDefault(Kind(r.Type)) + 1;
            if (r.ModifiedBy.Count == 0) continue;
            foreach (var m in r.ModifiedBy.Select(Mod).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!m.Equals(by, StringComparison.OrdinalIgnoreCase) && changes.ContainsKey(m)) changes[m]++;
        }
        var needed = mods.Keys.ToDictionary(m => m, _ => new SortedSet<string>(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        foreach (var (name, file) in x.ModFiles.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            if (!loaded.Contains(Path.GetFileName(file)) || Meitou.Content.ModHeader.TryRead(file) is not { } header) continue;
            foreach (var d in header.Dependencies)
                if (needed.TryGetValue(Path.GetFileNameWithoutExtension(d.Trim()), out var set) && !d.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)) set.Add(name);
        }
        return new Audit(items,
            [.. mods.OrderBy(m => m.Key, StringComparer.OrdinalIgnoreCase).Select(m => new AuditMod(m.Key, m.Value,
                [.. adds[m.Key].OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key)], changes[m.Key], [.. needed[m.Key]]))],
            nameOnly);
    }
}
