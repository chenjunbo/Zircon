using Client.Envir;
using System;

namespace Client.Models
{
    /// <summary>
    /// How strongly skill effects are drawn (graphics settings, 技能光效): 0 full, 1 faint, 2 least.
    /// Lasting spells (fire wall, tempest, ice aura, poison cloud...) are what piles up: each cell is its own animated,
    /// blended picture with its own light, and the light map is redrawn every frame while any of them flickers.
    /// Faint: lasting spells at half strength and without light; cast effects a little fainter.
    /// Least: lasting spells faint and still (one picture instead of 5-15 frames), cast effects at half strength, no
    /// effect lights at all. Where a spell is stays visible at every level.
    /// </summary>
    public static class EffectQuality
    {
        public const int Full = 0, Faint = 1, Least = 2, Off = 3;

        /// <summary>The settings choice 完整 / 淡化 / 最少 / 关闭: the level, or <see cref="Off"/> when effects are not drawn
        /// (<see cref="Config.DrawEffects"/>, which also hides the loot glow).</summary>
        public static int Choice
        {
            get => Config.DrawEffects ? Level : Off;
            set
            {
                Config.DrawEffects = value != Off;
                if (value != Off) Config.SpellEffectLevel = Math.Clamp(value, Full, Least);
            }
        }

        public static int Level => Math.Clamp(Config.SpellEffectLevel, Full, Least);

        public static float LastingRate(float rate) => Level switch { Full => rate, Faint => rate * 0.5F, _ => rate * 0.35F };

        public static bool LastingLight => Level == Full;

        public static bool LastingAnimated => Level != Least;

        public static float CastRate(float rate) => Level switch { Full => rate, Faint => rate * 0.75F, _ => rate * 0.5F };

        public static bool CastLight => Level != Least;
    }
}
