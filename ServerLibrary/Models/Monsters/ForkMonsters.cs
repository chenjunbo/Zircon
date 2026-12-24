using Library;
using Server.DBModels;
using Server.Envir;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using S = Library.Network.ServerPackets;

// P2-11: the monsters the Chinese fork (zircon-legend, 2023 server) added, rewritten from its decompiled code.
// AI numbers in MonsterObject.GetMonster: FireBird 153, GardenSoldier 160, GardenDefender 161, RedBlossom 162,
// BlueBlossom 163, Qitiandasheng 164.
namespace Server.Models.Monsters
{
    /// <summary>Melee within 2 cells (a 3-wide sweep 2 deep), otherwise a magic bolt up to <see cref="AttackRange"/> cells.</summary>
    public class GardenSoldier : MonsterObject
    {
        public int AttackRange = 7;

        protected override bool InAttackRange()
        {
            return Target.CurrentMap == CurrentMap && Target.CurrentLocation != CurrentLocation && Functions.InRange(CurrentLocation, Target.CurrentLocation, AttackRange);
        }

        /// <summary>The target is in a straight line (also diagonal) at most 2 cells away.</summary>
        protected bool InMeleeAttackRange()
        {
            if (!InAttackRange()) return false;
            int x = Math.Abs(Target.CurrentLocation.X - CurrentLocation.X);
            int y = Math.Abs(Target.CurrentLocation.Y - CurrentLocation.Y);
            return x <= 2 && y <= 2 && (x == 0 || x == y || y == 0);
        }

        public override void ProcessTarget()
        {
            if (Target == null) return;

            if (CurrentLocation == Target.CurrentLocation)
                StepAside();
            else if (!InMeleeAttackRange())
                MoveTo(Target.CurrentLocation);

            if (!InAttackRange() || !CanAttack) return;
            Attack();
        }

        protected void StepAside()
        {
            MirDirection direction = (MirDirection)SEnvir.Random.Next(8);
            int rotation = SEnvir.Random.Next(2) == 0 ? 1 : -1;
            for (int d = 0; d < 8; d++)
            {
                if (Walk(direction)) break;
                direction = Functions.ShiftDirection(direction, rotation);
            }
        }

        protected override void Attack()
        {
            Direction = Functions.DirectionFromPoint(CurrentLocation, Target.CurrentLocation);
            UpdateAttackTime();

            if (!InMeleeAttackRange())
            {
                Broadcast(new S.ObjectRangeAttack { ObjectID = ObjectID, Direction = Direction, Location = CurrentLocation, Targets = new List<uint> { Target.ObjectID } });
                ActionList.Add(new DelayedAction(SEnvir.Now.AddMilliseconds(400), ActionType.DelayAttack, Target, GetMC(), AttackElement));
                return;
            }

            Broadcast(new S.ObjectAttack { ObjectID = ObjectID, Direction = Direction, Location = CurrentLocation });
            for (int distance = 1; distance <= 2; distance++)
                for (int side = -1; side <= 1; side++)
                    foreach (MapObject ob in GetTargets(CurrentMap, Functions.Move(CurrentLocation, Functions.ShiftDirection(Direction, side), distance), 0))
                        ActionList.Add(new DelayedAction(SEnvir.Now.AddMilliseconds(400), ActionType.DelayAttack, ob, GetDC(), AttackElement));
        }
    }

    /// <summary>A normal melee monster; at half health or less it mostly shields itself and its allies next to it
    /// (6 s Resilience: AC +half its max AC, physical resistance +1) instead of attacking.</summary>
    public class GardenDefender : MonsterObject
    {
        protected override void Attack()
        {
            if (CurrentHP <= Stats[Stat.Health] / 2 && SEnvir.Random.Next(4) > 0)
                Defend();
            else
                base.Attack();
        }

        private void Defend()
        {
            Direction = Functions.DirectionFromPoint(CurrentLocation, Target.CurrentLocation);
            UpdateAttackTime();
            Broadcast(new S.ObjectRangeAttack { ObjectID = ObjectID, Direction = Direction, Location = CurrentLocation });

            foreach (MapObject ob in GetAllObjects(CurrentLocation, 1))
            {
                if (!CanHelpTarget(ob)) continue;
                Stats buff = new Stats
                {
                    [Stat.MinAC] = ob.Stats[Stat.MaxAC] / 2,
                    [Stat.MaxAC] = ob.Stats[Stat.MaxAC] / 2,
                    [Stat.PhysicalResistance] = 1,
                };
                ob.BuffAdd(BuffType.Resilience, TimeSpan.FromSeconds(6), buff, true, false, TimeSpan.Zero);
            }
        }
    }

