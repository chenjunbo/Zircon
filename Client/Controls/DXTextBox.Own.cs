using Client.Envir;
using Client.Platform;
using Shared.Rendering;
using System;
using System.Collections.Generic;
using System.Drawing;
using Font = System.Drawing.Font;

namespace Client.Controls
{
    /// <summary>
    /// P4-3: the client's own editor in a DXTextBox (PlatformServices.OwnTextEditor, Config [Graphics] TextInput=Own; always
    /// off Windows). The text, caret and selection live in a TextEditModel; the box draws them into its texture with
    /// MirText (GDI or Skia), takes keys from the game window (TargetForm sends them here while the box has focus) and
    /// lets the system's input method compose text at the caret.
    /// </summary>
    public partial class DXTextBox
    {
        private TextEditModel _own;
        private OwnTextInput _ownInput;
        private Font _ownFont;
        private Font _ownSourceFont;
        private float _ownFontScale;
        private List<VisualLine> _lines;
        private int _firstLine;
        private int _scrollX;
        private bool _ownDragging;
        private bool _caretOn = true;

        private static UiTimer _caretTimer;

        /// <summary>This box uses the client's own editor (not the native WinForms box).</summary>
        public bool UsesOwnEditor => _own != null;

        /// <summary>A line as shown: [Start, End) of the text, and each caret position's x in pixels (End - Start + 1 values).</summary>
        private sealed class VisualLine
        {
            public int Start, End;
            public int[] X;
        }

        private sealed class OwnTextInput : ITextInput
        {
            private readonly DXTextBox _box;
            public OwnTextInput(DXTextBox box) { _box = box; }
            private TextEditModel M => _box._own;

            public string Text { get => M.Text; set => M.Text = value; }
            public int TextLength => M.Text.Length;
            public int SelectionStart { get => M.SelectionStart; set => M.SetSelectionStart(value); }
            public int SelectionLength { get => M.SelectionLength; set => M.SetSelectionLength(value); }
            public int MaxLength { get => M.MaxLength; set => M.MaxLength = value; }
            public bool Multiline { get => M.Multiline; set { M.Multiline = value; _box.OwnLayoutChanged(); _box.Size = _box.Size; } }
            public bool AcceptsReturn { get => M.AcceptsReturn; set => M.AcceptsReturn = value; }
            public Font Font { get => _box.Font; set => _box.Font = value; }
            public string Suggestion = "";
            public void SelectAll() => M.SelectAll();
            public void SetSuggestion(string value)
            {
                value ??= "";
                if (Suggestion == value) return;
                Suggestion = value;
                _box.OwnRedraw();
            }
            public int GetLineFromCharIndex(int index) => _box.OwnLineOf(index);
            public int FirstVisibleLine => _box._firstLine;
            public void ScrollLines(int lines) => _box.OwnScrollTo(_box._firstLine + lines);
        }

        private void CreateOwnEditor()
        {
            _own = new TextEditModel { Clipboard = PlatformServices.Clipboard };
            _ownInput = new OwnTextInput(this);
            _input = _ownInput;
            _own.Changed += () =>
            {
                OwnLayoutChanged();
                InputTextChanged?.Invoke(this, EventArgs.Empty);
            };
            _own.CaretMoved += () =>
            {
                _caretOn = true;
                OwnKeepCaretVisible();
                OwnRedraw();
            };
            _own.MoveVertically = OwnMoveVertically;
            _own.LineBounds = i => { VisualLine line = OwnLines()[OwnLineOf(i)]; return (line.Start, OwnLineEnd(line)); };
        }

        private void OwnRedraw()
        {
            TextureValid = false;
            InvalidateParentChildCache();
        }

        private void OwnLayoutChanged()
        {
            _lines = null;
            OwnKeepCaretVisible();
            OwnRedraw();
        }

        /// <summary>Window pixels per scene pixel (the text is drawn at window resolution, as the native box was).</summary>
        private float OwnScale
        {
            get
            {
                Size logical = SceneLayoutSize;
                Size client = CEnvir.Target?.ClientSize ?? logical;
                // The texture is in drawing-surface pixels (twice the window's points on a Retina Mac), as the text is.
                float ratio = CEnvir.Target?.PixelRatio ?? 1F;
                return (logical.Width > 0 ? client.Width / (float)logical.Width : 1F) * ratio;
            }
        }

