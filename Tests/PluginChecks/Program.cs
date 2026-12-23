// T-PLUGIN (P3-5): loads Tests/PluginSample with PluginCore's loader, then drives PluginStandalone on a copy of the
// official System.db (ZIRCON_TEST_DATA, default D:\code\ZirconTestData). Prints "Passed N plugin checks."
using System.Diagnostics;
using Library.SystemModels;
using MirDB;
using PluginCore;

int checks = 0, failures = 0;
void Check(bool ok, string name) { checks++; Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) failures++; }

string tests = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
string sampleDll = Path.Combine(tests, "PluginSample", "bin", "Debug", "net10.0", "Plugin.Sample.dll");
string standaloneDll = Path.GetFullPath(Path.Combine(tests, "..", "PluginStandalone", "bin", "Debug", "net10.0", "PluginStandalone.dll"));
string testData = Environment.GetEnvironmentVariable("ZIRCON_TEST_DATA") ?? @"D:\code\ZirconTestData";
string officialDb = Path.Combine(testData, "official-db-20251014", "Database", "System.db");
Check(File.Exists(sampleDll) && File.Exists(standaloneDll), "the sample plugin and PluginStandalone are built");

string work = Path.Combine(Path.GetTempPath(), "ZirconPluginChecks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(work);
try
{
    // Loader: a folder with the plugin and a file that is not one.
    string pluginDir = Path.Combine(work, "plugins");
    Directory.CreateDirectory(pluginDir);
    File.Copy(sampleDll, Path.Combine(pluginDir, "Plugin.Sample.dll"));
    File.WriteAllText(Path.Combine(pluginDir, "Plugin.Broken.dll"), "not a dll");
    File.WriteAllText(Path.Combine(pluginDir, "Other.dll"), "ignored");
    var logs = new List<string>();
    var loader = new PluginLoader((n, m) => logs.Add($"{n}: {m}"), "PluginChecks", Path.Combine(work, "data"));
    var files = PluginLoader.FindFiles(pluginDir, pluginDir);
    Check(files.Count == 2 && files.All(f => Path.GetFileName(f).StartsWith("Plugin.")), $"only Plugin.*.dll files are found, each once ({files.Count})");
    loader.LoadAll(files);
    var sample = loader.Find("sample");
    Check(sample != null && sample.Actions.Count == 5 && logs.Any(l => l == "Sample: Hello from PluginChecks."), "the plugin is loaded, initialised with the host and found by name (any case)");
    Check(loader.Errors.Count == 1 && Path.GetFileName(loader.Errors[0].File) == "Plugin.Broken.dll", "a broken file is reported, the others still load");
    var repeat = sample.Actions.First(a => a.Key == "repeat");
    Check(PluginLoader.CheckValues(repeat, new Dictionary<string, string> { ["times"] = "abc" }, out _) != null
          && PluginLoader.CheckValues(repeat, new Dictionary<string, string> { ["shout"] = "yes" }, out _) != null
          && PluginLoader.CheckValues(repeat, null, out var defaults) == null && defaults["word"] == "hi", "parameters are checked by kind and default when missing");
    Check(PluginLoader.CheckValues(sample.Actions.First(a => a.Key == "add-suffix"), new Dictionary<string, string>(), out _) != null, "a required parameter must be given");
    var (ok1, m1) = PluginLoader.Run(sample, sample.Actions.First(a => a.Key == "fail"), null, null, new());
    var (ok2, m2) = PluginLoader.Run(sample, sample.Actions.First(a => a.Key == "crash"), null, null, new());
    Check(!ok1 && m1 == "The sample says no." && !ok2 && m2.Contains("boom") && logs.Any(l => l.Contains("crash failed")), "failures come back as messages; a crash is also logged");
    Check(Directory.Exists(Path.Combine(work, "data")) == false && sample.Host.PluginFolder == Path.Combine(work, "data", "Sample") && Directory.Exists(sample.Host.PluginFolder),
          "a plugin gets its own folder when it asks for one");

    // PluginStandalone on a copy of the official data.
    if (!File.Exists(officialDb)) { Check(false, $"official System.db at {officialDb}"); return 1; }
    string db = Path.Combine(work, "db");
    Directory.CreateDirectory(db);
    File.Copy(officialDb, Path.Combine(db, "System.db"));
    (int Code, string Out) Tool(params string[] a)
    {
        var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = pluginDir };
        psi.ArgumentList.Add(standaloneDll);
        foreach (string s in a) psi.ArgumentList.Add(s);
        using var p = Process.Start(psi)!;
        string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, o);
    }
    var list = Tool(db, "list");
    Check(list.Code == 0 && list.Out.Contains("Sample (Plugin.Sample.dll)") && list.Out.Contains("add-suffix [row of ItemInfo] [changes data]"), "list shows the plugins found in the current folder and their actions");
    var count = Tool(db, "run", "Sample", "count-items");
    Check(count.Code == 0 && System.Text.RegularExpressions.Regex.IsMatch(count.Out, @"\d{3,} items"), $"a global action runs on the database ({count.Out.Split('\n').LastOrDefault(l => l.Contains("items"))?.Trim()})");

    var s0 = new Session(SessionMode.System, db + Path.DirectorySeparatorChar, Path.Combine(db, "bk") + Path.DirectorySeparatorChar) { BackUp = false };
    s0.Initialize(typeof(ItemInfo).Assembly);
    var first = s0.GetCollection<ItemInfo>().Binding.First();
    string name = first.ItemName; int idx = first.Index;
    byte[] before = File.ReadAllBytes(Path.Combine(db, "System.db"));

    var dry = Tool(db, "run", "Sample", "add-suffix", "--row", $"ItemInfo:{idx}", "suffix=-X");
    Check(dry.Code == 0 && dry.Out.Contains("Not saved") && File.ReadAllBytes(Path.Combine(db, "System.db")).SequenceEqual(before), "without --save System.db is left as it was");
    var saved = Tool(db, "run", "Sample", "add-suffix", "--row", $"ItemInfo:{idx}", "suffix=-X", "--save");
    var s1 = new Session(SessionMode.System, db + Path.DirectorySeparatorChar, Path.Combine(db, "bk") + Path.DirectorySeparatorChar) { BackUp = false };
    s1.Initialize(typeof(ItemInfo).Assembly);
    Check(saved.Code == 0 && s1.GetCollection<ItemInfo>().Binding.First(i => i.Index == idx).ItemName == name + "-X", $"with --save the change is written ({name} → {name}-X)");
    Check(Tool(db, "run", "Sample", "add-suffix", "suffix=-X").Code == 2 && Tool(db, "run", "Sample", "add-suffix", "--row", "ItemInfo:99999999", "suffix=a").Code == 2,
          "a row action without a row, or with a missing row, is wrong use (exit 2)");
    Check(Tool(db, "run", "Sample", "fail").Code == 1 && Tool(db, "run", "Sample", "crash").Code == 1, "a failing action exits 1");
    Check(Tool(db, "run", "Nope", "x").Code == 2 && Tool(db, "frobnicate").Code == 2 && Tool(Path.Combine(work, "nowhere"), "list").Code == 2, "unknown plugins, commands and folders exit 2");
}
finally
{
    try { Directory.Delete(work, true); } catch { }
}
Console.WriteLine(failures == 0 ? $"Passed {checks} plugin checks." : $"FAILED {failures} of {checks} plugin checks.");
return failures == 0 ? 0 : 1;