    /// <summary>Spits along a line 5 cells long; when the target is not in a straight line it (1 in 8) spits in all 8 directions.</summary>
    public class RedBlossom : SpittingSpider
    {
        protected override bool InAttackRange()
        {
            return Target.CurrentMap == CurrentMap && Target.CurrentLocation != CurrentLocation && Functions.InRange(CurrentLocation, Target.CurrentLocation, 5);
        }

        private bool InLine()
        {
            int x = Math.Abs(Target.CurrentLocation.X - CurrentLocation.X);
            int y = Math.Abs(Target.CurrentLocation.Y - CurrentLocation.Y);
            return x == 0 || x == y || y == 0;
        }

        public override void ProcessTarget()
        {
            if (Target == null) return;

            if (!InAttackRange())
            {
                if (CurrentLocation == Target.CurrentLocation)
                {
                    MirDirection direction = (MirDirection)SEnvir.Random.Next(8);
                    int rotation = SEnvir.Random.Next(2) == 0 ? 1 : -1;
                    for (int d = 0; d < 8; d++)
                    {
                        if (Walk(direction)) break;
                        direction = Functions.ShiftDirection(direction, rotation);
                    }
                }
                else
                    MoveTo(Target.CurrentLocation);
                return;
            }

            if (!CanAttack) return;
            if (!InLine() && SEnvir.Random.Next(8) > 0)
                MoveTo(Target.CurrentLocation);
            else
                Attack();
        }

        protected override void Attack()
        {
            Direction = Functions.DirectionFromPoint(CurrentLocation, Target.CurrentLocation);
            UpdateAttackTime();

            if (InLine())
            {
                Broadcast(new S.ObjectAttack { ObjectID = ObjectID, Direction = Direction, Location = CurrentLocation });
                LineAttack(5, Direction); // the fork's line: one DC, the first enemy in each cell
                return;
            }

            Broadcast(new S.ObjectRangeAttack { ObjectID = ObjectID, Direction = Direction, Location = CurrentLocation });
            // (The fork passed each direction but its LineAttack always used the facing; every direction is hit here.)
            foreach (MirDirection direction in Enum.GetValues<MirDirection>())
                LineAttack(5, direction);
        }

        /// <summary>The first enemy in each of <paramref name="distance"/> cells along <paramref name="direction"/>.</summary>
        protected void LineAttack(int distance, MirDirection direction)
        {
            int power = GetDC();
            for (int i = 1; i <= distance; i++)
            {
                Cell cell = CurrentMap.GetCell(Functions.Move(CurrentLocation, direction, i));
                if (cell?.Objects == null) continue;

                foreach (MapObject ob in cell.Objects)
                {
                    if (!CanAttackTarget(ob)) continue;
                    ActionList.Add(new DelayedAction(SEnvir.Now.AddMilliseconds(400), ActionType.DelayAttack, ob, power, AttackElement));
                    break;
                }
            }
        }
    }

    /// <summary>A healer: it "attacks" hurt allies within 8 cells that have no heal yet, giving them a heal over time
    /// with its own Healing / HealingCap stats.</summary>
    public class BlueBlossom : MonsterObject
    {
        protected override bool InAttackRange()
        {
            return Target.CurrentMap == CurrentMap && Target.CurrentLocation != CurrentLocation && Functions.InRange(CurrentLocation, Target.CurrentLocation, 8);
        }

        public override bool ShouldAttackTarget(MapObject ob) => CanAttackTarget(ob);
        public override bool CanAttackTarget(MapObject ob) => CanHelpTarget(ob);

        public override bool CanHelpTarget(MapObject ob)
        {
            return base.CanHelpTarget(ob) && ob.CurrentHP < ob.Stats[Stat.Health] && ob.Buffs.All(x => x.Type != BuffType.Heal);
        }

        public override void ProcessSearch() => ProperSearch();

        public override void ProcessAction(DelayedAction action)
        {
            if (action.Type == ActionType.DelayAttack)
            {
                Heal((MapObject)action.Data[0]);
                return;
            }
            base.ProcessAction(action);
        }

        public void Heal(MapObject ob)
        {
            if (ob?.Node == null || ob.Dead) return;

            Stats buff = new Stats
            {
                [Stat.Healing] = Stats[Stat.Healing],
                [Stat.HealingCap] = Stats[Stat.HealingCap],
            };
            // The heal ends when its pool (Healing) is used up, as the fork's (which had no time limit).
            ob.BuffAdd(BuffType.Heal, TimeSpan.MaxValue, buff, false, false, TimeSpan.FromSeconds(1));
        }

