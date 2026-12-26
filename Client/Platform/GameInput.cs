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

            if (e.KeyCode == MirKeys.Pause || e.KeyCode == MirKeys.PrintScreen)
                CreateScreenShot();

            try
            {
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

        /// <summary>The window lost focus: release buttons and modifier keys, mute if background sound is off.</summary>
        public static void Deactivated()
        {
            if (GameScene.Game != null)
                GameScene.Game.MapControl.MapButtons = MirMouseButtons.None;

            CEnvir.Shift = false;
            CEnvir.Alt = false;
            CEnvir.Ctrl = false;
            Command = false;

            DXSoundManager.Audio?.SetWindowFocused(false);
        }

        public static void Activated()
        {
            DXSoundManager.Audio?.SetWindowFocused(true);
        }

        /// <summary>The player closes the window: in the game, ask first (the exit box). False keeps the window open.</summary>
        public static bool CloseRequested()
        {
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

        public static void CreateScreenShot()
        {
#if !WINDOWS
            // P4-7: screenshots capture the Win32 window; on macOS / Linux they come later (read back the frame).
        }
#else
            Bitmap image = CEnvir.Target?.CaptureImage();
            if (image == null) return;

            using (Graphics graphics = Graphics.FromImage(image))
            {
                string text = $"Date: {CEnvir.Now.ToShortDateString()}{Environment.NewLine}";
                text += $"Time: {CEnvir.Now.TimeOfDay:hh\\:mm\\:ss}{Environment.NewLine}";
                if (GameScene.Game != null)
                    text += $"Player: {MapObject.User.Name}{Environment.NewLine}";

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

            int count = Directory.GetFiles(path, "*.png").Length;
            string fileName = $"Image {count}.png";

            image.Save(Path.Combine(path, fileName), ImageFormat.Png);
            image.Dispose();

            if (GameScene.Game != null)
                GameScene.Game.ReceiveChat(string.Format(CEnvir.Language.ScreenshotSaved, fileName), MessageType.System);
        }
#endif
    }
}
