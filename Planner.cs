using System.Text.RegularExpressions;
using Meitou.Data;
using Meitou.Data.Fcs;

namespace FactionArmories;

/// <summary>One change the plan makes: on record <see cref="Record"/>, reference list <see cref="List"/> gets these entries
/// (a new target is added at the end, an existing one keeps its place with new values).</summary>
public sealed record PlanEdit(string Record, string List, List<FcsReference> Refs);

/// <summary>One line of the plan's report (what went where), for the log and the offline check.</summary>
public sealed record PlanRow(string Role, string Kind, string Faction, string FactionId, string Holder, string HolderId, string Item, string ItemId, int Chance);

public sealed class Plan
{
    public List<PlanEdit> Edits { get; } = [];
    public List<PlanRow> Rows { get; } = [];
    public int ArmourPool, WeaponPool, Factions, FactionsWithArmour, FactionsWithWeapon, ArmourPlaced, WeaponsPlaced;
    /// <summary>Every piece of gear the mods add and what became of it (the window's Left out and By mod tabs, the text file).</summary>
    public Audit Audit { get; set; } = new([], [], []);
    /// <summary>Pieces that passed every check but found nobody: item id to why.</summary>
    public Dictionary<string, Why> Unplaced { get; } = [];
    public string Summary() =>
        $"{ArmourPlaced} of {ArmourPool} unused armour pieces and {WeaponsPlaced} of {WeaponPool} unused weapons handed out; " +
        $"{FactionsWithArmour} factions got armour of their own and {FactionsWithWeapon} a weapon of their own ({Factions} factions with ordinary people)";
}

