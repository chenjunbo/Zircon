using System;
using System.Collections.Generic;
using System.Linq;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Models;
using S = Library.Network.ServerPackets;

namespace Server.Envir
{
    /// <summary>
    /// 技能导师 (user 2026-12-28): an NPC whose page has the SkillUpgrade dialog raises a learnt skill one level for gold plus
    /// two materials (夜明珠 and 震天魔印 by default), or for 元宝 (game gold). Skills on the advanced list go up with 元宝 only.
    /// Levels 1 to 3 still need the character level the skill asks for; the top is the server's skill maximum.
    /// Off by default; the web admin keeps the settings (ServerCore SkillUpgrade.json) and sets <see cref="Current"/>.
    /// </summary>
    public static class SkillUpgrade
    {
        /// <summary>The price of reaching one level (0: that part is not asked; GameGold 0: no 元宝 way for that level).</summary>
        public sealed class Level
        {
            public long Gold { get; set; }
            public int Item1 { get; set; }
            public int Item2 { get; set; }
            public int GameGold { get; set; }
        }

        public sealed class Settings
        {
            public bool Enabled { get; set; }
            /// <summary>The two materials, by item name.</summary>
            public string Item1 { get; set; } = "Dark Banya Gem Stone"; // 夜明珠
            public string Item2 { get; set; } = "Runed Emblem"; // 震天魔印
            /// <summary>Row 0 is the price of level 1, row 9 of level 10.</summary>
            public List<Level> Levels { get; set; } = DefaultLevels();
            /// <summary>Skills (MagicType names) that only 元宝 raises.</summary>
            public List<string> Advanced { get; set; } = new();
        }

        public const int MaxLevels = 10;

        public static List<Level> DefaultLevels()
        {
            long[] gold = { 5_000, 20_000, 50_000, 200_000, 500_000, 1_000_000, 2_000_000, 3_000_000, 5_000_000, 8_000_000 };
            int[] item1 = { 0, 0, 1, 2, 3, 4, 5, 6, 8, 10 };
            int[] item2 = { 0, 0, 0, 1, 1, 2, 2, 3, 4, 5 };
            int[] gameGold = { 10, 20, 50, 100, 200, 300, 500, 800, 1000, 1500 };
            return Enumerable.Range(0, MaxLevels).Select(i => new Level { Gold = gold[i], Item1 = item1[i], Item2 = item2[i], GameGold = gameGold[i] }).ToList();
        }

        /// <summary>Replaced as a whole by the web admin, read on the game thread.</summary>
        public static volatile Settings Current = new();

        /// <summary>A material by its item name or its Chinese name (null when the game data has no such item: then it is
        /// not asked for).</summary>
        public static ItemInfo Material(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || SEnvir.ItemInfoList?.Binding == null) return null;
            name = name.Trim();
            return SEnvir.ItemInfoList.Binding.FirstOrDefault(i => string.Equals(i.ItemName, name, StringComparison.OrdinalIgnoreCase))
                ?? SEnvir.ItemInfoList.Binding.FirstOrDefault(i => GameText.ChineseName(GameText.Items, i.ItemName) == name);
        }

        /// <summary>The Chinese name of a skill or item for the messages (they are in Chinese), else the game's name.</summary>
        public static string Zh(string table, string name) => GameText.ChineseName(table, name) ?? name;

