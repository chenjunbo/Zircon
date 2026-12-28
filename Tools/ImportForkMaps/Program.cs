// Tools/ImportForkMaps: copies whole map groups (maps, regions, monster spawns, safe zones, guards, mines and the movements
// in and out of them) from the fork's database, converted by Tools/ConvertForkDatabase, into another System.db.
//
//   dotnet run --project Tools/ImportForkMaps -- <fork db folder> <target db folder> <out folder> <names-zh.json> <map files>
//
//                [--add-items] [--link <map>:<x>:<y>=<map>:<region>]...
//
//   <map files>  comma-separated map file names, for example D4301,D4302 (the whole group: movements between two listed
//                maps are copied, a movement to or from a map that is not listed only if that map is in the target)
//   --add-items  an item the target lacks is added from the fork (with its stats and its set), instead of leaving the
//                drop out
//   --link       adds a way in the fork does not have: stepping on cell x,y of the first map moves to the named region
//                of the second (for example 20:120:80=ID1_001:奔马岛到桃花源前庭出口). The cell gets a one-cell region
//                and a cave icon on the minimap.
//
// Neither input is changed: the target System.db is copied to <out folder> (which must be empty) and the import is written
// there. Copy it over the server's Database\System.db while the server is stopped.
//
// Rules:
// - A map that the target already has (same file name) gets the fork's settings, keeping its own file name spelling and the
//   references the import cannot map (an instance, ...). Regions are matched one to one: same name and cells, then same
//   cells (the target's name may be a translation), then same name.
// - The spawns of every imported region are replaced by the fork's, except spawns that other rows still point at (a door
//   that needs a boss kill, MovementInfo.NeedSpawn). Safe zones, guards and mines are added only where the target has none
//   (a mine only if its ore is there). A movement is added only where the target has no movement between the same two
//   regions with the same requirements, and is left out when a requirement (item, spawn, instance) cannot be mapped, or
//   when the map at its other end is an empty placeholder (no regions) in the target.
// - Monsters: the target's monster with the same row number and look is used (the converted fork database keeps the
//   official rows' numbers), else the one of the same name, else a Chinese fork name is looked up in names-zh.json (the
//   web admin's dictionary, official English name -> Chinese) and used when exactly one target monster has that name.
//   Otherwise the fork's monster is added, with its stats and the drops whose item the target has (matched the same way).
// - Items (drops, movement requirements, mines) are matched the same way (row number, type, look and shape first); a drop
//   whose item the target lacks is left out, or with --add-items the fork's item is added (a set by the same name is
//   reused, otherwise the fork's set is added).
// - Afterwards the written database is opened again and checked against the fork and against the target's movements
//   before the import; if anything is off it is renamed System.db.failed and the exit code is 1.
// - NPCs are not copied (their pages are scripts tied to the fork's other data); the report lists them.
using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Library;
using Library.SystemModels;
using MirDB;
using Server.DBModels;

bool addItems = false;
var links = new List<string>();
for (int a = 5; a < args.Length; a++)
{
    if (args[a] == "--add-items") addItems = true;
    else if (args[a] == "--link" && a + 1 < args.Length) links.Add(args[++a]);
    else { args = Array.Empty<string>(); break; }
}
var linkSpecs = new List<(string Text, string SrcMap, int X, int Y, string DstMap, string DstRegion)>();
foreach (string link in links)
{
    var lm = Regex.Match(link, @"^(?<sm>[^:=]+):(?<x>\d{1,4}):(?<y>\d{1,4})=(?<dm>[^:=]+):(?<dr>.+)$");
    if (!lm.Success) { Console.Error.WriteLine($"Bad --link {link} (want <map>:<x>:<y>=<map>:<region>)"); return 2; }
    linkSpecs.Add((link, lm.Groups["sm"].Value, int.Parse(lm.Groups["x"].Value), int.Parse(lm.Groups["y"].Value), lm.Groups["dm"].Value, lm.Groups["dr"].Value));
}
if (args.Length < 5)
{
    Console.Error.WriteLine("usage: ImportForkMaps <fork db folder> <target db folder> <out folder> <names-zh.json> <map files> [--add-items] [--link <map>:<x>:<y>=<map>:<region>]...");
    return 2;
}

