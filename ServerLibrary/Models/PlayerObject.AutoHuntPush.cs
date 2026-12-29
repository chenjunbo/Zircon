using Library;
using Server.Envir;
using Server.Models.Magics;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using C = Library.Network.ClientPackets;

namespace Server.Models
{
    /// <summary>
    /// Auto-hunt: getting out when monsters block the way. A Warrior dashes (ShoulderDash) the way with the fewest monsters
    /// that leads to a place it can walk on from; a Wizard pushes them all back (Repulsion), a Taoist kicks one away
    /// (CombatKick), and both then walk off a little. After <see cref="AutoHuntPushTries"/> tries that did not help it
    /// leaves it until the next time it is blocked.
    /// </summary>
    public partial class PlayerObject
    {
        public const int AutoHuntPushTries = 3, AutoHuntPushPauseSeconds = 30, AutoHuntEscapeSteps = 2;

        private int AutoHuntPushCount, AutoHuntEscapeLeft;
        private bool AutoHuntPushSurrounded;
        private Point AutoHuntPushPlace;
        private DateTime AutoHuntPushNext, AutoHuntEscapeUntil;

        private void AutoHuntPushReset()
        {
            AutoHuntPushCount = 0;
            AutoHuntEscapeLeft = 0;
            AutoHuntPushSurrounded = false;
            AutoHuntPushPlace = Point.Empty;
            AutoHuntPushNext = DateTime.MinValue;
        }

        /// <summary>A new time of being blocked: the tries count from the start, and a pause after the last ones is over.</summary>
        private void AutoHuntPushAgain()
        {
            if (AutoHuntPushCount >= AutoHuntPushTries) AutoHuntPushNext = SEnvir.Now;
            AutoHuntPushCount = 0;
        }

        /// <summary>Ground the hunter may be on: no wall, no safe zone, no map exit.</summary>
        private bool AutoHuntGround(Point p)
        {
            Cell cell = CurrentMap.GetCell(p);
            return cell != null && cell.SafeZone == null && (cell.Movements == null || cell.Movements.Count == 0);
        }

        private bool AutoHuntOccupied(Point p) => CurrentMap.GetCell(p)?.IsBlocking(this, false) ?? true;

        private IEnumerable<MapObject> AutoHuntBlockers(Point p) => CurrentMap.GetCell(p)?.Objects?.Where(ob => ob.Blocking) ?? Enumerable.Empty<MapObject>();

        /// <summary>What the push skills can move: a lower-level monster that may be pushed.</summary>
        private bool AutoHuntPushable(MapObject ob) => ob is MonsterObject mob && CanAttackTarget(mob) && mob.Level < Level && mob.MonsterInfo.CanPush
            && mob.Buffs.All(b => b.Type != BuffType.Endurance && b.Type != BuffType.DragonRepulse && b.Type != BuffType.ElementalHurricane);

        /// <summary>No cell around to step on, and a monster on at least one of them.</summary>
        public bool AutoHuntSurrounded()
        {
            bool monster = false;
            for (MirDirection d = MirDirection.Up; d <= MirDirection.UpLeft; d++)
            {
                Point p = Functions.Move(CurrentLocation, d);
                if (AutoHuntGround(p) && !AutoHuntOccupied(p)) return false;
                monster |= AutoHuntBlockers(p).Any(ob => ob is MonsterObject);
            }
            return monster;
        }

        /// <summary>Can the hunter walk on from <paramref name="at"/> (not back to where it stands, nor onto <paramref name="taken"/>)?</summary>
        private bool AutoHuntLeadsOn(Point at, ICollection<Point> taken, ICollection<Point> freed)
        {
            for (MirDirection d = MirDirection.Up; d <= MirDirection.UpLeft; d++)
            {
                Point p = Functions.Move(at, d);
                if (p == CurrentLocation || taken.Contains(p) || !AutoHuntGround(p)) continue;
                // Another cell next to the hunter is no way out by itself, unless it was free all along.
                if (freed.Contains(p) || !AutoHuntOccupied(p)) return true;
            }
            return false;
        }

