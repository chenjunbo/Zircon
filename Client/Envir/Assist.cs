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

        // ③ 职业辅助
        /// <summary>Buffs kept up and weapon skills readied in a fight (<see cref="Assist.SelfBuffs"/>, <see cref="Assist.WeaponSkills"/>).</summary>
        public List<MagicType> AutoSkills { get; set; } = new();
        public bool AutoAmulet { get; set; }
        public bool AutoPoison { get; set; }
        /// <summary>A spell cast every <see cref="TimedSeconds"/> as its key would (None = off).</summary>
        public MagicType TimedSkill { get; set; } = MagicType.None;
        public int TimedSeconds { get; set; } = 10;

        // ④ 聊天与统计
        public bool WhisperSound { get; set; } = true;
        public bool AutoReply { get; set; }
        public string ReplyText { get; set; } = "我现在不在，稍后回复";
        public bool AutoShout { get; set; }
        public string ShoutText { get; set; } = "";
        public int ShoutSeconds { get; set; } = 120;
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

        // ④ 聊天与统计: the sound and the counters are display; replies and shouts need the server's auto reply switch
        public static bool WhisperSound => Rules.Display && Settings.WhisperSound;
        public static bool AutoReply => Rules.AutoReply && Settings.AutoReply && !string.IsNullOrWhiteSpace(Settings.ReplyText);
        public static bool AutoShout => Rules.AutoReply && Settings.AutoShout && !string.IsNullOrWhiteSpace(Settings.ShoutText);
        public const int MinShoutSeconds = 60;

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
            if (Dirty && CEnvir.Now >= SaveAt) { Dirty = false; Save(); }
            Protect();
            ClassSkills();
            Shout();
        }

        private static bool Dirty;
        private static DateTime SaveAt, NextShout;
        private static readonly Dictionary<string, DateTime> Replied = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Text typed in the window: kept at once, written a second after the typing stops (no refresh, no write per key).</summary>
        public static void SetQuietly(Action<AssistSettings> change)
        {
            change(Settings);
            Dirty = true;
            SaveAt = CEnvir.Now.AddSeconds(1);
            PushShout();
        }

        /// <summary>Typing still waiting to be written goes to the file now (the window closes, the game ends).</summary>
        public static void Flush()
        {
            if (!Dirty) return;
            Dirty = false;
            Save();
        }

        /// <summary>A shout setting changed: the next shout waits a full interval, never the first typed letter at once.</summary>
        private static void PushShout() => NextShout = CEnvir.Now.AddSeconds(Math.Max(MinShoutSeconds, Settings.ShoutSeconds));

        private static bool IsAutoReply(string text) => text.Contains("[自动回复]") || text.Contains("[Auto reply]");

        /// <summary>④ A whisper came in ("name=> text"): a sound, and one automatic answer per sender every 5 minutes (two players
        /// both answering automatically do not answer each other forever).</summary>
        public static void Whispered(string text, MessageType type)
        {
            if (GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null || string.IsNullOrEmpty(text)) return;
            if (WhisperSound) DXSoundManager.Play(SoundIndex.QuestTake);
            if (!AutoReply || type == MessageType.GMWhisperIn || IsAutoReply(text)) return; // never answer an answer
            int arrow = text.IndexOf("=>", StringComparison.Ordinal);
            if (arrow <= 0) return;
            string name = text.Substring(0, arrow).Trim();
            if (name.Length == 0 || name.Contains(' ') || string.Equals(name, MapObject.User.Name, StringComparison.OrdinalIgnoreCase)) return;
            if (Replied.TryGetValue(name, out DateTime until) && CEnvir.Now < until) return;
            Replied[name] = CEnvir.Now.AddMinutes(5);
            CEnvir.Enqueue(new Library.Network.ClientPackets.Chat { Text = $"/{name} {Text("[自动回复]", "[Auto reply]")} {Settings.ReplyText.Trim()}", LinkedItemIndexes = new List<int>() });
        }

        /// <summary>④ Shouts the player's text every so often (at least a minute; the server's own shout wait still applies).</summary>
        private static void Shout()
        {
            if (!AutoShout || Dirty || GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null || MapObject.User.Dead) return;
            if (MapObject.User.Level < 2 || CEnvir.Now < NextShout) return; // the server refuses shouts below level 2
            PushShout();
            // "!!", "!~" and "!@" are group, guild and server-wide chat: the text never picks the channel.
            string text = Settings.ShoutText.Trim().TrimStart('!', '@', '~').Trim();
            if (text.Length == 0) return;
            CEnvir.Enqueue(new Library.Network.ClientPackets.Chat { Text = "!" + text, LinkedItemIndexes = new List<int>() });
        }

        // ④ Hunting counters since the start or the last reset (this session only)
        public static DateTime StatsSince { get; private set; } = DateTime.MinValue;
        public static long StatsExperience { get; private set; }
        public static long StatsGold { get; private set; }

        private static bool StatsStarted;

        public static void ResetStats()
        {
            StatsStarted = true;
            StatsSince = CEnvir.Now;
            StatsExperience = 0;
            StatsGold = 0;
        }

        public static void GainedExperience(decimal amount)
        {
            if (!StatsStarted) ResetStats();
            if (amount > 0) StatsExperience += amount >= long.MaxValue ? long.MaxValue : (long)amount;
        }

        public static void GoldChanged(long before, long after)
        {
            if (!StatsStarted) ResetStats();
            if (after > before) StatsGold += after - before;
        }

        /// <summary>③ Buffs cast on oneself while they are missing (spell → its buff).</summary>
        public static readonly Dictionary<MagicType, BuffType> SelfBuffs = new()
        {
            [MagicType.Defiance] = BuffType.Defiance, [MagicType.Might] = BuffType.Might, [MagicType.Endurance] = BuffType.Endurance,
            [MagicType.ReflectDamage] = BuffType.ReflectDamage, [MagicType.MagicShield] = BuffType.MagicShield,
            [MagicType.StrengthOfFaith] = BuffType.StrengthOfFaith, [MagicType.Evasion] = BuffType.Evasion,
            [MagicType.RagingWind] = BuffType.RagingWind,
        };
        /// <summary>③ Warrior skills that ready the next hit; readied again in a fight when they are not ready.</summary>
        public static readonly MagicType[] WeaponSkills = { MagicType.FlamingSword, MagicType.DragonRise, MagicType.BladeStorm };

        /// <summary>③ Spells the timed slot may cast: ones on oneself only (no target, no area at the mouse, no toggles).</summary>
        public static readonly MagicType[] TimedChoices = SelfBuffsAndExtras();
        private static MagicType[] SelfBuffsAndExtras() =>
            new[] { MagicType.Defiance, MagicType.Might, MagicType.Endurance, MagicType.ReflectDamage, MagicType.MagicShield,
                MagicType.StrengthOfFaith, MagicType.Evasion, MagicType.RagingWind, MagicType.Invisibility, MagicType.Concentration,
                MagicType.DarkConversion };

        private static DateTime NextSkill, NextTimed, NextSwap;
        private static readonly Dictionary<MagicType, DateTime> SkillWait = new();
        private static int LastPoisonShape = -1, LastAmuletShape = 0;

        /// <summary>Waits start over (another character, or the settings changed).</summary>
        private static void ResetWaits()
        {
            NextSkill = NextTimed = NextSwap = DateTime.MinValue;
            SkillWait.Clear();
            LastPoisonShape = -1;
            LastAmuletShape = 0;
        }

        private static bool Ready(UserObject user, MagicType type) => type switch
        {
            MagicType.FlamingSword => user.CanFlamingSword,
            MagicType.DragonRise => user.CanDragonRise,
            MagicType.BladeStorm => user.CanBladeStorm,
            _ => false,
        };

        /// <summary>The user's learnt spell of this type, if any.</summary>
        public static ClientUserMagic Known(MagicType type)
        {
            UserObject user = MapObject.User;
            if (user?.Magics == null) return null;
            foreach (var pair in user.Magics)
                if (pair.Key.Magic == type) return pair.Value;
            return null;
        }

        /// <summary>Defiance and Might remove each other on the server: either one on counts for both.</summary>
        private static bool HasBuff(UserObject user, BuffType buff) => user.Buffs.Any(x => x.Type == buff
            || (buff == BuffType.MagicShield && x.Type == BuffType.SuperiorMagicShield)
            || (buff == BuffType.Defiance && x.Type == BuffType.Might) || (buff == BuffType.Might && x.Type == BuffType.Defiance));

        /// <summary>Not taking anything from the player: no spell key waiting, not walking, running, path-finding or mining,
        /// a second after the last step.</summary>
        private static bool Idle(UserObject user) =>
            user.CurrentAction == MirAction.Standing && user.ActionQueue.Count == 0 && user.MagicAction == null
            && CEnvir.Now >= user.NextMagicTime && CEnvir.Now >= user.MoveTime.AddSeconds(1)
            && GameScene.Game.MapControl.MapButtons == MouseButtons.None && !GameScene.Game.AutoRun && GameScene.Game.AutoPathRoute == null
            && !GameScene.Game.MapControl.Mining;

        /// <summary>Strength of Faith needs 5 plain (shape 0) amulets on the server, which takes the mana even without them.</summary>
        private static bool CanCast(MagicType type)
        {
            if (type != MagicType.StrengthOfFaith) return true;
            ClientUserItem amulet = GameScene.Game.CharacterBox?.Grid?[(int)EquipmentSlot.Amulet]?.Item;
            return amulet != null && amulet.Info.Shape == 0 && amulet.Count >= 5;
        }

        /// <summary>③ Every spell goes through GameScene.CastMagic, the same checks as its key (mana, cooldown, horse, paralysis...).
        /// Paused when dead, in a safe zone, watching, or talking to an NPC. Buffs and the timed spell only when the player is
        /// idle (<see cref="Idle"/>); Endurance only in a fight. Weapon skills: one at a time (Blade Storm, Dragon Rise, Flaming
        /// Sword, the first not waiting), only with a live monster next to the player as the target and none of them ready.</summary>
        private static void ClassSkills()
        {
            if (!Rules.ClassSkills || GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return;
            UserObject user = MapObject.User;
            if (user.Dead || user.InSafeZone || GameScene.Game.NPCBox?.Visible == true) return;

            SwapAmuletAndPoison();

            if (CEnvir.Now < NextSkill) return;
            bool inFight = CEnvir.Now < user.CombatTime.AddSeconds(10);
            bool idle = Idle(user);

            // Weapon skills
            MapObject target = MapObject.TargetObject;
            bool monsterNext = target is MonsterObject m && !m.Dead && string.IsNullOrEmpty(m.PetOwner) && m.CompanionObject == null
                               && Functions.InRange(target.CurrentLocation, user.CurrentLocation, 1);
            if (monsterNext && !WeaponSkills.Any(t => Ready(user, t)))
                foreach (MagicType type in new[] { MagicType.BladeStorm, MagicType.DragonRise, MagicType.FlamingSword })
                {
                    if (!Settings.AutoSkills.Contains(type) || (SkillWait.TryGetValue(type, out DateTime w) && CEnvir.Now < w)) continue;
                    ClientUserMagic magic = Known(type);
                    if (magic == null || CEnvir.Now < magic.NextCast || magic.Cost > user.CurrentMP) continue;
                    GameScene.Game.CastMagic(magic);
                    SkillWait[type] = CEnvir.Now.AddSeconds(3);
                    NextSkill = CEnvir.Now.AddMilliseconds(500);
                    return;
                }

            if (!idle) return;

            // Buffs kept up
            foreach (MagicType type in Settings.AutoSkills)
            {
                if (!SelfBuffs.TryGetValue(type, out BuffType buff)) continue;
                if (SkillWait.TryGetValue(type, out DateTime wait) && CEnvir.Now < wait) continue;
                if (type == MagicType.Endurance && !inFight) continue;
                ClientUserMagic magic = Known(type);
                if (magic == null || HasBuff(user, buff) || !CanCast(type) || CEnvir.Now < magic.NextCast || magic.Cost > user.CurrentMP) continue;

                GameScene.Game.CastMagic(magic);
                SkillWait[type] = CEnvir.Now.AddSeconds(3); // the buff comes back from the server
                NextSkill = CEnvir.Now.AddMilliseconds(500);
                return;
            }

            // The timed spell
            if (Settings.TimedSkill != MagicType.None && Array.IndexOf(TimedChoices, Settings.TimedSkill) >= 0 && CEnvir.Now >= NextTimed)
            {
                ClientUserMagic magic = Known(Settings.TimedSkill);
                if (magic == null || !CanCast(Settings.TimedSkill) || CEnvir.Now < magic.NextCast || magic.Cost > user.CurrentMP) return;
                GameScene.Game.CastMagic(magic);
                NextTimed = CEnvir.Now.AddSeconds(Math.Clamp(Settings.TimedSeconds, 1, 3600));
                NextSkill = CEnvir.Now.AddMilliseconds(500);
            }
        }

        /// <summary>③ An empty amulet or poison slot gets one from the bag (poison: the same kind as before when there is one).</summary>
        private static void SwapAmuletAndPoison()
        {
            if ((!Settings.AutoAmulet && !Settings.AutoPoison) || CEnvir.Now < NextSwap) return;
            DXItemCell[] equipment = GameScene.Game.CharacterBox?.Grid;
            DXItemCell[] bag = GameScene.Game.InventoryBox?.Grid?.Grid;
            if (equipment == null || bag == null) return;

            NextSwap = CEnvir.Now.AddSeconds(2);
            ClientUserItem poison = equipment[(int)EquipmentSlot.Poison]?.Item;
            if (poison != null) LastPoisonShape = poison.Info.Shape;
            ClientUserItem amulet = equipment[(int)EquipmentSlot.Amulet]?.Item;
            if (amulet != null && amulet.Info.ItemType == ItemType.Amulet) LastAmuletShape = amulet.Info.Shape;

            DXItemCell Pick(ItemType type, int shape) => bag.FirstOrDefault(x => x?.Item?.Info != null && x.Item.Info.ItemType == type
                && (shape < 0 || x.Item.Info.Shape == shape) && !x.Locked && GameScene.Game.CanUseItem(x.Item));

            DXItemCell cell = null;
            if (Settings.AutoAmulet && amulet == null)
                cell = Pick(ItemType.Amulet, LastAmuletShape); // the same kind (plain amulets first): never a special one by chance
            if (cell == null && Settings.AutoPoison && poison == null)
                cell = (LastPoisonShape >= 0 ? Pick(ItemType.Poison, LastPoisonShape) : null) ?? Pick(ItemType.Poison, -1);
            cell?.UseItem();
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
            if (Dirty) { Dirty = false; Save(); } // the last character's typing first
            Alerted.Clear();
            ResetWaits();
            Replied.Clear();
            NextShout = CEnvir.Now.AddSeconds(MinShoutSeconds);
            ResetStats();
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
                Settings.AutoSkills ??= new List<MagicType>();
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
            NextTimed = DateTime.MinValue; // a shorter interval takes effect at once
            PushShout();
            Dirty = false;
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
