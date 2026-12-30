using System;
using System.Drawing;

namespace Client.Platform
{
    /// <summary>P4-9: the scale text is rasterised at, so it is drawn at the screen's own pixels.</summary>
    public static class WindowScaling
    {
        public const float MaxTextScale = 4F;

        /// <summary>
        /// Windowed: the window scale. Full screen / borderless: the window covers the screen while the frame is laid
        /// out at the game size, so everything is stretched by client ÷ game size; text is rasterised at the smaller of
        /// the two stretch factors (before, it was drawn at 1 and enlarged 2–3 times, which made it blurry; the smaller
        /// factor keeps text inside its box, the native input box included, when the screen's shape differs from the game's).
        /// </summary>
        /// <param name="pixelRatio">Pixels per window point (2 on a Retina Mac, 3 on an iPhone, whose window has fewer points than the game).</param>
        public static float TextScale(float windowScale, bool fullScreen, Size clientSize, Size gameSize, float pixelRatio = 1F)
        {
            if (!fullScreen || clientSize.Width <= 0 || clientSize.Height <= 0 || gameSize.Width <= 0 || gameSize.Height <= 0)
                return windowScale * pixelRatio;
            float stretch = Math.Min(clientSize.Width / (float)gameSize.Width, clientSize.Height / (float)gameSize.Height);
            return Math.Clamp(stretch * pixelRatio, 1F, MaxTextScale * pixelRatio);
        }

        /// <summary>
        /// Phase 10: the game size on a phone: the interface's smallest layout stretched to the screen's shape, so words and
        /// buttons are as big as the glass allows (the interface scale enlarges them further).
        /// </summary>
        public static Size PhoneGameSize(Size screen)
        {
            int wide = Math.Max(screen.Width, screen.Height), high = Math.Min(screen.Width, screen.Height);
            if (high <= 0) return new Size(1024, 768);
            double aspect = wide / (double)high;
            return aspect >= 1024 / 768.0 ? new Size((int)Math.Round(768 * aspect), 768) : new Size(1024, (int)Math.Round(1024 / aspect));
        }

        /// <summary>
        /// Phase 10: the interface scale (percent) a phone starts with. Its glass is small, so words are made as big as the
        /// interface allows: its widest part (the main bar, 1024) and its highest windows (560) must still fit.
        /// </summary>
        public static int PhoneUIScale(Size gameSize) =>
            Math.Clamp((int)Math.Min(gameSize.Width * 100L / 1024, gameSize.Height * 100L / 560), 100, 300);

        /// <summary>
        /// Decision 22 (P4-9): the game size to use in full screen, shaped like the desktop (<paramref name="desktop"/>,
        /// physical pixels) so the frame is not stretched out of shape. Full screen switches the display to the game size
        /// (times <paramref name="monitorScale"/> for the pipelines that size the game in logical pixels), so the result is
        /// one of <paramref name="physicalModes"/> of the desktop's shape: the one whose game height is nearest the chosen
        /// one (the larger on a tie). Keeps <paramref name="chosen"/> when it already has the desktop's shape or no such
        /// mode fits, and never goes below 1024x768 (the interface's smallest layout).
        /// </summary>
        public static Size MatchScreenAspect(Size chosen, Size desktop, System.Collections.Generic.IEnumerable<Size> physicalModes, float monitorScale)
        {
            if (chosen.Width <= 0 || chosen.Height <= 0 || desktop.Width <= 0 || desktop.Height <= 0)
                return chosen;
            double aspect = desktop.Width / (double)desktop.Height;
            bool Same(Size s) => s.Width > 0 && s.Height > 0 && Math.Abs(s.Width / (double)s.Height - aspect) <= aspect * 0.01;
            if (Same(chosen))
                return chosen;
            if (!(monitorScale > 0F) || !float.IsFinite(monitorScale))
                monitorScale = 1F;

            // The game size whose physical size (rounded as RenderingHostSettings.ScaleToPhysical does) is the mode exactly.
            int Logical(int physical)
            {
                int guess = (int)Math.Round(physical / monitorScale);
                foreach (int candidate in new[] { guess, guess - 1, guess + 1 })
                    if ((int)Math.Round(candidate * monitorScale) == physical)
                        return candidate;
                return -1;
            }

            Size best = Size.Empty;
            foreach (Size mode in physicalModes ?? System.Array.Empty<Size>())
            {
                if (!Same(mode)) continue;
                Size logical = new Size(Logical(mode.Width), Logical(mode.Height));
                if (logical.Width < 1024 || logical.Height < 768) continue;
                int distance = Math.Abs(logical.Height - chosen.Height), bestDistance = Math.Abs(best.Height - chosen.Height);
                if (best.IsEmpty || distance < bestDistance || (distance == bestDistance && logical.Height > best.Height))
                    best = logical;
            }
            return best.IsEmpty ? chosen : best;
        }
    }