        private Font OwnFont()
        {
            float scale = CEnvir.Target?.TextRasterScale ?? 1F;
            if (PlatformServices.Touch != null) scale = Math.Min(scale, OwnScale); // a small phone screen shows the game smaller than 1:1
            if (_ownFont != null && _ownSourceFont == Font && _ownFontScale == scale) return _ownFont;
            _ownFont?.Dispose();
            _ownFont = RenderingPipelineManager.CreatePixelFont(Font, scale);
            _ownSourceFont = Font;
            _ownFontScale = scale;
            _lines = null;
            return _ownFont;
        }

        /// <summary>One line's height in window pixels.</summary>
        private int OwnLineHeight()
        {
            Font font = OwnFont();
            if (MirText.Engine == TextEngine.Skia)
                return (int)Math.Ceiling(SkiaText.LineMetrics(MirFontSpec.From(font)).LineHeight);
            return font.Height;
        }

        private int OwnInset => Border ? Math.Max(1, (int)Math.Ceiling(BorderSize)) + 1 : 1;

        private Size OwnTextureSize()
        {
            float scale = OwnScale;
            return new Size(Math.Max(1, (int)Math.Round(DisplayArea.Width * scale)), Math.Max(1, (int)Math.Round(DisplayArea.Height * scale)));
        }

        private const MirTextFormat MeasureFormat = MirTextFormat.NoPadding | MirTextFormat.NoPrefix | MirTextFormat.SingleLine;

        private int OwnWidth(string text) =>
            text.Length == 0 ? 0 : MirText.MeasureText(text, OwnFont(), Size.Empty, MeasureFormat).Width;

        private List<VisualLine> OwnLines()
        {
            if (_lines != null) return _lines;

            string text = _own.DisplayText;
            var lines = new List<VisualLine>();
            int wrap = _own.Multiline ? Math.Max(8, OwnTextureSize().Width - OwnInset * 2) : int.MaxValue;

            int start = 0;
            while (true)
            {
                int hardEnd = _own.Multiline ? text.IndexOf('\n', start) : -1;
                int next = hardEnd < 0 ? text.Length : hardEnd + 1;
                if (hardEnd > start && text[hardEnd - 1] == '\r') hardEnd--;
                if (hardEnd < 0) hardEnd = text.Length;

                // Wrap [start, hardEnd) to the box's width: break after the last space, or between characters.
                int lineStart = start;
                while (true)
                {
                    var xs = new List<int> { 0 };
                    int end = lineStart, lastSpace = -1;
                    while (end < hardEnd)
                    {
                        int step = end + 1 < hardEnd && char.IsSurrogatePair(text[end], text[end + 1]) ? 2 : 1;
                        int width = OwnWidth(text.Substring(lineStart, end + step - lineStart));
                        if (width > wrap && end > lineStart)
                        {
                            if (char.IsWhiteSpace(text[end]))
                            {
                                // A space that does not fit hangs at the end of the line (it is not shown at the next one's start).
                                xs.Add(xs[^1]);
                                end++;
                            }
                            else if (lastSpace > lineStart)
                            {
                                xs.RemoveRange(lastSpace - lineStart + 1, xs.Count - (lastSpace - lineStart + 1));
                                end = lastSpace;
                            }
                            break;
                        }
                        for (int s = 1; s < step; s++) xs.Add(xs[^1]);
                        xs.Add(width);
                        end += step;
                        if (char.IsWhiteSpace(text[end - 1])) lastSpace = end;
                    }
                    lines.Add(new VisualLine { Start = lineStart, End = end, X = xs.ToArray() });
                    if (end >= hardEnd) break;
                    lineStart = end;
                }

                if (next >= text.Length && hardEnd >= text.Length) break;
                start = next;
                if (start >= text.Length) { lines.Add(new VisualLine { Start = text.Length, End = text.Length, X = new[] { 0 } }); break; }
            }

            _lines = lines;
            return lines;
        }

        private int OwnLineOf(int index)
        {
            List<VisualLine> lines = OwnLines();
            for (int i = lines.Count - 1; i >= 0; i--)
                if (index >= lines[i].Start) return i;
            return 0;
        }

        private int OwnX(int index)
        {
            VisualLine line = OwnLines()[OwnLineOf(index)];
            return line.X[Math.Clamp(index - line.Start, 0, line.X.Length - 1)];
        }

