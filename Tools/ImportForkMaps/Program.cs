// Tools/ImportForkMaps: copies whole map groups (maps, regions, monster spawns, safe zones, guards, mines and the movements
// in and out of them) from the fork's database, converted by Tools/ConvertForkDatabase, into another System.db.
//
//   dotnet run --project Tools/ImportForkMaps -- <fork db folder> <target db folder> <out folder> <names-zh.json> <map files>
//
//   <map files>  comma-separated map file names, for example D4301,D4302 (the whole group: movements between two listed
//                maps are copied, a movement to or from a map that is not listed only if that map is in the target)
//
// Neither input is changed: the target System.db is copied to <out folder> (which must be empty) and the import is written
// there. Copy it over the server's Database\System.db while the server is stopped.
//
// Rules:
// - A map that the target already has (same file name) gets the fork's settings; its regions are matched by description.
//   The spawns of every imported region are replaced by the fork's; safe zones, guards and mines are added only where the
//   target has none, movements only where the target has no movement between the same two regions.
// - Monsters: the target's monster of the same name is used; a Chinese fork name is also looked up in names-zh.json (the
//   web admin's dictionary, official English name -> Chinese), and used when exactly one target monster has that name.
//   Otherwise the fork's monster is added, with its stats and the drops whose item the target has (matched the same way).
// - Items (drops, movement requirements, mines) are matched the same way; a drop whose item the target lacks is left out.
// - NPCs are not copied (their pages are scripts tied to the fork's other data); the report lists them.
using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Library;
using Library.SystemModels;
using MirDB;
using Server.DBModels;

if (args.Length != 5)
{
    Console.Error.WriteLine("usage: ImportForkMaps <fork db folder> <target db folder> <out folder> <names-zh.json> <map files>");
    return 2;
}

string forkDir = Path.GetFullPath(args[0]), targetDir = Path.GetFullPath(args[1]), outDir = Path.GetFullPath(args[2]);
string namesPath = Path.GetFullPath(args[3]);
string[] mapFiles = args[4].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
foreach (string dir in new[] { forkDir, targetDir })
    if (!File.Exists(Path.Combine(dir, "System.db"))) { Console.Error.WriteLine($"No System.db in {dir}"); return 2; }
if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any()) { Console.Error.WriteLine($"The output folder {outDir} is not empty"); return 2; }
if (mapFiles.Length == 0) { Console.Error.WriteLine("No map files given"); return 2; }

Assembly[] assemblies = { typeof(ItemInfo).Assembly, typeof(AccountInfo).Assembly };

