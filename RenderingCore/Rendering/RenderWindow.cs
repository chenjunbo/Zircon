using System;
using System.Drawing;
using System.Runtime.InteropServices;
#if WINDOWS
using System.Windows.Forms;
#endif

namespace Shared.Rendering
{
    /// <summary>How the game window is framed.</summary>
    public enum RenderWindowFrame
    {
        /// <summary>A fixed-size window with an icon and a title bar.</summary>
        FixedSingle,
        /// <summary>A fixed-size window without an icon.</summary>
        FixedDialog,
        /// <summary>No frame (full screen and borderless).</summary>
        None,
    }

    /// <summary>
    /// P4-5: the window the game draws into, as the Silk pipelines use it (the SharpDX pipelines still take a WinForms
    /// form). Implemented by a WinForms form (Windows) and by a Silk.NET window (any OS).
    /// </summary>
    /// <summary>
    /// P4-6: a window that makes its own Vulkan surface (SDL: Win32, Metal through MoltenVK, X11/Wayland), so the Vulkan
    /// pipeline needs no window system of its own. Without it the pipeline uses the window's Win32 handle (Windows only).
    /// </summary>
    public interface IVulkanSurfaceSource
    {
        /// <summary>False when the window was made without Vulkan support (the pipeline then falls back to the handle).</summary>
        bool CanCreateVulkanSurface { get; }

        /// <summary>The instance extensions the surface needs (VK_KHR_surface and the platform's one).</summary>
        string[] GetVulkanInstanceExtensions();

        /// <summary>Makes a surface for this window on the given VkInstance; returns the VkSurfaceKHR handle.</summary>
        ulong CreateVulkanSurface(IntPtr instance);

        /// <summary>
        /// The surface's size in pixels. On a Retina Mac this is twice <see cref="IRenderWindow.ClientSize"/> (which is in
        /// points): drawing at the pixel size keeps text sharp instead of the system enlarging a half-size picture.
        /// </summary>
        Size DrawableSize { get; }
    }

    public interface IRenderWindow
    {
        /// <summary>The Win32 window handle (HWND); IntPtr.Zero when the window is not a Win32 window.</summary>
        IntPtr Handle { get; }
        bool IsHandleCreated { get; }
        bool IsDisposed { get; }
        /// <summary>A top-level window: the pipelines may frame, move and size it (not a control inside another window).</summary>
        bool IsTopLevel { get; }
        Size ClientSize { get; set; }
        /// <summary>The outer bounds, in screen pixels (setting them places the window there).</summary>
        Rectangle Bounds { get; set; }
        Point Location { get; set; }
        int Width { get; }
        int Height { get; }
        RenderWindowFrame Frame { set; }
        bool ControlBox { set; }
        bool MaximizeBox { set; }
        bool TopMost { set; }
        /// <summary>Runs <paramref name="action"/> on the window's thread, later.</summary>
        void BeginInvoke(Action action);
        /// <summary>
        /// Shows the window and runs it until it closes: <paramref name="frame"/> whenever no window messages are waiting
        /// (one game frame each time), <paramref name="shown"/> once when the window first shows.
        /// </summary>
        void Run(Action frame, Action shown);
    }

#if WINDOWS
    /// <summary>The game window as a WinForms form (or control), as before P4-5.</summary>
    public sealed class WinFormsRenderWindow : IRenderWindow
    {
        public WinFormsRenderWindow(Control control)
        {
            Control = control ?? throw new ArgumentNullException(nameof(control));
        }

        public Control Control { get; }
        public Form Form => Control as Form;

        public IntPtr Handle => Control.Handle;
        public bool IsHandleCreated => Control.IsHandleCreated;
        public bool IsDisposed => Control.IsDisposed;
        public bool IsTopLevel => Control is Form;
        public Size ClientSize { get => Control.ClientSize; set => Control.ClientSize = value; }
        public int Width => Control.Width;
        public int Height => Control.Height;

        public Rectangle Bounds
        {
            get => Control.Bounds;
            set
            {
                if (Form != null) Form.StartPosition = FormStartPosition.Manual;
                Control.Bounds = value;
            }
        }

        public Point Location
        {
            get => Control.Location;
            set
            {
                if (Form != null) Form.StartPosition = FormStartPosition.Manual;
                Control.Location = value;
            }
        }

        public RenderWindowFrame Frame
        {
            set
            {
                if (Form == null) return;
                Form.FormBorderStyle = value switch
                {
                    RenderWindowFrame.None => FormBorderStyle.None,
                    RenderWindowFrame.FixedDialog => FormBorderStyle.FixedDialog,
                    _ => FormBorderStyle.FixedSingle,
                };
            }
        }

        public bool ControlBox { set { if (Form != null) Form.ControlBox = value; } }
        public bool MaximizeBox { set { if (Form != null) Form.MaximizeBox = value; } }
        public bool TopMost { set { if (Form != null) Form.TopMost = value; } }

        public void BeginInvoke(Action action) => Control.BeginInvoke(action);

        public void Run(Action frame, Action shown)
        {
            if (Form == null) throw new InvalidOperationException("The game window must be a form to run.");
            if (frame == null) throw new ArgumentNullException(nameof(frame));

            void Tick(object sender, EventArgs args)
            {
                while (AppStillIdle)
                    frame();
            }

            void Shown(object sender, EventArgs args)
            {
                Form.Shown -= Shown;
                shown?.Invoke();
            }

            Application.Idle += Tick;
            Form.Shown += Shown;
            try
            {
                Application.Run(Form);
            }
            finally
            {
                Application.Idle -= Tick;
                Form.Shown -= Shown;
            }
        }

        private static bool AppStillIdle => !PeekMessage(out PeekMsg _, IntPtr.Zero, 0, 0, 0);

        [DllImport("User32.dll", CharSet = CharSet.Auto)]
        private static extern bool PeekMessage(out PeekMsg msg, IntPtr hWnd, uint messageFilterMin, uint messageFilterMax, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct PeekMsg
        {
            public IntPtr hWnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public Point p;
        }
    }
#endif
}