        /// <summary>
        /// The last caret position that shows on this line. A wrapped line's end is also the next line's start, so the
        /// caret stops before its last character (a space, usually), and End / Up / Down / clicks keep to the line.
        /// </summary>
        private int OwnLineEnd(VisualLine line)
        {
            string text = _own.Text;
            bool wrapped = line.End < text.Length && text[line.End] != '\r' && text[line.End] != '\n';
            return wrapped && line.End > line.Start ? line.End - 1 : line.End;
        }

        private int OwnIndexAt(VisualLine line, int x)
        {
            int end = OwnLineEnd(line);
            for (int i = 0; i < end - line.Start; i++)
                if (x < (line.X[i] + line.X[i + 1]) / 2) return line.Start + i;
            return end;
        }

        private int OwnMoveVertically(int index, int direction)
        {
            List<VisualLine> lines = OwnLines();
            int target = OwnLineOf(index) + direction;
            if (target < 0) return 0;
            if (target >= lines.Count) return _own.Text.Length;
            return OwnIndexAt(lines[target], OwnX(index));
        }

        private int OwnVisibleLines => Math.Max(1, (OwnTextureSize().Height - OwnInset * 2) / Math.Max(1, OwnLineHeight()));

        private void OwnScrollTo(int line)
        {
            int max = Math.Max(0, OwnLines().Count - OwnVisibleLines);
            line = Math.Clamp(line, 0, max);
            if (line == _firstLine) return;
            _firstLine = line;
            OwnRedraw();
        }

        private void OwnKeepCaretVisible()
        {
            if (_own == null || CEnvir.Target == null) return;
            if (_own.Multiline)
            {
                int line = OwnLineOf(_own.Caret);
                if (line < _firstLine) _firstLine = line;
                else if (line >= _firstLine + OwnVisibleLines) _firstLine = line - OwnVisibleLines + 1;
                _scrollX = 0;
            }
            else
            {
                int room = OwnTextureSize().Width - OwnInset * 2 - 1;
                int x = OwnX(_own.Caret);
                if (x - _scrollX > room) _scrollX = x - room;
                if (x < _scrollX) _scrollX = Math.Max(0, x - room / 3);
                int full = OwnX(_own.Text.Length);
                if (full - _scrollX < room) _scrollX = Math.Max(0, full - room);
            }
        }

        private void CreateOwnTexture()
        {
            Size size = OwnTextureSize();
            if (!ControlTexture.IsValid || size != TextureSize)
            {
                DisposeTexture();
                TextureSize = size;
                _textBoxTextureHandle = RenderingPipelineManager.CreateTexture(TextureSize, RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);
                ControlTexture = _textBoxTextureHandle;
                RenderingPipelineManager.RegisterControlCache(this);
                _lines = null;
            }

            Font font = OwnFont();
            string text = _own.DisplayText;
            List<VisualLine> lines = OwnLines();
            int lineHeight = Math.Max(1, OwnLineHeight());
            int inset = OwnInset;
            bool focused = ActiveTextBox == this && Editable;
            int selStart = _own.SelectionStart, selEnd = selStart + _own.SelectionLength;
            Color back = BackColour.A == 0 ? Color.Black : BackColour;
            Color highlight = Color.FromArgb(255, 0, 120, 215);

            using (TextureLock textureLock = RenderingPipelineManager.LockTexture(_textBoxTextureHandle, TextureLockMode.Discard))
            using (ITextCanvas canvas = MirText.OpenCanvas(textureLock.DataPointer, TextureSize.Width, TextureSize.Height, textureLock.Pitch, back))
            {
                int top = OwnTop(lineHeight);
                for (int i = _firstLine; i < lines.Count; i++)
                {
                    int y = top + (i - _firstLine) * lineHeight;
                    if (y >= TextureSize.Height) break;
                    VisualLine line = lines[i];
                    int left = inset - _scrollX;

                    string shown = text.Substring(line.Start, line.End - line.Start);
                    canvas.DrawText(shown, font, new Rectangle(left, y, Math.Max(1, line.X[^1] + 4), lineHeight), ForeColour, MeasureFormat);

                    int a = Math.Max(selStart, line.Start), b = Math.Min(selEnd, line.End);
                    if (focused && a < b)
                    {
                        int x1 = left + line.X[a - line.Start], x2 = left + line.X[b - line.Start];
                        canvas.FillRectangle(new Rectangle(x1, y, Math.Max(1, x2 - x1), lineHeight), highlight);
                        canvas.DrawText(text.Substring(a, b - a), font, new Rectangle(x1, y, Math.Max(1, x2 - x1 + 4), lineHeight), Color.White, MeasureFormat);
                    }

                    if (i == lines.Count - 1 && _ownInput.Suggestion.Length > 0 && _own.SelectionLength == 0 && _own.Caret == _own.Text.Length)
                        canvas.DrawText(_ownInput.Suggestion, font, new Rectangle(left + line.X[^1] + 1, y, OwnWidth(_ownInput.Suggestion) + 4, lineHeight), Color.Gray, MeasureFormat);
                }

                if (focused && _caretOn && !ReadOnly)
                {
                    int line = OwnLineOf(_own.Caret);
                    int x = inset - _scrollX + OwnX(_own.Caret);
                    int y = top + (line - _firstLine) * lineHeight;
                    if (y + lineHeight > 0 && y < TextureSize.Height)
                        canvas.FillRectangle(new Rectangle(Math.Min(x, TextureSize.Width - 1), y, 1, lineHeight), ForeColour);
                }
            }

            TextureValid = true;
            ExpireTime = CEnvir.Now + Config.CacheTime();
            OwnPlaceInputMethod();
        }

