using Android.App;
using Android.Content.PM;
using Android.Views;
using Client.Envir;
using Silk.NET.Windowing.Sdl.Android;
using System;

namespace Client.Phone
{
    /// <summary>Phase 10: the game itself, in SDL's Android activity (its surface, touch and keyboard events).</summary>
    [Activity(Label = "Zircon", Theme = "@android:style/Theme.DeviceDefault.NoActionBar.Fullscreen", ScreenOrientation = ScreenOrientation.SensorLandscape, LaunchMode = LaunchMode.SingleInstance,
        WindowSoftInputMode = SoftInput.AdjustPan, // the keyboard moves the picture up to the box being typed in
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.Keyboard
            | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density
            | ConfigChanges.SmallestScreenSize | ConfigChanges.Locale | ConfigChanges.LayoutDirection | ConfigChanges.FontScale)]
    public class GameActivity : SilkActivity
    {
        /// <summary>The game is on: its icon must bring it back, not open the start page over it.</summary>
        public static bool Running { get; private set; }

        /// <summary>SDL waits here for the game to end: it must not stop to ask.</summary>
        protected override void OnDestroy()
        {
            Client.Platform.PlatformServices.Ending = true;
            base.OnDestroy();
            Running = false;
        }

        protected override void OnCreate(Android.OS.Bundle state)
        {
            Running = true;
            Client.Platform.PlatformServices.Ending = false;
            LaunchActivity.UseDataFolder(this);
            base.OnCreate(state);
            Window?.AddFlags(WindowManagerFlags.KeepScreenOn | WindowManagerFlags.Fullscreen);
        }

        /// <summary>How much of the picture's width a camera hole takes on the right or the left (none where the system keeps the game beside it).</summary>
        private float Cutout(bool right)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(28) || Window?.DecorView is not { Width: > 0 } view) return 0F;
            var cutout = view.RootWindowInsets?.DisplayCutout;
            return cutout == null ? 0F : (right ? cutout.SafeInsetRight : cutout.SafeInsetLeft) / (float)view.Width;
        }

        private (float Left, float Right) _edges;
        private long _edgesAt = -1000;
        /// <summary>Asked every frame; the system is asked twice a second.</summary>
        private (float Left, float Right) Edges()
        {
            if (System.Environment.TickCount64 - _edgesAt < 500) return _edges;
            _edgesAt = System.Environment.TickCount64;
            return _edges = (Cutout(right: false), Cutout(right: true));
        }

        /// <summary>The system keeps less of the window visible while its keyboard is there (a computer's keyboard covers nothing).</summary>
        private bool KeyboardShown()
        {
            if (Window?.DecorView is not { Height: > 0 } view) return false;
            using var seen = new Android.Graphics.Rect();
            view.GetWindowVisibleDisplayFrame(seen);
            return seen.Bottom > 0 && seen.Bottom < view.Height * 0.8F;
        }

        /// <summary>SDL calls this on its own thread once the surface is there.</summary>
        protected override void OnRun()
        {
            Client.Platform.PlatformServices.ProgramFile = PackageCodePath;
            Client.Platform.AudioSettings.PhoneDevice = () => new AndroidAudio();
            Client.Platform.PlatformServices.RightEdge = () => Edges().Right;
            Client.Platform.PlatformServices.KeyboardShown = KeyboardShown;
            Client.Platform.PlatformServices.LeftEdge = () => Edges().Left;
            try { Program.Main(Array.Empty<string>()); }
            catch (Exception ex)
            {
                Android.Util.Log.Error("Zircon", ex.ToString());
                try { ClientLog.Write("The game ended with an error: " + ex); } catch { }
            }
            Java.Lang.JavaSystem.Exit(0); // SDL and the game keep state in statics: every start is a fresh process
        }
    }
}
