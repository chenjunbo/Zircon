using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Library
{
    /// <summary>One client file in a patch list (PList.Bin): the same record the Launcher and PatchManager read and write.</summary>
    public sealed class PatchFile
    {
        /// <summary>Path inside the client folder with backslashes, e.g. <c>Data\Interface.Zl</c> (the Launcher and web names use it).</summary>
        public string FileName { get; set; }
        public long CompressedLength { get; set; }
        public byte[] CheckSum { get; set; }
    }

    /// <summary>
    /// Decision 17: builds the upstream HTTP patch (the Launcher's format, see Launcher/LMain.cs) without a window or an FTP
    /// client, so it runs on Windows, Linux and macOS: from the command line (<c>ServerCore --build-patch</c>, <c>PatchManager
    /// --build</c>) and from the web admin. The output folder is what goes on the patch web site: <c>PList.Bin</c> plus one
    /// <c>name-with-dashes.gz</c> per file.
    /// </summary>
    /// <summary>
    /// Files of the client folder that are not sent to players: <see cref="Defaults"/> (accounts database, database copies, backups,
    /// logs, settings, the launcher's own bookkeeping) and the lines of <c>PatchIgnore.txt</c> in the client folder, written like
    /// .gitignore: <c>*.psd</c> (a name in any folder), <c>Tools\</c> (a folder, in any folder), <c>Data\Old\*.Zl</c> (a path from the
    /// client folder), <c>!Zircon.ini</c> (send it after all), <c>#</c> a comment. The last rule that matches a file decides.
    /// </summary>
    public sealed class PatchIgnore
    {
        public const string FileName = "PatchIgnore.txt";

        public static readonly string[] Defaults =
        {
            "Users.db",          // the server's accounts: never on a player's computer
            "*.db.*",            // copies of a database (System.db.bak, System.db.upstream, System.db.2019-backup)
            "*.bak", "*.backup", "*-backup", "*.old", "*.part", "*.tmp",
            "*.log", "Logs\\", "Chat Logs.txt", "Screenshots\\",
            "*.ini",             // each player's own settings (Zircon.ini, Launcher.ini): sending one would reset them every update
            "Version.bin", "Version-*.bin", "PList.Bin", "Patch\\", FileName,
            "Thumbs.db", ".DS_Store",
            "HD\\",              // P8-6: HD art (Data\HD, Data\Classic145\HD) is only in the optional packs (--build-pack)
        };

        /// <summary>The defaults for an optional pack (<see cref="PatchBuilder.Build(string, string, IProgress{string}, bool)"/> with pack): HD folders are its content.</summary>
        public static readonly string[] PackDefaults = Defaults.Where(r => r != "HD\\").ToArray();

        private readonly List<(Regex Pattern, bool Keep)> _rules = new();

        public PatchIgnore(IEnumerable<string> rules)
        {
            foreach (string line in rules)
            {
                string rule = line.Trim().Replace('/', '\\');
                if (rule.Length == 0 || rule.StartsWith("#")) continue;
                bool keep = rule.StartsWith("!");
                if (keep) rule = rule.Substring(1).Trim();
                if (rule.Length == 0) continue;
                bool folder = rule.EndsWith("\\");
                rule = rule.TrimEnd('\\').TrimStart('\\');
                string glob = Regex.Escape(rule).Replace(@"\*\*", ".*").Replace(@"\*", @"[^\\]*").Replace(@"\?", @"[^\\]");
                bool anchored = rule.Contains('\\');
                // A folder: everything under it. A name with no folder in it: that name in any folder. Otherwise a path from the client folder.
                string regex = folder ? (anchored ? "^" : @"(^|.*\\)") + glob + @"\\.*$"
                             : anchored ? "^" + glob + "$" : @"(^|.*\\)" + glob + "$";
                _rules.Add((new Regex(regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), keep));
            }
        }

        /// <summary>The defaults, then the client folder's PatchIgnore.txt when there is one.</summary>
        public static PatchIgnore For(string clientFolder, bool pack = false)
        {
            string file = Path.Combine(clientFolder, FileName);
            string[] defaults = pack ? PackDefaults : Defaults;
            return new PatchIgnore(File.Exists(file) ? defaults.Concat(File.ReadAllLines(file)) : defaults);
        }

        /// <summary>True when the file (name inside the client folder, backslashes) is not sent.</summary>
        public bool Ignores(string relativeName)
        {
            bool ignored = false;
            foreach (var (pattern, keep) in _rules)
                if (pattern.IsMatch(relativeName)) ignored = !keep;
            return ignored;
        }
    }

    public static class PatchBuilder
    {
        public const string ListFileName = "PList.Bin";

        /// <summary>
        /// P8-6: optional packs the player chooses in the launcher, each a patch of its own in the patch site's
        /// <c>packs/&lt;name&gt;/</c>: <c>hd-ui</c> the interface's HD art, <c>hd-world</c> the world's (characters, skills...).
        /// </summary>
        public const string PacksFolder = "packs";
        public static readonly string[] OptionalPacks = { "hd-ui", "hd-world" };

        /// <summary>The name of a file's compressed copy on the patch site (as the Launcher asks for it).</summary>
        public static string WebName(string fileName) => fileName.Replace("\\", "-") + ".gz";

        public static List<PatchFile> ReadList(Stream stream)
        {
            var list = new List<PatchFile>();
            using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            while (reader.BaseStream.Position < reader.BaseStream.Length)
                list.Add(new PatchFile { FileName = reader.ReadString(), CompressedLength = reader.ReadInt64(), CheckSum = reader.ReadBytes(reader.ReadInt32()) });
            return list;
        }

        public static void WriteList(Stream stream, IEnumerable<PatchFile> files)
        {
            using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            foreach (PatchFile file in files)
            {
                writer.Write(file.FileName);
                writer.Write(file.CompressedLength);
                writer.Write(file.CheckSum.Length);
                writer.Write(file.CheckSum);
            }
        }

        /// <summary>The whole entries of a list that may have been cut short; empty when there is no list.</summary>
        public static List<PatchFile> ReadListStart(string path)
        {
            var list = new List<PatchFile>();
            if (!File.Exists(path)) return list;
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8);
            try
            {
                while (stream.Position < stream.Length)
                {
                    string name = reader.ReadString();
                    long length = reader.ReadInt64();
                    if (reader.ReadInt32() != 16) break; // not an MD5: the rest is no list
                    byte[] sum = reader.ReadBytes(16);
                    if (sum.Length != 16) break;
                    list.Add(new PatchFile { FileName = name, CompressedLength = length, CheckSum = sum });
                }
            }
            catch (Exception ex) when (ex is IOException or FormatException or ArgumentException) { }
            return list;
        }

        public static List<PatchFile> ReadList(string path)
        {
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            return ReadList(stream);
        }

        /// <summary>Every file in the client folder with its MD5 (the checksum the Launcher compares).</summary>
        public static List<PatchFile> Scan(string clientFolder, IProgress<string> progress = null) => Scan(Sources(clientFolder), progress);

        /// <summary>Every file of <paramref name="sources"/> (name in the client, with backslashes → file on this computer) with its MD5.</summary>
        public static List<PatchFile> Scan(IReadOnlyDictionary<string, string> sources, IProgress<string> progress = null)
        {
            var items = sources.ToArray();
            var files = new PatchFile[items.Length];
            int done = 0;
            Parallel.For(0, items.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                using (var stream = File.OpenRead(items[i].Value))
                    files[i] = new PatchFile { FileName = items[i].Key, CheckSum = MD5.HashData(stream) };
                progress?.Report($"Checked {Interlocked.Increment(ref done)} of {items.Length} files");
            });
            return files.OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The files of a client folder: name in the client → file.</summary>
        public static Dictionary<string, string> Sources(string clientFolder) => Sources(clientFolder, null);

        /// <summary>
        /// What an optional pack may carry: art libraries under Data (<c>Data\...\*.Zl</c>: the HD copies and the 1.45 libraries),
        /// never a program or a setting, so installing or removing a pack cannot touch the game itself.
        /// </summary>
        public static bool PackFileAllowed(string name) =>
            !string.IsNullOrWhiteSpace(name) && name.StartsWith("Data\\", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(".Zl", StringComparison.OrdinalIgnoreCase) && !name.Contains("..");

        /// <summary>The same; the files <see cref="PatchIgnore"/> leaves out go to <paramref name="ignored"/>.</summary>
        public static Dictionary<string, string> Sources(string clientFolder, List<string> ignored, bool pack = false)
        {
            string root = Path.GetFullPath(clientFolder);
            PatchIgnore ignore = PatchIgnore.For(root, pack);
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string name = RelativeName(root, path);
                if (ignore.Ignores(name) || pack && !PackFileAllowed(name)) { ignored?.Add(name); continue; }
                map[name] = path;
            }
            ignored?.Sort(StringComparer.OrdinalIgnoreCase);
            return map;
        }

        /// <summary>
        /// The files of another system's client: <paramref name="sharedFolders"/> of the main client (art, maps, sounds, the same on
        /// every system), then everything in <paramref name="platformFolder"/> (that system's program, e.g. the Mac's Zircon.app),
        /// which wins where both have a file.
        /// </summary>
        public static Dictionary<string, string> PlatformSources(string mainClientFolder, IEnumerable<string> sharedFolders, string platformFolder)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string main = Path.GetFullPath(mainClientFolder);
            PatchIgnore ignore = PatchIgnore.For(main);
            foreach (string shared in sharedFolders)
            {
                string clean = shared.Trim().Trim('/', '\\');
                if (clean.Length == 0 || clean.Contains("..")) continue;
                string folder = Path.Combine(main, clean.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar));
                if (!Directory.Exists(folder)) continue;
                foreach (string path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                    if (!ignore.Ignores(RelativeName(main, path))) map[RelativeName(main, path)] = path;
            }
            foreach (var pair in Sources(platformFolder))
                map[pair.Key] = pair.Value;
            return map;
        }

        /// <summary>The name inside the client folder, with backslashes on every system.</summary>
        public static string RelativeName(string root, string path) =>
            Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '\\').Replace('/', '\\');

        public sealed class Result
        {
            public int Files { get; set; }
            /// <summary>Files compressed this time (new or changed since the list in the output folder).</summary>
            public List<string> Changed { get; } = new();
            /// <summary>Files in the old list that are no longer in the client folder (their .gz is left; the new list no longer has them).</summary>
            public List<string> Removed { get; } = new();
            /// <summary>Files of the client folder left out of the patch (<see cref="PatchIgnore"/>).</summary>
            public List<string> Ignored { get; } = new();
            public long ChangedBytes { get; set; }
            public long TotalCompressedBytes { get; set; }
            public TimeSpan Elapsed { get; set; }
        }

        /// <summary>
        /// Makes <paramref name="outputFolder"/> a patch for <paramref name="clientFolder"/>: compresses the files that are new or
        /// changed since the output folder's own list (or whose .gz is missing), then writes the new list last, through a temporary
        /// file, so a Launcher never reads a list whose files are not there yet.
        /// </summary>
        public static Result Build(string clientFolder, string outputFolder, IProgress<string> progress = null) => Build(clientFolder, outputFolder, progress, false);

        /// <summary>The same; <paramref name="pack"/>: an optional pack's folder (laid out like the client), whose HD folders are sent.</summary>
        public static Result Build(string clientFolder, string outputFolder, IProgress<string> progress, bool pack)
        {
            if (!Directory.Exists(clientFolder)) throw new DirectoryNotFoundException($"Client folder not found: {clientFolder}");
            string root = Path.GetFullPath(clientFolder), output = Path.GetFullPath(outputFolder);
            if (IsInside(output, root)) throw new ArgumentException("The output folder must not be inside the client folder.");
            var ignored = new List<string>();
            Dictionary<string, string> sources = Sources(root, ignored, pack);
            Result result = Build(sources, output, progress);
            result.Ignored.AddRange(ignored);
            // Packed before it was left out (such as an accounts database): it must not stay there to be downloaded.
            var kept = new HashSet<string>(sources.Keys.Select(WebName), StringComparer.OrdinalIgnoreCase);
            foreach (string name in ignored.Select(WebName).Where(n => !kept.Contains(n)))
                if (File.Exists(Path.Combine(output, name))) File.Delete(Path.Combine(output, name));
            return result;
        }

        /// <summary>The same for a list of files (name in the client → file), e.g. <see cref="PlatformSources"/>.</summary>
        public static Result Build(IReadOnlyDictionary<string, string> sources, string outputFolder, IProgress<string> progress = null) =>
            Build(sources, outputFolder, null, progress);

        /// <summary>
        /// The same; a file that <paramref name="sharedOutput"/> (another patch, e.g. the main one) already has with the same
        /// checksum is not compressed again: the list names it and its .gz is served from there (see the server's /patch/).
        /// </summary>
        public static Result Build(IReadOnlyDictionary<string, string> sources, string outputFolder, string sharedOutput, IProgress<string> progress = null)
        {
            var watch = Stopwatch.StartNew();
            string output = Path.GetFullPath(outputFolder);
            Dictionary<string, PatchFile> shared = sharedOutput == null ? new Dictionary<string, PatchFile>(StringComparer.OrdinalIgnoreCase)
                : (ReadList(Path.Combine(sharedOutput, ListFileName)) ?? new List<PatchFile>())
                    .GroupBy(f => f.FileName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
            if (sources.Values.Any(path => IsInside(path, output))) throw new ArgumentException("The client files must not be inside the output folder.");
            Directory.CreateDirectory(output);

            List<PatchFile> current = Scan(sources, progress);
            Dictionary<string, PatchFile> old = (ReadList(Path.Combine(output, ListFileName)) ?? new List<PatchFile>())
                .GroupBy(f => f.FileName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);

            var result = new Result { Files = current.Count };
            int done = 0;
            Parallel.ForEach(current, new ParallelOptions { MaxDegreeOfParallelism = 4 }, file =>
            {
                string gz = Path.Combine(output, WebName(file.FileName));
                if (old.TryGetValue(file.FileName, out PatchFile before) && before.CheckSum.AsSpan().SequenceEqual(file.CheckSum) && File.Exists(gz)
                    && new FileInfo(gz).Length == before.CompressedLength)
                {
                    file.CompressedLength = before.CompressedLength;
                    return;
                }

                if (shared.TryGetValue(file.FileName, out PatchFile same) && same.CheckSum.AsSpan().SequenceEqual(file.CheckSum)
                    && File.Exists(Path.Combine(sharedOutput, WebName(file.FileName))) && new FileInfo(Path.Combine(sharedOutput, WebName(file.FileName))).Length == same.CompressedLength)
                {
                    file.CompressedLength = same.CompressedLength;
                    if (File.Exists(gz)) File.Delete(gz); // an older copy of its own
                    return;
                }

                file.CompressedLength = Compress(sources[file.FileName], gz);
                lock (result)
                {
                    result.Changed.Add(file.FileName);
                    result.ChangedBytes += file.CompressedLength;
                }
                progress?.Report($"Compressed {Interlocked.Increment(ref done)} files");
            });

            var names = new HashSet<string>(current.Select(f => f.FileName), StringComparer.OrdinalIgnoreCase);
            result.Removed.AddRange(old.Keys.Where(n => !names.Contains(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            result.Changed.Sort(StringComparer.OrdinalIgnoreCase);
            result.TotalCompressedBytes = current.Sum(f => f.CompressedLength);

            string list = Path.Combine(output, ListFileName), temp = list + ".tmp";
            using (var stream = File.Create(temp))
                WriteList(stream, current);
            File.Move(temp, list, overwrite: true);

            result.Elapsed = watch.Elapsed;
            progress?.Report($"Patch ready: {result.Files} files, {result.Changed.Count} compressed");
            return result;
        }

        private static bool IsInside(string path, string folder)
        {
            string f = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
            return (Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar).StartsWith(f, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        private static long Compress(string source, string destination)
        {
            string temp = destination + ".tmp";
            using (FileStream to = File.Create(temp))
            {
                using (FileStream from = File.OpenRead(source))
                using (var gzip = new GZipStream(to, CompressionMode.Compress, leaveOpen: true))
                    from.CopyTo(gzip);
                to.Flush();
            }
            File.Move(temp, destination, overwrite: true);
            return new FileInfo(destination).Length;
        }
    }
}
