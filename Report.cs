using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FactionArmories;

/// <summary>
/// The summary window's three tabs and the text file, built once from the plan at load: what went where, what was left out and why, and
/// how much of each mod's gear is used. Pure (no game types), so the offline check can print it.
/// </summary>
public static class Report
{
    const string Light = "#E0D6BD", Quiet = "#AA9E85", Gold = "#E8BD66";

    /// <summary>A key that changes when the handed-out gear changes (or the mod's version does): the window shows again only then.</summary>
    public static string Key(Plan plan, string version)
    {
        var items = plan.Rows.Where(r => r.Role != "shop").Select(r => r.ItemId + ">" + r.FactionId).Distinct().Order(StringComparer.Ordinal);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", items)));
        return version + ":" + Convert.ToHexString(hash, 0, 8);
    }

    /// <summary>The window's text (MyGUI colour codes; '#' in names doubled).</summary>
    public static string Text(Plan plan)
    {
        var x = new StringBuilder();
        void Line(string colour, string text) => x.Append(colour).Append(text).Append('\n');
        string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
        string Count(int n, string one, string many) => N(n) + " " + (n == 1 ? one : many);
        string Both(int armour, int weapons) => string.Join(" and ",
            new[] { armour > 0 ? Count(armour, "armour piece", "armour pieces") : "", weapons > 0 ? Count(weapons, "weapon", "weapons") : "" }.Where(s => s.Length > 0));

        Line(Gold, "Faction Armories is installed and working.");
        x.Append('\n');
        if (plan.ArmourPool == 0 && plan.WeaponPool == 0)
        {
            Line(Light, "It found nothing in your mods to hand out, so nothing was changed.");
            Line(Light, plan.Audit.Items.Count > 0 ? "The other two tabs show why: what was left out, and which mods' gear people already use."
                : "Add mods with new armour or weapons and this window will show who they were given to.");
            return x.ToString();
        }

        int wanderArmour = Distinct(plan, "variety", "armour"), wanderWeapons = Distinct(plan, "variety", "weapon");
        int shops = plan.Rows.Where(r => r.Role == "shop").Select(r => r.HolderId).Distinct().Count();
        Line(Light, $"Your mods add {Both(plan.ArmourPool, plan.WeaponPool)} that no ordinary NPC wore or carried. They are now handed out:");
        if (plan.FactionsWithArmour > 0) Line(Light, $"  - {Count(plan.FactionsWithArmour, "faction", "factions")} got armour of their own (matching sets where your mods have them)");
        if (plan.FactionsWithWeapon > 0) Line(Light, $"  - {Count(plan.FactionsWithWeapon, "faction", "factions")} got a weapon of their own");
        if (wanderArmour + wanderWeapons > 0)
            Line(Light, $"  - wanderers and people with no faction got {Both(wanderArmour, wanderWeapons)} to roll");
        if (shops > 0) Line(Light, $"  - {Count(shops, "trader", "traders")} now stock{(shops == 1 ? "s" : "")} the new gear");
        int armourLeft = plan.ArmourPool - plan.ArmourPlaced, weaponsLeft = plan.WeaponPool - plan.WeaponsPlaced;
        if (armourLeft + weaponsLeft > 0)
            Line(Quiet, $"  ({Both(armourLeft, weaponsLeft)} suited nobody. The Left out tab lists all gear that was not handed out, and why.)");
        x.Append('\n');
        Line(Light, "People who spawn from now on can wear and carry them. People already out in the world keep what they have.");
        x.Append('\n');

        Line(Gold, "Who got what");
        var byFaction = plan.Rows.Where(r => r.Role == "signature")
            .GroupBy(r => r.Faction, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var g in byFaction)
        {
            var armour = g.Where(r => r.Kind == "armour").Select(r => r.Item).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
            var weapons = g.Where(r => r.Kind == "weapon").Select(r => r.Item).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
            x.Append(Light).Append(Plain(g.Key)).Append(": ").Append(Quiet).Append(Plain(string.Join(", ", armour.Concat(weapons)))).Append('\n');
        }

        var wander = plan.Rows.Where(r => r.Role == "variety").Select(r => r.Item).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (wander.Count > 0)
            x.Append(Light).Append("Wanderers and people with no faction: ").Append(Quiet).Append(Plain(string.Join(", ", wander))).Append('\n');
        x.Append('\n');
        Line(Quiet, "This window shows once, and again when your mod list's gear changes. Esc > Settings > Mods > Faction Armories shows it again.");
        return x.ToString();
    }