/// <summary>
/// Works out, from the merged game data alone, which armour and weapons no ordinary NPC wears, then gives each faction pieces of its own
/// (whole sets where it can), spreads the rest among people with no faction, and puts each handed-out piece in a shop of its owners.
/// Deterministic: the same data gives the same plan on every machine (ordinal sorts only), so the navmesh cache is kept.
/// Scaling: a piece only replaces gear of the same slot and class (light/medium/heavy) that the character already rolls, and costs at most
/// twice as much; a weapon only joins weapons of its own kind. Quality still comes from the character's own armour grade and weapon makers.
/// </summary>
public static partial class Planner
{
    static readonly string[] Core = ["gamedata.base", "Newwworld.mod", "Dialogue.mod", "rebirth.mod"];
    /// Class kits and gear for another world: never handed to the factions of the Kenshi map.
    static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase) { "KenshiRPGClasses.mod", "FO4Equipment.mod" };
    static readonly Regex BadArmour = new(@"^aa|^DNU|unused|bio tank|entrails|natural paws|natural legs|beep|queen.s|valac|sen.s |dummy|test|dont use|don't use|trophy|prison|shackle|handcuff|slave|phoenix|powered|quest|disguise|prototype|cyberimplant|^_|unique|legendary|training|bugged|invisible", RegexOptions.IgnoreCase);
    static readonly Regex BadWeapon = new(@"^_|fists|training|copy|dummy|test|^aa|DNU|unused|beep|quest|unique|legendary", RegexOptions.IgnoreCase);
    static readonly Regex NotOrdinary = new(@"child|slave|prisoner|corpse|^aa|^DNU|unused|bio tank|entrails|natural paws|natural legs|beep|queen.s|valac|sen.s |dummy|test|naked|start|developer|dev ", RegexOptions.IgnoreCase);
    static readonly HashSet<string> StopWords = ["armor", "armour", "helmet", "pants", "plate", "shirt", "heavy", "light", "colored", "boots", "leather"];
    static readonly HashSet<string> SlotWords = [.. "helmet helm hat hood mask cap bandana armour armor body chest plate pants legs leggings trousers boots shoes sandals shirt vest coat jacket longcoat gloves open closed clothpants greaves cuirass robe".Split(' ')];
    static readonly string[] NeutralNames = ["Drifters", "Vagrants", "Wandering Adventurers", "No Faction"];
    static readonly HashSet<int> Melee = [0, 1, 2, 3, 4, 8];   // katana, sabre, hacker, heavy, blunt, polearm
    const string NoFaction = "nofac";
    const int Signature = 20, Variety = 8, ShopChance = 15;   // percent of the slot's rolls; shop weight

    sealed class Ctx
    {
        public required GameDatabase Db;
        public required Func<string, bool> FileExists;
        public Dictionary<string, GameRecord> A = [], C = [], S = [], V = [], F = [], W = [];
        public Dictionary<string, SortedSet<string>> Owners = [], Users = [], Vendors = [];
        public HashSet<string> Protected = [], Starts = [];
        public Dictionary<string, List<GameRecord>> Groups = [];
        public HashSet<string> Neutral = [NoFaction];
        public string Root = "";
        public required IReadOnlyDictionary<string, string> ModFiles;
        public Dictionary<string, string> ModDirs = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, bool> AssetCache = new(StringComparer.OrdinalIgnoreCase);
    }

    static IEnumerable<string> Refs(GameRecord r, string list) => r.GetReferences(list).Select(x => x.TargetStringId);
    static string Suffix(string sid) { int i = sid.IndexOf('-'); return i < 0 ? "" : sid[(i + 1)..]; }
    static string By(GameRecord r) => Path.GetFileName(r.DefinedBy);
    static bool IsCore(GameRecord r) => Core.Contains(By(r), StringComparer.OrdinalIgnoreCase) || Core.Contains(Suffix(r.StringId), StringComparer.OrdinalIgnoreCase);
    static bool IsExcluded(GameRecord r) => Excluded.Contains(By(r)) || Excluded.Contains(Suffix(r.StringId));
    static int Slot(GameRecord a) => a.GetInt("slot");
    static int Tier(GameRecord a) => a.GetInt("class");
    static int Price(GameRecord a) => a.GetInt("value");
    static int Bonus(GameRecord a) => a.GetInt("level bonus");
    static int Cat(GameRecord w) => w.GetInt("skill category");
    static int Width(GameRecord w) => Math.Max(1, w.GetInt("inventory footprint width", 1));
    static int Height(GameRecord w) => Math.Max(1, w.GetInt("inventory footprint height", 1));
    static HashSet<string> Words(string s)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(s.ToLowerInvariant(), "[a-z]{4,}")) if (!StopWords.Contains(m.Value)) set.Add(m.Value);
        return set;
    }

    /// <summary>Builds the plan for the loaded data. Model and texture paths are checked under <paramref name="installRoot"/> ("data\...")
    /// and each mod's folder ("mods\Name\...", from <paramref name="modFiles"/>: mod name to its .mod file), so a piece whose model is
    /// missing is never handed out.</summary>
    public static Plan Make(GameDatabase db, string installRoot, IReadOnlyDictionary<string, string> modFiles, Func<string, bool>? fileExists = null)
    {
        var x = new Ctx { Db = db, FileExists = fileExists ?? File.Exists, Root = installRoot, ModFiles = modFiles };
        foreach (var (name, file) in modFiles) x.ModDirs[name] = Path.GetDirectoryName(file) ?? "";
        foreach (var r in db.Records.Values)
        {
            var map = r.Type switch
            {
                FcsRecordType.Armour => x.A, FcsRecordType.Character => x.C, FcsRecordType.SquadTemplate => x.S,
                FcsRecordType.VendorList => x.V, FcsRecordType.Faction => x.F, FcsRecordType.Weapon => x.W, _ => null,
            };
            map?.Add(r.StringId, r);
        }
        foreach (var f in x.F.Values) if (NeutralNames.Contains(f.BaseName)) x.Neutral.Add(f.StringId);
        Owners(x);
        var plan = new Plan();
        Armour(x, plan);
        Weapons(x, plan);
        plan.Factions = x.Groups.Keys.Count(g => !x.Neutral.Contains(g));
        plan.Audit = MakeAudit(x, plan);
        return plan;
    }

    // ---------------------------------------------------------------- who belongs where

    static IEnumerable<string> Members(Ctx x, GameRecord s) =>
        new[] { "leader", "squad", "squad2", "choosefrom list" }.SelectMany(l => Refs(s, l)).Where(x.C.ContainsKey).Distinct();

    static SortedSet<string> Get(Dictionary<string, SortedSet<string>> d, string k) =>
        d.TryGetValue(k, out var s) ? s : d[k] = new SortedSet<string>(StringComparer.Ordinal);

    static void Owners(Ctx x)
    {
        foreach (var st in x.Db.OfType(FcsRecordType.NewGameStartoff)) foreach (var k in Refs(st, "squad")) x.Starts.Add(k);
        foreach (var k in x.Starts) if (x.S.TryGetValue(k, out var s)) foreach (var c in Members(x, s)) x.Protected.Add(c);
        // A squad without a faction belongs to the factions (and towns' factions) that place it.
        var inherit = new Dictionary<string, SortedSet<string>>();
        foreach (var r in x.Db.Records.Values)
        {
            if (r.Type is not (FcsRecordType.Faction or FcsRecordType.Town or FcsRecordType.Biomes)) continue;
            foreach (var list in r.ReferenceLists)
                foreach (var t in Refs(r, list))
                {
                    if (!x.S.ContainsKey(t)) continue;
                    var set = Get(inherit, t);
                    if (r.Type == FcsRecordType.Faction) set.Add(r.StringId);
                    else foreach (var f in Refs(r, "faction")) set.Add(f);
                }
        }
        foreach (var (k, s) in x.S.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (x.Starts.Contains(k)) continue;
            var own = Refs(s, "faction").ToList();
            IEnumerable<string> factions = own.Count > 0 ? own : inherit.TryGetValue(k, out var inh) && inh.Count > 0 ? inh : [NoFaction];
            foreach (var c in Members(x, s))
            {
                var cf = Refs(x.C[c], "faction").ToList();
                foreach (var f in cf.Count > 0 ? cf : factions) Get(x.Owners, c).Add(f);
                Get(x.Users, c).Add(k);
            }
            foreach (var v in Refs(s, "vendors")) foreach (var f in factions) Get(x.Vendors, v).Add(f);
        }
        foreach (var c in x.C.Values)
            foreach (var v in Refs(c, "vendors"))
                if (x.Owners.TryGetValue(c.StringId, out var o)) foreach (var f in o) Get(x.Vendors, v).Add(f);
        foreach (var (k, o) in x.Owners.OrderBy(p => p.Key, StringComparer.Ordinal))
            if (o.Count == 1 && x.F.ContainsKey(o.Min!) && Ordinary(x, x.C[k]))
                (x.Groups.TryGetValue(o.Min!, out var l) ? l : x.Groups[o.Min!] = []).Add(x.C[k]);
    }

    static bool Ordinary(Ctx x, GameRecord c) =>
        !x.Protected.Contains(c.StringId) && !c.GetBool("unique") && c.GetInt("slave") == 0 && c.ReferenceCount("clothing") > 0 && !NotOrdinary.IsMatch(c.BaseName);

    static int Used(Ctx x, GameRecord c) => x.Users.GetValueOrDefault(c.StringId)?.Count ?? 0;

    static HashSet<string> Races(Ctx x, GameRecord c, string g)
    {
        var r = Refs(c, "race").ToHashSet();
        return r.Count > 0 ? r : x.F.TryGetValue(g, out var f) ? Refs(f, "races").ToHashSet() : [];
    }

    // ---------------------------------------------------------------- files

    static bool Asset(Ctx x, string path)
    {
        if (string.IsNullOrEmpty(path)) return true;
        if (x.AssetCache.TryGetValue(path, out var hit)) return hit;
        var parts = path.Replace('\\', '/').TrimStart('.', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        bool ok = false;
        if (parts.Length > 1 && parts[0].Equals("data", StringComparison.OrdinalIgnoreCase))
            ok = x.FileExists(Path.Combine([x.Root, .. parts]));
        else if (parts.Length > 2 && parts[0].Equals("mods", StringComparison.OrdinalIgnoreCase) && x.ModDirs.TryGetValue(parts[1], out var dir))
            ok = x.FileExists(Path.Combine([dir, .. parts[2..]]));
        return x.AssetCache[path] = ok;
    }

    // ---------------------------------------------------------------- armour

    static bool ValidArmour(Ctx x, GameRecord a) => WhyNotArmour(x, a) is null;

    /// <summary>Why this armour can never be handed out, or null when it can. The one owner of these rules: the plan and the player's list both read it.</summary>
    static Why? WhyNotArmour(Ctx x, GameRecord a)
    {
        if (IsCore(a)) return Why.Vanilla;
        if (IsExcluded(a)) return Why.OtherWorld;
        if (Slot(a) == 14) return Why.Belt;
        if (Slot(a) is not (3 or 5 or 6 or 8 or 9)) return Why.Slot;
        if (Tier(a) is < 0 or > 3) return Why.Slot;
        if (BadArmour.IsMatch(a.BaseName)) return Why.Name;
        if (a.GetBool("is locked")) return Why.Locked;
        if (Price(a) <= 0) return Why.Free;
        if (Price(a) > 5000) return Why.Dear;
        if (!Refs(a, "material").Any()) return Why.NoTexture;
        if (a.GetPath("mesh").Length == 0 && Slot(a) != 8) return Why.NoModel;
        if (!Asset(x, a.GetPath("mesh")) || !Asset(x, a.GetPath("mesh female"))) return Why.NoModel;
        foreach (var m in Refs(a, "material").Concat(Refs(a, "material female")))
        {
            if (x.Db.Find(m) is not { } mat || mat.GetPath("texture map").Length == 0) return Why.NoTexture;
            foreach (var p in mat.Filenames.Values) if (!Asset(x, p)) return Why.NoTexture;
        }
        return null;
    }

    /// <summary>Why this weapon can never be handed out, or null when it can.</summary>
    static Why? WhyNotWeapon(Ctx x, GameRecord w)
    {
        if (IsCore(w)) return Why.Vanilla;
        if (IsExcluded(w)) return Why.OtherWorld;
        if (!Melee.Contains(Cat(w))) return Why.NotMelee;
        if (BadWeapon.IsMatch(w.BaseName)) return Why.Name;
        if (Price(w) <= 0) return Why.Free;
        if (Price(w) > 5000) return Why.Dear;
        var meshes = new[] { "mesh", "bare sword", "sheath" }.Select(k => w.GetPath(k)).Where(p => p.Length > 0).ToList();
        return meshes.Count > 0 && meshes.All(p => Asset(x, p)) ? null : Why.NoModel;
    }

    static bool FitsArmour(Ctx x, GameRecord a, GameRecord c, string g)
    {
        var races = Races(x, c, g);
        var limit = Slot(a) switch { 3 => "no hats", 8 => "no shirts", 9 => "no shoes", _ => null };
        if (limit is not null) races = races.Where(r => x.Db.Find(r) is { } rr && !rr.GetBool(limit)).ToHashSet();
        var only = Refs(a, "races").ToHashSet();
        if (only.Count > 0) races.IntersectWith(only);
        var exclude = Refs(a, "races exclude").ToHashSet();
        return races.Any(r => !exclude.Contains(r)) || (only.Count == 0 && !Refs(c, "race").Any() && (!x.F.TryGetValue(g, out var f) || !Refs(f, "races").Any()));
    }

    static List<GameRecord> Stock(Ctx x, GameRecord holder) =>
        holder.GetReferences("clothing").Where(r => x.A.ContainsKey(r.TargetStringId) && Math.Max(r.Values.Value0, Math.Max(r.Values.Value1, r.Values.Value2)) > 0
            && Tier(x.A[r.TargetStringId]) is >= 0 and <= 3).Select(r => x.A[r.TargetStringId]).ToList();

    static bool Similar(GameRecord a, GameRecord b) =>
        Slot(a) == Slot(b) && (Tier(a) == Tier(b) || (Tier(a) == 0 && Tier(b) == 1 && Slot(a) is 3 or 6 or 8))
        && Bonus(a) <= Math.Max(0, Bonus(b)) + 10 && Price(a) <= Math.Max(200, Price(b) * 2);

    static (string, string, string) Visual(GameRecord a) =>
        (a.GetPath("mesh"), string.Join('|', Refs(a, "material")), string.Join('|', Refs(a, "color")));

    static (string, string) Stem(GameRecord a)
    {
        var mod = Suffix(a.StringId); if (mod.Length == 0) mod = By(a);
        var words = Regex.Matches(a.BaseName.ToLowerInvariant(), "[a-z]+").Select(m => m.Value).Where(w => !SlotWords.Contains(w));
        return (mod, string.Join(' ', words));
    }

    static void Armour(Ctx x, Plan plan)
    {
        var worn = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in x.C.Values)
            if (x.Owners.ContainsKey(c.StringId) || c.GetBool("unique"))
                foreach (var l in new[] { "clothing", "inventory" }) foreach (var k in Refs(c, l)) worn.Add(k);
        var sold = x.V.Values.Where(v => x.Vendors.ContainsKey(v.StringId)).SelectMany(v => Refs(v, "clothing")).ToHashSet();
        var pool = x.A.Values.Where(a => !worn.Contains(a.StringId) && ValidArmour(x, a)).OrderBy(a => a.StringId, StringComparer.Ordinal).ToList();
        plan.ArmourPool = pool.Count;

        // choices[g][a] = (score, character) for every ordinary member of faction g who could wear a instead of what they roll now
        var choices = new SortedDictionary<string, Dictionary<GameRecord, List<(int Score, GameRecord C)>>>(StringComparer.Ordinal);
        foreach (var (g, chars) in x.Groups.OrderBy(p => p.Key, StringComparer.Ordinal))
            foreach (var c in chars)
            {
                var old = Stock(x, c);
                var theme = Words(x.F[g].BaseName + " " + c.BaseName + " " + string.Join(' ', old.Select(b => b.BaseName)));
                foreach (var a in pool)
                {
                    if (!old.Any(b => Similar(a, b)) || !FitsArmour(x, a, c, g)) continue;
                    if (Bonus(a) > 0 && c.GetInt("armour grade") < 2) continue;
                    var name = a.BaseName.ToLowerInvariant();
                    if (name.Contains("noble") && !theme.Overlaps(["noble", "lord", "merchant", "trader"])) continue;
                    int score = 20 * Words(a.BaseName).Count(theme.Contains) + Math.Min(x.Users.GetValueOrDefault(c.StringId)?.Count ?? 0, 12)
                        + 8 * (sold.Contains(a.StringId) ? 0 : 1) + 4 * (Slot(a) is 5 or 3 ? 1 : 0);
                    if (name.Contains("samurai") && c.BaseName.Contains("samurai", StringComparison.OrdinalIgnoreCase)) score += 100;
                    if (theme.Contains("holy") && a.BaseName.StartsWith("Holy ", StringComparison.Ordinal)) score += 120 + (Words(x.F[g].BaseName).Contains("holy") ? 80 : 0);
                    if (name.Contains("samurai") && theme.Contains("holy")) score -= 45;
                    if (!choices.TryGetValue(g, out var cg)) choices[g] = cg = [];
                    (cg.TryGetValue(a, out var l) ? l : cg[a] = []).Add((score, c));
                }
            }
        int Rank(string g, GameRecord a) => -choices[g][a].Max(e => e.Score);
        int Cmp(string g, GameRecord a, GameRecord b) { int d = Rank(g, a).CompareTo(Rank(g, b)); return d != 0 ? d : string.CompareOrdinal(a.StringId, b.StringId); }

        var matched = new Dictionary<(string, string, string), (string G, GameRecord A)>();
        // 1. Each faction gets one set (pieces sharing a name and a mod) of its own: its best piece of it now, the rest after step 2.
        var sets = pool.GroupBy(Stem).OrderBy(gp => gp.Key.Item1 + "\u0001" + gp.Key.Item2, StringComparer.Ordinal).Select(gp => gp.ToList()).ToList();
        var gs = choices.Keys.Where(g => !x.Neutral.Contains(g)).ToList();
        long? SetScore(string g, List<GameRecord> set)
        {
            var best = new Dictionary<int, long>();
            foreach (var a in set) if (choices[g].ContainsKey(a)) best[Slot(a)] = Math.Max(best.GetValueOrDefault(Slot(a), long.MinValue), -Rank(g, a));
            return best.Count == 0 ? null : best.Values.Sum() + 15 * best.Count;
        }
        var setOf = new Dictionary<string, List<GameRecord>>();
        foreach (var (i, j) in Hungarian.Solve(gs.Select(g => sets.Select(s => SetScore(g, s) is { } v ? -v : 200000L).Concat(Enumerable.Repeat(100000L, gs.Count)).ToArray()).ToArray()))
            if (j < sets.Count) setOf[gs[i]] = sets[j];
        IEnumerable<GameRecord> HeadBodyFirst(string g, IEnumerable<GameRecord> pieces) =>
            pieces.Where(a => choices[g].ContainsKey(a)).OrderBy(a => Slot(a) is 3 or 5 ? 0 : 1).ThenBy(a => Rank(g, a)).ThenBy(a => a.StringId, StringComparer.Ordinal);
        foreach (var (g, set) in setOf.OrderBy(p => p.Key, StringComparer.Ordinal))
            if (HeadBodyFirst(g, set).FirstOrDefault() is { } a) matched[Visual(a)] = (g, a);
        // 2. Factions with no set: their best single piece nobody else has.
        var rest = choices.Keys.Where(g => !setOf.ContainsKey(g)).ToList();
        var bestOf = rest.ToDictionary(g => g, g =>
        {
            var d = new Dictionary<(string, string, string), GameRecord>();
            foreach (var a in choices[g].Keys.Where(a => !matched.ContainsKey(Visual(a))).OrderBy(a => a, Comparer<GameRecord>.Create((p, q) => Cmp(g, q, p)))) d[Visual(a)] = a;
            return d;
        });
        var vs = rest.SelectMany(g => bestOf[g].Keys).Distinct().ToList();
        if (rest.Count > 0 && vs.Count > 0)
            foreach (var (i, j) in Hungarian.Solve(rest.Select(g => vs.Select(v => bestOf[g].TryGetValue(v, out var a) ? (long)Rank(g, a) : 200000L)
                         .Concat(Enumerable.Repeat(x.Neutral.Contains(g) ? 10000L : 100000L, rest.Count)).ToArray()).ToArray()))
                if (j < vs.Count) matched[vs[j]] = (rest[i], bestOf[rest[i]][vs[j]]);
        // 3. Complete each faction's set with its pieces nobody took, one per slot.
        foreach (var (g, set) in setOf.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var have = matched.Values.Where(m => m.G == g).Select(m => Slot(m.A)).ToHashSet();
            foreach (var a in HeadBodyFirst(g, set.Where(a => !matched.ContainsKey(Visual(a)))))
                if (have.Add(Slot(a))) matched[Visual(a)] = (g, a);
        }

        var patch = new SortedDictionary<string, List<FcsReference>>(StringComparer.Ordinal);
        var allocated = new HashSet<GameRecord>();
        var ownerOf = new Dictionary<GameRecord, string>();
        void Equip(string g, GameRecord a, string kind)
        {
            // The faction's rank and file first (the characters the most squads are made of), so the piece is seen on the road.
            var cs = choices[g][a].OrderBy(e => patch.GetValueOrDefault(e.C.StringId)?.Count ?? 0).ThenByDescending(e => Used(x, e.C))
                .ThenByDescending(e => e.Score).ThenBy(e => e.C.StringId, StringComparer.Ordinal).Take(kind == "signature" ? 8 : 3).ToList();
            foreach (var (_, c) in cs)
            {
                var have = patch.GetValueOrDefault(c.StringId) ?? [];
                if (have.Count >= 5 || have.Any(r => Slot(x.A[r.TargetStringId]) == Slot(a))) continue;
                // Sized to the character's own list: the piece is worn by about 1 in 5 (signature) or 1 in 12 (variety) of them, whatever
                // the list's total (a few vanilla entries or seventy from overhaul mods).
                int slotTotal = c.GetReferences("clothing").Where(r => r.Values.Value0 != 0 && r.Values.Value1 > 0 && x.A.TryGetValue(r.TargetStringId, out var o) && Slot(o) == Slot(a)).Sum(r => r.Values.Value1);
                double p = kind == "signature" ? Signature / 100.0 : Variety / 100.0;
                int weight = Math.Max(5, (int)Math.Round(slotTotal * p / (1 - p)));
                (patch.TryGetValue(c.StringId, out var l) ? l : patch[c.StringId] = []).Add(new FcsReference(a.StringId, 1, weight, 0));
                plan.Rows.Add(new(kind, "armour", x.F[g].BaseName, g, c.BaseName, c.StringId, a.BaseName, a.StringId, weight));
                allocated.Add(a);
                ownerOf.TryAdd(a, g);
            }
        }
        foreach (var (g, a) in matched.Values.OrderBy(m => m.A.StringId, StringComparer.Ordinal)) Equip(g, a, x.Neutral.Contains(g) ? "variety" : "signature");
        // 4. What is left goes to people with no faction first, else to any faction that can wear it.
        foreach (var a in pool)
        {
            if (allocated.Contains(a) || matched.ContainsKey(Visual(a))) continue;
            foreach (var g in choices.Keys.Where(g => choices[g].ContainsKey(a)).OrderBy(g => x.Neutral.Contains(g) ? 0 : 1).ThenBy(g => Rank(g, a)).ThenBy(g => g, StringComparer.Ordinal))
            {
                Equip(g, a, "variety");
                if (allocated.Contains(a)) break;
            }
        }
        // 5. Shops: a piece its owners' shops do not sell yet goes to one of their armour shops that sells similar gear.
        foreach (var a in allocated.OrderBy(a => a.StringId, StringComparer.Ordinal))
        {
            if (sold.Contains(a.StringId)) continue;
            var g = ownerOf[a];
            var shop = x.V.Values.Where(v => x.Vendors.ContainsKey(v.StringId) && !Refs(v, "clothing").Contains(a.StringId) && !v.BaseName.StartsWith('_')
                    && Regex.IsMatch(v.BaseName, "armo[u]?r|cloth|hats vendor|shinobi gear", RegexOptions.IgnoreCase)
                    && !Regex.IsMatch(v.BaseName, "loot|ruin|blueprint|copy|treasure", RegexOptions.IgnoreCase) && Stock(x, v).Any(b => Similar(a, b)))
                .OrderBy(v => x.Vendors[v.StringId].Contains(g) ? 0 : 1).ThenBy(v => patch.GetValueOrDefault(v.StringId)?.Count ?? 0).ThenBy(v => v.StringId, StringComparer.Ordinal)
                .FirstOrDefault();
            if (shop is null) continue;
            (patch.TryGetValue(shop.StringId, out var l) ? l : patch[shop.StringId] = []).Add(new FcsReference(a.StringId, ShopChance, 0, 0));
            plan.Rows.Add(new("shop", "armour", x.F[g].BaseName, g, shop.BaseName, shop.StringId, a.BaseName, a.StringId, ShopChance));
        }
        foreach (var (k, refs) in patch) plan.Edits.Add(new(k, "clothing", refs));
        foreach (var a in pool)
            if (!allocated.Contains(a)) plan.Unplaced[a.StringId] = matched.TryGetValue(Visual(a), out var twin) && twin.A != a && allocated.Contains(twin.A) ? Why.SameLook : Why.Nobody;
        plan.ArmourPlaced = allocated.Count;
        plan.FactionsWithArmour = plan.Rows.Where(r => r.Kind == "armour" && r.Role == "signature").Select(r => r.Faction).Distinct().Count();
    }

    // ---------------------------------------------------------------- weapons

    static int Chance(GameReference r) => r.Values.Value2 == 0 ? 100 : r.Values.Value2;

    static void Weapons(Ctx x, Plan plan)
    {
        var spawn = x.Owners.Keys.Where(k => Ordinary(x, x.C[k])).ToHashSet();
        var carried = spawn.SelectMany(k => Refs(x.C[k], "weapons")).ToHashSet();
        var uniqueCarried = x.C.Values.Where(c => c.GetBool("unique")).SelectMany(c => Refs(c, "weapons")).ToHashSet();
        var sold = x.V.Values.Where(v => x.Vendors.ContainsKey(v.StringId)).SelectMany(v => Refs(v, "weapons")).ToHashSet();
        bool Valid(GameRecord w) => !carried.Contains(w.StringId) && !uniqueCarried.Contains(w.StringId) && WhyNotWeapon(x, w) is null;
        var pool = x.W.Values.Where(Valid).OrderBy(w => w.StringId, StringComparer.Ordinal).ToList();
        plan.WeaponPool = pool.Count;
        bool Fits(GameRecord w, GameRecord c, string g)
        {
            var races = Races(x, c, g);
            var only = Refs(w, "races").ToHashSet();
            if (only.Count > 0 && races.Count > 0 && !races.Overlaps(only)) return false;
            return races.Count == 0 || !races.IsSubsetOf(Refs(w, "races exclude").ToHashSet());
        }
        List<GameReference> Entries(GameRecord c) => c.GetReferences("weapons").Where(r => x.W.ContainsKey(r.TargetStringId) && r.Values.Value0 > 0).ToList();

        // A character's weapon pools as the game rolls them (docs: CharacterGenerator.RollWeapons): entries with a quantity, split into hip (slot 0)
        // and back; one roll 0-100 per pool walks the list in order, 0 counting as 100, so whatever lies past 100 can never be picked.
        List<(GameReference E, int Eff)> Pool(GameRecord c, bool back)
        {
            var list = new List<(GameReference, int)>();
            int run = 0;
            foreach (var e in c.GetReferences("weapons").Where(r => r.Values.Value0 > 0 && (r.Values.Value1 != 0) == back))
            {
                list.Add((e, Math.Clamp(100 - run, 0, Chance(e))));
                run += Chance(e);
            }
            return list;
        }
        // Where the game hangs a rolled weapon: the hip holds 7 x 1; the back 10 x 2, less the rows a crossbow the character may carry takes.
        // A hip-pool weapon too big for the hip goes on the back; a back-pool one goes on the back.
        bool Hangs(GameRecord c, GameRecord w, bool back)
        {
            int crossbowRows = c.GetReferences("crossbows").Where(r => r.Values.Value0 > 0 && r.Values.Value1 > 0)
                .Select(r => x.Db.Find(r.TargetStringId)).Where(b => b is not null).Select(b => Math.Clamp(b!.GetInt("inventory footprint height", 1), 1, 2)).DefaultIfEmpty(0).Max();
            bool onBack = Width(w) <= 10 && crossbowRows + Height(w) <= 2;
            if (!back) return (Width(w) <= 7 && Height(w) <= 1) || onBack;
            // The hip pool is rolled first; a hip weapon too big for the hip hangs on the back. Place a back weapon only where that leaves
            // it room at least half the time (else even the character's own back weapons are rarely seen).
            int blocked = Pool(c, false).Where(p => x.Db.Find(p.E.TargetStringId) is { } h && (Width(h) > 7 || Height(h) > 1)
                    && Width(h) <= 10 && crossbowRows + Height(h) <= 2 && crossbowRows + Height(h) + Height(w) > 2).Sum(p => p.Eff);
            return onBack && blocked <= 50;
        }
        // The new weapon's place in the pool where its kind is most likely now: an equal share of that kind's reachable chance (so the
        // character carries that kind, and is armed, exactly as often as before), the entries nothing could reach taken out of the roll and the
        // one cut by the 100 mark trimmed to what it really had, so the new entry at the end of the list is reached. Null: no place for it.
        List<FcsReference>? Share(GameRecord c, GameRecord w)
        {
            List<FcsReference>? best = null;
            int bestTotal = 0;
            foreach (var back in new[] { false, true })
            {
                var pool = Pool(c, back);
                var same = pool.Where(p => p.Eff > 0 && x.W.TryGetValue(p.E.TargetStringId, out var o) && Cat(o) == Cat(w)).ToList();
                if (same.Count == 0) continue;
                if (!Hangs(c, w, back)) continue;
                int total = same.Sum(p => p.Eff), share = total / (same.Count + 1), left = total - share;
                if (share < 1 || total <= bestTotal || left / same.Count < 1) continue;
                var refs = new List<FcsReference>();
                int k = 0;
                foreach (var (e, eff) in pool)
                {
                    var v = e.Values;
                    if (same.Any(p => p.E.TargetStringId == e.TargetStringId))
                    {
                        int part = left / same.Count + (k++ < left % same.Count ? 1 : 0);
                        refs.Add(new FcsReference(e.TargetStringId, v.Value0, v.Value1, part));
                    }
                    else if (eff == 0) refs.Add(new FcsReference(e.TargetStringId, 0, v.Value1, v.Value2));          // never reached: out of the roll
                    else if (eff < Chance(e)) refs.Add(new FcsReference(e.TargetStringId, v.Value0, v.Value1, eff)); // cut by the 100 mark
                }
                refs.Add(new FcsReference(w.StringId, 1, back ? 1 : 0, share));
                best = refs; bestTotal = total;
            }
            return best;
        }

        var choices = new SortedDictionary<string, Dictionary<GameRecord, List<(int Score, GameRecord C)>>>(StringComparer.Ordinal);
        foreach (var (g, chars) in x.Groups.OrderBy(p => p.Key, StringComparer.Ordinal))
            foreach (var c in chars)
            {
                var ents = Entries(c);
                if (ents.Count == 0) continue;
                var theme = Words(x.F[g].BaseName + " " + c.BaseName + " " + string.Join(' ', ents.Select(e => x.W[e.TargetStringId].BaseName)));
                foreach (var w in pool)
                {
                    var same = ents.Where(e => Cat(x.W[e.TargetStringId]) == Cat(w)).ToList();
                    if (same.Count == 0 || Price(w) > Math.Max(400, 2 * same.Max(e => Price(x.W[e.TargetStringId]))) || !Fits(w, c, g)) continue;
                    // A reachable place, no bigger than what it stands in for, so it hangs where they do (a bowman's back holds the crossbow).
                    if (Share(c, w) is null) continue;
                    int score = 20 * Words(w.BaseName).Count(theme.Contains) + Math.Min(x.Users.GetValueOrDefault(c.StringId)?.Count ?? 0, 12) + 8 * (sold.Contains(w.StringId) ? 0 : 1);
                    if (!choices.TryGetValue(g, out var cg)) choices[g] = cg = [];
                    (cg.TryGetValue(w, out var l) ? l : cg[w] = []).Add((score, c));
                }
            }
        int Rank(string g, GameRecord w) => -choices[g][w].Max(e => e.Score);
        var gs = choices.Keys.ToList();
        var ws = gs.SelectMany(g => choices[g].Keys).Distinct().OrderBy(w => w.StringId, StringComparer.Ordinal).ToList();
        var matched = new List<(GameRecord W, string G)>();
        if (gs.Count > 0 && ws.Count > 0)
            foreach (var (i, j) in Hungarian.Solve(gs.Select(g => ws.Select(w => choices[g].ContainsKey(w) ? (long)Rank(g, w) : 200000L)
                         .Concat(Enumerable.Repeat(x.Neutral.Contains(g) ? 10000L : 100000L, gs.Count)).ToArray()).ToArray()))
                if (j < ws.Count) matched.Add((ws[j], gs[i]));

        var patch = new SortedDictionary<string, List<FcsReference>>(StringComparer.Ordinal);
        var allocated = new HashSet<GameRecord>();
        var ownerOf = new Dictionary<GameRecord, string>();
        void Equip(string g, GameRecord w, string kind)
        {
            var cs = choices[g][w].OrderBy(e => patch.ContainsKey(e.C.StringId) ? 1 : 0).ThenByDescending(e => Used(x, e.C))
                .ThenByDescending(e => e.Score).ThenBy(e => e.C.StringId, StringComparer.Ordinal).Take(kind == "signature" ? 8 : 3).ToList();
            foreach (var (_, c) in cs)
            {
                if (patch.ContainsKey(c.StringId)) continue;   // one new weapon per character
                if (Share(c, w) is not { } refs) continue;
                patch[c.StringId] = refs;
                plan.Rows.Add(new(kind, "weapon", x.F[g].BaseName, g, c.BaseName, c.StringId, w.BaseName, w.StringId, refs[^1].Value2));
                allocated.Add(w);
                ownerOf.TryAdd(w, g);
            }
        }
        foreach (var (w, g) in matched.OrderBy(m => m.W.StringId, StringComparer.Ordinal)) Equip(g, w, x.Neutral.Contains(g) ? "variety" : "signature");
        foreach (var w in pool)
        {
            if (allocated.Contains(w)) continue;
            foreach (var g in choices.Keys.Where(g => choices[g].ContainsKey(w)).OrderBy(g => x.Neutral.Contains(g) ? 0 : 1).ThenBy(g => Rank(g, w)).ThenBy(g => g, StringComparer.Ordinal))
            {
                Equip(g, w, "variety");
                if (allocated.Contains(w)) break;
            }
        }
        // Shops: a weapon no shop of its owners sells goes to one of their weapon shops, as common as that shop's usual weapon.
        var shops = new SortedDictionary<string, List<FcsReference>>(StringComparer.Ordinal);
        foreach (var w in allocated.OrderBy(w => w.StringId, StringComparer.Ordinal))
        {
            if (sold.Contains(w.StringId)) continue;
            var g = ownerOf[w];
            var shop = x.V.Values.Where(v => x.Vendors.ContainsKey(v.StringId) && v.ReferenceCount("weapons") > 0 && !Refs(v, "weapons").Contains(w.StringId)
                    && !v.BaseName.StartsWith('_') && Regex.IsMatch(v.BaseName, "weapon|smith|blade|sword", RegexOptions.IgnoreCase)
                    && !Regex.IsMatch(v.BaseName, "loot|ruin|blueprint|copy|treasure", RegexOptions.IgnoreCase))
                .OrderBy(v => x.Vendors[v.StringId].Contains(g) ? 0 : 1).ThenBy(v => shops.GetValueOrDefault(v.StringId)?.Count ?? 0).ThenBy(v => v.StringId, StringComparer.Ordinal)
                .FirstOrDefault();
            if (shop is null) continue;
            var vals = shop.GetReferences("weapons").Select(r => r.Values.Value0).Order().ToList();
            int chance = Math.Max(1, vals[vals.Count / 2]);
            (shops.TryGetValue(shop.StringId, out var l) ? l : shops[shop.StringId] = []).Add(new FcsReference(w.StringId, chance, 0, 0));
            plan.Rows.Add(new("shop", "weapon", x.F[g].BaseName, g, shop.BaseName, shop.StringId, w.BaseName, w.StringId, chance));
        }
        foreach (var (k, refs) in patch) plan.Edits.Add(new(k, "weapons", refs));
        foreach (var (k, refs) in shops) plan.Edits.Add(new(k, "weapons", refs));
        foreach (var w in pool) if (!allocated.Contains(w)) plan.Unplaced[w.StringId] = Why.Nobody;
        plan.WeaponsPlaced = allocated.Count;
        plan.FactionsWithWeapon = plan.Rows.Where(r => r.Kind == "weapon" && r.Role == "signature").Select(r => r.Faction).Distinct().Count();
    }
}

