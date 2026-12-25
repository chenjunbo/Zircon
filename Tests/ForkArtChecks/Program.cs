// T-FORKART (P2-14): the client draws the fork's (zircon-legend) monster looks, MonsterImage 2000+, as the fork client does.
// Reads the fork region of Client/Models/MonsterObject.cs, then checks each look against the art:
//   ForkArtChecks [official client folder] [fork client folder] [fork patch folder]
// Libraries in Data\Fork\ come from the fork client's Data\; every other library from the official client, and its art
// at the shape used must be the fork's (same images) or the monster would look different from the fork.
using System.Text.RegularExpressions;
using Library;
using Shared.Rendering;

int passed = 0, failed = 0;
void Check(bool ok, string what)
{
    if (ok) { passed++; Console.WriteLine("  ok   " + what); }
    else { failed++; Console.WriteLine("  FAIL " + what); }
}

string repo = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(repo, "Zircon Server.sln"))) repo = Path.GetDirectoryName(repo.TrimEnd(Path.DirectorySeparatorChar))!;
string official = args.Length > 0 ? args[0] : @"D:\code\ZirconTestData\client-latest";
string fork = args.Length > 1 ? args[1] : @"D:\code\ZirconTestData\fork-client";
string patch = args.Length > 2 ? args[2] : @"D:\code\ZirconTestData\fork-patch"; // Tools/BuildForkPatch.ps1's output

string source = File.ReadAllText(Path.Combine(repo, "Client", "Models", "MonsterObject.cs"));
int start = source.IndexOf("#region Fork (zircon-legend) monsters"), end = source.IndexOf("#endregion", start);
Check(start > 0 && end > start, "MonsterObject.cs has the fork monster region");
string region = source[start..end];

var cases = Regex.Matches(region, @"case MonsterImage\.(\w+):\s*CEnvir\.LibraryList\.TryGetValue\(LibraryFile\.(\w+), out BodyLibrary\);\s*BodyShape = (\d+);(?:\s*foreach \(KeyValuePair<MirAnimation, Frame> frame in (ForkFrameSet|FrameSet)\.(\w+)\))?")
    .Select(m => (Image: Enum.Parse<MonsterImage>(m.Groups[1].Value), Library: Enum.Parse<LibraryFile>(m.Groups[2].Value), Shape: int.Parse(m.Groups[3].Value),
                  Frames: m.Groups[5].Success ? m.Groups[5].Value : null, FromFork: m.Groups[4].Value == "ForkFrameSet"))
    .ToList();
Check(cases.Count == Regex.Matches(region, @"case MonsterImage\.").Count, $"every case in the region is understood ({cases.Count})");

// Every fork look (2000+) has a case, except Huolong: no art for it anywhere (the fork has no drawing for it either).
var noDrawing = new[] { MonsterImage.Huolong };
var forkLooks = Enum.GetValues<MonsterImage>().Where(i => (int)i >= 2000 && (int)i < 2500).ToList();
var missing = forkLooks.Except(cases.Select(c => c.Image)).Except(noDrawing).ToList();
Check(missing.Count == 0, $"all {forkLooks.Count} fork looks are drawn but Huolong" + (missing.Count > 0 ? ": missing " + string.Join(", ", missing) : ""));
Check(cases.All(c => (int)c.Image >= 2000), "the region only handles fork looks (upstream looks keep upstream drawing)");

Dictionary<MirAnimation, Frame>? FramesOf((MonsterImage Image, LibraryFile Library, int Shape, string? Frames, bool FromFork) c) =>
    c.Frames == null ? null : (c.FromFork ? typeof(ForkFrameSet) : typeof(FrameSet)).GetField(c.Frames)?.GetValue(null) as Dictionary<MirAnimation, Frame>;
foreach (var c in cases.Where(c => c.Frames != null).DistinctBy(c => (c.Frames, c.FromFork)))
    Check(FramesOf(c) != null, $"{(c.FromFork ? "ForkFrameSet" : "FrameSet")}.{c.Frames} exists and is filled");

foreach (var lib in cases.Select(c => c.Library).Distinct())
    Check(Libraries.LibraryList.ContainsKey(lib), $"{lib} has a file name ({(Libraries.LibraryList.TryGetValue(lib, out var p) ? p : "none")})");

var forkLibs = Libraries.LibraryList.Where(p => p.Key.ToString().StartsWith("ForkMon_")).ToList();
Check(forkLibs.Count == 4 && forkLibs.All(p => p.Value == @"Data\Fork" + p.Key.ToString()[4..].Replace('_', '-') + ".Zl")
      && Libraries.LibraryList.Values.Count(v => forkLibs.Any(f => string.Equals(f.Value, v, StringComparison.OrdinalIgnoreCase))) == 4,
      @"the fork's own libraries are Data\ForkMon-57/59/60/63.Zl, names no official file has (official Mon-57/59/60 hold other art)");

