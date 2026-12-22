// T-MAP (P1-22): the server-only collision files (.cmap) must give exactly the same walkable cells as the original
// loading code did from the client .map files, for every map. Usage:
//   dotnet run --project Tests/MapCollisionChecks [-- <folder with .map files>]
// Default folder: %ZIRCON_TEST_DATA%\client-2019\Map (D:\code\ZirconTestData when unset).
using System.Diagnostics;
using Server.Envir;
using Server.Models;

string testData = Environment.GetEnvironmentVariable("ZIRCON_TEST_DATA") ?? @"D:\code\ZirconTestData";
string source = args.Length > 0 ? args[0] : Path.Combine(testData, "client-2019", "Map");
if (!Directory.Exists(source)) { Console.WriteLine($"SKIPPED: no map folder at {source}"); return 0; }

int failures = 0, checks = 0;
void Check(bool ok, string name) { checks++; if (!ok) { failures++; Console.WriteLine("  FAIL " + name); } }

// The walk test exactly as Map.Load did it before P1-22 (ServerLibrary/Models/Map.cs), kept here as the reference.
static bool[,] Original(byte[] fileBytes, out int width, out int height)
{
    width = fileBytes[23] << 8 | fileBytes[22];
    height = fileBytes[25] << 8 | fileBytes[24];
    var cells = new bool[width, height];
    int offSet = 28 + width * height / 4 * 3;
    for (int x = 0; x < width; x++)
        for (int y = 0; y < height; y++)
        {
            byte flag = fileBytes[offSet + (x * height + y) * 14];
            if ((flag & 0x02) != 2 || (flag & 0x01) != 1) continue;
            cells[x, y] = true;
        }
    return cells;
}
static bool Same(bool[,] cells, int w, int h, MapGrid grid)
{
    if (grid.Width != w || grid.Height != h) return false;
    for (int x = 0; x < w; x++) for (int y = 0; y < h; y++) if (cells[x, y] != grid.IsWalkable(x, y)) return false;
    return !grid.IsWalkable(-1, 0) && !grid.IsWalkable(0, -1) && !grid.IsWalkable(w, 0) && !grid.IsWalkable(0, h);
}

