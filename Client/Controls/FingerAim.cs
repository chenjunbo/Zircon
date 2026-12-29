using System;
using System.Drawing;
using Client.Scenes.Views;

namespace Client.Controls
{
    /// <summary>
    /// Phase 10: a finger covers about 7 mm of the glass, a window's close button is 2 or 3 mm wide. A tap beside a button, on
    /// nothing that could be meant itself, goes to the nearest button in reach.
    /// </summary>
    public static class FingerAim
    {
        private const int Directions = 24, Step = 2;

        /// <summary>How far (interface units) a finger may miss: about 4 mm on a phone; a tablet's glass is twice as high.</summary>
        public static int Reach(Size ui) => (int)(ui.Height * (ui.Width >= ui.Height * 1.5 ? 0.055 : 0.03));

        /// <summary>Where a finger at <paramref name="at"/> presses: there, or a little inside the nearest button.</summary>
        public static Point At(DXControl scene, Point at, int reach)
        {
            if (scene == null) return at;
            DXControl under = scene.ControlAt(at);
            if (Meant(under)) return at;
            if (under is MapControl) reach /= 2; // the ground and the monsters on it are meant more often than a button beside them

            // The scene itself is asked, so a button under another window, or of the scaled main bar, is found where it is seen.
            for (int far = Step; far <= reach; far += Step)
                for (int i = 0; i < Directions; i++)
                {
                    double angle = Math.PI * 2 * i / Directions;
                    Point On(int distance) => new(at.X + (int)Math.Round(Math.Cos(angle) * distance), at.Y + (int)Math.Round(Math.Sin(angle) * distance));
                    DXControl found = scene.ControlAt(On(far));
                    if (found is not (DXButton or DXCheckBox) || !found.IsEnabled) continue;
                    for (int deeper = 3; deeper > 0; deeper--)
                        if (scene.ControlAt(On(far + deeper)) == found) return On(far + deeper);
                    return On(far);
                }
            return at;
        }

        /// <summary>Whether this can be what the finger wants: it does something when pressed.</summary>
        private static bool Meant(DXControl control) => control != null && (control.TakesClicks
            || control is DXButton or DXCheckBox or DXItemCell or DXTextBox or DXListBoxItem or DXVScrollBar or DXHScrollBar or DXSoundBar);
    }
}
