using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Models.AutoPath;
using Server.Models.Monsters;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

namespace Server.Models
{
    /// <summary>
    /// Decision 18 ①, step 2: auto-hunt run by the server. The client only sends the switch and the settings
    /// (C.ZZAutoHuntSet) and shows what the server does. Only while [Items] AllowAutoHunt is on.
    /// <para>Each step: keep or pick the nearest wild monster in reach (inside the hunting area when one is set), attack it,
    /// or cast the chosen skill when it is in range, otherwise walk towards it; with nothing in reach walk around the area.
    /// It never walks into a safe zone or a map exit. It stops on death, a map change, low HP, a blocked map, the server
    /// switch going off, or the player moving by hand.</para>
    /// </summary>
    public partial class PlayerObject
    {
        /// <summary>Skills that only switch a state or prepare the next hit: casting them never attacks (fork list).</summary>
        public static readonly HashSet<MagicType> AutoHuntNonAttackSkills = new()
        {
            MagicType.Swordsmanship, MagicType.SpiritSword, MagicType.WillowDance, MagicType.VineTreeDance,
            MagicType.Thrusting, MagicType.HalfMoon, MagicType.FlamingSword, MagicType.DragonRise,
            MagicType.BladeStorm, MagicType.DemonicRecovery, MagicType.DestructiveSurge, MagicType.Endurance,
            MagicType.FlameSplash, MagicType.FullBloom, MagicType.WhiteLotus, MagicType.RedLotus, MagicType.SweetBrier, MagicType.Karma,
        };

        public const int AutoHuntMaxRange = 50, AutoHuntMaxPatrolPoints = 8;

        /// <summary>P6-14: spells never used as support: passive ones, switches and ones that move the player or others.</summary>
        public static readonly HashSet<MagicType> AutoHuntNoSupport = new()
        {
            MagicType.Swordsmanship, MagicType.SpiritSword, MagicType.WillowDance, MagicType.VineTreeDance,
            MagicType.Thrusting, MagicType.HalfMoon, MagicType.DestructiveSurge, MagicType.FlameSplash,
            MagicType.ShoulderDash, MagicType.Interchange, MagicType.Beckon, MagicType.MassBeckon, MagicType.Teleportation,
            MagicType.GeoManipulation, MagicType.DanceOfSwallow,
        };

        /// <summary>P6-14: patrol points from "x,y;x,y": inside the map (when its size is given), at most 8, repeats next to each other dropped.</summary>
        public static List<Point> ParsePatrol(string text, int width = int.MaxValue, int height = int.MaxValue)
        {
            var points = new List<Point>();
            if (string.IsNullOrWhiteSpace(text)) return points;
            foreach (string part in text.Split(';'))
            {
                string[] xy = part.Split(',');
                if (xy.Length != 2 || !int.TryParse(xy[0].Trim(), out int x) || !int.TryParse(xy[1].Trim(), out int y)) continue;
                if (x <= 0 || y <= 0 || x >= width || y >= height) continue;
                Point p = new(x, y);
                if (points.Count > 0 && points[^1] == p) continue;
                points.Add(p);
                if (points.Count == AutoHuntMaxPatrolPoints) break;
            }
            return points;
        }

        public static string PatrolText(IEnumerable<Point> points) => string.Join(";", points.Select(p => $"{p.X},{p.Y}"));

        private List<Point> AutoHuntPatrolPoints = new();
        private int AutoHuntPatrolIndex;
        private DateTime AutoHuntPatrolProgress;
        private int AutoHuntPatrolBest = int.MaxValue;
        private readonly Dictionary<MagicType, DateTime> AutoHuntSupportNext = new();
        private DateTime AutoHuntSupportCheck;
        private bool AutoHuntPatrolling => AutoHuntPatrolPoints.Count > 0;
        /// <summary>Walking between patrol points: the area does not hold the hunter back (the points may lie far apart).</summary>
        private bool AutoHuntPatrolWalk;
        private readonly Dictionary<MagicType, int> AutoHuntSupportFails = new();
        private readonly Dictionary<MagicType, DateTime> AutoHuntSupportCast = new();

        public bool AutoHunting { get; private set; }
        private Point AutoHuntCenter;
        private Map AutoHuntMap;
        private MonsterObject AutoHuntTarget;
        private List<Point> AutoHuntPath;
        private DateTime AutoHuntNextStep, AutoHuntNextWander;
        /// <summary>P6-10: when auto-hunt last gained experience (or started, or moved on).</summary>
        public DateTime AutoHuntLastExp;
        private ItemObject AutoHuntItem;
        private readonly HashSet<uint> AutoHuntItemsTried = new();
        private DateTime AutoHuntItemsTriedClear;
        private DateTime AutoHuntCentreProgress;
        private int AutoHuntCentreBest = int.MaxValue;
        private Point AutoHuntWanderGoal;
        private DateTime AutoHuntSkippedClean;
        /// <summary>Monsters given up on after no experience from them (ObjectID → until when).</summary>
        private readonly Dictionary<uint, DateTime> AutoHuntSkipped = new();
        private int AutoHuntTargetHp = -1;
        private bool AutoHuntSteppedBack;
        /// <summary>When the hunter first attacked the target, or last took its health down; MinValue before the first attack.</summary>
        private DateTime AutoHuntTargetHurt = DateTime.MinValue;
        /// <summary>The target is hit by hand: spells do nothing to it (a tree, or one that took no damage from them).</summary>
        private bool AutoHuntMeleeOnly;
        /// <summary>A spell was cast at the current target.</summary>
        private bool AutoHuntTargetCast;
        /// <summary>Monster kinds (MonsterInfo index) spells were seen doing nothing to in this hunt: hit by hand at once.</summary>
        private readonly HashSet<int> AutoHuntSpellProof = new();
        /// <summary>Seconds of attacking a target without taking its health down before spells are given up on it (then the target).</summary>
        public const int AutoHuntNoDamageSeconds = 10;

        /// <summary>Trees (AI 4) take 1 a hit whatever hits them, and their magic resistance blocks spells: an axe or a fist is the way.</summary>
        public static bool AutoHuntSpellsUseless(MonsterObject mob) => mob is Monsters.TreeMonster;

        private void AutoHuntNewTarget(MonsterObject mob)
        {
            AutoHuntTarget = mob;
            AutoHuntTargetHp = mob?.CurrentHP ?? -1;
            AutoHuntSteppedBack = false;
            AutoHuntTargetHurt = DateTime.MinValue;
            AutoHuntTargetCast = false;
            AutoHuntTargetSince = SEnvir.Now;
            AutoHuntMeleeOnly = mob != null && (AutoHuntSpellsUseless(mob) || AutoHuntSpellProof.Contains(mob.MonsterInfo.Index));
        }

        /// <summary>An attack on the target starts its no-damage clock (once).</summary>
        private void AutoHuntAttacking(bool spell)
        {
            if (AutoHuntTargetHurt == DateTime.MinValue) AutoHuntTargetHurt = SEnvir.Now;
            if (spell) AutoHuntTargetCast = true;
        }

        public S.ZZAutoHunt AutoHuntPacket(string message = null) => new()
        {
            Allowed = Config.AllowAutoHunt,
            Active = AutoHunting,
            Skill = Character.AutoHuntSkill,
            Range = Character.AutoHuntRange,
            StopHpPercent = Character.AutoHuntStopHp,
            Center = AutoHuntCenter,
            Message = message ?? "",
            CenterX = Character.AutoHuntCenterX,
            CenterY = Character.AutoHuntCenterY,
            NoExpSeconds = Character.AutoHuntNoExpSeconds,
            KeepDistance = Character.AutoHuntKeepDistance,
            Pickup = Character.AutoHuntPickup,
            TimeLimited = Config.AutoHuntTimeLimited,
            TimeLeft = Character.Account?.AutoTime ?? 0,
            AoeSkill = Character.AutoHuntAoeSkill,
            AoeCount = Character.AutoHuntAoeCount,
            Support1 = Character.AutoHuntSupport1,
            Support2 = Character.AutoHuntSupport2,
            Support3 = Character.AutoHuntSupport3,
            Patrol = Character.AutoHuntPatrol ?? "",
            PlayerRandom = Character.AutoHuntPlayerRandom,
            BossRandom = Character.AutoHuntBossRandom,
            FewMonsters = Character.AutoHuntFewMonsters,
            SearchRange = Character.AutoHuntSearchRange,
            SwitchSeconds = Character.AutoHuntSwitchSeconds,
            TownReturn = Character.AutoHuntTownReturn,
            Poison = Character.AutoHuntPoison,
            Support1Seconds = Character.AutoHuntSupport1Seconds,
            Support2Seconds = Character.AutoHuntSupport2Seconds,
            Support3Seconds = Character.AutoHuntSupport3Seconds,
            SkipMonsters = Character.AutoHuntSkipMonsters ?? "",
            PreferMonsters = Character.AutoHuntPreferMonsters ?? "",
            RandomSeconds = Character.AutoHuntRandomSeconds,
            RepairMinutes = Character.AutoHuntRepairMinutes,
            TimedRandomAllowed = Config.AutoHuntTimedRandom,
            RepairAllowed = Config.AutoHuntRepair,
            RepairCostPercent = Math.Clamp(Config.AutoHuntRepairCostPercent, 100, 1000),
            NoPush = Character.AutoHuntNoPush,
            NoSwords = Character.AutoHuntNoSwords,
            FollowsAssist = true,
        };