    /// <summary>
    /// P4-1: what the game asks of its window, without naming WinForms. The Windows build implements it with TargetForm;
    /// a later backend (Silk.NET, P4-5) implements the same interface.
    /// </summary>
    public interface IGameWindow
    {
        string Title { get; set; }
        Size ClientSize { get; }
        /// <summary>Minimized or hidden, where the size does not say so (SDL): drawing is skipped, the game goes on.</summary>
        bool Minimized => false;
        void Close();
        /// <summary>Window size as a multiple of the game's size (1 in full screen / borderless).</summary>
        float WindowScale { get; }
        /// <summary>The in-game interface scale (1 outside the game scene).</summary>
        float UIScale { get; }
        /// <summary>WindowScale × UIScale: the pixel scale text is drawn at.</summary>
        float TextRasterScale { get; }
        /// <summary>Pixels of the drawing surface per window point: 2 on a Retina Mac, else 1.</summary>
        float PixelRatio => 1F;
        /// <summary>Sizes the window for a game area of <paramref name="size"/> at the current window scale.</summary>
        void SetLogicalClientSize(Size size);
        void ApplyWindowScale();
        void ApplyUIScale(float previousScale);
        /// <summary>Pauses / resumes window layout while a control is dragged (no-op where the window has no native children).</summary>
        void SuspendLayout();
        void ResumeLayout();
        /// <summary>
        /// P4-3: a text box of the client's own editor has focus: let the system's input method (Chinese IME) compose text
        /// into this window; committed text arrives as key presses. Stop when no such box has focus, so game keys are keys.
        /// </summary>
        void StartTextInput();
        void StopTextInput();
        /// <summary>Where the caret is (window pixels): the IME shows its candidates there.</summary>
        void SetTextInputArea(Rectangle area);
        /// <summary>P4-5: the window's Win32 handle (HWND), IntPtr.Zero when it is not a Win32 window.</summary>
        System.IntPtr NativeHandle { get; }
        /// <summary>The window's picture (screenshots); null when the window cannot be captured.</summary>
#if WINDOWS
        Bitmap CaptureImage();
#endif
        /// <summary>Shows <paramref name="cursor"/>: until the mouse moves on (<paramref name="persistent"/> false) or until changed.</summary>
        void ShowCursor(MirCursor cursor, bool persistent);
    }

    /// <summary>The services of the running platform.</summary>
    public static class PlatformServices
    {
        public static IGameWindow Window { get; set; }

        /// <summary>
        /// Phase 10: the file whose hash is this client's version: on Android the installed package (its program files have no
        /// path of their own). null: the game's assembly.
        /// </summary>
        public static string ProgramFile { get; set; }

        /// <summary>Phase 10: how much memory pictures may take on a phone with <paramref name="total"/> bytes.</summary>
        public static long PhoneTextureMemory(long total) => System.Math.Clamp(total / 10, 256L << 20, 1024L << 20);

        /// <summary>Phase 10: a phone's touch screen as the mouse; null on computers.</summary>
        public static TouchInput Touch { get; set; }

        /// <summary>Phase 10: the part of the screen's width at its right edge that a notch or round corners take (iPhone); null: none.</summary>
        public static System.Func<float> RightEdge { get; set; }
        /// <summary>Phase 10: whether the phone's keyboard covers the lower part of the screen now; null: there is none.</summary>
        public static System.Func<bool> KeyboardShown { get; set; }

        /// <summary>The same at its left edge.</summary>
        public static System.Func<float> LeftEdge { get; set; }

        /// <summary>Phase 10: the system is taking the game's screen away for good: the game ends without asking.</summary>
        public static volatile bool Ending;

        /// <summary>The system clipboard (text).</summary>
        public static IClipboardText Clipboard { get; set; }

        /// <summary>
        /// P4-3: text boxes use the client's own editor (drawn by the game, any OS) instead of the native WinForms box.
        /// Config [Graphics] TextInput = Native (default on Windows) or Own (always off Windows).
        /// </summary>
        public static bool OwnTextEditor { get; set; } = !System.OperatingSystem.IsWindows();

        public static bool ParseOwnTextEditor(string value) =>
            !System.OperatingSystem.IsWindows() || string.Equals(value?.Trim(), "Own", System.StringComparison.OrdinalIgnoreCase);

        /// <summary>P4-5: Config [Graphics] Window: "SDL" uses the SDL window; off Windows it is always SDL.</summary>
        public static bool ParseSdlWindow(string value) =>
            !System.OperatingSystem.IsWindows() || string.Equals(value?.Trim(), "SDL", System.StringComparison.OrdinalIgnoreCase);

        /// <summary>Two clicks closer than this (ms) are a double click; the Windows build reads the system setting.</summary>
        public static int DoubleClickTime { get; set; } = 500;

        /// <summary>The mouse wheel's step (one notch), as in WinForms / Win32.</summary>
        public const int WheelDelta = 120;
    }
}
