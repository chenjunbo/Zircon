using Client.Envir;
using Shared.Rendering;
using System;
using System.Drawing;
#if WINDOWS
using System.Drawing.Imaging;
using System.Windows.Forms;
#endif
using System.Runtime.InteropServices;
using Font = System.Drawing.Font;

//Cleaned
namespace Client.Controls
{
    public partial class DXTextBox : DXControl
    {
        #region Static

        public static DXTextBox ActiveTextBox
        {
            get => _ActiveTextBox;
            set
            {
                if (_ActiveTextBox == value) return;

                /*
                if (value == null)
                    if (_ActiveTextBox != null && _ActiveTextBox.KeepFocus) return;
                */

                var oldValue = _ActiveTextBox;
                _ActiveTextBox = value;

                oldValue?.OnDeactivated();
                _ActiveTextBox?.OnActivated();
            }
        }
        private static DXTextBox _ActiveTextBox;

        #endregion

        #region Properties

        public override Size Size
        {
            get => base.Size;
            set
            {
                if (_own != null)
                {
                    if (!_own.Multiline && Font != null)
                        value.Height = Math.Max(1, (int)Math.Ceiling(OwnLineHeight() / (CEnvir.Target?.TextRasterScale ?? 1F)));
                }
#if WINDOWS
                else if (Native != null && !Native.Multiline)
                    value.Height = Math.Max(1, (int)Math.Ceiling(Native.PreferredHeight / (CEnvir.Target?.TextRasterScale ?? 1F)));
#endif
                base.Size = value;
            }
        }

        #region Editable

        public bool Editable
        {
            get => _Editable;
            set
            {
                if (_Editable == value) return;

                bool oldValue = _Editable;
                _Editable = value;

                OnEditableChanged(oldValue, value);
            }
        }
        private bool _Editable;
        public event EventHandler<EventArgs> EditableChanged;
        public virtual void OnEditableChanged(bool oValue, bool nValue)
        {
            EditableChanged?.Invoke(this, EventArgs.Empty);

            CheckFocus();
        }

        #endregion

        #region Font

        public Font Font
        {
            get => _Font;
            set
            {
                if (_Font == value) return;

                Font oldValue = _Font;
                _Font = value;

                OnFontChanged(oldValue, value);
            }
        }
        private Font _Font;
        private string _configuredFamily = Config.FontName;

        internal void RefreshFontFamily()
        {
            if (_configuredFamily == Config.FontName || Font == null) return;
            bool usesDefault = string.Equals(Font.Name, _configuredFamily, StringComparison.OrdinalIgnoreCase);
            _configuredFamily = Config.FontName;
            if (!usesDefault) return;
            var previous = Font;
            Font = new Font(Config.FontName, previous.Size, previous.Style, previous.Unit,
                previous.GdiCharSet, previous.GdiVerticalFont);
        }
        public event EventHandler<EventArgs> FontChanged;
        public virtual void OnFontChanged(Font oValue, Font nValue)
        {
            FontChanged?.Invoke(this, EventArgs.Empty);

#if WINDOWS
            UpdateNativeFont();
#endif
            if (_own != null) OwnLayoutChanged();
            Size = Size;
        }

        #endregion

        #region KeepFocus