// The fork database is read from a throw-away copy, so nothing can write to the original.
string forkCopy = Path.Combine(Path.GetTempPath(), "ZirconForkMaps-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(forkCopy);
File.Copy(Path.Combine(forkDir, "System.db"), Path.Combine(forkCopy, "System.db"));
Directory.CreateDirectory(outDir);
File.Copy(Path.Combine(targetDir, "System.db"), Path.Combine(outDir, "System.db"));

var fork = new Session(SessionMode.System, forkCopy + Path.DirectorySeparatorChar, Path.Combine(forkCopy, "Backup") + Path.DirectorySeparatorChar) { BackUp = false };
fork.Initialize(assemblies);
var target = new Session(SessionMode.System, outDir + Path.DirectorySeparatorChar, Path.Combine(outDir, "Backup") + Path.DirectorySeparatorChar) { BackUp = false };
target.Initialize(assemblies);
Globals.CurrencyInfoList = target.GetCollection<CurrencyInfo>();

// Chinese name -> the target's English names (names-zh.json maps English -> Chinese).
var zhToEn = new Dictionary<string, Dictionary<string, List<string>>>();
using (JsonDocument names = JsonDocument.Parse(File.ReadAllText(namesPath)))
    foreach (string section in new[] { "item", "monster" })
    {
        var map = zhToEn[section] = new Dictionary<string, List<string>>();
        if (!names.RootElement.TryGetProperty(section, out JsonElement s)) continue;
        foreach (JsonProperty p in s.EnumerateObject())
        {
            string zh = p.Value.GetString();
            if (string.IsNullOrEmpty(zh)) continue;
            if (!map.TryGetValue(zh, out var list)) map[zh] = list = new List<string>();
            list.Add(p.Name);
        }
    }

var notes = new List<string>();
var dropped = new Dictionary<string, int>();
void Dropped(string what) => dropped[what] = dropped.GetValueOrDefault(what) + 1;

var targetMaps = target.GetCollection<MapInfo>();
var targetRegions = target.GetCollection<MapRegion>();
var targetMonsters = target.GetCollection<MonsterInfo>();
var targetItems = target.GetCollection<ItemInfo>();

var mapMap = new Dictionary<MapInfo, MapInfo>();
var regionMap = new Dictionary<MapRegion, MapRegion>();
var monsterMap = new Dictionary<MonsterInfo, MonsterInfo>();
var itemMap = new Dictionary<ItemInfo, ItemInfo>();
var respawnMap = new Dictionary<RespawnInfo, RespawnInfo>();
int monstersAdded = 0, monstersMatched = 0, dropsAdded = 0, dropsLeftOut = 0;

T ByName<T>(DBCollection<T> collection, Func<T, string> name, string section, string forkName) where T : DBObject, new()
{
    T exact = collection.Binding.FirstOrDefault(x => name(x) == forkName);
    if (exact != null) return exact;
    if (zhToEn[section].TryGetValue(forkName, out var english))
    {
        var found = collection.Binding.Where(x => english.Contains(name(x))).ToList();
        if (found.Count == 1) return found[0];
    }
    return null;
}

ItemInfo MapItem(ItemInfo f)
{
    if (f == null) return null;
    if (itemMap.TryGetValue(f, out var t)) return t;
    return itemMap[f] = ByName(targetItems, x => x.ItemName, "item", f.ItemName);
}

MonsterInfo MapMonster(MonsterInfo f)
{
    if (f == null) return null;
    if (monsterMap.TryGetValue(f, out var t)) return t;
    t = ByName(targetMonsters, x => x.MonsterName, "monster", f.MonsterName);
    if (t != null) { monstersMatched++; notes.Add($"monster {f.MonsterName} -> target's {t.MonsterName}"); return monsterMap[f] = t; }

    t = targetMonsters.CreateNewObject();
    monsterMap[f] = t; // before copying, so the monster's own lists can refer back to it
    Copy(f, t);
    foreach (MonsterInfoStat s in f.MonsterInfoStats.ToList())
        Copy(s, target.GetCollection<MonsterInfoStat>().CreateNewObject());
    foreach (DropInfo d in f.Drops.ToList())
    {
        if (MapItem(d.Item) == null) { dropsLeftOut++; Dropped($"drop item {d.Item?.ItemName}"); continue; }
        Copy(d, target.GetCollection<DropInfo>().CreateNewObject());
        dropsAdded++;
    }
    monstersAdded++;
    notes.Add($"monster {f.MonsterName} added ({f.Image}, level {f.Level})");
    return t;
}

MapRegion FindRegion(MapRegion f)
{
    if (f == null) return null;
    if (regionMap.TryGetValue(f, out var t)) return t;
    MapInfo map = Ref(f.Map) as MapInfo;
    if (map == null) return null;
    t = map.Regions.FirstOrDefault(x => x.Description == f.Description);
    if (t == null)
    {
        t = targetRegions.CreateNewObject();
        regionMap[f] = t;
        Copy(f, t);
        notes.Add($"region added on {map.FileName}: {f.Description}");
    }
    return regionMap[f] = t;
}

DBObject Ref(DBObject f)
{
    switch (f)
    {
        case null: return null;
        case MapInfo m:
            if (mapMap.TryGetValue(m, out var tm)) return tm;
            return targetMaps.Binding.FirstOrDefault(x => string.Equals(x.FileName, m.FileName, StringComparison.OrdinalIgnoreCase));
        case MapRegion r: return FindRegion(r);
        case MonsterInfo mon: return MapMonster(mon);
        case ItemInfo item:
            var ti = MapItem(item);
            if (ti == null) Dropped($"item {item.ItemName}");
            return ti;
        case RespawnInfo sp: return respawnMap.GetValueOrDefault(sp);
        default:
            Dropped(f.GetType().Name);
            return null;
    }
}

void Copy(DBObject src, DBObject dst)
{
    foreach (DBValue v in new DBMapping(assemblies, src.GetType()).Properties)
    {
        PropertyInfo p = v.Property;
        if (p.Name == nameof(DBObject.Index) || p.SetMethod == null || !p.SetMethod.IsPublic) continue;
        object value = p.GetValue(src);
        if (typeof(DBObject).IsAssignableFrom(p.PropertyType)) value = Ref((DBObject)value);
        else if (value is BitArray bits) value = new BitArray(bits);
        else if (value is Array array) value = array.Clone();
        p.SetValue(dst, value);
    }
}

// 1. Maps: create the missing ones first, so maps can refer to each other (ReconnectMap).
var forkMaps = fork.GetCollection<MapInfo>().Binding;
var groupFork = new List<MapInfo>();
foreach (string file in mapFiles)
{
    MapInfo f = forkMaps.FirstOrDefault(x => string.Equals(x.FileName, file, StringComparison.OrdinalIgnoreCase));
    if (f == null)
    {
        Console.Error.WriteLine($"The fork has no map {file}");
        Directory.Delete(outDir, true); // it was empty: nothing of the target is left half done
        Directory.Delete(forkCopy, true);
        return 1;
    }
    MapInfo t = targetMaps.Binding.FirstOrDefault(x => string.Equals(x.FileName, file, StringComparison.OrdinalIgnoreCase));
    notes.Add(t == null ? $"map {file} {f.Description}: added" : $"map {file} {f.Description}: target had it ('{t.Description}', {t.Regions.Count} regions), settings replaced");
    mapMap[f] = t ?? targetMaps.CreateNewObject();
    groupFork.Add(f);
}
foreach (MapInfo f in groupFork)
{
    MapInfo t = mapMap[f];
    Copy(f, t);
    foreach (MapInfoStat s in t.BuffStats.ToList()) s.Delete();
    foreach (MapInfoStat s in f.BuffStats.ToList()) Copy(s, target.GetCollection<MapInfoStat>().CreateNewObject());
    if (t.Guards.Count == 0)
        foreach (GuardInfo g in f.Guards.ToList()) Copy(g, target.GetCollection<GuardInfo>().CreateNewObject());
}

// 2. Regions of the listed maps.
foreach (MapInfo f in groupFork)
    foreach (MapRegion r in f.Regions.ToList())
        FindRegion(r);
// Copy the fork's region shape over a region the target already had.
foreach (MapInfo f in groupFork)
    foreach (MapRegion r in f.Regions.ToList())
        Copy(r, regionMap[r]);

// 3. Spawns: replaced on every imported region.
int spawnsRemoved = 0, spawnsAdded = 0, safeZones = 0, mines = 0;
foreach (MapInfo f in groupFork)
    foreach (MapRegion r in f.Regions.ToList())
    {
        MapRegion t = regionMap[r];
        foreach (RespawnInfo old in t.Respawns.ToList()) { old.Delete(); spawnsRemoved++; }
        foreach (RespawnInfo sp in r.Respawns.ToList())
        {
            if (sp.Monster == null) { Dropped("spawn without monster"); continue; }
            var n = target.GetCollection<RespawnInfo>().CreateNewObject();
            respawnMap[sp] = n;
            Copy(sp, n);
            spawnsAdded++;
        }
    }

// 4. Safe zones and mines, where the target has none.
foreach (MapInfo f in groupFork)
{
    foreach (MapRegion r in f.Regions.ToList())
        if (regionMap[r].SafeZones.Count == 0)
            foreach (SafeZoneInfo z in r.SafeZones.ToList()) { Copy(z, target.GetCollection<SafeZoneInfo>().CreateNewObject()); safeZones++; }
    if (mapMap[f].Mining.Count == 0)
        foreach (MineInfo m in f.Mining.ToList()) { Copy(m, target.GetCollection<MineInfo>().CreateNewObject()); mines++; }
}

// 5. Movements in, out of and inside the group.
var group = new HashSet<MapInfo>(groupFork);
int moves = 0, movesIn = 0, movesOut = 0, movesKept = 0;
foreach (MovementInfo mv in fork.GetCollection<MovementInfo>().Binding.ToList())
{
    bool fromGroup = mv.SourceRegion?.Map != null && group.Contains(mv.SourceRegion.Map);
    bool toGroup = mv.DestinationRegion?.Map != null && group.Contains(mv.DestinationRegion.Map);
    if (!fromGroup && !toGroup) continue;
    MapRegion src = FindRegion(mv.SourceRegion), dst = FindRegion(mv.DestinationRegion);
    string name = $"{mv.SourceRegion?.Map?.FileName} {mv.SourceRegion?.Description} -> {mv.DestinationRegion?.Map?.FileName} {mv.DestinationRegion?.Description}";
    if (mv.SourceRegion == null || mv.DestinationRegion == null) { notes.Add($"movement left out (no source or destination region in the fork): {name}"); continue; }
    if (src == null || dst == null) { notes.Add($"movement left out (map not in the target): {name}"); continue; }
    if (src.SourceMovements.Any(x => x.DestinationRegion == dst)) { movesKept++; continue; }
    Copy(mv, target.GetCollection<MovementInfo>().CreateNewObject());
    notes.Add($"movement{(fromGroup ? toGroup ? "" : " out" : " in")}: {name}");
    moves++;
    if (!fromGroup) movesIn++;
    if (!toGroup) movesOut++;
}

// 6. NPCs: listed only.
foreach (MapInfo f in groupFork)
    foreach (MapRegion r in f.Regions)
        foreach (NPCInfo npc in r.NPCs)
            notes.Add($"npc not copied: {f.FileName} {npc.NPCName} ({r.Description})");

// 7. NPC teleports into the group (NPC pages are not copied): listed, so a way in can be made by hand.
var pageOwners = new Dictionary<NPCPage, List<string>>();
foreach (NPCInfo npc in fork.GetCollection<NPCInfo>().Binding)
{
    // Pages reachable from the NPC's first page through its buttons.
    var seen = new HashSet<NPCPage>();
    var todo = new Stack<NPCPage>();
    if (npc.EntryPage != null) todo.Push(npc.EntryPage);
    while (todo.Count > 0)
    {
        NPCPage page = todo.Pop();
        if (!seen.Add(page)) continue;
        if (!pageOwners.TryGetValue(page, out var owners)) pageOwners[page] = owners = new List<string>();
        owners.Add($"{npc.NPCName} ({npc.Region?.Map?.FileName})");
        foreach (NPCButton b in page.Buttons) if (b.DestinationPage != null) todo.Push(b.DestinationPage);
        if (page.SuccessPage != null) todo.Push(page.SuccessPage);
    }
}
foreach (NPCAction a in fork.GetCollection<NPCAction>().Binding)
    if (a.MapParameter1 != null && group.Contains(a.MapParameter1))
        notes.Add($"npc teleport not copied: {a.ActionType} to {a.MapParameter1.FileName} ({a.IntParameter1},{a.IntParameter2}) on page '{a.Page?.Description}' of " +
                  (a.Page != null && pageOwners.TryGetValue(a.Page, out var who) ? string.Join(", ", who.Distinct()) : "no NPC"));

foreach (string n in notes) Console.WriteLine("  " + n);
Console.WriteLine($"maps {groupFork.Count}, regions {regionMap.Count}, spawns {spawnsAdded} (replaced {spawnsRemoved}), safe zones {safeZones}, mines {mines}");
Console.WriteLine($"movements {moves} (into the group {movesIn}, out of it {movesOut}, already there {movesKept})");
Console.WriteLine($"monsters: target's {monstersMatched}, added {monstersAdded}; drops added {dropsAdded}, left out {dropsLeftOut} (item missing)");
foreach (var d in dropped.OrderByDescending(x => x.Value)) Console.WriteLine($"  left out: {d.Key} x{d.Value}");
if (movesIn == 0) Console.WriteLine("WARNING: no movement leads into the group from a map the target has");

target.Save(true);

// Check: open what was written again and compare it with the fork.
var check = new Session(SessionMode.System, outDir + Path.DirectorySeparatorChar, Path.Combine(outDir, "Backup") + Path.DirectorySeparatorChar) { BackUp = false };
check.Initialize(assemblies);
int problems = 0;
var checkMaps = check.GetCollection<MapInfo>().Binding;
foreach (MapInfo f in groupFork)
{
    MapInfo t = checkMaps.FirstOrDefault(x => string.Equals(x.FileName, f.FileName, StringComparison.OrdinalIgnoreCase));
    if (t == null) { Console.WriteLine($"CHECK: map {f.FileName} missing"); problems++; continue; }
    if (t.Description != f.Description) { Console.WriteLine($"CHECK: map {f.FileName} description {t.Description}"); problems++; }
    foreach (MapRegion r in f.Regions)
    {
        MapRegion tr = t.Regions.FirstOrDefault(x => x.Description == r.Description);
        if (tr == null) { Console.WriteLine($"CHECK: region {f.FileName} {r.Description} missing"); problems++; continue; }
        if (Cells(tr) != Cells(r)) { Console.WriteLine($"CHECK: region {f.FileName} {r.Description} has {Cells(tr)} cells, the fork {Cells(r)}"); problems++; }
        var want = r.Respawns.Where(x => x.Monster != null).Select(x => (monsterMap[x.Monster].MonsterName, x.Count)).OrderBy(x => x).ToList();
        var got = tr.Respawns.Select(x => (x.Monster?.MonsterName, x.Count)).OrderBy(x => x).ToList();
        if (!want.SequenceEqual(got)) { Console.WriteLine($"CHECK: spawns of {f.FileName} {r.Description} differ"); problems++; }
    }
}
static int Cells(MapRegion r) => (r.PointRegion?.Length ?? 0) + (r.BitRegion?.Cast<bool>().Count(x => x) ?? 0);
foreach (MovementInfo mv in check.GetCollection<MovementInfo>().Binding)
    if (mv.SourceRegion?.Map == null || mv.DestinationRegion?.Map == null) { Console.WriteLine($"CHECK: movement {mv.Index} has no source or destination"); problems++; }
Console.WriteLine(problems == 0 ? "Check: the written database has every map, region and spawn of the group" : $"Check: {problems} problem(s)");

Directory.Delete(forkCopy, true);
Console.WriteLine($"Written: {Path.Combine(outDir, "System.db")}");
return problems == 0 ? 0 : 1;