/// <summary>Minimum-cost assignment (Hungarian algorithm, rows ≤ columns). Returns (row, column) pairs.</summary>
public static class Hungarian
{
    public static List<(int Row, int Col)> Solve(long[][] cost)
    {
        int n = cost.Length;
        if (n == 0) return [];
        int m = cost[0].Length;
        var u = new long[n + 1]; var v = new long[m + 1]; var p = new int[m + 1]; var way = new int[m + 1];
        for (int i = 1; i <= n; i++)
        {
            p[0] = i;
            int j0 = 0;
            var minv = new long[m + 1]; Array.Fill(minv, long.MaxValue);
            var used = new bool[m + 1];
            do
            {
                used[j0] = true;
                int i0 = p[j0], j1 = 0;
                long delta = long.MaxValue;
                for (int j = 1; j <= m; j++)
                {
                    if (used[j]) continue;
                    long cur = cost[i0 - 1][j - 1] - u[i0] - v[j];
                    if (cur < minv[j]) { minv[j] = cur; way[j] = j0; }
                    if (minv[j] < delta) { delta = minv[j]; j1 = j; }
                }
                for (int j = 0; j <= m; j++)
                    if (used[j]) { u[p[j]] += delta; v[j] -= delta; }
                    else minv[j] -= delta;
                j0 = j1;
            } while (p[j0] != 0);
            do { int j1 = way[j0]; p[j0] = p[j1]; j0 = j1; } while (j0 != 0);
        }
        var result = new List<(int, int)>();
        for (int j = 1; j <= m; j++) if (p[j] != 0) result.Add((p[j] - 1, j - 1));
        return result.OrderBy(t => t.Item1).ToList();
    }
}
