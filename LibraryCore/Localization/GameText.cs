using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace Library
{
    /// <summary>
    /// P5-14: Chinese names for the game's content (items, skills, monsters, NPCs, maps, quests, stat titles), keyed by
    /// the official English names (Localization/zh-CN.json, built into the library). Only what is shown changes: the
    /// client swaps the names in its read-only copy of the game data when it runs in Chinese; names it does not know
    /// (a server's own items) stay as they are.
    /// </summary>
    public static class GameText
    {
        public const string Items = "items", Magics = "magics", Monsters = "monsters", NPCs = "npcs", Maps = "maps", Quests = "quests", Stats = "stats",
            ItemDescriptions = "itemDescriptions", MagicDescriptions = "magicDescriptions",
            NPCPages = "npcPages", QuestTexts = "questTexts", Enums = "enums";

        private static Dictionary<string, Dictionary<string, string>> _chinese;

        /// <summary>Show the Chinese names (stat titles follow at once; data names when the game data is loaded).</summary>
        public static bool Chinese { get; set; }

        public static IReadOnlyDictionary<string, Dictionary<string, string>> ChineseTables => _chinese ??= Load();

        private static Dictionary<string, Dictionary<string, string>> Load()
        {
            using Stream stream = typeof(GameText).Assembly.GetManifestResourceStream("Library.Localization.zh-CN.json");
            if (stream == null) return new Dictionary<string, Dictionary<string, string>>();
            return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream) ?? new Dictionary<string, Dictionary<string, string>>();
        }

        /// <summary>The Chinese name of <paramref name="english"/> in a table, or null when there is none.</summary>
        public static string ChineseName(string table, string english)
        {
            if (string.IsNullOrEmpty(english)) return null;
            return ChineseTables.TryGetValue(table, out var names) && names.TryGetValue(english, out string name) && !string.IsNullOrEmpty(name) ? name : null;
        }

        /// <summary>The name to show: Chinese when <see cref="Chinese"/> is on and the table has one, else the English.</summary>
        public static string Show(string table, string english) => Chinese ? ChineseName(table, english) ?? english : english;

        /// <summary>
        /// An enum value as shown to the player (职业, 性别, 物品类型 ...): Chinese when <see cref="Chinese"/> is on and the
        /// table has "Type.Value"; otherwise its [Description], else its name.
        /// </summary>
        public static string EnumText(Enum value)
        {
            if (value == null) return "";
            string name = value.ToString();
            if (Chinese && ChineseName(Enums, value.GetType().Name + "." + name) is string zh) return zh;
            if (Chinese && name.Contains(", ")) // several flags without a name of their own (战士、道士)
                return string.Join("、", name.Split(", ").Select(x => ChineseName(Enums, value.GetType().Name + "." + x) ?? x));
            MemberInfo member = value.GetType().GetMember(name).FirstOrDefault();
            return member?.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description ?? name;
        }
    }
}
