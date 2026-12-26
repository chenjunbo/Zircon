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

        // ② 保护: health percent below which a scroll is used (0 = off)
        public int TownHpPercent { get; set; }
        public int RandomHpPercent { get; set; }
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

        // ② 保护, only while the server allows protection
        public static int TownHpPercent => Rules.Protect ? Math.Clamp(Settings.TownHpPercent, 0, 90) : 0;
        public static int RandomHpPercent => Rules.Protect ? Math.Clamp(Settings.RandomHpPercent, 0, 90) : 0;

        private static readonly HashSet<uint> Alerted = new();
        private static DateTime NextCheck, NextProtect, NextMissingHint;

        /// <summary>Consumable shapes the server reads as town and random teleport (PlayerObject.ItemUse).</summary>
        public const int TownTeleportShape = 2, RandomTeleportShape = 3;

        /// <summary>Called every frame in the game (GameScene.Process).</summary>
        public static void Process()
        {
            if (CEnvir.Now < NextCheck) return;
            NextCheck = CEnvir.Now.AddMilliseconds(250);
            Protect();
        }

        /// <summary>Health low: a town scroll first, a random scroll otherwise; paused when dead, in a safe zone, watching, or talking
        /// to an NPC. The scroll is used as a click on it would (same checks). A scroll the map does not allow is not tried; one
        /// that did not move the character within 3 seconds (refused by the server) is not tried again for 30 seconds. A random
        /// scroll is used again only after health dropped further, so standing still at low health does not use up the stack.</summary>
        private static void Protect()
        {
            int town = TownHpPercent, random = RandomHpPercent;
            if (town == 0 && random == 0) return;
            if (GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return;
            UserObject user = MapObject.User;
            int max = user.Stats[Stat.Health];
            if (max <= 0) return;
            int percent = (int)(user.CurrentHP * 100L / max);
            CheckLastScroll(user);

            if (percent >= Math.Max(town, random)) RandomHpAtUse = int.MaxValue; // recovered: random may be used again
            if (user.Dead || user.InSafeZone || GameScene.Game.NPCBox?.Visible == true || CEnvir.Now < NextProtect) return;

            MapInfo map = GameScene.Game.MapControl?.MapInfo;
            bool instanceOk = GameScene.Game.MapControl?.InstanceInfo == null || GameScene.Game.MapControl.InstanceInfo.AllowTeleport;
            bool townOk = town > 0 && percent < town && map != null && map.AllowTT && instanceOk && CEnvir.Now >= TownRefusedUntil;
            bool randomOk = random > 0 && percent < random && map != null && map.AllowRT && instanceOk && CEnvir.Now >= RandomRefusedUntil
                            && user.CurrentHP < RandomHpAtUse;
            bool wanted = (town > 0 && percent < town) || (random > 0 && percent < random && user.CurrentHP < RandomHpAtUse);

            if (townOk && UseScroll(TownTeleportShape, user)) return;
            if (randomOk && UseScroll(RandomTeleportShape, user)) { RandomHpAtUse = user.CurrentHP; return; }

            if (wanted && CEnvir.Now >= NextMissingHint)
            {
                NextMissingHint = CEnvir.Now.AddSeconds(30);
                string why = map != null && ((town > 0 && !map.AllowTT) || (random > 0 && !map.AllowRT) || !instanceOk)
                    ? Text("这张地图不允许使用传送卷", "this map does not allow teleport scrolls")
                    : Text("背包里没有能用的回城卷或随机卷", "no usable town or random teleport scroll in the bag");
                GameScene.Game.ReceiveChat(Text($"[大补帖] 血量 {percent}%，{why}", $"[Assist] Health {percent}%, {why}"), MessageType.System);
            }
        }

        private static int RandomHpAtUse = int.MaxValue;
        private static DateTime TownRefusedUntil, RandomRefusedUntil, LastScrollTime;
        private static int LastScrollShape;
        private static Point LastScrollLocation;
        private static int LastScrollMap;

        /// <summary>3 seconds after a scroll: still on the same cell of the same map means the server refused it.</summary>
        private static void CheckLastScroll(UserObject user)
        {
            if (LastScrollShape == 0 || CEnvir.Now < LastScrollTime.AddSeconds(3)) return;
            bool moved = user.CurrentLocation != LastScrollLocation || (GameScene.Game.MapControl?.MapInfo?.Index ?? 0) != LastScrollMap;
            if (!moved)
            {
                if (LastScrollShape == TownTeleportShape) TownRefusedUntil = CEnvir.Now.AddSeconds(30);
                else RandomRefusedUntil = CEnvir.Now.AddSeconds(30);
            }
            LastScrollShape = 0;
        }

        private static bool UseScroll(int shape, UserObject user)
        {
            DXItemCell cell = GameScene.Game.InventoryBox?.Grid?.Grid?.FirstOrDefault(x => x?.Item?.Info != null
                && x.Item.Info.ItemType == ItemType.Consumable && x.Item.Info.Shape == shape && !x.Locked && GameScene.Game.CanUseItem(x.Item));
            if (cell == null || !cell.UseItem()) return false;
            NextProtect = CEnvir.Now.AddSeconds(3);
            LastScrollShape = shape; LastScrollTime = CEnvir.Now; LastScrollLocation = user.CurrentLocation;
            LastScrollMap = GameScene.Game.MapControl?.MapInfo?.Index ?? 0;
            int percent = (int)(user.CurrentHP * 100L / Math.Max(1, user.Stats[Stat.Health]));
            string name = shape == TownTeleportShape ? Text("回城卷", "town teleport") : Text("随机卷", "random teleport");
            GameScene.Game.ReceiveChat(Text($"[大补帖] 血量 {percent}%，用了{name}", $"[Assist] Health {percent}%, used a {name} scroll"), MessageType.Hint);
            return true;
        }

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