        /// <summary>Where the first line starts. One line sits in the middle, also when a phone's font makes it taller than the box:
        /// what is over is mostly the empty space above and below the letters.</summary>
        private int OwnTop(int lineHeight) => _own.Multiline ? OwnInset : CentredTop(TextureSize.Height, lineHeight);
        public static int CentredTop(int box, int line) => (int)Math.Floor((box - line) / 2F);

        /// <summary>The IME shows its composition and candidates at the caret.</summary>
        private void OwnPlaceInputMethod()
        {
            if (ActiveTextBox != this || PlatformServices.Window == null) return;
            float scale = OwnScale;
            int lineHeight = OwnLineHeight();
            int line = OwnLineOf(_own.Caret);
            int top = OwnTop(lineHeight);
            int x = (int)Math.Round(DisplayArea.Left * scale) + OwnInset - _scrollX + OwnX(_own.Caret);
            int y = (int)Math.Round(DisplayArea.Top * scale) + top + (line - _firstLine) * lineHeight;
            float ratio = Math.Max(1F, CEnvir.Target?.PixelRatio ?? 1F); // the input method works in window points
            PlatformServices.Window.SetTextInputArea(new Rectangle((int)(x / ratio), (int)(y / ratio), 1, Math.Max(1, (int)Math.Ceiling(lineHeight / ratio))));
        }

        private void OwnActivated()
        {
            _caretOn = true;
            if (_caretTimer == null)
            {
                _caretTimer = new UiTimer { Interval = 530 };
                _caretTimer.Tick += (o, e) =>
                {
                    if (ActiveTextBox is not { UsesOwnEditor: true } box) return;
                    box._caretOn = !box._caretOn;
                    box.OwnRedraw();
                };
            }
            _caretTimer.Start();
            OwnPlaceInputMethod(); // first: a phone's keyboard moves the picture by the place known when it opens
            if (Editable && !ReadOnly) PlatformServices.Window?.StartTextInput();
            OwnRedraw();
            InputGotFocus?.Invoke(this, EventArgs.Empty);
        }

        private void OwnDeactivated()
        {
            _ownDragging = false;
            _caretTimer?.Stop();
            PlatformServices.Window?.StopTextInput();
            OwnRedraw();
            InputLostFocus?.Invoke(this, EventArgs.Empty);
        }

        private static bool IsSceneKey(MirKeys key) =>
            key is >= MirKeys.F1 and <= MirKeys.F12 or MirKeys.Escape;

        /// <summary>A key went down while this box has focus (from the game window).</summary>
        public void OwnKeyDown(KeyEventArgs e)
        {
            CEnvir.Shift = e.Shift;
            CEnvir.Alt = e.Alt;
            CEnvir.Ctrl = e.Control;

            if (e.KeyCode == MirKeys.Tab)
            {
                var preview = new MirPreviewKeyEventArgs(e.KeyData);
                InputPreviewKeyDown?.Invoke(this, preview);
                if (!preview.IsInputKey && Parent != null)
                {
                    if (e.Shift) PreviousTextBox(); else NextTextBox();
                    e.SuppressKeyPress = true;
                    ActiveScene?.OnKeyDown(e);
                    return;
                }
            }

            InputKeyDown?.Invoke(this, e);
            if (e.Handled) return;

            if (IsSceneKey(e.KeyCode) || e.KeyCode == MirKeys.Tab)
            {
                ActiveScene?.OnKeyDown(e);
                return;
            }

            if (!Editable) return;
            if (_own.KeyDown(e.KeyCode, e.Shift, e.Control || Client.Platform.GameInput.Command))
                e.Handled = true;
        }

