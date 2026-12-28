using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Server.Envir
{
    /// <summary>
    /// P9-10: words that player-chosen names (characters, guilds, companions, captions) may not contain. The list is kept in
    /// NameWords.json beside Server.ini and edited in the web admin; empty (the default) allows everything. "word" is refused
    /// anywhere in a name, "=word" only when it is the whole name. Case does not matter. GMs are not held to it.
    /// </summary>
    public static class NameFilter
    {
        public const int MaxWords = 5000, MaxWordLength = 30;

        private static volatile string[] _words;
        private static readonly object Gate = new();

        public static string FilePath { get; set; } = SettingsFile.Locate("NameWords.json");

        public static IReadOnlyList<string> Words => _words ?? Load();

        /// <summary>The word that forbids this name, or null when it is allowed.</summary>
        public static string Match(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            name = name.Trim();
            foreach (string word in Words)
                if (word[0] == '=' ? string.Equals(name, word[1..], StringComparison.OrdinalIgnoreCase) : name.Contains(word, StringComparison.OrdinalIgnoreCase))
                    return word;
            return null;
        }

        /// <summary>Whether a player of this account may not take the name; refused names are logged.</summary>
        public static bool Refuses(string name, DBModels.AccountInfo account)
        {
            if (Match(name) is not string word) return false;
            if (account != null && Commands.CommandLevels.Rank(account) > Commands.GMLevel.None) return false;
            SEnvir.Log($"[Name Refused] '{name}' contains '{word}', Account: {account?.EMailAddress}");
            return true;
        }

        /// <summary>Trims, drops empty and repeated words, keeps the order.</summary>
        public static List<string> Clean(IEnumerable<string> words) => (words ?? Enumerable.Empty<string>())
            .Select(w => w?.Trim() ?? "").Select(w => w.StartsWith('=') ? "=" + w[1..].Trim() : w)
            .Where(w => w.Length > 0 && w != "=").Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Replaces the list and writes it to disk (throws when that fails; the old list then stays).</summary>
        public static void Set(IEnumerable<string> words)
        {
            lock (Gate)
            {
                string[] list = Clean(words).ToArray();
                File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(list, new JsonSerializerOptions
                { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                File.Move(FilePath + ".tmp", FilePath, true);
                _words = list;
            }
        }

        private static string[] Load()
        {
            lock (Gate)
            {
                if (_words != null) return _words;
                try
                {
                    if (File.Exists(FilePath)) return _words = Clean(JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath))).ToArray();
                }
                catch (Exception ex) { SEnvir.Log($"NameWords.json could not be read: {ex.Message}"); }
                return _words = Array.Empty<string>();
            }
        }
    }
}
