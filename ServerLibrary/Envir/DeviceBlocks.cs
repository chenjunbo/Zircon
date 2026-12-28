using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Server.Envir
{
    /// <summary>P2-17 ⑧ (fork block_devices.txt): a device (the random key each client install keeps, sent as the login's
    /// CheckSum) that types a wrong password for a GM account 5 / 8 / 10 times is refused for 1 / 7 / 30 days, master
    /// password logins too. Saved one per line as "key|expiry (UTC, ISO 8601)|reason" in BlockedDevices.txt next to
    /// Server.ini. Config.AdminDeviceBlock turns it off. The fork also blocked the IP address; that is left out, as it
    /// locks out everyone behind the same router.</summary>
    public static class DeviceBlocks
    {
        public sealed record Entry(string Key, DateTime UntilUtc, string Reason);

        public static string FilePath = SettingsFile.Locate("BlockedDevices.txt");
        private static Dictionary<string, Entry> entries;

        /// <summary>How long a device is blocked after this many wrong passwords in a row for a GM account (zero: not yet).</summary>
        public static TimeSpan BlockFor(int wrongCount) =>
            wrongCount >= 10 ? TimeSpan.FromDays(30) : wrongCount >= 8 ? TimeSpan.FromDays(7) : wrongCount >= 5 ? TimeSpan.FromDays(1) : TimeSpan.Zero;

        private static Dictionary<string, Entry> Entries
        {
            get
            {
                if (entries != null) return entries;
                entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
                if (!File.Exists(FilePath)) return entries;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    string[] parts = line.Split('|', 3);
                    if (parts.Length < 2 || parts[0].Length == 0) continue;
                    if (!DateTime.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime until)) continue;
                    entries[parts[0]] = new Entry(parts[0], until.ToUniversalTime(), parts.Length > 2 ? parts[2] : "");
                }
                return entries;
            }
        }

        /// <summary>Forgets what was read, so the file is read again (tests; a hand-edited file).</summary>
        public static void Reload() => entries = null;

        private static void Save()
        {
            File.WriteAllLines(FilePath, Entries.Values.Where(e => e.UntilUtc > DateTime.UtcNow)
                .Select(e => $"{e.Key}|{e.UntilUtc.ToString("o", CultureInfo.InvariantCulture)}|{e.Reason.Replace('\n', ' ').Replace('\r', ' ')}"));
        }

        public static bool IsBlocked(string key, out TimeSpan left)
        {
            left = TimeSpan.Zero;
            if (!Config.AdminDeviceBlock || string.IsNullOrEmpty(key) || !Entries.TryGetValue(key, out Entry e)) return false;
            left = e.UntilUtc - DateTime.UtcNow;
            return left > TimeSpan.Zero;
        }

        public static void Add(string key, TimeSpan duration, string reason)
        {
            if (string.IsNullOrEmpty(key) || duration <= TimeSpan.Zero) return;
            key = key.Replace("|", "");
            DateTime until = DateTime.UtcNow + duration;
            if (Entries.TryGetValue(key, out Entry old) && old.UntilUtc > until) until = old.UntilUtc;
            Entries[key] = new Entry(key, until, reason ?? "");
            Save();
            SEnvir.Log($"[Device Block] {key} until {until.ToLocalTime():yyyy-MM-dd HH:mm}: {reason}");
        }

        public static bool Remove(string key)
        {
            if (string.IsNullOrEmpty(key) || !Entries.Remove(key)) return false;
            Save();
            SEnvir.Log($"[Device Block] {key} removed");
            return true;
        }

        /// <summary>The devices blocked now, the latest expiry first.</summary>
        public static List<Entry> Current() => Entries.Values.Where(e => e.UntilUtc > DateTime.UtcNow).OrderByDescending(e => e.UntilUtc).ToList();

        /// <summary>Called on a wrong password: from the 5th on, blocks the device when the account is a GM's.
        /// True when it did: the caller then skips upstream's 1-minute account ban, as the fork does (the GM's own account
        /// stays usable from other devices).</summary>
        public static bool WrongPassword(Server.DBModels.AccountInfo account, string key, int wrongCount)
        {
            if (!Config.AdminDeviceBlock || account == null || (!account.Admin && account.GMLevel == Commands.GMLevel.None)) return false;
            if (wrongCount < 5) return false; // from the 5th on, every wrong try blocks the device it came from (fork)
            Add(key, BlockFor(wrongCount), $"{account.EMailAddress}: 第 {wrongCount} 次输错管理员账号的密码");
            return true;
        }
    }
}
