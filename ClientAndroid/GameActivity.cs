using Android.App;
using Android.Content.PM;
using Android.Views;
using Client.Envir;
using Silk.NET.Windowing.Sdl.Android;
using System;

namespace Client.Phone
{
    /// <summary>Phase 10: the game itself, in SDL's Android activity (its surface, touch and keyboard events).</summary>
    [Activity(Label = "Zircon", ScreenOrientation = ScreenOrientation.SensorLandscape, LaunchMode = LaunchMode.SingleInstance,
        WindowSoftInputMode = SoftInput.AdjustPan, // the keyboard moves the picture up to the box being typed in
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.Keyboard
            | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density)]
    public class GameActivity : SilkActivity
    {
        protected override void OnCreate(Android.OS.Bundle state)
        {
            LaunchActivity.UseDataFolder(this);
            base.OnCreate(state);
            Window?.AddFlags(WindowManagerFlags.KeepScreenOn | WindowManagerFlags.Fullscreen);
        }

        /// <summary>SDL calls this on its own thread once the surface is there.</summary>
        protected override void OnRun()
        {
            Client.Platform.PlatformServices.ProgramFile = PackageCodePath;
            Client.Platform.AudioSettings.PhoneDevice = () => new AndroidAudio();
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
