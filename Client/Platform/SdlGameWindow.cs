using Client.Controls;
using Client.Envir;
using Client.Scenes;
using Shared.Rendering;
using Silk.NET.SDL;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;
using Size = System.Drawing.Size;

namespace Client.Platform
{
    /// <summary>
    /// P4-5: the game window on SDL (Config [Graphics] Window=SDL; the only window off Windows). Turns SDL's keyboard,
    /// mouse, text input (IME) and focus events into the game's input, through the same GameInput as TargetForm, so the
    /// game sees the same events in the same order: KeyDown, then KeyPress (characters), then KeyUp; MouseDown, then
    /// MouseClick (or a double click), then MouseUp.
    /// </summary>
    public sealed unsafe class SdlGameWindow : IGameWindow, IClipboardText
    {
        private readonly SdlRenderWindow _window;
        private readonly Dictionary<MirCursor, IntPtr> _cursors = new();
        private bool _textInput;
        private bool _suppressText;
        /// <summary>The input method is composing (SDL_TEXTEDITING with text): its keys are not the game's.</summary>
        private bool _composing;
        private bool _minimized;
        /// <summary>Buttons pressed inside the window: only those give a click when released (as WinForms).</summary>
        private MirMouseButtons _pressed;
        private Point _mouse;
        private bool _focused = true;

        private static Sdl Sdl => SdlRenderWindow.Sdl;

        public SdlGameWindow(SdlRenderWindow window)
        {
            _window = window ?? throw new ArgumentNullException(nameof(window));
            _window.EventReceived += OnEvent;
            _window.CloseRequested = GameInput.CloseRequested;
            // The game's keys are keys until a text box asks for text (StartTextInput).
            Sdl.StopTextInput();

            if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
            {
                // The Back button is the Escape key.
                Sdl.SetHint("SDL_ANDROID_TRAP_BACK_BUTTON", "1");
                Sdl.SetHint("SDL_TOUCH_MOUSE_EVENTS", "0"); // the fingers come through TouchInput instead
                PlatformServices.Touch = new TouchInput(OnTouch, () => DXControl.MouseControl is Client.Scenes.Views.MapControl)
                {
                    Slip = Math.Max(16, Math.Min(ClientSize.Width, ClientSize.Height) / 50),
                    Button = (finger, at) => GameInput.PhoneButton(finger, at, ClientSize, WindowScale),
                    ButtonMove = (finger, at) => GameInput.PhoneButtonMove(finger, at, ClientSize, WindowScale),
                    ButtonUp = GameInput.PhoneButtonUp,
                    Aim = at => GameInput.Aim(at, ClientSize, WindowScale),
                    Scroll = at => GameInput.FingerScroll(at, ClientSize, WindowScale),
                };
            }
        }

        private void OnTouch(TouchAction action, MirMouseButtons button, Point at, int clicks)
        {
            _mouse = at;
            var e = new MouseEventArgs(button, clicks, at.X, at.Y, 0);
            switch (action)
            {
                case TouchAction.Move: GameInput.MouseMove(e, ClientSize, WindowScale); break;
                case TouchAction.Down: GameInput.MouseDown(e, ClientSize, WindowScale); break;
                case TouchAction.Click: GameInput.MouseClick(e, ClientSize, WindowScale); break;
                case TouchAction.Up: GameInput.MouseUp(e, ClientSize, WindowScale); break;
            }
        }

        /// <summary>A finger's place in window pixels (SDL gives 0..1 of the window).</summary>
        private Point FingerAt(TouchFingerEvent finger) => new((int)(finger.X * ClientSize.Width), (int)(finger.Y * ClientSize.Height));

        public SdlRenderWindow RenderWindow => _window;

        public string Title { get => _window.Title; set => _window.Title = value; }
        public Size ClientSize => _window.ClientSize;
        /// <summary>Minimized or hidden: nothing to draw (SDL still reports the old size).</summary>
        public bool Minimized => _minimized;
        public void Close() => _window.Close();
        public IntPtr NativeHandle => _window.Handle;

