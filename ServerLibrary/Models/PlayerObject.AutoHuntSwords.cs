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
    /// Auto-hunt, the Warrior's swords (user 2026-12-29: it only hit plainly): readies Blade Storm, Dragon Rise and Flaming
    /// Sword and strikes with them, else Destructive Surge or Half Moon by the monsters around, Thrusting at two in a line,
    /// Slaying when it is up; an Assassin the four flowers in their order. The 莲月＋烈火 combo, 隔位刺杀 and the two
    /// poisons by turns are as ticked on the player's assist pages (大补帖).
    /// </summary>
    public partial class PlayerObject
    {
        /// <summary>The switched skill (Thrusting, Half Moon, Destructive Surge) auto-hunt strikes with right now: it counts as on.</summary>
        public MagicType AutoHuntSword { get; private set; }

        private readonly SwordCombo AutoHuntCombo = new();
        /// <summary>The player's 大补帖 ticks, sent with the hunt settings (not kept in the database: the client has them).</summary>
        private bool AutoHuntSwordCombo, AutoHuntStab, AutoHuntPoisonBoth;

        private void SetAutoHuntAssist(C.ZZAutoHuntSet p)
        {
            AutoHuntSwordCombo = p.SwordCombo && Config.AssistClassSkills;
            AutoHuntStab = p.Stab && Config.AssistClassSkills;
            AutoHuntPoisonBoth = p.PoisonBoth && Config.AssistClassSkills;
        }

        private DateTime AutoHuntReadyNext, AutoHuntPoisonSwapNext;
        /// <summary>The kind this target resisted every time: the other kind is still tried.</summary>
        private PoisonType AutoHuntPoisonResisted;

        private static readonly MagicType[] AutoHuntReadied = { MagicType.BladeStorm, MagicType.DragonRise, MagicType.FlamingSword };

        /// <summary>Whether the sword is ready to strike, and until when.</summary>
        private static (bool On, DateTime End) AutoHuntReady(MagicObject magic) => magic switch
        {
            BladeStorm storm => (storm.CanBladeStorm, storm.BladeStormTime),
            DragonRise rise => (rise.CanDragonRise, rise.DragonRiseTime),
            FlamingSword flame => (flame.CanFlamingSword, flame.FlamingSwordTime),
            _ => default,
        };

        /// <summary>The combo needs Blade Storm, ready or with the mana for it.</summary>
        private bool AutoHuntComboOn(out MagicObject storm)
        {
            storm = null;
            return AutoHuntSwordCombo && GetMagic(MagicType.BladeStorm, out storm) && (AutoHuntReady(storm).On || storm.CheckCost());
        }

        /// <summary>A blow at these places would also hurt a player or a pet: not while hunting.</summary>
        private bool AutoHuntHurts(IEnumerable<Point> cells) => VisibleObjects.Any(o => !o.Dead && (o is PlayerObject || o is MonsterObject { PetOwner: not null })
            && cells.Contains(o.CurrentLocation) && CanAttackTarget(o));

        private IEnumerable<Point> AutoHuntAround() => Enumerable.Range(0, 8).Select(i => Functions.Move(CurrentLocation, (MirDirection)i));
        /// <summary>The places Destructive Surge reaches; its augment also strikes two cells away.</summary>
        private IEnumerable<Point> AutoHuntSurge() => GetMagic(MagicType.AugmentDestructiveSurge, out MagicObject _)
            ? AutoHuntAround().Concat(Enumerable.Range(0, 8).Select(i => Functions.Move(CurrentLocation, (MirDirection)i, 2))) : AutoHuntAround();
        /// <summary>The places Half Moon and Dragon Rise reach beside the target.</summary>
        private IEnumerable<Point> AutoHuntArc(MirDirection direction) => new[] { -1, 1, 2 }.Select(i => Functions.Move(CurrentLocation, Functions.ShiftDirection(direction, i)));
        private IEnumerable<Point> AutoHuntLine(MirDirection direction) => new[] { Functions.Move(CurrentLocation, direction), Functions.Move(CurrentLocation, direction, 2) };

        /// <summary>Readies one sword that can be, once a monster is near (with 隔位刺杀 only when it is next to the player: they
        /// would run out unused while stabbing from two cells). The combo keeps them ready always.</summary>
        private void AutoHuntReadySwords(MonsterObject target = null)
        {
            if (Character.AutoHuntNoSwords || Horse != HorseType.None || SEnvir.Now < AutoHuntReadyNext) return;
            bool combo = AutoHuntComboOn(out MagicObject storm); // it keeps them ready all the time
            if (!combo && (target == null || !Functions.InRange(CurrentLocation, target.CurrentLocation, AutoHuntStab ? 1 : 3))) return;
            foreach (MagicType type in AutoHuntReadied)
            {
                if (!GetMagic(type, out MagicObject magic) || AutoHuntReady(magic).On || SEnvir.Now < magic.Magic.Cooldown || !magic.CheckCost()) continue;
                if (combo && type != MagicType.BladeStorm && !AutoHuntCombo.MayReadyOther(SEnvir.Now, AutoHuntReady(storm).On, storm.Magic.Cooldown)) continue;
                if (type == MagicType.DragonRise && AutoHuntHurts(AutoHuntAround())) continue; // it strikes beside the target too
                AutoHuntReadyNext = SEnvir.Now.AddMilliseconds(300);
                magic.Toggle(true);
                return;
            }
        }

        /// <summary>The ready sword to strike with now, None without one or while the combo keeps them.</summary>
        private MagicType AutoHuntReadyBlow(MirDirection direction)
        {
            if (Character.AutoHuntNoSwords) return MagicType.None;
            var ready = AutoHuntReadied.Where(t => GetMagic(t, out MagicObject m) && AutoHuntReady(m).On && (t != MagicType.DragonRise || !AutoHuntHurts(AutoHuntArc(direction))))
                .Select(t => { GetMagic(t, out MagicObject m); return (Type: t, AutoHuntReady(m).End); }).ToList();
            if (ready.Count == 0 || (AutoHuntComboOn(out MagicObject storm)
                                     && AutoHuntCombo.Hold(SEnvir.Now, AutoHuntReady(storm).On, storm.Magic.Cooldown, ready.Min(r => r.End)))) return MagicType.None;
            return ready[0].Type;
        }

        /// <summary>The skill for the next blow in this direction, None for a plain one.</summary>
        private MagicType AutoHuntBlow(MirDirection direction)
        {
            if (Character.AutoHuntNoSwords) return MagicType.None;
            MagicType ready = AutoHuntReadyBlow(direction);
            if (ready != MagicType.None) return ready;

            // The mana is really needed, also in GM mode (CheckCost always passes there, the blow would be refused).
            bool Usable(MagicType type) => GetMagic(type, out MagicObject m) && SEnvir.Now >= m.Magic.Cooldown && m.CheckCost() && m.Magic.Cost <= CurrentMP;
            // The flowers: each opens the next one (the order of the client's own 四花).
            MagicType flower = Buffs.Any(b => b.Type == BuffType.RedLotus) ? MagicType.SweetBrier : Buffs.Any(b => b.Type == BuffType.WhiteLotus) ? MagicType.RedLotus
                : Buffs.Any(b => b.Type == BuffType.FullBloom) ? MagicType.WhiteLotus : MagicType.FullBloom;
            if (Usable(flower)) return flower;
            if (!GetMagic(flower, out MagicObject _) && Usable(MagicType.FullBloom)) return MagicType.FullBloom; // that one is not learnt or not usable: start again
            bool Monster(Point at) => VisibleObjects.Any(o => o is MonsterObject { PetOwner: null } m && !m.Dead && m.CurrentLocation == at && CanAttackTarget(m));

            if (Usable(MagicType.DestructiveSurge) && AutoHuntAround().Count(Monster) >= 3 && !AutoHuntHurts(AutoHuntSurge())) return MagicType.DestructiveSurge;
            if (Usable(MagicType.HalfMoon) && AutoHuntArc(direction).Any(Monster) && !AutoHuntHurts(AutoHuntArc(direction))) return MagicType.HalfMoon;
            if (Usable(MagicType.Thrusting) && Monster(Functions.Move(CurrentLocation, direction, 2)) && !AutoHuntHurts(AutoHuntLine(direction))) return MagicType.Thrusting;
            return GetMagic(MagicType.Slaying, out Slaying slaying) && slaying.CanPowerAttack ? MagicType.Slaying : MagicType.None;
        }

        private void AutoHuntStrike(MirDirection direction, MagicType type)
        {
            AutoHuntSword = type;
            try { Attack(direction, type); }
            finally { AutoHuntSword = MagicType.None; }
        }

        /// <summary>隔位刺杀: a target two cells away in a straight line is stabbed from there; true while busy with it.</summary>
        private bool AutoHuntStabStep(MonsterObject target)
        {
            if (!AutoHuntStab || Horse != HorseType.None || !GetMagic(MagicType.Thrusting, out MagicObject stab) || !stab.CheckCost() || stab.Magic.Cost > CurrentMP) return false;
            MirDirection direction = Functions.DirectionFromPoint(CurrentLocation, target.CurrentLocation);
            if (Functions.Move(CurrentLocation, direction, 2) != target.CurrentLocation || AutoHuntHurts(AutoHuntLine(direction))) return false;
            if (AutoHuntReadyBlow(direction) != MagicType.None) return false; // a ready sword is used next to it
            if (!CanAttack) return SEnvir.Now < AttackTime; // stays there until the next blow
            AutoHuntStrike(direction, MagicType.Thrusting);
            AutoHuntAttacking(false);
            return true;
        }

        /// <summary>红绿毒轮流: the target has the worn poison but not the other kind: the other one from the bag is worn, for the next cast.</summary>
        private void AutoHuntSwapPoison(MonsterObject target, PoisonType worn)
        {
            if (!AutoHuntPoisonBoth || SEnvir.Now < AutoHuntPoisonSwapNext) return;
            PoisonType other = worn == PoisonType.Green ? PoisonType.Red : PoisonType.Green;
            if (worn != PoisonType.None && (other == AutoHuntPoisonResisted || target.PoisonList.Any(x => x.Type == other))) return;
            int slot = Array.FindIndex(Inventory, x => x?.Info != null && x.Info.ItemType == ItemType.Poison && x.Count > 0
                && (worn == PoisonType.None || (x.Info.Shape == 0) == (other == PoisonType.Green))); // nothing worn (used up): either kind
            if (slot < 0) return;
            AutoHuntPoisonSwapNext = SEnvir.Now.AddSeconds(3); // refused (level, class): not again at once
            ItemMove(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = slot, ToGrid = GridType.Equipment, ToSlot = (int)EquipmentSlot.Poison });
        }
    }
}