        /// <summary>Works a dash out without doing it: the monsters pushed when it gets the hunter out, else -1.</summary>
        public int AutoHuntDashMonsters(MirDirection direction, int distance, bool pushesTwo)
        {
            // The dash may go its whole length when the monsters move: nowhere on the line a safe zone, an exit or, from
            // inside it, the end of the hunting area.
            bool keepIn = !AutoHuntPatrolWalk && InAutoHuntArea(CurrentLocation);
            for (int i = 1; i <= distance; i++)
            {
                Point p = Functions.Move(CurrentLocation, direction, i);
                if (CurrentMap.GetCell(p) == null) break;
                if (!AutoHuntGround(p) || (keepIn && !InAutoHuntArea(p))) return -1;
            }

            HashSet<Point> taken = new(), freed = new();
            bool Occupied(Point p) => taken.Contains(p) || (!freed.Contains(p) && AutoHuntOccupied(p));
            bool Pushable(Point p) => taken.Contains(p) || AutoHuntBlockers(p).All(AutoHuntPushable);
            bool Open(Point p) => CurrentMap.GetCell(p) is Cell cell && cell.Movements == null && !Occupied(p);
            void Push(Point from, Point to) { taken.Remove(from); freed.Add(from); freed.Remove(to); taken.Add(to); }

            int monsters = 0;
            Point at = CurrentLocation;
            for (int i = 0; i < distance; i++)
            {
                Point next = Functions.Move(at, direction), second = Functions.Move(at, direction, 2), third = Functions.Move(at, direction, 3);
                if (CurrentMap.GetCell(next) == null) break;
                if (Occupied(next))
                {
                    if (!Pushable(next)) break;
                    if (!Open(second))
                    {
                        if (!pushesTwo || CurrentMap.GetCell(second) == null || !Occupied(second) || !Pushable(second) || !Open(third)) break;
                        if (!taken.Contains(second)) monsters++;
                        Push(second, third);
                    }
                    if (!taken.Contains(next)) monsters++;
                    Push(next, second);
                }
                at = next;
            }
            return at != CurrentLocation && AutoHuntLeadsOn(at, taken, freed) ? monsters : -1;
        }

        /// <summary>Would pushing the monster next to the hunter that way open a way out?</summary>
        public bool AutoHuntPushOpens(MirDirection direction)
        {
            Point next = Functions.Move(CurrentLocation, direction), behind = Functions.Move(CurrentLocation, direction, 2);
            if (!AutoHuntGround(next)) return false;
            List<MapObject> blockers = AutoHuntBlockers(next).ToList();
            if (blockers.Count != 1 || !AutoHuntPushable(blockers[0])) return false; // a push moves one monster of a cell
            if (CurrentMap.GetCell(behind) is not Cell cell || cell.Movements != null || AutoHuntOccupied(behind)) return false;
            return AutoHuntLeadsOn(next, new[] { behind }, Array.Empty<Point>());
        }

        /// <summary>The way with the fewest monsters that gets the hunter out; with a destination only the ways towards it.</summary>
        public MirDirection? AutoHuntBestDash(int distance, bool pushesTwo, Point? destination = null)
        {
            MirDirection? best = null;
            int fewest = int.MaxValue;
            foreach (MirDirection d in AutoHuntPushWays(destination))
            {
                int monsters = AutoHuntDashMonsters(d, distance, pushesTwo);
                if (monsters <= 0 && !(monsters == 0 && destination == null)) continue;
                if (monsters < fewest) { best = d; fewest = monsters; }
            }
            return best;
        }

        private IEnumerable<MirDirection> AutoHuntPushWays(Point? destination)
        {
            if (destination == null) return Enumerable.Range(0, 8).Select(i => (MirDirection)i);
            MirDirection direct = Functions.DirectionFromPoint(CurrentLocation, destination.Value);
            return new[] { direct, Functions.ShiftDirection(direct, 1), Functions.ShiftDirection(direct, -1) };
        }

        private bool AutoHuntPushReady(MagicType type, out MagicObject magic) => GetMagic(type, out magic) && SEnvir.Now >= magic.Magic.Cooldown && magic.CheckCost();

