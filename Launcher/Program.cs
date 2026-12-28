using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Library;

namespace Launcher
{
    static class Program
    {
        /// <summary>The client folder: where the launcher is, or <c>--folder</c>.</summary>
        public static string ClientFolder { get; private set; } = AppContext.BaseDirectory;

        /// <summary>
        /// <c>Launcher</c> opens the window. <c>Launcher --update [--repair]</c> updates without a window (for servers, scripts
        /// and tests) and exits 0 when every file is up to date, 1 when some failed, 2 for wrong arguments, 3 when the launcher
        /// must be started again. <c>--folder path</c> updates that client folder, with the [Patcher] settings of its own
        /// Launcher.ini, instead of the launcher's; <c>--host url</c> sets the patch site for this run only.
        /// </summary>
        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (o, e) => LauncherLog.Write("Unhandled error: " + e.ExceptionObject);
            TaskScheduler.UnobservedTaskException += (o, e) => LauncherLog.Write("Unobserved task error: " + e.Exception);
            LauncherLog.Write($"Started {Environment.OSVersion} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, program {AppContext.BaseDirectory}, args [{string.Join(" ", args)}]");
            try
            {
                return Run(args);
            }
            catch (Exception ex)
            {
                LauncherLog.Write("Failed: " + ex);
                throw;
            }
        }

        private static int Run(string[] args)
        {
            int f = Array.IndexOf(args, "--folder");
            if (f >= 0)
            {
                if (f + 1 >= args.Length || !Directory.Exists(args[f + 1])) { Console.Error.WriteLine("Usage: Launcher [--update [--repair]] [--folder <client folder>]"); return 2; }
                ClientFolder = Path.GetFullPath(args[f + 1]);
            }
            int h = Array.IndexOf(args, "--host");
            string host = h >= 0 && h + 1 < args.Length ? args[h + 1] : null;
            if (h >= 0 && (host == null || !Uri.TryCreate(host, UriKind.Absolute, out Uri hostUri) || (hostUri.Scheme != "http" && hostUri.Scheme != "https")))
            {
                Console.Error.WriteLine("--host needs an http:// or https:// address");
                return 2;
            }
            // ConfigReader reads Launcher.ini next to the program; another folder's own file is read here.
            if (f >= 0) LoadPatcherSettings(Path.Combine(ClientFolder, "Launcher.ini"));
            else
            {
                ConfigReader.Load(Assembly.GetAssembly(typeof(Config)));
                ClientFolder = PatchUpdater.ClientFolderFor(AppContext.BaseDirectory, Config.ClientFolder);
                Directory.CreateDirectory(ClientFolder);
            }
            // P2-16: the game passes the patch address its server gave (version too old): used now and kept in Launcher.ini.
            int pb = Array.IndexOf(args, "--patch-base");
            if (pb >= 0 && host == null)
            {
                var hosts = pb + 1 < args.Length ? PatchUpdater.HostsFromBase(args[pb + 1], System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture) : null;
                if (hosts == null) LauncherLog.Write("--patch-base ignored: not an http(s) address");
                else
                {
                    (Config.Host, Config.MacHost, Config.LinuxHost) = hosts.Value;
                    LauncherLog.Write("Patch site from the game server: " + Config.HostForThisSystem);
                }
            }
            Directory.SetCurrentDirectory(ClientFolder);
            LauncherLog.Folder = Path.Combine(ClientFolder, "Logs");
            LauncherLog.Write($"Client folder {ClientFolder}, patch site {(host ?? Config.HostForThisSystem)}");
            if (host != null) { Config.Host = host; Config.MacHost = Config.LinuxHost = ""; }
            PatchUpdater.CleanUp(ClientFolder);
            Text.Choose(ClientFolder);

            if (args.Contains("--update"))
            {
                int code = RunConsole(args.Contains("--repair")).GetAwaiter().GetResult();
                if (f < 0 && host == null) ConfigReader.Save(typeof(Config).Assembly);
                return code;
            }

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            if (f < 0 && host == null) ConfigReader.Save(typeof(Config).Assembly); // a --folder / --host run does not change the launcher's own file
            return 0;
        }

