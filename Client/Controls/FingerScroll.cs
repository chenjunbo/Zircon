using System;
using System.Drawing;
using System.Linq;

namespace Client.Controls
{
    /// <summary>Phase 10: a finger dragged up or down on a window moves what the wheel moves with a mouse.</summary>
    public static class FingerScroll
    {
        /// <summary>
        /// What a drag that starts at <paramref name="at"/> on <paramref name="touched"/> scrolls: call the result with how far
        /// the finger has moved down since. null: nothing there scrolls, so the drag stays a drag (a window's title, a scroll
        /// bar's knob, a volume bar).
        /// </summary>
        public static Action<int> At(DXControl touched, Point at)
        {
            for (DXControl control = touched; control != null; control = control.Parent)
            {
                if (control is DXVScrollBar or DXHScrollBar or DXSoundBar || control is DXTextBox && control == DXTextBox.ActiveTextBox) return null;

                if (control is DXConfigTab tab)
                {
                    int from = tab.ScrollOffsetY;
                    return tab.MaxOffset <= 0 ? null : moved => tab.ScrollTo(from - moved);
                }

                DXVScrollBar bar = control.Controls.OfType<DXVScrollBar>()
                    .Where(b => b.IsVisible && b.IsEnabled && b.VisibleSize > 0 && b.MaxValue - b.MinValue > b.VisibleSize && b.DisplayArea.Top <= at.Y && b.DisplayArea.Bottom >= at.Y)
                    // The bar of a list stands right of it.
                    .OrderBy(b => b.DisplayArea.Right < at.X).ThenBy(b => Math.Abs(b.DisplayArea.Left - at.X)).FirstOrDefault();
                if (bar != null)
                {
                    int from = bar.Value;
                    // The bar is as high as what it shows, so the list moves with the finger, whatever it counts in (pixels, rows).
                    return moved => bar.Value = from - (int)Math.Round(moved * (double)bar.VisibleSize / Math.Max(1, bar.Size.Height));
                }
                if (control.Movable) return null;
            }
            return null;
        }
    }
}
