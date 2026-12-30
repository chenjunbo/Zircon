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
    /// <summary>大补帖 third round: one more timed spell row (the first row is <see cref="AssistSettings.TimedSkill"/>).</summary>
    public sealed class AssistTimed
    {
        public MagicType Skill { get; set; } = MagicType.None;
        public int Seconds { get; set; } = 10;
    }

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

        // ② 保护, before the fourth round: health percents (moved to the health points below once, then 0)
        public int TownHpPercent { get; set; }
        public int RandomHpPercent { get; set; }
        public int QuitHpPercent { get; set; }
        public int HealHpPercent { get; set; } = 50;
        /// <summary>The percents above were turned into health points (with the maximum health of the time).</summary>
        public bool HpPointsMigrated { get; set; }

        // ② 保护 (fourth round, as the old assistants: health points, each with its own tick)
        /// <summary>回城卷 / 随机传送卷 below this health; the scroll chosen (item index, 0 = any of the kind).</summary>
        public bool TownOn { get; set; }
        public int TownHp { get; set; }
        public int TownItem { get; set; }
        public bool RandomOn { get; set; }
        public int RandomHp { get; set; }
        public int RandomItem { get; set; }
        /// <summary>自动下线: back to the character list below this health (as soon as the game allows it: 10 s after a fight).</summary>
        public bool QuitOn { get; set; }
        public int QuitHp { get; set; }
        /// <summary>道士加血: <see cref="LowHpHeal"/> starts below this health (and heals to 30% of the maximum above, at least 80%).</summary>
        public int HealHp { get; set; }
        /// <summary>智能喝红 / 智能喝蓝: the server drinks a potion it picks from the bag below this health (mana); with Sync the
        /// line is the maximum itself (drink whenever a potion fits what is missing).</summary>
        public bool SmartHpOn { get; set; }
        public int SmartHp { get; set; }
        public bool SmartHpSync { get; set; } = true;
        public bool SmartMpOn { get; set; }
        public int SmartMp { get; set; }
        public bool SmartMpSync { get; set; } = true;

        // ③ 职业辅助
        /// <summary>Buffs kept up and weapon skills readied in a fight (<see cref="Assist.SelfBuffs"/>, <see cref="Assist.WeaponSkills"/>).</summary>
        public List<MagicType> AutoSkills { get; set; } = new();
        public bool AutoAmulet { get; set; }
        public bool AutoPoison { get; set; }
        // ⑦
        public bool PetBuffs { get; set; }
        public bool PoisonAlternate { get; set; }
        /// <summary>The Warrior's 莲月＋烈火 combo and 隔位刺杀 (a selected monster two cells away in a line is stabbed).</summary>
        public bool SwordCombo { get; set; }
        public bool StabFromTwo { get; set; }
        public bool LowHpHeal { get; set; }
        /// <summary>A spell cast every <see cref="TimedSeconds"/> as its key would (None = off).</summary>
        public MagicType TimedSkill { get; set; } = MagicType.None;
        public int TimedSeconds { get; set; } = 10;
        /// <summary>Timed spell rows 2 to 4.</summary>
        public List<AssistTimed> MoreTimed { get; set; } = new();
        /// <summary>P6-11 自动练技能: a learnt spell cast every <see cref="PracticeSeconds"/> as its key would, until it reaches
        /// the highest level training gives (None = off).</summary>
        public MagicType PracticeSkill { get; set; } = MagicType.None;
        public int PracticeSeconds { get; set; } = 3;
        /// <summary>P6-13 鼠标中键 on the map: 0 nothing, 1–12 cast the spell on that spell key, <see cref="Assist.MiddleMount"/> mount or dismount.</summary>
        public int MiddleMouse { get; set; }
        /// <summary>P6-13: keep system messages (in game and in System Logs.txt).</summary>
        public bool LogSystem { get; set; } = true;

        // ⑤ 显示（第二轮）
        public bool HideExpMessages { get; set; }
        public bool HideCorpses { get; set; }
        /// <summary>-1 = the map's own weather; otherwise the <see cref="Weather"/> flags shown instead (0 = clear).</summary>
        public int WeatherChoice { get; set; } = -1;

        // ⑧ 操作
        public bool NoShift { get; set; }
        public bool LockPlayers { get; set; }
        public bool AutoGroupOff { get; set; }
        public bool Dodge { get; set; }
        /// <summary>Auto potion rows that follow the maximum (PotionPlan): slot → mode (1 percent, 2 missing amount; none = a
        /// fixed number), and slot → the percent or the missing amount for health and for mana.</summary>
        public Dictionary<int, int> PotionRowMode { get; set; } = new();
        public Dictionary<int, int> PotionHealthFollow { get; set; } = new();
        public Dictionary<int, int> PotionManaFollow { get; set; } = new();
        public int PotionQuickPercent { get; set; } = PotionPlan.DefaultPercent;
        /// <summary>Every automatic part stops (protection, skills, items, replies and shouts); the settings stay.</summary>
        public bool PauseAll { get; set; }

        // ⑨ 便签
        public string Notes { get; set; } = "";

        // ⑥ 拾取与物品
        public bool AutoBooks { get; set; }
        public bool DeathTown { get; set; }
        /// <summary>Seconds to wait after dying before reviving in town (a Taoist may still revive you).</summary>
        public int DeathTownSeconds { get; set; } = 10;

        // ④ 聊天与统计
        public bool WhisperSound { get; set; } = true;
        public bool AutoReply { get; set; }
        public string ReplyText { get; set; } = "我现在不在，稍后回复";
        public bool AutoShout { get; set; }
        public string ShoutText { get; set; } = "";
        public int ShoutSeconds { get; set; } = 120;

        // 大补帖 third round: 怪物 page
        /// <summary>Monster index → Boss alert on or off, where the player changed it (the rest follow <see cref="Assist.DefaultBossAlert"/>).</summary>
        public Dictionary<int, bool> BossAlertMonsters { get; set; } = new();
        /// <summary>Monster index → the monster whose look it is drawn with (only on this screen).</summary>
        public Dictionary<int, int> MonsterLooks { get; set; } = new();

        // 大补帖 third round: 魔法 page
        /// <summary>Spell → whether it keeps hitting a player it hit (the rest follow <see cref="LockPlayers"/>).</summary>
        public Dictionary<MagicType, bool> MagicLockPlayer { get; set; } = new();
        /// <summary>Spell → whether it keeps hitting a monster it hit (the rest: on, as the game does).</summary>
        public Dictionary<MagicType, bool> MagicLockMonster { get; set; } = new();
        /// <summary>Spell → the amulet or poison (item index) put on before it is cast.</summary>
        public Dictionary<MagicType, int> MagicItem { get; set; } = new();
        /// <summary>扩展: spell → one more key that casts it (a <see cref="Keys"/> value with its Ctrl, Alt and Shift flags), for
        /// players with more spells than spell keys. Not shown in the game's spell window.</summary>
        public Dictionary<MagicType, int> MagicExtraKeys { get; set; } = new();

        // 大补帖 third round: 拾取 page (what the server keeps, 不拾取 and 宠物不拾取, is in the pickup filter)
        /// <summary>Items (by index) that raise the drop alert whatever their quality.</summary>
        public HashSet<int> AlertItems { get; set; } = new();
        /// <summary>Items (by index) whose name is not shown on the ground.</summary>
        public HashSet<int> HideItemNames { get; set; } = new();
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

        // ⑧ operation: attacking a player target without Shift, remembering a player as the spell target, group invitations off
        public static bool NoShift => Rules.Display && Settings.NoShift;
        /// <summary>No Shift only while the left button is held on the selected player, never on a group or guild member or
        /// one's partner, nor in peace mode or a safe zone (Shift is still needed for pets and anyone else).</summary>
        public static bool NoShiftAttack(MouseButtons buttons)
        {
            if (GameScene.Game?.User == null) return false;
            MapObject target = MapObject.TargetObject;
            UserObject user = MapObject.User;
            return NoShift && GameScene.Game?.User != null && user != null && target != null && target.Race == ObjectType.Player && target != user
                   && (buttons & MouseButtons.Left) != 0 && MapObject.MouseObject == target
                   && user.AttackMode != AttackMode.Peace && !user.InSafeZone && !GameScene.Game.IsAlly(target.ObjectID);
        }
        /// <summary>Player lock: never on an ally, never in a safe zone.</summary>
        public static bool LockPlayers => Rules.Display && Settings.LockPlayers && GameScene.Game?.User != null && !MapObject.User.InSafeZone
                                          && (MapObject.MouseObject == null || !GameScene.Game.IsAlly(MapObject.MouseObject.ObjectID));

        // ⑤ display, second round
        public static bool HideExpMessages => Rules.Display && Settings.HideExpMessages;
        /// <summary>Monster bodies that have finished dying are not drawn (players' and the target's are).</summary>
        public static bool HideCorpse(MapObject ob) => Rules.Display && Settings.HideCorpses && ob is MonsterObject && ob.Dead
            && ob.CurrentAction == MirAction.Dead && ob != MapObject.TargetObject;
        /// <summary>The weather drawn on this map: the player's choice, or the map's own.</summary>
        public static Weather WeatherFor(Weather map) => Rules.Display && Settings.WeatherChoice >= 0 ? (Weather)Settings.WeatherChoice : map;

        // ④ 聊天与统计: the sound and the counters are display; replies and shouts need the server's auto reply switch
        public static bool WhisperSound => Rules.Display && Settings.WhisperSound;
        public static bool AutoReply => Rules.AutoReply && Settings.AutoReply && !string.IsNullOrWhiteSpace(Settings.ReplyText);
        public static bool AutoShout => Rules.AutoReply && Settings.AutoShout && !string.IsNullOrWhiteSpace(Settings.ShoutText);
        public const int MinShoutSeconds = 60;

        // ② 保护, only while the server allows protection: health points (0 = off)
        public static int TownHp => Rules.Protect && Settings.TownOn ? Math.Max(0, Settings.TownHp) : 0;
        public static int RandomHp => Rules.Protect && Settings.RandomOn ? Math.Max(0, Settings.RandomHp) : 0;
        public static int QuitHp => Rules.Protect && Settings.QuitOn ? Math.Max(0, Settings.QuitHp) : 0;
        /// <summary>道士加血: the health where healing starts and where it stops (30% of the maximum higher, at least 80%).</summary>
        public static (int Start, int Stop) HealBand(int maximum)
        {
            // Never set: half the maximum, so it grows with the character.
            int start = Math.Clamp(Settings.HealHp > 0 ? Settings.HealHp : maximum / 2, 1, Math.Max(1, maximum - 1));
            return (start, Math.Min(maximum, Math.Max(start + maximum * 3 / 10, maximum * 8 / 10)));
        }

        /// <summary>The percents of before turn into health points with this maximum (once per character).</summary>
        public static void MigrateHpPoints(int maximum)
        {
            if (Settings.HpPointsMigrated || maximum <= 0) return;
            int Points(int percent) => (int)(maximum * (long)Math.Clamp(percent, 0, 100) / 100);
            Set(s =>
            {
                if (s.TownHpPercent > 0) { s.TownOn = true; s.TownHp = Points(s.TownHpPercent); }
                if (s.RandomHpPercent > 0) { s.RandomOn = true; s.RandomHp = Points(s.RandomHpPercent); }
                if (s.QuitHpPercent > 0) { s.QuitOn = true; s.QuitHp = Points(s.QuitHpPercent); }
                // Only a heal line the player changed (the old default 50% stays relative: HealHp 0 is half the maximum).
                if (s.HealHp <= 0 && s.HealHpPercent > 0 && s.HealHpPercent != 50) s.HealHp = Points(s.HealHpPercent);
                s.TownHpPercent = s.RandomHpPercent = s.QuitHpPercent = 0;
                s.HpPointsMigrated = true;
            });
        }

        /// <summary>智能喝红/喝蓝 as the server has them (sent again when they change: a setting, the maximum, the server's switch).</summary>
        private static (int Health, int Mana) SmartSent = (-1, -1);

        /// <summary>The smart potion lines for the server: 0 while off, paused or not allowed; the maximum while following it.</summary>
        public static (int Health, int Mana) SmartLines(int maxHp, int maxMp)
        {
            if (!Rules.Protect || Settings.PauseAll) return (0, 0);
            int hp = Settings.SmartHpOn ? (Settings.SmartHpSync ? maxHp : Math.Max(0, Settings.SmartHp)) : 0;
            int mp = Settings.SmartMpOn ? (Settings.SmartMpSync ? maxMp : Math.Max(0, Settings.SmartMp)) : 0;
            return (hp, mp);
        }

        private static void SmartPotions()
        {
            if (GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return;
            UserObject user = MapObject.User;
            var lines = SmartLines(user.Stats[Stat.Health], user.Stats[Stat.Mana]);
            if (lines == SmartSent) return;
            SmartSent = lines;
            CEnvir.Enqueue(new Library.Network.ClientPackets.ZZZZZZSmartPotion { Health = lines.Health, Mana = lines.Mana });
        }

        private static readonly HashSet<uint> Alerted = new();
        private static DateTime NextCheck, NextProtect, NextMissingHint;

        /// <summary>Consumable shapes the server reads as town and random teleport (PlayerObject.ItemUse).</summary>
        public const int TownTeleportShape = 2, RandomTeleportShape = 3;

        /// <summary>Called every frame in the game (GameScene.Process).</summary>
        public static void Process()
        {
            if (CEnvir.Now < NextCheck) return;
            NextCheck = CEnvir.Now.AddMilliseconds(250);
            TellHunt();
            if (Dirty && CEnvir.Now >= SaveAt) { Dirty = false; Save(); }
            if (CEnvir.Now >= NextLogFlush) { NextLogFlush = CEnvir.Now.AddSeconds(5); FlushSystemLog(); }
            GroupOff();
            // Only once the full stats came (with equipment): the start information alone gives a smaller maximum.
            if (StatsReceived && MapObject.User != null && GameScene.Game?.Observer == false) MigrateHpPoints(MapObject.User.Stats[Stat.Health]);
            SmartPotions(); // also when paused: the server is told to stop
            if (Settings.PauseAll) return; // ⑧ 一键暂停
            Protect();
            ClassSkills();
            Shout();
            Items();
        }

        /// <summary>What the server's hunting does by the ticks here.</summary>
        public static (bool Combo, bool Stab, bool PoisonBoth) HuntFlags => Rules.ClassSkills && !Settings.PauseAll
            ? (Settings.SwordCombo, Settings.StabFromTwo, Settings.PoisonAlternate) : default;
        /// <summary>The server takes changes of them while it hunts.</summary>
        public static bool HuntFollows;
        private static (bool, bool, bool)? HuntTold;

        /// <summary>The ticks changed while the server hunts: it is told (the start sends them with its settings).</summary>
        private static void TellHunt()
        {
            if (!HuntFollows || GameScene.Game == null || GameScene.Game.Observer || !GameScene.Game.AutoHuntActive) { HuntTold = null; return; }
            var now = HuntFlags;
            if (HuntTold == now) return;
            if (HuntTold != null) CEnvir.Enqueue(new Library.Network.ClientPackets.ZZAutoHuntSet { Active = true, AssistOnly = true, SwordCombo = now.Combo, Stab = now.Stab, PoisonBoth = now.PoisonBoth });
            HuntTold = now;
        }

        private static DateTime NextGroupOff, NextDodge;

        /// <summary>⑧ Group invitations stay off: switched off again whenever they are on (the group window's own box).</summary>
        private static void GroupOff()
        {
            if (!Rules.Display || !Settings.AutoGroupOff || GameScene.Game?.GroupBox == null || GameScene.Game.Observer || MapObject.User == null) return;
            // Not inside a group: switching off there leaves it (the server rejects invitations to grouped players anyway).
            if (!GameScene.Game.GroupBox.AllowGroup || GameScene.Game.GroupBox.Members.Count > 0 || CEnvir.Now < NextGroupOff) return;
            NextGroupOff = CEnvir.Now.AddSeconds(5); // until the server's answer turns the box off
            CEnvir.Enqueue(new Library.Network.ClientPackets.GroupSwitch { Allow = false });
        }

        /// <summary>⑧ Wizards and Taoists step away from a monster standing next to them (one step a second, only while idle):
        /// the free cell farthest from the monsters around.</summary>
        private static bool Dodge(UserObject user)
        {
            if (!Settings.Dodge || (user.Class != MirClass.Wizard && user.Class != MirClass.Taoist) || CEnvir.Now < NextDodge) return false;
            if (GameScene.Game.AutoHuntActive) return false; // the server walks the player while hunting (a step of ours stops the hunt)
            var near = GameScene.Game.MapControl.Objects.Where(ob => Hostile(ob) && Functions.InRange(ob.CurrentLocation, user.CurrentLocation, 1)
                                                                      && ob.CurrentLocation != user.CurrentLocation).ToList();
            if (near.Count == 0) return false;
            var around = GameScene.Game.MapControl.Objects.Where(ob => Hostile(ob) && Functions.InRange(ob.CurrentLocation, user.CurrentLocation, 4)).ToList();
            // The free cell whose nearest monster is farthest (then the farthest from them all); only a step that gains room.
            (int Nearest, int Sum) Score(Point cell) => (around.Min(ob => Functions.Distance(ob.CurrentLocation, cell)), around.Sum(ob => Functions.Distance(ob.CurrentLocation, cell)));
            var here = Score(user.CurrentLocation);
            MirDirection best = MirDirection.Up;
            (int Nearest, int Sum) bestScore = here;
            bool found = false;
            for (int d = 0; d < 8; d++)
            {
                MirDirection dir = (MirDirection)d;
                if (!GameScene.Game.MapControl.CanStep(dir)) continue;
                var score = Score(Functions.Move(user.CurrentLocation, dir));
                if (score.Nearest < 2) continue;
                if (score.Nearest > bestScore.Nearest || (score.Nearest == bestScore.Nearest && score.Sum > bestScore.Sum)) { bestScore = score; best = dir; found = true; }
            }
            if (!found) return false;
            NextDodge = CEnvir.Now.AddSeconds(1);
            return GameScene.Game.MapControl.StepAway(best);
        }

        private static DateTime NextBook, DiedAt, NextRevive;

        /// <summary>⑥ New skill books, reviving in town (picking up is the server's own auto pickup, in the pickup window).</summary>
        private static void Items()
        {
            if (!Rules.Items || GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return;
            UserObject user = MapObject.User;

            if (user.Dead)
            {
                if (DiedAt == DateTime.MinValue) DiedAt = CEnvir.Now;
                if (Settings.DeathTown && CEnvir.Now >= DiedAt.AddSeconds(Math.Clamp(Settings.DeathTownSeconds, 0, 600)) && CEnvir.Now >= NextRevive)
                {
                    NextRevive = CEnvir.Now.AddSeconds(5); // until the server answers
                    CEnvir.Enqueue(new Library.Network.ClientPackets.TownRevive());
                }
                return;
            }
            DiedAt = DateTime.MinValue;
            if (GameScene.Game.NPCBox?.Visible == true) return;

            // Not while health is low: the server keeps only the last item asked for in the potion wait, a book would push out a potion.
            if (Settings.AutoBooks && CEnvir.Now >= NextBook && CEnvir.Now > GameScene.Game.UseItemTime && user.Horse == HorseType.None
                && user.CurrentHP >= user.Stats[Stat.Health] * 0.5) ReadBook(user);
        }

        /// <summary>Reads a book from the bag for a spell not learnt yet; books for known spells are kept (they would be used up
        /// to level the spell).</summary>
        private static void ReadBook(UserObject user)
        {
            NextBook = CEnvir.Now.AddSeconds(2);
            DXItemCell[] bag = GameScene.Game.InventoryBox?.Grid?.Grid;
            if (bag == null || user.Magics == null) return;
            foreach (DXItemCell cell in bag)
            {
                ClientUserItem item = cell?.Item;
                if (item?.Info == null || item.Info.ItemType != ItemType.Book || cell.Locked) continue;
                if (user.Magics.Keys.Any(m => m.Index == item.Info.Shape)) continue;
                if (!GameScene.Game.CanUseItem(item)) continue;
                NextBook = CEnvir.Now.AddSeconds(5);
                cell.UseItem();
                return;
            }
        }

        private static bool Dirty;
        private static DateTime SaveAt, NextShout;
        private static readonly Dictionary<string, DateTime> Replied = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Text typed in the window: kept at once, written a second after the typing stops (no refresh, no write per key).</summary>
        public static void SetQuietly(Action<AssistSettings> change, bool shoutText = true)
        {
            change(Settings);
            Dirty = true;
            SaveAt = CEnvir.Now.AddSeconds(1);
            if (shoutText) PushShout();
        }

        /// <summary>Typing still waiting to be written goes to the file now (the window closes, the game ends).</summary>
        private static DateTime NextLogFlush;

        public static void Flush()
        {
            FlushSystemLog();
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
            if (!AutoReply || Settings.PauseAll || type == MessageType.GMWhisperIn || IsAutoReply(text)) return; // never answer an answer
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

        // P6-13 鼠标中键
        public const int MiddleSpellKeys = 12, MiddleMount = 100;

        /// <summary>What the middle button does on the map; true when it did something.</summary>
        public static bool MiddleClick()
        {
            if (!Rules.Display || GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return false;
            int choice = Settings.MiddleMouse;
            if (choice == MiddleMount) return GameScene.Game.ToggleMount();
            if (choice < 1 || choice > MiddleSpellKeys) return false;
            GameScene.Game.UseMagic((SpellKey)((int)SpellKey.Spell01 + choice - 1));
            return true;
        }

        // 大补帖 魔法 page 扩展: one more key per spell (with Ctrl, Alt or Shift, or a key the game leaves free)

        /// <summary>Keys that cannot be a spell's extra key: the modifiers alone, Enter (chat), Escape and the mouse.</summary>
        public static bool ExtraKeyAllowed(Keys key)
        {
            key &= Keys.KeyCode;
            return key switch
            {
                Keys.None or Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.LShiftKey or Keys.RShiftKey or Keys.LControlKey
                    or Keys.RControlKey or Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin or Keys.Escape or Keys.Return
                    or Keys.LButton or Keys.RButton or Keys.MButton or Keys.XButton1 or Keys.XButton2 or Keys.Apps
                    or Keys.Tab => false, // Tab moves between text boxes and reaches the game while typing
                _ => true,
            };
        }

        /// <summary>The key with the modifiers held now (numpad digits count as the digit keys, as the game's keys do).</summary>
        public static Keys WithModifiers(Keys key)
        {
            key &= Keys.KeyCode;
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9) key = Keys.D0 + (key - Keys.NumPad0);
            if (CEnvir.Ctrl) key |= Keys.Control;
            if (CEnvir.Alt) key |= Keys.Alt;
            if (CEnvir.Shift) key |= Keys.Shift;
            return key;
        }

        /// <summary>"Ctrl + Alt + Q", as the game writes its own keys ("" for none).</summary>
        public static string ExtraKeyText(int combo)
        {
            if (combo == 0) return "";
            Keys key = (Keys)combo;
            string text = "";
            if ((key & Keys.Control) != 0) text += "Ctrl + ";
            if ((key & Keys.Alt) != 0) text += "Alt + ";
            if ((key & Keys.Shift) != 0) text += "Shift + ";
            return text + CEnvir.GetText(key & Keys.KeyCode);
        }

        public static string ExtraKeyText(MagicType magic) => Settings.MagicExtraKeys.TryGetValue(magic, out int combo) ? ExtraKeyText(combo) : "";

        /// <summary>Gives a spell its extra key (0 takes it away). Another spell with the same key loses it; returns that spell.</summary>
        public static MagicType SetExtraKey(MagicType magic, int combo)
        {
            MagicType moved = MagicType.None;
            Set(s =>
            {
                if (combo == 0) { s.MagicExtraKeys.Remove(magic); return; }
                foreach (var pair in s.MagicExtraKeys.Where(p => p.Value == combo && p.Key != magic).ToList())
                {
                    s.MagicExtraKeys.Remove(pair.Key);
                    moved = pair.Key;
                }
                s.MagicExtraKeys[magic] = combo;
            });
            return moved;
        }

        /// <summary>A key pressed in the game: when it is a learnt spell's extra key, the spell is cast as its own key would.</summary>
        public static bool ExtraKey(Keys pressed)
        {
            if (!Rules.Display || GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null || !ExtraKeyAllowed(pressed)) return false;
            int combo = (int)WithModifiers(pressed);
            foreach (var pair in Settings.MagicExtraKeys)
            {
                if (pair.Value != combo) continue;
                ClientUserMagic magic = MapObject.User.Magics?.Values.FirstOrDefault(m => m?.Info != null && m.Info.Magic == pair.Key);
                if (magic == null) return false; // not learnt: the key does what the game makes it do
                GameScene.Game.CastByHand(magic);
                return true;
            }
            return false;
        }

        // P6-13 系统消息记录: system messages, hints and announcements, kept for the in-game view and written to System Logs.txt.
        public const int SystemLogKeep = 300;
        public static readonly LinkedList<string> SystemLog = new();
        public static readonly System.Collections.Concurrent.ConcurrentQueue<string> SystemLogFile = new();
        public static string SystemLogPath => Library.PathUtil.Native(@".\System Logs.txt");

        /// <summary>Whether a chat line of this kind goes into the system message log.</summary>
        public static bool IsSystemMessage(MessageType type) => type is MessageType.System or MessageType.Announcement or MessageType.Hint;

        public static void RecordSystemMessage(string message, MessageType type, DateTime now)
        {
            if (!Settings.LogSystem || !IsSystemMessage(type) || string.IsNullOrWhiteSpace(message)) return;
            string line = $"[{now:yyyy-MM-dd HH:mm:ss}] {message}";
            lock (SystemLog)
            {
                SystemLog.AddLast(line);
                while (SystemLog.Count > SystemLogKeep) SystemLog.RemoveFirst();
            }
            SystemLogFile.Enqueue(line);
        }

        /// <summary>The kept lines, newest first (the box opens at the top).</summary>
        public static string SystemLogText()
        {
            lock (SystemLog) return string.Join("\r\n", SystemLog.Reverse());
        }

        /// <summary>Appends the queued lines to the file (called every few seconds and on exit).</summary>
        public static void FlushSystemLog()
        {
            if (SystemLogFile.IsEmpty) return;
            var lines = new List<string>();
            while (SystemLogFile.TryDequeue(out string line)) lines.Add(line);
            try { System.IO.File.AppendAllLines(SystemLogPath, lines); }
            catch (Exception ex) { ClientLog.Write($"System message log not written ({ex.Message})"); }
        }

        // ④ Hunting counters since the start or the last reset (this session only)
        public static DateTime StatsSince { get; private set; } = DateTime.MinValue;
        public static long StatsExperience { get; private set; }
        public static long StatsGold { get; private set; }
        /// <summary>P6-12: monsters the server credited to the player, and hunt gold (赏金) gained.</summary>
        public static long StatsKills { get; private set; }
        public static long StatsHuntGold { get; private set; }

        private static bool StatsStarted;

        public static void ResetStats()
        {
            StatsStarted = true;
            StatsSince = CEnvir.Now;
            StatsExperience = 0;
            StatsGold = 0;
            StatsKills = 0;
            StatsHuntGold = 0;
        }

        public static void MonsterKilled()
        {
            if (!StatsStarted) ResetStats();
            StatsKills++;
        }

        public static void HuntGoldChanged(long before, long after)
        {
            if (!StatsStarted) ResetStats();
            if (after > before) StatsHuntGold += after - before;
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
        public static Dictionary<MagicType, BuffType> SelfBuffs => AssistSpells.SelfBuffs; // shared with the server's auto-hunt
        /// <summary>⑦ Buffs that land on a place or a target: cast on oneself (and on one's pets with <see cref="AssistSettings.PetBuffs"/>).</summary>
        public static readonly MagicType[] CastOnSelf = { MagicType.MagicResistance, MagicType.Resilience, MagicType.ElementalSuperiority, MagicType.LifeSteal };
        /// <summary>⑦ Pet buffs (spell → buff on the pet).</summary>
        public static readonly Dictionary<MagicType, BuffType> PetBuffs = new()
        {
            [MagicType.MagicResistance] = BuffType.MagicResistance, [MagicType.Resilience] = BuffType.Resilience, [MagicType.BloodLust] = BuffType.BloodLust,
        };
        /// <summary>⑦ Attacks cast at the selected monster in a fight (Swift Blade within spell range, Seismic Slam within 3).</summary>
        public static readonly MagicType[] AttackSkills = { MagicType.SwiftBlade, MagicType.SeismicSlam };
        /// <summary>⑦ Smart on/off: Destructive Surge with 3 or more monsters around, Half Moon with 2 or more, both off with one.</summary>
        public static readonly MagicType[] SmartToggles = { MagicType.DestructiveSurge, MagicType.HalfMoon };
        /// <summary>⑦ The Assassin's four flowers, readied one after the other (Full Bloom → White Lotus → Red Lotus → Sweet Brier).</summary>
        public static readonly MagicType[] FourFlowers = { MagicType.FullBloom, MagicType.WhiteLotus, MagicType.RedLotus, MagicType.SweetBrier };
        /// <summary>Every spell the class page lists.</summary>
        public static IEnumerable<MagicType> ClassPageSkills => WeaponSkills.Concat(AttackSkills).Concat(SmartToggles).Concat(new[] { MagicType.FullBloom })
            .Concat(SelfBuffs.Keys).Concat(new[] { MagicType.BloodLust }).Distinct();
        /// <summary>③ Warrior skills that ready the next hit; readied again in a fight when they are not ready.</summary>
        public static readonly MagicType[] WeaponSkills = { MagicType.FlamingSword, MagicType.DragonRise, MagicType.BladeStorm };

        /// <summary>③ Spells the timed slot may cast: ones on oneself only (no target, no area at the mouse, no toggles).</summary>
        public static readonly MagicType[] TimedChoices = SelfBuffsAndExtras();
        private static MagicType[] SelfBuffsAndExtras() =>
            new[] { MagicType.Defiance, MagicType.Might, MagicType.Endurance, MagicType.ReflectDamage, MagicType.MagicShield,
                MagicType.StrengthOfFaith, MagicType.Evasion, MagicType.RagingWind, MagicType.Invisibility, MagicType.Concentration,
                MagicType.DarkConversion };

        private static DateTime NextSkill, NextSwap, NextPractice;
        /// <summary>The timed spell rows on the 辅助 page.</summary>
        public const int TimedRows = 4;
        private static readonly DateTime[] NextTimed = new DateTime[TimedRows];

        /// <summary>Row <paramref name="row"/> of the timed spells (row 0 is the original setting).</summary>
        public static (MagicType Skill, int Seconds) TimedRow(int row) => row == 0 ? (Settings.TimedSkill, Settings.TimedSeconds)
            : Settings.MoreTimed != null && row - 1 < Settings.MoreTimed.Count && Settings.MoreTimed[row - 1] != null ? (Settings.MoreTimed[row - 1].Skill, Settings.MoreTimed[row - 1].Seconds) : (MagicType.None, 10);

        public static void SetTimedRow(int row, MagicType? skill, int? seconds) => Set(s =>
        {
            if (row == 0) { if (skill.HasValue) s.TimedSkill = skill.Value; if (seconds.HasValue) s.TimedSeconds = seconds.Value; return; }
            while (s.MoreTimed.Count < row) s.MoreTimed.Add(new AssistTimed());
            if (skill.HasValue) s.MoreTimed[row - 1].Skill = skill.Value;
            if (seconds.HasValue) s.MoreTimed[row - 1].Seconds = seconds.Value;
        });
        private static MagicType PracticeDoneTold = MagicType.None, PracticeTargetTold = MagicType.None;

        /// <summary>P6-11: the highest level a spell reaches by use (books and items give the levels above).</summary>
        public const int PracticeMaxLevel = 3;

        /// <summary>P6-11: spells that cannot be practised by casting: passive ones and switches.</summary>
        public static readonly HashSet<MagicType> NotPractised = new()
        {
            MagicType.Swordsmanship, MagicType.SpiritSword, MagicType.VineTreeDance, MagicType.WillowDance,
            MagicType.Thrusting, MagicType.HalfMoon, MagicType.DestructiveSurge, MagicType.FlameSplash,
            // spells that move the player (or pull others): practising them would walk it out of a hunt
            MagicType.ShoulderDash, MagicType.Interchange, MagicType.Beckon, MagicType.MassBeckon, MagicType.Teleportation, MagicType.GeoManipulation,
            MagicType.DanceOfSwallow,
        };

        /// <summary>P6-11: spells that train when cast on oneself; every other spell trains only when it hits, so it is cast at
        /// the selected monster and waits while none is selected.</summary>
        public static bool PractisedOnSelf(MagicType type) => Array.IndexOf(TimedChoices, type) >= 0 || SelfBuffs.ContainsKey(type) || type == MagicType.Heal
            || type is MagicType.SummonSkeleton or MagicType.SummonShinsu or MagicType.SummonJinSkeleton or MagicType.SummonDemonicCreature or MagicType.SummonDead;

        /// <summary>A wild monster: no owner (the server sends no owner as an empty name, never null) and not a companion.</summary>
        public static bool WildMonster(string petOwner, bool companion) => string.IsNullOrEmpty(petOwner) && !companion;

        /// <summary>P6-11: the selected live monster within spell range to practise on, or null.</summary>
        private static MapObject PracticeTarget(UserObject user)
        {
            foreach (MapObject ob in new[] { MapObject.MagicObject, MapObject.TargetObject })
                if (ob is MonsterObject mon && !mon.Dead && WildMonster(mon.PetOwner, mon.CompanionObject != null)
                    && Functions.InRange(user.CurrentLocation, mon.CurrentLocation, Globals.MagicRange))
                    return mon;
            // While the server hunts nothing needs to be selected: the nearest monster.
            return !GameScene.Game.AutoHuntActive ? null : GameScene.Game.MapControl.Objects.Where(ob => Hostile(ob) && Functions.InRange(user.CurrentLocation, ob.CurrentLocation, Globals.MagicRange))
                .MinBy(ob => Functions.Distance(user.CurrentLocation, ob.CurrentLocation));
        }

        /// <summary>P6-11: the character level the spell's next training level needs (as the server's LevelMagic).</summary>
        public static int PracticeNeedLevel(ClientUserMagic magic) => PracticeNeedLevel(magic.Level, magic.Info.NeedLevel1, magic.Info.NeedLevel2, magic.Info.NeedLevel3);
        public static int PracticeNeedLevel(int level, int need1, int need2, int need3) => level switch { 0 => need1, 1 => need2, _ => need3 };

        /// <summary>P6-11: whether this learnt spell can still be practised.</summary>
        public static bool CanPractise(ClientUserMagic magic) => magic?.Info != null && CanPractise(magic.Info.Magic, magic.Info.School, magic.Level);
        public static bool CanPractise(MagicType type, MagicSchool school, int level) =>
            !NotPractised.Contains(type) && school != MagicSchool.Horse && level < PracticeMaxLevel;
        private static readonly Dictionary<MagicType, DateTime> SkillWait = new();
        private static int LastPoisonShape = -1, LastAmuletShape = 0;

        /// <summary>Waits start over (another character, or the settings changed).</summary>
        private static void ResetWaits()
        {
            NextSkill = NextSwap = NextToggle = NextPoisonSwap = NextPractice = DateTime.MinValue;
            NextProtect = NextQuit = TownRefusedUntil = RandomRefusedUntil = DateTime.MinValue;
            RandomHpAtUse = int.MaxValue;
            LastScrollShape = 0;
            QuitArmed = false;
            Array.Fill(NextTimed, DateTime.MinValue);
            SkillWait.Clear();
            PetSeen.Clear();
            PetWait.Clear();
            Healing = HideTried = false;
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

        private static readonly SwordCombo Combo = new();
        private static readonly Dictionary<MagicType, DateTime> SwordSince = new();

        /// <summary>Blade Storm when the 莲月＋烈火 combo is on and possible (learnt; ready or with the mana for it), else null.</summary>
        private static ClientUserMagic ComboStorm(UserObject user)
        {
            if (!Settings.SwordCombo || !Rules.ClassSkills || Settings.PauseAll) return null;
            ClientUserMagic storm = Castable(MagicType.BladeStorm);
            return storm != null && (user.CanBladeStorm || storm.Cost <= user.CurrentMP) ? storm : null;
        }

        /// <summary>With the combo on the swords are readied again and again: no line in the chat each time one is ready or runs out.</summary>
        public static bool QuietSwords => GameScene.Game?.User is { } user && ComboStorm(user) != null;
        private static readonly string[] SwordGone = { "的能量已经从你的武器上消失", "has left your weapon." };
        public static bool QuietMessage(string text, MessageType type) => type == MessageType.System && text != null && QuietSwords && SwordGone.Any(text.EndsWith);

        /// <summary>The combo keeps the ready swords: this blow is without them. Only against a wild monster next to the player,
        /// where it also readies them: against players they are used at once.</summary>
        public static bool HoldSwords(UserObject user)
        {
            if (!Hostile(MapObject.TargetObject) || !Functions.InRange(MapObject.TargetObject.CurrentLocation, user.CurrentLocation, 1)) return false;
            ClientUserMagic storm = ComboStorm(user);
            if (storm == null) return false;
            DateTime end = WeaponSkills.Where(t => Ready(user, t)).Select(t => SwordSince.TryGetValue(t, out DateTime since) ? since : CEnvir.Now).DefaultIfEmpty(CEnvir.Now).Min().AddSeconds(SwordCombo.ChargeSeconds);
            return Combo.Hold(CEnvir.Now, user.CanBladeStorm, storm.NextCast, end);
        }

        /// <summary>隔位刺杀: the direction to stab in when the selected monster stands two cells away in a line (with no player or
        /// pet in between), else null. The player stays there.</summary>
        public static MirDirection? StabPosition(UserObject user)
        {
            if (!Settings.StabFromTwo || !Rules.ClassSkills || Settings.PauseAll || user.Horse != HorseType.None || MapObject.TargetObject is not MonsterObject m || m.Dead
                || !string.IsNullOrEmpty(m.PetOwner) || m.CompanionObject != null) return null;
            ClientUserMagic stab = Castable(MagicType.Thrusting);
            if (stab == null || stab.Cost > user.CurrentMP) return null;
            MirDirection direction = Functions.DirectionFromPoint(user.CurrentLocation, m.CurrentLocation);
            if (Functions.Move(user.CurrentLocation, direction, 2) != m.CurrentLocation) return null;
            Point between = Functions.Move(user.CurrentLocation, direction);
            return GameScene.Game.MapControl.Objects.Any(ob => !ob.Dead && ob.CurrentLocation == between && (ob is PlayerObject || !string.IsNullOrEmpty(ob.PetOwner))) ? null : direction;
        }

        /// <summary>The same once Thrusting is on; it is switched on when needed.</summary>
        public static MirDirection? StabDirection(UserObject user)
        {
            if (StabPosition(user) is not MirDirection direction) return null;
            if (user.CanThrusting) return direction;
            if (CEnvir.Now >= NextToggle)
            {
                NextToggle = CEnvir.Now.AddSeconds(1.5);
                GameScene.Game.CastMagic(Known(MagicType.Thrusting));
            }
            return null;
        }

        /// <summary>The learnt spell when the character's level or the spell's ring allows it now (GameScene.CastMagic's rule), else null.</summary>
        private static ClientUserMagic Castable(MagicType type) => Known(type) is { } magic && GameScene.Game.MagicAllowed(magic) ? magic : null;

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
        /// a second after the last step. While the server hunts it walks and strikes without a pause: then between two of its
        /// actions is enough (user 2026-12-29: the shield, buffs and pets ticked here hardly ever came while hunting); the server
        /// lets the player's own spell go first.</summary>
        private static bool Idle(UserObject user) => GameScene.Game.AutoHuntActive
            ? user.MagicAction == null && CEnvir.Now >= user.NextMagicTime && user.Horse == HorseType.None
            : user.CurrentAction == MirAction.Standing && user.ActionQueue.Count == 0 && user.MagicAction == null
            && CEnvir.Now >= user.NextMagicTime && CEnvir.Now >= user.MoveTime.AddSeconds(1)
            && GameScene.Game.MapControl.MapButtons == MouseButtons.None && !GameScene.Game.AutoRun && GameScene.Game.AutoPathRoute == null
            && !GameScene.Game.MapControl.Mining;

        /// <summary>Strength of Faith needs 5 plain (shape 0) amulets on the server, which takes the mana even without them.</summary>
        /// <summary>Plain (shape 0) amulets each spell takes on the server, which takes the mana even when they are missing.</summary>
        public static readonly Dictionary<MagicType, int> AmuletsNeeded = new()
        {
            [MagicType.StrengthOfFaith] = 5, [MagicType.MagicResistance] = 1, [MagicType.ElementalSuperiority] = 1,
            [MagicType.Resilience] = 2, [MagicType.LifeSteal] = 2, [MagicType.BloodLust] = 2, [MagicType.Invisibility] = 2,
            [MagicType.CelestialLight] = 20,
        };

        private static bool CanCast(MagicType type)
        {
            if (!AmuletsNeeded.TryGetValue(type, out int needed)) return true;
            ClientUserItem amulet = GameScene.Game.CharacterBox?.Grid?[(int)EquipmentSlot.Amulet]?.Item;
            return amulet != null && amulet.Info.ItemType == ItemType.Amulet && amulet.Info.Shape == 0 && amulet.Count >= needed;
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
            bool hunting = GameScene.Game.AutoHuntActive;
            MapObject target = MapObject.TargetObject;
            if (hunting && (target == null || target.Dead)) // the server chooses: the monster next to the player
                target = GameScene.Game.MapControl.Objects.FirstOrDefault(ob => Hostile(ob) && ob.CurrentLocation != user.CurrentLocation && Functions.InRange(ob.CurrentLocation, user.CurrentLocation, 1));
            bool monsterNext = target is MonsterObject m && !m.Dead && string.IsNullOrEmpty(m.PetOwner) && m.CompanionObject == null
                               && Functions.InRange(target.CurrentLocation, user.CurrentLocation, 1);
            foreach (MagicType type in WeaponSkills) // when each became ready: they run out after 12 seconds
                if (!Ready(user, type)) SwordSince.Remove(type); else SwordSince.TryAdd(type, CEnvir.Now);
            ClientUserMagic storm = ComboStorm(user);
            // While hunting the server uses the swords.
            // The combo keeps them ready all the time, with or without a monster near (user 2026-12-29); else one for the monster next to the player.
            if ((monsterNext || storm != null) && !hunting && user.Horse == HorseType.None && (storm != null || !WeaponSkills.Any(t => Ready(user, t))))
                foreach (MagicType type in new[] { MagicType.BladeStorm, MagicType.DragonRise, MagicType.FlamingSword })
                {
                    if (Ready(user, type)) continue;
                    if (storm != null && type != MagicType.BladeStorm && !Combo.MayReadyOther(CEnvir.Now, user.CanBladeStorm, storm.NextCast)) continue;
                    // The combo readies Blade Storm and Flaming Sword whether ticked or not.
                    if (!(Settings.AutoSkills.Contains(type) || storm != null && type != MagicType.DragonRise) || (SkillWait.TryGetValue(type, out DateTime w) && CEnvir.Now < w)) continue;
                    ClientUserMagic magic = Known(type);
                    if (magic == null || CEnvir.Now < magic.NextCast || magic.Cost > user.CurrentMP) continue;
                    GameScene.Game.CastMagic(magic);
                    SkillWait[type] = CEnvir.Now.AddSeconds(3);
                    NextSkill = CEnvir.Now.AddMilliseconds(500);
                    return;
                }

            if (inFight && idle && Dodge(user)) { NextSkill = CEnvir.Now.AddMilliseconds(500); return; }
            if (inFight && monsterNext && FightSkills(user, (MonsterObject)target)) return;
            if (inFight && !hunting && Settings.PoisonAlternate) AlternatePoison(target);
            if (Settings.LowHpHeal && LowHealth(user)) return;

            if (!idle) return;

            // Buffs kept up
            foreach (MagicType type in Settings.AutoSkills)
            {
                if (!SelfBuffs.TryGetValue(type, out BuffType buff)) continue;
                if (SkillWait.TryGetValue(type, out DateTime wait) && CEnvir.Now < wait) continue;
                if (type == MagicType.Endurance && !inFight) continue;
                if (type == MagicType.Renounce && user.CurrentHP < user.Stats[Stat.Health] * 0.6) continue; // it costs health
                if (type == MagicType.StrengthOfFaith && OwnPets(user).Count == 0) continue; // a pet spell
                ClientUserMagic magic = Known(type);
                if (magic == null || HasBuff(user, buff) || !CanCast(type) || CEnvir.Now < magic.NextCast || magic.Cost > user.CurrentMP) continue;

                GameScene.Game.CastMagic(magic, Array.IndexOf(CastOnSelf, type) >= 0 ? user : null);
                SkillWait[type] = CEnvir.Now.AddSeconds(3); // the buff comes back from the server
                NextSkill = CEnvir.Now.AddMilliseconds(500);
                return;
            }

            // Pet buffs
            if (Settings.PetBuffs)
                foreach (MonsterObject pet in OwnPets(user))
                    foreach (var (type, buff) in PetBuffs)
                    {
                        if (!Settings.AutoSkills.Contains(type) || pet.VisibleBuffs.ContainsKey(buff)) continue;
                        if (PetWait.TryGetValue((pet.ObjectID, type), out DateTime wait) && CEnvir.Now < wait) continue;
                        ClientUserMagic magic = Known(type);
                        if (magic == null || !CanCast(type) || CEnvir.Now < magic.NextCast || magic.Cost > user.CurrentMP) continue;
                        GameScene.Game.CastMagic(magic, pet);
                        PetWait[(pet.ObjectID, type)] = CEnvir.Now.AddSeconds(5);
                        NextSkill = CEnvir.Now.AddMilliseconds(500);
                        return;
                    }

            // The timed spells (one cast at a time; a row that cannot be cast now does not hold the others back)
            for (int row = 0; row < TimedRows; row++)
            {
                var (skill, seconds) = TimedRow(row);
                if (skill == MagicType.None || Array.IndexOf(TimedChoices, skill) < 0 || CEnvir.Now < NextTimed[row]) continue;
                ClientUserMagic magic = Known(skill);
                if (magic == null || !CanCast(skill) || CEnvir.Now < magic.NextCast || magic.Cost > user.CurrentMP) continue;
                GameScene.Game.CastMagic(magic);
                NextTimed[row] = CEnvir.Now.AddSeconds(Math.Clamp(seconds, 1, 3600));
                NextSkill = CEnvir.Now.AddMilliseconds(500);
                return;
            }

            // P6-11 自动练技能
            if (Settings.PracticeSkill != MagicType.None && CEnvir.Now >= NextPractice)
            {
                ClientUserMagic magic = Known(Settings.PracticeSkill);
                if (magic == null) return;
                if (!CanPractise(magic))
                {
                    if (PracticeDoneTold != Settings.PracticeSkill && magic.Level >= PracticeMaxLevel)
                    {
                        PracticeDoneTold = Settings.PracticeSkill;
                        GameScene.Game.ReceiveChat(Text($"{magic.Info.Name} 已经练到 {PracticeMaxLevel} 级（再往上要技能书），自动练技能停了。",
                            $"{magic.Info.Name} is at level {PracticeMaxLevel} (books give the rest); practice stopped."), MessageType.System);
                    }
                    return;
                }
                int need = PracticeNeedLevel(magic);
                if (user.Level < need)
                {
                    if (PracticeDoneTold != Settings.PracticeSkill)
                    {
                        PracticeDoneTold = Settings.PracticeSkill;
                        GameScene.Game.ReceiveChat(Text($"{magic.Info.Name} 要角色 {need} 级才能继续练，自动练技能先停着。",
                            $"{magic.Info.Name} needs character level {need} to train further; practice waits."), MessageType.System);
                    }
                    return;
                }
                MapObject at = PractisedOnSelf(Settings.PracticeSkill) ? null : PracticeTarget(user);
                if (at == null && !PractisedOnSelf(Settings.PracticeSkill))
                {
                    if (PracticeTargetTold != Settings.PracticeSkill) // once for each skill chosen, not after every kill
                    {
                        PracticeTargetTold = Settings.PracticeSkill;
                        GameScene.Game.ReceiveChat(Text($"{magic.Info.Name} 要打中怪才涨经验：选中身边的一只怪，自动练技能就朝它放。",
                            $"{magic.Info.Name} trains only when it hits: select a monster nearby and practice casts at it."), MessageType.System);
                    }
                    return;
                }
                PracticeDoneTold = MagicType.None;
                if (!CanCast(Settings.PracticeSkill) || CEnvir.Now < magic.NextCast || magic.Cost > user.CurrentMP) return;
                GameScene.Game.CastMagic(magic, at);
                NextPractice = CEnvir.Now.AddSeconds(Math.Clamp(Settings.PracticeSeconds, 1, 3600));
                NextSkill = CEnvir.Now.AddMilliseconds(500);
            }
        }

        /// <summary>The player's own live pets in spell range (not companions), summoned at least 4 seconds ago.</summary>
        private static List<MonsterObject> OwnPets(UserObject user)
        {
            var list = new List<MonsterObject>();
            foreach (MapObject ob in GameScene.Game.MapControl.Objects)
                if (ob is MonsterObject mon && !mon.Dead && mon.CompanionObject == null && mon.PetOwner == user.Name
                    && Functions.InRange(user.CurrentLocation, mon.CurrentLocation, Globals.MagicRange))
                {
                    if (!PetSeen.TryGetValue(mon.ObjectID, out DateTime seen)) PetSeen[mon.ObjectID] = seen = CEnvir.Now;
                    if (CEnvir.Now >= seen.AddSeconds(4)) list.Add(mon);
                }
            return list;
        }
        private static readonly Dictionary<uint, DateTime> PetSeen = new();
        private static readonly Dictionary<(uint Pet, MagicType Spell), DateTime> PetWait = new();

        public static bool Hostile(MapObject ob) => ob is MonsterObject mon && !mon.Dead && string.IsNullOrEmpty(mon.PetOwner) && mon.CompanionObject == null
                                                       && mon.MonsterInfo != null && mon.MonsterInfo.AI >= 0; // guards and still things do not count

        /// <summary>⑦ In a fight with a monster next to the player: Swift Blade / Seismic Slam at it, the four flowers, and Half
        /// Moon / Destructive Surge switched on or off by how many monsters stand around.</summary>
        private static bool FightSkills(UserObject user, MonsterObject target)
        {
            foreach (MagicType type in AttackSkills)
            {
                if (!Settings.AutoSkills.Contains(type) || (SkillWait.TryGetValue(type, out DateTime w) && CEnvir.Now < w)) continue;
                ClientUserMagic magic = Known(type);
                if (magic == null || CEnvir.Now < magic.NextCast || magic.Cost > user.CurrentMP || user.MagicAction != null || CEnvir.Now < user.NextMagicTime) continue;
                GameScene.Game.CastMagic(magic, target);
                SkillWait[type] = CEnvir.Now.AddSeconds(2);
                NextSkill = CEnvir.Now.AddMilliseconds(500);
                return true;
            }

            if (GameScene.Game.AutoHuntActive) return false; // the flowers, Half Moon and Destructive Surge: the server's own choice for each blow

            if (Settings.AutoSkills.Contains(MagicType.FullBloom))
            {
                MagicType next = user.Buffs.Any(x => x.Type == BuffType.RedLotus) ? MagicType.SweetBrier
                    : user.Buffs.Any(x => x.Type == BuffType.WhiteLotus) ? MagicType.RedLotus
                    : user.Buffs.Any(x => x.Type == BuffType.FullBloom) ? MagicType.WhiteLotus : MagicType.FullBloom;
                ClientUserMagic magic = Castable(next) ?? Castable(next = MagicType.FullBloom); // a step not learnt: start again
                if (magic != null && user.AttackMagic != next && CEnvir.Now >= magic.NextCast && magic.Cost <= user.CurrentMP
                    && !(SkillWait.TryGetValue(next, out DateTime w) && CEnvir.Now < w))
                {
                    GameScene.Game.CastMagic(magic);
                    SkillWait[next] = CEnvir.Now.AddSeconds(1);
                    NextSkill = CEnvir.Now.AddMilliseconds(300);
                    return true;
                }
            }

            bool surge = Settings.AutoSkills.Contains(MagicType.DestructiveSurge) && Known(MagicType.DestructiveSurge) != null;
            bool half = Settings.AutoSkills.Contains(MagicType.HalfMoon) && Known(MagicType.HalfMoon) != null;
            if ((surge || half) && CEnvir.Now >= NextToggle)
            {
                int around = GameScene.Game.MapControl.Objects.Count(ob => Hostile(ob) && ob.CurrentLocation != user.CurrentLocation
                                                                           && Functions.InRange(ob.CurrentLocation, user.CurrentLocation, 1));
                bool wantSurge = surge && around >= 3, wantHalf = half && !wantSurge && around >= 2;
                MagicType change = surge && user.CanDestructiveSurge != wantSurge ? MagicType.DestructiveSurge
                    : half && user.CanHalfMoon != wantHalf ? MagicType.HalfMoon : MagicType.None;
                if (change != MagicType.None)
                {
                    NextToggle = CEnvir.Now.AddSeconds(1.5); // the game allows one switch a second; the answer comes back first
                    GameScene.Game.CastMagic(Known(change));
                    return true;
                }
            }
            return false;
        }
        private static DateTime NextToggle, NextPoisonSwap;
        private static bool Healing, HideTried;

        /// <summary>⑦ Taoist, health under half: invisibility first (if learnt and not on), then healing oneself until 80%.</summary>
        private static bool LowHealth(UserObject user)
        {
            int max = user.Stats[Stat.Health];
            if (max <= 0) return false;
            var (start, stop) = HealBand(max);
            if (user.CurrentHP < start) Healing = true;
            else if (user.CurrentHP >= stop) Healing = false;
            if (!Healing) HideTried = false;
            if (!Healing || user.MagicAction != null || CEnvir.Now < user.NextMagicTime) return false;

            // Once per spell of low health: walking ends invisibility on the server, casting it again each time would only eat amulets.
            ClientUserMagic hide = Known(MagicType.Invisibility);
            if (hide != null && !HideTried && !user.Buffs.Any(x => x.Type == BuffType.Invisibility || x.Type == BuffType.Transparency)
                && CanCast(MagicType.Invisibility) && CEnvir.Now >= hide.NextCast && hide.Cost <= user.CurrentMP)
            {
                HideTried = true;
                GameScene.Game.CastMagic(hide);
                NextSkill = CEnvir.Now.AddMilliseconds(500);
                return true;
            }
            ClientUserMagic heal = Known(MagicType.Heal);
            if (heal == null || CEnvir.Now < heal.NextCast || heal.Cost > user.CurrentMP) return false;
            GameScene.Game.CastMagic(heal, user);
            NextSkill = CEnvir.Now.AddMilliseconds(500);
            return true;
        }

        /// <summary>⑦ Green and red poison by turns: once the target has the poison in the slot and not the other, the other kind
        /// from the bag goes into the slot (green is shape 0, red the others, as the server's Poison Dust reads them).</summary>
        private static void AlternatePoison(MapObject target)
        {
            if (target == null || target.Dead || CEnvir.Now < NextPoisonSwap) return;
            ClientUserItem poison = GameScene.Game.CharacterBox?.Grid?[(int)EquipmentSlot.Poison]?.Item;
            DXItemCell[] bag = GameScene.Game.InventoryBox?.Grid?.Grid;
            if (poison == null || bag == null) return;
            bool green = poison.Info.Shape == 0;
            bool hasGreen = (target.Poison & PoisonType.Green) == PoisonType.Green, hasRed = (target.Poison & PoisonType.Red) == PoisonType.Red;
            if (green ? !hasGreen || hasRed : !hasRed || hasGreen) return;
            DXItemCell other = bag.FirstOrDefault(x => x?.Item?.Info != null && x.Item.Info.ItemType == ItemType.Poison && (x.Item.Info.Shape == 0) != green
                                                      && !x.Locked && GameScene.Game.CanUseItem(x.Item));
            if (other == null) return;
            NextPoisonSwap = CEnvir.Now.AddSeconds(2);
            LastPoisonShape = other.Item.Info.Shape; // the empty-slot refill keeps to it
            other.UseItem();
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
            Quit();
            int town = TownHp, random = RandomHp;
            if (town == 0 && random == 0) return;
            if (GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return;
            UserObject user = MapObject.User;
            if (user.Stats[Stat.Health] <= 0) return;
            int hp = user.CurrentHP;
            CheckLastScroll(user);

            if (hp >= Math.Max(town, random)) RandomHpAtUse = int.MaxValue; // recovered: random may be used again
            if (user.Dead || user.InSafeZone || GameScene.Game.NPCBox?.Visible == true || CEnvir.Now < NextProtect) return;

            MapInfo map = GameScene.Game.MapControl?.MapInfo;
            bool instanceOk = GameScene.Game.MapControl?.InstanceInfo == null || GameScene.Game.MapControl.InstanceInfo.AllowTeleport;
            bool townOk = town > 0 && hp < town && map != null && map.AllowTT && instanceOk && CEnvir.Now >= TownRefusedUntil;
            bool randomOk = random > 0 && hp < random && map != null && map.AllowRT && instanceOk && CEnvir.Now >= RandomRefusedUntil
                            && hp < RandomHpAtUse;
            bool wanted = (town > 0 && hp < town) || (random > 0 && hp < random && hp < RandomHpAtUse);

            if (townOk && UseScroll(TownTeleportShape, Settings.TownItem, user)) return;
            if (randomOk && UseScroll(RandomTeleportShape, Settings.RandomItem, user)) { RandomHpAtUse = hp; return; }

            if (wanted && CEnvir.Now >= NextMissingHint)
            {
                NextMissingHint = CEnvir.Now.AddSeconds(30);
                string why = map != null && ((town > 0 && !map.AllowTT) || (random > 0 && !map.AllowRT) || !instanceOk)
                    ? Text("这张地图不允许使用传送卷", "this map does not allow teleport scrolls")
                    : Text("背包里没有能用的回城卷或随机卷", "no usable town or random teleport scroll in the bag");
                GameScene.Game.ReceiveChat(Text($"[大补帖] 血量 {hp}，{why}", $"[Assist] Health {hp}, {why}"), MessageType.System);
            }
        }

        private static DateTime NextQuit, NextQuitHint;
        /// <summary>Health was at or above the 自动小退 line since entering the game.</summary>
        private static bool QuitArmed;

        /// <summary>自动下线: health below the line → back to the character list. The game refuses that within 10 seconds of a
        /// fight (on the server too), so it waits for that and says so; never while dead or watching.</summary>
        private static void Quit()
        {
            int quit = QuitHp;
            if (quit == 0 || GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null || MapObject.User.Dead) return;
            UserObject user = MapObject.User;
            if (user.Stats[Stat.Health] <= 0) return;
            // Only after health was seen above the line since entering the game: a character saved at low health would
            // otherwise leave again on every login (health does not come back at the character list).
            if (user.CurrentHP >= quit) { QuitArmed = true; return; }
            if (!QuitArmed || user.InSafeZone) return;
            if (CEnvir.Now < user.CombatTime.AddSeconds(10))
            {
                if (CEnvir.Now < NextQuitHint) return;
                NextQuitHint = CEnvir.Now.AddSeconds(10);
                GameScene.Game.ReceiveChat(Text($"[大补帖] 血量低于 {quit}，脱离战斗 10 秒后自动小退。", $"[Assist] Health below {quit}: back to characters 10 s after the fight."), MessageType.Hint);
                return;
            }
            if (CEnvir.Now < NextQuit) return;
            NextQuit = CEnvir.Now.AddSeconds(5);
            GameScene.Game.ReceiveChat(Text($"[大补帖] 血量低于 {quit}，自动小退。", $"[Assist] Health below {quit}: back to characters."), MessageType.System);
            CEnvir.Enqueue(new Library.Network.ClientPackets.Logout());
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

        /// <summary>The chosen scroll (item index) first; any other of the kind when it is not in the bag.</summary>
        private static bool UseScroll(int shape, int chosen, UserObject user)
        {
            var cells = GameScene.Game.InventoryBox?.Grid?.Grid?.Where(x => x?.Item?.Info != null
                && x.Item.Info.ItemType == ItemType.Consumable && x.Item.Info.Shape == shape && !x.Locked && GameScene.Game.CanUseItem(x.Item)).ToList();
            DXItemCell cell = cells?.FirstOrDefault(x => x.Item.Info.Index == chosen) ?? cells?.FirstOrDefault();
            if (cell == null || !cell.UseItem()) return false;
            NextProtect = CEnvir.Now.AddSeconds(3);
            LastScrollShape = shape; LastScrollTime = CEnvir.Now; LastScrollLocation = user.CurrentLocation;
            LastScrollMap = GameScene.Game.MapControl?.MapInfo?.Index ?? 0;
            GameScene.Game.ReceiveChat(Text($"[大补帖] 血量 {user.CurrentHP}，用了{cell.Item.Info.ItemName}", $"[Assist] Health {user.CurrentHP}, used {cell.Item.Info.ItemName}"), MessageType.Hint);
            return true;
        }

        public static event Action Changed;

        /// <summary>Loads the settings of the character entering the game (a fresh set when there is none or the file is broken).
        /// No name (watching another player): defaults, kept for this session only.</summary>
        /// <summary>The server sent this character's full stats (S.StatsUpdate) since its settings were loaded.</summary>
        public static bool StatsReceived;

        public static void Load(string characterName)
        {
            StatsReceived = false;
            if (Dirty) { Dirty = false; Save(); } // the last character's typing first
            Alerted.Clear();
            ResetWaits();
            Replied.Clear();
            DiedAt = NextRevive = NextBook = DateTime.MinValue;
            NextShout = CEnvir.Now.AddSeconds(MinShoutSeconds);
            ResetStats();
            SmartSent = (-1, -1); // a new game: the server starts with none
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
                Settings.BossAlertMonsters ??= new(); Settings.MonsterLooks ??= new();
                Settings.MagicLockPlayer ??= new(); Settings.MagicLockMonster ??= new(); Settings.MagicItem ??= new();
                Settings.MagicExtraKeys ??= new();
                Settings.AlertItems ??= new(); Settings.HideItemNames ??= new();
                Settings.MoreTimed ??= new();
                Settings.MoreTimed.RemoveAll(x => x == null);
                while (Settings.MoreTimed.Count < TimedRows - 1) Settings.MoreTimed.Add(new AssistTimed());
                if (Settings.MoreTimed.Count > TimedRows - 1) Settings.MoreTimed.RemoveRange(TimedRows - 1, Settings.MoreTimed.Count - (TimedRows - 1));
                HiddenNamesChanged();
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
            NextPractice = DateTime.MinValue; Array.Fill(NextTimed, DateTime.MinValue); // a shorter interval takes effect at once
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
            if (!BossAlert || monster?.MonsterInfo == null || !BossAlertFor(monster.MonsterInfo) || monster.Dead) return;
            if (!string.IsNullOrEmpty(monster.PetOwner) || !Alerted.Add(monster.ObjectID)) return;
            GameScene.Game?.ReceiveChat(Text($"[大补帖] 发现 Boss：{monster.MonsterInfo.MonsterName}（{monster.CurrentLocation.X}, {monster.CurrentLocation.Y}）",
                $"[Assist] Boss in sight: {monster.MonsterInfo.MonsterName} ({monster.CurrentLocation.X}, {monster.CurrentLocation.Y})"), MessageType.System);
        }

        /// <summary>A superior or elite item lies nearby: once per item, by what the ground shows (a part shows the item it is part of).</summary>
        public static void ItemAppeared(ItemObject item)
        {
            if (!GoodDropAlert || item?.Item?.Info == null || item.Item.Info.ItemType == ItemType.Currency) return;
            ItemInfo info = item.ShownInfo ?? item.Item.Info;
            bool listed = Settings.AlertItems.Contains(info.Index);
            if ((info.Rarity == Rarity.Common && !listed) || !Alerted.Add(item.ObjectID)) return;
            string rarity = info.Rarity == Rarity.Elite ? Text("稀世", "Elite") : info.Rarity == Rarity.Superior ? Text("高级", "Superior") : Text("提示的", "listed");
            bool part = item.Item.Info.ItemEffect == ItemEffect.ItemPart;
            GameScene.Game?.ReceiveChat(Text($"[大补帖] 附近有{rarity}物品：{info.ItemName}{(part ? "（碎片）" : "")}（{item.CurrentLocation.X}, {item.CurrentLocation.Y}）",
                $"[Assist] {rarity} item nearby: {info.ItemName}{(part ? " (part)" : "")} ({item.CurrentLocation.X}, {item.CurrentLocation.Y})"), MessageType.Hint);
        }

        /// <summary>Changes whenever the hidden ground names change (the names drawn are cached until something changes).</summary>
        public static int HiddenNamesVersion { get; private set; }
        public static void HiddenNamesChanged() => HiddenNamesVersion++;

        /// <summary>A ground item whose name the player chose not to see (by the item it shows as).</summary>
        public static bool HideItemName(MapObject ob) => Rules.Display && Settings.HideItemNames.Count > 0 && ob is ItemObject item && item.Item?.Info != null
            && Settings.HideItemNames.Contains((item.ShownInfo ?? item.Item.Info).Index);

        /// <summary>An NPC's or monster's overhead words the player chose not to see.</summary>
        public static bool HideChatFrom(uint objectID)
        {
            if (!HideCompanionChat) return false;
            MapObject ob = GameScene.Game?.MapControl?.Objects.FirstOrDefault(x => x.ObjectID == objectID);
            return ob is MonsterObject monster && monster.CompanionObject != null;
        }

        // 大补帖 third round: 怪物 page
        /// <summary>A real boss by default: ticked Boss and gives experience (gates, flags and the leftover 防挂机使者 give none).</summary>
        public static bool DefaultBossAlert(MonsterInfo info) => info != null && info.IsBoss && info.Experience > 0;
        public static bool BossAlertFor(MonsterInfo info) => info != null && (Settings.BossAlertMonsters.TryGetValue(info.Index, out bool on) ? on : DefaultBossAlert(info));
        /// <summary>AIs that never attack first (the server's Passive monsters: chickens, deer, wild horses and the like).</summary>
        public static readonly HashSet<int> PassiveAI = new() { 1, 2, 86, 129, 135, 136 };
        /// <summary>Attacks first: not passive, not a guard, and able to fight (gates and trees have no AI of their own that attacks).</summary>
        public static bool Aggressive(MonsterInfo info) => info != null && info.AI >= 0 && !PassiveAI.Contains(info.AI) && info.AI != 4;
        /// <summary>The look a monster is drawn with: the player's replacement (display only) or its own.</summary>
        public static MonsterImage LookOf(MonsterInfo info)
        {
            if (info == null) return MonsterImage.None;
            if (Rules.Display && Settings.MonsterLooks.TryGetValue(info.Index, out int other))
            {
                MonsterInfo look = Globals.MonsterInfoList?.Binding?.FirstOrDefault(x => x.Index == other);
                if (look != null) return look.Image;
            }
            return info.Image;
        }

        // 大补帖 third round: 魔法 page
        /// <summary>Spells that remember the monster (and, with the lock, the player) they hit and keep casting at it (GameScene.CastMagic).</summary>
        public static readonly HashSet<MagicType> LockableSpells = new()
        {
            MagicType.FireBall, MagicType.IceBolt, MagicType.LightningBall, MagicType.GustBlast, MagicType.ElectricShock, MagicType.AdamantineFireBall,
            MagicType.FireBounce, MagicType.ThunderBolt, MagicType.ChainLightning, MagicType.IceBlades, MagicType.Cyclone, MagicType.ExpelUndead,
            MagicType.LightningStrike, MagicType.IceRain, MagicType.IceDragon,
            MagicType.PoisonDust, MagicType.ExplosiveTalisman, MagicType.EvilSlayer, MagicType.GreaterEvilSlayer, MagicType.ImprovedExplosiveTalisman,
            MagicType.Parasite, MagicType.Neutralize, MagicType.SearingLight, MagicType.BindingTalisman, MagicType.BrainStorm,
            MagicType.Hemorrhage, MagicType.FlamingDaggers, MagicType.Shredding, MagicType.HundredFist,
        };
        /// <summary>Whether this spell keeps hitting the player it hit (its own choice, else the 「锁人」 option on the common page).</summary>
        public static bool LocksPlayers(MagicType type) => Rules.Display && GameScene.Game?.User != null && !MapObject.User.InSafeZone
            && (MapObject.MouseObject == null || !GameScene.Game.IsAlly(MapObject.MouseObject.ObjectID))
            && (Settings.MagicLockPlayer.TryGetValue(type, out bool on) ? on : Settings.LockPlayers);
        /// <summary>Whether this spell keeps hitting the monster it hit (the game's way; the player can turn it off per spell).</summary>
        public static bool LocksMonsters(MagicType type) => !Rules.Display || !Settings.MagicLockMonster.TryGetValue(type, out bool on) || on;
        /// <summary>Whether this spell uses the remembered target at all (a monster, or a player when it locks players).</summary>
        public static bool UsesLock(MagicType type, MapObject remembered) => remembered == null
            || (remembered.Race == ObjectType.Player ? LocksPlayers(type) : LocksMonsters(type));

        private static DateTime NextMagicItem;

        /// <summary>The 魔法 page's 毒符设定: before the spell goes out, the chosen amulet or poison from the bag goes on (when the slot
        /// holds another one). Used as a click on it would; the server handles the move before the spell.</summary>
        public static void PrepareMagicItem(MagicType type)
        {
            if (!Rules.ClassSkills || Settings.PauseAll || GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return;
            if (!Settings.MagicItem.TryGetValue(type, out int index) || index <= 0 || CEnvir.Now < NextMagicItem) return;
            ItemInfo info = Globals.ItemInfoList?.Binding?.FirstOrDefault(x => x.Index == index);
            if (info == null || (info.ItemType != ItemType.Amulet && info.ItemType != ItemType.Poison)) return;
            EquipmentSlot slot = info.ItemType == ItemType.Amulet ? EquipmentSlot.Amulet : EquipmentSlot.Poison;
            ClientUserItem worn = GameScene.Game.CharacterBox?.Grid?[(int)slot]?.Item;
            if (worn?.Info?.Index == index) return;
            DXItemCell cell = GameScene.Game.InventoryBox?.Grid?.Grid?.FirstOrDefault(x => x?.Item?.Info?.Index == index && !x.Locked && GameScene.Game.CanUseItem(x.Item));
            if (cell == null) return;
            NextMagicItem = CEnvir.Now.AddMilliseconds(500);
            if (slot == EquipmentSlot.Poison) LastPoisonShape = info.Shape; else LastAmuletShape = info.Shape;
            cell.UseItem();
        }

        /// <summary>The spell key a learnt spell has in the spell set in use, as the key's name ("" when none).</summary>
        public static string SpellKeyText(ClientUserMagic magic)
        {
            int set = GameScene.Game?.MagicBarBox?.SpellSet ?? 1;
            SpellKey key = set switch { 2 => magic.Set2Key, 3 => magic.Set3Key, 4 => magic.Set4Key, _ => magic.Set1Key };
            if (key == SpellKey.None) return "";
            if (Enum.TryParse($"SpellUse{(int)key - (int)SpellKey.Spell01 + 1:00}", out UserModels.KeyBindAction action))
            {
                string text = CEnvir.GetKeyBindLabel(action);
                if (!string.IsNullOrEmpty(text) && text != Keys.None.ToString()) return text;
            }
            return key.ToString();
        }

        public static bool Chinese => CEnvir.Language is Translations.ChineseMessages;
        public static string Text(string chinese, string english) => Chinese ? chinese : english;

        /// <summary>A currency's name for the player: the official database has "Gold" / "GG"; a name the owner changed is kept.</summary>
        public static string CurrencyName(Library.SystemModels.CurrencyInfo info, bool shortName = true)
        {
            string name = shortName ? info.Abbreviation : info.Name;
            if (!Chinese || string.IsNullOrEmpty(name) || name.Any(x => x > 127)) return name;
            return info.Type switch { CurrencyType.Gold => "金币", CurrencyType.GameGold => "元宝", CurrencyType.HuntGold => "赏金", _ => name };
        }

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
