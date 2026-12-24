using System.Reflection;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using FactionArmories;

// Offline checks of Faction Armories against the newest Meitou and the player's own load order (Kenshi\data\mods.cfg), without starting the game.
//   plan     makes the plan, applies it as the game's data phase would, and checks: no new load problem, every edit's target exists,
//            the plan is the same twice; writes plan.tsv
//   rolls    rolls every changed character N times (default 300) with and without the plan: how often each new piece appears, and that
//            the character is armed as often as before; writes rolls.tsv
//   window   the summary window laid out by the game's own code: each tab shows its text and scrolls (add "dump" to list the controls)
// Exit code = the number of failures.
string gameDir = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "GameDir")?.Value ?? "";
AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    var p = Path.Combine(gameDir, new AssemblyName(e.Name).Name + ".dll");
    return File.Exists(p) ? Assembly.LoadFrom(p) : null;
};
string mode = args.FirstOrDefault(a => a is "plan" or "rolls" or "all") ?? "all";
int rolls = args.Select(a => int.TryParse(a, out var n) ? n : 0).FirstOrDefault(n => n > 0, 300);
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }

if (args.Contains("window"))
{
    WindowCheck.Run(Check, args.Contains("dump"));
    Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
    return failures;
}
var install = GameInstall.Locate()!;
var order = LoadOrder.FromInstall(install);
if (args.FirstOrDefault(a => a.StartsWith("list=")) is { } only)
{
    // A small mod list: the base game plus the named mods (as a player with just a few gear mods would have).
    var mods = LoadOrder.FindMods(install);
    order = LoadOrder.BaseGame(install);
    foreach (var name in only[5..].Split(',')) order.Entries.Add(new(name + ".mod", mods[name]));
}
order.Entries.RemoveAll(e => e.Name is "Nameless Encounters.mod" or "Faction Armories and Armor Variety.mod" or "FactionArmories.mod");
Console.WriteLine($"game {gameDir}; {order.Entries.Count} data files");
var t0 = DateTime.Now;
var baseDb = GameDatabase.Load(order);
if (args.Contains("files")) { foreach (var f in baseDb.Files.Take(6).Concat(baseDb.Files.TakeLast(3))) Console.WriteLine("FILE " + f); foreach (var e in order.Entries.Take(3)) Console.WriteLine("ENTRY " + e); }
Plan? plan = null;
var db = GameDatabase.Load(order, d =>
{
    var t = DateTime.Now;
    plan = Planner.Make(d, install.Root, LoadOrder.FindMods(install));
    Console.WriteLine($"plan made in {(DateTime.Now - t).TotalSeconds:0.0} s");
    foreach (var e in plan.Edits)
    {
        var r = new FcsRecord { StringId = e.Record, RecordType = d.Find(e.Record)!.Type, Name = d.Find(e.Record)!.Name, Flags = 1 };
        r.References[e.List] = e.Refs;
        d.Change(r, "FactionArmories.mod");
    }
});
Console.WriteLine($"loaded twice in {(DateTime.Now - t0).TotalSeconds:0} s");
Console.WriteLine(plan!.Summary());

var before = baseDb.Issues.Where(i => i.IsProblem).Select(i => i.ToString()).ToHashSet();
var added = db.Issues.Where(i => i.IsProblem).Select(i => i.ToString()).Where(i => !before.Contains(i)).ToList();
Check(added.Count == 0, $"no new load problems ({before.Count} before, {added.Count} new)");
foreach (var i in added.Take(10)) Console.WriteLine("  NEW " + i);
Check(plan.Edits.All(e => e.Refs.All(r => db.Find(r.TargetStringId) is not null)), "every handed-out item exists");
var again = Planner.Make(baseDb, install.Root, LoadOrder.FindMods(install));
Check(string.Join('\n', again.Edits.Select(e => e.Record + e.List + string.Join(',', e.Refs))) == string.Join('\n', plan.Edits.Select(e => e.Record + e.List + string.Join(',', e.Refs))), "same plan twice");
File.WriteAllLines("plan.tsv", plan.Rows.Select(r => string.Join('\t', r.Role, r.Kind, r.Faction, r.FactionId, r.Holder, r.HolderId, r.Item, r.ItemId, r.Chance)));
File.WriteAllText("report.txt", Report.Text(plan));
File.WriteAllText("left.txt", Report.LeftOutText(plan, @"C:\example\gear-list.txt"));
File.WriteAllText("bymod.txt", Report.ByModText(plan));
File.WriteAllText("gear-list.txt", Report.FileText(plan, "check"));
// The list must agree with the plan: every item once, handed out = the plan's items, every left-out piece with a reason the player can read and
// present in the file, and never a piece people already use.
var au = plan.Audit;
Check(au.Items.Select(i => i.Id).Distinct().Count() == au.Items.Count, $"every piece listed once ({au.Items.Count} pieces, {au.Mods.Count} mods, {au.NameOnly.Count} leftovers hidden)");
Check(au.Items.Where(i => i.Fate == Fate.HandedOut).Select(i => i.Id).ToHashSet().SetEquals(plan.Rows.Select(r => r.ItemId)), "handed out = what the plan handed out");
var lo = au.Items.Where(i => i.Fate == Fate.LeftOut).ToList();
Check(lo.All(i => i.Why is not (null or Why.Vanilla)), $"every left-out piece has a reason ({lo.Count})");
string fileText = File.ReadAllText("gear-list.txt");
Check(lo.All(i => fileText.Contains($"id {i.Id})")), "every left-out piece is in the text file");
Check(lo.Count(i => i.Why is Why.Nobody or Why.SameLook && !i.Weapon) == plan.ArmourPool - plan.ArmourPlaced && lo.Count(i => i.Why is Why.Nobody or Why.SameLook && i.Weapon) == plan.WeaponPool - plan.WeaponsPlaced, "'suited nobody' and 'same look' = the summary's leftovers");
File.WriteAllLines("audit.tsv", plan.Audit.Items.Select(i => string.Join('\t', i.Weapon ? "weapon" : "armour", i.Fate, i.Why, i.Mod, i.Name, i.Id, string.Join(", ", i.Where))));
File.WriteAllLines("mods.tsv", plan.Audit.Mods.Select(m => string.Join('\t', m.Name, m.Count(Fate.InUse), m.Count(Fate.HandedOut), m.Count(Fate.LeftOut), m.Unseen ? "unseen" : m.Unworn ? "unworn" : "", m.Changes, string.Join(", ", m.AlsoAdds))));

