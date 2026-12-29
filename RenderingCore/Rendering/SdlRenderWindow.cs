using Silk.NET.SDL;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using SdlWindow = Silk.NET.SDL.Window;
using Point = System.Drawing.Point;

namespace Shared.Rendering
{
    /// <summary>
    /// P4-5: the game window as an SDL window (Silk.NET.SDL), for any OS. The Silk pipelines draw into it (Windows: through
    /// its HWND); the client turns its events (<see cref="EventReceived"/>) into the game's input.
    /// </summary>
    public sealed unsafe class SdlRenderWindow : IRenderWindow, IVulkanSurfaceSource, IDisposable
    {
        public delegate void SdlEventHandler(ref Event e);

        private readonly ConcurrentQueue<Action> _invokes = new();
        private SdlWindow* _window;
        private bool _running;

        /// <summary>The SDL library (one per process).</summary>
        public static Sdl Sdl { get; } = Sdl.GetApi();

        /// <summary>Every SDL event, after the window handled closing (keys, mouse, text input, focus...).</summary>
        public event SdlEventHandler EventReceived;

        /// <summary>The player asks to close the window: return false to keep it open (the game asks first).</summary>
        public Func<bool> CloseRequested { get; set; }

        /// <param name="hidden">Not shown until <see cref="Run"/> (tests draw into it without showing it).</param>
        /// <param name="vulkan">Make the window able to give a Vulkan surface (needs a Vulkan loader; on macOS MoltenVK).
        /// If that fails the window is made without it, and Vulkan then uses its Win32 handle on Windows.</param>
        public SdlRenderWindow(string title, Size clientSize, bool hidden = false, bool vulkan = false)
        {
            // Phase 10: in the background the game goes on without drawing for as long as the phone lets it, so a short look at a
            // message does not drop the connection. SDL reads this only as it starts.
            Sdl.SetHint("SDL_ANDROID_BLOCK_ON_PAUSE", "0");
            if (Sdl.Init(Sdl.InitVideo | Sdl.InitEvents) != 0)
                throw new InvalidOperationException("SDL: " + Error());

            // The game draws its own text input; the system input method shows its own candidate window.
            Sdl.SetHint(Sdl.HintImeShowUI, "1");
            // Keep the desktop's resolution when the window loses focus in full screen.
            Sdl.SetHint(Sdl.HintVideoMinimizeOnFocusLoss, "0");

            uint flags = (uint)WindowFlags.Hidden;
            // A phone shows its status and navigation bars over any window that is not full screen.
            if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS()) flags |= (uint)(WindowFlags.Fullscreen | WindowFlags.Borderless);
            int width = Math.Max(1, clientSize.Width), height = Math.Max(1, clientSize.Height);
            if (vulkan)
            {
                // P4-7: on macOS SDL looks for the Vulkan library by name only; an app started from Finder runs in "/",
                // so give it the MoltenVK published next to the program (Silk.NET.Vulkan finds the same file itself).
                if (OperatingSystem.IsMacOS())
                {
                    string moltenVk = System.IO.Path.Combine(AppContext.BaseDirectory, "libMoltenVK.dylib");
                    if (System.IO.File.Exists(moltenVk) && Sdl.VulkanLoadLibrary(moltenVk) != 0)
                        VulkanError = Error();
                }
                // macOS: draw at the Retina pixel size (the window keeps its size in points; see DrawableSize).
                uint highDpi = OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() ? (uint)WindowFlags.AllowHighdpi : 0;
                _window = Sdl.CreateWindow(title, Sdl.WindowposCentered, Sdl.WindowposCentered, width, height, flags | highDpi | (uint)WindowFlags.Vulkan);
                if (_window == null)
                    VulkanError = Error();
            }
            if (_window == null)
                _window = Sdl.CreateWindow(title, Sdl.WindowposCentered, Sdl.WindowposCentered, width, height, flags);
            if (_window == null)
                throw new InvalidOperationException("SDL: " + Error());
            Hidden = hidden;
        }

        /// <summary>Why a Vulkan window could not be made (null when it was, or was not asked for).</summary>
        public string VulkanError { get; private set; }

        public bool CanCreateVulkanSurface => _window != null && (Sdl.GetWindowFlags(_window) & (uint)WindowFlags.Vulkan) != 0;