        public void OwnKeyUp(KeyEventArgs e)
        {
            CEnvir.Shift = e.Shift;
            CEnvir.Alt = e.Alt;
            CEnvir.Ctrl = e.Control;

            InputKeyUp?.Invoke(this, e);
            if (e.Handled) return;

            if (IsSceneKey(e.KeyCode) || e.KeyCode == MirKeys.Tab)
                ActiveScene?.OnKeyUp(e);
        }

        public void OwnKeyPress(KeyPressEventArgs e)
        {
            InputKeyPress?.Invoke(this, e);
            if (e.Handled || !Editable) return;
            if (e.KeyChar == (char)27) return; // Escape
            if (_own.KeyChar(e.KeyChar)) e.Handled = true;
        }

        private int OwnIndexAtMouse(MouseEventArgs e)
        {
            float scale = OwnScale;
            int x = (int)Math.Round((e.X - DisplayArea.Left) * scale) - OwnInset + _scrollX;
            int y = (int)Math.Round((e.Y - DisplayArea.Top) * scale);
            List<VisualLine> lines = OwnLines();
            int lineHeight = Math.Max(1, OwnLineHeight());
            int line = _own.Multiline ? _firstLine + (y - OwnInset) / lineHeight : 0;
            if (y < OwnInset && _own.Multiline) line = _firstLine - 1;
            line = Math.Clamp(line, 0, lines.Count - 1);
            return OwnIndexAt(lines[line], x);
        }

        private void OwnMouseDown(MouseEventArgs e)
        {
            InputMouseDown?.Invoke(this, e);
            if (e.Button != MirMouseButtons.Left || !Editable) return;
            if (PlatformServices.Touch != null && ActiveTextBox == this && !ReadOnly) PlatformServices.Window?.StartTextInput(); // the keyboard was put away

            if (e.Button == Button && ClickTime.AddMilliseconds(PlatformServices.DoubleClickTime) >= CEnvir.Now)
            {
                _own.SelectAll();
                ClickTime = DateTime.MinValue;
                return;
            }
            Button = e.Button;
            ClickTime = CEnvir.Now;

            int index = OwnIndexAtMouse(e);
            if (CEnvir.Shift) _own.SelectRange(_own.Anchor, index);
            else _own.SetSelectionStart(index);
            _ownDragging = true;
        }

        private void OwnMouseMove(MouseEventArgs e)
        {
            InputMouseMove?.Invoke(this, e);
            // Every frame the scene is told where the mouse is, without its buttons: that does not end a drag.
            if (!_ownDragging || (e.Button & MirMouseButtons.Left) == 0) return;

            int anchor = _own.Anchor, index = OwnIndexAtMouse(e);
            if (_own.Multiline)
            {
                float scale = OwnScale;
                int y = (int)Math.Round((e.Y - DisplayArea.Top) * scale);
                if (y < 0) OwnScrollTo(_firstLine - 1);
                else if (y > OwnTextureSize().Height) OwnScrollTo(_firstLine + 1);
            }
            // The anchor stays where the drag began; the caret follows the mouse.
            _own.SelectRange(anchor, index);
        }

        public override void OnLostFocus()
        {
            base.OnLostFocus();
            _ownDragging = false;
        }

        private void OwnMouseUp(MouseEventArgs e)
        {
            _ownDragging = false;
            InputMouseUp?.Invoke(this, e);
        }

        private void OwnMouseWheel(MouseEventArgs e)
        {
            InputMouseWheel?.Invoke(this, e);
            if (_own.Multiline)
                OwnScrollTo(_firstLine - Math.Sign(e.Delta) * 3);
        }

        private void DisposeOwnEditor()
        {
            if (ActiveTextBox == this) _caretTimer?.Stop();
            _ownFont?.Dispose();
            _ownFont = null;
            _ownSourceFont = null;
            _lines = null;
        }
    }
}
