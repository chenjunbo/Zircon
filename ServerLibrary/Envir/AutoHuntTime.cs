using System;
using Server.DBModels;

namespace Server.Envir
{
    /// <summary>
    /// Hunting time (Config.AutoHuntTimeLimited): when it is reset and what each account gets. At a reset the account's time
    /// becomes its allowance: its own (<see cref="AccountInfo.AutoTimeAllowance"/>) or the server's
    /// (<see cref="Config.AutoHuntFreeTime"/>). Resets are applied when the account is next looked at, from
    /// <see cref="AccountInfo.FlashTime"/> (the last reset; the fork's field). Monthly at hour 0 with no free time is the fork's.
    /// </summary>
    public static class AutoHuntTime
    {
        public enum Schedule { Never, Daily, Weekly, Monthly }

        public static Schedule Current => Parse(Config.AutoHuntTimeReset);

        public static Schedule Parse(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "never": case "none": case "no": case "不重置": case "从不": return Schedule.Never;
                case "daily": case "day": case "每天": case "每日": case "天": return Schedule.Daily;
                case "weekly": case "week": case "每周": case "周": return Schedule.Weekly;
                default: return Schedule.Monthly;
            }
        }

        /// <summary>The latest reset at or before <paramref name="now"/>; null when time is never reset.</summary>
        public static DateTime? PeriodStart(DateTime now, Schedule schedule, int hour, int weekday)
        {
            hour = Math.Clamp(hour, 0, 23);
            DateTime start;
            switch (schedule)
            {
                case Schedule.Never: return null;
                case Schedule.Daily:
                    start = now.Date.AddHours(hour);
                    return start > now ? start.AddDays(-1) : start;
                case Schedule.Weekly:
                    int want = Math.Clamp(weekday, 1, 7) % 7; // DayOfWeek: Sunday = 0
                    start = now.Date.AddDays(-(((int)now.DayOfWeek - want + 7) % 7)).AddHours(hour);
                    return start > now ? start.AddDays(-7) : start;
                default:
                    start = new DateTime(now.Year, now.Month, 1).AddHours(hour);
                    return start > now ? start.AddMonths(-1) : start;
            }
        }

        public static DateTime? PeriodStart(DateTime now) => PeriodStart(now, Current, Config.AutoHuntResetHour, Config.AutoHuntResetWeekday);

        /// <summary>The next reset after <paramref name="now"/>; null when never.</summary>
        public static DateTime? NextReset(DateTime now)
        {
            DateTime? start = PeriodStart(now);
            if (start == null) return null;
            return Current switch
            {
                Schedule.Daily => start.Value.AddDays(1),
                Schedule.Weekly => start.Value.AddDays(7),
                _ => start.Value.AddMonths(1),
            };
        }

        /// <summary>The free seconds the account gets at a reset.</summary>
        public static long Allowance(AccountInfo account)
        {
            if (account.AutoTimeAllowance < 0) return 0;
            if (account.AutoTimeAllowance > 0) return account.AutoTimeAllowance;
            return Math.Max(0, (long)Config.AutoHuntFreeTime.TotalSeconds);
        }

        /// <summary>
        /// Applies a reset that is due. An account never looked at before only gets the time recorded, and its allowance if it
        /// has less (time bought before is kept). True when the account's time was reset.
        /// </summary>
        public static bool Apply(AccountInfo account, DateTime now)
        {
            if (account.FlashTime == DateTime.MinValue || account.FlashTime == DateTime.MaxValue)
            {
                account.FlashTime = now;
                account.AutoTime = Math.Max(account.AutoTime, Allowance(account));
                return false;
            }
            DateTime? start = PeriodStart(now);
            if (start == null || account.FlashTime >= start.Value) return false;
            account.AutoTime = Allowance(account);
            account.FlashTime = now;
            return true;
        }

        /// <summary>Resets the account now, whatever the schedule.</summary>
        public static void ResetNow(AccountInfo account, DateTime now)
        {
            account.AutoTime = Allowance(account);
            account.FlashTime = now;
        }

        public static string ScheduleText(Schedule schedule) => schedule switch
        {
            Schedule.Never => "不重置",
            Schedule.Daily => $"每天 {Config.AutoHuntResetHour}:00 重置",
            Schedule.Weekly => $"每周{"一二三四五六日"[Math.Clamp(Config.AutoHuntResetWeekday, 1, 7) - 1]} {Config.AutoHuntResetHour}:00 重置",
            _ => Config.AutoHuntResetHour == 0 ? "每月 1 日清零" : $"每月 1 日 {Config.AutoHuntResetHour}:00 重置",
        };
    }
}
