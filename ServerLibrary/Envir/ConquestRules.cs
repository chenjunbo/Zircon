using System;
using System.Collections.Generic;
using System.Linq;

namespace Server.Envir
{
    /// <summary>
    /// How guilds sign up for a castle siege (handing in the castle's item, e.g. the head, at the NPC), set in the web
    /// admin (castles page) and Server.ini [Conquest]:
    /// <list type="bullet">
    /// <item>ConquestWarDays empty (default, as before): every guild can hand in any day; its siege is
    /// <see cref="Config.ConquestLeadDays"/> days later (2), one more if today's siege time has passed.</item>
    /// <item>ConquestWarDays set (e.g. "6" = Saturdays): the siege is on the first of those days at least the lead days
    /// away, so every guild that handed in that week fights on the same day.</item>
    /// <item>ConquestRegisterDays set: the item can be handed in only on those days (empty = any day).</item>
    /// </list>
    /// Days are numbers 1 (Monday) to 7 (Sunday), separated by commas.
    /// </summary>
    public static class ConquestRules
    {
        /// <summary>The days in a list such as "6,7"; null when it is not one (empty text gives an empty set).</summary>
        public static HashSet<DayOfWeek> ParseDays(string text)
        {
            var days = new HashSet<DayOfWeek>();
            if (string.IsNullOrWhiteSpace(text)) return days;
            foreach (string part in text.Split(new[] { ',', '，', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(part, out int n) || n < 1 || n > 7) return null;
                days.Add((DayOfWeek)(n % 7));
            }
            return days;
        }

        /// <summary>The same list written the standard way ("6,7"), Monday first.</summary>
        public static string Normal(HashSet<DayOfWeek> days) =>
            string.Join(",", days.Select(d => d == DayOfWeek.Sunday ? 7 : (int)d).OrderBy(n => n));

        public static HashSet<DayOfWeek> WarDays => ParseDays(Config.ConquestWarDays) ?? new HashSet<DayOfWeek>();

        public static HashSet<DayOfWeek> RegisterDays => ParseDays(Config.ConquestRegisterDays) ?? new HashSet<DayOfWeek>();

        public static bool CanRegister(DateTime now)
        {
            var days = RegisterDays;
            return days.Count == 0 || days.Contains(now.DayOfWeek);
        }

        /// <summary>The day of the siege for a guild that hands in now (its siege starts at the castle's start time).</summary>
        public static DateTime WarDate(DateTime now, TimeSpan startTime)
        {
            DateTime date = now.Date.AddDays(Math.Max(0, Config.ConquestLeadDays));
            if (now.TimeOfDay >= startTime) date = date.AddDays(1);

            var days = WarDays;
            if (days.Count > 0)
                for (int i = 0; i < 7 && !days.Contains(date.DayOfWeek); i++) date = date.AddDays(1);

            return date;
        }

        /// <summary>The days as names, Monday first ("周六、周日"), from a comma list of seven names.</summary>
        public static string DayNames(HashSet<DayOfWeek> days, string names, string separator)
        {
            string[] n = names.Split(',');
            return string.Join(separator, days.Select(d => d == DayOfWeek.Sunday ? 7 : (int)d).OrderBy(x => x).Select(x => n.Length == 7 ? n[x - 1] : x.ToString()));
        }
    }
}