string forkDir = Path.GetFullPath(args[0]), targetDir = Path.GetFullPath(args[1]), outDir = Path.GetFullPath(args[2]);
string namesPath = Path.GetFullPath(args[3]);
string[] mapFiles = args[4].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
foreach (string dir in new[] { forkDir, targetDir })
    if (!File.Exists(Path.Combine(dir, "System.db"))) { Console.Error.WriteLine($"No System.db in {dir}"); return 2; }
if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any()) { Console.Error.WriteLine($"The output folder {outDir} is not empty"); return 2; }
if (mapFiles.Length == 0) { Console.Error.WriteLine("No map files given"); return 2; }

Assembly[] assemblies = { typeof(ItemInfo).Assembly, typeof(AccountInfo).Assembly };

// The fork database is read from a throw-away copy, so nothing can write to the original.
string forkCopy = Path.Combine(Path.GetTempPath(), "ZirconForkMaps-" + Guid.NewGuid().ToString("N"));

// A failure from here on leaves nothing behind: the output folder was empty and the fork copy is ours.
bool finished = false;
void CleanUp()
{
    if (finished) return;
    try { Directory.Delete(outDir, true); } catch { }
    try { Directory.Delete(forkCopy, true); } catch { }
}
AppDomain.CurrentDomain.UnhandledException += (_, e) => { Console.Error.WriteLine($"Import failed: {e.ExceptionObject}"); CleanUp(); };
Console.CancelKeyPress += (_, _) => { Console.Error.WriteLine("Import stopped"); CleanUp(); };

Directory.CreateDirectory(forkCopy);
File.Copy(Path.Combine(forkDir, "System.db"), Path.Combine(forkCopy, "System.db"));
Directory.CreateDirectory(outDir);
File.Copy(Path.Combine(targetDir, "System.db"), Path.Combine(outDir, "System.db"));

var fork = new Session(SessionMode.System, forkCopy + Path.DirectorySeparatorChar, Path.Combine(forkCopy, "Backup") + Path.DirectorySeparatorChar) { BackUp = false };
fork.Initialize(assemblies);
var target = new Session(SessionMode.System, outDir + Path.DirectorySeparatorChar, Path.Combine(outDir, "Backup") + Path.DirectorySeparatorChar) { BackUp = false };
target.Initialize(assemblies);
Globals.CurrencyInfoList = target.GetCollection<CurrencyInfo>();

int Fail(string message, int code)
{
    Console.Error.WriteLine(message);
    CleanUp();
    return code;
}

// Every row of the target that points at an object of this type through a plain reference (not a list it belongs to).
var referrers = new Dictionary<Type, List<(Type Owner, PropertyInfo Property)>>();
List<(Type Owner, PropertyInfo Property)> ReferrersOf(Type type)
{
    if (referrers.TryGetValue(type, out var list)) return list;
    list = new();
    foreach (Type owner in assemblies.SelectMany(a => a.GetTypes()).Where(t => t.IsSubclassOf(typeof(DBObject)) && !t.IsAbstract && t.GetCustomAttribute<UserObjectAttribute>() == null))
        foreach (DBValue v in new DBMapping(assemblies, owner).Properties)
            if (v.Property.PropertyType == type) list.Add((owner, v.Property));
    return referrers[type] = list;
}
IEnumerable<DBObject> Rows(Session session, Type type)
{
    object collection = typeof(Session).GetMethod(nameof(Session.GetCollection), Type.EmptyTypes)!.MakeGenericMethod(type).Invoke(session, null);
    return ((IEnumerable)collection!.GetType().GetField("Binding")!.GetValue(collection)!).Cast<DBObject>();
}
List<string> ReferencedBy(DBObject obj)
{
    var found = new List<string>();
    foreach (var (owner, property) in ReferrersOf(obj.GetType()))
        foreach (DBObject row in Rows(target, owner))
            if (ReferenceEquals(property.GetValue(row), obj)) found.Add($"{owner.Name} {row.Index}.{property.Name}");
    return found;
}

