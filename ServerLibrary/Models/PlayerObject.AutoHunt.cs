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

        public S.ZZAutoHunt AutoHuntPacket(string message = null) => new()
        {
            Allowed = Config.AllowAutoHunt,
            Active = AutoHunting,
            Skill = Character.AutoHuntSkill,
            Range = Character.AutoHuntRange,
            StopHpPercent = Character.AutoHuntStopHp,
            Center = AutoHuntCenter,
            Message = message ?? "",
        };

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
            AutoHuntMap = CurrentMap;
            AutoHuntTarget = null;
            AutoHuntPath = null;
            AutoHuntNextStep = SEnvir.Now;
            AutoHuntTimeTick = SEnvir.Now;
            string left = Config.AutoHuntTimeLimited ? $"剩余挂机时间 {AutoHuntTimeText(Character.Account.AutoTime)}。" : "";
            Enqueue(AutoHuntPacket((Character.AutoHuntRange > 0 ? $"开始挂机：在 ({AutoHuntCenter.X},{AutoHuntCenter.Y}) 周围 {Character.AutoHuntRange} 格内。" : "开始挂机。") + left));
        }

        /// <summary>Stops auto-hunt (when running) and tells the client why.</summary>
        public void StopAutoHunt(string message)
        {
            bool was = AutoHunting;
            AutoHunting = false;
            AutoHuntTarget = null;
            AutoHuntPath = null;
            AutoHuntMap = null;
            if (was || message != null) Enqueue(AutoHuntPacket(message));
        }

        private bool InAutoHuntArea(Point p) => Character.AutoHuntRange <= 0 || Functions.InRange(AutoHuntCenter, p, Character.AutoHuntRange);

        private bool AutoHuntTargetValid(MonsterObject mob) =>
            mob != null && mob.Node != null && !mob.Dead && mob.CurrentMap == CurrentMap && mob.PetOwner == null && CanAttackTarget(mob)
            && InAutoHuntArea(mob.CurrentLocation) && Functions.InRange(CurrentLocation, mob.CurrentLocation, Math.Max(Config.AutoHuntSearchRange, 1))
            && mob.CurrentCell?.SafeZone == null;

        private MonsterObject FindAutoHuntTarget()
        {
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
            return cell != null && !cell.IsBlocking(this, true) && cell.SafeZone == null && (cell.Movements == null || cell.Movements.Count == 0) && InAutoHuntArea(p);
        }

        /// <summary>One step towards the point: straight or 45° either side, else along a path.</summary>
        private bool AutoHuntStepTowards(Point destination)
        {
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
            if (Functions.Distance(CurrentLocation, step) != 1 || !AutoHuntCanStep(step)) { AutoHuntPath = null; return false; }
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

            if (!AutoHuntTargetValid(AutoHuntTarget)) { AutoHuntTarget = FindAutoHuntTarget(); AutoHuntPath = null; }

            MonsterObject target = AutoHuntTarget;
            if (target != null)
            {
                MagicType skill = Character.AutoHuntSkill;
                if (skill != MagicType.None && CanCast && GetMagic(skill, out MagicObject magic) && SEnvir.Now >= magic.Magic.Cooldown && magic.CheckCost()
                    && Functions.InRange(CurrentLocation, target.CurrentLocation, Globals.MagicRange))
                {
                    Magic(new C.Magic { Type = skill, Action = MirAction.Spell, Target = target.ObjectID, Location = target.CurrentLocation, Direction = Functions.DirectionFromPoint(CurrentLocation, target.CurrentLocation) });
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
                    AutoHuntTarget = null; // cannot reach it: pick another next time
                return;
            }

            // Nothing in reach: walk to a random point (inside the area, or near the player).
            if (!CanMove) return;
            if (AutoHuntPath == null || AutoHuntPath.Count < 2 || SEnvir.Now >= AutoHuntNextWander)
            {
                AutoHuntNextWander = SEnvir.Now.AddSeconds(8);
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
                        break;
                    }
                }
            }
            if (AutoHuntPath == null || AutoHuntPath.Count < 2) return;
            Point next = AutoHuntPath[1];
            if (Functions.Distance(CurrentLocation, next) != 1 || !AutoHuntCanStep(next)) { AutoHuntPath = null; return; }
            AutoHuntPath.RemoveAt(0);
            Move(Functions.DirectionFromPoint(CurrentLocation, next), 1);
        }
    }
}