        /// <summary>Skill names as the server compares them: known MagicType names only, once each (a number or padded
        /// name from a hand-edited file or a direct call becomes the plain name).</summary>
        public static List<string> NormaliseAdvanced(IEnumerable<string> names, List<string> unknown = null)
        {
            var list = new List<string>();
            foreach (string n in names ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(n)) continue;
                if (Enum.TryParse(n.Trim(), out MagicType t) && t != MagicType.None && Enum.IsDefined(t)) { if (!list.Contains(t.ToString())) list.Add(t.ToString()); }
                else unknown?.Add(n);
            }
            return list;
        }

        public static bool IsAdvanced(Settings cfg, MagicType magic) => cfg.Advanced != null && cfg.Advanced.Contains(magic.ToString());

        /// <summary>What the client shows (sent with the NPC page).</summary>
        public static S.ZZZZZZZSkillUpgradeInfo InfoPacket()
        {
            Settings cfg = Current;
            var levels = (cfg.Levels ?? new List<Level>()).Take(Math.Min(MaxLevels, SEnvir.MagicMaxLevel)).ToList();
            ItemInfo m1 = Material(cfg.Item1), m2 = Material(cfg.Item2);
            return new S.ZZZZZZZSkillUpgradeInfo
            {
                Enabled = cfg.Enabled,
                Item1 = m1?.ItemName ?? "", Item2 = m2?.ItemName ?? "",
                Gold = levels.Select(l => l.Gold).ToList(),
                Item1Count = levels.Select(l => m1 == null ? 0 : l.Item1).ToList(),
                Item2Count = levels.Select(l => m2 == null ? 0 : l.Item2).ToList(),
                GameGold = levels.Select(l => l.GameGold).ToList(),
                Advanced = NormaliseAdvanced(cfg.Advanced).Select(Enum.Parse<MagicType>).ToList(),
            };
        }

        /// <summary>Raises the skill one level, paying with 元宝 or with gold and materials. Null when done, else why not.</summary>
        public static string Upgrade(PlayerObject player, int magicInfoIndex, bool gameGold)
        {
            Settings cfg = Current;
            if (!cfg.Enabled) return "技能导师现在不开放。";
            UserMagic magic = player.Character.Magics.FirstOrDefault(m => m.Info?.Index == magicInfoIndex);
            if (magic == null) return "你还没学会这个技能。";
            string name = Zh(GameText.Magics, magic.Info.Name);
            int target = magic.Level + 1;
            if (magic.Level >= SEnvir.MagicMaxLevel) return $"{name} 已经是最高等级了。";
            if (cfg.Levels == null || target > cfg.Levels.Count) return $"{name} 升到 {target} 级的价格还没有设置。";
            int need = target switch { 1 => magic.Info.NeedLevel1, 2 => magic.Info.NeedLevel2, 3 => magic.Info.NeedLevel3, _ => 0 };
            if (player.Level < need) return $"{name} 升到 {target} 级要人物 {need} 级。";

            Level price = cfg.Levels[target - 1];
            bool advanced = IsAdvanced(cfg, magic.Info.Magic);
            if (advanced && !gameGold) return $"{name} 是高级技能，只能用元宝升级。";

            if (gameGold)
            {
                if (price.GameGold <= 0) return $"{name} 升到 {target} 级不能用元宝。";
                if (player.GameGold.Amount < price.GameGold) return $"元宝不够：要 {price.GameGold}。";
                player.GameGold.Amount -= price.GameGold;
                player.GameGoldChanged();
            }
            else
            {
                ItemInfo m1 = price.Item1 > 0 ? Material(cfg.Item1) : null, m2 = price.Item2 > 0 ? Material(cfg.Item2) : null;
                // The same item named twice (or in English and in Chinese): one count for both.
                var materials = new Dictionary<ItemInfo, long>();
                if (m1 != null) materials[m1] = price.Item1;
                if (m2 != null) materials[m2] = materials.GetValueOrDefault(m2) + price.Item2;
                if (player.Gold.Amount < price.Gold) return $"金币不够：要 {price.Gold:#,##0}。";
                foreach (var (item, count) in materials)
                    if (player.GetItemCount(item) < count) return $"{Zh(GameText.Items, item.ItemName)}不够：要 {count} 个。";
                foreach (var (item, count) in materials) player.TakeItem(item, count);
                if (price.Gold > 0)
                {
                    player.Gold.Amount -= price.Gold;
                    player.GoldChanged();
                }
            }

            magic.Level = target;
            magic.Experience = 0;
            player.Enqueue(new S.MagicLeveled { InfoIndex = magic.Info.Index, Level = magic.Level, Experience = magic.Experience });
            player.RefreshStats();
            player.LogMilestone(MilestoneType.SkillLevel, magic.Level, true, magic: magic.Info);
            for (int i = player.Pets.Count - 1; i >= 0; i--)
                player.Pets[i].RefreshStats();
            SEnvir.Log($"[Skill tutor] {player.Name}: {magic.Info.Name} to level {target} ({(gameGold ? $"{price.GameGold} game gold" : $"{price.Gold} gold")})");
            return null;
        }
    }
}
