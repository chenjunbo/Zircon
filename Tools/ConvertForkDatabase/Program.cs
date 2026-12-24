using System.Collections;
using System.Reflection;
using Library;
using Library.SystemModels;
using ConvertForkDatabase;
using Library.MirDB;
using MirDB;
using Server.DBModels;

// P2-15: converts the Chinese fork's (zircon-legend) System.db / Users.db for this server. The source files are never
// written: they are copied to the output folder, loaded there with MirDB (fields of this code; the fork's extra fields are
// dropped, new fields take their defaults), and then:
//  1. Every enum field is renumbered by name: the fork's numbers (ForkEnums.g.cs) -> the name -> this code's number.
//     Names the fork renamed are mapped by Aliases below; names this code lacks are counted and reported (left as they were).
//  2. Currencies: the fork kept gold on the account, this code needs CurrencyInfo rows; Gold (its drop item is the fork's
//     item with ItemEffect.Gold), GameGold and HuntGold are added when missing.
// Usage: dotnet run --project Tools/ConvertForkDatabase -- <fork folder> <empty output folder>

if (args.Length != 2) { Console.Error.WriteLine("Usage: ConvertForkDatabase <fork folder with System.db> <empty output folder>"); return 2; }
string source = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
if (!File.Exists(Path.Combine(source, "System.db"))) { Console.Error.WriteLine($"No System.db in {source}"); return 2; }
if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) { Console.Error.WriteLine($"The output folder {output} is not empty"); return 2; }
Directory.CreateDirectory(output);
foreach (string file in new[] { "System.db", "Users.db" })
    if (File.Exists(Path.Combine(source, file))) File.Copy(Path.Combine(source, file), Path.Combine(output, file));

Assembly[] assemblies = { typeof(ItemInfo).Assembly, typeof(AccountInfo).Assembly };
var session = new Session(SessionMode.Both, output + Path.DirectorySeparatorChar, Path.Combine(output, "Backup") + Path.DirectorySeparatorChar) { BackUp = false };
session.Initialize(assemblies);
Globals.CurrencyInfoList = session.GetCollection<CurrencyInfo>();

// Names the fork gave other names to (fork enum name -> fork value name -> this code's name).
var aliases = new Dictionary<string, Dictionary<string, string>>
{
    ["QuestIcon"] = new() { ["NewQuest"] = "New", ["QuestIncomplete"] = "Incomplete", ["QuestComplete"] = "Complete", ["NewRepeatable"] = "New", ["RepeatableComplete"] = "Complete" },
    ["ItemEffect"] = new() { ["Gold"] = "None" }, // gold is CurrencyInfo.DropItem here
    // Renamed upstream, same behaviour (fork-content audit, 2026-12-25).
    ["MagicType"] = new() { ["GreaterPoisonDust"] = "AugmentPoisonDust", ["TaoistCombatKick"] = "CombatKick", ["OathOfThePerished"] = "AugmentResurrection", ["AdvancedPotionMastery"] = "AugmentPotionMastery", ["Scarecrow"] = "CursedDoll" },
    ["MonsterFlag"] = new() { ["Sacrafice"] = "Sacrifice", ["Scarecrow"] = "CursedDoll" },
    ["PoisonType"] = new() { ["Infection"] = "Parasite" },
    ["SpellEffect"] = new() { ["MonsterFireWall"] = "FireWall" },
    ["MagicSchool"] = new() { ["WeaponSkills"] = "Active", ["Neutral"] = "None", ["Combat"] = "Physical" },
    // Monster looks the fork named differently (same library and frames as upstream's).
    ["MonsterImage"] = new()
    {
        ["WasHatchling"] = "WaspHatchling", ["IcySpiritSolider"] = "IcySpiritSoldier",
        ["Qinling05"] = "Terracotta1", ["Qinling06"] = "Terracotta2", ["Qinling07"] = "Terracotta3", ["Qinling08"] = "Terracotta4", ["Qinling09"] = "TerracottaSub", ["Qinling10"] = "TerracottaBoss",
        ["Haidi01"] = "SeaHorseCavalry", ["Haidi02"] = "Seamancer", ["Haidi03"] = "CoralStoneDuin", ["Haidi04"] = "Brachiopod", ["Haidi05"] = "GiantClam", ["Haidi06"] = "BlueMassif", ["Haidi07"] = "Mollusk",
        ["Zhangyu"] = "Kraken", ["Wolong2"] = "SDMob9",
    },
};
var changed = new Dictionary<string, int>();
var missing = new Dictionary<string, Dictionary<string, int>>();
var unknownValue = new Dictionary<string, Dictionary<long, int>>();
var kept = new Dictionary<string, Dictionary<long, int>>();

