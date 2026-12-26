using System;
using System.Collections.Concurrent;
using System.IO;

namespace Library
{
    /// <summary>
    /// Paths written Windows-style (".\Map\" in Server.ini or in code) are literal file names on Linux / macOS, where only '/'
    /// separates folders. Native turns either separator into the one the running system uses ('/' also works on Windows).
    /// </summary>
    public static class PathUtil
    {
        public static string Native(string path)
        {
            if (string.IsNullOrEmpty(path) || Path.DirectorySeparatorChar == '\\') return path;
            return path.Replace('\\', '/');
        }

        private static readonly ConcurrentDictionary<string, string[]> Listings = new(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, DateTime> Relisted = new(StringComparer.Ordinal);

        /// <summary>
        /// The file as it is named on disk. Linux (and a case-sensitive Mac volume) tells "StoreItem.Zl" and "Storeitem.Zl"
        /// apart, while game data was made on Windows with whatever case: a missing file is looked up folder by folder
        /// ignoring case. Returns the path unchanged when it exists or nothing matches. Windows is never touched.
        /// </summary>
        public static string Existing(string path)
        {
            path = Native(path);
            if (string.IsNullOrEmpty(path) || OperatingSystem.IsWindows() || File.Exists(path) || Directory.Exists(path)) return path;
            return OnDisk(path);
        }

        /// <summary>The path with each folder and file name spelled as on disk (an exact match wins); unchanged when a part is missing.</summary>
        public static string OnDisk(string path)
        {
            try
            {
                string full = Path.GetFullPath(Native(path));
                string root = Path.GetPathRoot(full) ?? "/";
                string current = root;
                foreach (string part in full.Substring(root.Length).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] names = Listings.GetOrAdd(current, dir =>
                    {
                        try { return Directory.GetFileSystemEntries(dir); }
                        catch (Exception) { return Array.Empty<string>(); }
                    });
                    string match = Array.Find(names, n => string.Equals(Path.GetFileName(n), part, StringComparison.Ordinal))
                                   ?? Array.Find(names, n => string.Equals(Path.GetFileName(n), part, StringComparison.OrdinalIgnoreCase));
                    if (match == null)
                    {
                        // Maybe made since the folder was listed: list it again, at most every 5 seconds a folder (a sound
                        // that does not exist is asked for at every play).
                        if (Relisted.TryGetValue(current, out DateTime at) && DateTime.UtcNow < at) return path;
                        Relisted[current] = DateTime.UtcNow.AddSeconds(5);
                        Listings.TryRemove(current, out _);
                        names = Directory.Exists(current) ? Directory.GetFileSystemEntries(current) : Array.Empty<string>();
                        Listings[current] = names;
                        match = Array.Find(names, n => string.Equals(Path.GetFileName(n), part, StringComparison.OrdinalIgnoreCase));
                        if (match == null) return path;
                    }
                    current = match;
                }
                return current;
            }
            catch (Exception)
            {
                return path;
            }
        }
    }
}
