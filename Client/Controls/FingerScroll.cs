using System;
using System.Drawing;
using System.Linq;
using Client.Scenes.Views;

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
                    return tab.MaxOffset <= 0 ? null : moved => { if (!tab.IsDisposed) tab.ScrollTo(from - moved); };
                }

                // A see-through chat hides its bar, but the wheel scrolls it too.
                DXVScrollBar bar = control is ChatTab chat ? chat.ScrollBar : control.Controls.OfType<DXVScrollBar>()
                    .Where(b => b.IsVisible && b.DisplayArea.Top <= at.Y && b.DisplayArea.Bottom >= at.Y)
                    // The bar of a list stands right of it.
                    .OrderBy(b => b.DisplayArea.Right < at.X).ThenBy(b => Math.Abs(b.DisplayArea.Left - at.X)).FirstOrDefault();
                if (bar != null)
                {
                    // The list under the finger shows everything: another list further out must not move instead.
                    if (bar.VisibleSize <= 0 || bar.MaxValue - bar.MinValue <= bar.VisibleSize) return null;
                    int from = bar.Value;
                    // The bar is as high as what it shows, so the list moves with the finger, whatever it counts in (pixels, rows).
                    return moved =>
                    {
                        if (!bar.IsDisposed) bar.Value = from - (int)Math.Round(moved * (double)bar.VisibleSize / Math.Max(1, bar.Size.Height));
                    };
                }
                if (control.Movable) return null;
            }
            return null;
        }
    }
}
