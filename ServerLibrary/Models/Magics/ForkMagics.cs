using Library;
using Server.DBModels;
using System.Collections.Generic;

// P2-13: the two player skills of the Chinese fork that upstream lacks (fork PlayerObject.cs: RefreshStats 3929-3933,
// the melee skill list 14330, and after a magic hit 18003).
namespace Server.Models.Magics
{
    /// <summary>Assassin passive: life steal by its power, as BloodyFlower (both count when both are learnt); trained by melee hits.</summary>
    [MagicType(MagicType.AdvancedBloodyFlower)]
    public class AdvancedBloodyFlower : MagicObject
    {
        protected override Element Element => Element.None;
        public override bool AttackSkill => true;

        public AdvancedBloodyFlower(PlayerObject player, UserMagic magic) : base(player, magic) { }

        public override AttackCast AttackCast(MagicType attackType)
        {
            var response = new AttackCast();
            response.Magics.Add(Type);
            return response;
        }

        public override Stats GetPassiveStats() => new Stats { [Stat.LifeSteal] = Magic.GetPower() };
    }

    /// <summary>Wizard passive: MC +(1 + level) x 10 % at all times (Renounce gives it only while its buff lasts, at a health
    /// cost); trained by every magic attack that hits.</summary>
    [MagicType(MagicType.AdvancedRenounce)]
    public class AdvancedRenounce : MagicObject
    {
        protected override Element Element => Element.None;
        public override bool UpdateCombatTime => false;

        public AdvancedRenounce(PlayerObject player, UserMagic magic) : base(player, magic) { }

        public override Stats GetPassiveStats() => new Stats { [Stat.MCPercent] = (1 + Magic.Level) * 10 };

        public override void MagicAttackSuccessPassive(MapObject ob, List<MagicType> types) => Player.LevelMagic(Magic);
    }
}
