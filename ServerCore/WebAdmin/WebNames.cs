using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Library;

namespace Server.WebAdmin
{
    /// <summary>
    /// The Chinese names the admin pages show (wwwroot/data/names-zh.json, the same file the browser reads), so the
    /// lookups behind the search boxes find "火球术" as well as "Fire Ball". Falls back to the game's own table
    /// (LibraryCore zh-CN.json). Read again when the file changes.
    /// </summary>
    public static class WebNames
    {
        private static Dictionary<string, Dictionary<string, string>> _names = new();
        private static DateTime _stamp;
        private static readonly object Gate = new();

        private static readonly Dictionary<string, string> GameTables = new()
        {
            ["item"] = GameText.Items, ["magic"] = GameText.Magics, ["monster"] = GameText.Monsters, ["map"] = GameText.Maps, ["npc"] = GameText.NPCs,
        };

        private static Dictionary<string, Dictionary<string, string>> Names
        {
            get
            {
                string file = Path.Combine(AppContext.BaseDirectory, "wwwroot", "data", "names-zh.json");
                lock (Gate)
                {
                    DateTime stamp = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue;
                    if (stamp != _stamp)
                    {
                        _stamp = stamp;
                        _names = new Dictionary<string, Dictionary<string, string>>();
                        if (stamp != DateTime.MinValue)
                        {
                            try
                            {
                                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
                                foreach (JsonProperty table in doc.RootElement.EnumerateObject())
                                {
                                    if (table.Value.ValueKind != JsonValueKind.Object) continue;
                                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                                    foreach (JsonProperty p in table.Value.EnumerateObject())
                                        if (p.Value.ValueKind == JsonValueKind.String) map[p.Name] = p.Value.GetString();
                                    _names[table.Name] = map;
                                }
                            }
                            catch (Exception) { /* a broken file: English only until it is fixed */ }
                        }
                    }
                    return _names;
                }
            }
        }

        /// <summary>The Chinese name of an English name in a table ("item", "magic", "monster", "map", "npc"), or null.</summary>
        public static string Chinese(string table, string english)
        {
            if (string.IsNullOrEmpty(english)) return null;
            if (Names.TryGetValue(table, out var names) && names.TryGetValue(english.Trim(), out string zh) && !string.IsNullOrEmpty(zh)) return zh;
            return GameTables.TryGetValue(table, out string game) ? GameText.ChineseName(game, english) : null;
        }

        /// <summary>The English name or its Chinese name contains the search term.</summary>
        public static bool Matches(string table, string english, string term)
        {
            if (string.IsNullOrEmpty(term)) return true;
            if (english?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) return true;
            return Chinese(table, english)?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false;
        }
    }
}
