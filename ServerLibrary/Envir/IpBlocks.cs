using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Server.Envir
{
    /// <summary>
    /// P9-3: the IP addresses whose game connections are refused. The server adds them by itself (packet floods, too many
    /// new accounts; forgotten at a restart, as before) and the web admin by hand; those are kept in IpBlocks.json beside
    /// Server.ini. Read by the accept thread, changed on the game thread and by the web admin.
    /// </summary>
    public static class IpBlocks
    {
        /// <param name="Until">UTC; MaxValue: until it is lifted.</param>
        public sealed record Entry(string Ip, DateTime Until, string Reason, bool Manual, DateTime Added);

        private static readonly ConcurrentDictionary<string, Entry> Entries = new();
        private static readonly object FileGate = new();

        public static string FilePath { get; set; } = SettingsFile.Locate("IpBlocks.json");

        static IpBlocks() => Load(); // on first use, so also without the web admin

        /// <summary>The address as the server compares it (IPv4 text), or null when it is none.</summary>
        public static string Normalize(string ip) =>
            IPAddress.TryParse(ip?.Trim(), out IPAddress a) && (a.IsIPv4MappedToIPv6 ? a = a.MapToIPv4() : a).AddressFamily == AddressFamily.InterNetwork
            && ip.Count(c => c == '.') == 3 ? a.ToString() : null;

        public static bool IsBlocked(string ip) => Entries.TryGetValue(ip, out Entry e) && e.Until > DateTime.UtcNow;

        /// <summary>False when a block made by hand could not be written to the file (it still counts until a restart).</summary>
        public static bool Add(string ip, DateTime until, string reason, bool manual = false)
        {
            var entry = new Entry(ip, until, reason, manual, DateTime.UtcNow);
            // An automatic block never shortens or replaces one set by hand; at most it makes it last longer.
            Entry now = Entries.AddOrUpdate(ip, entry, (_, old) => manual || !old.Manual || old.Until <= DateTime.UtcNow ? entry : old.Until >= until ? old : old with { Until = until });
            return !now.Manual || Save();
        }

        public static bool Remove(string ip)
        {
            if (!Entries.TryRemove(ip, out Entry e)) return false;
            if (e.Manual) Save();
            return true;
        }

        public static void Clear()
        {
            Entries.Clear();
            Save();
        }

        public static List<Entry> Current()
        {
            DateTime now = DateTime.UtcNow;
            foreach (var p in Entries)
                if (p.Value.Until <= now) Entries.TryRemove(p); // only this very entry, not one just renewed
            return Entries.Values.OrderByDescending(e => e.Added).ToList();
        }

        private static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (Entry e in JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath)) ?? new List<Entry>())
                    if (Normalize(e.Ip) is string ip && e.Until > DateTime.UtcNow) Entries[ip] = e with { Ip = ip, Manual = true };
            }
            catch (Exception ex) { SEnvir.Log($"IpBlocks.json could not be read: {ex.Message}"); }
        }

        private static bool Save()
        {
            lock (FileGate)
            {
                try
                {
                    var manual = Current().Where(e => e.Manual).ToList();
                    if (manual.Count == 0 && !File.Exists(FilePath)) return true;
                    File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(manual, new JsonSerializerOptions { WriteIndented = true }));
                    File.Move(FilePath + ".tmp", FilePath, true);
                    return true;
                }
                catch (Exception ex) { SEnvir.Log($"IpBlocks.json could not be written: {ex.Message}"); return false; }
            }
        }
    }
}