        public float WindowScale
        {
            get
            {
                if (Config.FullScreen || Config.Borderless)
                    return 1F;

                if (Config.WindowScalePercent is >= 100 and <= 300)
                    return Config.WindowScalePercent / 100F;

                // Automatic: the screen's scale, but never a window bigger than the screen's free area.
                float scale = Math.Max(1F, WindowDpi() / 96F);
                if (scale > 1F)
                {
                    Size usable = UsableArea();
                    Size game = DXControl.ActiveScene?.Size ?? Config.GameSize;
                    if (usable.Width > 0 && game.Width > 0 && game.Height > 0)
                        scale = Math.Max(1F, Math.Min(scale, Math.Min((usable.Width - 16) / (float)game.Width, (usable.Height - 48) / (float)game.Height)));
                }
                return scale;
            }
        }

        public float UIScale => DXControl.ActiveScene is GameScene
            ? Math.Clamp(Config.UIScalePercent / 100F, 1F, 3F)
            : 1F;

        public float TextRasterScale => Client.Platform.WindowScaling.TextScale(WindowScale, Config.FullScreen || Config.Borderless, ClientSize,
            DXControl.ActiveScene?.Size ?? Config.GameSize, PixelRatio) * UIScale;

        /// <summary>Pixels per point of the drawing surface: 2 on a Retina Mac (the frame is drawn at the pixel size), else 1.</summary>
        public float PixelRatio
        {
            get
            {
                Size client = _window.ClientSize, drawable = _window.DrawableSize;
                return client.Width > 0 && drawable.Width > client.Width ? drawable.Width / (float)client.Width : 1F;
            }
        }

        private Size _usable;
        private DateTime _usableAt;

        /// <summary>The screen's free area, read at most once a second (WindowScale is read many times a frame; on X11 the
        /// query is a round trip to the X server).</summary>
        private Size UsableArea()
        {
            if (DateTime.UtcNow < _usableAt) return _usable;
            _usableAt = DateTime.UtcNow.AddSeconds(1);
            Silk.NET.Maths.Rectangle<int> rect;
            int display = Sdl.GetWindowDisplayIndex(_window.Native);
            _usable = display >= 0 && Sdl.GetDisplayUsableBounds(display, &rect) == 0 ? new Size(rect.Size.X, rect.Size.Y) : Size.Empty;
            return _usable;
        }

        private float WindowDpi()
        {
            // P4-7: on macOS SDL sizes windows in points (a Retina screen reports 144 DPI but a 1024-point window
            // already looks like 1024 pixels on a normal screen); scaling again made the window bigger than the screen.
            if (OperatingSystem.IsMacOS()) return 96F;

            if (OperatingSystem.IsWindows() && _window.Handle != IntPtr.Zero)
            {
                try
                {
                    uint dpi = GetDpiForWindow(_window.Handle);
                    if (dpi > 0) return dpi;
                }
                catch (EntryPointNotFoundException) { }
            }

            // Linux: SDL's display DPI is the panel's physical density (a 15" 1080p laptop says ~150), not the desktop's
            // scale, so it made windows taller than the screen. Use the desktop's own scale setting, whole steps only.
            foreach (string name in new[] { "GDK_SCALE", "QT_SCALE_FACTOR" })
                if (float.TryParse(Environment.GetEnvironmentVariable(name), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float factor) && factor >= 1F)
                    return 96F * MathF.Round(Math.Min(factor, 3F));
            // No setting (GNOME does not export one): the panel's density in whole steps, so a 1080p laptop (~150 DPI)
            // stays at 1× and a 4K laptop gets 2× or 3×; the screen-size limit above keeps the window on screen.
            float ddpi, hdpi, vdpi;
            int display = Sdl.GetWindowDisplayIndex(_window.Native);
            if (display >= 0 && Sdl.GetDisplayDPI(display, &ddpi, &hdpi, &vdpi) == 0 && hdpi > 0)
                return 96F * Math.Max(1F, MathF.Floor(hdpi / 96F + 0.25F));
            return 96F;
        }

        public void SetLogicalClientSize(Size size)
        {
            _window.ClientSize = new Size(
                Math.Max(1, (int)Math.Round(size.Width * WindowScale)),
                Math.Max(1, (int)Math.Round(size.Height * WindowScale)));
        }

