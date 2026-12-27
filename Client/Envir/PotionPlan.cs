using System;
using System.Collections.Generic;
using System.Linq;

namespace Client.Envir
{
    /// <summary>
    /// Auto potions by percent (自动喝药 快速设置 / 按比例): the health or mana number of a row follows a percent of the
    /// maximum, so it moves with a level up or a buff that changes the maximum (凝血离魂 lowers it, and it comes back when
    /// the buff ends). The percents are kept per character in the assist settings; the server still gets plain numbers.
    /// </summary>
    public static class PotionPlan
    {
        public const int DefaultPercent = 70;

        /// <summary>The number for a percent of the maximum (0 when the percent is off).</summary>
        public static int Threshold(int maximum, int percent) =>
            percent <= 0 || maximum <= 0 ? 0 : Math.Max(1, (int)(maximum * (long)Math.Min(percent, 99) / 100));

        /// <summary>The percent a number typed by hand stands for (1-99).</summary>
        public static int PercentOf(int value, int maximum) =>
            maximum <= 0 || value <= 0 ? 0 : (int)Math.Clamp(Math.Round(value * 100.0 / maximum), 1, 99);

        /// <summary>The potion for what is missing at the threshold (maximum - threshold): the biggest that does not heal
        /// more than that (nothing wasted); when every potion heals more, the smallest.</summary>
        public static T Pick<T>(IEnumerable<(T Item, int Amount)> potions, int maximum, int threshold) where T : class
        {
            int need = Math.Max(1, maximum - threshold);
            var usable = potions.Where(p => p.Amount > 0).ToList();
            var fits = usable.Where(p => p.Amount <= need).OrderByDescending(p => p.Amount).ToList();
            return fits.Count > 0 ? fits[0].Item : usable.OrderBy(p => p.Amount).Select(p => p.Item).FirstOrDefault();
        }
    }
}
