using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Models.AutoPath;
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

        public const int AutoHuntMaxRange = 50;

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
        };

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

        /// <summary>P2-17 ⑩ (fork ProcessDetectionMonth): hunting time is cleared when a new month starts. An account that never
        /// had the month recorded only gets it recorded (so time bought before is kept). True when it was cleared.</summary>
        public static bool AutoHuntMonthReset(AccountInfo account, DateTime now)
        {
            if (account.FlashTime == DateTime.MinValue || account.FlashTime == DateTime.MaxValue) { account.FlashTime = now; return false; }
            if (account.FlashTime.Year == now.Year && account.FlashTime.Month == now.Month) return false;
            account.AutoTime = 0;
            account.FlashTime = now;
            return true;
        }

        /// <summary>"1 小时 5 分" style text of hunting time.</summary>
        public static string AutoHuntTimeText(long seconds) =>
            seconds >= 3600 ? $"{seconds / 3600} 小时 {seconds % 3600 / 60} 分" : seconds >= 60 ? $"{seconds / 60} 分 {seconds % 60} 秒" : $"{Math.Max(0, seconds)} 秒";

        /// <summary>P2-17 ⑩: a consumable of shape 29 adds its Durability in seconds of hunting time.</summary>
        public void AddAutoHuntTime(int seconds)
        {
            AutoHuntMonthReset(Character.Account, SEnvir.Now);
            Character.Account.AutoTime += Math.Max(0, seconds);
            Connection.ReceiveChatWithObservers(con => Config.AutoHuntTimeLimited
                ? $"挂机时间增加 {AutoHuntTimeText(seconds)}，现在还有 {AutoHuntTimeText(Character.Account.AutoTime)}（每月 1 日清零）"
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

        public void SetAutoHunt(C.ZZAutoHuntSet p)
        {
            MagicType skill = p.Skill;
            if (skill != MagicType.None && (!Enum.IsDefined(skill) || AutoHuntNonAttackSkills.Contains(skill) || !MagicObjects.ContainsKey(skill)))
                skill = MagicType.None;
            Character.AutoHuntSkill = skill;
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
            AutoHuntMap = CurrentMap;
            AutoHuntTarget = null;
            AutoHuntPath = null;
            AutoHuntItem = null;
            AutoHuntItemsTried.Clear();
            AutoHuntSkipped.Clear();
            AutoHuntTargetHp = -1;
            AutoHuntSteppedBack = false;
            AutoHuntCentreProgress = SEnvir.Now;
            AutoHuntCentreBest = int.MaxValue;
            AutoHuntNextStep = SEnvir.Now;
            AutoHuntTimeTick = SEnvir.Now;
            AutoHuntLastExp = SEnvir.Now;
            string left = Config.AutoHuntTimeLimited ? $"剩余挂机时间 {AutoHuntTimeText(Character.Account.AutoTime)}。" : "";
            Enqueue(AutoHuntPacket(centreNote + (Character.AutoHuntRange > 0 ? $"开始挂机：在 ({AutoHuntCenter.X},{AutoHuntCenter.Y}) 周围 {Character.AutoHuntRange} 格内。" : "开始挂机。") + left));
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

        private bool InAutoHuntArea(Point p) => Character.AutoHuntRange <= 0 || Functions.InRange(AutoHuntCenter, p, Character.AutoHuntRange);

        private bool AutoHuntTargetValid(MonsterObject mob) =>
            mob != null && mob.Node != null && !mob.Dead && mob.CurrentMap == CurrentMap && mob.PetOwner == null && CanAttackTarget(mob)
            && InAutoHuntArea(mob.CurrentLocation) && Functions.InRange(CurrentLocation, mob.CurrentLocation, Math.Max(Config.AutoHuntSearchRange, 1))
            && mob.CurrentCell?.SafeZone == null && !(AutoHuntSkipped.TryGetValue(mob.ObjectID, out DateTime until) && SEnvir.Now < until);

        private MonsterObject FindAutoHuntTarget()
        {
            if (AutoHuntSkipped.Count > 0 && SEnvir.Now >= AutoHuntSkippedClean) // at most once a second
            {
                AutoHuntSkippedClean = SEnvir.Now.AddSeconds(1);
                foreach (uint id in AutoHuntSkipped.Where(x => x.Value <= SEnvir.Now).Select(x => x.Key).ToList()) AutoHuntSkipped.Remove(id);
            }
            MonsterObject best = null;
            int bestDistance = int.MaxValue;
            foreach (MapObject ob in VisibleObjects)
            {
                if (ob is not MonsterObject mob || !AutoHuntTargetValid(mob)) continue;
                int distance = Functions.Distance(CurrentLocation, mob.CurrentLocation);
                if (distance < bestDistance) { best = mob; bestDistance = distance; }
            }
            return best;
        }

        /// <summary>A cell the hunter may step on: walkable, free, not a safe zone, not a map exit, inside the area.</summary>
        private bool AutoHuntCanStep(Point p)
        {
            Cell cell = CurrentMap.GetCell(p);
            // P6-10: outside the area (a chosen centre far away) any step is fine, so the hunter can walk there.
            return cell != null && !cell.IsBlocking(this, true) && cell.SafeZone == null && (cell.Movements == null || cell.Movements.Count == 0)
                   && (InAutoHuntArea(p) || !InAutoHuntArea(CurrentLocation));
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
            && Functions.InRange(CurrentLocation, item.CurrentLocation, Math.Max(Config.AutoHuntSearchRange, 1))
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

        /// <summary>P6-10: a step away from the monster that keeps it within casting range; false when there is none.</summary>
        private bool AutoHuntStepAway(Point monster)
        {
            MirDirection away = Functions.DirectionFromPoint(monster, CurrentLocation);
            foreach (MirDirection dir in new[] { away, Functions.ShiftDirection(away, 1), Functions.ShiftDirection(away, -1), Functions.ShiftDirection(away, 2), Functions.ShiftDirection(away, -2) })
            {
                Point next = Functions.Move(CurrentLocation, dir);
                if (Functions.Distance(next, monster) <= 1 || !Functions.InRange(next, monster, Globals.MagicRange) || !AutoHuntCanStep(next) || !InAutoHuntArea(next)) continue;
                Move(dir, 1);
                return true;
            }
            return false;
        }

        /// <summary>One step towards the point: straight or 45° either side, else along a path.</summary>
        private bool AutoHuntStepTowards(Point destination)
        {
            // A path already worked out to this place is followed to the end (going straight again at every cell made
            // the hunter step in and out of a dead end for ever).
            // A monster that moved a cell or two keeps the path (re-planning at every step of a moving monster oscillated too).
            if (AutoHuntPath != null && AutoHuntPath.Count >= 2 && AutoHuntPath[0] == CurrentLocation && Functions.Distance(AutoHuntPath[^1], destination) <= 2)
            {
                Point along = AutoHuntPath[1];
                if (Functions.Distance(CurrentLocation, along) == 1 && AutoHuntCanStep(along))
                {
                    AutoHuntPath.RemoveAt(0);
                    Move(Functions.DirectionFromPoint(CurrentLocation, along), 1);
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
                Move(dir, 1);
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
            AutoHuntPath.RemoveAt(0);
            Move(Functions.DirectionFromPoint(CurrentLocation, step), 1);
            return true;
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
                    if (AutoHuntMonthReset(Character.Account, SEnvir.Now)) { StopAutoHunt("新的月份开始，挂机时间已清零。"); return; }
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

            // Taking the target below the lowest health it has had counts as progress: a monster that takes long to kill is not
            // "no experience", but one that heals as fast as it is hurt is.
            if (AutoHuntTarget != null && AutoHuntTargetValid(AutoHuntTarget))
            {
                if (AutoHuntTargetHp >= 0 && AutoHuntTarget.CurrentHP < AutoHuntTargetHp) AutoHuntLastExp = SEnvir.Now;
                if (AutoHuntTargetHp < 0 || AutoHuntTarget.CurrentHP < AutoHuntTargetHp) AutoHuntTargetHp = AutoHuntTarget.CurrentHP;
            }

            // Walking to a far hunting spot is not "no experience" (the walk resets the clock below).
            if (InAutoHuntArea(CurrentLocation) && Character.AutoHuntNoExpSeconds > 0 && SEnvir.Now - AutoHuntLastExp >= TimeSpan.FromSeconds(Character.AutoHuntNoExpSeconds) && AutoHuntMoveOn()) return;

            // P6-10: a chosen centre far away: walk there first; 30 seconds without getting anywhere stops the hunt.
            if (!InAutoHuntArea(CurrentLocation))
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
            if (!AutoHuntTargetValid(AutoHuntTarget)) { AutoHuntTarget = FindAutoHuntTarget(); AutoHuntTargetHp = AutoHuntTarget?.CurrentHP ?? -1; AutoHuntSteppedBack = false; }

            MonsterObject target = AutoHuntTarget;
            // P6-10: items first while no monster is next to the player.
            if (Character.AutoHuntPickup && (target == null || !Functions.InRange(CurrentLocation, target.CurrentLocation, 1)) && AutoHuntPickupStep()) return;

            if (target != null)
            {
                MagicType skill = Character.AutoHuntSkill;
                // One step back per cast, so a monster as fast as the player cannot keep it backing off without casting.
                if (Character.AutoHuntKeepDistance && !AutoHuntSteppedBack && skill != MagicType.None && CanMove && Functions.InRange(CurrentLocation, target.CurrentLocation, 1)
                    && GetMagic(skill, out MagicObject ranged) && ranged.CheckCost() && AutoHuntStepAway(target.CurrentLocation)) { AutoHuntSteppedBack = true; return; }
                if (skill != MagicType.None && CanCast && GetMagic(skill, out MagicObject magic) && SEnvir.Now >= magic.Magic.Cooldown && magic.CheckCost()
                    && Functions.InRange(CurrentLocation, target.CurrentLocation, Globals.MagicRange))
                {
                    Magic(new C.Magic { Type = skill, Action = MirAction.Spell, Target = target.ObjectID, Location = target.CurrentLocation, Direction = Functions.DirectionFromPoint(CurrentLocation, target.CurrentLocation) });
                    AutoHuntSteppedBack = false;
                    return;
                }

                if (Functions.InRange(CurrentLocation, target.CurrentLocation, 1))
                {
                    if (CanAttack) Attack(Functions.DirectionFromPoint(CurrentLocation, target.CurrentLocation), MagicType.None);
                    return;
                }

                // A caster waits for mana or the cooldown when the target is in range; otherwise it walks up and hits.
                if (skill != MagicType.None && Functions.InRange(CurrentLocation, target.CurrentLocation, Globals.MagicRange) && MagicObjects.ContainsKey(skill)
                    && GetMagic(skill, out MagicObject waiting) && waiting.CheckCost()) return;

                if (CanMove && !AutoHuntStepTowards(target.CurrentLocation))
                {
                    AutoHuntSkipped[target.ObjectID] = SEnvir.Now.AddSeconds(30); // cannot reach it: another one, not this again
                    AutoHuntTarget = null;
                    AutoHuntTargetHp = -1;
                }
                return;
            }

            // Nothing in reach: walk to a random point (inside the area, or near the player).
            if (!CanMove) return;
            // A path left over from a monster or an item leads somewhere else: wander anew.
            if (AutoHuntPath == null || AutoHuntPath.Count < 2 || AutoHuntPath[^1] != AutoHuntWanderGoal || SEnvir.Now >= AutoHuntNextWander) AutoHuntWanderNow();
            if (AutoHuntPath == null || AutoHuntPath.Count < 2) return;
            Point next = AutoHuntPath[1];
            if (Functions.Distance(CurrentLocation, next) != 1 || !AutoHuntCanStep(next)) { AutoHuntPath = null; return; }
            AutoHuntPath.RemoveAt(0);
            Move(Functions.DirectionFromPoint(CurrentLocation, next), 1);
        }
    }
}