    /// <summary>The reasons in the order they are shown, with a heading and a sentence for the player.</summary>
    static readonly (Why Why, string Title, string Text)[] Reasons =
    [
        (Why.Nobody, "Suited nobody", "Nobody wears this kind of gear at this price, or the race that could wear it has no people."),
        (Why.SameLook, "Same look as a piece already handed out", "It has the same model and colours as another piece that was handed out."),
        (Why.NoModel, "Model missing", "Its 3D model file is not there, so it could be invisible. The mod may be incomplete or need another mod."),
        (Why.NoTexture, "Texture missing", "It has no texture, or the texture file is not there."),
        (Why.Dear, "Too valuable", "It costs more than 5,000, too much for ordinary people."),
        (Why.Free, "No price", "It costs nothing, which usually means it is unfinished or special."),
        (Why.Name, "Special by its name", "Its name marks it as a test, quest, slave, unique, trophy or similar item."),
        (Why.Locked, "Locked", "It cannot be taken off, so nobody is given it."),
        (Why.Slot, "Worn in another place", "This mod hands out headgear, body armour, shirts, leg wear and footwear in the usual armour classes only."),
        (Why.NotMelee, "Not a melee weapon", "This mod hands out swords, blunt weapons and polearms only."),
        (Why.OtherWorld, "RPG Classes and Fallout 4 gear", "Left alone on purpose: those mods have their own rules for it."),
        (Why.Belt, "Belt items", "This mod does not hand out anything worn on the belt."),
    ];

    static IEnumerable<AuditItem> LeftOut(Plan plan) => plan.Audit.Items.Where(i => i.Fate == Fate.LeftOut);
    static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
    static string Pieces(int n) => N(n) + (n == 1 ? " piece" : " pieces");
    static string Some(IReadOnlyList<string> all, int most) =>
        string.Join(", ", all.Take(most)) + (all.Count > most ? $" and {N(all.Count - most)} more" : "");