        public void ApplyWindowScale()
        {
            Size logicalSize = DXControl.ActiveScene?.Size ?? Config.GameSize;
            RenderingPipelineManager.SetResolution(logicalSize);
            Program.InvalidateUiRenderCaches();
        }

        public void ApplyUIScale(float previousScale)
        {
            if (DXControl.ActiveScene is GameScene game)
                game.UIScaleChanged(previousScale);

            Program.InvalidateUiRenderCaches();
        }

        public void SuspendLayout() { }
        public void ResumeLayout() { }

        #region Text input (IME)

        public void StartTextInput()
        {
            _composing = false;
            if (_textInput && PlatformServices.Touch == null) return; // a phone's owner can put the keyboard away: asked for again
            Sdl.StartTextInput();
            _textInput = true;
        }

        public void StopTextInput()
        {
            _composing = false;
            if (!_textInput) return;
            Sdl.StopTextInput();
            _textInput = false;
        }

        public void SetTextInputArea(Rectangle area)
        {
            var rect = new Silk.NET.Maths.Rectangle<int>(area.X, area.Y, Math.Max(1, area.Width), Math.Max(1, area.Height));
            Sdl.SetTextInputRect(&rect);
        }

        #endregion

        private MirCursor _persistent = MirCursor.Default, _shown = MirCursor.Default;
        private bool _transientSet;

        /// <summary>The cursor shown now.</summary>
        public MirCursor ShownCursor => _shown;

        /// <summary>persistent: the window's cursor (kept); otherwise only until the mouse moves on (as WinForms' Cursor.Current).</summary>
        public void ShowCursor(MirCursor cursor, bool persistent)
        {
            if (persistent) _persistent = cursor;
            else _transientSet = true;
            if (cursor != _shown) SetSdlCursor(cursor);
        }

        private void SetSdlCursor(MirCursor cursor)
        {
            _shown = cursor;
            if (!_cursors.TryGetValue(cursor, out IntPtr handle))
            {
                SystemCursor id = cursor switch
                {
                    MirCursor.IBeam => SystemCursor.SystemCursorIbeam,
                    MirCursor.SizeNS => SystemCursor.SystemCursorSizens,
                    MirCursor.SizeWE => SystemCursor.SystemCursorSizewe,
                    MirCursor.SizeNWSE => SystemCursor.SystemCursorSizenwse,
                    MirCursor.SizeNESW => SystemCursor.SystemCursorSizenesw,
                    _ => SystemCursor.SystemCursorArrow,
                };
                handle = (IntPtr)Sdl.CreateSystemCursor(id);
                _cursors[cursor] = handle;
            }

            if (handle != IntPtr.Zero)
                Sdl.SetCursor((Cursor*)handle);
        }

        #region Clipboard

        public string GetText()
        {
            if (Sdl.HasClipboardText() != SdlBool.True) return "";
            byte* text = Sdl.GetClipboardText();
            if (text == null) return "";
            string value = Marshal.PtrToStringUTF8((IntPtr)text) ?? "";
            Sdl.Free(text);
            return value;
        }

        public void SetText(string text)
        {
            if (!string.IsNullOrEmpty(text)) Sdl.SetClipboardText(text);
        }

        #endregion

#if WINDOWS
        public Bitmap CaptureImage()
        {
            if (!OperatingSystem.IsWindows() || _window.Handle == IntPtr.Zero) return null;

            Size size = _window.ClientSize;
            IntPtr source = GetDC(_window.Handle);
            IntPtr target = CreateCompatibleDC(source);
            IntPtr bitmap = CreateCompatibleBitmap(source, size.Width, size.Height);
            try
            {
                if (bitmap == IntPtr.Zero) return null;
                IntPtr old = SelectObject(target, bitmap);
                BitBlt(target, 0, 0, size.Width, size.Height, source, 0, 0, 0xCC0020);
                SelectObject(target, old);
                return Image.FromHbitmap(bitmap);
            }
            finally
            {
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                DeleteDC(target);
                ReleaseDC(_window.Handle, source);
            }
        }
#endif

        #region Events