        public string[] GetVulkanInstanceExtensions()
        {
            if (!CanCreateVulkanSurface) return Array.Empty<string>();
            uint count = 0;
            if (Sdl.VulkanGetInstanceExtensions(_window, &count, (byte**)null) != SdlBool.True)
                throw new InvalidOperationException("SDL Vulkan extensions: " + Error());
            byte** names = stackalloc byte*[(int)count];
            if (Sdl.VulkanGetInstanceExtensions(_window, &count, names) != SdlBool.True)
                throw new InvalidOperationException("SDL Vulkan extensions: " + Error());
            string[] result = new string[count];
            for (int i = 0; i < count; i++)
                result[i] = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)names[i]);
            return result;
        }

        public ulong CreateVulkanSurface(IntPtr instance)
        {
            if (!CanCreateVulkanSurface)
                throw new InvalidOperationException("The SDL window was made without Vulkan support" + (VulkanError == null ? "." : ": " + VulkanError));
            Silk.NET.Core.Native.VkNonDispatchableHandle surface;
            if (Sdl.VulkanCreateSurface(_window, new Silk.NET.Core.Native.VkHandle(instance), &surface) != SdlBool.True)
                throw new InvalidOperationException("SDL Vulkan surface: " + Error());
            return surface.Handle;
        }

        public static string Error()
        {
            byte* text = Sdl.GetError();
            return text == null ? "" : System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)text);
        }

        /// <summary>The SDL window (for the client's input, cursor and text input calls).</summary>
        public SdlWindow* Native => _window;
        public uint WindowId => _window == null ? 0 : Sdl.GetWindowID(_window);
        private bool Hidden { get; }

        public IntPtr Handle
        {
            get
            {
                if (_window == null || !OperatingSystem.IsWindows()) return IntPtr.Zero;
                SysWMInfo info = default;
                Sdl.GetVersion(&info.Version);
                return Sdl.GetWindowWMInfo(_window, &info) ? (IntPtr)info.Info.Win.Hwnd : IntPtr.Zero;
            }
        }

        public bool IsHandleCreated => _window != null;
        public bool IsDisposed => _window == null;
        public bool IsTopLevel => true;

        public string Title
        {
            get => _window == null ? "" : System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)Sdl.GetWindowTitle(_window));
            set { if (_window != null) Sdl.SetWindowTitle(_window, value ?? ""); }
        }

        public Size DrawableSize
        {
            get
            {
                if (_window == null) return Size.Empty;
                int w, h;
                Sdl.VulkanGetDrawableSize(_window, &w, &h);
                return w > 0 && h > 0 ? new Size(w, h) : ClientSize;
            }
        }

        public Size ClientSize
        {
            get
            {
                if (_window == null) return Size.Empty;
                int w, h;
                Sdl.GetWindowSize(_window, &w, &h);
                return new Size(w, h);
            }
            set
            {
                if (_window == null) return;
                LeaveMacFullscreen();
                Sdl.SetWindowSize(_window, Math.Max(1, value.Width), Math.Max(1, value.Height));
            }
        }

        // P4-7: on macOS a borderless window the size of the screen stays under the menu bar and the Dock; the game's
        // full screen (and borderless full-screen window) is the system's full screen there instead.
        private bool _macFullscreen;

        private void UpdateMacFullscreen(Rectangle bounds)
        {
            if (!OperatingSystem.IsMacOS() || _window == null) return;
            bool borderless = (Sdl.GetWindowFlags(_window) & (uint)WindowFlags.Borderless) != 0;
            bool coversDisplay = false;
            int count = Sdl.GetNumVideoDisplays();
            for (int i = 0; i < count && !coversDisplay; i++)
            {
                Silk.NET.Maths.Rectangle<int> r;
                if (Sdl.GetDisplayBounds(i, &r) == 0)
                    coversDisplay = bounds.X == r.Origin.X && bounds.Y == r.Origin.Y && bounds.Width == r.Size.X && bounds.Height == r.Size.Y;
            }
            if (borderless && coversDisplay)
            {
                if (!_macFullscreen && Sdl.SetWindowFullscreen(_window, (uint)WindowFlags.FullscreenDesktop) == 0) _macFullscreen = true;
            }
            else LeaveMacFullscreen();
        }

        private void LeaveMacFullscreen()
        {
            if (!_macFullscreen || _window == null) return;
            Sdl.SetWindowFullscreen(_window, 0);
            _macFullscreen = false;
        }

        private (int Top, int Left, int Bottom, int Right) Borders()
        {
            int top = 0, left = 0, bottom = 0, right = 0;
            if (_window == null || Sdl.GetWindowBordersSize(_window, &top, &left, &bottom, &right) != 0) return (0, 0, 0, 0);
            return (top, left, bottom, right);
        }

        public Point Location
        {
            get
            {
                if (_window == null) return Point.Empty;
                int x, y;
                Sdl.GetWindowPosition(_window, &x, &y);
                var b = Borders();
                return new Point(x - b.Left, y - b.Top);
            }
            set
            {
                if (_window == null) return;
                var b = Borders();
                Sdl.SetWindowPosition(_window, value.X + b.Left, value.Y + b.Top);
            }
        }

        public Rectangle Bounds
        {
            get
            {
                var b = Borders();
                Size client = ClientSize;
                return new Rectangle(Location, new Size(client.Width + b.Left + b.Right, client.Height + b.Top + b.Bottom));
            }
            set
            {
                if (_window == null) return;
                var b = Borders();
                LeaveMacFullscreen();
                Sdl.SetWindowSize(_window, Math.Max(1, value.Width - b.Left - b.Right), Math.Max(1, value.Height - b.Top - b.Bottom));
                Sdl.SetWindowPosition(_window, value.X + b.Left, value.Y + b.Top);
                UpdateMacFullscreen(value);
            }
        }

        public int Width => Bounds.Width;
        public int Height => Bounds.Height;

        public RenderWindowFrame Frame
        {
            set
            {
                if (_window == null) return;
                if (value != RenderWindowFrame.None) LeaveMacFullscreen();
                Sdl.SetWindowBordered(_window, value == RenderWindowFrame.None ? SdlBool.False : SdlBool.True);
            }
        }

        // The window is never resizable, so it has no maximize box; SDL windows always have their system buttons.
        public bool ControlBox { set { } }
        public bool MaximizeBox { set { } }

        public bool TopMost
        {
            set { if (_window != null) Sdl.SetWindowAlwaysOnTop(_window, value ? SdlBool.True : SdlBool.False); }
        }

        public void BeginInvoke(Action action)
        {
            if (action != null) _invokes.Enqueue(action);
        }

        public void Run(Action frame, Action shown)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (_window == null) throw new ObjectDisposedException(nameof(SdlRenderWindow));

            Sdl.ShowWindow(_window);
            Sdl.RaiseWindow(_window);
            shown?.Invoke();

            _running = true;
            while (_running)
            {
                PumpEvents();
                if (!_running) break;
                frame();
            }
        }

        /// <summary>Handles waiting events and queued calls (Run does this before each frame).</summary>
        public void PumpEvents()
        {
            Event e;
            while (Sdl.PollEvent(&e) == 1)
            {
                if (e.Type == (uint)EventType.Quit)
                {
                    if (CloseRequested?.Invoke() ?? true)
                        _running = false;
                    continue;
                }

                EventReceived?.Invoke(ref e);
            }

            while (_invokes.TryDequeue(out Action action))
                action();
        }

        /// <summary>Ends <see cref="Run"/> after the current frame.</summary>
        public void Close() => _running = false;

        /// <summary>The displays as SDL sees them (for <see cref="DisplayScreen.Provider"/> off Windows).</summary>
        public static DisplayScreen[] Displays()
        {
            if (Sdl.WasInit(Sdl.InitVideo) == 0) return Array.Empty<DisplayScreen>();
            int count = Sdl.GetNumVideoDisplays();
            var result = new List<DisplayScreen>();
            for (int i = 0; i < count; i++)
            {
                Silk.NET.Maths.Rectangle<int> bounds, usable;
                if (Sdl.GetDisplayBounds(i, &bounds) != 0) continue;
                if (Sdl.GetDisplayUsableBounds(i, &usable) != 0) usable = bounds;
                string name = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)Sdl.GetDisplayName(i)) ?? $"Display {i + 1}";
                result.Add(new DisplayScreen($"{i}:{name}",
                    new Rectangle(bounds.Origin.X, bounds.Origin.Y, bounds.Size.X, bounds.Size.Y),
                    new Rectangle(usable.Origin.X, usable.Origin.Y, usable.Size.X, usable.Size.Y), i == 0));
            }
            return result.ToArray();
        }

        /// <summary>The SDL display index of a display listed by <see cref="Displays"/> ("index:name"); -1 when it is not one.</summary>
        public static int DisplayIndex(DisplayScreen screen)
        {
            string name = screen?.DeviceName;
            int colon = name?.IndexOf(':') ?? -1;
            return colon > 0 && int.TryParse(name.AsSpan(0, colon), out int index) ? index : -1;
        }

        /// <summary>P4-7: the display modes SDL reports for a display (pixels), for the resolution list off Windows.</summary>
        public static List<Size> DisplayModes(DisplayScreen screen)
        {
            var sizes = new List<Size>();
            int index = DisplayIndex(screen);
            if (index < 0 || Sdl.WasInit(Sdl.InitVideo) == 0) return sizes;
            int count = Sdl.GetNumDisplayModes(index);
            for (int i = 0; i < count; i++)
            {
                DisplayMode mode;
                if (Sdl.GetDisplayMode(index, i, &mode) != 0) continue;
                Size size = new Size(mode.W, mode.H);
                if (size.Width > 0 && size.Height > 0 && !sizes.Contains(size)) sizes.Add(size);
            }
            return sizes;
        }

        /// <summary>P4-7: the display's desktop mode as SDL reports it (pixels); empty when unknown.</summary>
        public static Size DesktopSize(DisplayScreen screen)
        {
            int index = DisplayIndex(screen);
            if (index < 0 || Sdl.WasInit(Sdl.InitVideo) == 0) return Size.Empty;
            DisplayMode mode;
            return Sdl.GetDesktopDisplayMode(index, &mode) == 0 ? new Size(mode.W, mode.H) : Size.Empty;
        }

        public void Dispose()
        {
            if (_window == null) return;
            Sdl.DestroyWindow(_window);
            _window = null;
        }
    }
}
