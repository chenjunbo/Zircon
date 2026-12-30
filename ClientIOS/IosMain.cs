using Client.Envir;
using Client.Platform;
using Foundation;
using Library;
using Silk.NET.Windowing.Sdl.iOS;
using System;
using System.IO;
using UIKit;

namespace Client.Phone
{
    /// <summary>
    /// Phase 10: the iPhone / iPad program. SDL owns the app and calls <see cref="Run"/> on the main thread once it has started:
    /// first the start screen, then the game in SDL's window.
    /// </summary>
    public static class IosMain
    {
        public static void Main(string[] args)
        {
            SilkMobile.RunApp(args, Run);
        }

        private static void Run(string[] args)
        {
            string folder = NSSearchPath.GetDirectories(NSSearchPathDirectory.DocumentDirectory, NSSearchPathDomain.User)[0];
            ConfigReader.DataFolder = folder;
            Directory.SetCurrentDirectory(folder);

            StartScreen.Show(folder);

            PlatformServices.ProgramFile = Path.Combine(NSBundle.MainBundle.BundlePath, "ZirconIOS.dll");
            AudioSettings.PhoneDevice = () => new IosAudio();
            static float Edge(Func<UIEdgeInsets, nfloat> side)
            {
                foreach (UIWindow window in UIApplication.SharedApplication.Windows)
                    if (window.IsKeyWindow && window.Bounds.Width > 0) return (float)(side(window.SafeAreaInsets) / window.Bounds.Width);
                return 0F;
            }
            PlatformServices.RightEdge = () => Edge(insets => insets.Right);
            bool keyboard = false;
            UIKeyboard.Notifications.ObserveDidShow((_, _) => keyboard = true);
            UIKeyboard.Notifications.ObserveWillHide((_, _) => keyboard = false);
            PlatformServices.KeyboardShown = () => keyboard;
            PlatformServices.LeftEdge = () => Edge(insets => insets.Left);
            UIApplication.SharedApplication.IdleTimerDisabled = true;
            try { Program.Main(Array.Empty<string>()); }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                try { ClientLog.Write("The game ended with an error: " + ex); } catch { }
            }
            Environment.Exit(0); // SDL and the game keep state in statics: every start is a fresh process
        }
    }
}
