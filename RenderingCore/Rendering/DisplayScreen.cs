using System;
using System.Drawing;
using System.Linq;

namespace Shared.Rendering
{
    /// <summary>
    /// P4-5: a display (monitor), in place of WinForms' Screen so that the rendering code does not need WinForms. The list
    /// comes from <see cref="Provider"/>: WinForms on Windows (the default), the Silk.NET window's monitors elsewhere.
    /// </summary>
    public sealed class DisplayScreen : IEquatable<DisplayScreen>
    {
        public DisplayScreen(string deviceName, Rectangle bounds, Rectangle workingArea, bool primary)
        {
            DeviceName = deviceName ?? "";
            Bounds = bounds;
            WorkingArea = workingArea;
            Primary = primary;
        }

        /// <summary>The system's name for the display (Windows: \\.\DISPLAY1); Config.DefaultMonitor stores it.</summary>
        public string DeviceName { get; }
        /// <summary>Where the display is on the desktop, in pixels.</summary>
        public Rectangle Bounds { get; }
        /// <summary>The part of it that windows use (without the task bar or dock).</summary>
        public Rectangle WorkingArea { get; }
        public bool Primary { get; }

        /// <summary>The displays, primary first or in the system's order. Replace it to take them from another windowing system.</summary>
        public static Func<DisplayScreen[]> Provider { get; set; } = FromWinForms;
        /// <summary>The display holding most of a window (by its Win32 handle). Replace it with <see cref="Provider"/>.</summary>
        public static Func<IntPtr, DisplayScreen> HandleProvider { get; set; } = FromWinFormsHandle;

        public static DisplayScreen[] AllScreens
        {
            get
            {
                DisplayScreen[] screens = Provider?.Invoke();
                return screens is { Length: > 0 } ? screens : new[] { new DisplayScreen("", new Rectangle(0, 0, 1024, 768), new Rectangle(0, 0, 1024, 768), true) };
            }
        }

        public static DisplayScreen PrimaryScreen
        {
            get
            {
                DisplayScreen[] screens = AllScreens;
                return screens.FirstOrDefault(x => x.Primary) ?? screens[0];
            }
        }

        public static DisplayScreen FromHandle(IntPtr handle) => HandleProvider?.Invoke(handle) ?? PrimaryScreen;

        private static DisplayScreen[] FromWinForms()
        {
#if !WINDOWS
            return Array.Empty<DisplayScreen>();
        }

        private static DisplayScreen FromWinFormsHandle(IntPtr handle) => null;
#else
            if (!OperatingSystem.IsWindows()) return Array.Empty<DisplayScreen>();
            return System.Windows.Forms.Screen.AllScreens.Select(From).ToArray();
        }

        private static DisplayScreen FromWinFormsHandle(IntPtr handle)
        {
            if (!OperatingSystem.IsWindows()) return null;
            return From(System.Windows.Forms.Screen.FromHandle(handle));
        }

        private static DisplayScreen From(System.Windows.Forms.Screen screen) =>
            new(screen.DeviceName, screen.Bounds, screen.WorkingArea, screen.Primary);
#endif

        public bool Equals(DisplayScreen other) =>
            other != null && string.Equals(DeviceName, other.DeviceName, StringComparison.OrdinalIgnoreCase) && Bounds == other.Bounds;

        public override bool Equals(object obj) => Equals(obj as DisplayScreen);
        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(DeviceName);
        public override string ToString() => $"{DeviceName} {Bounds}{(Primary ? " primary" : "")}";
    }
}
