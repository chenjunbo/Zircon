using System.Linq;

namespace Server.Envir
{
    /// <summary>P9-2: the times left at which a stop / restart countdown is announced.</summary>
    public static class CountdownMarks
    {
        private static readonly int[] Marks = { 7200, 3600, 1800, 900, 600, 300, 180, 120, 60, 30, 10, 5, 4, 3, 2, 1 };

        /// <summary>The mark to tell when <paramref name="left"/> seconds remain, given the last one told; 0: none.</summary>
        public static int Due(int left, int lastTold)
        {
            int mark = Marks.LastOrDefault(m => m >= left); // the smallest mark not yet passed
            return mark > 0 && mark < lastTold && mark - left <= 2 ? mark : 0;
        }
    }
}
