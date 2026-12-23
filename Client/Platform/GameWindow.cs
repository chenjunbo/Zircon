using System.Drawing;

namespace Client.Platform
{
    /// <summary>
    /// P4-1: what the game asks of its window, without naming WinForms. The Windows build implements it with TargetForm;
    /// a later backend (Silk.NET, P4-5) implements the same interface.
    /// </summary>
    public interface IGameWindow
    {
        string Title { get; set; }
        Size ClientSize { get; }
        void Close();
        /// <summary>Window size as a multiple of the game's size (1 in full screen / borderless).</summary>
        float WindowScale { get; }
        /// <summary>The in-game interface scale (1 outside the game scene).</summary>
        float UIScale { get; }
        /// <summary>WindowScale × UIScale: the pixel scale text is drawn at.</summary>
        float TextRasterScale { get; }
        /// <summary>Sizes the window for a game area of <paramref name="size"/> at the current window scale.</summary>
        void SetLogicalClientSize(Size size);
        void ApplyWindowScale();
        void ApplyUIScale(float previousScale);
        /// <summary>Pauses / resumes window layout while a control is dragged (no-op where the window has no native children).</summary>
        void SuspendLayout();
        void ResumeLayout();
        /// <summary>Shows <paramref name="cursor"/>: until the mouse moves on (<paramref name="persistent"/> false) or until changed.</summary>
        void ShowCursor(MirCursor cursor, bool persistent);
    }

    /// <summary>The services of the running platform.</summary>
    public static class PlatformServices
    {
        public static IGameWindow Window { get; set; }

        /// <summary>Two clicks closer than this (ms) are a double click; the Windows build reads the system setting.</summary>
        public static int DoubleClickTime { get; set; } = 500;

        /// <summary>The mouse wheel's step (one notch), as in WinForms / Win32.</summary>
        public const int WheelDelta = 120;
    }
}
