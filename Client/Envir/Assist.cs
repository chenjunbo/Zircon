using Client.Controls;
using Client.Models;
using Client.Scenes;
using Library;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using S = Library.Network.ServerPackets;

namespace Client.Envir
{
    /// <summary>
    /// 大补帖 (built-in assist, P6-1): one set of settings per server and character, saved in the Assist folder next to the logs.
    /// Every option is the player's own choice; the server decides which groups may be used at all (<see cref="Assist.Rules"/>).
    /// </summary>
    public sealed class AssistSettings
    {
        // ① 常用: display and small conveniences
        public bool HealthNumbers { get; set; }
        public bool MonsterBarsAlways { get; set; }
        public bool BuffTimes { get; set; } = true;
        public bool Bright { get; set; }
        /// <summary>Companions are the only non-players that talk over their heads in this game.</summary>
        public bool HideCompanionChat { get; set; }
        public bool BossAlert { get; set; } = true;
        public bool GoodDropAlert { get; set; } = true;
        public bool NoRunUp { get; set; }
    }

    public static class Assist
    {
        /// <summary>What the server allows (S.ZZZZAssistRules). Nothing until the server says so.</summary>
        public static S.ZZZZAssistRules Rules { get; private set; } = new S.ZZZZAssistRules();
        public static AssistSettings Settings { get; private set; } = new AssistSettings();
        private static string FilePath;

        public static string Folder => Path.Combine(Directory.GetCurrentDirectory(), "Assist");

        // ① 常用, each only while the server allows the display group
        public static bool HealthNumbers => Rules.Display && Settings.HealthNumbers;
        public static bool MonsterBarsAlways => Rules.Display && Settings.MonsterBarsAlways;
        public static bool BuffTimes => Rules.Display && Settings.BuffTimes;
        public static bool Bright => Rules.Display && Settings.Bright;
        public static bool HideCompanionChat => Rules.Display && Settings.HideCompanionChat;
        public static bool BossAlert => Rules.Display && Settings.BossAlert;
        public static bool GoodDropAlert => Rules.Display && Settings.GoodDropAlert;
        public static bool NoRunUp => Rules.Display && Settings.NoRunUp;

        private static readonly HashSet<uint> Alerted = new();

        public static event Action Changed;

        /// <summary>Loads the settings of the character entering the game (a fresh set when there is none or the file is broken).
        /// No name (watching another player): defaults, kept for this session only.</summary>
        public static void Load(string characterName)
        {
            Alerted.Clear();
            if (string.IsNullOrEmpty(characterName))
            {
                FilePath = null;
                Settings = new AssistSettings();
                Changed?.Invoke();
                return;
            }
            string host = Config.UseNetworkConfig ? Config.IPAddress : Config.DefaultIPAddress;
            int port = Config.UseNetworkConfig ? Config.Port : Config.DefaultPort;
            FilePath = Path.Combine(Folder, Safe($"{host}_{port}_{characterName}") + ".json");
            Settings = new AssistSettings();
            try
            {
                if (File.Exists(FilePath))
                    Settings = JsonSerializer.Deserialize<AssistSettings>(File.ReadAllText(FilePath)) ?? new AssistSettings();
            }
            catch (Exception ex)
            {
                ClientLog.Write($"Assist settings not read ({ex.Message}); using defaults");
                Settings = new AssistSettings();
            }
            Changed?.Invoke();
        }

        /// <summary>Writes the settings: a temporary file first, then moved over the old one, so a crash never leaves half a file.</summary>
        public static void Save()
        {
            if (FilePath == null) return;
            try
            {
                Directory.CreateDirectory(Folder);
                string temp = FilePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, FilePath, true);
            }
            catch (Exception ex)
            {
                ClientLog.Write($"Assist settings not saved: {ex.Message}");
            }
        }

        /// <summary>A setting was changed in the window: save it and refresh what shows it.</summary>
        public static void Set(Action<AssistSettings> change)
        {
            change(Settings);
            Save();
            Changed?.Invoke();
        }

