using System.Collections.Generic;
using System.Linq;

namespace Library
{
    /// <summary>
    /// Decision 18 ①: a character's own pickup filter, kept on the server (CharacterInfo) and applied there when the player
    /// picks up around them (the pickup key, and auto pickup when the server allows it). The client only sends the settings.
    /// Gold and other currencies and quest items are always picked up; clicking one item on the ground picks it up anyway.
    /// </summary>
    public static class PickupFilter
    {
        /// <summary>Most single items a character can list as "do not pick up".</summary>
        public const int MaxItems = 300;

        public static string Join<T>(IEnumerable<T> values) => string.Join(",", values);

        public static List<ItemType> ParseTypes(string text) => Parse(text, s => System.Enum.TryParse(s, out ItemType t) && System.Enum.IsDefined(t) ? t : (ItemType?)null);
        public static List<Rarity> ParseRarities(string text) => Parse(text, s => System.Enum.TryParse(s, out Rarity r) && System.Enum.IsDefined(r) ? r : (Rarity?)null);
        public static List<int> ParseItems(string text) => Parse(text, s => int.TryParse(s, out int i) && i > 0 ? i : (int?)null);

        private static List<T> Parse<T>(string text, System.Func<string, T?> one) where T : struct =>
            string.IsNullOrEmpty(text) ? new List<T>()
            : text.Split(',').Select(s => one(s.Trim())).Where(v => v.HasValue).Select(v => v.Value).Distinct().ToList();
    }
}