        private void OnEvent(ref Event e)
        {
            switch ((EventType)e.Type)
            {
                case EventType.Keydown:
                    OnKeyDown(e.Key);
                    break;
                case EventType.Keyup:
                    OnKeyUp(e.Key);
                    break;
                case EventType.Textinput:
                    _composing = false;
                    OnText(e.Text);
                    break;
                case EventType.Textediting:
                    _composing = e.Edit.Text[0] != 0;
                    break;
                case EventType.Fingerdown:
                    PlatformServices.Touch?.Down(e.Tfinger.FingerId, FingerAt(e.Tfinger), DateTime.UtcNow);
                    break;
                case EventType.Fingermotion:
                    PlatformServices.Touch?.Move(e.Tfinger.FingerId, FingerAt(e.Tfinger), DateTime.UtcNow);
                    break;
                case EventType.Fingerup:
                    PlatformServices.Touch?.Up(e.Tfinger.FingerId, FingerAt(e.Tfinger), DateTime.UtcNow);
                    break;
                case EventType.Mousemotion:
                    _mouse = new Point(e.Motion.X, e.Motion.Y);
                    if (Config.ClipMouse && _focused) Sdl.SetWindowGrab(_window.Native, SdlBool.True);
                    else Sdl.SetWindowGrab(_window.Native, SdlBool.False);
                    // As on Windows, a cursor set for the moment (a window edge's resize arrows) lasts until the mouse
                    // moves on: unless the move sets one again, the window's own cursor comes back.
                    _transientSet = false;
                    GameInput.MouseMove(new MouseEventArgs(ButtonsFromState(e.Motion.State), 0, e.Motion.X, e.Motion.Y, 0), ClientSize, WindowScale);
                    if (!_transientSet && _shown != _persistent) SetSdlCursor(_persistent);
                    break;
                case EventType.Mousebuttondown:
                {
                    _mouse = new Point(e.Button.X, e.Button.Y);
                    MirMouseButtons button = ToMir(e.Button.Button);
                    _pressed |= button;
                    GameInput.MouseDown(new MouseEventArgs(button, Math.Max(1, (int)e.Button.Clicks), e.Button.X, e.Button.Y, 0), ClientSize, WindowScale);
                    break;
                }
                case EventType.Mousebuttonup:
                {
                    _mouse = new Point(e.Button.X, e.Button.Y);
                    MirMouseButtons button = ToMir(e.Button.Button);
                    // As WinForms: the click (or double click) comes before the button-up.
                    // Only for a button pressed in the window and released inside it.
                    int clicks = Math.Max(1, (int)e.Button.Clicks);
                    Size client = ClientSize;
                    bool pressedHere = (_pressed & button) != 0;
                    _pressed &= ~button;
                    if (pressedHere && e.Button.X >= 0 && e.Button.Y >= 0 && e.Button.X < client.Width && e.Button.Y < client.Height)
                        GameInput.MouseClick(new MouseEventArgs(button, clicks >= 2 ? 2 : 1, e.Button.X, e.Button.Y, 0), ClientSize, WindowScale);
                    GameInput.MouseUp(new MouseEventArgs(button, 1, e.Button.X, e.Button.Y, 0), ClientSize, WindowScale);
                    break;
                }
                case EventType.Mousewheel:
                {
                    int notches = e.Wheel.Y;
                    if (e.Wheel.Direction == 1) notches = -notches; // flipped (natural scrolling)
                    if (notches != 0)
                        GameInput.MouseWheel(new MouseEventArgs(MirMouseButtons.None, 0, _mouse.X, _mouse.Y, notches * PlatformServices.WheelDelta), ClientSize, WindowScale);
                    break;
                }
                case EventType.AppLowmemory:
                    CEnvir.LowMemory();
                    break;
                case EventType.Windowevent:
                    switch ((WindowEventID)e.Window.Event)
                    {
                        case WindowEventID.FocusGained:
                            _focused = true;
                            GameInput.Activated();
                            break;
                        case WindowEventID.Minimized:
                        case WindowEventID.Hidden:
                            if (!_minimized) CEnvir.SaveInBackground();
                            _minimized = true;
                            break;
                        case WindowEventID.Restored:
                        case WindowEventID.Shown:
                        case WindowEventID.Maximized:
                            if (_minimized && OperatingSystem.IsAndroid()) RenderingPipelineManager.SurfaceLost(); // iOS leaves the game its surface
                            _minimized = false;
                            break;
                        case WindowEventID.FocusLost:
                            _focused = false;
                            _pressed = MirMouseButtons.None;
                            _composing = false;
                            PlatformServices.Touch?.Cancel();
                            Sdl.SetWindowGrab(_window.Native, SdlBool.False);
                            GameInput.Deactivated();
                            break;
                    }
                    break;
            }
        }