bool TryMap(Type enumType, long forkValue, out long value)
{
    value = forkValue;
    if (!ForkEnums.Names.TryGetValue(enumType.Name, out var names)) return true; // same numbers both sides
    if (names.TryGetValue(forkValue, out string name)) return TryName(enumType, name, out value);
    // A number the fork's source does not name: where both sides number their common names alike (ItemType, MagicType,
    // MonsterFlag...), the data came from a build with this code's numbers, so it is kept.
    if (SameNumbers(enumType, names)) { Count(kept, enumType.Name, forkValue); return true; }
    if (enumType.GetCustomAttribute<FlagsAttribute>() == null || forkValue == 0)
    {
        Count(unknownValue, enumType.Name, forkValue);
        return false;
    }
    long result = 0; // a combination of flags: each bit by name
    foreach (KeyValuePair<long, string> pair in names)
    {
        if (pair.Key == 0 || (forkValue & pair.Key) != pair.Key) continue;
        if (!TryName(enumType, pair.Value, out long b)) return false;
        result |= b;
    }
    value = result;
    return true;
}
// Numbered alike: nearly all names both sides have share the number (the fork-only names appended here, e.g. ItemType.Fabao
// 28 -> 38, differ by design). MonsterImage or SoundIndex, renumbered throughout, are not.
bool SameNumbers(Type enumType, Dictionary<long, string> names)
{
    int common = 0, same = 0;
    foreach (var n in names)
    {
        if (!Enum.TryParse(enumType, n.Value, false, out object v) || Enum.GetName(enumType, v) != n.Value) continue;
        common++;
        if (Convert.ToInt64(v) == n.Key) same++;
    }
    return common > 0 && same >= common * 0.9;
}
bool TryName(Type enumType, string name, out long value)
{
    value = 0;
    if (aliases.TryGetValue(enumType.Name, out var a) && a.TryGetValue(name, out string alias)) name = alias;
    if (Enum.TryParse(enumType, name, false, out object parsed) && Enum.GetName(enumType, parsed) == name) { value = Convert.ToInt64(parsed); return true; }
    if (!missing.TryGetValue(enumType.Name, out var m)) missing[enumType.Name] = m = new();
    m[name] = m.GetValueOrDefault(name) + 1;
    return false;
}
static string NameOf(string e, long v)
{
    Type t = typeof(MagicType).Assembly.GetType("Library." + e);
    return t == null ? "?" : Enum.GetName(t, Enum.ToObject(t, v)) ?? "?";
}
static void Count(Dictionary<string, Dictionary<long, int>> d, string e, long v)
{
    if (!d.TryGetValue(e, out var m)) d[e] = m = new();
    m[v] = m.GetValueOrDefault(v) + 1;
}