        /// <summary>The shortest intervals: a random scroll every 30 seconds, a field repair every 5 minutes.</summary>
        public const int AutoHuntMinRandomSeconds = 30, AutoHuntMaxRandomSeconds = 3600, AutoHuntMinRepairMinutes = 5, AutoHuntMaxRepairMinutes = 600;
        private DateTime AutoHuntNextTimedRandom, AutoHuntNextRepair;

        /// <summary>大补帖 hunt+ 定时特修: special-repairs the worn items that need it (not those still cooling down from the last
        /// special repair), paying <see cref="Config.AutoHuntRepairCostPercent"/> of the NPC price in gold. Returns the items
        /// repaired and the gold paid; nothing is repaired when the gold is not enough.</summary>
        public (int Count, long Cost, string Problem) AutoHuntFieldRepair()
        {
            long cost = 0;
            var items = new List<UserItem>();
            foreach (UserItem item in Equipment)
            {
                if (item?.Info == null || !item.Info.CanRepair || item.Info.Durability == 0 || item.CurrentDurability >= item.MaxDurability) continue;
                if ((item.Flags & UserItemFlags.Marriage) == UserItemFlags.Marriage) continue;
                if (item.Info.ItemType is not (ItemType.Weapon or ItemType.Armour or ItemType.Helmet or ItemType.Necklace or ItemType.Bracelet or ItemType.Ring or ItemType.Shoes or ItemType.Shield)) continue;
                if (SEnvir.Now < item.SpecialRepairCoolDown) continue;
                long price;
                try { price = checked(item.RepairCost(true) * Math.Clamp(Config.AutoHuntRepairCostPercent, 100, 1000) / 100); }
                catch (OverflowException) { continue; }
                if (price < 0 || price > long.MaxValue - cost) continue;
                cost += price;
                items.Add(item);
            }
            if (items.Count == 0) return (0, 0, null);
            if (cost > Gold.Amount) return (0, cost, $"金币不够特修（要 {cost:#,##0}）");
            bool refresh = false;
            foreach (UserItem item in items)
            {
                if (item.CurrentDurability == 0) refresh = true;
                item.CurrentDurability = item.MaxDurability;
                if (item.Info.ItemType != ItemType.Weapon) item.SpecialRepairCoolDown = SEnvir.Now + Config.SpecialRepairDelay;
                Enqueue(new S.ItemDurability { GridType = GridType.Equipment, Slot = Array.IndexOf(Equipment, item), CurrentDurability = item.CurrentDurability });
            }
            Gold.Amount -= cost;
            GoldChanged();
            if (refresh) RefreshStats();
            return (items.Count, cost, null);
        }

        /// <summary>Checked in the hunt loop: the field repair when it is due. Never stops the hunt.</summary>
        private void AutoHuntRepairStep()
        {
            if (!Config.AutoHuntRepair || Character.AutoHuntRepairMinutes <= 0 || SEnvir.Now < AutoHuntNextRepair) return;
            AutoHuntNextRepair = SEnvir.Now.AddMinutes(Math.Clamp(Character.AutoHuntRepairMinutes, AutoHuntMinRepairMinutes, AutoHuntMaxRepairMinutes));
            var (count, cost, problem) = AutoHuntFieldRepair();
            if (problem != null) Connection.ReceiveChat($"定时特修：{problem}，这次没修。", MessageType.System);
            else if (count > 0) Connection.ReceiveChat($"定时特修：修好 {count} 件装备，花了 {cost:#,##0} 金币。", MessageType.System);
        }

        public const int AutoHuntMaxMonsterNames = 50, AutoHuntMaxSearchRange = 30, AutoHuntMaxFewMonsters = 20;