foreach (var id in args.Where(a => a.StartsWith("why=")).Select(a => a[4..]))
{
    var r = db.Find(id)!;
    Console.WriteLine($"WHY {id} {r.Name}");
    foreach (var l in new[] { "clothing", "race" }) foreach (var e in r.GetReferences(l)) Console.WriteLine($"  {l} {e.TargetStringId} {db.Find(e.TargetStringId)?.Name} {e.Values} slot {db.Find(e.TargetStringId)?.GetInt("slot", -1)} class {db.Find(e.TargetStringId)?.GetInt("class", -1)}");
    var notes = new Dictionary<string, int>(); var got = new Dictionary<string, int>();
    for (int s = 1; s <= 200; s++) { var kit = CharacterGenerator.Generate(db, install.Root, r, s); foreach (var n in kit.Notes) notes[n] = notes.GetValueOrDefault(n) + 1; foreach (var w in kit.Weapons) got[w.Weapon.Name] = got.GetValueOrDefault(w.Weapon.Name) + 1; foreach (var w in kit.Clothing) got[w.Record.Name] = got.GetValueOrDefault(w.Record.Name) + 1; }
    foreach (var n in notes.OrderByDescending(n => n.Value).Take(6)) Console.WriteLine($"  note {n.Key} x{n.Value}");
    Console.WriteLine("  got " + string.Join(", ", got.OrderByDescending(n => n.Value).Select(n => $"{n.Key} x{n.Value}")));
}
if (mode is "all" or "rolls")
{
    var lines = new List<string>();
    int never = 0, pairs = 0, armedMoved = 0, chars = 0;
    foreach (var g in plan.Rows.Where(r => r.Role != "shop").GroupBy(r => r.HolderId).OrderBy(g => g.Key, StringComparer.Ordinal))
    {
        var neu = db.Find(g.Key)!; var old = baseDb.Find(g.Key)!;
        if (neu.Type != FcsRecordType.Character) continue;
        var hits = g.Select(r => r.ItemId).Distinct().ToDictionary(k => k, _ => 0);
        var faction = db.Find(g.First().FactionId);
        int armedOld = 0, armedNew = 0;
        var notes = new Dictionary<string, int>();
        for (int s = 1; s <= rolls; s++)
        {
            var kit = CharacterGenerator.Generate(db, install.Root, neu, s, null, faction);
            foreach (var c in kit.Clothing) if (hits.ContainsKey(c.Record.StringId)) hits[c.Record.StringId]++;
            foreach (var w in kit.Weapons) if (hits.ContainsKey(w.Weapon.StringId)) hits[w.Weapon.StringId]++;
            foreach (var n in kit.Notes) notes[n] = notes.GetValueOrDefault(n) + 1;
            if (kit.Weapons.Count > 0) armedNew++;
            if (CharacterGenerator.Generate(baseDb, install.Root, old, s, null, faction).Weapons.Count > 0) armedOld++;
        }
        chars++;
        foreach (var (k, n) in hits) { pairs++; if (n == 0) never++; lines.Add($"{g.Key}\t{neu.Name}\t{k}\t{db.Find(k)!.Name}\t{n}"); }
        // Armed as often as before, within sampling noise (different draws: 3 standard errors of a 300-roll proportion, at least 15 rolls).
        double p = armedOld / (double)rolls, tol = Math.Max(15, 3 * Math.Sqrt(rolls * p * (1 - p)) * 1.42);
        if (armedOld - armedNew > tol) { armedMoved++; lines.Add($"ARMED\t{g.Key}\t{neu.Name}\t{armedOld}\t{armedNew}\t{string.Join(" | ", notes.OrderByDescending(n => n.Value).Take(3).Select(n => $"{n.Key} x{n.Value}"))}"); }
    }
    File.WriteAllLines("rolls.tsv", lines);
    Check(never == 0, $"every new piece appears on its holder in {rolls} rolls ({never} of {pairs} never did)");
    Check(armedMoved == 0, $"no character armed less often than before ({armedMoved} of {chars} moved beyond sampling noise)");
}
Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
return failures;