        private void OnKeyDown(KeyboardEvent key)
        {
            _suppressText = false;
            GameInput.Command = OperatingSystem.IsMacOS() && (key.Keysym.Mod & (ushort)Keymod.Gui) != 0;
            MirKeys code = ToMir(key.Keysym.Scancode);
            if (code == MirKeys.None) return;

            // While the input method composes (Mac: SDL sends the key before the input method takes it), editing keys
            // belong to the composition: Backspace must not delete typed text, Enter must not send the chat line.
            if (_composing && _textInput && code is MirKeys.Back or MirKeys.Enter or MirKeys.Escape or MirKeys.Tab
                    or MirKeys.Left or MirKeys.Right or MirKeys.Up or MirKeys.Down or MirKeys.Space or MirKeys.Delete)
                return;

            var e = new KeyEventArgs(code | Modifiers(key.Keysym.Mod));
            GameInput.KeyDown(e);
            _suppressText = e.SuppressKeyPress;
            if (e.SuppressKeyPress) return;

            // Characters SDL does not send as text: control characters always, printable ones while no text box asks for text.
            char c = ControlChar(code, e.Control, e.Alt);
            if (c == '\0' && !_textInput && !e.Control && !e.Alt) c = PrintableChar(key.Keysym.Sym, e.Shift, (key.Keysym.Mod & (ushort)Keymod.Caps) != 0);
            if (c != '\0')
                GameInput.KeyPress(new KeyPressEventArgs(c));
        }

        private void OnKeyUp(KeyboardEvent key)
        {
            _suppressText = false; // a suppressed key gives at most its own text, never a later input method's
            GameInput.Command = OperatingSystem.IsMacOS() && (key.Keysym.Mod & (ushort)Keymod.Gui) != 0;
            MirKeys code = ToMir(key.Keysym.Scancode);
            if (code == MirKeys.None) return;
            GameInput.KeyUp(new KeyEventArgs(code | Modifiers(key.Keysym.Mod)));
        }

        private void OnText(TextInputEvent text)
        {
            if (_suppressText)
            {
                _suppressText = false;
                return;
            }

            string value = Marshal.PtrToStringUTF8((IntPtr)text.Text) ?? "";
            foreach (char c in value)
                GameInput.KeyPress(new KeyPressEventArgs(c));
        }

        #endregion

        #region Key and button mapping

        public static MirKeys Modifiers(ushort mod)
        {
            MirKeys keys = MirKeys.None;
            if ((mod & (ushort)Keymod.Shift) != 0) keys |= MirKeys.Shift;
            if ((mod & (ushort)Keymod.Ctrl) != 0) keys |= MirKeys.Control;
            if ((mod & (ushort)Keymod.Alt) != 0) keys |= MirKeys.Alt;
            return keys;
        }

        public static MirMouseButtons ToMir(byte button) => button switch
        {
            1 => MirMouseButtons.Left,
            2 => MirMouseButtons.Middle,
            3 => MirMouseButtons.Right,
            4 => MirMouseButtons.XButton1,
            5 => MirMouseButtons.XButton2,
            _ => MirMouseButtons.None,
        };

        public static MirMouseButtons ButtonsFromState(uint state)
        {
            MirMouseButtons buttons = MirMouseButtons.None;
            if ((state & 1) != 0) buttons |= MirMouseButtons.Left;
            if ((state & 2) != 0) buttons |= MirMouseButtons.Middle;
            if ((state & 4) != 0) buttons |= MirMouseButtons.Right;
            if ((state & 8) != 0) buttons |= MirMouseButtons.XButton1;
            if ((state & 16) != 0) buttons |= MirMouseButtons.XButton2;
            return buttons;
        }