        /// <summary>大补帖 hunt+: monster names from "a;b,c" (Chinese separators too), trimmed, no repeats, at most 50 of up to 30 characters.</summary>
        public static List<string> ParseMonsterNames(string text)
        {
            var names = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return names;
            foreach (string part in text.Split(new[] { ';', ',', '；', '，', '、', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = part.Trim();
                if (name.Length == 0 || name.Length > 30 || names.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                names.Add(name);
                if (names.Count == AutoHuntMaxMonsterNames) break;
            }
            return names;
        }

        private HashSet<string> AutoHuntSkipNames = new(StringComparer.OrdinalIgnoreCase), AutoHuntPreferNames = new(StringComparer.OrdinalIgnoreCase);
        private DateTime AutoHuntRandomCheck, AutoHuntRandomNote, AutoHuntTownCheck, AutoHuntTargetSince, AutoHuntPoisonNext, AutoHuntLastRandom;
        /// <summary>Seconds after a random jump before another (players, bosses) and before few monsters counts again.</summary>
        public const int AutoHuntRandomWait = 10, AutoHuntFewMonstersWait = 30;
        /// <summary>Poison casts at one target that did not stick (resisted, a stronger poison on it) before giving up on it.</summary>
        public const int AutoHuntPoisonMaxTries = 2;
        private MonsterObject AutoHuntPoisonTarget;
        private int AutoHuntPoisonTries;
        /// <summary>Had HP / MP potions in the bag when the hunt started (running out of one counts only then).</summary>
        private bool AutoHuntHadHpPotion, AutoHuntHadMpPotion;

        /// <summary>How far monsters and items are looked for: the player's 检测范围, else the server's search range.</summary>
        private int AutoHuntReach => Character.AutoHuntSearchRange > 0 ? Math.Clamp(Character.AutoHuntSearchRange, 1, AutoHuntMaxSearchRange) : Math.Max(Config.AutoHuntSearchRange, 1);

        private void SetAutoHuntPlus(C.ZZAutoHuntSet p)
        {
            Character.AutoHuntPlayerRandom = p.PlayerRandom;
            Character.AutoHuntBossRandom = p.BossRandom;
            Character.AutoHuntFewMonsters = Math.Clamp(p.FewMonsters, 0, AutoHuntMaxFewMonsters);
            Character.AutoHuntSearchRange = Math.Clamp(p.SearchRange, 0, AutoHuntMaxSearchRange);
            Character.AutoHuntSwitchSeconds = Math.Clamp(p.SwitchSeconds, 0, 600);
            Character.AutoHuntTownReturn = p.TownReturn;
            Character.AutoHuntPoison = p.Poison;
            Character.AutoHuntNoPush = p.NoPush;
            Character.AutoHuntNoSwords = p.NoSwords;
            Character.AutoHuntSupport1Seconds = Math.Clamp(p.Support1Seconds, 0, 3600);
            Character.AutoHuntSupport2Seconds = Math.Clamp(p.Support2Seconds, 0, 3600);
            Character.AutoHuntSupport3Seconds = Math.Clamp(p.Support3Seconds, 0, 3600);
            Character.AutoHuntSkipMonsters = string.Join(";", ParseMonsterNames(p.SkipMonsters));
            Character.AutoHuntPreferMonsters = string.Join(";", ParseMonsterNames(p.PreferMonsters));
            Character.AutoHuntRandomSeconds = p.RandomSeconds <= 0 ? 0 : Math.Clamp(p.RandomSeconds, AutoHuntMinRandomSeconds, AutoHuntMaxRandomSeconds);
            Character.AutoHuntRepairMinutes = p.RepairMinutes <= 0 ? 0 : Math.Clamp(p.RepairMinutes, AutoHuntMinRepairMinutes, AutoHuntMaxRepairMinutes);
        }

        private static bool IsHpPotion(UserItem item) => item?.Info != null && item.Info.ItemType == ItemType.Consumable && item.Info.Shape == 0 && item.Info.CanAutoPot && item.Info.Stats[Stat.Health] > 0;
        private static bool IsMpPotion(UserItem item) => item?.Info != null && item.Info.ItemType == ItemType.Consumable && item.Info.Shape == 0 && item.Info.CanAutoPot && item.Info.Stats[Stat.Mana] > 0;

        /// <summary>大补帖 hunt+ 自动回城: why the hunter should go back to town now (out of potions it started with, bag full), else null.</summary>
        /// <paramref name="companionPotions"/>: the companion's bag, which auto-potion uses too.
        public static string AutoHuntTownReason(UserItem[] inventory, bool hadHp, bool hadMp, int bagWeight, int maxBagWeight, IEnumerable<UserItem> companionPotions = null)
        {
            var potions = companionPotions == null ? inventory : inventory.Concat(companionPotions).ToArray();
            if (hadHp && !potions.Any(IsHpPotion)) return "红药用完了";
            if (hadMp && !potions.Any(IsMpPotion)) return "蓝药用完了";
            if (inventory.All(i => i != null) || (maxBagWeight > 0 && bagWeight >= maxBagWeight)) return "背包满了";
            return null;
        }

        /// <summary>大补帖 hunt+: out of potions or bag full: a town teleport, then stop. True when it stopped.</summary>
        private bool AutoHuntTownStep()
        {
            if (!Character.AutoHuntTownReturn || SEnvir.Now < AutoHuntTownCheck) return false;
            AutoHuntTownCheck = SEnvir.Now.AddSeconds(2);
            string reason = AutoHuntTownReason(Inventory, AutoHuntHadHpPotion, AutoHuntHadMpPotion, BagWeight, Stats[Stat.BagWeight], AutoHuntCompanionBag());
            if (reason == null) return false;
            // An item cannot be used just now (an auto-potion or another item a moment ago): try again shortly, so the scroll
            // is really used and the hunt is not stopped out in the field.
            if (SEnvir.Now < UseItemTime || SEnvir.Now < AutoPotionTime) { AutoHuntTownCheck = SEnvir.Now.AddMilliseconds(300); return false; }
            int slot = Array.FindIndex(Inventory, s => s?.Info != null && s.Info.ItemType == ItemType.Consumable && s.Info.Shape == 2 && CanUseItem(s));
            Map map = CurrentMap;
            Point before = CurrentLocation;
            if (slot >= 0) ItemUse(new CellLinkInfo { GridType = GridType.Inventory, Slot = slot, Count = 1 });
            bool moved = CurrentMap != map || CurrentLocation != before;
            StopAutoHunt(moved ? $"{reason}，已回城，挂机已停止。" : $"{reason}，背包里没有能用的回城卷（或这里不能回城），挂机已停止。");
            return true;
        }

        /// <summary>The companion's bag slots in use (auto-potion drinks from it too).</summary>
        private IEnumerable<UserItem> AutoHuntCompanionBag() =>
            Companion?.Inventory == null ? Enumerable.Empty<UserItem>() : Companion.Inventory.Take(Math.Max(0, Companion.Stats[Stat.CompanionInventory]));

        /// <summary>大补帖 hunt+ 遇人 / Boss / 怪少随机: what in view calls for a random scroll, else null.</summary>
        private string AutoHuntRandomReason()
        {
            if (SEnvir.Now < AutoHuntLastRandom.AddSeconds(AutoHuntRandomWait)) return null; // a scroll every few seconds would use up a stack
            if (Character.AutoHuntPlayerRandom)
                foreach (MapObject ob in VisibleObjects)
                    if (ob is PlayerObject player && player != this && !player.Dead && player.CurrentMap == CurrentMap
                        && (GroupMembers == null || !GroupMembers.Contains(player)) && Functions.InRange(CurrentLocation, player.CurrentLocation, AutoHuntReach))
                        return $"遇到玩家 {player.Name}";
            if (Character.AutoHuntBossRandom)
                foreach (MapObject ob in VisibleObjects)
                    if (ob is MonsterObject mob && AutoHuntIsRealBoss(mob) && !mob.Dead && mob.PetOwner == null
                        && Functions.InRange(CurrentLocation, mob.CurrentLocation, AutoHuntReach))
                        return $"遇到 Boss {mob.MonsterInfo.MonsterName}";
            // Few monsters: not while fighting one, and not again soon after a jump (the new place gets a chance first).
            if (Character.AutoHuntFewMonsters > 0 && !AutoHuntTargetValid(AutoHuntTarget) && SEnvir.Now >= AutoHuntLastRandom.AddSeconds(AutoHuntFewMonstersWait))
            {
                int count = VisibleObjects.Count(ob => ob is MonsterObject mob && AutoHuntTargetValid(mob));
                if (count < Character.AutoHuntFewMonsters) return $"附近的怪少于 {Character.AutoHuntFewMonsters} 只";
            }
            // 定时随机: when due and not in the middle of a fight.
            if (Config.AutoHuntTimedRandom && Character.AutoHuntRandomSeconds > 0 && SEnvir.Now >= AutoHuntNextTimedRandom && !AutoHuntTargetValid(AutoHuntTarget))
                return "定时随机";
            return null;
        }

        /// <summary>A boss worth running from: ticked Boss in the monster data, gives experience (the leftover 防挂机使者 gives none),
        /// and is not a building such as a castle gate or flag, a gate, a blocking object or a decoration.</summary>
        public static bool AutoHuntIsRealBoss(MonsterObject mob)
        {
            if (mob?.MonsterInfo == null || !mob.MonsterInfo.IsBoss || mob.MonsterInfo.Experience <= 0) return false;
            return mob is not (CastleObject or BlockingObject or JinamStoneGate or NetherworldGate or TreeMonster
                or ChristmasMonster or Doll or Puppet or MirrorImage);
        }

        /// <summary>Checked once a second, only with no area and no patrol (a random scroll would leave them). True when it moved.</summary>
        private bool AutoHuntRandomStep()
        {
            if (SEnvir.Now < AutoHuntRandomCheck || AutoHuntPatrolling || Character.AutoHuntRange > 0) return false;
            bool timed = Config.AutoHuntTimedRandom && Character.AutoHuntRandomSeconds > 0;
            if (!Character.AutoHuntPlayerRandom && !Character.AutoHuntBossRandom && Character.AutoHuntFewMonsters <= 0 && !timed) return false;
            AutoHuntRandomCheck = SEnvir.Now.AddSeconds(1);
            string reason = AutoHuntRandomReason();
            if (reason == null) return false;
            if (AutoHuntRandomScroll())
            {
                AutoHuntRandomCheck = SEnvir.Now.AddSeconds(3); // the new place's monsters come into view first
                AutoHuntLastRandom = SEnvir.Now;
                AutoHuntNextTimedRandom = SEnvir.Now.AddSeconds(Math.Clamp(Character.AutoHuntRandomSeconds, AutoHuntMinRandomSeconds, AutoHuntMaxRandomSeconds)); // any jump restarts it
                AutoHuntCenter = CurrentLocation;
                AutoHuntNewTarget(null);
                AutoHuntPath = null;
                AutoHuntLastExp = SEnvir.Now;
                if (reason != "定时随机") Connection.ReceiveChat($"{reason}，用随机卷换了个地方。", MessageType.System); // timed jumps are expected: no line each time
                return true;
            }
            if (SEnvir.Now >= AutoHuntRandomNote) // at most once a minute
            {
                AutoHuntRandomNote = SEnvir.Now.AddMinutes(1);
                Connection.ReceiveChat($"{reason}，但背包里没有随机卷（或这张地图不能随机），没换地方。", MessageType.System);
            }
            return false;
        }

        /// <summary>大补帖 hunt+ 自动上毒: the poison the Taoist's equipped poison gives (shape 0 green, else red), or None without one.</summary>
        private PoisonType AutoHuntPoisonType()
        {
            UserItem poison = Equipment[(int)EquipmentSlot.Poison];
            if (poison?.Info == null || poison.Info.ItemType != ItemType.Poison || poison.Count < 1) return PoisonType.None;
            return poison.Info.Shape == 0 ? PoisonType.Green : PoisonType.Red;
        }

        /// <summary>Casts Poison Dust at the target when it lacks the poison; true when it cast.</summary>
        private bool AutoHuntPoisonStep(MonsterObject target)
        {
            if (!Character.AutoHuntPoison || Class != MirClass.Taoist || AutoHuntMeleeOnly || SEnvir.Now < AutoHuntPoisonNext || !CanCast) return false;
            PoisonType type = AutoHuntPoisonType();
            if (type == PoisonType.None) { AutoHuntSwapPoison(target, type); return false; }
            if (AutoHuntPoisonTarget != target) { AutoHuntPoisonTarget = target; AutoHuntPoisonTries = 0; AutoHuntPoisonResisted = PoisonType.None; }
            if (target.PoisonList.Any(x => x.Type == type)) { AutoHuntPoisonTries = 0; AutoHuntSwapPoison(target, type); return false; } // it took: again once it wears off
            if (AutoHuntPoisonTries >= AutoHuntPoisonMaxTries && AutoHuntPoisonBoth && AutoHuntPoisonResisted == PoisonType.None)
            {
                AutoHuntSwapPoison(target, type);
                if (AutoHuntPoisonType() == type) return false;
                AutoHuntPoisonResisted = type;
                AutoHuntPoisonTries = 0;
                return false; // the other kind at the next step
            }
            if (AutoHuntPoisonTries >= AutoHuntPoisonMaxTries) return false; // does not take on this one: no more poison or mana on it
            if (!Functions.InRange(CurrentLocation, target.CurrentLocation, Globals.MagicRange)) return false;
            if (!GetMagic(MagicType.PoisonDust, out MagicObject magic) || SEnvir.Now < magic.Magic.Cooldown || !magic.CheckCost()) return false;
            AutoHuntPoisonNext = SEnvir.Now.AddSeconds(2); // resisted or missed: not again at once
            AutoHuntPoisonTries++;
            Magic(new C.Magic { Type = MagicType.PoisonDust, Action = MirAction.Spell, Target = target.ObjectID, Location = target.CurrentLocation, Direction = Functions.DirectionFromPoint(CurrentLocation, target.CurrentLocation) });
            return true;
        }

        /// <summary>P6-14: a spell the player knows that may be used for this job, else None.</summary>
        private MagicType AutoHuntSpell(MagicType type, bool support)
        {
            if (type == MagicType.None || !Enum.IsDefined(type) || !MagicObjects.ContainsKey(type)) return MagicType.None;
            if (support ? AutoHuntNoSupport.Contains(type) : AutoHuntNonAttackSkills.Contains(type)) return MagicType.None;
            return type;
        }

        public const int AutoHuntMaxNoExpSeconds = 3600;

        /// <summary>Why auto-hunt cannot run here now; null when it can.</summary>
        public string AutoHuntBlocked()
        {
            if (!Config.AllowAutoHunt) return "这个服务器没有开放挂机。";
            if (Dead) return "角色已死亡。";
            if (CurrentMap == null) return "不在地图上。";
            if (MapBlocksAutoHunt(CurrentMap.Info)) return "这张地图不允许挂机。";
            if (InSafeZone) return "安全区里不能挂机。";
            if (Config.AutoHuntTimeLimited)
            {
                AutoHuntMonthReset(Character.Account, SEnvir.Now);
                if (Character.Account.AutoTime <= 0) return "挂机时间用完了，使用挂机时长卡可以增加。";
            }
            return null;
        }

        private DateTime AutoHuntTimeTick;

        /// <summary>P2-17 ⑩ (fork ProcessDetectionMonth): hunting time is reset on its schedule (monthly by default). An account that never
        /// had a reset recorded only gets it recorded (so time bought before is kept). True when it was reset.</summary>
        public static bool AutoHuntMonthReset(AccountInfo account, DateTime now) => AutoHuntTime.Apply(account, now); // the schedule and free time: AutoHuntTime

        /// <summary>"1 小时 5 分" style text of hunting time.</summary>
        public static string AutoHuntTimeText(long seconds) =>
            seconds >= 3600 ? $"{seconds / 3600} 小时 {seconds % 3600 / 60} 分" : seconds >= 60 ? $"{seconds / 60} 分 {seconds % 60} 秒" : $"{Math.Max(0, seconds)} 秒";

        /// <summary>P2-17 ⑩: a consumable of shape 29 adds its Durability in seconds of hunting time.</summary>
        public void AddAutoHuntTime(int seconds)
        {
            AutoHuntMonthReset(Character.Account, SEnvir.Now);
            Character.Account.AutoTime += Math.Max(0, seconds);
            Enqueue(AutoHuntPacket()); // the panel's time left
            Connection.ReceiveChatWithObservers(con => Config.AutoHuntTimeLimited
                ? $"挂机时间增加 {AutoHuntTimeText(seconds)}，现在还有 {AutoHuntTimeText(Character.Account.AutoTime)}（{AutoHuntTime.ScheduleText(AutoHuntTime.Current)}）"
                : $"挂机时间增加 {AutoHuntTimeText(seconds)}（这个服务器的挂机现在不限时）", MessageType.System);
        }

        public static bool MapBlocksAutoHunt(MapInfo map)
        {
            if (map == null || string.IsNullOrWhiteSpace(Config.AutoHuntBlockedMaps)) return false;
            foreach (string part in Config.AutoHuntBlockedMaps.Split(',', ';'))
            {
                string name = part.Trim();
                if (name.Length == 0) continue;
                if (string.Equals(name, map.FileName, StringComparison.OrdinalIgnoreCase) || string.Equals(name, map.Description, StringComparison.OrdinalIgnoreCase)
                    || (int.TryParse(name, out int index) && index == map.Index)) return true;
            }
            return false;
        }

        private void SetAutoHuntP614(C.ZZAutoHuntSet p)
        {
            Character.AutoHuntAoeSkill = AutoHuntSpell(p.AoeSkill, false);
            Character.AutoHuntAoeCount = Math.Clamp(p.AoeCount <= 0 ? 3 : p.AoeCount, 2, 10);
            Character.AutoHuntSupport1 = AutoHuntSpell(p.Support1, true);
            Character.AutoHuntSupport2 = AutoHuntSpell(p.Support2, true);
            Character.AutoHuntSupport3 = AutoHuntSpell(p.Support3, true);
            // The same points sent back unchanged keep their map (they may be another map's, and are not cut to this one's size).
            string sent = PatrolText(ParsePatrol(p.Patrol));
            if (sent == (Character.AutoHuntPatrol ?? "") && Character.AutoHuntPatrolMap != 0) return;
            // Changed points are this map's, like the hunting spot.
            string patrol = PatrolText(ParsePatrol(p.Patrol, CurrentMap?.Width ?? int.MaxValue, CurrentMap?.Height ?? int.MaxValue));
            Character.AutoHuntPatrolMap = patrol.Length > 0 ? CurrentMap?.Info?.Index ?? 0 : 0;
            Character.AutoHuntPatrol = patrol;
        }

        public void SetAutoHunt(C.ZZAutoHuntSet p)
        {
            SetAutoHuntAssist(p);
            if (p.AssistOnly) return; // changed on the assist pages while hunting: the hunt goes on
            Character.AutoHuntSkill = AutoHuntSpell(p.Skill, false);
            // A client from before P6-14 sends no patrol at all (a new one always sends a string): keep the P6-14 settings.
            if (p.Patrol != null) SetAutoHuntP614(p);
            // Likewise a client from before 大补帖 hunt+ sends no monster lists: keep those settings.
            if (p.SkipMonsters != null) SetAutoHuntPlus(p);
            AutoHuntSkipNames = new HashSet<string>(ParseMonsterNames(Character.AutoHuntSkipMonsters), StringComparer.OrdinalIgnoreCase);
            AutoHuntPreferNames = new HashSet<string>(ParseMonsterNames(Character.AutoHuntPreferMonsters), StringComparer.OrdinalIgnoreCase);
            Character.AutoHuntRange = Math.Clamp(p.Range, 0, AutoHuntMaxRange);
            Character.AutoHuntStopHp = Math.Clamp(p.StopHpPercent, 0, 90);
            int centreX = Math.Max(0, p.CenterX), centreY = Math.Max(0, p.CenterY);
            // The spot belongs to the map it was typed on (a changed spot, or one never stored with a map, is this map's).
            if (centreX != Character.AutoHuntCenterX || centreY != Character.AutoHuntCenterY || Character.AutoHuntCenterMap == 0)
                Character.AutoHuntCenterMap = (centreX > 0 || centreY > 0) ? CurrentMap?.Info?.Index ?? 0 : 0;
            Character.AutoHuntCenterX = centreX;
            Character.AutoHuntCenterY = centreY;
            Character.AutoHuntNoExpSeconds = Math.Clamp(p.NoExpSeconds, 0, AutoHuntMaxNoExpSeconds);
            Character.AutoHuntKeepDistance = p.KeepDistance;
            Character.AutoHuntPickup = p.Pickup;

            if (!p.Active)
            {
                StopAutoHunt(AutoHunting ? "挂机已停止。" : "挂机设置已保存。");
                return;
            }

            string blocked = AutoHuntBlocked();
            if (blocked != null)
            {
                StopAutoHunt(blocked);
                return;
            }

            if (AutoPath != null) CancelAutoPath();
            bool wasHunting = AutoHunting; // a start while already hunting must not restart the time charge (it counts whole seconds)
            AutoHunting = true;
            AutoHuntCenter = CurrentLocation;
            string centreNote = "";
            if (Character.AutoHuntCenterX > 0 || Character.AutoHuntCenterY > 0)
            {
                Point chosen = new(Character.AutoHuntCenterX, Character.AutoHuntCenterY);
                Cell cell = CurrentMap.GetCell(chosen);
                if (Character.AutoHuntRange <= 0) centreNote = "范围是 0（不限）时挂机地点不起作用，要用请把范围设成大于 0。";
                else if (Character.AutoHuntCenterMap != 0 && Character.AutoHuntCenterMap != CurrentMap.Info.Index) centreNote = $"挂机地点 ({chosen.X},{chosen.Y}) 是在别的地图上设的，改用你现在的位置（要在这张图用，改一下坐标再保存）。";
                else if (cell != null && CurrentMap.IsWalkable(chosen.X, chosen.Y) && cell.SafeZone == null) AutoHuntCenter = chosen;
                else centreNote = $"({chosen.X},{chosen.Y}) 在这张地图上走不到，改用你现在的位置。";
            }
            AutoHuntPatrolPoints = new List<Point>();
            if (!string.IsNullOrEmpty(Character.AutoHuntPatrol))
            {
                if (Character.AutoHuntPatrolMap != 0 && Character.AutoHuntPatrolMap != CurrentMap.Info.Index)
                    centreNote += "巡逻点是在别的地图上设的，这次不巡逻（要在这张图巡逻，重新加巡逻点）。";
                else
                {
                    AutoHuntPatrolPoints = ParsePatrol(Character.AutoHuntPatrol, CurrentMap.Width, CurrentMap.Height).Where(pt => CurrentMap.IsWalkable(pt.X, pt.Y) && CurrentMap.GetCell(pt)?.SafeZone == null).ToList();
                    if (AutoHuntPatrolPoints.Count > 0)
                    {
                        // Start at the nearest point; the hunting spot is not used while patrolling.
                        AutoHuntPatrolIndex = AutoHuntPatrolPoints.Select((pt, i) => (pt, i)).OrderBy(x => Functions.Distance(CurrentLocation, x.pt)).First().i;
                        AutoHuntCenter = AutoHuntPatrolPoints[AutoHuntPatrolIndex];
                        centreNote = $"巡逻 {AutoHuntPatrolPoints.Count} 个点" + (Character.AutoHuntRange > 0 ? $"，只打巡逻点 {Character.AutoHuntRange} 格内的怪。" : "。");
                    }
                }
            }
            if ((Character.AutoHuntPlayerRandom || Character.AutoHuntBossRandom || Character.AutoHuntFewMonsters > 0) && (AutoHuntPatrolling || Character.AutoHuntRange > 0))
                centreNote += "限定了范围或巡逻时，遇人/Boss/怪少随机不起作用。";
            AutoHuntHadHpPotion = Inventory.Any(IsHpPotion) || AutoHuntCompanionBag().Any(IsHpPotion);
            AutoHuntHadMpPotion = Inventory.Any(IsMpPotion) || AutoHuntCompanionBag().Any(IsMpPotion);
            AutoHuntLastRandom = DateTime.MinValue;
            AutoHuntPoisonTarget = null; AutoHuntPoisonTries = 0;
            AutoHuntRandomCheck = AutoHuntRandomNote = AutoHuntTownCheck = AutoHuntPoisonNext = SEnvir.Now;
            AutoHuntNextTimedRandom = SEnvir.Now.AddSeconds(Math.Clamp(Character.AutoHuntRandomSeconds, AutoHuntMinRandomSeconds, AutoHuntMaxRandomSeconds));
            AutoHuntNextRepair = SEnvir.Now; // a first repair at once, then every N minutes
            AutoHuntPatrolProgress = SEnvir.Now;
            AutoHuntPatrolBest = int.MaxValue;
            AutoHuntSupportNext.Clear();
            AutoHuntSupportFails.Clear();
            AutoHuntSupportCast.Clear();
            AutoHuntMap = CurrentMap;
            AutoHuntPath = null;
            AutoHuntItem = null;
            AutoHuntItemsTried.Clear();
            AutoHuntSkipped.Clear();
            AutoHuntSpellProof.Clear();
            AutoHuntPushReset();
            AutoHuntNewTarget(null);
            AutoHuntCentreProgress = SEnvir.Now;
            AutoHuntCentreBest = int.MaxValue;
            AutoHuntNextStep = SEnvir.Now;
            if (!wasHunting) AutoHuntTimeTick = SEnvir.Now;
            AutoHuntLastExp = SEnvir.Now;
            string left = Config.AutoHuntTimeLimited ? $"剩余挂机时间 {AutoHuntTimeText(Character.Account.AutoTime)}。" : "";
            Enqueue(AutoHuntPacket(centreNote + (AutoHuntPatrolling ? "开始挂机。" : Character.AutoHuntRange > 0 ? $"开始挂机：在 ({AutoHuntCenter.X},{AutoHuntCenter.Y}) 周围 {Character.AutoHuntRange} 格内。" : "开始挂机。") + left));
        }

        /// <summary>Stops auto-hunt (when running) and tells the client why.</summary>
        public void StopAutoHunt(string message)
        {
            bool was = AutoHunting;
            AutoHunting = false;
            AutoHuntTarget = null;
            AutoHuntPath = null;
            AutoHuntMap = null;
            AutoHuntItem = null;
            if (was || message != null) Enqueue(AutoHuntPacket(message));
        }

        private bool InAutoHuntArea(Point p) => Character.AutoHuntRange <= 0
            || (AutoHuntPatrolling ? AutoHuntPatrolPoints.Any(pt => Functions.InRange(pt, p, Character.AutoHuntRange)) : Functions.InRange(AutoHuntCenter, p, Character.AutoHuntRange));

        private bool AutoHuntTargetValid(MonsterObject mob) =>
            mob != null && mob.Node != null && !mob.Dead && mob.CurrentMap == CurrentMap && mob.PetOwner == null && CanAttackTarget(mob)
            && InAutoHuntArea(mob.CurrentLocation) && Functions.InRange(CurrentLocation, mob.CurrentLocation, AutoHuntReach)
            && mob.CurrentCell?.SafeZone == null && !(AutoHuntSkipped.TryGetValue(mob.ObjectID, out DateTime until) && SEnvir.Now < until)
            && !(mob.MonsterInfo != null && AutoHuntSkipNames.Contains(mob.MonsterInfo.MonsterName ?? ""));

        /// <summary>The nearest monster to hunt, one on the 优先 list before any other; never <paramref name="except"/>.</summary>
        private MonsterObject FindAutoHuntTarget(MonsterObject except = null)
        {
            if (AutoHuntSkipped.Count > 0 && SEnvir.Now >= AutoHuntSkippedClean) // at most once a second
            {
                AutoHuntSkippedClean = SEnvir.Now.AddSeconds(1);
                foreach (uint id in AutoHuntSkipped.Where(x => x.Value <= SEnvir.Now).Select(x => x.Key).ToList()) AutoHuntSkipped.Remove(id);
            }
            MonsterObject best = null;
            int bestDistance = int.MaxValue;
            bool bestPreferred = false;
            foreach (MapObject ob in VisibleObjects)
            {
                if (ob is not MonsterObject mob || mob == except || !AutoHuntTargetValid(mob)) continue;
                bool preferred = AutoHuntPreferNames.Count > 0 && AutoHuntPreferNames.Contains(mob.MonsterInfo?.MonsterName ?? "");
                if (bestPreferred && !preferred) continue;
                int distance = Functions.Distance(CurrentLocation, mob.CurrentLocation);
                if (distance < bestDistance || (preferred && !bestPreferred)) { best = mob; bestDistance = distance; bestPreferred = preferred; }
            }
            return best;
        }

        /// <summary>A cell the hunter may step on: walkable, free, not a safe zone, not a map exit, inside the area.</summary>
        private bool AutoHuntCanStep(Point p)
        {
            Cell cell = CurrentMap.GetCell(p);
            // P6-10: outside the area (a chosen centre far away) any step is fine, so the hunter can walk there.
            return cell != null && !cell.IsBlocking(this, true) && cell.SafeZone == null && (cell.Movements == null || cell.Movements.Count == 0)
                   && (AutoHuntPatrolWalk || InAutoHuntArea(p) || !InAutoHuntArea(CurrentLocation));
        }

        /// <summary>P6-10: the nearest item on the ground the hunter wants and may pick up, inside the area and the search range.</summary>
        private ItemObject FindAutoHuntItem()
        {
            if (SEnvir.Now >= AutoHuntItemsTriedClear) { AutoHuntItemsTried.Clear(); AutoHuntItemsTriedClear = SEnvir.Now.AddMinutes(1); }
            ItemObject best = null;
            int bestDistance = int.MaxValue;
            foreach (MapObject ob in VisibleObjects)
            {
                if (ob is not ItemObject item || !AutoHuntItemValid(item) || AutoHuntItemsTried.Contains(item.ObjectID)) continue;
                int distance = Functions.Distance(CurrentLocation, item.CurrentLocation);
                if (distance < bestDistance) { best = item; bestDistance = distance; }
            }
            return best;
        }

        private bool AutoHuntItemValid(ItemObject item) =>
            item != null && item.Node != null && item.CurrentMap == CurrentMap && item.Item != null && InAutoHuntArea(item.CurrentLocation)
            && Functions.InRange(CurrentLocation, item.CurrentLocation, AutoHuntReach)
            && item.CurrentCell?.SafeZone == null && WantsPickup(item.Item) && item.CanPickUpItem(this);

        /// <summary>P6-10: walks to the wanted item and picks it up; true while busy with it.</summary>
        private bool AutoHuntPickupStep()
        {
            if (!AutoHuntItemValid(AutoHuntItem) || AutoHuntItemsTried.Contains(AutoHuntItem.ObjectID)) AutoHuntItem = FindAutoHuntItem();
            ItemObject item = AutoHuntItem;
            if (item == null) return false;

            if (item.CurrentLocation == CurrentLocation || Functions.InRange(CurrentLocation, item.CurrentLocation, Stats[Stat.PickUpRadius]))
            {
                PickUp(item.ObjectID);
                if (item.Node != null) AutoHuntItemsTried.Add(item.ObjectID); // bag full or too heavy: leave it
                AutoHuntItem = null;
                return true;
            }
            // Between steps: wait, the item is still wanted. Held in place (bound, contained): hunt instead, a caster can still cast.
            if (!CanMove) return SEnvir.Now < MoveTime;
            if (AutoHuntStepTowards(item.CurrentLocation)) return true;
            AutoHuntItemsTried.Add(item.ObjectID);
            AutoHuntItem = null;
            return false;
        }

        /// <summary>P6-10: no experience for a while: a random scroll when the hunter may go anywhere on the map, else another
        /// part of the area. False when nothing was done.</summary>
        private bool AutoHuntMoveOn()
        {
            AutoHuntLastExp = SEnvir.Now;
            // The monster that gave nothing (out of reach, too strong, no experience) is left alone for two minutes.
            if (AutoHuntTarget != null) AutoHuntSkipped[AutoHuntTarget.ObjectID] = SEnvir.Now.AddMinutes(2);
            foreach (uint id in AutoHuntSkipped.Where(x => x.Value <= SEnvir.Now).Select(x => x.Key).ToList()) AutoHuntSkipped.Remove(id);
            AutoHuntTarget = null;
            AutoHuntTargetHp = -1;
            AutoHuntPath = null;
            if (AutoHuntPatrolling) // the next patrol point is "somewhere else"
            {
                AutoHuntPatrolIndex = (AutoHuntPatrolIndex + 1) % AutoHuntPatrolPoints.Count;
                AutoHuntCenter = AutoHuntPatrolPoints[AutoHuntPatrolIndex];
                AutoHuntPatrolProgress = SEnvir.Now;
                AutoHuntPatrolBest = int.MaxValue;
                Connection.ReceiveChat($"{Character.AutoHuntNoExpSeconds} 秒没有经验，去下一个巡逻点 ({AutoHuntCenter.X},{AutoHuntCenter.Y})。", MessageType.System);
                return true;
            }
            if (Character.AutoHuntRange <= 0 && AutoHuntRandomScroll())
            {
                AutoHuntCenter = CurrentLocation;
                Connection.ReceiveChat($"{Character.AutoHuntNoExpSeconds} 秒没有经验，用随机卷换了个地方。", MessageType.System);
                return true;
            }
            AutoHuntWanderNow(); // a path to somewhere else right away, before a monster in view takes over again
            Connection.ReceiveChat($"{Character.AutoHuntNoExpSeconds} 秒没有经验，换个地方找怪。", MessageType.System);
            return AutoHuntPath != null;
        }

        /// <summary>Uses random scrolls from the bag until the hunter lands outside a safe zone (at most three); true when it moved.</summary>
        private bool AutoHuntRandomScroll()
        {
            if (!CurrentMap.Info.AllowRT) return false;
            bool moved = false;
            for (int tries = 0; tries < 3; tries++)
            {
                int slot = Array.FindIndex(Inventory, s => s?.Info != null && s.Info.ItemType == ItemType.Consumable && s.Info.Shape == 3 && CanUseItem(s));
                if (slot < 0) break;
                Point before = CurrentLocation;
                ItemUse(new CellLinkInfo { GridType = GridType.Inventory, Slot = slot, Count = 1 });
                if (CurrentLocation == before) break;
                moved = true;
                if (!InSafeZone) break;
            }
            return moved;
        }

        /// <summary>A path to a random point (inside the area, or near the player).</summary>
        private void AutoHuntWanderNow()
        {
            AutoHuntNextWander = SEnvir.Now.AddSeconds(8);
            AutoHuntPath = null;
            Point origin = Character.AutoHuntRange > 0 ? AutoHuntCenter : CurrentLocation;
            int reach = Character.AutoHuntRange > 0 ? Character.AutoHuntRange : 15;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                Point p = new(origin.X + SEnvir.Random.Next(-reach, reach + 1), origin.Y + SEnvir.Random.Next(-reach, reach + 1));
                if (p == CurrentLocation || !CurrentMap.IsWalkable(p.X, p.Y) || !AutoHuntCanStep(p)) continue;
                if (AutoPathService.Instance.TryBuildCurrentPath(this, p, false, out List<Point> path) && path.Count >= 2)
                {
                    if (path[0] != CurrentLocation) path.Insert(0, CurrentLocation);
                    AutoHuntPath = path;
                    AutoHuntWanderGoal = path[^1]; // where the path really ends
                    return;
                }
            }
        }

        /// <summary>Runs two cells away from the monster (one when there is no room), still within casting range: the way that
        /// ends farthest from every monster near (user 2026-12-29: after one step the monster followed and hit again).</summary>
        private bool AutoHuntStepAway(Point monster)
        {
            MirDirection away = Functions.DirectionFromPoint(monster, CurrentLocation);
            List<Point> near = VisibleObjects.OfType<MonsterObject>().Where(m => !m.Dead && Functions.InRange(CurrentLocation, m.CurrentLocation, 5) && CanAttackTarget(m)).Select(m => m.CurrentLocation).ToList();
            MirDirection? best = null;
            int bestSteps = 0, bestGap = 1; // at least one free cell between: a gap of 2
            foreach (int turn in new[] { 0, 1, -1, 2, -2 })
            {
                MirDirection dir = Functions.ShiftDirection(away, turn);
                for (int steps = 1; steps <= 2; steps++)
                {
                    Point next = Functions.Move(CurrentLocation, dir, steps);
                    if (!AutoHuntCanStep(next) || !InAutoHuntArea(next)) break;
                    if (!Functions.InRange(next, monster, Globals.MagicRange)) break;
                    int gap = near.Append(monster).Min(m => Functions.Distance(next, m));
                    if (gap <= bestGap) continue;
                    best = dir; bestSteps = steps; bestGap = gap;
                }
            }
            if (best == null) return false;
            AutoHuntGo(best.Value, bestSteps == 2, runUp: false);
            return true;
        }

        /// <summary>One step towards the point, or a push at the monsters in the way when there is no way round them.</summary>
        private bool AutoHuntStepTowards(Point destination) => AutoHuntWalkTowards(destination) || AutoHuntPush(destination);

        /// <summary>One step towards the point: straight or 45° either side, else along a path.</summary>
        private bool AutoHuntWalkTowards(Point destination)
        {
            // A path already worked out to this place is followed to the end (going straight again at every cell made
            // the hunter step in and out of a dead end for ever).
            // A monster that moved a cell or two keeps the path (re-planning at every step of a moving monster oscillated too).
            if (AutoHuntPath != null && AutoHuntPath.Count >= 2 && AutoHuntPath[0] == CurrentLocation && Functions.Distance(AutoHuntPath[^1], destination) <= 2)
            {
                Point along = AutoHuntPath[1];
                if (Functions.Distance(CurrentLocation, along) == 1 && AutoHuntCanStep(along))
                {
                    AutoHuntFollowPath();
                    return true;
                }
                AutoHuntPath = null;
            }

            MirDirection direct = Functions.DirectionFromPoint(CurrentLocation, destination);
            foreach (MirDirection dir in new[] { direct, Functions.ShiftDirection(direct, 1), Functions.ShiftDirection(direct, -1) })
            {
                Point next = Functions.Move(CurrentLocation, dir);
                if (Functions.Distance(next, destination) >= Functions.Distance(CurrentLocation, destination) && dir != direct) continue;
                if (!AutoHuntCanStep(next)) continue;
                // Run while the second cell gets nearer too (never past the place).
                Point further = Functions.Move(CurrentLocation, dir, 2);
                AutoHuntGo(dir, Functions.Distance(further, destination) < Functions.Distance(next, destination) && AutoHuntCanStep(further));
                return true;
            }

            if (AutoHuntPath == null || AutoHuntPath.Count < 2 || AutoHuntPath[0] != CurrentLocation || AutoHuntPath[^1] != destination)
            {
                AutoHuntPath = AutoPathService.Instance.TryBuildCurrentPath(this, destination, true, out List<Point> path) ? path : null;
                if (AutoHuntPath != null && AutoHuntPath.Count > 0 && AutoHuntPath[0] != CurrentLocation) AutoHuntPath.Insert(0, CurrentLocation);
            }
            if (AutoHuntPath == null || AutoHuntPath.Count < 2) return false;

            Point step = AutoHuntPath[1];
            if (Functions.Distance(CurrentLocation, step) != 1 || !AutoHuntCanStep(step))
            {
                // Someone stands on the first cell: one fresh path around them before giving up.
                AutoHuntPath = AutoPathService.Instance.TryBuildCurrentPath(this, destination, true, out List<Point> again) ? again : null;
                if (AutoHuntPath != null && AutoHuntPath.Count > 0 && AutoHuntPath[0] != CurrentLocation) AutoHuntPath.Insert(0, CurrentLocation);
                if (AutoHuntPath == null || AutoHuntPath.Count < 2) { AutoHuntPath = null; return false; }
                step = AutoHuntPath[1];
                if (Functions.Distance(CurrentLocation, step) != 1 || !AutoHuntCanStep(step)) { AutoHuntPath = null; return false; }
            }
            AutoHuntFollowPath();
            return true;
        }

        /// <summary>When the hunter's last step ends: a step right after it may be a run.</summary>
        private DateTime AutoHuntRunUp;

        /// <summary>Walks one cell, or runs two when the second is free: like a player, only after a first step, not overloaded
        /// (and not cloaked: running ends that). Returns the cells moved.</summary>
        private int AutoHuntGo(MirDirection direction, bool secondFree, bool runUp = true)
        {
            bool run = secondFree && (!runUp || SEnvir.Now <= AutoHuntRunUp) && BagWeight <= Stats[Stat.BagWeight] && WearWeight <= Stats[Stat.WearWeight]
                       && Buffs.All(b => b.Type != BuffType.Cloak);
            Move(direction, run ? 2 : 1);
            AutoHuntRunUp = (MoveTime > ActionTime ? MoveTime : ActionTime).AddMilliseconds(400);
            return run ? 2 : 1;
        }

        /// <summary>The next cell of the path (known to be free), or the next two when they lie in one line.</summary>
        private void AutoHuntFollowPath()
        {
            MirDirection direction = Functions.DirectionFromPoint(CurrentLocation, AutoHuntPath[1]);
            bool line = AutoHuntPath.Count > 2 && Functions.Move(CurrentLocation, direction, 2) == AutoHuntPath[2] && AutoHuntCanStep(AutoHuntPath[2]);
            AutoHuntPath.RemoveRange(0, AutoHuntGo(direction, line));
        }

        /// <summary>P6-14: monsters auto-hunt may attack within 2 cells of the point.</summary>
        private int AutoHuntMonstersAround(Point at)
        {
            int count = 0;
            foreach (MapObject ob in VisibleObjects)
                if (ob is MonsterObject mob && Functions.InRange(at, mob.CurrentLocation, 2) && AutoHuntTargetValid(mob))
                    count++;
            return count;
        }

        /// <summary>P6-14: a self buff that is not on: buffs that replace or block each other count as on.</summary>
        private bool AutoHuntBuffMissing(MagicType type, BuffType buff)
        {
            if (Buffs.Any(b => b.Type == buff)) return false;
            // Might and Defiance take each other off: either one is enough, or the two would be swapped for ever.
            if ((buff == BuffType.Might || buff == BuffType.Defiance) && Buffs.Any(b => b.Type == BuffType.Might || b.Type == BuffType.Defiance)) return false;
            // Magic Shield does nothing under the superior shield.
            if (buff == BuffType.MagicShield && Buffs.Any(b => b.Type == BuffType.SuperiorMagicShield)) return false;
            return true;
        }

        /// <summary>大补帖 hunt+: the wait after a support cast with the player's seconds: exactly them for a spell on a timer, else at least them.</summary>
        public static TimeSpan AutoHuntSupportGap(TimeSpan normal, int seconds, bool timed) =>
            seconds <= 0 ? normal : timed ? TimeSpan.FromSeconds(seconds) : TimeSpan.FromSeconds(Math.Max(normal.TotalSeconds, seconds));

        /// <summary>P6-14: casts one support spell that is due on oneself; true when it cast.</summary>
        private bool AutoHuntSupportStep()
        {
            if (SEnvir.Now < AutoHuntSupportCheck || !CanCast) return false;
            AutoHuntSupportCheck = SEnvir.Now.AddMilliseconds(500);
            MagicType[] types = { Character.AutoHuntSupport1, Character.AutoHuntSupport2, Character.AutoHuntSupport3 };
            int[] gaps = { Character.AutoHuntSupport1Seconds, Character.AutoHuntSupport2Seconds, Character.AutoHuntSupport3Seconds };
            for (int index = 0; index < types.Length; index++)
            {
                MagicType type = types[index];
                if (type == MagicType.None) continue;

                bool due, checks = true;
                TimeSpan again;
                if (AssistSpells.SelfBuffs.TryGetValue(type, out BuffType buff)) { due = AutoHuntBuffMissing(type, buff); again = TimeSpan.FromSeconds(3); }
                // A heal over time already running: another one does nothing but costs mana.
                else if (AssistSpells.Heals.Contains(type)) { due = Stats[Stat.Health] > 0 && CurrentHP * 10L < Stats[Stat.Health] * 7L && Buffs.All(b => b.Type != BuffType.Heal); again = TimeSpan.FromSeconds(1); checks = false; }
                else if (AssistSpells.Summons.Contains(type)) { due = Pets.All(p => p == null || p.Dead || p.Node == null); again = TimeSpan.FromSeconds(10); }
                else { due = true; again = TimeSpan.FromSeconds(30); checks = false; }
                // 大补帖 hunt+: the player's seconds between casts: the gap for spells cast on a timer, the shortest gap for the rest.
                if (gaps[index] > 0) again = AutoHuntSupportGap(again, gaps[index], due && !checks && !AssistSpells.Heals.Contains(type));

                // Did the last cast work? Looked at once, 1.5 s after it: the buff on or a pet out is a success (the count
                // starts again), still missing a failure (no amulets, no poison, refused). A buff that runs out later, or a
                // pet killed later, is not a failure.
                if (checks && AutoHuntSupportCast.TryGetValue(type, out DateTime cast) && SEnvir.Now >= cast.AddMilliseconds(1500))
                {
                    AutoHuntSupportCast.Remove(type);
                    // Looked at too late (held, walking back): the buff may have run out or the pet died since: no verdict.
                    if (!due) AutoHuntSupportFails.Remove(type);
                    else if (SEnvir.Now <= cast.AddSeconds(3)) AutoHuntSupportFails[type] = AutoHuntSupportFails.GetValueOrDefault(type) + 1;
                }
                if (!due) continue;
                if (AutoHuntSupportNext.TryGetValue(type, out DateTime next) && SEnvir.Now < next) continue;
                if (!GetMagic(type, out MagicObject magic) || SEnvir.Now < magic.Magic.Cooldown || !magic.CheckCost()) continue;

                // Failing again and again: wait longer each time, up to 2 minutes, so a spell that cannot work does not use
                // up the mana and the time for fighting.
                int fails = AutoHuntSupportFails.GetValueOrDefault(type);
                if (fails > 0) again = TimeSpan.FromSeconds(Math.Max(again.TotalSeconds, Math.Min(120, again.TotalSeconds * (1 << Math.Min(6, fails))))); // never below the player's gap
                AutoHuntSupportNext[type] = SEnvir.Now + again;
                if (checks) AutoHuntSupportCast[type] = SEnvir.Now;
                Magic(new C.Magic { Type = type, Action = MirAction.Spell, Target = ObjectID, Location = CurrentLocation, Direction = Direction });
                return true;
            }
            return false;
        }

        /// <summary>P6-14: one step along the patrol: to the current point, the next one once there (or after 20 s without getting closer).</summary>
        private void AutoHuntPatrolStep()
        {
            Point goal = AutoHuntPatrolPoints[AutoHuntPatrolIndex % AutoHuntPatrolPoints.Count];
            int distance = Functions.Distance(CurrentLocation, goal);
            if (distance <= 2 || SEnvir.Now - AutoHuntPatrolProgress > TimeSpan.FromSeconds(20))
            {
                AutoHuntPatrolIndex = (AutoHuntPatrolIndex + 1) % AutoHuntPatrolPoints.Count;
                AutoHuntCenter = AutoHuntPatrolPoints[AutoHuntPatrolIndex];
                AutoHuntPatrolProgress = SEnvir.Now;
                AutoHuntPatrolBest = int.MaxValue;
                AutoHuntPath = null;
                return;
            }
            if (distance < AutoHuntPatrolBest) { AutoHuntPatrolBest = distance; AutoHuntPatrolProgress = SEnvir.Now; }
            AutoHuntLastExp = SEnvir.Now; // walking to the next point is not "no experience"
            AutoHuntPatrolWalk = true;
            try { AutoHuntStepTowards(goal); }
            finally { AutoHuntPatrolWalk = false; }
        }

        private void ProcessAutoHunt()
        {
            if (!AutoHunting) return;

            if (!Config.AllowAutoHunt) { StopAutoHunt("服务器关闭了挂机。"); return; }
            if (Dead) { StopAutoHunt("角色死亡，挂机已停止。"); return; }
            if (CurrentMap != AutoHuntMap) { StopAutoHunt("换了地图，挂机已停止。"); return; }
            if (MapBlocksAutoHunt(CurrentMap.Info)) { StopAutoHunt("这张地图不允许挂机。"); return; }
            if (Config.AutoHuntTimeLimited) // P2-17 ⑩: whole seconds used up
            {
                long used = (long)(SEnvir.Now - AutoHuntTimeTick).TotalSeconds;
                if (used > 0)
                {
                    AutoHuntTimeTick = AutoHuntTimeTick.AddSeconds(used);
                    if (AutoHuntMonthReset(Character.Account, SEnvir.Now))
                    {
                        if (Character.Account.AutoTime <= 0) { StopAutoHunt($"挂机时间重置了（{AutoHuntTime.ScheduleText(AutoHuntTime.Current)}），没有剩余时间，挂机已停止。"); return; }
                        Connection.ReceiveChat($"挂机时间重置了，现在有 {AutoHuntTimeText(Character.Account.AutoTime)}，继续挂机。", MessageType.System);
                        Enqueue(AutoHuntPacket());
                    }
                    Character.Account.AutoTime = Math.Max(0, Character.Account.AutoTime - used);
                }
                if (Character.Account.AutoTime <= 0) { StopAutoHunt("挂机时间用完了，挂机已停止。"); return; }
            }
            else AutoHuntTimeTick = SEnvir.Now;
            if (Character.AutoHuntStopHp > 0 && Stats[Stat.Health] > 0 && CurrentHP * 100L < (long)Stats[Stat.Health] * Character.AutoHuntStopHp)
            {
                StopAutoHunt($"生命低于 {Character.AutoHuntStopHp}%，挂机已停止。");
                return;
            }

            if (SEnvir.Now < AutoHuntNextStep || PacketWaiting || SEnvir.Now < ActionTime || AutoPath != null) return;
            AutoHuntNextStep = SEnvir.Now.AddMilliseconds(100);

            // A random scroll can land in a safe zone, where the hunter may not step: try another, else stop.
            if (InSafeZone && !(Character.AutoHuntRange <= 0 && AutoHuntRandomScroll() && !InSafeZone)) { StopAutoHunt("到了安全区，挂机已停止。"); return; }
            AutoHuntRepairStep(); // 大补帖 hunt+ 定时特修 (never stops the hunt)

            // Taking the target below the lowest health it has had counts as progress: a monster that takes long to kill is not
            // "no experience", but one that heals as fast as it is hurt is.
            if (AutoHuntTarget != null && AutoHuntTargetValid(AutoHuntTarget))
            {
                if (AutoHuntTargetHp >= 0 && AutoHuntTarget.CurrentHP < AutoHuntTargetHp)
                {
                    AutoHuntLastExp = SEnvir.Now;
                    if (AutoHuntTargetHurt != DateTime.MinValue) AutoHuntTargetHurt = SEnvir.Now;
                }
                if (AutoHuntTargetHp < 0 || AutoHuntTarget.CurrentHP < AutoHuntTargetHp) AutoHuntTargetHp = AutoHuntTarget.CurrentHP;
            }

            // Walking to a far hunting spot is not "no experience" (the walk resets the clock below).
            if (InAutoHuntArea(CurrentLocation) && Character.AutoHuntNoExpSeconds > 0 && SEnvir.Now - AutoHuntLastExp >= TimeSpan.FromSeconds(Character.AutoHuntNoExpSeconds) && AutoHuntMoveOn()) return;
            // 大补帖 hunt+: back to town when out of potions or the bag is full; a random scroll on a player, a boss or few monsters.
            if (AutoHuntTownStep() || AutoHuntRandomStep()) return;

            if (Buffs.Any(b => b.Type == BuffType.Dash)) return; // still dashing
            // Monsters all around: push out, then walk off a little.
            if (AutoHuntEscapeStep() || AutoHuntSurroundedStep()) return;

            // P6-10: a chosen centre far away: walk there first; 30 seconds without getting anywhere stops the hunt.
            // (A patrol walks between its points instead, below.)
            if (!AutoHuntPatrolling && !InAutoHuntArea(CurrentLocation))
            {
                AutoHuntLastExp = SEnvir.Now;
                if (!CanMove) { AutoHuntCentreProgress = AutoHuntCentreProgress.AddMilliseconds(100); return; } // held: the clock waits
                AutoHuntStepTowards(AutoHuntCenter);
                int distance = Functions.Distance(CurrentLocation, AutoHuntCenter);
                if (distance < AutoHuntCentreBest) { AutoHuntCentreBest = distance; AutoHuntCentreProgress = SEnvir.Now; } // a new closest point
                if (SEnvir.Now - AutoHuntCentreProgress > TimeSpan.FromSeconds(30)) StopAutoHunt($"30 秒走不近挂机地点 ({AutoHuntCenter.X},{AutoHuntCenter.Y})，挂机已停止。");
                return;
            }
            AutoHuntCentreProgress = SEnvir.Now;
            AutoHuntCentreBest = int.MaxValue;

            // The path is kept: AutoHuntStepTowards works one out again only when it leads somewhere else.
            if (!AutoHuntTargetValid(AutoHuntTarget)) AutoHuntNewTarget(FindAutoHuntTarget());
            // 大补帖 hunt+ 更换目标: a target not killed in the player's seconds is swapped for another one in reach (kept when none).
            else if (Character.AutoHuntSwitchSeconds > 0 && SEnvir.Now - AutoHuntTargetSince >= TimeSpan.FromSeconds(Character.AutoHuntSwitchSeconds))
            {
                MonsterObject other = FindAutoHuntTarget(AutoHuntTarget);
                bool keepPreferred = other != null && AutoHuntPreferNames.Contains(AutoHuntTarget.MonsterInfo?.MonsterName ?? "")
                                     && !AutoHuntPreferNames.Contains(other.MonsterInfo?.MonsterName ?? "");
                if (other != null && !keepPreferred)
                {
                    // Left alone for a while, so the hunter does not go back and forth between two monsters.
                    AutoHuntSkipped[AutoHuntTarget.ObjectID] = SEnvir.Now.AddSeconds(Math.Max(30, Character.AutoHuntSwitchSeconds * 2));
                    AutoHuntNewTarget(other);
                }
                else AutoHuntTargetSince = SEnvir.Now;
            }

            // Attacking a target for a while without taking its health down: spells are given up on it first (hit by hand
            // from then on, and every monster of its kind in this hunt), then the target itself for two minutes.
            if (AutoHuntTarget != null && AutoHuntTargetHurt != DateTime.MinValue && SEnvir.Now - AutoHuntTargetHurt >= TimeSpan.FromSeconds(AutoHuntNoDamageSeconds))
            {
                if (!AutoHuntMeleeOnly && AutoHuntTargetCast)
                {
                    AutoHuntMeleeOnly = true;
                    AutoHuntSpellProof.Add(AutoHuntTarget.MonsterInfo.Index);
                    AutoHuntTargetHurt = DateTime.MinValue;
                }
                else
                {
                    AutoHuntSkipped[AutoHuntTarget.ObjectID] = SEnvir.Now.AddMinutes(2);
                    AutoHuntNewTarget(FindAutoHuntTarget());
                }
            }

            MonsterObject target = AutoHuntTarget;
            // Fighting or picking up is not "stuck on the way to the patrol point": its 20 seconds start again afterwards.
            if (target != null || AutoHuntItem != null) { AutoHuntPatrolProgress = SEnvir.Now; AutoHuntPatrolBest = int.MaxValue; }
            // P6-14: support spells (buffs, heal, summons) before anything else.
            if (AutoHuntSupportStep()) return;
            // P6-10: items first while no monster is next to the player.
            if (Character.AutoHuntPickup && (target == null || !Functions.InRange(CurrentLocation, target.CurrentLocation, 1)) && AutoHuntPickupStep()) return;

            if (target != null)
            {
                // A target spells do nothing to is hit by hand: no spell, no stepping back from it.
                MagicType skill = AutoHuntMeleeOnly ? MagicType.None : Character.AutoHuntSkill;
                MagicType group = AutoHuntMeleeOnly ? MagicType.None : Character.AutoHuntAoeSkill;
                bool adjacent = Functions.InRange(CurrentLocation, target.CurrentLocation, 1);
                // Back off once per cast, so a monster as fast as the player cannot keep it running without casting; while the
                // spell is not ready yet anyway, as often as a monster comes next to it.
                // Wizards and Taoists always do it; the other classes when "keep distance" is on.
                MagicType rangedSpell = skill != MagicType.None ? skill : group; // the group spell is a ranged spell too
                bool caster = Class == MirClass.Wizard || Class == MirClass.Taoist;
                bool groupReady = group != MagicType.None && CanCast && Functions.InRange(CurrentLocation, target.CurrentLocation, Globals.MagicRange)
                    && GetMagic(group, out MagicObject aoe) && SEnvir.Now >= aoe.Magic.Cooldown && aoe.CheckCost()
                    && AutoHuntMonstersAround(target.CurrentLocation) >= Math.Max(2, Character.AutoHuntAoeCount);
                if ((Character.AutoHuntKeepDistance || caster) && rangedSpell != MagicType.None && CanMove && adjacent
                    && GetMagic(rangedSpell, out MagicObject ranged) && ranged.CheckCost()
                    && (!AutoHuntSteppedBack || (skill != MagicType.None && !groupReady && (SEnvir.Now < MagicTime || SEnvir.Now < ranged.Magic.Cooldown))) && AutoHuntStepAway(target.CurrentLocation)) { AutoHuntSteppedBack = true; return; }
                // 大补帖 hunt+ 自动上毒: a Taoist poisons the target first when it lacks the poison.
                if (AutoHuntPoisonStep(target)) return;
                AutoHuntReadySwords(target);
                // P6-14: the group spell when enough monsters stand around the target.
                if (groupReady)
                {
                    Magic(new C.Magic { Type = group, Action = MirAction.Spell, Target = target.ObjectID, Location = target.CurrentLocation, Direction = Functions.DirectionFromPoint(CurrentLocation, target.CurrentLocation) });
                    AutoHuntSteppedBack = false;
                    AutoHuntAttacking(true);
                    return;
                }
                if (skill != MagicType.None && CanCast && GetMagic(skill, out MagicObject magic) && SEnvir.Now >= magic.Magic.Cooldown && magic.CheckCost()
                    && Functions.InRange(CurrentLocation, target.CurrentLocation, Globals.MagicRange))
                {
                    Magic(new C.Magic { Type = skill, Action = MirAction.Spell, Target = target.ObjectID, Location = target.CurrentLocation, Direction = Functions.DirectionFromPoint(CurrentLocation, target.CurrentLocation) });
                    AutoHuntSteppedBack = false;
                    AutoHuntAttacking(true);
                    return;
                }

                // A caster with the mana for its spell waits for the next cast when the target is in range, a Wizard or Taoist
                // even next to it (hitting by hand between casts did next to nothing); without the mana, or silenced, it hits.
                if (skill != MagicType.None && (!adjacent || caster) && (Poison & PoisonType.Silenced) != PoisonType.Silenced
                    && Functions.InRange(CurrentLocation, target.CurrentLocation, Globals.MagicRange)
                    && GetMagic(skill, out MagicObject waiting) && waiting.CheckCost()) return;

                if (adjacent)
                {
                    if (CanAttack)
                    {
                        MirDirection at = Functions.DirectionFromPoint(CurrentLocation, target.CurrentLocation);
                        AutoHuntStrike(at, AutoHuntBlow(at));
                        AutoHuntAttacking(false);
                    }
                    return;
                }
                if (AutoHuntStabStep(target)) return;

                if (CanMove && !AutoHuntStepTowards(target.CurrentLocation))
                {
                    AutoHuntSkipped[target.ObjectID] = SEnvir.Now.AddSeconds(30); // cannot reach it: another one, not this again
                    AutoHuntTarget = null;
                    AutoHuntTargetHp = -1;
                }
                return;
            }

            AutoHuntReadySwords();
            // Nothing in reach: patrol, or walk to a random point (inside the area, or near the player).
            if (!CanMove) return;
            if (AutoHuntPatrolling) { AutoHuntPatrolStep(); return; }
            // A path left over from a monster or an item leads somewhere else: wander anew.
            if (AutoHuntPath == null || AutoHuntPath.Count < 2 || AutoHuntPath[^1] != AutoHuntWanderGoal || SEnvir.Now >= AutoHuntNextWander) AutoHuntWanderNow();
            if (AutoHuntPath == null || AutoHuntPath.Count < 2) return;
            Point next = AutoHuntPath[1];
            if (Functions.Distance(CurrentLocation, next) != 1 || !AutoHuntCanStep(next)) { AutoHuntPath = null; return; }
            AutoHuntFollowPath();
        }
    }
}
