using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FactionArmories;

/// <summary>
/// The summary window's text, built once from the plan at load: what was found, where it went, and what was left. Pure (no game types), so
/// the offline check can print it.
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
            Line(Light, "Your mod list adds no armour or melee weapons that nobody uses, so nothing was changed.");
            Line(Light, "Add mods with new armour or weapons and this window will show what they were given to.");
            return x.ToString();
        }

        int wanderArmour = Distinct(plan, "variety", "armour"), wanderWeapons = Distinct(plan, "variety", "weapon");
        int shops = plan.Rows.Where(r => r.Role == "shop").Select(r => r.HolderId).Distinct().Count();
        Line(Light, $"Your mods add {Both(plan.ArmourPool, plan.WeaponPool)} that no ordinary NPC wore, carried or sold. They are now handed out:");
        Line(Light, $"  - {Count(plan.FactionsWithArmour, "faction", "factions")} got armour of their own (matching sets where your mods have them)");
        Line(Light, $"  - {Count(plan.FactionsWithWeapon, "faction", "factions")} got a weapon of their own");
        if (wanderArmour + wanderWeapons > 0)
            Line(Light, $"  - wanderers and people with no faction got {Both(wanderArmour, wanderWeapons)} to roll");
        if (shops > 0) Line(Light, $"  - {Count(shops, "trader", "traders")} now stock{(shops == 1 ? "s" : "")} the new gear");
        int armourLeft = plan.ArmourPool - plan.ArmourPlaced, weaponsLeft = plan.WeaponPool - plan.WeaponsPlaced;
        if (armourLeft + weaponsLeft > 0)
            Line(Quiet, $"  ({Both(armourLeft, weaponsLeft)} {(armourLeft + weaponsLeft == 1 ? "fits nobody and was" : "fit nobody and were")} left out.)");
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

    static int Distinct(Plan plan, string role, string kind) =>
        plan.Rows.Where(r => r.Role == role && r.Kind == kind).Select(r => r.ItemId).Distinct().Count();

    /// <summary>MyGUI reads '#' as a colour code: doubled it is a plain '#'.</summary>
    static string Plain(string text) => text.Replace("#", "##", StringComparison.Ordinal);
}
