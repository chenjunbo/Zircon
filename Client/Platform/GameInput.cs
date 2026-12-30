using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.Scenes;
using Library;
using Shared.Rendering;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Client.Platform
{
    /// <summary>
    /// P4-5: what the game does with the window's input, whichever window it comes from (TargetForm, or the SDL window).
    /// Mouse events come in window pixels and leave in the scene's coordinates.
    /// </summary>
    public static class GameInput
    {
        /// <summary>Mac: ⌘ is held. Text boxes take it as Ctrl (⌘C/⌘V/⌘X/⌘A/⌘Z); game keys never see it.</summary>
        public static bool Command;
        public static void KeyDown(KeyEventArgs e)
        {
            CEnvir.Shift = e.Shift;
            CEnvir.Alt = e.Alt;
            CEnvir.Ctrl = e.Control;

            try
            {
                if (e.Alt && e.KeyCode == MirKeys.Enter)
                {
                    RenderingPipelineManager.ToggleFullScreen();
                    return;
                }

                if (DXTextBox.ActiveTextBox is { UsesOwnEditor: true } box)
                {
                    box.OwnKeyDown(e);
                    e.Handled = true;
                    return;
                }

                DXControl.ActiveScene?.OnKeyDown(e);
                e.Handled = true;
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
            }
        }

        public static void KeyUp(KeyEventArgs e)
        {
            CEnvir.Shift = e.Shift;
            CEnvir.Alt = e.Alt;
            CEnvir.Ctrl = e.Control;

            try
            {
                if (e.KeyCode == MirKeys.Pause || e.KeyCode == MirKeys.PrintScreen)
                    CreateScreenShot();

                if (DXTextBox.ActiveTextBox is { UsesOwnEditor: true } box)
                {
                    box.OwnKeyUp(e);
                    e.Handled = true;
                    return;
                }

                DXControl.ActiveScene?.OnKeyUp(e);
                e.Handled = true;
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
            }
        }

        public static void KeyPress(KeyPressEventArgs e)
        {
            try
            {
                if (DXTextBox.ActiveTextBox is { UsesOwnEditor: true } box)
                {
                    box.OwnKeyPress(e);
                    e.Handled = true;
                    return;
                }

                DXControl.ActiveScene?.OnKeyPress(e);
                e.Handled = true;
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
            }
        }

        /// <summary>Window pixels to the scene's coordinates (the scene is drawn stretched over the client area).</summary>
        public static MouseEventArgs ToScene(MouseEventArgs e, Size clientSize, float windowScale)
        {
            Size logicalSize = DXControl.ActiveScene?.Size ?? Config.GameSize;
            float scaleX = clientSize.Width > 0 ? logicalSize.Width / (float)clientSize.Width : 1F / windowScale;
            float scaleY = clientSize.Height > 0 ? logicalSize.Height / (float)clientSize.Height : 1F / windowScale;

            e = new MouseEventArgs(e.Button, e.Clicks, (int)Math.Floor(e.X * scaleX), (int)Math.Floor(e.Y * scaleY), e.Delta);
            if (DXControl.ActiveScene is GameScene game)
                e = game.ToUIMouseEventArgs(e);
            return e;
        }

        public static void MouseMove(MouseEventArgs e, Size clientSize, float windowScale)
        {
            e = ToScene(e, clientSize, windowScale);
            CEnvir.MouseLocation = e.Location;

            try
            {
                DXControl.ActiveScene?.OnMouseMove(e);
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
            }
        }

        public static void MouseDown(MouseEventArgs e, Size clientSize, float windowScale)
        {
            if (GameScene.Game != null && e.Button == MirMouseButtons.Right && (GameScene.Game.SelectedCell != null || GameScene.Game.CurrencyPickedUp != null))
            {
                GameScene.Game.SelectedCell = null;
                GameScene.Game.CurrencyPickedUp = null;
                return;
            }

            try
            {
                DXControl.ActiveScene?.OnMouseDown(ToScene(e, clientSize, windowScale));
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
            }
        }

        public static void MouseUp(MouseEventArgs e, Size clientSize, float windowScale)
        {
            if (GameScene.Game != null)
                GameScene.Game.MapControl.MapButtons &= ~e.Button;

            try
            {
                DXControl.ActiveScene?.OnMouseUp(ToScene(e, clientSize, windowScale));
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
            }
        }

        /// <summary>A click (and a double click: the game treats both as clicks, as before).</summary>
        public static void MouseClick(MouseEventArgs e, Size clientSize, float windowScale)
        {
            try
            {
                DXControl.ActiveScene?.OnMouseClick(ToScene(e, clientSize, windowScale));
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
            }
        }

        public static void MouseWheel(MouseEventArgs e, Size clientSize, float windowScale)
        {
            try
            {
                DXControl.ActiveScene?.OnMouseWheel(ToScene(e, clientSize, windowScale));
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
            }
        }

        /// <summary>Phase 10: a finger came down (window pixels): true when it pressed one of the phone's buttons.</summary>
        public static bool PhoneButton(long finger, Point at, Size clientSize, float windowScale)
        {
            try
            {
                if (DXControl.ActiveScene is not GameScene { PhoneButtons: not null } game) return false;
                if (game.PhoneButtons.Press(finger, ToScene(new MouseEventArgs(MirMouseButtons.None, 0, at.X, at.Y, 0), clientSize, windowScale).Location)) return true;
                // Only a touch of the map itself is a place to cast at, not one in a window.
                if (!Client.Scenes.Views.PhoneButtons.Covered(game, game.PhoneButtons, ToScene(new MouseEventArgs(MirMouseButtons.None, 0, at.X, at.Y, 0), clientSize, windowScale).Location))
                    game.PhoneButtons.MapTouched = CEnvir.Now;
                return false;
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
                return true;
            }
        }

        /// <summary>Phase 10: where a finger that came down at <paramref name="at"/> presses (window pixels; see <see cref="Client.Controls.FingerAim"/>).</summary>
        public static Point Aim(Point at, Size clientSize, float windowScale)
        {
            try
            {
                if (DXControl.ActiveScene is not { } scene) return at;
                Size ui = scene is GameScene game ? game.UISize : scene.Size;
                Point from = ToScene(new MouseEventArgs(MirMouseButtons.None, 0, at.X, at.Y, 0), clientSize, windowScale).Location;
                Point to = Client.Controls.FingerAim.At(scene, from, Client.Controls.FingerAim.Reach(ui));
                if (to == from || ui.Width <= 0 || ui.Height <= 0) return at;
                return new Point(at.X + (int)Math.Round((to.X - from.X) * clientSize.Width / (float)ui.Width), at.Y + (int)Math.Round((to.Y - from.Y) * clientSize.Height / (float)ui.Height));
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
                return at;
            }
        }

        /// <summary>Phase 10: what a finger dragged up or down from <paramref name="at"/> scrolls (window pixels), or null.</summary>
        public static Action<int> FingerScroll(Point at, Size clientSize, float windowScale)
        {
            Point From(int y) => ToScene(new MouseEventArgs(MirMouseButtons.None, 0, at.X, y, 0), clientSize, windowScale).Location;
            try
            {
                Point start = From(at.Y);
                Action<int> scroll = Client.Controls.FingerScroll.At(DXControl.MouseControl, start);
                return scroll == null ? null : moved => Logged(() => scroll(From(at.Y + moved).Y - start.Y));
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
                return null;
            }
        }

        /// <summary>Fingers are handled while the window reads its events: an error there would close the game.</summary>
        private static void Logged(Action action)
        {
            try { action(); }
            catch (Exception ex) { CEnvir.SaveException(ex); }
        }

        public static void PhoneButtonMove(long finger, Point at, Size clientSize, float windowScale) => Logged(() =>
            (DXControl.ActiveScene as GameScene)?.PhoneButtons?.Drag(finger, ToScene(new MouseEventArgs(MirMouseButtons.None, 0, at.X, at.Y, 0), clientSize, windowScale).Location));

        public static void PhoneButtonUp(long? finger) => Logged(() => (DXControl.ActiveScene as GameScene)?.PhoneButtons?.Release(finger));

        /// <summary>The window lost focus: release buttons and modifier keys, mute if background sound is off.</summary>
        public static void Deactivated()
        {
            if (GameScene.Game != null)
                GameScene.Game.MapControl.MapButtons = MirMouseButtons.None;

            CEnvir.Shift = false;
            CEnvir.Alt = false;
            CEnvir.Ctrl = false;
            Command = false;

            // A button let go over another program is never told to this one: the window being dragged stuck to the mouse.
            if (DXControl.FocusControl is not (null or DXTextBox)) DXControl.FocusControl = null;

            DXSoundManager.Audio?.SetWindowFocused(false);
        }

        public static void Activated()
        {
            DXSoundManager.Audio?.SetWindowFocused(true);
        }

        /// <summary>The player closes the window: in the game, ask first (the exit box). False keeps the window open.</summary>
        public static bool CloseRequested()
        {
            if (PlatformServices.Ending) return true;
            try
            {
                if (GameScene.Game != null && !GameScene.Game.ExitBox.Exiting)
                {
                    GameScene.Game.ExitBox.Visible = true;
                    return false;
                }
            }
            catch { }

            return true;
        }

        private static string ScreenshotText()
        {
            string text = $"Date: {CEnvir.Now.ToShortDateString()}{Environment.NewLine}";
            text += $"Time: {CEnvir.Now.TimeOfDay:hh\\:mm\\:ss}{Environment.NewLine}";
            if (GameScene.Game != null && MapObject.User != null)
                text += $"Player: {MapObject.User?.Name}{Environment.NewLine}";
            return text;
        }

        /// <summary>BGRA pixels → Screenshots/Image N.png, with the date, time and player in the corner as on Windows.</summary>
        public static string SaveScreenshot(byte[] pixels, System.Drawing.Size size, string stamp, string fontName, float fontPixels)
        {
            var info = new SkiaSharp.SKImageInfo(size.Width, size.Height, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque);
            using var bitmap = new SkiaSharp.SKBitmap(info);
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), Math.Min(pixels.Length, info.BytesSize));
            using (var canvas = new SkiaSharp.SKCanvas(bitmap))
            {
                var spec = new MirFontSpec(fontName, Math.Max(8F, fontPixels), false, false, false);
                var bounds = new System.Drawing.Rectangle(0, 0, size.Width, size.Height);
                using var black = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Black, IsAntialias = true };
                using var white = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.White, IsAntialias = true };
                foreach ((int dx, int dy) in new[] { (3, 33), (4, 32), (5, 33), (4, 34) })
                    SkiaText.DrawText(canvas, stamp, spec, new System.Drawing.Rectangle(dx, dy, size.Width, size.Height), black, MirTextFormat.Default);
                SkiaText.DrawText(canvas, stamp, spec, new System.Drawing.Rectangle(4, 33, size.Width, size.Height), white, MirTextFormat.Default);
            }

            string path = Path.Combine(Library.ConfigReader.ConfigBaseDirectory(AppContext.BaseDirectory), "Screenshots"); // next to the .app on a Mac
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
            string fileName = FreeScreenshotName(path);
            using (var image = SkiaSharp.SKImage.FromBitmap(bitmap))
            using (var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
            using (var file = File.Create(Path.Combine(path, fileName)))
                data.SaveTo(file);
            return fileName;
        }

        /// <summary>The next name that is free; counting the files gave a used one after one had been deleted.</summary>
        public static string FreeScreenshotName(string folder)
        {
            int count = Directory.GetFiles(folder, "*.png").Length;
            while (File.Exists(Path.Combine(folder, $"Image {count}.png"))) count++;
            return $"Image {count}.png";
        }

        public static void CreateScreenShot()
        {
#if !WINDOWS
            // macOS / Linux: no window capture; the renderer copies the next frame back and it is saved here.
            string stamp = ScreenshotText();
            Shared.Rendering.RenderingPipelineManager.CaptureNextFrame((pixels, size) =>
            {
                if (pixels == null)
                {
                    GameScene.Game?.ReceiveChat(CEnvir.Language.ScreenshotFailed, MessageType.System);
                    return;
                }
                string fileName = SaveScreenshot(pixels, size, stamp, Config.FontName,
                    CEnvir.FontSize(8F) * 96F / 72F * (CEnvir.Target?.TextRasterScale ?? 1F)); // the scale already counts Retina
                if (GameScene.Game != null)
                    GameScene.Game.ReceiveChat(string.Format(CEnvir.Language.ScreenshotSaved, fileName), MessageType.System);
            });
        }