        protected override void Attack()
        {
            Direction = Functions.DirectionFromPoint(CurrentLocation, Target.CurrentLocation);
            Broadcast(new S.ObjectRangeAttack { ObjectID = ObjectID, Direction = Direction, Location = CurrentLocation, Targets = new List<uint> { Target.ObjectID } });
            UpdateAttackTime();
            ActionList.Add(new DelayedAction(SEnvir.Now.AddMilliseconds(400 + Functions.Distance(CurrentLocation, Target.CurrentLocation) * 48), ActionType.DelayAttack, Target));
        }
    }

    /// <summary>Range 10. Up close it claws 2 cells ahead (3x3); from afar (or 1 in 6) either an IgyuCyclone storm over
    /// the view or, half the time, scorched earth (IgyuScorchedEarth, 10 cells, magic damage) in all 8 directions one
    /// after another.</summary>
    public class FireBird : MonsterObject
    {
        public int AttackRange = 10;

        protected override bool InAttackRange()
        {
            return Target.CurrentMap == CurrentMap && Target.CurrentLocation != CurrentLocation && Functions.InRange(CurrentLocation, Target.CurrentLocation, AttackRange);
        }

        public override void ProcessTarget()
        {
            if (Target == null) return;

            if (InAttackRange() && CanAttack)
                Attack();
            else if (CurrentLocation == Target.CurrentLocation)
            {
                MirDirection direction = (MirDirection)SEnvir.Random.Next(8);
                int rotation = SEnvir.Random.Next(2) == 0 ? 1 : -1;
                for (int d = 0; d < 8; d++)
                {
                    if (Walk(direction)) break;
                    direction = Functions.ShiftDirection(direction, rotation);
                }
            }
            else if (!Functions.InRange(CurrentLocation, Target.CurrentLocation, 2))
                MoveTo(Target.CurrentLocation);
        }

        public override void ProcessAction(DelayedAction action)
        {
            if (action.Type == ActionType.RangeAttack)
            {
                ScorchedEarth((MirDirection)action.Data[0]);
                return;
            }
            base.ProcessAction(action);
        }

        protected override void Attack()
        {
            Direction = Functions.DirectionFromPoint(CurrentLocation, Target.CurrentLocation);
            UpdateAttackTime();

            if (SEnvir.Random.Next(6) == 0 || !Functions.InRange(Target.CurrentLocation, CurrentLocation, 2))
            {
                if (SEnvir.Random.Next(2) == 0)
                    MassCyclone(MagicType.IgyuCyclone, 45);
                else
                    foreach (MirDirection direction in Enum.GetValues<MirDirection>())
                        ActionList.Add(new DelayedAction(SEnvir.Now.AddMilliseconds(500 + 500 * (int)direction), ActionType.RangeAttack, direction));
                return;
            }

            Broadcast(new S.ObjectAttack { ObjectID = ObjectID, Direction = Direction, Location = CurrentLocation });
            foreach (MapObject ob in GetTargets(CurrentMap, Functions.Move(CurrentLocation, Direction, 2), 1))
                ActionList.Add(new DelayedAction(SEnvir.Now.AddMilliseconds(400), ActionType.DelayAttack, ob, GetDC(), AttackElement));
        }

        /// <summary>A line of fire <c>10</c> cells along <paramref name="direction"/>, 3 cells wide (the cells beside each
        /// step), magic damage to every enemy on it.</summary>
        private void ScorchedEarth(MirDirection direction)
        {
            if (Dead) return;
            UpdateAttackTime();

            var targetIDs = new List<uint>();
            var locations = new List<Point>();
            Broadcast(new S.ObjectMagic { ObjectID = ObjectID, Direction = direction, CurrentLocation = CurrentLocation, Cast = true, Type = MagicType.IgyuScorchedEarth, Targets = targetIDs, Locations = locations });

            bool straight = direction == MirDirection.Up || direction == MirDirection.Right || direction == MirDirection.Down || direction == MirDirection.Left;
            int side = straight ? 2 : 1;
            for (int i = 1; i <= 10; i++)
            {
                Point location = Functions.Move(CurrentLocation, direction, i);
                // As in the fork: a wall or the edge in the middle stops that step's side cells too, and the far side is
                // only burnt when the near side is open.
                foreach (Point point in new[] { location, Functions.Move(location, Functions.ShiftDirection(direction, -side)), Functions.Move(location, Functions.ShiftDirection(direction, side)) })
                {
                    Cell cell = CurrentMap.GetCell(point);
                    if (cell == null) break;
                    locations.Add(cell.Location);
                    if (cell.Objects == null) continue;
                    foreach (MapObject ob in cell.Objects)
                        if (CanAttackTarget(ob))
                            ActionList.Add(new DelayedAction(SEnvir.Now.AddMilliseconds(500 + i * 75), ActionType.DelayAttack, ob, GetMC(), Element.Fire));
                }
            }
        }
    }