    /// <summary>The Left out tab: by reason, then by mod. Long lists are cut short; the text file has them whole.</summary>
    public static string LeftOutText(Plan plan, string? file)
    {
        const int MostNames = 6;
        var x = new StringBuilder();
        var left = LeftOut(plan).ToList();
        if (left.Count == 0) return Light + "Nothing was left out: all the armour and weapons your mods add are in use or were handed out.\n";
        x.Append(Light).Append($"{Pieces(left.Count)} of your mods' gear {(left.Count == 1 ? "was" : "were")} not handed out.");
        int met = left.Count(i => i.Where.Count > 0);
        if (met > 0) x.Append($" {N(met)} of them can still be bought, crafted or met in other ways, so left out does not mean useless.");
        x.Append('\n');
        if (file is not null) x.Append(Quiet).Append("The whole list: ").Append(Plain(file)).Append('\n');
        foreach (var (why, title, text) in Reasons)
        {
            var group = left.Where(i => i.Why == why).ToList();
            if (group.Count == 0) continue;
            x.Append('\n').Append(Gold).Append($"{title} ({N(group.Count)})\n").Append(Light).Append(text).Append('\n');
            foreach (var m in group.GroupBy(i => i.Mod, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                x.Append(Light).Append(Plain(m.Key)).Append(": ").Append(Quiet).Append(Plain(Some(Names(m), MostNames))).Append('\n');
        }
        return x.ToString();
    }

    static List<string> Names(IEnumerable<AuditItem> items) =>
        items.Select(i => i.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>"3 can be crafted, 2 sold in shops, 1 nowhere": how the left-out pieces of a mod can still be met.</summary>
    static string Ways(IReadOnlyList<AuditItem> left)
    {
        var ways = left.SelectMany(i => i.Where).GroupBy(w => w).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => N(g.Count()) + " " + g.Key).ToList();
        int nowhere = left.Count(i => i.Where.Count == 0);
        if (nowhere > 0) ways.Add(N(nowhere) + " not found anywhere in the game");
        return string.Join(", ", ways);
    }

    static string Else(AuditMod m, int most)
    {
        var parts = new List<string>();
        if (m.AlsoAdds.Count > 0) parts.Add("Also adds " + Some(m.AlsoAdds, 4) + ".");
        if (m.Changes > 0) parts.Add($"Also changes {N(m.Changes)} other {(m.Changes == 1 ? "thing" : "things")} in the game.");
        if (m.NeededBy.Count > 0) parts.Add("Needed by " + Some(m.NeededBy, most) + ".");
        return string.Join(" ", parts);
    }

    static string Counts(AuditMod m)
    {
        var parts = new List<string>();
        if (m.Count(Fate.InUse) is > 0 and var u) parts.Add(N(u) + " already in use");
        if (m.Count(Fate.HandedOut) is > 0 and var h) parts.Add(N(h) + " handed out");
        if (m.Count(Fate.LeftOut) is > 0 and var l) parts.Add(N(l) + " left out");
        return string.Join(", ", parts);
    }

    const string Warning = "Unused gear alone is not a reason to remove a mod: saves and other mods can still depend on it.";

    static (List<AuditMod> None, List<AuditMod> Some, List<AuditMod> All) Split(Plan plan)
    {
        var mods = plan.Audit.Mods;
        return (mods.Where(m => m.Unworn).OrderByDescending(m => m.AlsoAdds.Count == 0 && m.Changes == 0 && m.NeededBy.Count == 0).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            mods.Where(m => !m.Unworn && m.Items.Any(i => i.Fate != Fate.InUse)).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            mods.Where(m => m.Items.All(i => i.Fate == Fate.InUse)).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>The By mod tab: the mods whose gear nobody uses first, with what else each one brings.</summary>
    public static string ByModText(Plan plan)
    {
        var x = new StringBuilder();
        if (plan.Audit.Mods.Count == 0) return Light + "None of your mods add armour or weapons.\n";
        var (none, some, all) = Split(plan);
        x.Append(Light).Append($"{N(plan.Audit.Mods.Count)} of your mods {(plan.Audit.Mods.Count == 1 ? "adds" : "add")} armour or weapons. {Warning}\n");
        if (none.Count > 0)
        {
            x.Append('\n').Append(Gold).Append($"No NPC uses their gear ({N(none.Count)})\n");
            foreach (var m in none)
            {
                x.Append(Light).Append(Plain(m.Name)).Append(": ").Append(Quiet).Append($"{Pieces(m.Items.Count)} ({Ways(m.Items)}).");
                if (Else(m, 3) is { Length: > 0 } more) x.Append(' ').Append(Plain(more));
                x.Append('\n');
            }
        }
        if (some.Count > 0)
        {
            x.Append('\n').Append(Gold).Append($"NPCs use some or all of their gear ({N(some.Count)})\n");
            foreach (var m in some) x.Append(Light).Append(Plain(m.Name)).Append(": ").Append(Quiet).Append(Counts(m)).Append('\n');
        }
        if (all.Count > 0)
            x.Append('\n').Append(Gold).Append($"NPCs already used all their gear ({N(all.Count)})\n").Append(Quiet).Append(Plain(string.Join(", ", all.Select(m => m.Name)))).Append('\n');
        return x.ToString();
    }

    /// <summary>The text file: everything, uncut and without colours. No date in it, so it only changes when the result does.</summary>
    public static string FileText(Plan plan, string version)
    {
        var x = new StringBuilder();
        var left = LeftOut(plan).ToList();
        var (none, some, all) = Split(plan);
        x.AppendLine($"FACTION ARMORIES {version}: YOUR MODS' ARMOUR AND WEAPONS");
        x.AppendLine("This file is written again at every game start.");
        x.AppendLine();
        x.AppendLine($"Mods that add gear: {N(plan.Audit.Mods.Count)}");
        foreach (var (f, name) in new[] { (Fate.InUse, "Already in use by NPCs"), (Fate.HandedOut, "Handed out by this mod"), (Fate.LeftOut, "Left out") })
            x.AppendLine($"{name}: {Pieces(plan.Audit.Items.Count(i => i.Fate == f))}");
        if (plan.Audit.NameOnly.Count > 0)
            x.AppendLine($"Not listed: {N(plan.Audit.NameOnly.Count)} leftover {(plan.Audit.NameOnly.Count == 1 ? "entry" : "entries")} from mods you do not have enabled.");
        x.AppendLine().AppendLine(Warning);

        x.AppendLine().AppendLine($"=== BY MOD: NO NPC USES THEIR GEAR ({N(none.Count)}) ===");
        foreach (var m in none)
        {
            x.AppendLine($"{m.Name}: {Pieces(m.Items.Count)} ({Ways(m.Items)})");
            if (Else(m, int.MaxValue) is { Length: > 0 } more) x.AppendLine("    " + more);
        }
        x.AppendLine().AppendLine($"=== BY MOD: NPCS USE SOME OR ALL OF THEIR GEAR ({N(some.Count + all.Count)}) ===");
        foreach (var m in some.Concat(all).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)) x.AppendLine($"{m.Name}: {Counts(m)}");

        x.AppendLine().AppendLine($"=== LEFT OUT, AND WHY ({N(left.Count)}) ===");
        foreach (var (why, title, text) in Reasons)
        {
            var group = left.Where(i => i.Why == why).ToList();
            if (group.Count == 0) continue;
            x.AppendLine().AppendLine($"--- {title} ({N(group.Count)}) ---").AppendLine(text);
            foreach (var m in group.GroupBy(i => i.Mod, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                x.AppendLine(m.Key);
                foreach (var i in m.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Id, StringComparer.Ordinal))
                    x.AppendLine($"    {i.Name} ({(i.Weapon ? "weapon" : "armour")}, id {i.Id}): {(i.Where.Count > 0 ? string.Join(", ", i.Where) : "not found anywhere in the game")}");
            }
        }
        return x.ToString();
    }

    static int Distinct(Plan plan, string role, string kind) =>
        plan.Rows.Where(r => r.Role == role && r.Kind == kind).Select(r => r.ItemId).Distinct().Count();

    /// <summary>MyGUI reads '#' as a colour code: doubled it is a plain '#'.</summary>
    static string Plain(string text) => text.Replace("#", "##", StringComparison.Ordinal);
}
