using System;

namespace Library
{
    /// <summary>
    /// The Warrior's 莲月＋烈火 combo: a readied sword stays ready for 12 seconds and Blade Storm can be readied again after 7,
    /// so the ready ones are kept until Blade Storm's cooldown is over, then used one after the other with Blade Storm readied
    /// again in between: Blade Storm, Blade Storm, Flaming Sword. Used by the client (大补帖) and by auto-hunt on the server.
    /// </summary>
    public sealed class SwordCombo
    {
        public const double ChargeSeconds = 12;
        /// <summary>How long the blows of one combo may take; a ready sword about to run out ends the waiting.</summary>
        private static readonly TimeSpan Length = TimeSpan.FromSeconds(6), Spare = TimeSpan.FromSeconds(1.5);
        /// <summary>The other swords are used on their own while Blade Storm is further away than this.</summary>
        private static readonly TimeSpan Near = TimeSpan.FromSeconds(3);

        private DateTime Until;

        public void Reset() => Until = DateTime.MinValue;

        /// <summary>Whether the ready swords are kept for now.</summary>
        /// <param name="storm">Blade Storm is ready to strike.</param>
        /// <param name="stormNext">When Blade Storm can be readied (again).</param>
        /// <param name="firstEnd">When the first of the ready swords runs out.</param>
        public bool Hold(DateTime now, bool storm, DateTime stormNext, DateTime firstEnd)
        {
            if (now < Until) return false;
            bool lasts = firstEnd - now > Spare;
            if (!storm) return lasts && stormNext - now <= Near;
            if (lasts && now < stormNext) return true;
            Until = now + Length;
            return false;
        }

        /// <summary>Whether another sword than Blade Storm may be readied: with Blade Storm ready (to follow it), or while it is far off.</summary>
        public bool MayReadyOther(DateTime now, bool storm, DateTime stormNext) => storm || now < Until || stormNext - now > Near;
    }
}