if (!Directory.Exists(Path.Combine(official, "Data")) || !Directory.Exists(Path.Combine(fork, "Data")))
{
    Console.WriteLine($"  skip art checks: need the official client ({official}) and the fork client ({fork})");
}
else
{
    var cache = new Dictionary<string, MirLibrary?>(StringComparer.OrdinalIgnoreCase);
    MirLibrary? Load(string path)
    {
        if (cache.TryGetValue(path, out var l)) return l;
        l = null;
        if (File.Exists(path)) { l = new MirLibrary(path); l.ReadLibrary(); }
        return cache[path] = l;
    }
    MirImage? Img(MirLibrary? l, int i) => l != null && i >= 0 && i < l.Images.Length && l.Images[i] is { Width: > 0 } img ? img : null;

    // What the game loads: Data\Fork\X from the fork client's Data\X (that is where it is copied from), the rest official.
    // What the fork client loads for the same case: its own file of the original name (ForkMon-57 is its Mon-57).
    string ForkFile(LibraryFile lib) => Path.Combine(fork, Libraries.LibraryList[lib].Replace(@"Data\ForkMon-", @"Data\Mon-").Replace('\\', Path.DirectorySeparatorChar));
    // What the game loads: ForkMon-NN is copied from the fork client's Mon-NN, the rest is the official client's.
    string Served(LibraryFile lib) => lib.ToString().StartsWith("ForkMon_") ? ForkFile(lib) : Path.Combine(official, Libraries.LibraryList[lib].Replace('\\', Path.DirectorySeparatorChar));

    var notDrawable = new List<string>();
    foreach (var c in cases)
    {
        if (c.Image == MonsterImage.Yuehe06) continue; // drawn here (Tools/PangolinArt), checked below
        var frames = new Dictionary<MirAnimation, Frame>(FrameSet.DefaultMonster);
        if (FramesOf(c) is { } set)
            foreach (var f in set) frames[f.Key] = f.Value;

        MirLibrary? served = Load(Served(c.Library)), forkLib = Load(ForkFile(c.Library));
        if (forkLib == null) { notDrawable.Add($"{c.Image} ({Path.GetFileName(Libraries.LibraryList[c.Library])} is not in the fork client either)"); continue; }

        // The standing frames of the first direction, as the fork client draws them.
        int baseIndex = c.Shape * 1000;
        var standing = frames.TryGetValue(MirAnimation.Standing, out var s) ? s : frames[MirAnimation.StoneStanding];
        var indexes = Enumerable.Range(0, Math.Max(1, standing.FrameCount)).Select(i => baseIndex + standing.StartIndex + i).ToList();
        bool forkHas = indexes.Any(i => Img(forkLib, i) != null);
        bool servedHas = indexes.All(i => Img(forkLib, i) == null || Img(served, i) != null);
        bool same = indexes.All(i => Img(forkLib, i) is not { } a || Img(served, i) is { } b && a.Width == b.Width && a.Height == b.Height && a.OffSetX == b.OffSetX && a.OffSetY == b.OffSetY);
        if (!forkHas) { notDrawable.Add($"{c.Image} (no standing art at {c.Library} shape {c.Shape} in the fork client either)"); continue; }
        Check(servedHas && same, $"{c.Image}: {Path.GetFileName(Served(c.Library))} shape {c.Shape} has the fork's standing art");
        if (c.Image is MonsterImage.LobsterSpawn or MonsterImage.Qitiandashen)
        {
            // Frames written here (no one had them): every frame of every animation, all 8 directions, has art.
            var holes = FramesOf(c)!.SelectMany(a => Enumerable.Range(0, 8).SelectMany(d => Enumerable.Range(0, a.Value.FrameCount).Select(f => (a.Key, Index: baseIndex + a.Value.StartIndex + d * a.Value.OffSet + f))))
                .Where(x => Img(served, x.Index) == null).ToList();
            Check(holes.Count == 0, $"{c.Image}: every frame of every animation in 8 directions has art" + (holes.Count > 0 ? ": missing " + string.Join(", ", holes.Take(5)) : ""));
        }
    }
    Console.WriteLine("  info looks the fork client cannot draw either: " + (notDrawable.Count == 0 ? "none" : string.Join("; ", notDrawable)));
    Check(notDrawable.Count == 0, "every drawn fork look has art");
    // 月河穿山甲 (Yuehe06): the fork drew Mon-31 shape 6, which no client has; Tools/PangolinArt draws it into
    // Data\ForkMon-31.Zl, the fallback of the official Mon-31 (decision #28).
    var pangolin = cases.Single(c => c.Image == MonsterImage.Yuehe06);
    Check(pangolin.Library == LibraryFile.Mon_31 && pangolin.Shape == 6 && pangolin.Frames == null && cases.Single(c => c.Image == MonsterImage.Yuehe05).Shape == 5,
          "月河穿山甲 (Yuehe06) is Mon-31 shape 6 as in the fork, with the default monster frames; 月河红爬虾 stays shape 5");
    var officialMon31 = Load(Path.Combine(official, "Data", "Mon-31.Zl"))!;
    Check(Enumerable.Range(6000, 1000).All(i => Img(officialMon31, i) == null), "the official Mon-31 has nothing at shape 6 (the drawn pangolin hides nothing)");
    string drawn = Path.Combine(patch, "Data", "ForkMon-31.Zl");
    if (!File.Exists(drawn)) Check(false, $"the drawn pangolin is in the fork patch ({drawn}; run Tools/BuildForkPatch.ps1)");
    else
    {
        var art = Load(drawn)!;
        var mon31 = new MirLibrary(Path.Combine(official, "Data", "Mon-31.Zl")) { Fallback = new MirLibrary(drawn) };
        var want = new[] { MirAnimation.Standing, MirAnimation.Walking, MirAnimation.Combat1, MirAnimation.Struck, MirAnimation.Die, MirAnimation.Dead }
            .SelectMany(a => Enumerable.Range(0, 8).SelectMany(d => Enumerable.Range(0, FrameSet.DefaultMonster[a].FrameCount).Select(f => 6000 + FrameSet.DefaultMonster[a].StartIndex + d * FrameSet.DefaultMonster[a].OffSet + f)))
            .Distinct().ToList();
        var holes = want.Where(i => !mon31.HasImage(i) || mon31.GetSize(i).Width <= 0).ToList();
        Check(holes.Count == 0, $"月河穿山甲: Mon-31 + ForkMon-31 draw every frame of stand, walk, attack, struck, die and dead in 8 directions ({want.Count})" + (holes.Count > 0 ? ": missing " + string.Join(", ", holes.Take(5)) : ""));
        var others = Enumerable.Range(0, art.Images.Length).Where(i => Img(art, i) != null && !want.Contains(i)).ToList();
        Check(others.Count == 0 && want.All(i => Img(art, i) is { } im && im.Width % 4 == 0 && im.Height % 4 == 0 && im.Width <= 200 && im.Height <= 200),
              "ForkMon-31.Zl holds only those frames, in 4x4 blocks, each at most 200x200 (about the size of the other 月河 monsters)");
        Check(Enumerable.Range(0, 6000).All(i => mon31.GetSize(i) == (Img(officialMon31, i) is { } o ? new System.Drawing.Size(o.Width, o.Height) : mon31.GetSize(i))),
              "the other Mon-31 monsters still come from the official file");
        mon31.Dispose();
    }

    // #27: Data\ForkX.Zl next to Data\X.Zl is X's fallback: the images the official X lacks come from the fork's X,
    // the ones both have stay official. The six libraries where the fork has images the official one lacks:
    foreach (string name in new[] { "Equip", "Ground", "MiniMap", "GameInter", "CBIcons", "MonMagicEx26" })
    {
        string off = Path.Combine(official, "Data", name + ".Zl"), frk = Path.Combine(fork, "Data", name + ".Zl");
        var plain = Load(off)!; var forkOnly = Load(frk)!;
        var merged = new MirLibrary(off) { Fallback = new MirLibrary(frk) };
        int n = Math.Max(plain.Images.Length, forkOnly.Images.Length), extra = 0, kept = 0, wrong = 0;
        for (int i = 0; i < n; i++)
        {
            var a = Img(plain, i); var b = Img(forkOnly, i);
            if (a == null && b == null) { if (merged.HasImage(i) && merged.GetSize(i) != System.Drawing.Size.Empty) wrong++; continue; }
            var want = a ?? b!;
            if (merged.GetSize(i) != new System.Drawing.Size(want.Width, want.Height) || merged.GetOffSet(i) != new System.Drawing.Point(want.OffSetX, want.OffSetY)) wrong++;
            else if (a == null) extra++; else if (b != null) kept++;
        }
        Check(extra > 0 && wrong == 0, $"{name}: with Data\\Fork{name}.Zl the {extra} images only the fork has are drawn, the {kept} both have stay official");
        merged.Dispose();
    }
}

Console.WriteLine($"T-FORKART: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