// What the target's movements require before the import, to check afterwards that no requirement was lost.
var requirementsBefore = target.GetCollection<MovementInfo>().Binding
    .Select(m => (m.Index, Item: m.NeedItem != null, Spawn: m.NeedSpawn != null, Instance: m.NeedInstance != null)).ToList();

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
var setMap = new Dictionary<SetInfo, SetInfo>();
var addedItems = new HashSet<ItemInfo>();
var addedMonsters = new HashSet<MonsterInfo>();
var emptyBefore = targetMaps.Binding.Where(x => x.Regions.Count == 0).ToHashSet(); // placeholder maps, before this run adds regions
var existing = new HashSet<DBObject>(); // target rows the import changes (rather than adds): unmapped references keep their value
int monstersAdded = 0, monstersMatched = 0, dropsAdded = 0, dropsLeftOut = 0, itemsAdded = 0, setsAdded = 0;

T ByName<T>(DBCollection<T> collection, Func<T, string> name, string section, string forkName, Func<T, bool> fits = null) where T : DBObject, new()
{
    fits ??= _ => true;
    T exact = collection.Binding.FirstOrDefault(x => name(x) == forkName && fits(x));
    if (exact != null) return exact;
    if (zhToEn[section].TryGetValue(forkName, out var english))
    {
        var found = collection.Binding.Where(x => english.Contains(name(x)) && fits(x)).ToList();
        if (found.Count == 1) return found[0];
    }
    return null;
}

ItemInfo MapItem(ItemInfo f)
{
    if (f == null) return null;
    if (itemMap.TryGetValue(f, out var t)) return t;
    t = targetItems.Binding.FirstOrDefault(x => x.Index == f.Index && x.ItemType == f.ItemType && x.Image == f.Image && x.Shape == f.Shape)
        ?? ByName(targetItems, x => x.ItemName, "item", f.ItemName, x => x.ItemType == f.ItemType);
    if (t != null || !addItems) return itemMap[f] = t;

    t = targetItems.CreateNewObject();
    itemMap[f] = t;
    Copy(f, t);
    foreach (ItemInfoStat s in f.ItemStats.ToList())
        Copy(s, target.GetCollection<ItemInfoStat>().CreateNewObject());
    itemsAdded++;
    addedItems.Add(t);
    notes.Add($"item {f.ItemName} added ({f.ItemType})");
    return t;
}

SetInfo MapSet(SetInfo f)
{
    if (f == null) return null;
    if (setMap.TryGetValue(f, out var t)) return t;
    var sets = target.GetCollection<SetInfo>();
    t = sets.Binding.FirstOrDefault(x => x.SetName == f.SetName)
        ?? sets.Binding.FirstOrDefault(x => x.Index == f.Index && SetStatsKey(x) == SetStatsKey(f)); // same row and bonuses, name translated
    if (t != null) return setMap[f] = t;
    t = sets.CreateNewObject();
    setMap[f] = t;
    Copy(f, t);
    foreach (SetInfoStat s in f.SetStats.ToList())
        Copy(s, target.GetCollection<SetInfoStat>().CreateNewObject());
    setsAdded++;
    notes.Add($"set {f.SetName} added");
    return t;
}

MonsterInfo MapMonster(MonsterInfo f)
{
    if (f == null) return null;
    if (monsterMap.TryGetValue(f, out var t)) return t;
    t = targetMonsters.Binding.FirstOrDefault(x => x.Index == f.Index && x.Image == f.Image)
        ?? ByName(targetMonsters, x => x.MonsterName, "monster", f.MonsterName);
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
    addedMonsters.Add(t);
    notes.Add($"monster {f.MonsterName} added ({f.Image}, level {f.Level})");
    return t;
}

MapRegion FindRegion(MapRegion f)
{
    if (f == null) return null;
    if (regionMap.TryGetValue(f, out var t)) return t;
    MapInfo map = Ref(f.Map) as MapInfo;
    if (map == null) return null;
    var claimed = regionMap.Values.ToHashSet();
    var free = map.Regions.Where(x => !claimed.Contains(x)).OrderBy(x => x.Index).ToList();
    // Same cells and name, then same cells (the target's name may be a translation), then same name.
    t = free.FirstOrDefault(x => x.Description == f.Description && SameShape(x, f))
        ?? free.FirstOrDefault(x => SameShape(x, f))
        ?? free.FirstOrDefault(x => x.Description == f.Description);
    if (t == null)
    {
        t = targetRegions.CreateNewObject();
        regionMap[f] = t;
        Copy(f, t);
        notes.Add($"region added on {map.FileName}: {f.Description}" + (mapMap.ContainsValue(map) ? "" : " (map outside the group)"));
    }
    else
    {
        existing.Add(t);
        if (t.Description != f.Description) notes.Add($"region {map.FileName} '{t.Description}' matched to the fork's '{f.Description}' by its cells");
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
        case SetInfo set: return MapSet(set);
        default:
            Dropped(f.GetType().Name);
            return null;
    }
}