        public static void SetRules(S.ZZZZAssistRules rules)
        {
            Rules = rules ?? new S.ZZZZAssistRules();
            Changed?.Invoke();
        }

        private static string Safe(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars().Concat(new[] { ':', '/', '\\' }))
                name = name.Replace(c, '_');
            return name;
        }

        public static void MapChanged() => Alerted.Clear();

        /// <summary>A boss came into view: once per monster, in the chat box with where it is.</summary>
        public static void MonsterAppeared(MonsterObject monster)
        {
            if (!BossAlert || monster?.MonsterInfo == null || !monster.MonsterInfo.IsBoss || monster.Dead) return;
            if (!string.IsNullOrEmpty(monster.PetOwner) || !Alerted.Add(monster.ObjectID)) return;
            GameScene.Game?.ReceiveChat(Text($"[大补帖] 发现 Boss：{monster.MonsterInfo.MonsterName}（{monster.CurrentLocation.X}, {monster.CurrentLocation.Y}）",
                $"[Assist] Boss in sight: {monster.MonsterInfo.MonsterName} ({monster.CurrentLocation.X}, {monster.CurrentLocation.Y})"), MessageType.System);
        }

        /// <summary>A superior or elite item lies nearby: once per item, by what the ground shows (a part shows the item it is part of).</summary>
        public static void ItemAppeared(ItemObject item)
        {
            if (!GoodDropAlert || item?.Item?.Info == null || item.Item.Info.ItemType == ItemType.Currency) return;
            ItemInfo info = item.ShownInfo ?? item.Item.Info;
            if (info.Rarity == Rarity.Common || !Alerted.Add(item.ObjectID)) return;
            string rarity = info.Rarity == Rarity.Elite ? Text("稀世", "Elite") : Text("高级", "Superior");
            bool part = item.Item.Info.ItemEffect == ItemEffect.ItemPart;
            GameScene.Game?.ReceiveChat(Text($"[大补帖] 附近有{rarity}物品：{info.ItemName}{(part ? "（碎片）" : "")}（{item.CurrentLocation.X}, {item.CurrentLocation.Y}）",
                $"[Assist] {rarity} item nearby: {info.ItemName}{(part ? " (part)" : "")} ({item.CurrentLocation.X}, {item.CurrentLocation.Y})"), MessageType.Hint);
        }

        /// <summary>An NPC's or monster's overhead words the player chose not to see.</summary>
        public static bool HideChatFrom(uint objectID)
        {
            if (!HideCompanionChat) return false;
            MapObject ob = GameScene.Game?.MapControl?.Objects.FirstOrDefault(x => x.ObjectID == objectID);
            return ob is MonsterObject monster && monster.CompanionObject != null;
        }

        public static bool Chinese => CEnvir.Language is Translations.ChineseMessages;
        public static string Text(string chinese, string english) => Chinese ? chinese : english;

        /// <summary>Draws "health/maximum" centred over a health bar at (x, y). One label per object, changed only when the numbers change
        /// (disposed when the object leaves, <see cref="MapObject.Remove"/>).</summary>
        public static void DrawHealthText(MapObject ob, int x, int y, int health, int maxHealth)
        {
            if (maxHealth <= 0) return;
            health = Math.Max(0, health);
            DXLabel label = ob.AssistHealthLabel;
            if (label == null || label.IsDisposed)
            {
                ob.AssistHealthLabel = label = new DXLabel
                {
                    BackColour = Color.Empty, ForeColour = Color.White, Outline = true, OutlineColour = Color.Black,
                    IsControl = false, IsVisible = true,
                    Font = new Font(Config.FontName, CEnvir.FontSize(7F)),
                };
                ob.AssistHealthShown = -1;
            }
            long shown = (long)health << 32 | (uint)maxHealth;
            if (ob.AssistHealthShown != shown)
            {
                ob.AssistHealthShown = shown;
                label.Text = $"{health}/{maxHealth}";
            }
            label.Location = new Point(x - label.Size.Width / 2, y - label.Size.Height);
            label.Draw();
        }
    }
}
