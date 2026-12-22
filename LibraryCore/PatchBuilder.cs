using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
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
    public static class PatchBuilder
    {
        public const string ListFileName = "PList.Bin";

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

        public static List<PatchFile> ReadList(string path)
        {
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            return ReadList(stream);
        }

        /// <summary>Every file in the client folder with its MD5 (the checksum the Launcher compares).</summary>
        public static List<PatchFile> Scan(string clientFolder, IProgress<string> progress = null)
        {
            string root = Path.GetFullPath(clientFolder);
            string[] paths = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
            var files = new PatchFile[paths.Length];
            int done = 0;
            Parallel.For(0, paths.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                using (var stream = File.OpenRead(paths[i]))
                    files[i] = new PatchFile { FileName = RelativeName(root, paths[i]), CheckSum = MD5.HashData(stream) };
                progress?.Report($"Checked {Interlocked.Increment(ref done)} of {paths.Length} files");
            });
            return files.OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase).ToList();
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
            public long ChangedBytes { get; set; }
            public long TotalCompressedBytes { get; set; }
            public TimeSpan Elapsed { get; set; }
        }

        /// <summary>
        /// Makes <paramref name="outputFolder"/> a patch for <paramref name="clientFolder"/>: compresses the files that are new or
        /// changed since the output folder's own list (or whose .gz is missing), then writes the new list last, through a temporary
        /// file, so a Launcher never reads a list whose files are not there yet.
        /// </summary>
        public static Result Build(string clientFolder, string outputFolder, IProgress<string> progress = null)
        {
            var watch = Stopwatch.StartNew();
            if (!Directory.Exists(clientFolder)) throw new DirectoryNotFoundException($"Client folder not found: {clientFolder}");
            string root = Path.GetFullPath(clientFolder), output = Path.GetFullPath(outputFolder);
            if (IsInside(output, root)) throw new ArgumentException("The output folder must not be inside the client folder.");
            Directory.CreateDirectory(output);

            List<PatchFile> current = Scan(root, progress);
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

                file.CompressedLength = Compress(Path.Combine(root, file.FileName.Replace('\\', Path.DirectorySeparatorChar)), gz);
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