        public bool KeepFocus
        {
            get => _KeepFocus;
            set
            {
                if (_KeepFocus == value) return;

                bool oldValue = _KeepFocus;
                _KeepFocus = value;

                OnKeepFocusChanged(oldValue, value);
            }
        }
        private bool _KeepFocus;
        public event EventHandler<EventArgs> KeepFocusChanged;
        public virtual void OnKeepFocusChanged(bool oValue, bool nValue)
        {
            KeepFocusChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region MaxLength

        public int MaxLength
        {
            get => _MaxLength;
            set
            {
                if (_MaxLength == value) return;

                int oldValue = _MaxLength;
                _MaxLength = value;

                OnMaxLengthChanged(oldValue, value);
            }
        }
        private int _MaxLength;
        public event EventHandler<EventArgs> MaxLengthChanged;
        public virtual void OnMaxLengthChanged(int oValue, int nValue)
        {
            MaxLengthChanged?.Invoke(this, EventArgs.Empty);

            if (_own != null) _own.MaxLength = MaxLength;
#if WINDOWS
            else Native.MaxLength = MaxLength;
#endif
        }

        #endregion

        #region Password

        public bool Password
        {
            get => _Password;
            set
            {
                if (_Password == value) return;

                bool oldValue = _Password;
                _Password = value;

                OnPasswordChanged(oldValue, value);
            }
        }
        private bool _Password;
        public event EventHandler<EventArgs> PasswordChanged;
        public virtual void OnPasswordChanged(bool oValue, bool nValue)
        {
            PasswordChanged?.Invoke(this, EventArgs.Empty);

            if (_own != null) { _own.Password = Password; OwnLayoutChanged(); }
#if WINDOWS
            else Native.UseSystemPasswordChar = Password;
#endif
        }

        #endregion

        #region ReadOnly

        public bool ReadOnly
        {
            get => _ReadOnly;
            set
            {
                if (_ReadOnly == value) return;

                bool oldValue = _ReadOnly;
                _ReadOnly = value;

                OnReadOnlyChanged(oldValue, value);
            }
        }
        private bool _ReadOnly;
        public event EventHandler<EventArgs> ReadOnlyChanged;
        public virtual void OnReadOnlyChanged(bool oValue, bool nValue)
        {
            ReadOnlyChanged?.Invoke(this, EventArgs.Empty);
            if (_own != null) { _own.ReadOnly = ReadOnly; OwnRedraw(); }
#if WINDOWS
            else Native.ReadOnly = ReadOnly;
#endif
        }

        #endregion

        #region Native

        /// <summary>P4-3: the editable text, whichever editor shows it (see Client/Platform/TextInput.cs).</summary>
        public Client.Platform.ITextInput TextBox => _input;
        private Client.Platform.ITextInput _input;

#if WINDOWS
        /// <summary>The native WinForms box (Windows).</summary>
        private MirTextBox Native
        {
            get => _TextBox;
            set
            {
                if (_TextBox == value) return;

                MirTextBox oldValue = _TextBox;
                _TextBox = value;

                OnTextBoxChanged(oldValue, value);
            }
        }
        private MirTextBox _TextBox;
#endif
#if WINDOWS
        public event EventHandler<EventArgs> TextBoxChanged;
        public virtual void OnTextBoxChanged(MirTextBox oValue, MirTextBox nValue)
        {
            TextBoxChanged?.Invoke(this, EventArgs.Empty);
        }
#endif

        #endregion

        public override void OnBackColourChanged(Color oValue, Color nValue)
        {
            base.OnBackColourChanged(oValue, nValue);

            if (_own != null) OwnRedraw();
#if WINDOWS
            else if (Native != null) Native.BackColor = BackColour;
#endif
        }
        public override void OnForeColourChanged(Color oValue, Color nValue)
        {
            base.OnForeColourChanged(oValue, nValue);

            if (_own != null) OwnRedraw();
#if WINDOWS
            if (Native == null) return;

            Native.ForeColor = ForeColour;
#endif
        }
        public override void OnDisplayAreaChanged(Rectangle oValue, Rectangle nValue)
        {
            base.OnDisplayAreaChanged(oValue, nValue);

#if WINDOWS
            if (Native == null || !Native.Visible) return;

            SynchronizeNativeBounds();
#endif
        }
        public override void OnSizeChanged(Size oValue, Size nValue)
        {
            base.OnSizeChanged(oValue, nValue);

            if (_own != null) OwnLayoutChanged();
#if WINDOWS
            if (Native == null) return;

            SynchronizeNativeBounds();
#endif
        }
        public override void OnIsVisibleChanged(bool oValue, bool nValue)
        {
            base.OnIsVisibleChanged(oValue, nValue);

            CheckFocus();
        }
        public override void OnIsEnabledChanged(bool oValue, bool nValue)
        {
            base.OnIsEnabledChanged(oValue, nValue);

            CheckFocus();
        }

        public MouseButtons Button;
        public DateTime ClickTime;

        public bool NeedFocus;
        #endregion

        /// <summary>
        /// P4-1: the text input's own events, in the client's platform-independent types. Subscribe to these, not to the
        /// inner WinForms box (Native), so the box can be replaced (P4-3) without touching the callers. Setting Handled /
        /// KeyChar / SuppressKeyPress / IsInputKey works as before.
        /// </summary>
        public event EventHandler<KeyPressEventArgs> InputKeyPress;
        public event EventHandler<KeyEventArgs> InputKeyDown, InputKeyUp;
        public event EventHandler<Client.Platform.MirPreviewKeyEventArgs> InputPreviewKeyDown;
        public event EventHandler<MouseEventArgs> InputMouseDown, InputMouseWheel, InputMouseMove, InputMouseUp;
        public event EventHandler<EventArgs> InputTextChanged, InputGotFocus, InputLostFocus;

        public DXTextBox()
        {
            DrawTexture = true;

#if WINDOWS
            if (Client.Platform.PlatformServices.OwnTextEditor)
                CreateOwnEditor();
            else
                CreateNativeBox();
#else
            // P4-7: off Windows there is no native box: always the client's own editor.
            CreateOwnEditor();
#endif

            Border = true;
            BorderColour = Constants.PrimaryColour;


            Font = new Font(Config.FontName, CEnvir.FontSize(10F));
            Editable = true;
        }

#if WINDOWS
        /// <summary>The WinForms game window the native box lives in (the native box needs one).</summary>
        private static TargetForm NativeForm => CEnvir.Target as TargetForm;

        private void CreateNativeBox()
        {
            Native = new MirTextBox(this)
            {
                Visible = false,
                BorderStyle = BorderStyle.None,
                AutoSize = false,
                Parent = NativeForm,
                BackColor = Color.Black,
                ForeColor = Color.White,
            };
            _input = new NativeTextInput(this, Native);
            Native.KeyPress += (o, e) =>
            {
                if (InputKeyPress == null) return;
                var args = Client.Platform.WinFormsInput.ToMir(e);
                InputKeyPress(this, args);
                Client.Platform.WinFormsInput.CopyBack(args, e);
            };
            Native.KeyDown += (o, e) =>
            {
                if (InputKeyDown == null) return;
                var args = Client.Platform.WinFormsInput.ToMir(e);
                InputKeyDown(this, args);
                Client.Platform.WinFormsInput.CopyBack(args, e);
            };
            Native.KeyUp += (o, e) =>
            {
                if (InputKeyUp == null) return;
                var args = Client.Platform.WinFormsInput.ToMir(e);
                InputKeyUp(this, args);
                Client.Platform.WinFormsInput.CopyBack(args, e);
            };
            Native.PreviewKeyDown += (o, e) =>
            {
                if (InputPreviewKeyDown == null) return;
                var args = Client.Platform.WinFormsInput.ToMir(e);
                InputPreviewKeyDown(this, args);
                if (args.IsInputKey) e.IsInputKey = true;
            };
            Native.MouseDown += (o, e) => InputMouseDown?.Invoke(this, Client.Platform.WinFormsInput.ToMir(e));
            Native.MouseWheel += (o, e) => InputMouseWheel?.Invoke(this, Client.Platform.WinFormsInput.ToMir(e));
            Native.MouseMove += (o, e) => InputMouseMove?.Invoke(this, Client.Platform.WinFormsInput.ToMir(e));
            Native.MouseUp += (o, e) => InputMouseUp?.Invoke(this, Client.Platform.WinFormsInput.ToMir(e));
            Native.TextChanged += (o, e) => InputTextChanged?.Invoke(this, e);
            Native.GotFocus += (o, e) => InputGotFocus?.Invoke(this, e);
            Native.LostFocus += (o, e) => InputLostFocus?.Invoke(this, e);
        }

#endif
        #region Methods

        private RenderTexture _textBoxTextureHandle;
#if WINDOWS
        private Font _nativeFont;
        private Font _nativeSourceFont;
        private float _nativeFontScale;
#endif

#if WINDOWS
        private void UpdateNativeFont()
        {
            if (Native == null || Font == null) return;
            float scale = CEnvir.Target?.TextRasterScale ?? 1F;
            if (_nativeSourceFont == Font && _nativeFontScale == scale) return;
            Font previous = _nativeFont;
            _nativeFont = RenderingPipelineManager.CreatePixelFont(Font, scale);
            _nativeSourceFont = Font;
            _nativeFontScale = scale;
            Native.Font = _nativeFont;
            previous?.Dispose();
        }

        private void SynchronizeNativeBounds()
        {
            if (Native == null || CEnvir.Target == null) return;

            UpdateNativeFont();

            Size logicalSize = SceneLayoutSize;
            Size clientSize = CEnvir.Target.ClientSize;

            float scaleX = logicalSize.Width > 0 ? clientSize.Width / (float)logicalSize.Width : 1F;
            float scaleY = logicalSize.Height > 0 ? clientSize.Height / (float)logicalSize.Height : 1F;

            bool insetBorder = Border && Native.Visible;
            int borderInset = insetBorder ? Math.Max(1, (int)Math.Ceiling(BorderSize)) : 0;
            int left = insetBorder
                ? (int)Math.Floor(DisplayArea.Left * scaleX) + borderInset
                : (int)Math.Round(DisplayArea.Left * scaleX);
            int top = insetBorder
                ? (int)Math.Floor(DisplayArea.Top * scaleY) + borderInset
                : (int)Math.Round(DisplayArea.Top * scaleY);
            int right = Border
                ? (int)Math.Floor(DisplayArea.Right * scaleX) - borderInset
                : (int)Math.Round(DisplayArea.Right * scaleX);
            int bottom = Border
                ? (int)Math.Floor(DisplayArea.Bottom * scaleY) - borderInset
                : (int)Math.Round(DisplayArea.Bottom * scaleY);

            Rectangle bounds = Rectangle.FromLTRB(
                left,
                top,
                Math.Max(left + 1, right),
                Math.Max(top + 1, bottom));

            if (Native.Bounds != bounds)
                Native.Bounds = bounds;
        }

        private int NativeMouseLocation(MouseEventArgs e)
        {
            Size logicalSize = SceneLayoutSize;
            Size clientSize = CEnvir.Target?.ClientSize ?? logicalSize;

            float scaleX = logicalSize.Width > 0 ? clientSize.Width / (float)logicalSize.Width : 1F;
            float scaleY = logicalSize.Height > 0 ? clientSize.Height / (float)logicalSize.Height : 1F;

            int x = (int)Math.Round(e.X * scaleX) - Native.Left;
            int y = (int)Math.Round(e.Y * scaleY) - Native.Top;

            return (x & 0xffff) | (y & 0xffff) << 16;
        }
#endif

        protected override void CreateTexture()
        {
            if (_own != null)
            {
                CreateOwnTexture();
                return;
            }

#if WINDOWS
            SynchronizeNativeBounds();
            // A box with no area yet (a page shown for the first time, a window being laid out): nothing to draw. A bitmap of
            // no size throws "Parameter is not valid" (user 2026-12-29: 「回复」 on a mail opens the send page).
            if (Native.Width <= 0 || Native.Height <= 0) return;
            if (!ControlTexture.IsValid || Native.Size != TextureSize)
            {
                DisposeTexture();
                TextureSize = Native.Size;
                _textBoxTextureHandle = RenderingPipelineManager.CreateTexture(TextureSize, RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);

                ControlTexture = _textBoxTextureHandle;
                RenderingPipelineManager.RegisterControlCache(this);
            }

            using (TextureLock textureLock = RenderingPipelineManager.LockTexture(_textBoxTextureHandle, TextureLockMode.Discard))
            {
                if (textureLock.DataPointer == IntPtr.Zero || textureLock.Pitch < TextureSize.Width * 4) return; // not locked: next frame
                using (Bitmap image = new Bitmap(TextureSize.Width, TextureSize.Height, textureLock.Pitch, PixelFormat.Format32bppArgb, textureLock.DataPointer))
                    Native.DrawToBitmap(image, new Rectangle(Point.Empty, TextureSize));
            }
#endif

            TextureValid = true;
            ExpireTime = CEnvir.Now + Config.CacheDuration;
        }
        public override void DisposeTexture()
        {
            if (_textBoxTextureHandle.IsValid)
            {
                RenderingPipelineManager.ReleaseTexture(_textBoxTextureHandle);
                _textBoxTextureHandle = default;
            }

            base.DisposeTexture();
        }
        public virtual void OnActivated()
        {
            if (_own != null)
            {
#if WINDOWS
                if (NativeForm != null && NativeForm.ActiveControl != null) NativeForm.ActiveControl = null;
#endif
                OwnActivated();
                return;
            }

#if WINDOWS
            if (Native.Visible != Editable)
                Native.Visible = Editable;

            SynchronizeNativeBounds();

            if (Native.Visible && NativeForm.ActiveControl != Native)
                NativeForm.ActiveControl = Native;
#endif
        }
        public virtual void OnDeactivated()
        {
            if (_own != null)
            {
                OwnDeactivated();
                return;
            }

#if WINDOWS
            if (Native.Visible)
            {
                TextureValid = false;
                InvalidateParentChildCache();
            }

            Native.Visible = false;
            SynchronizeNativeBounds();
            NativeForm.ActiveControl = null;
#endif
        }

        public override void OnMouseEnter()
        {
            base.OnMouseEnter();

            if (IsEnabled && Editable)
                Client.Platform.PlatformServices.Window?.ShowCursor(Client.Platform.MirCursor.IBeam, true);
        }
        public override void OnMouseLeave()
        {
            base.OnMouseLeave();

            Client.Platform.PlatformServices.Window?.ShowCursor(Client.Platform.MirCursor.Default, true);
        }

        protected internal override void UpdateDisplayArea()
        {
            Rectangle area = new Rectangle(Location, Size);

            if (Parent != null)
                area.Offset(Parent.DisplayArea.Location);

            DisplayArea = area;
        }


        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

        public override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (_own != null) { OwnMouseDown(e); return; }
#if WINDOWS
            if (!Native.Visible) return;

            int location = NativeMouseLocation(e);

            switch (e.Button)
            {
                case MouseButtons.Left:
                    SendMessage(Native.Handle, 0x201, e.Clicks, location);
                    break;
                case MouseButtons.Right:
                    SendMessage(Native.Handle, 0xA4, e.Clicks, location);
                    break;
            }
#endif
        }
        public override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_own != null) { OwnMouseMove(e); return; }
#if WINDOWS
            if (NativeForm.ActiveControl == Native) return;

