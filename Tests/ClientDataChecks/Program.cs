// T-CDATA (P1-23): the trimmed client data package. Built from the official System.db, then loaded the way the client
// loads Data/System.db, and compared with the source row by row. Also checks the client code still does not use what
// the package leaves out (when the client changes, raise ClientDataPackage.Profile and change the rules). Usage:
//   dotnet run --project Tests/ClientDataChecks [-- <System.db>]
// Default: %ZIRCON_TEST_DATA%\official-db-20251014\Database\System.db (D:\code\ZirconTestData when unset).
using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Library;
using Library.SystemModels;
using MirDB;
using Server.Envir;

string testData = Environment.GetEnvironmentVariable("ZIRCON_TEST_DATA") ?? @"D:\code\ZirconTestData";
string source = args.Length > 0 ? args[0] : Path.Combine(testData, "official-db-20251014", "Database", "System.db");
if (!File.Exists(source)) { Console.WriteLine($"SKIPPED: no System.db at {source}"); return 0; }
string repo = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(repo, "Zircon Server.sln"))) repo = Path.GetDirectoryName(repo)!;

int failures = 0, checks = 0;
void Check(bool ok, string name) { checks++; Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) failures++; }

string work = Path.Combine(Path.GetTempPath(), "ZirconClientData-" + Guid.NewGuid().ToString("N"));
try
{
    string outDir = Path.Combine(work, "package");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var manifest = ClientDataPackage.Build(source, outDir);
    sw.Stop();
    string pkg = Path.Combine(outDir, "System.db");

    Session Open(string file, SessionMode mode)
    {
        string dir = Path.Combine(work, "open-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.Copy(file, Path.Combine(dir, "System.db"));
        var s = new Session(mode, dir + Path.DirectorySeparatorChar, Path.Combine(dir, "bk") + Path.DirectorySeparatorChar) { BackUp = false };
        s.Initialize(typeof(ItemInfo).Assembly);
        return s;
    }
    var src = Open(source, SessionMode.System);
    var cli = Open(pkg, SessionMode.Users); // as Client/Envir/CEnvir.LoadDatabase does

    Check(File.Exists(source) && new FileInfo(source).Length == manifest.SourceSize, "the source System.db is left as it was");
    Check(manifest.Format == "zircon-client-data" && manifest.FormatVersion == 1 && manifest.Profile == ClientDataPackage.Profile, "manifest names format, version and profile");
    Check(cli.SystemDatabaseVersion == src.SystemDatabaseVersion && manifest.DataVersion == src.SystemDatabaseVersion,
        $"the package keeps the server's data version ({manifest.DataVersion}), so the client's version check matches");
    Check(manifest.Size == new FileInfo(pkg).Length && manifest.Sha256 == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(pkg))).ToLowerInvariant(),
        "manifest size and SHA-256 match the file");
    Check(manifest.Size < manifest.SourceSize, $"the package is smaller: {manifest.SourceSize / 1024.0:F0} KB → {manifest.Size / 1024.0:F0} KB (built in {sw.ElapsedMilliseconds} ms)");

    IList Rows(Session s, Type t) { object c = s.GetCollection(t); return (IList)c.GetType().GetField("Binding").GetValue(c); }
    var types = typeof(ItemInfo).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(DBObject)) && !t.IsAbstract && t.Namespace == typeof(ItemInfo).Namespace).OrderBy(t => t.Name).ToList();
    Check(manifest.Tables.Select(t => t.Name).SequenceEqual(types.Select(t => t.Name)), $"manifest lists every table with rows and a hash ({types.Count})");

    var removed = types.Where(t => ClientDataPackage.RemovedTables.Contains(t.Name)).ToList();
    Check(removed.Count == ClientDataPackage.RemovedTables.Length, "every removed table name exists");
    Check(removed.All(t => Rows(cli, t).Count == 0), $"removed tables are empty ({string.Join(", ", removed.Select(t => $"{t.Name} {Rows(src, t).Count}"))})");

    // Every other row: same index and the same value in every stored field, except the blanked ones.
    int compared = 0; var diffs = new List<string>();
    foreach (Type t in types.Except(removed))
    {
        if (t == typeof(DropInfo)) continue; // cut to one row per item, checked below
        var props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite && p.SetMethod?.IsPublic == true
            && p.GetCustomAttribute<IgnorePropertyAttribute>() == null && p.GetCustomAttribute<MigrationPropertyAttribute>() == null && p.Name != nameof(DBObject.IsTemporary)).ToList();
        ClientDataPackage.BlankedFields.TryGetValue(t.Name, out var blank);
        var a = Rows(src, t).Cast<DBObject>().ToList(); var b = Rows(cli, t).Cast<DBObject>().ToDictionary(o => o.Index);
        if (a.Count != b.Count) { diffs.Add($"{t.Name} rows {a.Count} vs {b.Count}"); continue; }
        foreach (DBObject x in a)
        {
            if (!b.TryGetValue(x.Index, out DBObject y)) { diffs.Add($"{t.Name} #{x.Index} missing"); continue; }
            foreach (PropertyInfo p in props)
            {
                object va = p.GetValue(x), vb = p.GetValue(y);
                if (blank != null && blank.Contains(p.Name))
                {
                    if (!Equals(vb, p.PropertyType.IsValueType ? Activator.CreateInstance(p.PropertyType) : null)) diffs.Add($"{t.Name} #{x.Index}.{p.Name} not blanked");
                    continue;
                }
                bool same = va is DBObject ra ? (vb as DBObject)?.Index == ra.Index && !removed.Contains(p.PropertyType)
                    : va == null && vb is DBObject ? false
                    : va is IEnumerable ea && va is not string ? (vb is IEnumerable eb && ea.Cast<object>().SequenceEqual(eb.Cast<object>()))
                    : va is string || vb is string ? (va as string ?? "") == (vb as string ?? "") // MirDB writes null text as ""
                    : Equals(va, vb);
                if (va is DBObject && removed.Contains(p.PropertyType)) same = vb == null;
                if (!same && va is not IList) diffs.Add($"{t.Name} #{x.Index}.{p.Name}: {va} vs {vb}");
            }
            compared++;
        }
    }
    Check(diffs.Count == 0, $"all kept rows are identical apart from the blanked fields ({compared} rows){(diffs.Count > 0 ? ": " + string.Join("; ", diffs.Take(5)) : "")}");

    // What the client shows from the trimmed tables is unchanged.
    var srcItems = Rows(src, typeof(ItemInfo)).Cast<ItemInfo>().ToDictionary(i => i.Index);
    var cliItems = Rows(cli, typeof(ItemInfo)).Cast<ItemInfo>().ToList();
    Check(cliItems.All(i => (i.Drops.Count > 0) == (srcItems[i.Index].Drops.Count > 0)) && cliItems.All(i => i.Drops.Count <= 1),
        $"fortune checker: the same {cliItems.Count(i => i.Drops.Count > 0)} items drop, with one drop row each and no chances or monsters");
    Check(Rows(cli, typeof(DropInfo)).Cast<DropInfo>().All(d => d.Chance == 0 && d.Monster == null && d.Amount == 0), "drop rows carry no chance, amount or monster");
    var srcMaps = Rows(src, typeof(MapInfo)).Cast<MapInfo>().ToDictionary(m => m.Index);
    string Monsters(MapInfo m) => string.Join(",", m.Regions.SelectMany(r => r.Respawns).Where(r => r.Monster != null).Select(r => r.Monster.Index).Distinct().OrderBy(i => i));
    Check(Rows(cli, typeof(MapInfo)).Cast<MapInfo>().All(m => Monsters(m) == Monsters(srcMaps[m.Index])), "big map: every map lists the same monsters");
    Check(Rows(cli, typeof(RespawnInfo)).Cast<RespawnInfo>().All(r => r.Count == 0 && r.Delay == 0), "spawn rows carry no counts or timings");
    Check(cliItems.All(i => i.Stats.Values.OrderBy(k => k.Key).SequenceEqual(srcItems[i.Index].Stats.Values.OrderBy(k => k.Key))), "item stats (from item stat rows) are the same on the client");

    // File parts and deltas (SystemDbFile): exact round trips, and a delta that does not fit is refused.
    byte[] srcPlain = SystemDbFile.ReadPlain(source), pkgPlain = SystemDbFile.ReadPlain(pkg);
    var srcFile = SystemDbFile.Parse(srcPlain); var pkgFile = SystemDbFile.Parse(pkgPlain);
    Check(srcFile.ToBytes().SequenceEqual(srcPlain) && pkgFile.ToBytes().SequenceEqual(pkgPlain), $"System.db splits into header and {pkgFile.Tables.Count} tables and joins back to the same bytes");
    Check(SystemDbFile.Hash(pkgPlain) == manifest.ContentSha256 && pkgFile.HeaderHash == manifest.HeaderSha256
          && manifest.Tables.All(t => pkgFile.TableHashes()[t.Name] == t.Sha256), "manifest content, layout and table hashes are those of the file");
    byte[] none = pkgFile.DeltaFrom(SystemDbFile.ParseFingerprint(pkgFile.Fingerprint()), out int noneChanged);
    Check(noneChanged == 0 && pkgFile.Apply(none).SequenceEqual(pkgPlain), "an up-to-date client gets an empty delta");
    var older = SystemDbFile.Parse(pkgPlain); int itemTable = older.Tables.IndexOf("ItemInfo");
    older.Blocks[itemTable] = older.Blocks[itemTable].Take(older.Blocks[itemTable].Length / 2).ToArray(); // a client with a different item table
    byte[] fix = pkgFile.DeltaFrom(SystemDbFile.ParseFingerprint(older.Fingerprint()), out int fixChanged);
    Check(fixChanged == 1 && older.Apply(fix).SequenceEqual(pkgPlain), "a client with one different table gets just that table, and the result matches");
    byte[] tampered = fix.ToArray(); tampered[^1] ^= 0xFF;
    bool refused = false; try { older.Apply(tampered); } catch (InvalidDataException) { refused = true; }
    Check(refused, "a damaged delta is refused (content hash)");
    Check(pkgFile.DeltaFrom(SystemDbFile.ParseFingerprint(srcFile.Fingerprint()), out _) == null || srcFile.HeaderHash == pkgFile.HeaderHash,
        "a client with another table layout gets no delta (whole file instead)");

    // Decision 29: a System.db replaced under an unchanged ClientData.version is noticed, so the client downloads again.
    {
        Check((srcFile.DataVersion() ?? src.SystemDatabaseVersion) == src.SystemDatabaseVersion && pkgFile.DataVersion() == manifest.DataVersion && !string.IsNullOrEmpty(manifest.DataVersion),
            $"the data version is read from the file itself ({pkgFile.DataVersion()})");
        string swapDir = Path.Combine(work, "swap"); Directory.CreateDirectory(swapDir);
        string swapDb = Path.Combine(swapDir, "System.db");
        File.Copy(pkg, swapDb);
        Check(ClientDataReceiver.LocalVersion(swapDb) == null, "no ClientData.version: the client asks for data");
        File.WriteAllText(ClientDataReceiver.VersionPath(swapDb), manifest.DataVersion);
        Check(ClientDataReceiver.LocalVersion(swapDb) == manifest.DataVersion, "matching file and ClientData.version: nothing to download");
        string otherDir = Path.Combine(work, "other"); Directory.CreateDirectory(otherDir);
        File.Copy(pkg, Path.Combine(otherDir, "System.db"));
        var other = new Session(SessionMode.System, otherDir + Path.DirectorySeparatorChar, Path.Combine(otherDir, "bk") + Path.DirectorySeparatorChar) { BackUp = false };
        other.Initialize(typeof(ItemInfo).Assembly);
        other.BumpSystemVersion();
        other.RewriteAll();
        File.Copy(Path.Combine(otherDir, "System.db"), swapDb, true);
        Check(other.SystemDatabaseVersion != manifest.DataVersion && ClientDataReceiver.LocalVersion(swapDb) == null, $"System.db replaced by version {other.SystemDatabaseVersion}: the client asks again");
        File.WriteAllBytes(swapDb, Enumerable.Range(0, 5000).Select(i => (byte)(i * 37)).ToArray());
        Check(ClientDataReceiver.LocalVersion(swapDb) == null && ClientDataReceiver.Request(swapDb).Fingerprint == "", "an unreadable System.db: the client asks for the whole file");
        File.WriteAllBytes(swapDb, Array.Empty<byte>());
        bool replaced = ClientDataReceiver.LocalVersion(swapDb) == null && ClientDataReceiver.Request(swapDb).Fingerprint == "";
        try { SystemDbFile.WritePlain(swapDb, pkgPlain); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { replaced = false; }
        Check(replaced && ClientDataReceiver.LocalVersion(swapDb) == manifest.DataVersion, "an empty System.db is not left open: the downloaded file takes its place");
        Encryption.SetKey(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
        SystemDbFile.WritePlain(swapDb, pkgPlain);
        bool rightKey = ClientDataReceiver.LocalVersion(swapDb) == manifest.DataVersion;
        Encryption.SetKey(Enumerable.Range(2, 32).Select(i => (byte)i).ToArray());
        bool wrongKey = ClientDataReceiver.LocalVersion(swapDb) == null && ClientDataReceiver.Request(swapDb).Fingerprint == "";
        Encryption.SetKey(null);
        Check(rightKey && wrongKey, "an encrypted System.db: read with its key; with another key the client asks for the whole file");
    }

    // Decision 12 ③: new rows of newer data are added to the data the client uses, in game; nothing else changes.
    {
        var inUse = Open(pkg, SessionMode.Users);
        var newer = Open(pkg, SessionMode.System);
        var oldItems = inUse.GetCollection<ItemInfo>();
        int before = oldItems.Count;
        string firstName = oldItems[0].ItemName;
        var ring = newer.GetCollection<ItemInfo>().CreateNewObject();
        ring.ItemName = "Merge Ring"; ring.ItemType = ItemType.Ring; ring.Rarity = Rarity.Elite;
        var stat = newer.GetCollection<ItemInfoStat>().CreateNewObject();
        stat.Item = ring; stat.Stat = Stat.MaxAC; stat.Amount = 5;
        var slime = newer.GetCollection<MonsterInfo>().CreateNewObject();
        slime.MonsterName = "Merge Slime";
        newer.GetCollection<ItemInfo>()[0].ItemName = "Renamed In Newer";

        Globals.ItemInfoList = oldItems;
        Globals.MissingItemName = "Unknown item #{0}";
        var placeholder = Globals.MissingItem(ring.Index);
        Check(placeholder != null && placeholder.ItemName == $"Unknown item #{ring.Index}" && oldItems.Count == before && Globals.MissingItem(ring.Index) == placeholder,
              "an item index the client data lacks shows as a placeholder (not added to the list)");

        int added = ClientDataMerge.AddNewRows(inUse, newer);
        var merged = oldItems.Binding.FirstOrDefault(i => i.Index == ring.Index);
        var mergedMonster = inUse.GetCollection<MonsterInfo>().Binding.FirstOrDefault(m => m.Index == slime.Index);
        Check(added == 3 && oldItems.Count == before + 1 && merged != null && merged.ItemName == "Merge Ring" && merged.Rarity == Rarity.Elite && mergedMonster?.MonsterName == "Merge Slime",
              $"merging newer data adds its new rows with their index and values ({added} rows)");
        Check(merged != null && merged.ItemStats.Count == 1 && merged.ItemStats[0].Amount == 5 && merged.Stats[Stat.MaxAC] == 5,
              "a new row's child rows point at it and its stat totals are worked out");
        Check(oldItems[0].ItemName == firstName, "values of rows the client already has are left as they are (from the next login)");
        Check(Globals.MissingItem(ring.Index) != placeholder && ClientDataMerge.AddNewRows(inUse, newer) == 0, "after the merge the placeholder is dropped, and merging again adds nothing");

        // User 2026-12-29: the shop follows the new data in game even with the switch off: new, changed and removed rows.
        var shopInUse = Open(pkg, SessionMode.Users);
        var shopNewer = Open(pkg, SessionMode.System);
        var shopOld = shopInUse.GetCollection<StoreInfo>();
        var shopNew = shopNewer.GetCollection<StoreInfo>();
        var anItem = shopNewer.GetCollection<ItemInfo>().Binding.First(i => i.Index > 1);
        var shopAdded = shopNew.CreateNewObject();
        shopAdded.Item = anItem; shopAdded.Price = 77; shopAdded.Filter = "Test"; shopAdded.Available = true;
        StoreInfo changedRow = shopNew.Binding.FirstOrDefault(r => r != shopAdded), removedRow = shopNew.Binding.Skip(1).FirstOrDefault(r => r != shopAdded);
        int removedIndex = removedRow?.Index ?? -1;
        if (changedRow != null) changedRow.Price = changedRow.Price + 5;
        removedRow?.Delete();
        int synced = ClientDataMerge.SyncStore(shopInUse, shopNewer);
        var newRow = shopOld.Binding.FirstOrDefault(r => r.Index == shopAdded.Index);
        var oldChanged = changedRow == null ? null : shopOld.Binding.FirstOrDefault(r => r.Index == changedRow.Index);
        var oldRemoved = shopOld.Binding.FirstOrDefault(r => r.Index == removedIndex);
        Check(newRow != null && newRow.Price == 77 && newRow.Item?.Index == anItem.Index && newRow.Item != anItem && newRow.Available
              && (changedRow == null || oldChanged?.Price == changedRow.Price) && (removedRow == null || (oldRemoved != null && oldRemoved.Item == null && !oldRemoved.Available))
              && ClientDataMerge.SyncStore(shopInUse, shopNewer) == 0,
            $"the shop follows newer data in game: a new row with its item from the data in use, a changed price, a removed row emptied; again nothing ({synced} rows)");
        Globals.MissingItemName = null;
    }

    // Packet IDs come from the sorted packet names: the update packets must take the last IDs, so every older packet
    // keeps its ID and older clients still reach the version check.
    var packetList = (List<Type>)typeof(Library.Network.Packet).GetField("Packets", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
    var updatePackets = new[] { typeof(Library.Network.ClientPackets.ZClientDataRequest), typeof(Library.Network.ServerPackets.ZClientDataPart), typeof(Library.Network.ServerPackets.ZClientDataAvailable), typeof(Library.Network.ServerPackets.ZWeaponRefineLimit), typeof(Library.Network.ServerPackets.ZPickupFilter), typeof(Library.Network.ClientPackets.ZPickupFilterSet), typeof(Library.Network.ServerPackets.ZZAutoHunt), typeof(Library.Network.ClientPackets.ZZAutoHuntSet), typeof(Library.Network.ClientPackets.ZZClientDataVersion) };
    // Added packets are named to sort after the original ones ("Z…"), so every original packet keeps its ID.
    int firstNew = updatePackets.Min(t => packetList.IndexOf(t));
    Check(packetList.Skip(firstNew).All(t => t.Name.StartsWith("Z", StringComparison.Ordinal)) && packetList.Take(firstNew).All(t => !t.Name.StartsWith("ZZ", StringComparison.Ordinal)),
        $"the new packets (client data, decision 15 weapon cap, decision 18 pickup filter and auto-hunt, decision 12 data version) come after every original packet ({string.Join(", ", updatePackets.Select(t => $"{t.Name} {packetList.IndexOf(t)}"))} of {packetList.Count}); older packets keep theirs");

    // The client code must not use what the package leaves out.
    string Code(string dir, string exclude = null) => string.Join("\n", Directory.GetFiles(Path.Combine(repo, dir), "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && (exclude == null || !f.Contains(exclude)))
        .Select(File.ReadAllText));
    string client = Code("Client").Replace("PhoneButtonKind.Actions", ""), shared = Code("LibraryCore", Path.Combine("LibraryCore", "SystemModels"));
    var used = removed.Where(t => Regex.IsMatch(client, $@"\b{t.Name}\b") || Regex.IsMatch(shared, $@"\b{t.Name}\b")).Select(t => t.Name).ToList();
    Check(used.Count == 0, "client and shared code never name a removed table" + (used.Count > 0 ? ": " + string.Join(", ", used) : ""));
    // Lists of removed rows in kept tables: the client must not read them. Names other tables also use are allowed
    // where the client's use is of the other table (checked by hand when the profile was made).
    var otherUses = new Dictionary<string, string>
    {
        ["Guards"] = "CastleInfo.Guards (castle repair costs)", ["Drops"] = "ItemInfo.Drops (fortune checker)",
        ["Flags"] = "item and user flags; no castle.Flags in the client", ["Mining"] = "MirAction.Mining",
        ["Requirements"] = "QuestInfo.Requirements (quest list)", ["Values"] = "Stats.Values and dictionaries",
    };
    var lists = types.Except(removed).SelectMany(t => t.GetProperties().Where(p => p.PropertyType.IsGenericType && removed.Contains(p.PropertyType.GetGenericArguments()[0]))
        .Select(p => $"{t.Name}.{p.Name}")).ToList();
    var listUses = lists.Where(l => !otherUses.ContainsKey(l.Split('.')[1]) && Regex.IsMatch(client, $@"\.{l.Split('.')[1]}\b")).ToList();
    Check(listUses.Count == 0, $"the client never reads lists of removed rows ({lists.Count}: {string.Join(", ", lists)})" + (listUses.Count > 0 ? " — used: " + string.Join(", ", listUses) : ""));
    var dropUses = Regex.Matches(client, @"\.Drops\b[^\n]*").Select(m => m.Value).ToList();
    Check(dropUses.All(u => u.StartsWith(".Drops.Count")), "the client only counts drop rows (" + string.Join(" | ", dropUses) + ")");
}
finally
{
    try { Directory.Delete(work, true); } catch { }
}
Console.WriteLine(failures == 0 ? $"Passed {checks} client data checks." : $"FAILED {failures} of {checks} client data checks.");
return failures == 0 ? 0 : 1;