#else
            Bitmap image = CEnvir.Target?.CaptureImage();
            if (image == null) return;

            using (Graphics graphics = Graphics.FromImage(image))
            {
                string text = $"Date: {CEnvir.Now.ToShortDateString()}{Environment.NewLine}";
                text += $"Time: {CEnvir.Now.TimeOfDay:hh\\:mm\\:ss}{Environment.NewLine}";
                if (GameScene.Game != null)
                    text += $"Player: {MapObject.User?.Name}{Environment.NewLine}";

                using (Font font = new Font(Config.FontName, CEnvir.FontSize(8F) * CEnvir.Target.TextRasterScale))
                {
                    graphics.DrawString(text, font, Brushes.Black, 3, 33);
                    graphics.DrawString(text, font, Brushes.Black, 4, 32);
                    graphics.DrawString(text, font, Brushes.Black, 5, 33);
                    graphics.DrawString(text, font, Brushes.Black, 4, 34);
                    graphics.DrawString(text, font, Brushes.White, 4, 33);
                }
            }

            string path = Path.Combine(AppContext.BaseDirectory, "Screenshots");
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);

            string fileName = FreeScreenshotName(path);

            image.Save(Path.Combine(path, fileName), ImageFormat.Png);
            image.Dispose();

            if (GameScene.Game != null)
                GameScene.Game.ReceiveChat(string.Format(CEnvir.Language.ScreenshotSaved, fileName), MessageType.System);
        }
#endif
    }
}