static string SetStatsKey(SetInfo set) =>
    string.Join(";", set.SetStats.Select(x => $"{x.Stat}:{x.Amount}:{x.Class}").OrderBy(x => x));

static bool SameShape(MapRegion a, MapRegion b) =>
    a.Size == b.Size &&
    (a.PointRegion ?? Array.Empty<System.Drawing.Point>()).SequenceEqual(b.PointRegion ?? Array.Empty<System.Drawing.Point>()) &&
    (a.BitRegion?.Cast<bool>() ?? Enumerable.Empty<bool>()).SequenceEqual(b.BitRegion?.Cast<bool>() ?? Enumerable.Empty<bool>());

var Mappable = new HashSet<Type> { typeof(MapInfo), typeof(MapRegion), typeof(MonsterInfo), typeof(ItemInfo), typeof(RespawnInfo), typeof(SetInfo) };
void Copy(DBObject src, DBObject dst)
{
    bool keep = existing.Contains(dst);
    foreach (DBValue v in new DBMapping(assemblies, src.GetType()).Properties)
    {
        PropertyInfo p = v.Property;
        if (p.Name == nameof(DBObject.Index) || p.SetMethod == null || !p.SetMethod.IsPublic) continue;
        if (keep && dst is MapInfo && p.Name == nameof(MapInfo.FileName)) continue; // the target's spelling names its map file
        object value = p.GetValue(src);
        if (typeof(DBObject).IsAssignableFrom(p.PropertyType))
        {
            object forkValue = value;
            value = Ref((DBObject)value);
            // Something the import cannot map (an instance, ...): a row of the target keeps what it had, whether the fork has one or not.
            if (keep && value == null && (forkValue != null || !Mappable.Contains(p.PropertyType))) continue;
        }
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
    if (f == null) return Fail($"The fork has no map {file}", 1);
    MapInfo t = targetMaps.Binding.FirstOrDefault(x => string.Equals(x.FileName, file, StringComparison.OrdinalIgnoreCase));
    notes.Add(t == null ? $"map {file} {f.Description}: added" : $"map {file} {f.Description}: target had it ('{t.Description}', {t.Regions.Count} regions), settings replaced");
    mapMap[f] = t ?? targetMaps.CreateNewObject();
    if (t != null) existing.Add(t);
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
var cleared = new HashSet<MapRegion>();
var keptSpawns = new HashSet<RespawnInfo>();
foreach (MapInfo f in groupFork)
    foreach (MapRegion old in mapMap[f].Regions.Where(x => !regionMap.ContainsValue(x) && x.Respawns.Count > 0))
        notes.Add($"WARNING: {f.FileName} region '{old.Description}' matches no fork region and keeps its {old.Respawns.Count} spawn(s)");
foreach (MapInfo f in groupFork)
    foreach (MapRegion r in f.Regions.ToList())
    {
        MapRegion t = regionMap[r];
        if (cleared.Add(t))
            foreach (RespawnInfo old in t.Respawns.ToList())
            {
                var users = ReferencedBy(old);
                if (users.Count > 0) { keptSpawns.Add(old); notes.Add($"spawn {old.Index} ({old.Monster?.MonsterName}) on {t.ServerDescription} kept: {string.Join(", ", users)} needs it"); continue; }
                old.Delete();
                spawnsRemoved++;
            }
        foreach (RespawnInfo sp in r.Respawns.ToList())
        {
            if (sp.Monster == null) { Dropped("spawn without monster"); continue; }
            // A kept spawn of the same monster is the fork's spawn: it takes the fork's settings instead of a second one being added.
            // (On any region of the map: the fork may spawn that boss on another region; the kept spawn then moves there.)
            RespawnInfo same = keptSpawns.FirstOrDefault(x => x.Region?.Map == t.Map && !respawnMap.ContainsValue(x) && x.Monster == MapMonster(sp.Monster));
            if (same != null) { respawnMap[sp] = same; existing.Add(same); Copy(sp, same); continue; }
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
        foreach (MineInfo m in f.Mining.ToList())
        {
            if (MapItem(m.Item) == null) { notes.Add($"mine on {f.FileName} left out: no item {m.Item?.ItemName}"); continue; }
            Copy(m, target.GetCollection<MineInfo>().CreateNewObject());
            mines++;
        }
}

// 5. Movements in, out of and inside the group.
var group = new HashSet<MapInfo>(groupFork);
int moves = 0, movesIn = 0, movesOut = 0, movesKept = 0, movesTwice = 0;
var copiedMoves = new List<(MovementInfo Fork, MovementInfo Target)>();
var forkSeen = new HashSet<(MapRegion, MapRegion, ItemInfo, RespawnInfo, InstanceInfo, RequiredClass)>();
foreach (MovementInfo mv in fork.GetCollection<MovementInfo>().Binding.ToList())
{
    bool fromGroup = mv.SourceRegion?.Map != null && group.Contains(mv.SourceRegion.Map);
    bool toGroup = mv.DestinationRegion?.Map != null && group.Contains(mv.DestinationRegion.Map);
    if (!fromGroup && !toGroup) continue;
    if (!forkSeen.Add((mv.SourceRegion, mv.DestinationRegion, mv.NeedItem, mv.NeedSpawn, mv.NeedInstance, mv.RequiredClass))) { movesTwice++; continue; }
    MapInfo outside = !fromGroup ? Ref(mv.SourceRegion?.Map) as MapInfo : !toGroup ? Ref(mv.DestinationRegion?.Map) as MapInfo : null;
    if (outside != null && emptyBefore.Contains(outside) && !mapMap.ContainsValue(outside))
    {
        notes.Add($"movement left out (the target's map {outside.FileName} is empty, no regions): {mv.SourceRegion?.Map?.FileName} -> {mv.DestinationRegion?.Map?.FileName}");
        continue;
    }
    string name = $"{mv.SourceRegion?.Map?.FileName} {mv.SourceRegion?.Description} -> {mv.DestinationRegion?.Map?.FileName} {mv.DestinationRegion?.Description}";
    if (mv.SourceRegion == null || mv.DestinationRegion == null) { notes.Add($"movement left out (no source or destination region in the fork): {name}"); continue; }
    // Everything that can leave the movement out is looked at before a region or an item is added for it.
    if (Ref(mv.SourceRegion.Map) == null || Ref(mv.DestinationRegion.Map) == null) { notes.Add($"movement left out (map not in the target): {name}"); continue; }
    RespawnInfo needSpawn = mv.NeedSpawn == null ? null : respawnMap.GetValueOrDefault(mv.NeedSpawn);
    string lost = mv.NeedInstance != null ? $"instance {mv.NeedInstance.Name}"
        : mv.NeedSpawn != null && needSpawn == null ? $"spawn {mv.NeedSpawn.Monster?.MonsterName} on {mv.NeedSpawn.Region?.Map?.FileName} (outside the group)" : null;
    ItemInfo needItem = lost == null ? MapItem(mv.NeedItem) : null;
    if (lost == null && mv.NeedItem != null && needItem == null) lost = $"item {mv.NeedItem.ItemName}";
    if (lost != null) { notes.Add($"movement left out (its requirement is not in the target: {lost}): {name}"); continue; }
    MapRegion src = FindRegion(mv.SourceRegion), dst = FindRegion(mv.DestinationRegion);
    if (src.SourceMovements.Any(x => x.DestinationRegion == dst && x.NeedItem == needItem && x.NeedSpawn == needSpawn && x.NeedInstance == null && x.RequiredClass == mv.RequiredClass)) { movesKept++; continue; }
    var copied = target.GetCollection<MovementInfo>().CreateNewObject();
    Copy(mv, copied);
    copiedMoves.Add((mv, copied));
    notes.Add($"movement{(fromGroup ? toGroup ? "" : " out" : " in")}: {name}");
    moves++;
    if (!fromGroup) movesIn++;
    if (!toGroup) movesOut++;
}

// 5b. Ways in that the fork does not have (--link).
var linkMoves = new List<MovementInfo>();
foreach (var link in linkSpecs)
{
    MapInfo sm = targetMaps.Binding.FirstOrDefault(x => string.Equals(x.FileName, link.SrcMap, StringComparison.OrdinalIgnoreCase));
    MapInfo dm = targetMaps.Binding.FirstOrDefault(x => string.Equals(x.FileName, link.DstMap, StringComparison.OrdinalIgnoreCase));
    var drs = dm?.Regions.Where(x => x.Description == link.DstRegion).ToList();
    if (sm == null || drs == null || drs.Count != 1) return Fail($"--link {link.Text}: map, or exactly one region of that name, not in the target", 2);
    MapRegion dr = drs[0];
    string name = $"导入传送：去 {dm.FileName} {dr.Description}";
    MapRegion src = sm.Regions.FirstOrDefault(x => x.Description == name);
    if (src == null)
    {
        src = targetRegions.CreateNewObject();
        src.Map = sm;
        src.Description = name;
        var cell = new System.Drawing.Point(link.X, link.Y);
        var busy = sm.Regions.FirstOrDefault(x => x.SourceMovements.Count > 0 && (x.PointRegion?.Contains(cell) ?? false));
        if (busy != null) return Fail($"--link {link.Text}: that cell already leads somewhere ({busy.Description})", 2);
        src.PointRegion = new[] { cell };
        src.Size = 1;
    }
    else if (!src.PointRegion.SequenceEqual(new[] { new System.Drawing.Point(link.X, link.Y) }))
        return Fail($"--link {link.Text}: the target already has this way in at another cell", 2);
    if (src.SourceMovements.Any(x => x.DestinationRegion == dr)) { movesIn++; continue; }
    var mv = target.GetCollection<MovementInfo>().CreateNewObject();
    linkMoves.Add(mv);
    mv.SourceRegion = src;
    mv.DestinationRegion = dr;
    mv.Icon = MapIcon.Cave;
    moves++;
    movesIn++;
    notes.Add($"movement added by --link: {sm.FileName} {src.PointRegion[0].X},{src.PointRegion[0].Y} -> {dm.FileName} {dr.Description}");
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
Console.WriteLine($"movements {moves} (into the group {movesIn}, out of it {movesOut}, already in the target {movesKept}, listed twice in the fork {movesTwice})");
Console.WriteLine($"monsters: target's {monstersMatched}, added {monstersAdded}; drops added {dropsAdded}, left out {dropsLeftOut} (item missing); items added {itemsAdded}, sets added {setsAdded}");
foreach (var d in dropped.OrderByDescending(x => x.Value)) Console.WriteLine($"  left out: {d.Key} x{d.Value}");
if (movesIn == 0 && !group.Any(f => mapMap[f].Regions.Any(r => r.DestinationMovements.Any(m => m.SourceRegion?.Map != null && !mapMap.ContainsValue(m.SourceRegion.Map)))))
    Console.WriteLine("WARNING: no movement leads into the group from a map the target has");

target.Save(true);

// Check: open what was written again and compare it with the fork and with the target before the import.
var check = new Session(SessionMode.System, outDir + Path.DirectorySeparatorChar, Path.Combine(outDir, "Backup") + Path.DirectorySeparatorChar) { BackUp = false };
check.Initialize(assemblies);
int problems = 0;
void Problem(string text) { Console.WriteLine("CHECK: " + text); problems++; }
var checkRegions = check.GetCollection<MapRegion>().Binding.ToDictionary(x => x.Index);
var checkMaps = check.GetCollection<MapInfo>().Binding.ToDictionary(x => x.Index);
var checkMoves = check.GetCollection<MovementInfo>().Binding.ToDictionary(x => x.Index);
foreach (MapInfo f in groupFork)
{
    if (!checkMaps.TryGetValue(mapMap[f].Index, out MapInfo t)) { Problem($"map {f.FileName} missing"); continue; }
    if (t.Description != f.Description) Problem($"map {f.FileName} description {t.Description}");
    var spawnsWanted = new Dictionary<int, List<(int, int, int)>>();
    foreach (MapRegion r in f.Regions)
    {
        if (!checkRegions.TryGetValue(regionMap[r].Index, out MapRegion tr) || tr.Map != t) { Problem($"region {f.FileName} {r.Description} missing"); continue; }
        if (!SameShape(tr, r)) Problem($"region {f.FileName} {r.Description} has other cells than the fork's");
        if (!spawnsWanted.TryGetValue(tr.Index, out var list)) spawnsWanted[tr.Index] = list = new();
        list.AddRange(r.Respawns.Where(x => x.Monster != null).Select(x => (monsterMap[x.Monster].Index, x.Count, x.Delay)));
    }
    foreach (var (index, want) in spawnsWanted)
    {
        var got = checkRegions[index].Respawns.Select(x => (x.Monster?.Index ?? -1, x.Count, x.Delay)).ToList();
        var gotLeft = got.ToList();
        int missing = 0;
        foreach (var w in want) if (!gotLeft.Remove(w)) missing++;
        int kept = keptSpawns.Count(k => !respawnMap.ContainsValue(k) && k.Region?.Index == index); // kept and not standing in for a fork spawn
        if (missing > 0) Problem($"{missing} spawn(s) of {f.FileName} {checkRegions[index].Description} missing");
        if (gotLeft.Count > kept) Problem($"{gotLeft.Count - kept} spawn(s) too many on {f.FileName} {checkRegions[index].Description}");
    }
}
foreach (var (f, t) in copiedMoves)
{
    if (!checkMoves.TryGetValue(t.Index, out MovementInfo c)) { Problem($"movement {f.SourceRegion.Description} -> {f.DestinationRegion.Description} missing"); continue; }
    if (c.SourceRegion?.Index != regionMap[f.SourceRegion].Index || c.DestinationRegion?.Index != regionMap[f.DestinationRegion].Index)
        Problem($"movement {f.SourceRegion.Description} -> {f.DestinationRegion.Description} leads elsewhere");
    int? wantItem = f.NeedItem == null ? null : itemMap[f.NeedItem].Index, wantSpawn = f.NeedSpawn == null ? null : respawnMap[f.NeedSpawn].Index;
    if (c.NeedItem?.Index != wantItem || c.NeedSpawn?.Index != wantSpawn
        || c.RequiredClass != f.RequiredClass || c.Icon != f.Icon || c.Effect != f.Effect)
        Problem($"movement {f.SourceRegion.Description} -> {f.DestinationRegion.Description} differs from the fork's (requirement, class, icon or effect)");
}
foreach (MovementInfo l in linkMoves)
    if (!checkMoves.TryGetValue(l.Index, out MovementInfo c) || c.SourceRegion?.Index != l.SourceRegion.Index || c.DestinationRegion?.Index != l.DestinationRegion.Index)
        Problem($"the --link movement {l.SourceRegion.Description} is not there");
var checkMonsters = check.GetCollection<MonsterInfo>().Binding.ToDictionary(x => x.Index);
foreach (var (f, t) in monsterMap)
{
    if (t == null || !checkMonsters.TryGetValue(t.Index, out MonsterInfo c)) { Problem($"monster {f.MonsterName} missing"); continue; }
    if (addedMonsters.Contains(t) && (c.Drops.Count != f.Drops.Count(d => d.Item != null && itemMap.GetValueOrDefault(d.Item) != null) || c.MonsterInfoStats.Count != f.MonsterInfoStats.Count))
        Problem($"monster {f.MonsterName}: drops or stats differ from the fork's");
}
var checkItems = check.GetCollection<ItemInfo>().Binding.ToDictionary(x => x.Index);
foreach (var (f, t) in itemMap.Where(x => x.Value != null && addedItems.Contains(x.Value)))
    if (!checkItems.TryGetValue(t.Index, out ItemInfo c) || c.ItemStats.Count != f.ItemStats.Count || (f.Set == null) != (c.Set == null))
        Problem($"item {f.ItemName}: stats or set differ from the fork's");
foreach (var before in requirementsBefore)
{
    if (!checkMoves.TryGetValue(before.Index, out MovementInfo c)) { Problem($"the target's movement {before.Index} is gone"); continue; }
    if ((before.Item && c.NeedItem == null) || (before.Spawn && c.NeedSpawn == null) || (before.Instance && c.NeedInstance == null))
        Problem($"the target's movement {before.Index} lost a requirement");
}
Directory.Delete(forkCopy, true);
finished = true;
if (problems > 0)
{
    File.Move(Path.Combine(outDir, "System.db"), Path.Combine(outDir, "System.db.failed"));
    Console.WriteLine($"Check: {problems} problem(s); the result is kept as System.db.failed, not System.db");
    return 1;
}
Console.WriteLine("Check: every map, region, spawn and movement of the group is there; no movement of the target lost a requirement");
Console.WriteLine($"Written: {Path.Combine(outDir, "System.db")}");
return 0;