        /// <summary>The [Patcher] keys of a Launcher.ini (Host, UseLogin, Username, Password) and its [Packs] choices.</summary>
        private static void LoadPatcherSettings(string path)
        {
            if (!File.Exists(path)) return;
            string section = "";
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.StartsWith("[") && line.EndsWith("]")) { section = line[1..^1].Trim(); continue; }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line[..eq].Trim(), value = line[(eq + 1)..].Trim();
                if (section.Equals("Packs", StringComparison.OrdinalIgnoreCase))
                {
                    if (key == "HdInterface") Config.HdInterface = bool.TryParse(value, out bool on) && on;
                    if (key == "HdWorld") Config.HdWorld = bool.TryParse(value, out bool on2) && on2;
                    continue;
                }
                if (!section.Equals("Patcher", StringComparison.OrdinalIgnoreCase)) continue;
                switch (key)
                {
                    case "Host": Config.Host = value; break;
                    case "UseLogin": Config.UseLogin = bool.TryParse(value, out bool b) && b; break;
                    case "Username": Config.Username = value; break;
                    case "Password": Config.Password = value; break;
                    case "MacHost": Config.MacHost = value; break;
                    case "LinuxHost": Config.LinuxHost = value; break;
                }
            }
        }

        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

        public static PatchUpdater NewUpdater() => new PatchUpdater
        {
            ClientFolder = ClientFolder,
            Host = Config.HostForThisSystem,
            Username = Config.UseLogin ? Config.Username : null,
            Password = Config.UseLogin ? Config.Password : null,
        };

        /// <summary>P8-6: an optional pack's updater (its patch site is under the main one's packs/ folder).</summary>
        public static PatchUpdater NewPackUpdater(string pack) => new PatchUpdater
        {
            ClientFolder = ClientFolder,
            // The packs sit under this system's patch site (a Mac's MacHost, not Host, which may be another server).
            Host = PatchUpdater.PackHost(Config.HostForThisSystem, pack),
            Pack = pack,
            Username = Config.UseLogin ? Config.Username : null,
            Password = Config.UseLogin ? Config.Password : null,
        };

        /// <summary>
        /// After the game's update: installs or updates the packs the player ticked, removes the ones unticked since.
        /// The result is the game's with the packs' files added in.
        /// </summary>
        public static async Task UpdatePacks(PatchUpdateResult result, bool repair, Action<PatchProgress> progress)
        {
            foreach (string pack in PatchBuilder.OptionalPacks)
            {
                if (!Config.PackWanted(pack))
                {
                    if (!PatchUpdater.PackInstalled(ClientFolder, pack)) continue;
                    int removed = NewPackUpdater(pack).RemovePack();
                    LauncherLog.Write($"Pack {pack} removed ({removed} files)");
                    continue;
                }
                var updater = NewPackUpdater(pack);
                if (progress != null) updater.Progress += progress;
                PatchUpdateResult r = await updater.RunAsync(repair);
                LauncherLog.Write(r.Ok ? $"Pack {pack}: checked {r.Checked}, updated {r.Updated.Count}, failed {r.Failed.Count}" : $"Pack {pack} failed: {r.Error}");
                if (r.Refused.Count > 0) LauncherLog.Write($"Pack {pack}: left alone (a pack may not install them): {string.Join(", ", r.Refused)}");
                if (!r.Ok && r.NotOffered) { result.PacksNotOffered.Add(pack); continue; } // the server has no such pack: nothing failed
                if (!r.Ok) { result.Failed.Add(pack + ": " + r.Error); continue; }
                result.Updated.AddRange(r.Updated);
                result.Removed.AddRange(r.Removed);
                result.Failed.AddRange(r.Failed);
            }
        }

        private static async Task<int> RunConsole(bool repair)
        {
            var updater = NewUpdater();
            string last = null;
            void Print(PatchProgress p) { if (p.Status != last) { last = p.Status; Console.WriteLine(p.Status + (p.Total > 0 ? $" ({p.Done}/{p.Total} bytes)" : "")); } }
            updater.Progress += Print;
            PatchUpdateResult r = await updater.RunAsync(repair);
            if (r.Ok) await UpdatePacks(r, repair, Print);
            LauncherLog.Write(r.Ok ? $"Update: checked {r.Checked}, updated {r.Updated.Count}, removed {r.Removed.Count}, failed {r.Failed.Count}" : "Update failed: " + r.Error);
            if (!r.Ok) { Console.Error.WriteLine(r.Error); return 1; }
            Console.WriteLine($"Checked {r.Checked} file(s), updated {r.Updated.Count}, removed {r.Removed.Count}, failed {r.Failed.Count}.");
            foreach (string f in r.Removed) Console.WriteLine("Removed: " + f);
            if (r.RemovalSkipped != null) Console.WriteLine("Nothing removed: " + r.RemovalSkipped);
            foreach (string f in r.Failed) Console.Error.WriteLine("Failed: " + f);
            if (r.RestartNeeded) { Console.WriteLine("The launcher's own files were updated: start it again."); return 3; }
            return r.Failed.Count == 0 ? 0 : 1;
        }

        public static string GameFile()
        {
            if (!string.IsNullOrWhiteSpace(Config.ClientFileName)) return Path.Combine(ClientFolder, Config.ClientFileName.Trim());
            if (OperatingSystem.IsWindows()) return Path.Combine(ClientFolder, "Zircon.exe");
            if (OperatingSystem.IsMacOS() && Directory.Exists(Path.Combine(ClientFolder, "Zircon.app"))) return Path.Combine(ClientFolder, "Zircon.app");
            return Path.Combine(ClientFolder, "Zircon");
        }
    }
}