var types = assemblies.SelectMany(a => a.GetTypes()).Where(t => t.IsSubclassOf(typeof(DBObject)) && !t.IsAbstract).OrderBy(t => t.FullName).ToList();
foreach (Type type in types)
{
    var properties = new DBMapping(assemblies, type).Properties.Select(p => p.Property).Where(p => p != null && p.PropertyType.IsEnum && p.CanWrite).ToList();
    if (properties.Count == 0) continue;
    ADBCollection collection = session.GetCollection(type);
    if (collection.GetType().GetField("Binding")?.GetValue(collection) is not IEnumerable rows) continue;
    foreach (object row in rows)
        foreach (PropertyInfo p in properties)
        {
            long forkValue = Convert.ToInt64(p.GetValue(row));
            if (!TryMap(p.PropertyType, forkValue, out long value) || value == forkValue) continue;
            p.SetValue(row, Enum.ToObject(p.PropertyType, value));
            string key = $"{type.Name}.{p.Name}";
            changed[key] = changed.GetValueOrDefault(key) + 1;
        }
}

// Currencies.
var currencies = session.GetCollection<CurrencyInfo>();
var items = session.GetCollection<ItemInfo>();
long forkGold = ForkEnums.Names["ItemEffect"].First(x => x.Value == "Gold").Key;
// (ItemEffect was renumbered above: Gold became None; find the gold item by its name as the fork's data has it.)
ItemInfo goldItem = items.Binding.FirstOrDefault(i => i.ItemName == "Gold" || i.ItemName == "金币");
var added = new List<string>();
void AddCurrency(CurrencyType type, string name, string abbreviation, ItemInfo drop)
{
    if (currencies.Binding.Any(c => c.Type == type)) return;
    CurrencyInfo c = currencies.CreateNewObject();
    c.Type = type; c.Name = name; c.Abbreviation = abbreviation; c.Category = CurrencyCategory.Basic; c.DropItem = drop; c.ExchangeRate = 0;
    added.Add($"{type} ({name}{(drop != null ? ", drop item " + drop.ItemName : "")})");
}
AddCurrency(CurrencyType.Gold, "金币", "G", goldItem);
AddCurrency(CurrencyType.GameGold, "元宝", "GG", null);
AddCurrency(CurrencyType.HuntGold, "赏金", "HG", null);

session.RewriteAll();

Console.WriteLine($"Converted {source} -> {output}");
foreach (Type t in new[] { typeof(MapInfo), typeof(ItemInfo), typeof(MonsterInfo), typeof(NPCInfo), typeof(MagicInfo), typeof(DropInfo), typeof(RespawnInfo), typeof(QuestInfo), typeof(CurrencyInfo), typeof(AccountInfo), typeof(CharacterInfo) })
    Console.WriteLine($"  {t.Name,-16} {session.GetCollection(t).Count,8:N0}");
Console.WriteLine("Renumbered enum fields:");
foreach (var (k, n) in changed.OrderBy(x => x.Key)) Console.WriteLine($"  {k,-40} {n,7:N0}");
Console.WriteLine("Currencies added: " + (added.Count == 0 ? "none" : string.Join("; ", added)));
if (goldItem == null) Console.WriteLine("  WARNING: no gold item found (ItemName Gold / 金币): set CurrencyInfo Gold's DropItem in the web editor");
Console.WriteLine("Names this code does not have (values left as they were):");
foreach (var (e, m) in missing.OrderBy(x => x.Key)) Console.WriteLine($"  {e}: {string.Join(", ", m.OrderByDescending(x => x.Value).Select(x => $"{x.Key} x{x.Value}"))}");
foreach (var (e, m) in unknownValue.OrderBy(x => x.Key)) Console.WriteLine($"  {e}: unknown fork values {string.Join(", ", m.Select(x => $"{x.Key} x{x.Value}"))}");
Console.WriteLine("Numbers the fork's source does not name, kept (that enum is numbered alike):");
foreach (var (e, m) in kept.OrderBy(x => x.Key)) Console.WriteLine($"  {e}: {string.Join(", ", m.OrderBy(x => x.Key).Select(x => $"{x.Key}={NameOf(e, x.Key)} x{x.Value}"))}");
int problems = missing.Values.Sum(m => m.Count) + unknownValue.Count;
Console.WriteLine(problems == 0 ? "Result: every enum value converted" : $"Result: {problems} name(s)/enum(s) not converted, see above");
return problems == 0 ? 0 : 1;
