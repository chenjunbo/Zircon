using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Server.Envir
{
    /// <summary>
    /// The server updating itself. A development machine publishes a version (<see cref="Publish"/>: the server's program
    /// files only, zipped, with server-update.json beside them); the folder is put wherever suits (another server's
    /// /server-update/, a GitHub release, a web or file host, a share or synced folder) and this server's
    /// <see cref="Config.ServerUpdateUrl"/> points at it. The web admin checks, downloads (the package is checked against its
    /// SHA-256) and, when asked, restarts: the world is saved and the server exits, the new version's own program (run from
    /// the unpacked folder) waits for it, copies its files over this folder and starts the server again.
    /// Nothing but program files is ever in a package or overwritten: Server.ini, databases, logs, backups, maps and the
    /// rest of the server's own files are left as they are.
    /// </summary>
    public static class ServerUpdater
    {
        public const string ManifestName = "server-update.json", PackageName = "ZirconServer.zip", VersionFile = "ServerVersion.txt";
        public const string KeyHeader = "X-Update-Key";
        private const string UpdatesFolder = "Updates", NextFolder = "next";

        public sealed class Manifest
        {
            public string Version { get; set; }
            public string Package { get; set; } = PackageName;
            public string Sha256 { get; set; }
            public long Size { get; set; }
            public string Notes { get; set; }
            public DateTime Published { get; set; }
        }

        public sealed class State
        {
            public string Current { get; set; }
            public string Url { get; set; }
            public Manifest Latest { get; set; }
            public bool NewerAvailable { get; set; }
            public bool Downloaded { get; set; }
            public bool Busy { get; set; }
            public string Message { get; set; }
            public DateTime? CheckedAt { get; set; }
        }

        private static readonly object Gate = new();
        private static Manifest _latest;
        private static bool _downloaded, _busy;
        private static string _message;
        private static DateTime? _checkedAt;

        /// <summary>Set when the server is to exit for an update; the program starts the new version once it has exited.</summary>
        public static volatile bool ApplyOnExit;

        /// <summary>The exit code in a container: Docker's restart policy starts it again and the entrypoint installs the update.</summary>
        public const int ContainerUpdateExitCode = 75;

        public static bool InContainer => Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true";

        /// <summary>In a container, updating needs a restart policy, which the container cannot see: docker-compose.yml sets
        /// ZIRCON_UPDATE_RESTART=1 next to restart: unless-stopped.</summary>
        public static bool ContainerCanRestart => Environment.GetEnvironmentVariable("ZIRCON_UPDATE_RESTART") == "1";

        public static string BaseFolder => AppContext.BaseDirectory;
        public static string StagingFolder => Path.Combine(BaseFolder, UpdatesFolder, NextFolder);

        #region Version

        /// <summary>The running version: as the last update wrote it, else the program file's time.</summary>
        public static string CurrentVersion(string folder = null)
        {
            folder ??= BaseFolder;
            string file = Path.Combine(folder, VersionFile);
            try { if (File.Exists(file)) { string v = File.ReadAllText(file).Trim(); if (v.Length > 0) return v; } } catch { }
            string program = Path.Combine(folder, "ServerCore.dll");
            DateTime when = File.Exists(program) ? File.GetLastWriteTimeUtc(program) : DateTime.UtcNow;
            return VersionFor(when);
        }

        public static string VersionFor(DateTime utc) => utc.ToString("yyyy.MM.dd.HHmm");

        /// <summary>Versions are dates with dots (2026.12.28.1530): compared part by part as numbers, then as text.</summary>
        public static int Compare(string a, string b)
        {
            string[] x = (a ?? "").Split('.'), y = (b ?? "").Split('.');
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                string p = i < x.Length ? x[i] : "0", q = i < y.Length ? y[i] : "0";
                int c = long.TryParse(p, out long m) && long.TryParse(q, out long n) ? m.CompareTo(n) : string.CompareOrdinal(p, q);
                if (c != 0) return c;
            }
            return 0;
        }

        #endregion

        #region Publish

        /// <summary>The program files of a server build folder: what a package holds (never data or settings).</summary>
        public static List<string> ProgramFiles(string buildFolder)
        {
            var files = new List<string>();
            foreach (string path in Directory.EnumerateFiles(buildFolder, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(buildFolder, path).Replace('\\', '/');
                if (IsProgramFile(relative)) files.Add(relative);
            }
            files.Sort(StringComparer.Ordinal);
            return files;
        }

        public static bool IsProgramFile(string relative)
        {
            relative = relative.Replace('\\', '/');
            if (relative.StartsWith("wwwroot/", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("runtimes/", StringComparison.OrdinalIgnoreCase)) return true;
            if (relative.Contains('/')) return false; // Database/, Logs/, Backup/, Map/, Patch/, Updates/ ...: the server's own
            string name = relative;
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext == ".dll" || ext == ".exe" || ext == ".pdb") return !name.StartsWith("Plugin.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("PluginCore", StringComparison.OrdinalIgnoreCase);
            if (name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)) return true;
            return name == "ServerCore" || name == "createdump";
        }

        /// <summary>Writes the package and its manifest into <paramref name="output"/>; returns the manifest.</summary>
        public static Manifest Publish(string buildFolder, string output, string version = null, string notes = null)
        {
            buildFolder = Path.GetFullPath(buildFolder);
            if (!File.Exists(Path.Combine(buildFolder, "ServerCore.dll"))) throw new FileNotFoundException("ServerCore.dll is not in " + buildFolder);
            Directory.CreateDirectory(output);
            version = string.IsNullOrWhiteSpace(version) ? VersionFor(DateTime.UtcNow) : version.Trim();
            string package = Path.Combine(output, PackageName);
            string temp = package + ".tmp";
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                foreach (string relative in ProgramFiles(buildFolder))
                    zip.CreateEntryFromFile(Path.Combine(buildFolder, relative), relative, CompressionLevel.Optimal);
                var entry = zip.CreateEntry(VersionFile);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(version);
            }
            File.Move(temp, package, true);
            var manifest = new Manifest { Version = version, Package = PackageName, Sha256 = Sha256Of(package), Size = new FileInfo(package).Length, Notes = notes ?? "", Published = DateTime.UtcNow };
            File.WriteAllText(Path.Combine(output, ManifestName), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            return manifest;
        }

        public static string Sha256Of(string file)
        {
            using var stream = File.OpenRead(file);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }

        #endregion

        #region Fetching

        /// <summary>The manifest's address from the configured one (a folder, or the manifest itself).</summary>
        public static string ManifestAddress(string url)
        {
            url = (url ?? "").Trim();
            if (url.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return url;
            if (IsWeb(url)) return url.TrimEnd('/') + "/" + ManifestName;
            return Path.Combine(url, ManifestName);
        }

        public static string PackageAddress(string url, Manifest manifest)
        {
            string name = string.IsNullOrWhiteSpace(manifest.Package) ? PackageName : manifest.Package;
            if (name.Contains("..") || name.Contains('/') || name.Contains('\\')) throw new InvalidDataException("Bad package name: " + name);
            string manifestAt = ManifestAddress(url);
            if (IsWeb(manifestAt)) return manifestAt[..(manifestAt.LastIndexOf('/') + 1)] + Uri.EscapeDataString(name);
            return Path.Combine(Path.GetDirectoryName(manifestAt) ?? "", name);
        }

        public static bool IsWeb(string url) =>
            url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        private static HttpClient NewClient()
        {
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ZirconServer-Updater");
            if (!string.IsNullOrEmpty(Config.ServerUpdateKey)) client.DefaultRequestHeaders.Add(KeyHeader, Config.ServerUpdateKey);
            return client;
        }

        private static async Task<Stream> Open(string address, CancellationToken token)
        {
            if (!IsWeb(address))
            {
                if (address.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) address = new Uri(address).LocalPath;
                return File.OpenRead(Library.PathUtil.Native(address));
            }
            var client = NewClient();
            var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode) throw new IOException($"{(int)response.StatusCode} {response.ReasonPhrase}: {address}");
            return await response.Content.ReadAsStreamAsync(token);
        }

        public static async Task<Manifest> FetchManifest(string url, CancellationToken token = default)
        {
            await using var stream = await Open(ManifestAddress(url), token);
            var manifest = await JsonSerializer.DeserializeAsync<Manifest>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, token);
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version) || string.IsNullOrWhiteSpace(manifest.Sha256))
                throw new InvalidDataException("server-update.json has no version or checksum");
            return manifest;
        }

        #endregion

        #region The web admin's steps

        public static State Status()
        {
            lock (Gate)
                return new State
                {
                    Current = CurrentVersion(),
                    Url = Config.ServerUpdateUrl,
                    Latest = _latest,
                    NewerAvailable = _latest != null && Compare(_latest.Version, CurrentVersion()) > 0,
                    Downloaded = _downloaded && _latest != null && Directory.Exists(StagingFolder),
                    Busy = _busy,
                    Message = _message,
                    CheckedAt = _checkedAt,
                };
        }

        private static bool Begin(string what)
        {
            lock (Gate)
            {
                if (_busy) return false;
                _busy = true;
                _message = what;
                return true;
            }
        }

        private static void End(string message)
        {
            lock (Gate) { _busy = false; _message = message; }
            SEnvir.Log("[Server update] " + message);
        }

        public static async Task<State> Check()
        {
            if (string.IsNullOrWhiteSpace(Config.ServerUpdateUrl)) { lock (Gate) _message = "没有设置更新地址（[ServerUpdate] ServerUpdateUrl）"; return Status(); }
            if (!Begin("正在检查更新…")) return Status();
            try
            {
                var manifest = await FetchManifest(Config.ServerUpdateUrl);
                lock (Gate)
                {
                    if (_latest == null || _latest.Version != manifest.Version || _latest.Sha256 != manifest.Sha256) _downloaded = false;
                    _latest = manifest;
                    _checkedAt = DateTime.UtcNow;
                }
                string current = CurrentVersion();
                End(Compare(manifest.Version, current) > 0 ? $"有新版本 {manifest.Version}（现在 {current}）" : $"已是最新（{current}，更新地址上是 {manifest.Version}）");
            }
            catch (Exception ex) { End("检查更新失败：" + ex.Message); }
            return Status();
        }

        public static async Task<State> Download()
        {
            Manifest manifest;
            lock (Gate) manifest = _latest;
            if (manifest == null) { lock (Gate) _message = "请先检查更新"; return Status(); }
            if (!Begin($"正在下载 {manifest.Version}…")) return Status();
            try
            {
                string folder = Path.Combine(BaseFolder, UpdatesFolder);
                Directory.CreateDirectory(folder);
                string zip = Path.Combine(folder, "download.zip");
                await using (var source = await Open(PackageAddress(Config.ServerUpdateUrl, manifest), CancellationToken.None))
                await using (var target = File.Create(zip))
                    await source.CopyToAsync(target);
                string sum = Sha256Of(zip);
                if (!sum.Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase)) { File.Delete(zip); throw new InvalidDataException("校验值不对，下载的文件已删除"); }
                Unpack(zip, StagingFolder);
                File.Delete(zip);
                lock (Gate) _downloaded = true;
                End($"{manifest.Version} 已下载，可以更新并重启");
            }
            catch (Exception ex) { End("下载失败：" + ex.Message); }
            return Status();
        }

        /// <summary>Unpacks a package into an empty folder, refusing names that leave it or are not program files.</summary>
        public static void Unpack(string zip, string folder)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            string root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
            using var archive = ZipFile.OpenRead(zip);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                if (entry.FullName != VersionFile && !IsProgramFile(entry.FullName)) throw new InvalidDataException("Not a program file: " + entry.FullName);
                string target = Path.GetFullPath(Path.Combine(folder, entry.FullName));
                if (!target.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException("Bad path: " + entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, true);
            }
            if (!File.Exists(Path.Combine(folder, "ServerCore.dll"))) throw new InvalidDataException("The package has no ServerCore.dll");
        }

        /// <summary>True when a downloaded version is ready: the caller saves the world and exits; <see cref="StartApply"/> follows.</summary>
        public static bool ReadyToApply()
        {
            var state = Status();
            return state.Downloaded && !state.Busy;
        }

        #endregion

        #region Applying

        /// <summary>
        /// Called once the server has saved and is exiting: starts the new version's program from the unpacked folder to copy
        /// itself over this one and start the server again (with the same arguments).
        /// </summary>
        public static bool StartApply(string[] args)
        {
            string staged = StagingFolder;
            string program = ProgramIn(staged);
            if (program == null) { SEnvir.Log("[Server update] The unpacked version has no program; not applied."); return false; }
            var info = Launch(program);
            info.WorkingDirectory = staged;
            info.ArgumentList.Add("--apply-update");
            info.ArgumentList.Add(BaseFolder);
            info.ArgumentList.Add(Environment.ProcessId.ToString());
            foreach (string arg in args) info.ArgumentList.Add(arg);
            Process.Start(info);
            return true;
        }

        private static string ProgramIn(string folder)
        {
            string exe = Path.Combine(folder, OperatingSystem.IsWindows() ? "ServerCore.exe" : "ServerCore");
            if (File.Exists(exe)) return exe;
            string dll = Path.Combine(folder, "ServerCore.dll");
            return File.Exists(dll) ? dll : null;
        }

        private static ProcessStartInfo Launch(string program) =>
            program.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? new ProcessStartInfo("dotnet") { ArgumentList = { program }, UseShellExecute = false }
                : new ProcessStartInfo(program) { UseShellExecute = false };

        /// <summary>
        /// The new version's side (ServerCore --apply-update &lt;server folder&gt; &lt;old process id&gt; [its arguments]): waits
        /// for the old server to exit, copies its own program files over the server's and starts it again. Logged to
        /// Logs/ServerUpdate.log in the server folder.
        /// </summary>
        public static int Apply(string target, int oldProcess, string[] restartArgs, string source = null)
        {
            source ??= AppContext.BaseDirectory;
            target = Path.GetFullPath(target);
            string log = Path.Combine(target, "Logs", "ServerUpdate.log");
            void Log(string text)
            {
                try { Directory.CreateDirectory(Path.GetDirectoryName(log)!); File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}"); } catch { }
            }
            try
            {
                if (oldProcess > 0)
                {
                    try
                    {
                        using var old = Process.GetProcessById(oldProcess);
                        if (!old.WaitForExit(TimeSpan.FromMinutes(3))) { Log("The old server did not exit in 3 minutes; not applied."); return 1; }
                    }
                    catch (ArgumentException) { } // already gone
                }

                int copied = 0;
                foreach (string relative in ProgramFiles(source).Append(VersionFile))
                {
                    string from = Path.Combine(source, relative);
                    if (!File.Exists(from)) continue;
                    string to = Path.Combine(target, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    for (int attempt = 0; ; attempt++)
                    {
                        try { File.Copy(from, to, true); break; }
                        catch (IOException) when (attempt < 20) { Thread.Sleep(500); } // the old program's files let go a moment after it exits
                    }
                    copied++;
                }
                string version = CurrentVersion(target);
                Log($"Updated to {version}: {copied} file(s) copied.");

                if (restartArgs != null)
                {
                    string program = ProgramIn(target);
                    var info = Launch(program);
                    info.WorkingDirectory = target;
                    foreach (string arg in restartArgs) info.ArgumentList.Add(arg);
                    Process.Start(info);
                    Log("Server started again.");
                }
                return 0;
            }
            catch (Exception ex)
            {
                Log("Update failed: " + ex);
                return 1;
            }
        }

        #endregion
    }
}
