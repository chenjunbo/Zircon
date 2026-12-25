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
var parked = new Dictionary<string, Dictionary<long, int>>();
var inert = new Dictionary<string, Dictionary<long, int>>();
var removeRows = new List<DBObject>();
// Map music: the fork names 12 tunes (Caomiaocun 41 ... TaoyuanMusic 52) that its client has no sound file for, so they were
// silent there; kept as numbers they would play upstream's tunes 41/42 (login music), so they become no music.
var inertValue = new Dictionary<Type, object> { [typeof(ItemType)] = ItemType.Nothing, [typeof(ItemEffect)] = ItemEffect.None, [typeof(SoundIndex)] = SoundIndex.None };

bool TryMap(Type enumType, long forkValue, out long value)
{
    value = forkValue;
    if (!ForkEnums.Names.TryGetValue(enumType.Name, out var names)) return true; // same numbers both sides
    if (names.TryGetValue(forkValue, out string name)) return TryName(enumType, name, out value);
    // A number the fork's source does not name.
    if (enumType.GetCustomAttribute<FlagsAttribute>() == null || forkValue == 0)
    {
        // Where both sides number their common names alike (ItemType, MagicType, MonsterFlag...), the data came from a build
        // with this code's numbers. It is kept only while this code does not name that number either: otherwise a row the
        // fork had no logic for would turn into a real skill or item kind here.
        if (enumType != typeof(Stat) && SameNumbers(enumType, names) && Enum.GetName(enumType, Enum.ToObject(enumType, forkValue)) == null) { // a Stat nothing names breaks tooltips (GetDisplay)
            Count(kept, enumType.Name, forkValue); return true; }
        // Skills: the fork's unnamed skills (神力爆发 128, 混元掌 241, ...) had no logic there; parked on 9000 + number,
        // which nothing here names, so they stay inert (players keep them, they do nothing).
        if (enumType == typeof(MagicType) && SameNumbers(enumType, names)) { value = 9000 + forkValue; Count(parked, enumType.Name, forkValue); return true; }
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
    var mapped = new DBMapping(assemblies, type).Properties.Select(p => p.Property).Where(p => p != null && p.CanWrite).ToList();
    var properties = mapped.Where(p => p.PropertyType.IsEnum).ToList();
    // Stat lists saved inside a row (a buff's stats, a companion's level stats, a character's last stats): renumbered too.
    var statLists = mapped.Where(p => p.PropertyType == typeof(Stats)).ToList();
    if (properties.Count == 0 && statLists.Count == 0) continue;
    ADBCollection collection = session.GetCollection(type);
    if (collection.GetType().GetField("Binding")?.GetValue(collection) is not IEnumerable rows) continue;
    foreach (object row in rows)
    {
        foreach (PropertyInfo p in statLists)
        {
            if (p.GetValue(row) is not Stats stats || stats.Values.Count == 0) continue;
            var fresh = new Stats();
            bool differs = false;
            foreach (var (stat, amount) in stats.Values)
            {
                if (!TryMap(typeof(Stat), (long)stat, out long v)) { Count(inert, $"{type.Name}.{p.Name} stats removed", (long)stat); differs = true; continue; }
                if (v != (long)stat) differs = true;
                fresh[(Stat)v] += amount;
            }
            if (!differs) continue;
            p.SetValue(row, fresh);
            string key = $"{type.Name}.{p.Name} (stat list)";
            changed[key] = changed.GetValueOrDefault(key) + 1;
        }
        foreach (PropertyInfo p in properties)
        {
            long forkValue = Convert.ToInt64(p.GetValue(row));
            if (!TryMap(p.PropertyType, forkValue, out long value))
            {
                // Values the fork's source names nowhere or comments out (器魄/翅膀/飞升 item kinds 29-35, the 声望 item effect,
                // stats 10007+ such as 蕴灵等级): no logic there, so they become inert here.
                // A stat list row (ItemInfoStat, UserItemStat...) goes; a parameter elsewhere (an NPC check of a weapon's stat)
                // becomes Stat.None, which reads 0 as the unknown stat did in the fork.
                if (p.PropertyType == typeof(Stat) && type.Name.EndsWith("Stat")) { removeRows.Add((DBObject)row); Count(inert, $"{type.Name} rows removed, Stat", forkValue); }
                else if (p.PropertyType == typeof(Stat)) { p.SetValue(row, Stat.None); Count(inert, $"{type.Name}.{p.Name} -> None", forkValue); }
                else if (inertValue.TryGetValue(p.PropertyType, out object to)) { p.SetValue(row, to); Count(inert, $"{type.Name}.{p.Name} -> {to}", forkValue); }
                continue;
            }
            if (value == forkValue) continue;
            p.SetValue(row, Enum.ToObject(p.PropertyType, value));
            string key = $"{type.Name}.{p.Name}";
            changed[key] = changed.GetValueOrDefault(key) + 1;
        }
    }
}

foreach (DBObject row in removeRows) row.Delete();
// Handled above as inert: not problems.
foreach (string e in new[] { nameof(Stat), nameof(ItemType), nameof(ItemEffect), nameof(SoundIndex) }) { missing.Remove(e); unknownValue.Remove(e); }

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

// Account fields the fork kept elsewhere (AccountInfo's [MigrationProperty] Fork* fields hold what its Users.db had).
var userCurrencies = session.GetCollection<UserCurrency>();
int balances = 0, bans = 0, gmLevels = 0, forced = 0;
foreach (AccountInfo account in session.GetCollection<AccountInfo>().Binding)
{
    foreach (var (type, amount) in new[] { (CurrencyType.Gold, account.ForkGold), (CurrencyType.GameGold, (long)account.ForkGameGold), (CurrencyType.HuntGold, (long)account.ForkHuntGold) })
    {
        if (amount <= 0) continue;
        CurrencyInfo info = currencies.Binding.First(c => c.Type == type);
        UserCurrency uc = account.Currencies.FirstOrDefault(c => c.Info == info);
        if (uc == null) { uc = userCurrencies.CreateNewObject(); uc.Account = account; uc.Info = info; }
        uc.Amount += amount;
        balances++;
    }
    if (account.Banned && account.ForkExpiryDate > account.BanExpiry) { account.BanExpiry = account.ForkExpiryDate; bans++; }
    if (account.ForkIdentify > 0 && account.GMLevel == Server.Envir.Commands.GMLevel.None)
    {
        account.GMLevel = (Server.Envir.Commands.GMLevel)Math.Clamp(account.ForkIdentify, 0, (int)Server.Envir.Commands.GMLevel.SuperAdmin);
        gmLevels++;
    }
    if (account.ForkForceGuild && account.GuildMember != null && !account.GuildMember.Forced) { account.GuildMember.Forced = true; forced++; }
    if (account.ForkGlobalTime > account.GlobalShoutExpiry) account.GlobalShoutExpiry = account.ForkGlobalTime;
    // The fork's password hash is PBKDF2-SHA1; SEnvir.AccountPasswordMatch accepts it once and rehashes it.
    if (account.Password != null) account.LegacyPasswordHash = true;
}

// Slots that do not exist here: the fork's bag has 49 slots (here 48), a companion's 40 (here 30). Such an item goes to a
// free slot of the same bag, else the owner's bag, else account storage; an item that fits nowhere is reported.
int moved = 0; var stuck = new List<string>();
int FreeSlot(IEnumerable<UserItem> items, int size, Func<UserItem, bool> inGrid)
{
    var used = items.Where(inGrid).Select(i => i.Slot).ToHashSet();
    for (int s = 0; s < size; s++) if (!used.Contains(s)) return s;
    return -1;
}
bool ToStorage(UserItem item, AccountInfo account)
{
    if (account == null) return false;
    int s = FreeSlot(account.Items, account.StorageSize, i => true);
    if (s < 0) return false;
    item.Character = null; item.Companion = null; item.Account = account; item.Slot = s;
    return true;
}
foreach (UserItem item in session.GetCollection<UserItem>().Binding.ToList())
{
    if (item.Character != null && item.Slot >= Globals.InventorySize && item.Slot < Globals.EquipmentOffSet)
    {
        int s = FreeSlot(item.Character.Items, Globals.InventorySize, i => i.Slot < Globals.EquipmentOffSet && i != item);
        if (s >= 0) { item.Slot = s; moved++; }
        else if (ToStorage(item, item.Character.Account)) moved++;
        else stuck.Add($"{item.Info?.ItemName} ({item.Character.CharacterName} bag slot {item.Slot})");
    }
    else if (item.Companion != null && item.Slot >= Globals.CompanionInventorySize && item.Slot < Globals.EquipmentOffSet)
    {
        int s = FreeSlot(item.Companion.Items, Globals.CompanionInventorySize, i => i.Slot < Globals.EquipmentOffSet && i != item);
        CharacterInfo owner = item.Companion.Character;
        int b = s >= 0 || owner == null ? -1 : FreeSlot(owner.Items, Globals.InventorySize, i => i.Slot < Globals.EquipmentOffSet);
        if (s >= 0) { item.Slot = s; moved++; }
        else if (b >= 0) { item.Companion = null; item.Character = owner; item.Slot = b; moved++; }
        else if (ToStorage(item, item.Companion.Account)) moved++;
        else stuck.Add($"{item.Info?.ItemName} (companion bag slot {item.Slot})");
    }
}


session.RewriteAll();

Console.WriteLine($"Converted {source} -> {output}");
foreach (Type t in new[] { typeof(MapInfo), typeof(ItemInfo), typeof(MonsterInfo), typeof(NPCInfo), typeof(MagicInfo), typeof(DropInfo), typeof(RespawnInfo), typeof(QuestInfo), typeof(CurrencyInfo), typeof(AccountInfo), typeof(CharacterInfo) })
    Console.WriteLine($"  {t.Name,-16} {session.GetCollection(t).Count,8:N0}");
Console.WriteLine("Renumbered enum fields:");
foreach (var (k, n) in changed.OrderBy(x => x.Key)) Console.WriteLine($"  {k,-40} {n,7:N0}");
Console.WriteLine("Currencies added: " + (added.Count == 0 ? "none" : string.Join("; ", added)));
Console.WriteLine($"Accounts: {balances} balance(s) moved to currencies, {bans} ban end(s), {gmLevels} GM level(s), {forced} forced guild member(s); "
                  + "fork passwords are accepted at the next game login and rehashed (log in to the game once before the web admin)");
Console.WriteLine($"Items in bag slots this code does not have: {moved} moved" + (stuck.Count == 0 ? "" : $", {stuck.Count} with no free slot left where they were: " + string.Join("; ", stuck)));
Console.WriteLine("Fork fields with no place here (dropped): account/character TotalPlaySeconds (play time), UserMagic.Cooldown (skill cooldowns start over), "
                  + "AccountInfo.RealPassword (the fork client's MD5 login, not used by this client), ShengWang / CanXuanfengZhan / CanXuanlonghuansha");
var dropped = session.UnloadedTables.Distinct().ToList();
Console.WriteLine("Tables this code has no place for (dropped): " + (dropped.Count == 0 ? "none" : string.Join(", ", dropped)));
if (goldItem == null) Console.WriteLine("  WARNING: no gold item found (ItemName Gold / 金币): set CurrencyInfo Gold's DropItem in the web editor");
Console.WriteLine("Names this code does not have (values left as they were):");
foreach (var (e, m) in missing.OrderBy(x => x.Key)) Console.WriteLine($"  {e}: {string.Join(", ", m.OrderByDescending(x => x.Value).Select(x => $"{x.Key} x{x.Value}"))}");
foreach (var (e, m) in unknownValue.OrderBy(x => x.Key)) Console.WriteLine($"  {e}: unknown fork values {string.Join(", ", m.Select(x => $"{x.Key} x{x.Value}"))}");
Console.WriteLine("Values with no logic in the fork's source, made inert (fork value x rows):");
foreach (var (e, m) in inert.OrderBy(x => x.Key)) Console.WriteLine($"  {e}: {string.Join(", ", m.OrderBy(x => x.Key).Select(x => $"{x.Key} x{x.Value}"))}");
Console.WriteLine("Skills the fork does not name and had no logic for, parked on 9000 + number (inert):");
foreach (var (e, m) in parked.OrderBy(x => x.Key)) Console.WriteLine($"  {e}: {string.Join(", ", m.OrderBy(x => x.Key).Select(x => $"{x.Key} -> {9000 + x.Key} x{x.Value}"))}");
Console.WriteLine("Numbers the fork's source does not name, kept (that enum is numbered alike, and nothing here names them):");
foreach (var (e, m) in kept.OrderBy(x => x.Key)) Console.WriteLine($"  {e}: {string.Join(", ", m.OrderBy(x => x.Key).Select(x => $"{x.Key}={NameOf(e, x.Key)} x{x.Value}"))}");
int problems = missing.Values.Sum(m => m.Count) + unknownValue.Count;
Console.WriteLine(problems == 0 ? "Result: every enum value converted" : $"Result: {problems} name(s)/enum(s) not converted, see above");
return problems == 0 ? 0 : 1;
