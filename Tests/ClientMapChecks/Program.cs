using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Client.Envir;
using Client.Scenes.Views;
using Library;
using Shared.Rendering;
using Server.Models;

// The client's reading of every map file against the server's, and whether each picture a map asks for is there.
// dotnet run --project Tests/ClientMapChecks -- <client folder>   (read only)
string root = args[0];
int passed = 0, failed = 0;
void Check(bool ok, string what) { if (ok) passed++; else failed++; Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}"); }

var libraries = new Dictionary<LibraryFile, MirLibrary>();
foreach (var file in Libraries.KROrder.Values.Distinct())
{
    if (!Libraries.LibraryList.TryGetValue(file, out string name)) continue;
    string path = PathUtil.Existing(Path.Combine(root, name.Replace('\\', Path.DirectorySeparatorChar).TrimStart('.', Path.DirectorySeparatorChar)));
    if (!File.Exists(path)) continue;
    var library = new MirLibrary(path); library.ReadLibrary(); libraries[file] = library;
}
Console.WriteLine($"  {libraries.Count} of {Libraries.KROrder.Values.Distinct().Count()} map libraries are in the client");

var maps = Directory.GetFiles(Path.Combine(root, "Map"), "*.map").OrderBy(f => f).ToList();
var differ = new List<string>(); var broken = new List<string>(); var bare = new List<string>();
var noLibrary = new SortedDictionary<string, long>(); var noPicture = new SortedDictionary<string, (long Cells, HashSet<string> Maps)>();
long cells = 0;
Parallel.ForEach(maps, new ParallelOptions { MaxDegreeOfParallelism = 4 }, path =>
{
    string name = Path.GetFileNameWithoutExtension(path);
    try
    {
        byte[] bytes = File.ReadAllBytes(path);
        var mine = new MapCells(bytes); var server = MapGrid.Parse(bytes);
        if (mine.Width != server.Width || mine.Height != server.Height) { lock (differ) differ.Add($"{name}: {mine.Width}x{mine.Height}, the server {server.Width}x{server.Height}"); return; }
        long other = 0, ground = 0, groundMissing = 0;
        var libs = new Dictionary<string, long>(); var pics = new Dictionary<string, long>();
        void Look(string layer, int file, int index, bool wanted)
        {
            if (!wanted) return;
            if (!Libraries.KROrder.TryGetValue(file, out LibraryFile known) || !libraries.TryGetValue(known, out var library)) { string k = $"{layer} {file}"; libs[k] = libs.GetValueOrDefault(k) + 1; if (layer == "ground") groundMissing++; return; }
            if (!library.HasImage(index)) { string k = $"{layer} {known}"; pics[k] = pics.GetValueOrDefault(k) + 1; if (layer == "ground") groundMissing++; }
        }
        for (int x = 0; x < mine.Width; x++)
            for (int y = 0; y < mine.Height; y++)
            {
                bool blocked = mine.Blocked(x, y); var cell = mine[x, y];
                if (blocked == server.IsWalkable(x, y) || cell.Flag != blocked) other++;
                if (x % 2 == 0 && y % 2 == 0) { bool walk = !blocked; if (walk) ground++; bool above = cell.BackFile == 255 && Libraries.KROrder.TryGetValue(cell.MiddleFile, out LibraryFile m) && libraries.TryGetValue(m, out var its) && its.HasImage(cell.MiddleImage - 1); // drawn on the second layer
                    Look("ground", cell.BackFile, cell.BackImage, walk && !above); }
                Look("middle", cell.MiddleFile, cell.MiddleImage - 1, cell.MiddleImage is > 0 and < 65536 && cell.MiddleFile != 255);
                Look("front", cell.FrontFile, cell.FrontImage - 1, cell.FrontImage is > 0 and < 65536 && cell.FrontFile != 255);
            }
        lock (differ)
        {
            cells += (long)mine.Width * mine.Height;
            if (other > 0) differ.Add($"{name} ({mine.Width}x{mine.Height}): {other} cells");
            if (ground > 0 && groundMissing * 2 > ground) bare.Add($"{name}: {groundMissing} of {ground}");
            foreach (var (k, n) in libs) noLibrary[k] = noLibrary.GetValueOrDefault(k) + n;
            foreach (var (k, n) in pics) { if (!noPicture.TryGetValue(k, out var v)) v = (0, new()); v.Maps.Add(name); noPicture[k] = (v.Cells + n, v.Maps); }
        }
    }
    catch (Exception ex) { lock (differ) broken.Add($"{name}: {ex.GetType().Name} {ex.Message}"); }
});
Check(maps.Count > 0 && broken.Count == 0, $"the client reads every map ({maps.Count} maps, {cells:#,##0} cells) {string.Join("; ", broken)}");
Check(differ.Count == 0, $"where one can walk is the same for the client and the server {string.Join("; ", differ)}");
Check(bare.Count == 0, $"no map is without most of its ground {string.Join("; ", bare)}");
foreach (var (k, n) in noLibrary) Console.WriteLine($"  note  no library: {k}: {n:#,##0} cells");
foreach (var (k, v) in noPicture) Console.WriteLine($"  note  no picture: {k}: {v.Cells:#,##0} cells on {v.Maps.Count} maps ({string.Join(", ", v.Maps.OrderBy(m => m).Take(6))})");
Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