        /// <summary>Blocked by monsters (all around, or on the way to the destination): tries to push out. True when a skill was used.</summary>
        private bool AutoHuntPush(Point? destination)
        {
            if (Character.AutoHuntNoPush || Horse != HorseType.None) return false;

            bool surrounded = destination == null;
            // Somewhere else, or given up long enough ago: a new time of being blocked.
            if (CurrentLocation != AutoHuntPushPlace || (AutoHuntPushCount >= AutoHuntPushTries && SEnvir.Now >= AutoHuntPushNext))
            {
                AutoHuntPushPlace = CurrentLocation;
                AutoHuntPushAgain();
            }
            // On the way somewhere: between two tries wait, or the caller takes the place for one that cannot be reached.
            if (!surrounded && AutoHuntPushCount > 0 && AutoHuntPushCount < AutoHuntPushTries && SEnvir.Now < AutoHuntPushNext) return true;
            if (AutoHuntPushCount >= AutoHuntPushTries || SEnvir.Now < AutoHuntPushNext || !CanCast) return false;

            MagicType type;
            MirDirection? direction = null;
            if (AutoHuntPushReady(MagicType.ShoulderDash, out MagicObject dash) && (Poison & PoisonType.WraithGrip) != PoisonType.WraithGrip && CanMove)
            {
                var info = dash.Magic.Info;
                int distance = Math.Max(1, Math.Max(info.MinBasePower + dash.Magic.Level * info.MinLevelPower / 3, info.MaxBasePower + dash.Magic.Level * info.MaxLevelPower / 3));
                direction = AutoHuntBestDash(distance, dash.Magic.Level >= 3, destination);
            }
            if (direction != null) type = MagicType.ShoulderDash;
            else
            {
                if (AutoHuntPushReady(MagicType.Repulsion, out _)) type = MagicType.Repulsion;
                else if (AutoHuntPushReady(MagicType.CombatKick, out _)) type = MagicType.CombatKick;
                else return false;
                foreach (MirDirection d in AutoHuntPushWays(destination))
                    if (AutoHuntPushOpens(d)) { direction = d; break; }
                if (direction == null) return false; // nothing a push would open
            }

            AutoHuntPushCount++;
            AutoHuntPushSurrounded = surrounded;
            AutoHuntPushNext = SEnvir.Now.AddSeconds(AutoHuntPushCount >= AutoHuntPushTries ? AutoHuntPushPauseSeconds : 1.5);
            AutoHuntPath = null;
            Magic(new C.Magic { Type = type, Action = MirAction.Spell, Direction = direction.Value, Location = Functions.Move(CurrentLocation, direction.Value) });
            if (surrounded && type != MagicType.ShoulderDash) // the monsters go back half a second later: then walk off
            {
                AutoHuntEscapeLeft = AutoHuntEscapeSteps;
                AutoHuntEscapeUntil = SEnvir.Now.AddSeconds(2.5);
            }
            return true;
        }

        /// <summary>All around blocked: push out. Not blocked any more: the tries count from the start the next time.</summary>
        private bool AutoHuntSurroundedStep()
        {
            if (AutoHuntSurrounded()) return AutoHuntPush(null);
            if (AutoHuntPushSurrounded) { AutoHuntPushSurrounded = false; AutoHuntPushAgain(); }
            return false;
        }

        /// <summary>After a push: a step or two to the side with the most room; true while busy with it.</summary>
        private bool AutoHuntEscapeStep()
        {
            if (AutoHuntEscapeLeft <= 0) return false;
            if (SEnvir.Now >= AutoHuntEscapeUntil || (!CanMove && SEnvir.Now >= MoveTime)) { AutoHuntEscapeLeft = 0; return false; }
            if (!CanMove) return true;

            List<Point> monsters = VisibleObjects.OfType<MonsterObject>().Where(m => !m.Dead && Functions.InRange(CurrentLocation, m.CurrentLocation, 4) && CanAttackTarget(m)).Select(m => m.CurrentLocation).ToList();
            MirDirection? best = null;
            int fewest = int.MaxValue;
            for (MirDirection d = MirDirection.Up; d <= MirDirection.UpLeft; d++)
            {
                Point p = Functions.Move(CurrentLocation, d);
                if (!AutoHuntCanStep(p)) continue;
                int near = monsters.Count(m => Functions.InRange(p, m, 1)) * 10 + monsters.Count(m => Functions.InRange(p, m, 2));
                if (near < fewest) { best = d; fewest = near; }
            }
            if (best == null) { AutoHuntEscapeLeft = 0; return false; }
            AutoHuntEscapeLeft -= AutoHuntGo(best.Value, AutoHuntEscapeLeft > 1 && AutoHuntCanStep(Functions.Move(CurrentLocation, best.Value, 2)));
            return true;
        }
    }
}