    /// <summary>Qitiandasheng (齐天大圣): every <see cref="CastDelay"/> it calls Qierbian ground strikes on enemies in view
    /// (all of them below half health, otherwise each 1 in 2); otherwise it spits 3 cells in a line or hits next to it.</summary>
    public class Qitiandasheng : SpittingSpider
    {
        public DateTime CastTime;
        public TimeSpan CastDelay = TimeSpan.FromSeconds(15);

        protected override bool InAttackRange()
        {
            if (Target.CurrentMap != CurrentMap || Target.CurrentLocation == CurrentLocation) return false;
            int x = Math.Abs(Target.CurrentLocation.X - CurrentLocation.X);
            int y = Math.Abs(Target.CurrentLocation.Y - CurrentLocation.Y);
            return x <= 3 && y <= 3 && (x == 0 || x == y || y == 0);
        }

        public override void ProcessTarget()
        {
            if (Target == null) return;

            if (CanAttack && SEnvir.Now > CastTime)
            {
                List<MapObject> targets = GetTargets(CurrentMap, CurrentLocation, ViewRange);
                if (targets.Count > 0)
                {
                    foreach (MapObject ob in targets)
                        if (CurrentHP <= Stats[Stat.Health] / 2 || SEnvir.Random.Next(2) == 0)
                            QierBian(ob.CurrentLocation);

                    UpdateAttackTime();
                    Broadcast(new S.ObjectMagic { ObjectID = ObjectID, Direction = Direction, CurrentLocation = CurrentLocation, Cast = true, Type = MagicType.None, Targets = new List<uint> { Target.ObjectID } });
                    CastTime = SEnvir.Now + CastDelay;
                }
            }

            if (!InAttackRange())
            {
                if (CurrentLocation == Target.CurrentLocation)
                {
                    MirDirection direction = (MirDirection)SEnvir.Random.Next(8);
                    int rotation = SEnvir.Random.Next(2) == 0 ? 1 : -1;
                    for (int d = 0; d < 8; d++)
                    {
                        if (Walk(direction)) break;
                        direction = Functions.ShiftDirection(direction, rotation);
                    }
                }
                else
                    MoveTo(Target.CurrentLocation);
                return;
            }

            if (CanAttack) Attack();
        }

        protected override void Attack()
        {
            Direction = Functions.DirectionFromPoint(CurrentLocation, Target.CurrentLocation);
            if (SEnvir.Random.Next(3) == 0 || !Functions.InRange(Target.CurrentLocation, CurrentLocation, 2))
            {
                Broadcast(new S.ObjectRangeAttack { ObjectID = ObjectID, Direction = Direction, Location = CurrentLocation, Targets = new List<uint>() });
                ForkLine(3);
            }
            else
            {
                Broadcast(new S.ObjectAttack { ObjectID = ObjectID, Direction = Direction, Location = CurrentLocation });
                MapObject ob = GetTargets(CurrentMap, Functions.Move(CurrentLocation, Direction), 1).FirstOrDefault();
                if (ob != null)
                    ActionList.Add(new DelayedAction(SEnvir.Now.AddMilliseconds(400), ActionType.DelayAttack, ob, GetDC(), AttackElement));
            }
            UpdateAttackTime();
        }

        /// <summary>The fork's SpittingSpider line: one DC for the line, the first enemy in each of <paramref name="distance"/>
        /// cells along the facing (upstream's rolls a DC per hit and only hits the target on its own cell).</summary>
        private void ForkLine(int distance)
        {
            int power = GetDC();
            for (int i = 1; i <= distance; i++)
            {
                Cell cell = CurrentMap.GetCell(Functions.Move(CurrentLocation, Direction, i));
                if (cell?.Objects == null) continue;
                foreach (MapObject ob in cell.Objects)
                {
                    if (!CanAttackTarget(ob)) continue;
                    ActionList.Add(new DelayedAction(SEnvir.Now.AddMilliseconds(400), ActionType.DelayAttack, ob, power, AttackElement));
                    break;
                }
            }
        }
    }
}
