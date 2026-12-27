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

        /// <summary>How a row's number is kept: as typed, a percent of the maximum, or "missing at least N" (缺血量).</summary>
        public const int Fixed = 0, Percent = 1, Missing = 2;

        /// <summary>The number the server gets for a row: drink when health is at or below it.</summary>
        public static int Value(int mode, int maximum, int follow) => mode switch
        {
            Percent => Threshold(maximum, follow),
            Missing => follow <= 0 || maximum <= 0 ? 0 : Math.Max(1, maximum - follow),
            _ => follow,
        };

        /// <summary>The percent or missing amount a number typed by hand stands for.</summary>
        public static int Follow(int mode, int maximum, int value) => mode switch
        {
            Percent => PercentOf(value, maximum),
            Missing => value <= 0 || maximum <= 0 ? 0 : Math.Max(1, maximum - value),
            _ => value,
        };

        /// <summary>"Missing N → this potion" (缺多少喝什么): one row per potion, the biggest first, because the server takes the
        /// first row that matches; a row drinks only when at least the potion's amount is missing, so nothing is wasted.
        /// Potions that heal the whole maximum or more are left out (they would never be drunk).</summary>
        public static List<(T Item, int Missing)> MissingRows<T>(IEnumerable<(T Item, int Amount)> potions, int maximum, int rows) where T : class =>
            potions.Where(p => p.Amount > 0 && p.Amount < maximum).GroupBy(p => p.Item).Select(g => g.First())
                .OrderByDescending(p => p.Amount).Take(Math.Max(0, rows)).Select(p => (p.Item, p.Amount)).ToList();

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