        /// <summary>A key's position (SDL scancode, as on a US keyboard) as the Windows key code the game binds keys by.</summary>
        public static MirKeys ToMir(Scancode scancode)
        {
            int s = (int)scancode;
            if (s >= 4 && s <= 29) return MirKeys.A + (s - 4);
            if (s >= 30 && s <= 38) return MirKeys.D1 + (s - 30);
            if (s == 39) return MirKeys.D0;
            if (s >= 58 && s <= 69) return MirKeys.F1 + (s - 58);
            if (s >= 89 && s <= 97) return MirKeys.NumPad1 + (s - 89);
            return s switch
            {
                40 => MirKeys.Enter,
                41 => MirKeys.Escape,
                270 => MirKeys.Escape, // a phone's Back button (SDL_SCANCODE_AC_BACK)
                42 => MirKeys.Back,
                43 => MirKeys.Tab,
                44 => MirKeys.Space,
                45 => MirKeys.OemMinus,
                46 => MirKeys.Oemplus,
                47 => MirKeys.OemOpenBrackets,
                48 => MirKeys.Oem6,
                49 => MirKeys.Oem5,
                51 => MirKeys.Oem1,
                52 => MirKeys.Oem7,
                53 => MirKeys.Oemtilde,
                54 => MirKeys.Oemcomma,
                55 => MirKeys.OemPeriod,
                56 => MirKeys.OemQuestion,
                57 => MirKeys.CapsLock,
                70 => MirKeys.PrintScreen,
                71 => MirKeys.Scroll,
                72 => MirKeys.Pause,
                73 => MirKeys.Insert,
                74 => MirKeys.Home,
                75 => MirKeys.PageUp,
                76 => MirKeys.Delete,
                77 => MirKeys.End,
                78 => MirKeys.Next,
                79 => MirKeys.Right,
                80 => MirKeys.Left,
                81 => MirKeys.Down,
                82 => MirKeys.Up,
                83 => MirKeys.NumLock,
                84 => MirKeys.Divide,
                85 => MirKeys.Multiply,
                86 => MirKeys.Subtract,
                87 => MirKeys.Add,
                88 => MirKeys.Enter,
                98 => MirKeys.NumPad0,
                99 => MirKeys.Decimal,
                101 => MirKeys.Apps,
                224 or 228 => MirKeys.ControlKey,
                225 or 229 => MirKeys.ShiftKey,
                226 or 230 => MirKeys.Menu,
                227 => MirKeys.LWin,
                231 => MirKeys.RWin,
                _ => MirKeys.None,
            };
        }

        /// <summary>The control character WinForms sends for a key (Backspace, Enter, Escape, Tab, Ctrl+letter), or '\0'.</summary>
        public static char ControlChar(MirKeys key, bool control, bool alt)
        {
            if (alt) return '\0';
            switch (key)
            {
                case MirKeys.Back: return control ? (char)127 : '\b';
                case MirKeys.Enter: return control ? '\n' : '\r';
                case MirKeys.Escape: return (char)27;
                case MirKeys.Tab: return control ? '\0' : '\t';
            }
            if (control && key >= MirKeys.A && key <= MirKeys.Z) return (char)(key - MirKeys.A + 1);
            return '\0';
        }

        private const string ShiftedDigits = ")!@#$%^&*(";

        /// <summary>The character a printable key types (US layout for shifted symbols), when SDL is not sending text.</summary>
        public static char PrintableChar(int sym, bool shift, bool caps)
        {
            if (sym >= 'a' && sym <= 'z') return (char)(shift ^ caps ? sym - 32 : sym);
            if (sym >= '0' && sym <= '9') return shift ? ShiftedDigits[sym - '0'] : (char)sym;
            if (sym == ' ') return ' ';
            if (sym < 32 || sym > 126) return '\0';
            if (!shift) return (char)sym;
            return (char)sym switch
            {
                '-' => '_', '=' => '+', '[' => '{', ']' => '}', '\\' => '|', ';' => ':', '\'' => '"', '`' => '~', ',' => '<', '.' => '>', '/' => '?',
                _ => (char)sym,
            };
        }

        #endregion

        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr handle);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr handle, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dc, int x, int y, int width, int height, IntPtr source, int sx, int sy, int rop);
        [DllImport("gdi32.dll")] private static extern int DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern int DeleteObject(IntPtr obj);
    }
}
