using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Library
{
    /// <summary>What the updater is doing, for the launcher's window or console.</summary>
    public sealed class PatchProgress
    {
        public string Status { get; init; }
        /// <summary>Compressed bytes downloaded so far and in all (0 until the files are checked).</summary>
        public long Done { get; init; }
        public long Total { get; init; }
    }

    public sealed class PatchUpdateResult
    {
        public bool Ok { get; init; }
        public string Error { get; init; }
        public int Checked { get; init; }
        public List<string> Updated { get; } = new();
        public List<string> Failed { get; } = new();
        /// <summary>Files a pack's list names that a pack may not install (not art under Data, or the game's own): left alone, not a failure.</summary>
        public List<string> Refused { get; } = new();
        /// <summary>Files an earlier update installed that the patch no longer has: deleted.</summary>
        public List<string> Removed { get; } = new();
        /// <summary>Set when the patch drops more than half of the files installed before: nothing was deleted (a patch built from the wrong folder?).</summary>
        public string RemovalSkipped { get; set; }
        /// <summary>Files that were in use (the running launcher's own files) were replaced: start the launcher again.</summary>
        public bool RestartNeeded { get; set; }
        /// <summary>The site has no patch list at all (404): for a pack, this server does not offer it (not a failure).</summary>
        public bool NotOffered { get; set; }
        /// <summary>Packs the player ticked that this server does not offer.</summary>
        public List<string> PacksNotOffered { get; } = new();

        /// <summary>One of the launcher's own files: Launcher.* beside the game (Windows), or anything in Launcher.app (macOS).</summary>
        public static bool IsLauncherFile(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.Replace('\\', '/');
            if (n.StartsWith("Launcher.app/", StringComparison.OrdinalIgnoreCase)) return true;
            return !n.Contains('/') && n.StartsWith("Launcher.", StringComparison.OrdinalIgnoreCase)
                   && !n.EndsWith(".ini", StringComparison.OrdinalIgnoreCase); // the player's settings are not the program
        }
    }

    /// <summary>
    /// P3-1: the launcher's update, without a window (any OS). Same steps and files as the upstream Launcher (LMain):
    /// download <c>PList.Bin</c> from the patch site, compare with <c>Version.bin</c> and the files' MD5, download the
    /// changed files' <c>.gz</c> copies into <c>Patch/</c>, unpack them, write <c>Version.bin</c>.
    /// Differences: a list entry that would leave the client folder is refused; a file listed in Version.bin but missing on
    /// disk is downloaded again; every unpacked file is checked against its MD5; a file that is in use (the running launcher's
    /// own files, a running game) is replaced by renaming it to <c>.old</c> first (allowed on Windows, Linux and macOS), so no
    /// Patcher.exe is needed; <see cref="CleanUp"/> removes the <c>.old</c> files at the next start.
    /// </summary>
    public sealed class PatchUpdater
    {
        public const string VersionFileName = "Version.bin", PatchFolderName = "Patch";

        /// <summary>P8-6: the optional pack this updater installs (<see cref="PatchBuilder.OptionalPacks"/>), or null for the game itself.
        /// A pack keeps its own list of installed files, so the game's update never removes a pack's files and the other way round.</summary>
        public string Pack { get; init; }
        public string InstalledListName => Pack == null ? VersionFileName : $"Version-{Pack}.bin";

        /// <summary>A pack's patch site under the game's (packs are the same on every system).</summary>
        public static string PackHost(string host, string pack) => (host.EndsWith("/") ? host : host + "/") + PatchBuilder.PacksFolder + "/" + pack + "/";

        /// <summary>A list of installed files; null when there is none or it was cut short (the disk was full, the program was ended).</summary>
        private List<PatchFile> ReadInstalled(string name)
        {
            try { return PatchBuilder.ReadList(Path.Combine(ClientFolder, name)); }
            catch (Exception ex) when (ex is IOException or FormatException or ArgumentException or OutOfMemoryException or OverflowException) { return null; }
        }

        /// <summary>The names the game's own patch installed (Version.bin): a pack never writes or deletes those.</summary>
        private HashSet<string> GameFiles() =>
            new HashSet<string>((ReadInstalled(VersionFileName) ?? new List<PatchFile>()).Select(f => f.FileName),
                StringComparer.OrdinalIgnoreCase);

        public static bool PackInstalled(string clientFolder, string pack) => File.Exists(Path.Combine(clientFolder, $"Version-{pack}.bin"));

        /// <summary>Removes what this pack installed (only the files its own list names) and its list. Returns how many files went.</summary>
        public int RemovePack()
        {
            if (Pack == null) throw new InvalidOperationException("Not a pack.");
            string list = Path.Combine(ClientFolder, InstalledListName);
            List<PatchFile> installed = PatchBuilder.ReadListStart(list); // of a list cut short, what it still names
            HashSet<string> game = GameFiles();
            int removed = 0;
            var left = new List<PatchFile>();
            foreach (PatchFile file in installed ?? new List<PatchFile>())
            {
                // Only the pack's own art: never a file the game's patch has (or one a pack may not carry).
                if (!PatchBuilder.PackFileAllowed(file.FileName) || game.Contains(file.FileName)) continue;
                string local = LocalPath(file.FileName);
                if (local == null || !File.Exists(local)) continue;
                try { File.Delete(local); removed++; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left.Add(file); } // in use (the game is running): next time
            }
            if (left.Count > 0) PathUtil.WriteSafely(list, name => { using var fs = File.Create(name); PatchBuilder.WriteList(fs, left); });
            else if (File.Exists(list)) File.Delete(list);
            return removed;
        }

        /// <summary>The client folder (where the game files go).</summary>
        public string ClientFolder { get; init; }
        /// <summary>The patch site, ending with '/', e.g. <c>https://example.com/patch/</c> or a ServerCore's <c>/patch/</c>.</summary>
        public string Host { get; init; }
        /// <summary>HTTP basic sign-in to the patch site (Launcher.ini UseLogin).</summary>
        public string Username { get; init; }
        public string Password { get; init; }
        public HttpMessageHandler Handler { get; init; }

        public event Action<PatchProgress> Progress;

        private long _done, _total;
        private void Report(string status) => Progress?.Invoke(new PatchProgress { Status = status, Done = Interlocked.Read(ref _done), Total = _total });

        /// <summary>The list of files renamed to .old because they were in use (removed by <see cref="CleanUp"/>).</summary>
        public const string OldFilesList = "Version.bin.old";

        /// <summary>macOS: the apps whose files were being changed and which are not signed again yet, one a line.</summary>
        public const string UnsignedAppsList = "Version.bin.sign";

        /// <summary>How long a download may bring nothing before it counts as failed (a lost connection says nothing by itself).</summary>
        public TimeSpan StallTime { get; set; } = TimeSpan.FromSeconds(60);

        /// <summary>The apps an interrupted update left unsigned.</summary>
        public static List<string> UnsignedApps(string clientFolder)
        {
            string list = Path.Combine(clientFolder, UnsignedAppsList);
            return File.Exists(list) ? File.ReadAllLines(list).Where(l => !string.IsNullOrWhiteSpace(l)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : new List<string>();
        }

        /// <summary>Writes that list; none: no file.</summary>
        public static void SaveUnsignedApps(string clientFolder, IReadOnlyCollection<string> apps)
        {
            string list = Path.Combine(clientFolder, UnsignedAppsList);
            if (apps.Count == 0) File.Delete(list); else PathUtil.WriteSafely(list, file => File.WriteAllLines(file, apps));
        }

        /// <summary>Removes the .old copies an earlier update left (call when the launcher starts). Returns how many went.</summary>
        public static int CleanUp(string clientFolder)
        {
            string list = Path.Combine(clientFolder, OldFilesList);
            if (!File.Exists(list)) return 0;
            int removed = 0;
            var left = new List<string>();
            foreach (string line in File.ReadAllLines(list))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string path = Path.Combine(clientFolder, line);
                if (!path.EndsWith(".old", StringComparison.Ordinal)) continue;
                try { if (File.Exists(path)) File.Delete(path); removed++; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left.Add(line); }
            }
            if (left.Count == 0) File.Delete(list); else File.WriteAllLines(list, left);
            return removed;
        }

        /// <summary>The local path of a list entry, or null when it would leave the client folder.</summary>
        public string LocalPath(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;
            string root = Path.GetFullPath(ClientFolder);
            if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
            string relative = fileName.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(relative)) return null;
            string full = Path.GetFullPath(Path.Combine(root, relative));
            return full.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ? full : null;
        }

        private HttpClient NewClient()
        {
            var client = Handler != null ? new HttpClient(Handler, disposeHandler: false) : new HttpClient();
            client.Timeout = TimeSpan.FromMinutes(30);
            if (!string.IsNullOrEmpty(Username))
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Username}:{Password}")));
            return client;
        }

        private static string Join(string host, string name) => (host.EndsWith("/") ? host : host + "/") + Uri.EscapeDataString(name).Replace("%2F", "/");

        public async Task<PatchUpdateResult> RunAsync(bool repair, CancellationToken cancel = default)
        {
            _done = 0; _total = 0;
            using HttpClient client = NewClient();

            Report(Pack == null ? "Downloading the patch list" : $"Downloading the patch list of {Pack}");
            List<PatchFile> live;
            try
            {
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                stall.CancelAfter(StallTime);
                using var response = await client.GetAsync(Join(Host, PatchBuilder.ListFileName) + "?nocache=" + Guid.NewGuid().ToString("N"), HttpCompletionOption.ResponseHeadersRead, stall.Token);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                    return new PatchUpdateResult { Ok = false, NotOffered = true, Error = "The patch list could not be downloaded: the site has none (404): " + Host };
                response.EnsureSuccessStatusCode();
                using var stream = new MemoryStream();
                using (var from = await response.Content.ReadAsStreamAsync(stall.Token))
                {
                    var part = new byte[64 * 1024];
                    int read;
                    while ((read = await from.ReadAsync(part, stall.Token).AsTask().WaitAsync(stall.Token)) > 0)
                    {
                        stream.Write(part, 0, read);
                        stall.CancelAfter(StallTime);
                    }
                }
                stream.Position = 0;
                live = PatchBuilder.ReadList(stream);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or EndOfStreamException or OperationCanceledException or UriFormatException or InvalidOperationException)
            {
                return new PatchUpdateResult { Ok = false, Error = "The patch list could not be downloaded: " + ex.Message };
            }

            // What earlier updates installed (also when repairing: it says which files are the patch's to remove).
            // A list cut short counts as none: every file is compared then.
            List<PatchFile> installed = ReadInstalled(InstalledListName);
            List<PatchFile> current = repair ? null : installed;
            var refusedNames = new List<string>();
            if (Pack != null)
            {
                // A pack only carries art under Data and never a file the game's patch has.
                HashSet<string> game = GameFiles();
                foreach (PatchFile refused in live.Where(f => !PatchBuilder.PackFileAllowed(f.FileName) || game.Contains(f.FileName)).ToList())
                {
                    refusedNames.Add(refused.FileName);
                    live.Remove(refused);
                }
            }
            var result = new PatchUpdateResult { Ok = true, Checked = live.Count };
            result.Refused.AddRange(refusedNames);
            // A pack list with nothing a pack may install: a broken list; what the pack installed before stays recorded.
            if (live.Count == 0 && refusedNames.Count > 0) return result;
            var todo = new List<PatchFile>();
            for (int i = 0; i < live.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                PatchFile file = live[i];
                if (i % 50 == 0 || i == live.Count - 1) Report($"Checking files: {i + 1} of {live.Count}");
                string local = LocalPath(file.FileName);
                if (local == null) { result.Failed.Add(file.FileName); file.CheckSum = new byte[8]; continue; } // refused: outside the client folder
                if (File.Exists(local))
                {
                    if (current != null && current.Any(x => x.FileName == file.FileName && Same(x.CheckSum, file.CheckSum))) continue;
                    byte[] sum;
                    using (var md5 = MD5.Create())
                    using (var s = File.OpenRead(local))
                        sum = await md5.ComputeHashAsync(s, cancel);
                    if (Same(sum, file.CheckSum)) continue;
                }
                todo.Add(file);
                _total += file.CompressedLength;
            }

            string patchFolder = Path.Combine(ClientFolder, PatchFolderName);
            var oldFiles = new List<string>();
            // Written before the first file of an app changes: an update that is broken off is signed by the next one.
            var unsigned = OperatingSystem.IsMacOS() ? UnsignedApps(ClientFolder) : new List<string>();
            foreach (PatchFile file in todo)
            {
                cancel.ThrowIfCancellationRequested();
                Report($"Downloading {file.FileName}");
                string web = PatchBuilder.WebName(file.FileName);
                string gz = Path.Combine(patchFolder, web);
                string local = LocalPath(file.FileName);
                try
                {
                    Directory.CreateDirectory(patchFolder);
                    using (var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                    {
                        stall.CancelAfter(StallTime);
                        using var response = await client.GetAsync(Join(Host, web), HttpCompletionOption.ResponseHeadersRead, stall.Token);
                        response.EnsureSuccessStatusCode();
                        using var from = await response.Content.ReadAsStreamAsync(stall.Token);
                        using var to = new FileStream(gz, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                        byte[] buffer = new byte[81920];
                        int read;
                        while ((read = await from.ReadAsync(buffer, stall.Token).AsTask().WaitAsync(stall.Token)) > 0)
                        {
                            stall.CancelAfter(StallTime);
                            await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                            Interlocked.Add(ref _done, read);
                            Report($"Downloading {file.FileName}");
                        }
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(local));
                    string temp = local + ".part";
                    using (var from = File.OpenRead(gz))
                    using (var unzip = new GZipStream(from, CompressionMode.Decompress))
                    using (var to = File.Create(temp))
                        await unzip.CopyToAsync(to, cancel);

                    byte[] sum;
                    using (var md5 = MD5.Create())
                    using (var s = File.OpenRead(temp))
                        sum = await md5.ComputeHashAsync(s, cancel);
                    if (OperatingSystem.IsMacOS() && AppsToSign(new[] { file.FileName }) is { Count: > 0 } app && !unsigned.Contains(app[0], StringComparer.OrdinalIgnoreCase))
                    {
                        unsigned.Add(app[0]);
                        SaveUnsignedApps(ClientFolder, unsigned);
                    }
                    if (!Same(sum, file.CheckSum)) { File.Delete(temp); throw new InvalidDataException("the unpacked file does not match its checksum"); }

                    // Keep the permissions of the file being replaced (the executable bit on Linux / macOS); the patch list
                    // has no permissions, so a new file that looks like a program is made executable (P4-8).
                    UnixFileMode? mode = OperatingSystem.IsWindows() ? null
                        : File.Exists(local) ? File.GetUnixFileMode(local)
                        : LooksExecutable(file.FileName) ? (UnixFileMode)0b111_101_101 /* 755 */ : null;
                    try
                    {
                        File.Move(temp, local, overwrite: true);
                        if (mode != null) File.SetUnixFileMode(local, mode.Value);
                    }
                    catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && File.Exists(local))
                    {
                        // In use (a loaded program file): move it aside, then put the new one in its place.
                        File.Move(local, local + ".old", overwrite: true);
                        File.Move(temp, local);
                        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(local, File.GetUnixFileMode(local + ".old"));
                        oldFiles.Add(Path.GetRelativePath(ClientFolder, local + ".old"));
                        result.RestartNeeded = true;
                    }
                    result.Updated.Add(file.FileName);
                    // The launcher updates itself: on macOS a running file is simply replaced (no .old), so ask for the
                    // restart here too, or the old launcher would keep running until it is opened again.
                    if (PatchUpdateResult.IsLauncherFile(file.FileName)) result.RestartNeeded = true;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
                    or System.Net.WebException // Android's: the connection dropped while waiting for the answer
                    || ex is OperationCanceledException && !cancel.IsCancellationRequested) // the site took too long
                {
                    // As the upstream Launcher: a failed file is not written to Version.bin as up to date.
                    file.CheckSum = new byte[8];
                    result.Failed.Add(file.FileName + ": " + (ex is OperationCanceledException ? $"nothing arrived for {StallTime.TotalSeconds:0} seconds" : ex.Message));
                    // A full disk: the half unpacked file must not take the room.
                    try { File.Delete(local + ".part"); } catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException) { }
                }
            }

            // Files an earlier update installed that the patch no longer lists: removed. Only names from Version.bin (the
            // patch's own files), never anything else in the client folder; a file in use is moved to .old like an update.
            // When the patch drops most of what was installed it was probably built from the wrong folder: nothing goes.
            // Files the patch leaves out by default (settings, logs, screenshots...) are never deleted: an older patch may have
            // sent a Zircon.ini, which is the player's own now.
            if (installed != null && live.Count > 0)
            {
                var names = new HashSet<string>(live.Select(f => f.FileName), StringComparer.OrdinalIgnoreCase);
                // A pack's files all live where the game's patch leaves files alone (HD\): its own rules, so it can remove them.
                var players = new PatchIgnore(Pack == null ? PatchIgnore.Defaults : PatchIgnore.PackDefaults);
                HashSet<string> game = Pack == null ? null : GameFiles();
                var gone = installed.Select(f => f.FileName).Where(n => !string.IsNullOrWhiteSpace(n) && !names.Contains(n) && !players.Ignores(n)
                        && (Pack == null || PatchBuilder.PackFileAllowed(n) && !game.Contains(n)))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (gone.Count > 0 && gone.Count * 2 > installed.Count)
                    result.RemovalSkipped = $"the patch no longer has {gone.Count} of the {installed.Count} files installed before; none was deleted";
                else
                    foreach (string name in gone)
                    {
                        string local = LocalPath(name);
                        if (local == null || !File.Exists(local)) continue;
                        try { File.Delete(local); result.Removed.Add(name); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            try
                            {
                                File.Move(local, local + ".old", overwrite: true);
                                oldFiles.Add(Path.GetRelativePath(ClientFolder, local + ".old"));
                                result.Removed.Add(name);
                                result.RestartNeeded = true;
                            }
                            catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException) { result.Failed.Add(name + ": could not be removed: " + ex2.Message); }
                        }
                    }
            }

            try
            {
                PathUtil.WriteSafely(Path.Combine(ClientFolder, InstalledListName), name =>
                {
                    using var fs = File.Create(name);
                    PatchBuilder.WriteList(fs, live);
                });
                if (Directory.Exists(patchFolder)) Directory.Delete(patchFolder, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

            if (oldFiles.Count > 0)
                try { File.AppendAllLines(Path.Combine(ClientFolder, OldFilesList), oldFiles); } catch (IOException) { }

            if (OperatingSystem.IsMacOS())
                foreach (string app in unsigned.Union(AppsToSign(result.Updated), StringComparer.OrdinalIgnoreCase).ToList())
                {
                    Report("Signing " + app);
                    string error = Directory.Exists(Path.Combine(ClientFolder, app)) ? SignMacApp(Path.Combine(ClientFolder, app)) : null;
                    if (error != null) { result.Failed.Add(app + ": " + error); continue; }
                    unsigned.RemoveAll(a => a.Equals(app, StringComparison.OrdinalIgnoreCase));
                    try { SaveUnsignedApps(ClientFolder, unsigned); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }

            Report(result.Failed.Count == 0 ? "Complete" : $"Complete, {result.Failed.Count} file(s) failed");
            return result;
        }

        /// <summary>The top-level .app bundles that hold any of <paramref name="updated"/> (names as in the patch list).</summary>
        /// <summary>P2-16: the Launcher's patch sites from the address a server gave: Windows uses it as is, macOS and Linux
        /// its sub-folder for their platform (osx-arm64/, osx-x64/, linux-x64/...), as the server's patch builder writes them.
        /// Null when it is not an http(s) address.</summary>
        public static (string Host, string MacHost, string LinuxHost)? HostsFromBase(string patchBase, System.Runtime.InteropServices.Architecture architecture)
        {
            if (string.IsNullOrWhiteSpace(patchBase) || !Uri.TryCreate(patchBase.Trim(), UriKind.Absolute, out Uri uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return null;
            string root = patchBase.Trim();
            if (!root.EndsWith("/")) root += "/";
            string arch = architecture switch
            {
                System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
                System.Runtime.InteropServices.Architecture.X86 => "x86",
                System.Runtime.InteropServices.Architecture.Arm => "arm",
                _ => "x64",
            };
            return (root, root + "osx-" + arch + "/", root + "linux-" + arch + "/");
        }

        public static List<string> AppsToSign(IEnumerable<string> updated) =>
            updated.Select(n => n.Replace('\\', '/').Split('/')[0])
                   .Where(n => n.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                   .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>
        /// macOS: a program changed inside an app has no valid signature, and an Apple silicon Mac does not run it. Signs the
        /// app again for this Mac only (ad hoc, as "codesign --sign -"; no Apple account needed) after taking off the
        /// download quarantine. Null when done, else the error.
        /// </summary>
        public static string SignMacApp(string appPath)
        {
            try
            {
                foreach (var (tool, args) in new[] { ("/usr/bin/xattr", new[] { "-cr", appPath }), ("/usr/bin/codesign", new[] { "--force", "--deep", "--sign", "-", appPath }) })
                {
                    var info = new System.Diagnostics.ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
                    foreach (string a in args) info.ArgumentList.Add(a);
                    using var process = System.Diagnostics.Process.Start(info);
                    string err = process.StandardError.ReadToEnd();
                    process.StandardOutput.ReadToEnd();
                    if (!process.WaitForExit(120_000)) { try { process.Kill(); } catch (Exception) { } return tool + " did not finish"; }
                    if (process.ExitCode != 0 && tool.EndsWith("codesign")) return "codesign: " + err.Trim();
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>
        /// The folder to update: <paramref name="setting"/> when set (relative to the launcher), else the launcher's folder,
        /// or the folder holding the app when the launcher runs inside a macOS <c>.app</c> bundle.
        /// </summary>
        public static string ClientFolderFor(string baseDirectory, string setting)
        {
            if (!string.IsNullOrWhiteSpace(setting)) return Path.GetFullPath(Path.Combine(baseDirectory, setting.Trim()));
            string dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory));
            int app = dir.Replace('\\', '/').LastIndexOf(".app/Contents/MacOS", StringComparison.OrdinalIgnoreCase);
            if (app >= 0)
            {
                string bundle = dir.Substring(0, app + ".app".Length);
                return Path.GetDirectoryName(bundle) + Path.DirectorySeparatorChar;
            }
            return dir + Path.DirectorySeparatorChar;
        }

        /// <summary>
        /// A file in the patch that should be executable on Linux / macOS when it is new: the program inside a macOS app
        /// (<c>.app/Contents/MacOS/</c>), a shell script, a native library, or a name without an extension in the client's
        /// top folder (an apphost such as <c>Zircon</c> or <c>Launcher</c>).
        /// </summary>
        public static bool LooksExecutable(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            string name = fileName.Replace('\\', '/');
            if (name.Contains(".app/Contents/MacOS/", StringComparison.OrdinalIgnoreCase)) return true;
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext is ".sh" or ".dylib" or ".so" || name.Contains(".so.", StringComparison.Ordinal)) return true;
            return ext.Length == 0 && !name.Contains('/');
        }

        private static bool Same(byte[] a, byte[] b) => a != null && b != null && a.Length == b.Length && a.AsSpan().SequenceEqual(b);
    }
}
