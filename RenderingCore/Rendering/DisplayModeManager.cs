using System;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Shared.Rendering
{
    internal sealed class DisplayModeManager
    {
        private const int EnumCurrentSettings = -1;
        private const int CdsFullscreen = 0x00000004;
        private const int DispChangeSuccessful = 0;
        private const int DmPelsWidth = 0x00080000;
        private const int DmPelsHeight = 0x00100000;

        private bool _changed;
        private string _deviceName;
        private Size _size;

        public bool IsActive(DisplayScreen screen, Size size)
        {
            return screen != null &&
                   _changed &&
                   string.Equals(_deviceName, screen.DeviceName, StringComparison.OrdinalIgnoreCase) &&
                   _size == size;
        }

        public bool Apply(DisplayScreen screen, Size size)
        {
            if (screen == null)
                return false;

            // P4-7: off Windows the display keeps its mode; full screen is the window covering the display.
            if (!OperatingSystem.IsWindows())
                return true;

            string deviceName = screen.DeviceName;

            if (IsActive(screen, size))
                return true;

            Restore();

            if (!TryGetMode(deviceName, size, out DevMode mode))
                return false;

            mode.dmFields = DmPelsWidth | DmPelsHeight;

            Size desktop = GetDesktopSize(screen);
            int result = ChangeDisplaySettingsEx(deviceName, ref mode, IntPtr.Zero, CdsFullscreen, IntPtr.Zero);
            if (result != DispChangeSuccessful)
                return false;

            DesktopBefore[deviceName] = desktop;
            _changed = true;
            _deviceName = deviceName;
            _size = size;
            return true;
        }

        /// <summary>Puts the display back in its desktop mode; true when a mode had been changed (the monitors moved).</summary>
        public bool Restore()
        {
            if (!_changed || !OperatingSystem.IsWindows())
                return false;

            ChangeDisplaySettingsEx(_deviceName, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
            _changed = false;
            DesktopBefore.TryRemove(_deviceName, out _);
            _deviceName = null;
            _size = Size.Empty;
            return true;
        }

        public static Rectangle GetBounds(DisplayScreen screen)
        {
            if (screen == null)
                return Rectangle.Empty;

            return GetBounds(screen.DeviceName, screen.Bounds);
        }

        public static Rectangle GetBounds(string deviceName, Rectangle fallbackBounds)
        {
            if (string.IsNullOrWhiteSpace(deviceName) || !OperatingSystem.IsWindows())
                return fallbackBounds;

            DevMode mode = CreateDevMode();
            if (!EnumDisplaySettings(deviceName, EnumCurrentSettings, ref mode))
                return fallbackBounds;

            return new Rectangle(mode.dmPositionX, mode.dmPositionY, (int)mode.dmPelsWidth, (int)mode.dmPelsHeight);
        }

        /// <summary>The desktop size of each display this game has put in another mode.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Size> DesktopBefore = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The display's desktop mode, also while this game has it in a full-screen mode. Not the mode Windows has saved
        /// under the display's name: with two monitors the saved ones can be swapped (a portrait second monitor's size was
        /// then taken for the main one's).</summary>
        public static Size GetDesktopSize(DisplayScreen screen)
        {
            if (screen == null)
                return Size.Empty;

            if (!OperatingSystem.IsWindows())
            {
                Size desktop = SdlRenderWindow.DesktopSize(screen);
                return desktop.IsEmpty ? screen.Bounds.Size : desktop;
            }

            if (!string.IsNullOrWhiteSpace(screen.DeviceName) && DesktopBefore.TryGetValue(screen.DeviceName, out Size before))
                return before;

            return GetBounds(screen).Size;
        }

        /// <summary>Every display mode of <paramref name="screen"/>, in pixels.</summary>
        public static List<Size> GetModeSizes(DisplayScreen screen)
        {
            List<Size> sizes = new List<Size>();
            if (screen == null || string.IsNullOrWhiteSpace(screen.DeviceName))
                return sizes;

            if (!OperatingSystem.IsWindows())
                return SdlRenderWindow.DisplayModes(screen);

            for (int modeIndex = 0; ; modeIndex++)
            {
                DevMode mode = CreateDevMode();
                if (!EnumDisplaySettings(screen.DeviceName, modeIndex, ref mode))
                    break;

                Size size = new Size((int)mode.dmPelsWidth, (int)mode.dmPelsHeight);
                if (!sizes.Contains(size))
                    sizes.Add(size);
            }

            return sizes;
        }

        public static DisplayScreen GetScreenByDeviceName(string deviceName, DisplayScreen fallbackScreen)
        {
            foreach (DisplayScreen screen in DisplayScreen.AllScreens)
            {
                if (string.Equals(screen.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
                    return screen;
            }

            return fallbackScreen ?? DisplayScreen.PrimaryScreen;
        }

        public static List<Size> GetSupportedSizes(DisplayScreen screen, Size minimumSize, Size configuredSize)
        {
            List<Size> sizes = new List<Size>();

            if (screen != null && !OperatingSystem.IsWindows())
            {
                foreach (Size size in SdlRenderWindow.DisplayModes(screen))
                    if (size.Width >= minimumSize.Width && size.Height >= minimumSize.Height && !sizes.Contains(size))
                        sizes.Add(size);
            }
            else if (screen != null)
            {
                for (int modeIndex = 0; ; modeIndex++)
                {
                    DevMode mode = CreateDevMode();
                    if (!EnumDisplaySettings(screen.DeviceName, modeIndex, ref mode))
                        break;

                    Size size = new Size((int)mode.dmPelsWidth, (int)mode.dmPelsHeight);
                    if (size.Width < minimumSize.Width || size.Height < minimumSize.Height)
                        continue;

                    if (!sizes.Contains(size))
                        sizes.Add(size);
                }
            }

            if (sizes.Count == 0)
            {
                foreach (DisplayScreen fallbackScreen in DisplayScreen.AllScreens)
                {
                    Size size = fallbackScreen.Bounds.Size;
                    if (size.Width >= minimumSize.Width && size.Height >= minimumSize.Height && !sizes.Contains(size))
                        sizes.Add(size);
                }
            }

            // A portrait (rotated) monitor only has modes taller than wide (1200×1600...), which the game is not made for:
            // offer the usual landscape game sizes that fit on it instead (full screen then covers the monitor at its
            // own mode). Only when none fits are its own modes kept.
            if (configuredSize.Height > configuredSize.Width)
            {
                List<Size> landscape = LandscapeSizes
                    .Where(x => x.Width <= configuredSize.Width && x.Height <= configuredSize.Height && x.Width >= minimumSize.Width && x.Height >= minimumSize.Height)
                    .ToList();
                if (landscape.Count > 0)
                    return landscape;
            }

            if (!sizes.Contains(configuredSize))
                sizes.Add(configuredSize);
            AddUsualSizes(sizes, minimumSize, configuredSize);

            sizes.Sort((s1, s2) => (s1.Width * s1.Height).CompareTo(s2.Width * s2.Height));
            return sizes;
        }

        /// <summary>
        /// Remote desktop reports one mode, the size of its own window: the game was forced to that size (the player's was
        /// overwritten) and no other could be chosen. A window can have any size that fits, so the usual ones are offered.
        /// </summary>
        public static void AddUsualSizes(List<Size> sizes, Size minimumSize, Size desktop)
        {
            if (sizes.Count > 1) return;
            foreach (Size size in LandscapeSizes)
                if (size.Width <= desktop.Width && size.Height <= desktop.Height && size.Width >= minimumSize.Width && size.Height >= minimumSize.Height && !sizes.Contains(size))
                    sizes.Add(size);
        }

        /// <summary>Usual landscape game sizes, smallest first (for a portrait monitor or a remote desktop).</summary>
        public static readonly Size[] LandscapeSizes =
        [
            new(800, 600), new(1024, 768), new(1152, 864), new(1280, 720), new(1280, 800), new(1280, 960), new(1280, 1024),
            new(1366, 768), new(1440, 900), new(1600, 900), new(1600, 1200), new(1680, 1050), new(1920, 1080), new(1920, 1200),
            new(2560, 1440), new(2560, 1600), new(3840, 2160),
        ];

        private static bool TryGetMode(string deviceName, Size size, out DevMode displayMode)
        {
            for (int modeIndex = 0; ; modeIndex++)
            {
                DevMode mode = CreateDevMode();
                if (!EnumDisplaySettings(deviceName, modeIndex, ref mode))
                    break;

                if (mode.dmPelsWidth != (uint)size.Width || mode.dmPelsHeight != (uint)size.Height)
                    continue;

                displayMode = mode;
                return true;
            }

            displayMode = default;
            return false;
        }

        private static DevMode CreateDevMode()
        {
            return new DevMode { dmSize = (ushort)Marshal.SizeOf<DevMode>() };
        }

        [DllImport("User32.dll", CharSet = CharSet.Auto)]
        private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DevMode devMode);

        [DllImport("User32.dll", CharSet = CharSet.Auto)]
        private static extern int ChangeDisplaySettingsEx(string deviceName, ref DevMode devMode, IntPtr hwnd, int flags, IntPtr lParam);

        [DllImport("User32.dll", CharSet = CharSet.Auto)]
        private static extern int ChangeDisplaySettingsEx(string deviceName, IntPtr devMode, IntPtr hwnd, int flags, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public ushort dmSpecVersion;
            public ushort dmDriverVersion;
            public ushort dmSize;
            public ushort dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public uint dmDisplayOrientation;
            public uint dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel;
            public uint dmPelsWidth;
            public uint dmPelsHeight;
            public uint dmDisplayFlags;
            public uint dmDisplayFrequency;
            public uint dmICMMethod;
            public uint dmICMIntent;
            public uint dmMediaType;
            public uint dmDitherType;
            public uint dmReserved1;
            public uint dmReserved2;
            public uint dmPanningWidth;
            public uint dmPanningHeight;
        }
    }
}