            int location = NativeMouseLocation(e);


            SendMessage(Native.Handle, 0x200, e.Clicks, location);
#endif
        }
        public override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (_own != null) { OwnMouseUp(e); return; }
#if WINDOWS
            if (!Native.Visible) return;


            int location = NativeMouseLocation(e);

            switch (e.Button)
            {
                case MouseButtons.Left:
                    SendMessage(Native.Handle, 0x202, e.Clicks, location);
                    break;
                case MouseButtons.Right:
                    SendMessage(Native.Handle, 0xA5, e.Clicks, location);
                    break;
            }
#endif
        }

        public override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);

            if (_own != null) OwnMouseWheel(e);
        }

        public void NextTextBox()
        {
            DXTextBox next = null;
            bool found = false;

            foreach (DXControl control in Parent.Controls)
            {
                if (!(control is DXTextBox)) continue;

                if (!found)
                {
                    if (control == this)
                        found = true;
                    else if (next == null)
                    {
                        next = (DXTextBox)control;

                        if (!next.CanFocus())
                            next = null;
                    }

                    continue;
                }

                next = (DXTextBox)control;
                break;
            }

            next?.SetFocus();
        }
        public void PreviousTextBox()
        {
            DXTextBox previous = null;
            bool found = false;

            for (int i = Parent.Controls.Count - 1; i >= 0; i--)
            {
                DXControl control = Parent.Controls[i];
                if (!(control is DXTextBox)) continue;

                if (!found)
                {
                    if (control == this)
                        found = true;
                    else if (previous == null)
                    {
                        previous = (DXTextBox)control;
                        if (!previous.CanFocus())
                            previous = null;
                    }

                    continue;
                }

                previous = (DXTextBox)control;
                break;
            }

            previous?.SetFocus();
        }

        public bool CanFocus()
        {
            return IsVisible && Editable && IsEnabled;
        }
        public void SetFocus()
        {
            if (!CanFocus())
                NeedFocus = true;
            else
            {
                ActiveTextBox = this;
                TextBox.SelectAll();
            }
        }
        public void CheckFocus()
        {
            if (_input == null) return;

            if (CanFocus())
            {
                if (!NeedFocus) return;

                NeedFocus = false;
                SetFocus();

            }
            else if (ActiveTextBox == this)
                ActiveTextBox = null;
        }

        protected override void DrawControl()
        {
#if WINDOWS
            if (_own == null)
            {
                SynchronizeNativeBounds();
                if (Native.Visible) return;
            }
#endif
            if (!DrawTexture)
            {
                return;
            }

            if (!TextureValid)
            {
                CreateTexture();
            }

            float oldOpacity = RenderingPipelineManager.GetOpacity();

            RenderingPipelineManager.SetOpacity(Opacity);

            Rectangle clipped = Rectangle.Intersect(DisplayArea, ClipArea);
            if (clipped.Width > 0 && clipped.Height > 0)
            {
                float sx = TextureSize.Width / (float)DisplayArea.Width;
                float sy = TextureSize.Height / (float)DisplayArea.Height;
                Rectangle source = Rectangle.FromLTRB(
                    (int)Math.Round((clipped.Left - DisplayArea.Left) * sx),
                    (int)Math.Round((clipped.Top - DisplayArea.Top) * sy),
                    (int)Math.Round((clipped.Right - DisplayArea.Left) * sx),
                    (int)Math.Round((clipped.Bottom - DisplayArea.Top) * sy));
                RenderingPipelineManager.DrawDpiText(ControlTexture, source, clipped, DisplayArea.Location, false,
                    IsEnabled ? Color.White : Color.FromArgb(75, 75, 75));
            }

            RenderingPipelineManager.SetOpacity(oldOpacity);

            ExpireTime = CEnvir.Now + Config.CacheDuration;
        }
        #endregion

        #region IDisposable
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                _Editable = false;
                _Font?.Dispose();
                _Font = null;
                _KeepFocus = false;
                _MaxLength = 0;
                _Password = false;
                _ReadOnly = false;