string work = Path.Combine(Path.GetTempPath(), "ZirconMapCollision-" + Guid.NewGuid().ToString("N"));
string target = Path.Combine(work, "cmap");
try
{
    var files = Directory.GetFiles(source, "*.map").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
    Console.WriteLine($"Extracting {files.Length} maps from {source}");
    var watch = Stopwatch.StartNew();
    var result = MapGrid.ExtractFolder(source, target, Console.WriteLine);
    double extractSeconds = watch.Elapsed.TotalSeconds;
    Check(result.Failed.Count == 0 && result.Maps == files.Length, $"every map extracts ({result.Maps}/{files.Length}, failed: {string.Join("; ", result.Failed)})");

    long walkable = 0, cellsTotal = 0; int mismatched = 0, lazyMismatched = 0;
    Server.Envir.Config.MapPath = target; // Map.Load reads the extracted collision files
    Server.Envir.SEnvir.Random ??= new Random(1);
    // Decision 10 ②: Map keeps a walkable bitmap and makes Cell objects on first use. It must agree with the original code on
    // every cell: no cell objects after loading, GetCell non-null exactly on walkable cells (with the right location), and random
    // locations always walkable.
    static bool SameAsMap(string name, bool[,] reference, int w, int h)
    {
        var info = new Library.SystemModels.MapInfo(); // outside a database session: set the field, not the property
        typeof(Library.SystemModels.MapInfo).GetField("_FileName", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(info, name);
        var map = new Server.Models.Map(info);
        map.Load();
        int expected = 0;
        for (int x = 0; x < w; x++) for (int y = 0; y < h; y++) if (reference[x, y]) expected++;
        if (map.Width != w || map.Height != h || map.WalkableCount != expected || map.CellObjectCount != 0) return false;
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                if (map.IsWalkable(x, y) != reference[x, y] || map.PeekCell(x, y) != null) return false;
                var cell = map.GetCell(x, y);
                if ((cell != null) != reference[x, y] || cell != null && (cell.Location.X != x || cell.Location.Y != y || cell.Map != map || map.GetCell(x, y) != cell)) return false;
            }
        if (map.CellObjectCount != expected || map.GetCell(-1, 0) != null || map.GetCell(w, 0) != null || map.GetCell(0, h) != null) return false;
        for (int i = 0; i < 200 && expected > 0; i++) { var p = map.GetRandomLocation(); if (!reference[p.X, p.Y]) return false; }
        return true;
    }
    double readMapMs = 0, readColMs = 0;
    foreach (string file in files)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        byte[] bytes = File.ReadAllBytes(file);
        bool[,] reference = Original(bytes, out int w, out int h);

        var t = Stopwatch.StartNew();
        MapGrid parsed = MapGrid.Parse(File.ReadAllBytes(file));
        readMapMs += t.Elapsed.TotalMilliseconds;
        t.Restart();
        MapGrid col = MapGrid.ReadCollision(File.ReadAllBytes(Path.Combine(target, name + ".cmap")));
        readColMs += t.Elapsed.TotalMilliseconds;

        bool ok = Same(reference, w, h, parsed) && Same(reference, w, h, col) && parsed.SourceHash.AsSpan().SequenceEqual(col.SourceHash);
        if (!ok) { mismatched++; Console.WriteLine($"  mismatch: {name} ({w}x{h})"); }
        if (!SameAsMap(name, reference, w, h)) { lazyMismatched++; Console.WriteLine($"  lazy Map differs: {name}"); }
        cellsTotal += (long)w * h;
        for (int x = 0; x < w; x++) for (int y = 0; y < h; y++) if (reference[x, y]) walkable++;
    }
    Check(mismatched == 0, $"all {files.Length} maps: .map parser and .cmap file match the original code cell by cell ({cellsTotal:N0} cells, {walkable:N0} walkable)");

    Check(lazyMismatched == 0, $"all {files.Length} maps: the lazy Map (walkable bitmap, cells made on first use) matches the original code cell by cell");

    // MapGrid.Load picks the source from the map folder.
    Config.MapPath = target + Path.DirectorySeparatorChar;
    string sample = Path.GetFileNameWithoutExtension(files[0]);
    Check(MapGrid.SourcePath(sample)?.EndsWith(".cmap") == true && MapGrid.Load(sample) != null, "collision-only folder: Load reads the .cmap");
    Check(MapGrid.Load("no-such-map") == null, "missing map: Load returns null");

    string both = Path.Combine(work, "both");
    Directory.CreateDirectory(both);
    File.Copy(files[0], Path.Combine(both, sample + ".map"));
    File.Copy(Path.Combine(target, sample + ".cmap"), Path.Combine(both, sample + ".cmap"));
    Config.MapPath = both;
    File.SetLastWriteTimeUtc(Path.Combine(both, sample + ".map"), DateTime.UtcNow.AddHours(-1));
    File.SetLastWriteTimeUtc(Path.Combine(both, sample + ".cmap"), DateTime.UtcNow);
    Check(MapGrid.SourcePath(sample).EndsWith(".cmap"), "both files, collision newer: the .cmap is used");
    File.SetLastWriteTimeUtc(Path.Combine(both, sample + ".map"), DateTime.UtcNow.AddHours(1));
    Check(MapGrid.SourcePath(sample).EndsWith(".map"), "both files, .map newer (edited map): the .map is used");
    Check(MapGrid.Load(sample).SameCells(MapGrid.ReadCollision(File.ReadAllBytes(Path.Combine(target, sample + ".cmap")))), "both sources load the same cells");

    // Damaged collision files are refused, never read as a wrong map.
    byte[] good = File.ReadAllBytes(Path.Combine(target, sample + ".cmap"));
    bool Refused(byte[] b) { try { MapGrid.ReadCollision(b); return false; } catch (InvalidDataException) { return true; } }
    var badMagic = (byte[])good.Clone(); badMagic[0] = (byte)'X';
    var badVersion = (byte[])good.Clone(); badVersion[4] = 99;
    Check(Refused(badMagic), "wrong magic is refused");
    Check(Refused(badVersion), "unknown format version is refused");
    Check(Refused(good[..^1]), "truncated collision file is refused");
    Check(Refused(good.Concat(new byte[] { 0 }).ToArray()), "collision file with extra bytes is refused");
    Check(Refused(new byte[10]), "tiny file is refused");
    bool truncatedMapRefused; try { MapGrid.Parse(File.ReadAllBytes(files[0])[..1000]); truncatedMapRefused = false; } catch (InvalidDataException) { truncatedMapRefused = true; }
    Check(truncatedMapRefused, "truncated .map is refused");

    Console.WriteLine($"  size: {result.SourceBytes / 1048576.0:0.0} MB of .map -> {result.CollisionBytes / 1048576.0:0.00} MB of .cmap ({(double)result.SourceBytes / result.CollisionBytes:0}x smaller)");
    Console.WriteLine($"  extract all: {extractSeconds:0.0}s; read all .map: {readMapMs:0} ms; read all .cmap: {readColMs:0} ms");
}
finally
{
    try { Directory.Delete(work, true); } catch { }
}

Console.WriteLine(failures == 0 ? $"Passed {checks} map collision checks." : $"{failures} of {checks} map collision checks FAILED.");
return failures == 0 ? 0 : 1;
