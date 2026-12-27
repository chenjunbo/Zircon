using System.Collections.Generic;

namespace Library
{
    /// <summary>
    /// 大补帖 and auto-hunt: which spell gives which buff on the caster (shared by the client's assist and the server's
    /// auto-hunt support spells), and the spells that summon a pet.
    /// </summary>
    public static class AssistSpells
    {
        /// <summary>Buffs cast on oneself while they are missing (spell → its buff).</summary>
        public static readonly Dictionary<MagicType, BuffType> SelfBuffs = new()
        {
            [MagicType.Defiance] = BuffType.Defiance, [MagicType.Might] = BuffType.Might, [MagicType.Endurance] = BuffType.Endurance,
            [MagicType.ReflectDamage] = BuffType.ReflectDamage, [MagicType.MagicShield] = BuffType.MagicShield,
            [MagicType.StrengthOfFaith] = BuffType.StrengthOfFaith, [MagicType.Evasion] = BuffType.Evasion,
            [MagicType.RagingWind] = BuffType.RagingWind,
            [MagicType.Renounce] = BuffType.Renounce, [MagicType.JudgementOfHeaven] = BuffType.JudgementOfHeaven,
            [MagicType.CelestialLight] = BuffType.CelestialLight, [MagicType.LifeSteal] = BuffType.LifeSteal,
            [MagicType.MagicResistance] = BuffType.MagicResistance, [MagicType.Resilience] = BuffType.Resilience,
            [MagicType.ElementalSuperiority] = BuffType.ElementalSuperiority,
            // 魔光盾 (spell 233, the fork's ShieldOfPreservation): absorbs damage up to a share of maximum mana until it breaks.
            [MagicType.SuperiorMagicShield] = BuffType.SuperiorMagicShield,
        };

        /// <summary>Spells that summon a pet: cast again when the caster has none left.</summary>
        public static readonly HashSet<MagicType> Summons = new()
        {
            MagicType.SummonSkeleton, MagicType.SummonShinsu, MagicType.SummonJinSkeleton, MagicType.SummonDemonicCreature, MagicType.SummonDead,
        };

        /// <summary>Healing spells: cast on oneself when health is low.</summary>
        public static readonly HashSet<MagicType> Heals = new() { MagicType.Heal };
    }
}
