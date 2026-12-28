using Client.Controls;
using Client.Envir;
using Library;
using Shared.Rendering;
using System.Drawing;

namespace Client.Scenes.Views
{
    /// <summary>
    /// P7: 1.45's windows are single pictures in power-of-two textures (GameInter), the window being one part of the
    /// picture. These helpers draw that part as a window's background.
    /// </summary>
    public static class ClassicPage
    {
        public static bool Available(params int[] indexes)
        {
            if (Config.UITheme != 1 || !CEnvir.LibraryList.TryGetValue(LibraryFile.Classic145GameInter, out MirLibrary library)) return false;
            foreach (int index in indexes)
                if (!library.HasImage(index)) return false;
            return true;
        }

        /// <summary>Draws <paramref name="page"/> (picture coordinates) of a GameInter picture at <paramref name="at"/> in the control.</summary>
        public static void Draw(DXControl control, int index, Rectangle page, Point at)
        {
            if (!CEnvir.LibraryList.TryGetValue(LibraryFile.Classic145GameInter, out MirLibrary library)) return;
            if (!library.TryGetTexture(index, ImageType.Image, out MirImage image, out var texture, out var source)) return;
            Rectangle from = source ?? new Rectangle(0, 0, image.Width, image.Height);
            DXControl.PresentTexture(texture, new Rectangle(from.X + page.X, from.Y + page.Y, page.Width, page.Height), control.Parent,
                new Rectangle(control.DisplayArea.X + at.X, control.DisplayArea.Y + at.Y, page.Width, page.Height), Color.White, control);
        }

        /// <summary>A see-through spot on a 1.45 picture that works as a button (the button is drawn on the picture).</summary>
        public static DXControl Spot(DXControl parent, Rectangle area, string hint, System.Action click)
        {
            var spot = new DXControl { Parent = parent, Location = area.Location, Size = area.Size, Hint = hint };
            spot.MouseClick += (o, e) => click();
            return spot;
        }
    }
}