#if WINDOWS
                if (_TextBox != null)
                {
                    if (!_TextBox.IsDisposed)
                        _TextBox.Dispose();
                    _TextBox = null;
                }
#endif
#if WINDOWS
                _nativeFont?.Dispose();
                _nativeFont = null;
                _nativeSourceFont = null;
#endif
                DisposeOwnEditor();

                Button = MouseButtons.None;
                ClickTime = DateTime.MinValue;
                NeedFocus = false;

                EditableChanged = null;
                FontChanged = null;
                KeepFocusChanged = null;
                MaxLengthChanged = null;
                PasswordChanged = null;
                ReadOnlyChanged = null;
#if WINDOWS
                TextBoxChanged = null;
#endif
            }

            if (_ActiveTextBox == this) _ActiveTextBox = null;
        }
        #endregion

#if WINDOWS
        /// <summary>ITextInput over the native box.</summary>
        private sealed class NativeTextInput : Client.Platform.ITextInput
        {
            private readonly DXTextBox _owner;
            private readonly MirTextBox _box;
            public NativeTextInput(DXTextBox owner, MirTextBox box) { _owner = owner; _box = box; }

            public string Text { get => _box.Text; set => _box.Text = value; }
            public int TextLength => _box.TextLength;
            public int SelectionStart { get => _box.SelectionStart; set => _box.SelectionStart = value; }
            public int SelectionLength { get => _box.SelectionLength; set => _box.SelectionLength = value; }
            public int MaxLength { get => _box.MaxLength; set => _box.MaxLength = value; }
            public bool Multiline { get => _box.Multiline; set => _box.Multiline = value; }
            public bool AcceptsReturn { get => _box.AcceptsReturn; set => _box.AcceptsReturn = value; }
            public Font Font { get => _owner.Font; set => _owner.Font = value; }
            public void SelectAll() => _box.SelectAll();
            public void SetSuggestion(string value) => _box.SetSuggestion(value);
            public int GetLineFromCharIndex(int index) => _box.GetLineFromCharIndex(index);

            private const int EM_GETFIRSTVISIBLELINE = 0x00CE, EM_LINESCROLL = 0x00B6;
            public int FirstVisibleLine => (int)SendMessage(_box.Handle, EM_GETFIRSTVISIBLELINE, 0, 0);
            public void ScrollLines(int lines) => SendMessage(_box.Handle, EM_LINESCROLL, 0, lines);
        }

        public class MirTextBox : TextBox
        {
            #region Properties
            public DXTextBox Owner;
            private string _SuggestionText = string.Empty;
            #endregion

            public MirTextBox(DXTextBox owner)
            {
                Owner = owner;
            }

            #region Methods

            public void SetSuggestion(string value)
            {
                value ??= string.Empty;
                if (_SuggestionText == value) return;

                _SuggestionText = value;
                Invalidate();
            }

            public void NextTextBox() => Owner.NextTextBox();
            public void PreviousTextBox() => Owner.PreviousTextBox();

            protected override void OnMouseClick(System.Windows.Forms.MouseEventArgs winArgs)
            {
                base.OnMouseClick(winArgs);
                MouseEventArgs e = Client.Platform.WinFormsInput.ToMir(winArgs);

                if (Owner == null) return;

                if (e.Button == Owner.Button && Owner.ClickTime.AddMilliseconds(Client.Platform.PlatformServices.DoubleClickTime) >= CEnvir.Now)
                    SelectAll();
                else
                {
                    Owner.Button = e.Button;
                    Owner.ClickTime = CEnvir.Now;
                }
            }

            protected override void OnKeyDown(System.Windows.Forms.KeyEventArgs winArgs)
            {
                base.OnKeyDown(winArgs);
                KeyEventArgs e = Client.Platform.WinFormsInput.ToMir(winArgs);

                if (Owner == null) return;
                if (e.Handled) return;

                CEnvir.Shift = e.Shift;
                CEnvir.Alt = e.Alt;
                CEnvir.Ctrl = e.Control;

                if (e.Alt && e.KeyCode == Keys.Enter)
                {
                    RenderingPipelineManager.ToggleFullScreen();
                    return;
                }

                switch (e.KeyCode)
                {
                    case Keys.F1:
                    case Keys.F2:
                    case Keys.F3:
                    case Keys.F4:
                    case Keys.F5:
                    case Keys.F6:
                    case Keys.F7:
                    case Keys.F8:
                    case Keys.F9:
                    case Keys.F10:
                    case Keys.F11:
                    case Keys.F12:
                    case Keys.Tab:
                    case Keys.Escape:

                        ActiveScene?.OnKeyDown(e);
                        Client.Platform.WinFormsInput.CopyBack(e, winArgs);

                        //Program.Target.CMain_KeyUp(Program.This, e); <-- Was KeyUp
                        break;
                }
            }
            protected override void OnKeyUp(System.Windows.Forms.KeyEventArgs winArgs)
            {
                base.OnKeyUp(winArgs);
                KeyEventArgs e = Client.Platform.WinFormsInput.ToMir(winArgs);

                if (Owner == null) return;

                if (!string.IsNullOrEmpty(_SuggestionText))
                    Invalidate();

                CEnvir.Shift = e.Shift;
                CEnvir.Alt = e.Alt;
                CEnvir.Ctrl = e.Control;

                switch (e.KeyCode)
                {
                    case Keys.F1:
                    case Keys.F2:
                    case Keys.F3:
                    case Keys.F4:
                    case Keys.F5:
                    case Keys.F6:
                    case Keys.F7:
                    case Keys.F8:
                    case Keys.F9:
                    case Keys.F10:
                    case Keys.F11:
                    case Keys.F12:
                    case Keys.Tab:
                    case Keys.Escape:

                        ActiveScene?.OnKeyUp(e);
                        Client.Platform.WinFormsInput.CopyBack(e, winArgs);

                        //Program.Target.CMain_KeyUp(Program.This, e);
                        break;
                }
            }
            protected override void OnPreviewKeyDown(PreviewKeyDownEventArgs e)
            {
                base.OnPreviewKeyDown(e);

                if (Owner?.Parent == null) return;

                if (e.KeyCode != System.Windows.Forms.Keys.Tab || AcceptsTab) return;
                if (e.IsInputKey) return;

                e.IsInputKey = false;

                if (e.Shift)
                    PreviousTextBox();
                else
                    NextTextBox();
            }
            protected override void OnTextChanged(EventArgs e)
            {
                base.OnTextChanged(e);

                if (Owner == null) return;

                Owner.TextureValid = false;
                Owner.InvalidateParentChildCache();
            }

            protected override void OnMouseUp(System.Windows.Forms.MouseEventArgs mevent)
            {
                base.OnMouseUp(mevent);

                if (!string.IsNullOrEmpty(_SuggestionText))
                    Invalidate();
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);

                const int WM_PAINT = 0x000F;
                if (m.Msg != WM_PAINT || string.IsNullOrEmpty(_SuggestionText) ||
                    SelectionLength != 0 || SelectionStart != TextLength) return;

                const int EM_POSFROMCHAR = 0x00D6;
                long position = SendMessage(Handle, EM_POSFROMCHAR, TextLength, 0).ToInt64();
                int x = (short)(position & 0xFFFF);
                int y = (short)((position >> 16) & 0xFFFF);

                if ((x < 0 || y < 0) && TextLength > 0)
                {
                    position = SendMessage(Handle, EM_POSFROMCHAR, TextLength - 1, 0).ToInt64();
                    x = (short)(position & 0xFFFF);
                    y = (short)((position >> 16) & 0xFFFF);

                    if (x >= 0 && y >= 0)
                        x += TextRenderer.MeasureText(Text.Substring(TextLength - 1), Font, Size.Empty,
                            System.Windows.Forms.TextFormatFlags.NoPadding | System.Windows.Forms.TextFormatFlags.NoPrefix).Width;
                }

                if (x < 0 || y < 0) return;

                using (Graphics graphics = CreateGraphics())
                {
                    TextRenderer.DrawText(graphics, _SuggestionText, Font, new Point(x + 1, y),
                        Color.Gray, System.Windows.Forms.TextFormatFlags.NoPadding | System.Windows.Forms.TextFormatFlags.NoPrefix);
                }
            }
            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);

                if (Owner == null) return;
                Owner.TextureValid = false;
            }

            #endregion

            #region IDisposable

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);

                if (disposing)
                {
                    _SuggestionText = null;
                    Owner = null;
                }
            }

            #endregion
        }
#endif
    }
}
