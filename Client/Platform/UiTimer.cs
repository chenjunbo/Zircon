using System;
using System.Collections.Generic;

namespace Client.Platform
{
    /// <summary>
    /// P4-1: a timer that ticks on the game thread, checked once per frame by the game loop (replaces the WinForms Timer,
    /// which needs a WinForms message loop). Same members as that timer: Interval (ms), Enabled, Start, Stop, Tick.
    /// </summary>
    public sealed class UiTimer : IDisposable
    {
        private static readonly List<UiTimer> Running = new();
        private DateTime _due;

        public int Interval { get; set; } = 100;
        public event EventHandler Tick;

        public bool Enabled
        {
            get => Running.Contains(this);
            set { if (value) Start(); else Stop(); }
        }

        public void Start()
        {
            _due = DateTime.UtcNow.AddMilliseconds(Math.Max(1, Interval));
            if (!Running.Contains(this)) Running.Add(this);
        }

        public void Stop() => Running.Remove(this);

        public void Dispose() { Stop(); Tick = null; }

        /// <summary>Raises Tick for every running timer that is due (called from the game loop).</summary>
        public static void Process(DateTime utcNow)
        {
            if (Running.Count == 0) return;
            foreach (UiTimer timer in Running.ToArray())
            {
                if (!Running.Contains(timer) || utcNow < timer._due) continue;
                timer._due = utcNow.AddMilliseconds(Math.Max(1, timer.Interval));
                timer.Tick?.Invoke(timer, EventArgs.Empty);
            }
        }
    }
}
