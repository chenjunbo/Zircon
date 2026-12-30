// T-PATCH (decision 17): the shared patch builder writes what the Launcher reads, compresses only what changed, and the
// ServerCore command line builds the same patch.
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using Library;

int checks = 0, failures = 0;
void Check(bool ok, string name) { checks++; Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) failures++; }

string work = Path.Combine(Path.GetTempPath(), "ZirconPatchChecks-" + Guid.NewGuid().ToString("N"));
string client = Path.Combine(work, "client"), output = Path.Combine(work, "patch");
var rng = new Random(7);
void Put(string relative, int size)
{
    string path = Path.Combine(client, relative.Replace('\\', Path.DirectorySeparatorChar));
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var bytes = new byte[size]; rng.NextBytes(bytes);
    if (size > 0) Array.Fill(bytes, (byte)'a', 0, size / 2); // compressible half
    File.WriteAllBytes(path, bytes);
}
// What a Launcher reads from PList.Bin: its own PatchInformation(BinaryReader).
List<Launcher.PatchInformation> LauncherList()
{
    using var reader = new BinaryReader(File.OpenRead(Path.Combine(output, "PList.Bin")));
    var list = new List<Launcher.PatchInformation>();
    while (reader.BaseStream.Position < reader.BaseStream.Length) list.Add(new Launcher.PatchInformation(reader));
    return list;
}
byte[] Gunzip(string path)
{
    using var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
    using var ms = new MemoryStream(); gz.CopyTo(ms); return ms.ToArray();
}
try
{
    Put("Zircon.exe", 20000); Put(@"Data\Interface.Zl", 50000); Put(@"Map\0.map", 3000); Put(@"Sound\Deep\a b.wav", 1000); Put("empty.txt", 0);

    var first = PatchBuilder.Build(client, output);
    var list = LauncherList();
    Check(first.Files == 5 && first.Changed.Count == 5 && list.Count == 5, $"first build: every file compressed and listed ({first.Changed.Count}/{list.Count})");
    Check(list.Any(f => f.FileName == @"Data\Interface.Zl") && list.Any(f => f.FileName == @"Sound\Deep\a b.wav") && list.All(f => !f.FileName.Contains('/') && !f.FileName.StartsWith("\\")),
          "names are relative with backslashes on every system (what the Launcher joins to its client folder)");
    bool contentOk = true;
    foreach (var f in list)
    {
        string source = Path.Combine(client, f.FileName.Replace('\\', Path.DirectorySeparatorChar));
        string gz = Path.Combine(output, f.FileName.Replace("\\", "-") + ".gz"); // the Launcher's web name
        contentOk &= File.Exists(gz) && new FileInfo(gz).Length == f.CompressedLength && MD5.HashData(File.ReadAllBytes(source)).SequenceEqual(f.CheckSum)
                     && Gunzip(gz).SequenceEqual(File.ReadAllBytes(source));
    }
    Check(contentOk, "each file: MD5 checksum, compressed length and the .gz under the Launcher's web name unpack to the original");

    byte[] listBytes = File.ReadAllBytes(Path.Combine(output, "PList.Bin"));
    var again = PatchBuilder.Build(client, output);
    Check(again.Changed.Count == 0 && File.ReadAllBytes(Path.Combine(output, "PList.Bin")).SequenceEqual(listBytes), "nothing changed: nothing compressed, same list");

    Put("Zircon.exe", 21000); Put(@"Data\New.Zl", 500); File.Delete(Path.Combine(client, "Map", "0.map"));
    var third = PatchBuilder.Build(client, output);
    list = LauncherList();
    Check(third.Changed.SequenceEqual(new[] { @"Data\New.Zl", "Zircon.exe" }) && third.Removed.SequenceEqual(new[] { @"Map\0.map" }) && list.Count == 5
          && !list.Any(f => f.FileName == @"Map\0.map"), $"a changed and a new file are compressed, a deleted one leaves the list ({string.Join(", ", third.Changed)}; removed {string.Join(", ", third.Removed)})");

    File.Delete(Path.Combine(output, "empty.txt.gz"));
    Check(PatchBuilder.Build(client, output).Changed.SequenceEqual(new[] { "empty.txt" }), "a missing .gz is made again");
    Check(!Directory.GetFiles(output, "*.tmp").Any(), "no temporary files are left");

    bool refused = false;
    try { PatchBuilder.Build(client, Path.Combine(client, "out")); } catch (ArgumentException) { refused = true; }
    Check(refused && !Directory.Exists(Path.Combine(client, "out")), "an output folder inside the client folder is refused");

    // The ServerCore command line builds the same patch.
    string cliOut = Path.Combine(work, "cli");
    string serverCore = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "Debug", "ServerCore", "ServerCore.dll"));
    var psi = new ProcessStartInfo("dotnet", $"\"{serverCore}\" --build-patch \"{client}\" \"{cliOut}\"") { RedirectStandardOutput = true, RedirectStandardError = true };
    using (var p = Process.Start(psi)!)
    {
        string text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        Check(p.ExitCode == 0 && File.ReadAllBytes(Path.Combine(cliOut, "PList.Bin")).SequenceEqual(File.ReadAllBytes(Path.Combine(output, "PList.Bin"))),
              $"ServerCore --build-patch writes the same list (exit {p.ExitCode}; {text.Split('\n').LastOrDefault(l => l.Contains("files,"))?.Trim()})");
    }
    using (var p = Process.Start(new ProcessStartInfo("dotnet", $"\"{serverCore}\" --build-patch") { RedirectStandardError = true, RedirectStandardOutput = true })!)
    {
        p.WaitForExit();
        Check(p.ExitCode == 2, "--build-patch without folders prints the usage and fails");
    }

    await LauncherChecks();
    IgnoreChecks();
    await PackChecks(serverCore);
}
finally
{
    try { Directory.Delete(work, true); } catch { }
}
// What the patch does not send to players (PatchIgnore: defaults and the client folder's PatchIgnore.txt).
void IgnoreChecks()
{
    string src = Path.Combine(work, "isrc"), site = Path.Combine(work, "isite");
    void Make(string rel) { string path = Path.Combine(src, rel.Replace('\\', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, rel); }
    foreach (string f in new[] { "Zircon.exe", "Data\\System.db", "Data\\Interface.Zl", "Map\\0.map", "Users.db", "Data\\System.db.upstream", "Data\\System.db.2019-backup",
                                 "Data\\Old.bak", "Zircon.ini", "Launcher.ini", "Logs\\2026.txt", "Error.log", "Chat Logs.txt", "Screenshots\\a.png", "Version.bin", "Thumbs.db",
                                 "Art\\x.psd", "Tools\\a.exe", "Data\\Tools\\b.txt", "Data\\Old\\c.Zl", "Data\\Old\\keep.txt", "Default.ini" })
        Make(f);
    File.WriteAllLines(Path.Combine(src, PatchIgnore.FileName), new[] { "# local rules", "*.psd", "Tools/", "Data/Old/*.Zl", "!Default.ini", "" });
    var result = PatchBuilder.Build(src, site);
    var sent = PatchBuilder.ReadList(Path.Combine(site, PatchBuilder.ListFileName)).Select(f => f.FileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    var expected = new[] { "Data\\Interface.Zl", "Data\\Old\\keep.txt", "Data\\System.db", "Default.ini", "Map\\0.map", "Zircon.exe" };
    Check(sent.SequenceEqual(expected), $"the patch sends the game files only ({string.Join(", ", sent)})");
    Check(result.Ignored.Count == 17 && result.Ignored.Contains("Users.db") && result.Ignored.Contains("Data\\System.db.upstream") && result.Ignored.Contains("Zircon.ini")
          && result.Ignored.Contains("Data\\Tools\\b.txt") && result.Ignored.Contains(PatchIgnore.FileName) && !result.Ignored.Contains("Default.ini"),
          $"the files left out are listed ({result.Ignored.Count}: {string.Join(", ", result.Ignored)})");
    Check(!File.Exists(Path.Combine(site, "Users.db.gz")) && !File.Exists(Path.Combine(site, "Zircon.ini.gz")), "nothing left out is compressed onto the patch site");
    // A copy packed before the rule was there goes away at the next build; what is sent and files not from the client stay.
    foreach (string old in new[] { "Users.db.gz", "notes.txt" }) File.WriteAllText(Path.Combine(site, old), "x");
    PatchBuilder.Build(src, site);
    Check(!File.Exists(Path.Combine(site, "Users.db.gz")) && File.Exists(Path.Combine(site, "notes.txt")) && File.Exists(Path.Combine(site, "Data-System.db.gz")),
          "a left-out file packed earlier is removed from the patch site at the next build; nothing else is");

    var platform = PatchBuilder.PlatformSources(src, new[] { "Data" }, Path.Combine(src, "Map"));
    Check(platform.ContainsKey("Data\\System.db") && !platform.ContainsKey("Data\\System.db.upstream") && !platform.ContainsKey("Data\\Old\\c.Zl"),
          "another system's patch leaves the same files out of the shared folders");

    var rules = new PatchIgnore(new[] { "a/b/", "*.x", "!keep.x", "c?.txt" });
    Check(rules.Ignores("a\\b\\c.Zl") && !rules.Ignores("z\\a\\b\\c.Zl") && rules.Ignores("q\\w.X") && !rules.Ignores("keep.x") && rules.Ignores("c1.txt") && !rules.Ignores("c12.txt"),
          "rules: a folder path from the client folder, a name in any folder (any case), ! sends it after all, ? one character");
}

// P8-6: optional packs (HD art): built apart from the game's patch, installed and removed on their own.
async Task PackChecks(string serverCore)
{
    string src = Path.Combine(work, "psrc"), hd = Path.Combine(work, "phd"), site = Path.Combine(work, "psite"), game = Path.Combine(work, "pgame");
    void Write(string root, string rel, string text) { string f = Path.Combine(root, rel.Replace('\\', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text); }
    Write(src, "Zircon.exe", "game");
    Write(src, @"Data\Interface.Zl", "interface");
    Write(src, @"Data\HD\Interface.Zl", "an HD copy left in the server's client folder");
    Write(src, @"Data\Classic145\GameInter.Zl", "1.45 bar");
    Write(src, @"Data\Classic145\HD\GameInter.Zl", "1.45 bar HD");
    Write(hd, @"Data\HD\Interface.Zl", "interface HD");
    Write(hd, @"Data\Classic145\HD\GameInter.Zl", "1.45 bar HD");

    var game1 = PatchBuilder.Build(src, site);
    var names = PatchBuilder.ReadList(Path.Combine(site, "PList.Bin")).Select(f => f.FileName).OrderBy(n => n).ToList();
    Check(names.SequenceEqual(new[] { @"Data\Classic145\GameInter.Zl", @"Data\Interface.Zl", "Zircon.exe" }) && game1.Ignored.Count(n => n.Contains(@"\HD\")) == 2,
          $"the game's patch leaves the HD folders out (they are the optional packs) ({string.Join(", ", names)})");

    string packSite = Path.Combine(site, PatchBuilder.PacksFolder, "hd-ui");
    using (var p = Process.Start(new ProcessStartInfo("dotnet", $"\"{serverCore}\" --build-pack \"{hd}\" \"{site}\" hd-ui") { RedirectStandardOutput = true, RedirectStandardError = true })!)
    {
        string text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        var pack = PatchBuilder.ReadList(Path.Combine(packSite, "PList.Bin"))?.Select(f => f.FileName).OrderBy(n => n).ToList();
        Check(p.ExitCode == 0 && pack != null && pack.SequenceEqual(new[] { @"Data\Classic145\HD\GameInter.Zl", @"Data\HD\Interface.Zl" }),
              $"ServerCore --build-pack writes the pack to packs/hd-ui/ with its HD files (exit {p.ExitCode}; {(pack == null ? text.Trim() : string.Join(", ", pack))})");
    }
    using (var p = Process.Start(new ProcessStartInfo("dotnet", $"\"{serverCore}\" --build-pack \"{hd}\" \"{site}\" nonsense") { RedirectStandardOutput = true, RedirectStandardError = true })!)
    {
        p.WaitForExit();
        Check(p.ExitCode == 2 && !Directory.Exists(Path.Combine(site, PatchBuilder.PacksFolder, "nonsense")), "--build-pack refuses a pack name it does not know");
    }

    Directory.CreateDirectory(game);
    var handler = new FolderHandler(site, new List<string>());
    PatchUpdater Game() => new PatchUpdater { ClientFolder = game, Host = "http://patch.test/files/", Handler = handler };
    PatchUpdater Pack() => new PatchUpdater { ClientFolder = game, Host = PatchUpdater.PackHost("http://patch.test/files/", "hd-ui"), Pack = "hd-ui", Handler = handler };
    string Read(string rel) { string f = Path.Combine(game, rel.Replace('\\', Path.DirectorySeparatorChar)); return File.Exists(f) ? File.ReadAllText(f) : null; }

    // A pack the server does not offer (no list: 404) is said as such, not a failed download.
    {
        var missing = await new PatchUpdater { ClientFolder = game, Host = PatchUpdater.PackHost("http://patch.test/files/", "hd-world"), Pack = "hd-world", Handler = handler }.RunAsync(false);
        var broken = await new PatchUpdater { ClientFolder = game, Host = "http://patch.test/other/", Handler = new ThrowingHandler() }.RunAsync(false);
        Check(!missing.Ok && missing.NotOffered && !broken.Ok && !broken.NotOffered, $"a pack the server does not have is 'not offered' (404), a broken connection is a failure ({missing.Error})");
    }

    var r = await Game().RunAsync(false);
    Check(r.Ok && Read(@"Data\Interface.Zl") == "interface" && Read(@"Data\HD\Interface.Zl") == null && !PatchUpdater.PackInstalled(game, "hd-ui"),
          "the game's update alone: no HD files");
    r = await Pack().RunAsync(false);
    Check(r.Ok && r.Updated.Count == 2 && Read(@"Data\HD\Interface.Zl") == "interface HD" && Read(@"Data\Classic145\HD\GameInter.Zl") == "1.45 bar HD"
          && PatchUpdater.PackInstalled(game, "hd-ui") && File.Exists(Path.Combine(game, "Version.bin")),
          $"the pack installs its files and keeps its own list next to the game's ({r.Updated.Count} updated, {r.Error})");
    r = await Game().RunAsync(true);
    Check(r.Ok && r.Removed.Count == 0 && Read(@"Data\HD\Interface.Zl") == "interface HD", "the game's update (even a repair) leaves the pack's files alone");
    Write(hd, @"Data\HD\Interface.Zl", "interface HD v2");
    PatchBuilder.Build(hd, packSite, null, pack: true);
    r = await Pack().RunAsync(false);
    Check(r.Ok && r.Updated.SequenceEqual(new[] { @"Data\HD\Interface.Zl" }) && Read(@"Data\HD\Interface.Zl") == "interface HD v2", "a new pack updates only what changed");

    // A pack carries art under Data only, and its updates remove what it dropped.
    Write(hd, @"Data\HD\Extra.Zl", "extra HD");
    Write(hd, "Zircon.exe", "a program in the pack folder");
    Write(hd, @"Data\HD\Tool.exe", "a program under HD");
    var built = PatchBuilder.Build(hd, packSite, null, pack: true);
    var packNames = PatchBuilder.ReadList(Path.Combine(packSite, "PList.Bin")).Select(f => f.FileName).OrderBy(n => n).ToList();
    Check(packNames.SequenceEqual(new[] { @"Data\Classic145\HD\GameInter.Zl", @"Data\HD\Extra.Zl", @"Data\HD\Interface.Zl" }),
          $"a pack is built from art libraries under Data only (no programs) ({string.Join(", ", packNames)})");
    r = await Pack().RunAsync(false);
    File.Delete(Path.Combine(hd, "Data", "HD", "Extra.Zl"));
    PatchBuilder.Build(hd, packSite, null, pack: true);
    r = await Pack().RunAsync(false);
    Check(r.Ok && r.Removed.SequenceEqual(new[] { @"Data\HD\Extra.Zl" }) && Read(@"Data\HD\Extra.Zl") == null && Read(@"Data\HD\Interface.Zl") == "interface HD v2",
          $"a file the pack dropped is removed by its next update ({string.Join(", ", r.Removed)})");

    // A pack site that lists game files (built wrongly): the pack does not touch them.
    string wrong = Path.Combine(work, "pwrong");
    Write(wrong, "Zircon.exe", "a pack's program");
    Write(wrong, @"Data\Interface.Zl", "a pack's copy of a game library");
    Write(wrong, @"Data\HD\Interface.Zl", "interface HD v2");
    PatchBuilder.Build(wrong, packSite, null, pack: false);
    r = await Pack().RunAsync(false);
    Check(Read("Zircon.exe") == "game" && Read(@"Data\Interface.Zl") == "interface" && r.Failed.Count == 0 && r.Refused.Count == 2,
          $"a pack never installs a program or a file of the game's patch, and that is not a failure ({string.Join("; ", r.Refused)})");
    int left = Pack().RemovePack();
    Check(Read("Zircon.exe") == "game" && Read(@"Data\Interface.Zl") == "interface", $"removing that pack leaves the game's files ({left} removed)");
    File.Delete(Path.Combine(hd, "Zircon.exe"));
    File.Delete(Path.Combine(hd, "Data", "HD", "Tool.exe"));
    PatchBuilder.Build(hd, packSite, null, pack: true);
    r = await Pack().RunAsync(false);
    int removed = Pack().RemovePack();
    Check(removed == 2 && Read(@"Data\HD\Interface.Zl") == null && Read(@"Data\Classic145\HD\GameInter.Zl") == null && !PatchUpdater.PackInstalled(game, "hd-ui")
          && Read(@"Data\Interface.Zl") == "interface" && Read(@"Data\Classic145\GameInter.Zl") == "1.45 bar" && Read("Zircon.exe") == "game",
          $"unticking the pack removes only its files ({removed}); the game's stay");
}

// P3-1: the new launcher's update (LibraryCore/PatchUpdater) against a patch the builder made.
async Task LauncherChecks()
{
    string src = Path.Combine(work, "lsrc"), site = Path.Combine(work, "lsite"), game = Path.Combine(work, "lgame");
    Directory.CreateDirectory(Path.Combine(src, "Data"));
    File.WriteAllText(Path.Combine(src, "Zircon.exe"), "game v1");
    File.WriteAllBytes(Path.Combine(src, "Data", "Big.Zl"), Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7)).ToArray());
    File.WriteAllText(Path.Combine(src, "Data", "Small.txt"), "small");
    PatchBuilder.Build(src, site);
    Directory.CreateDirectory(game);
    var served = new List<string>();
    var handler = new FolderHandler(site, served);
    PatchUpdater New() => new PatchUpdater { ClientFolder = game, Host = "http://patch.test/files/", Handler = handler };
    bool Same(string rel) => File.Exists(Path.Combine(game, rel)) && File.ReadAllBytes(Path.Combine(game, rel)).SequenceEqual(File.ReadAllBytes(Path.Combine(src, rel)));

    var progress = new List<PatchProgress>();
    var u = New(); u.Progress += progress.Add;
    var r = await u.RunAsync(false);
    Check(r.Ok && r.Checked == 3 && r.Updated.Count == 3 && r.Failed.Count == 0 && Same("Zircon.exe") && Same(Path.Combine("Data", "Big.Zl")) && Same(Path.Combine("Data", "Small.txt")),
          $"an empty folder gets every file, unpacked into its folders ({r.Updated.Count} updated, {r.Error})");
    var list = PatchBuilder.ReadList(Path.Combine(site, "PList.Bin"));
    Check(progress.Any(p => p.Total == list.Sum(f => f.CompressedLength)) && progress.Last().Done == progress.Last().Total && progress.Last().Status == "Complete",
          "progress counts the compressed bytes up to the total and ends with Complete");
    Check(File.Exists(Path.Combine(game, "Version.bin")) && !Directory.Exists(Path.Combine(game, "Patch")) && !Directory.GetFiles(game, "*.part", SearchOption.AllDirectories).Any(),
          "Version.bin is written; the Patch folder and partial files are gone");
    Check(served.Count(n => n.StartsWith("PList.Bin?nocache=")) == 1 && served.Contains("Data-Big.Zl.gz"), "the list is asked for without a cache, the files by their web names");

    served.Clear();
    r = await New().RunAsync(false);
    Check(r.Ok && r.Updated.Count == 0 && served.Count == 1, "up to date: only the list is downloaded");

    File.WriteAllText(Path.Combine(game, "Data", "Small.txt"), "changed by hand");
    File.Delete(Path.Combine(game, "Zircon.exe"));
    r = await New().RunAsync(false);
    Check(r.Updated.SequenceEqual(new[] { "Zircon.exe" }) && Same("Zircon.exe") && !Same(Path.Combine("Data", "Small.txt")),
          $"a deleted file is downloaded again; a file Version.bin lists as current is not re-read (as upstream) ({string.Join(",", r.Updated)})");
    r = await New().RunAsync(true);
    Check(r.Updated.SequenceEqual(new[] { "Data\\Small.txt" }) && Same(Path.Combine("Data", "Small.txt")), $"repair finds the file changed by hand ({string.Join(",", r.Updated)})");

    // A new version on the site.
    File.WriteAllText(Path.Combine(src, "Data", "Small.txt"), "small v2");
    PatchBuilder.Build(src, site);
    r = await New().RunAsync(false);
    Check(r.Updated.SequenceEqual(new[] { "Data\\Small.txt" }) && Same(Path.Combine("Data", "Small.txt")), "a new patch updates only what changed");

    // A broken download is not recorded as done, and is tried again next time.
    File.WriteAllText(Path.Combine(src, "Data", "Small.txt"), "small v3");
    PatchBuilder.Build(src, site);
    handler.Corrupt = "Data-Small.txt.gz";
    r = await New().RunAsync(false);
    Check(r.Ok && r.Failed.Count == 1 && r.Failed[0].StartsWith("Data\\Small.txt") && File.ReadAllText(Path.Combine(game, "Data", "Small.txt")) == "small v2",
          $"a download that does not unpack to its checksum fails and leaves the old file ({string.Join(",", r.Failed)})");
    handler.Corrupt = null;
    r = await New().RunAsync(false);
    Check(r.Updated.SequenceEqual(new[] { "Data\\Small.txt" }) && Same(Path.Combine("Data", "Small.txt")), "the failed file is downloaded again the next time");

    // Repair checks every file even when Version.bin says it is current.
    File.WriteAllText(Path.Combine(game, "Data", "Small.txt"), "small v3"); // same text: MD5 matches, nothing to do
    r = await New().RunAsync(true);
    Check(r.Ok && r.Updated.Count == 0, "repair re-checks the files and downloads none that match");

    // P12-15: the list of installed files was cut short: all files are compared, and the list is whole again.
    string listFile = Path.Combine(game, "Version.bin");
    byte[] whole = File.ReadAllBytes(listFile);
    foreach (int length in new[] { 0, 3, whole.Length / 2, whole.Length - 1 })
    {
        File.WriteAllBytes(listFile, whole[..length]);
        r = await New().RunAsync(false);
        Check(r.Ok && r.Failed.Count == 0 && r.Updated.Count == 0 && File.ReadAllBytes(listFile).Length == whole.Length && !File.Exists(listFile + ".tmp"),
              $"a list of installed files cut to {length} bytes does not stop the update ({string.Join(",", r.Failed)}, {r.Updated.Count} updated)");
    }

    // A connection that says nothing any more: the file fails after a while instead of the launcher standing still.
    File.WriteAllText(Path.Combine(src, "Data", "Small.txt"), "small v4");
    PatchBuilder.Build(src, site);
    handler.Silent = "Data-Small.txt.gz";
    PatchUpdater slow = New(); slow.StallTime = TimeSpan.FromSeconds(1);
    var clock = System.Diagnostics.Stopwatch.StartNew();
    r = await slow.RunAsync(false);
    Check(clock.Elapsed.TotalSeconds < 20 && r.Failed.Count == 1 && r.Failed[0].Contains("nothing arrived") && File.ReadAllText(Path.Combine(game, "Data", "Small.txt")) == "small v3"
          && !File.Exists(Path.Combine(game, "Data", "Small.txt.part")), $"a download that stops arriving fails after the wait and leaves the old file ({clock.Elapsed.TotalSeconds:0.0} s, {string.Join(",", r.Failed)})");
    handler.Silent = "PList.Bin";
    slow = New(); slow.StallTime = TimeSpan.FromSeconds(1); clock.Restart();
    r = await slow.RunAsync(false);
    Check(clock.Elapsed.TotalSeconds < 20 && !r.Ok && r.Error != null, $"so does the list of files itself ({clock.Elapsed.TotalSeconds:0.0} s)");
    handler.Silent = null;
    string packList = Path.Combine(game, "Version-hd-ui.bin");
    string art = Path.Combine(game, "Data", "HD", "Cut.Zl"), art2 = Path.Combine(game, "Data", "HD", "Cut2.Zl");
    Directory.CreateDirectory(Path.GetDirectoryName(art)); File.WriteAllText(art, "x"); File.WriteAllText(art2, "x");
    using (var ms = new MemoryStream())
    {
        PatchBuilder.WriteList(ms, new[] { new PatchFile { FileName = @"Data\HD\Cut.Zl", CheckSum = new byte[16] }, new PatchFile { FileName = @"Data\HD\Cut2.Zl", CheckSum = new byte[16] } });
        File.WriteAllBytes(packList, ms.ToArray()[..^5]);
    }
    int gone = new PatchUpdater { ClientFolder = game, Host = "http://patch.test/files/", Pack = "hd-ui", Handler = handler }.RemovePack();
    Check(gone == 1 && !File.Exists(art) && File.Exists(art2) && !File.Exists(packList), $"a pack whose list was cut short can be switched off; what the list still names goes ({gone})");
    File.Delete(art2);
    r = await New().RunAsync(false);
    Check(r.Ok && Same(Path.Combine("Data", "Small.txt")), "and is done by the next update");

    // Writing safely: a write that fails leaves the old file.
    string safe = Path.Combine(game, "Safe.txt");
    File.WriteAllText(safe, "old");
    bool threw = false;
    try { PathUtil.WriteSafely(safe, f => { File.WriteAllText(f, "ha"); throw new IOException("disk full"); }); } catch (IOException) { threw = true; }
    bool keptOld = File.ReadAllText(safe) == "old" && !File.Exists(safe + ".tmp");
    PathUtil.WriteSafely(safe, f => File.WriteAllText(f, "new"));
    Check(threw && keptOld && File.ReadAllText(safe) == "new", "a file is replaced only once it is written whole");
    PatchUpdater.SaveUnsignedApps(game, new[] { "Zircon.app" });
    bool noted = PatchUpdater.UnsignedApps(game).SequenceEqual(new[] { "Zircon.app" });
    PatchUpdater.SaveUnsignedApps(game, Array.Empty<string>());
    Check(noted && PatchUpdater.UnsignedApps(game).Count == 0 && !File.Exists(Path.Combine(game, PatchUpdater.UnsignedAppsList)), "macOS: the apps still to be signed are noted in a file of their own");
    File.Delete(safe);

    // A file in use is moved aside (as a running launcher's own files).
    File.WriteAllText(Path.Combine(src, "Zircon.exe"), "game v2");
    PatchBuilder.Build(src, site);
    PatchUpdateResult inUse;
    using (var hold = new FileStream(Path.Combine(game, "Zircon.exe"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        inUse = await New().RunAsync(false);
    Check(inUse.Updated.Contains("Zircon.exe") && Same("Zircon.exe") && (OperatingSystem.IsWindows() ? inUse.RestartNeeded && File.Exists(Path.Combine(game, "Zircon.exe.old")) : true),
          $"a file in use is renamed to .old and replaced (restart {inUse.RestartNeeded}; {string.Join(",", inUse.Failed)})");
    int cleaned = PatchUpdater.CleanUp(game);
    Check(!File.Exists(Path.Combine(game, "Zircon.exe.old")) && !File.Exists(Path.Combine(game, PatchUpdater.OldFilesList)) && (!inUse.RestartNeeded || cleaned == 1),
          "the next start removes the .old files");

    // The launcher updates itself: its own files ask for a restart even when nothing was in use (macOS replaces a running
    // file without an .old), and the game's files or the player's Launcher.ini do not.
    Check(PatchUpdateResult.IsLauncherFile("Launcher.exe") && PatchUpdateResult.IsLauncherFile("Launcher.dll") && PatchUpdateResult.IsLauncherFile("Launcher.app/Contents/MacOS/Launcher")
          && PatchUpdateResult.IsLauncherFile("Launcher.app\\Contents\\Info.plist") && !PatchUpdateResult.IsLauncherFile("Launcher.ini") && !PatchUpdateResult.IsLauncherFile("Zircon.exe")
          && !PatchUpdateResult.IsLauncherFile("Data\\Launcher.txt") && !PatchUpdateResult.IsLauncherFile("Zircon.app/Contents/MacOS/Zircon"), "the launcher's own files are told apart (Launcher.* and Launcher.app, not Launcher.ini or the game)");
    Directory.CreateDirectory(Path.Combine(src, "Launcher.app", "Contents", "MacOS"));
    File.WriteAllText(Path.Combine(src, "Launcher.app", "Contents", "MacOS", "Launcher"), "launcher v2");
    PatchBuilder.Build(src, site);
    r = await New().RunAsync(false);
    Check(r.Ok && r.Updated.Any(n => n.Replace('\\', '/') == "Launcher.app/Contents/MacOS/Launcher") && r.RestartNeeded && Same(Path.Combine("Launcher.app", "Contents", "MacOS", "Launcher")),
          $"a patch with a new launcher installs it and asks the launcher to start again (restart {r.RestartNeeded})");
    File.WriteAllText(Path.Combine(src, "Data", "Small.txt"), "small v5");
    PatchBuilder.Build(src, site);
    r = await New().RunAsync(false);
    Check(r.Ok && r.Updated.SequenceEqual(new[] { "Data\\Small.txt" }) && !r.RestartNeeded, "a patch of game files only does not restart the launcher");
    Directory.Delete(Path.Combine(src, "Launcher.app"), true); // the later checks use a patch without it
    Directory.Delete(Path.Combine(game, "Launcher.app"), true);
    PatchBuilder.Build(src, site);
    await New().RunAsync(false);

    // A list entry that leaves the client folder is refused.
    var evil = PatchBuilder.ReadList(Path.Combine(site, "PList.Bin"));
    evil.Add(new PatchFile { FileName = "..\\outside.txt", CompressedLength = 1, CheckSum = new byte[16] });
    evil.Add(new PatchFile { FileName = "C:\\Windows\\x.txt", CompressedLength = 1, CheckSum = new byte[16] });
    using (var fs = File.Create(Path.Combine(site, "PList.Bin"))) PatchBuilder.WriteList(fs, evil);
    r = await New().RunAsync(false);
    Check(r.Ok && r.Failed.Count == 2 && !File.Exists(Path.Combine(work, "outside.txt")) && New().LocalPath("..\\outside.txt") == null && New().LocalPath("Data\\Small.txt") != null,
          "list entries outside the client folder are refused and not written");
    PatchBuilder.Build(src, site);

    // Files dropped from the patch are deleted on the player's computer; the player's own files are not.
    File.WriteAllText(Path.Combine(src, "Data", "Extra.txt"), "extra");
    PatchBuilder.Build(src, site);
    await New().RunAsync(false);
    File.WriteAllText(Path.Combine(game, "Mine.txt"), "the player's own file");
    File.Delete(Path.Combine(src, "Data", "Extra.txt"));
    var built = PatchBuilder.Build(src, site);
    r = await New().RunAsync(false);
    Check(built.Removed.SequenceEqual(new[] { "Data\\Extra.txt" }) && r.Ok && r.Removed.SequenceEqual(new[] { "Data\\Extra.txt" }) && !File.Exists(Path.Combine(game, "Data", "Extra.txt"))
          && File.Exists(Path.Combine(game, "Mine.txt")) && Same("Zircon.exe") && r.RemovalSkipped == null,
          $"a file dropped from the patch is deleted by the next update; files the patch never had stay ({string.Join(",", r.Removed)})");
    r = await New().RunAsync(true);
    Check(r.Ok && r.Removed.Count == 0 && File.Exists(Path.Combine(game, "Mine.txt")), "repair deletes nothing more");

    // An older patch sent Zircon.ini (before PatchIgnore); the new one leaves it out: it is the player's settings now, kept.
    var versions = PatchBuilder.ReadList(Path.Combine(game, "Version.bin"));
    versions.Add(new PatchFile { FileName = "Zircon.ini", CompressedLength = 1, CheckSum = new byte[16] });
    versions.Add(new PatchFile { FileName = "Logs\\old.log", CompressedLength = 1, CheckSum = new byte[16] });
    using (var fs = File.Create(Path.Combine(game, "Version.bin"))) PatchBuilder.WriteList(fs, versions);
    File.WriteAllText(Path.Combine(game, "Zircon.ini"), "the player's settings");
    Directory.CreateDirectory(Path.Combine(game, "Logs")); File.WriteAllText(Path.Combine(game, "Logs", "old.log"), "log");
    r = await New().RunAsync(false);
    Check(r.Ok && r.Removed.Count == 0 && File.Exists(Path.Combine(game, "Zircon.ini")) && File.Exists(Path.Combine(game, "Logs", "old.log")),
          $"settings and logs an older patch sent are not deleted when the patch stops sending them ({string.Join(",", r.Removed)})");

    // A patch built from the wrong folder (it drops most files) deletes nothing.
    string wrong = Path.Combine(work, "lwrong");
    Directory.CreateDirectory(wrong);
    File.WriteAllText(Path.Combine(wrong, "Zircon.exe"), "game v2");
    PatchBuilder.Build(wrong, site);
    r = await New().RunAsync(false);
    Check(r.Ok && r.Removed.Count == 0 && r.RemovalSkipped != null && Same(Path.Combine("Data", "Big.Zl")) && Same(Path.Combine("Data", "Small.txt")),
          $"a patch that drops most installed files deletes none of them ({r.RemovalSkipped})");
    PatchBuilder.Build(src, site);
    r = await New().RunAsync(false);
    Check(r.Ok && r.Removed.Count == 0 && Same(Path.Combine("Data", "Big.Zl")), "the right patch again: nothing to delete");

    var down = await new PatchUpdater { ClientFolder = game, Host = "http://patch.test/missing/", Handler = handler }.RunAsync(false);
    Check(!down.Ok && down.Error.StartsWith("The patch list could not be downloaded"), $"no list on the site: an error, nothing changed ({down.Error})");

    // P4-8: Linux / macOS details (the rules; permissions themselves can only be set on those systems).
    var toSign = PatchUpdater.AppsToSign(new[] { "Zircon.app\\Contents\\MacOS\\Zircon.dll", "Zircon.app\\Contents\\Info.plist", "Data\\Interface.Zl", "Launcher.app\\Contents\\MacOS\\Launcher", "Zircon.exe" });
    Check(toSign.SequenceEqual(new[] { "Launcher.app", "Zircon.app" }), $"macOS: the apps that hold updated files are signed again, once each ({string.Join(", ", toSign)})");

    // P2-16: the patch address the game server gives; each system adds its own folder.
    var arm = PatchUpdater.HostsFromBase("https://cdn.example.com/zircon/patch", System.Runtime.InteropServices.Architecture.Arm64);
    var x64 = PatchUpdater.HostsFromBase("http://192.168.1.5:7100/patch/", System.Runtime.InteropServices.Architecture.X64);
    Check(arm?.Host == "https://cdn.example.com/zircon/patch/" && arm?.MacHost == "https://cdn.example.com/zircon/patch/osx-arm64/" && arm?.LinuxHost == "https://cdn.example.com/zircon/patch/linux-arm64/"
          && x64?.MacHost == "http://192.168.1.5:7100/patch/osx-x64/" && x64?.Host == "http://192.168.1.5:7100/patch/",
          $"the server's patch address: Windows as is, the Mac and Linux their platform folder ({arm?.MacHost}, {x64?.MacHost})");
    Check(PatchUpdater.HostsFromBase("ftp://x/patch/", System.Runtime.InteropServices.Architecture.X64) == null && PatchUpdater.HostsFromBase("", System.Runtime.InteropServices.Architecture.X64) == null
          && PatchUpdater.HostsFromBase("not a url", System.Runtime.InteropServices.Architecture.X64) == null, "a patch address that is not http(s) is ignored");

    // The disconnect packet gained UpdateUrl: an old server's packet (without it) still reads, and an old client reads the new one.
    var newBye = new Library.Network.GeneralPackets.Disconnect { Reason = DisconnectReason.WrongVersion, UpdateUrl = "https://cdn.example.com/p/" };
    byte[] newBytes = newBye.GetPacketBytes();
    var back = (Library.Network.GeneralPackets.Disconnect)Library.Network.Packet.ReceivePacket(newBytes, out byte[] rest1);
    byte[] oldBytes = new byte[4 + 2 + 1]; // length, packet id, Reason (a byte enum)
    BitConverter.GetBytes(oldBytes.Length).CopyTo(oldBytes, 0);
    Array.Copy(newBytes, 4, oldBytes, 4, 2); // the packet id
    oldBytes[6] = (byte)DisconnectReason.WrongVersion;
    byte[] twoPackets = oldBytes.Concat(new Library.Network.GeneralPackets.Ping().GetPacketBytes()).ToArray();
    var oldBack = (Library.Network.GeneralPackets.Disconnect)Library.Network.Packet.ReceivePacket(twoPackets, out byte[] rest2);
    var ping = Library.Network.Packet.ReceivePacket(rest2, out byte[] rest3);
    Check(back.Reason == DisconnectReason.WrongVersion && back.UpdateUrl == "https://cdn.example.com/p/" && rest1.Length == 0
          && oldBack.Reason == DisconnectReason.WrongVersion && oldBack.UpdateUrl == null && ping is Library.Network.GeneralPackets.Ping && rest3.Length == 0,
          $"the disconnect packet carries the patch address; one from an older server (no address) still reads, and the next packet after it too ({back.Reason} {back.UpdateUrl} rest {rest1.Length}; old {oldBack.Reason} {oldBack.UpdateUrl ?? "null"}; next {ping?.GetType().Name} rest {rest3.Length})");
    Check(PatchUpdater.LooksExecutable("Zircon") && PatchUpdater.LooksExecutable("Launcher") && PatchUpdater.LooksExecutable("Zircon.app\\Contents\\MacOS\\Zircon")
          && PatchUpdater.LooksExecutable("libSkiaSharp.dylib") && PatchUpdater.LooksExecutable("runtimes\\linux-x64\\native\\libSkiaSharp.so") && PatchUpdater.LooksExecutable("start.sh")
          && !PatchUpdater.LooksExecutable("Data\\Interface.Zl") && !PatchUpdater.LooksExecutable("Zircon.dll") && !PatchUpdater.LooksExecutable("Map\\0") && !PatchUpdater.LooksExecutable("Zircon.app\\Contents\\Info.plist"),
          "new files that look like programs (apphost, inside .app/Contents/MacOS, .dylib/.so/.sh) are made executable, data files are not");
    string sep = Path.DirectorySeparatorChar.ToString();
    string macBase = Path.GetFullPath(Path.Combine(work, "Games", "Zircon Launcher.app", "Contents", "MacOS")) + sep;
    Check(PatchUpdater.ClientFolderFor(macBase, "") == Path.GetFullPath(Path.Combine(work, "Games")) + sep
          && PatchUpdater.ClientFolderFor(game, "") == Path.GetFullPath(game) + sep
          && PatchUpdater.ClientFolderFor(game, "client") == Path.GetFullPath(Path.Combine(game, "client")),
          "inside a macOS app the client folder is the one holding the app; ClientFolder is relative to the launcher");

    // The launcher's own command line (no window) against a real local web server.
    string launcher = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "Debug", "Client", "Launcher.dll"));
    var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start(); int port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port; l.Stop();
    using var web = new System.Net.HttpListener();
    web.Prefixes.Add($"http://localhost:{port}/p/");
    web.Start();
    _ = Task.Run(async () =>
    {
        while (web.IsListening)
        {
            System.Net.HttpListenerContext c;
            try { c = await web.GetContextAsync(); } catch { break; }
            string name = c.Request.Url!.AbsolutePath.Substring(3);
            string path = Path.Combine(site, Uri.UnescapeDataString(name));
            if (File.Exists(path) && !name.Contains("..")) { byte[] b = File.ReadAllBytes(path); c.Response.ContentLength64 = b.Length; c.Response.OutputStream.Write(b); }
            else c.Response.StatusCode = 404;
            c.Response.Close();
        }
    });
    string cliGame = Path.Combine(work, "lcli");
    Directory.CreateDirectory(cliGame);
    File.WriteAllText(Path.Combine(cliGame, "Launcher.ini"), $"[Patcher]\r\nHost=http://localhost:{port}/p/\r\n");
    (int code, string text) Launch(string args)
    {
        var psi = new ProcessStartInfo("dotnet", $"\"{launcher}\" {args}") { RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEndAsync();
        var errors = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(120_000)) { p.Kill(true); return (-1, "timed out"); } // never left running (it could reach another site)
        return (p.ExitCode, output.Result + errors.Result);
    }
    var (c1, t1) = Launch($"--update --folder \"{cliGame}\"");
    Check(c1 == 0 && t1.Contains("updated 3") && File.ReadAllText(Path.Combine(cliGame, "Zircon.exe")) == "game v2", $"Launcher --update downloads the client over HTTP (exit {c1}; {t1.Trim().Split('\n').Last()})");
    var (c2, t2) = Launch($"--update --repair --folder \"{cliGame}\" --host http://localhost:{port}/p/");
    Check(c2 == 0 && t2.Contains("updated 0"), $"Launcher --update --repair finds nothing to do (exit {c2})");
    // P8-6: a ticked pack is downloaded after the game, an unticked one removed.
    string packHd = Path.Combine(work, "lpackhd");
    Directory.CreateDirectory(Path.Combine(packHd, "Data", "HD"));
    File.WriteAllText(Path.Combine(packHd, "Data", "HD", "Big.Zl"), "big HD");
    PatchBuilder.Build(packHd, Path.Combine(site, PatchBuilder.PacksFolder, "hd-world"), null, pack: true);
    string hdFile = Path.Combine(cliGame, "Data", "HD", "Big.Zl");
    File.WriteAllText(Path.Combine(cliGame, "Launcher.ini"), $"[Patcher]\r\nHost=http://localhost:{port}/p/\r\n[Packs]\r\nHdWorld=True\r\n");
    var (p5, pt5) = Launch($"--update --folder \"{cliGame}\"");
    Check(p5 == 0 && File.Exists(hdFile) && File.ReadAllText(hdFile) == "big HD" && File.Exists(Path.Combine(cliGame, "Version-hd-world.bin")),
          $"Launcher --update with the world HD pack ticked downloads it after the game (exit {p5}; {pt5.Trim().Split('\n').Last()})");
    File.WriteAllText(Path.Combine(cliGame, "Launcher.ini"), $"[Patcher]\r\nHost=http://localhost:{port}/p/\r\n[Packs]\r\nHdWorld=False\r\n");
    var (p6, _) = Launch($"--update --folder \"{cliGame}\"");
    Check(p6 == 0 && !File.Exists(hdFile) && !File.Exists(Path.Combine(cliGame, "Version-hd-world.bin")) && File.ReadAllText(Path.Combine(cliGame, "Zircon.exe")) == "game v2",
          $"unticked, the next update removes the pack and keeps the game (exit {p6})");
    File.WriteAllText(Path.Combine(cliGame, "Launcher.ini"), $"[Patcher]\r\nHost=http://localhost:{port}/p/\r\n");
    File.WriteAllText(Path.Combine(cliGame, "Launcher.ini"), $"[Patcher]\r\nHost=http://localhost:{port}/none/\r\n");
    var (c3, _) = Launch($"--update --folder \"{cliGame}\" --host http://localhost:{port}/none/");
    var (c5, _) = Launch($"--update --folder \"{cliGame}\" --host ftp://example.invalid/");
    Check(c5 == 2, $"--host must be http or https (exit {c5})");
    Check(c3 == 1, $"Launcher --update without a patch list fails (exit {c3})");
    var (c4, _) = Launch($"--update --host http://localhost:{port}/none/ --folder");
    Check(c4 == 2, $"--folder without a folder prints the usage (exit {c4})");
    web.Stop();
}

// The Launcher's Config has a computed property (HostForThisSystem) in its [Patcher] section: reading a Launcher.ini set
// it and threw, so the Launcher died on start whenever the file existed (the Mac package ships one).
{
    string ini = Path.Combine(AppContext.BaseDirectory, "ComputedSettingChecks.ini");
    File.WriteAllText(ini, "[Patcher]\r\nHost=http://read.test/\r\nHostForThisSystem=http://ignored.test/\r\n");
    Exception error = null;
    try { ConfigReader.Load(typeof(ComputedSettingConfig).Assembly); } catch (Exception ex) { error = ex; }
    Check(error == null && ComputedSettingConfig.Host == "http://read.test/" && ComputedSettingConfig.HostForThisSystem == "http://read.test/",
          $"a config file is read past a computed property (Launcher.ini with HostForThisSystem){(error != null ? ": " + error.GetBaseException().Message : "")}");
    error = null;
    try { ConfigReader.Save(typeof(ComputedSettingConfig).Assembly); } catch (Exception ex) { error = ex; }
    string saved = File.Exists(ini) ? File.ReadAllText(ini) : "";
    Check(error == null && saved.Contains("Host=http://read.test/") && !saved.Contains("HostForThisSystem"), "a computed property is not written to the config file");
    File.Delete(ini);
}

// The launcher's language box sets the game's language too (Zircon.ini [Graphics] Language, UTF-16 as the client writes
// it): the line replaced and the rest kept in the same encoding, added where missing, a file made when there is none.
{
    string dir = Path.Combine(Path.GetTempPath(), "zircon-language-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
        string ini = Library.GameLanguage.FilePath(dir);
        File.WriteAllText(ini, "[Window]\r\nSize=1024, 768\r\n[Graphics]\r\nFullScreen=False\r\nLanguage=English\r\n[Sound]\r\nVolume=50\r\n", System.Text.Encoding.Unicode);
        bool read = Library.GameLanguage.Read(dir) == "English";
        bool wrote = Library.GameLanguage.Write(dir, "Chinese");
        byte[] bytes = File.ReadAllBytes(ini);
        string text = File.ReadAllText(ini);
        bool kept = bytes[0] == 0xFF && bytes[1] == 0xFE && text.Contains("Size=1024, 768") && text.Contains("FullScreen=False") && text.Contains("Volume=50")
                    && text.Contains("Language=Chinese") && !text.Contains("Language=English") && Library.GameLanguage.Read(dir) == "Chinese";

        File.WriteAllText(ini, "[Window]\r\nSize=800, 600\r\n[Graphics]\r\nFullScreen=True\r\n", System.Text.Encoding.Unicode);
        bool added = Library.GameLanguage.Read(dir) == null && Library.GameLanguage.Write(dir, "en") && Library.GameLanguage.Read(dir) == "English"
                     && File.ReadAllText(ini).Contains("FullScreen=True");

        File.Delete(ini);
        bool made = Library.GameLanguage.Read(dir) == null && Library.GameLanguage.Write(dir, "中文") && Library.GameLanguage.Read(dir) == "Chinese";
        bool refused = !Library.GameLanguage.Write(dir, "Klingon") && Library.GameLanguage.Read(dir) == "Chinese";
        Check(read && wrote && kept && added && made && refused,
            $"Launcher language: the game's Zircon.ini language read and written, other settings and UTF-16 kept, added or made when missing (read {read}, kept {kept}, added {added}, made {made}, refused {refused})");
    }
    finally { Directory.Delete(dir, true); }
}

Console.WriteLine(failures == 0 ? $"Passed {checks} patch checks." : $"{failures} of {checks} patch checks failed.");
return failures == 0 ? 0 : 1;

/// <summary>Serves a patch output folder at http://patch.test/files/ without a network (and can break one file).</summary>
sealed class FolderHandler(string folder, List<string> served) : HttpMessageHandler
{
    public string Silent;
    public string Corrupt { get; set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string path = request.RequestUri!.AbsolutePath;
        string name = path.StartsWith("/files/") ? Uri.UnescapeDataString(request.RequestUri.PathAndQuery.Substring("/files/".Length)) : "";
        if (!path.StartsWith("/files/")) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        served.Add(name);
        string file = Path.Combine(folder, Uri.UnescapeDataString(path.Substring("/files/".Length)));
        if (!File.Exists(file)) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        byte[] bytes = File.ReadAllBytes(file);
        if (Silent != null && file.EndsWith(Silent))
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StreamContent(new SilentStream()) });
        if (Corrupt != null && file.EndsWith(Corrupt))
        {
            using var ms = new MemoryStream();
            using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, true)) gz.Write("not the file"u8);
            bytes = ms.ToArray();
        }
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }
}

/// <summary>Shaped like the Launcher's Config: a setting and a computed property in one section.</summary>
[ConfigPath(@"./ComputedSettingChecks.ini")]
static class ComputedSettingConfig
{
    [ConfigSection("Patcher")]
    public static string Host { get; set; } = "http://default.test/";
    public static string HostForThisSystem => Host;
}
sealed class ThrowingHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        throw new HttpRequestException("connection refused");
}
/// <summary>A lost connection: nothing comes, and nothing says so.</summary>
sealed class SilentStream : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => 0; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) { await Task.Delay(Timeout.Infinite, CancellationToken.None); return 0; }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
