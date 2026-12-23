using System;
using System.Collections.Generic;
using System.Text;

namespace Client.Platform
{
    /// <summary>The system clipboard's text (Windows: WinForms Clipboard; other systems: their own).</summary>
    public interface IClipboardText
    {
        string GetText();
        void SetText(string text);
    }

    /// <summary>
    /// P4-3: what a text box does with keys and characters, without drawing (the client's own editor; tested by T-EDIT).
    /// Follows the WinForms TextBox: MaxLength limits typing and pasting but not setting Text; a single-line box ignores
    /// Enter and pastes only the first line; Ctrl+A/C/X/V/Z; Ctrl+arrows move by words; Backspace/Delete; Home/End and
    /// Up/Down use the line layout the view supplies. A password box never copies or cuts.
    /// </summary>
    public sealed class TextEditModel
    {
        private string _text = "";
        private readonly Stack<(string Text, int Caret, int Anchor)> _undo = new();

        /// <summary>The text changed (typing, pasting, or setting Text).</summary>
        public event Action Changed;
        /// <summary>The caret or selection moved.</summary>
        public event Action CaretMoved;

        public IClipboardText Clipboard { get; set; }
        /// <summary>0 means the WinForms default, 32767.</summary>
        public int MaxLength { get; set; } = 32767;
        public bool Multiline { get; set; }
        public bool AcceptsReturn { get; set; }
        public bool ReadOnly { get; set; }
        public bool Password { get; set; }

        /// <summary>The view's line layout: the [start, end) of the visual line holding an index (null: the whole text is one line per '\n').</summary>
        public Func<int, (int Start, int End)> LineBounds { get; set; }
        /// <summary>The view's vertical move: the index one visual line up (-1) or down (+1) from an index, keeping the x position.</summary>
        public Func<int, int, int> MoveVertically { get; set; }

        public int Caret { get; private set; }
        public int Anchor { get; private set; }
        public int SelectionStart => Math.Min(Caret, Anchor);
        public int SelectionLength => Math.Abs(Caret - Anchor);
        public string SelectedText => _text.Substring(SelectionStart, SelectionLength);
        private int Limit => MaxLength <= 0 ? 32767 : MaxLength;

        public string Text
        {
            get => _text;
            set
            {
                value ??= "";
                if (value == _text) return;
                _text = value;
                _undo.Clear();
                Caret = Anchor = 0; // as WinForms: setting Text puts the caret at the start
                Changed?.Invoke();
                CaretMoved?.Invoke();
            }
        }

        public void Select(int start, int length)
        {
            start = Math.Clamp(start, 0, _text.Length);
            length = Math.Clamp(length, 0, _text.Length - start);
            Anchor = start;
            Caret = start + length;
            CaretMoved?.Invoke();
        }

        /// <summary>Selects from <paramref name="anchor"/> to <paramref name="caret"/> (the caret may be before the anchor: a drag to the left).</summary>
        public void SelectRange(int anchor, int caret)
        {
            anchor = Math.Clamp(anchor, 0, _text.Length);
            caret = Math.Clamp(caret, 0, _text.Length);
            if (anchor == Anchor && caret == Caret) return;
            Anchor = anchor;
            Caret = caret;
            CaretMoved?.Invoke();
        }

        public void SetSelectionStart(int start) => Select(start, 0);
        public void SetSelectionLength(int length) => Select(SelectionStart, length);
        public void SelectAll() => Select(0, _text.Length);

        private void MoveTo(int index, bool extend)
        {
            Caret = Math.Clamp(index, 0, _text.Length);
            if (!extend) Anchor = Caret;
            CaretMoved?.Invoke();
        }

        /// <summary>Replaces the selection with <paramref name="value"/> as typing does (limits, single line). False when nothing changed.</summary>
        public bool Insert(string value)
        {
            if (ReadOnly) return false;
            value ??= "";
            value = value.Replace("\r\n", "\n").Replace('\r', '\n');
            if (!Multiline)
            {
                int nl = value.IndexOf('\n');
                if (nl >= 0) value = value.Substring(0, nl);
            }
            else value = value.Replace("\n", "\r\n"); // line breaks as the WinForms box keeps them, on every system

            int room = Limit - (_text.Length - SelectionLength);
            if (room < value.Length) value = value.Substring(0, Math.Max(0, room));
            if (value.Length > 0 && char.IsHighSurrogate(value[^1])) value = value.Substring(0, value.Length - 1);
            if (value.Length == 0 && SelectionLength == 0) return false;

            Remember();
            int start = SelectionStart;
            _text = _text.Remove(start, SelectionLength).Insert(start, value);
            Caret = Anchor = start + value.Length;
            Changed?.Invoke();
            CaretMoved?.Invoke();
            return true;
        }

        private void Remember()
        {
            _undo.Push((_text, Caret, Anchor));
            if (_undo.Count > 100)
            {
                var keep = _undo.ToArray();
                _undo.Clear();
                for (int i = 49; i >= 0; i--) _undo.Push(keep[i]);
            }
        }

        public bool Undo()
        {
            if (ReadOnly || _undo.Count == 0) return false;
            (string text, int caret, int anchor) = _undo.Pop();
            _text = text; Caret = caret; Anchor = anchor;
            Changed?.Invoke();
            CaretMoved?.Invoke();
            return true;
        }

        private bool DeleteRange(int start, int length)
        {
            if (ReadOnly || length <= 0) return false;
            Remember();
            _text = _text.Remove(start, length);
            Caret = Anchor = start;
            Changed?.Invoke();
            CaretMoved?.Invoke();
            return true;
        }

        /// <summary>One text element left of an index (a surrogate pair or "\r\n" counts as one).</summary>
        private int Previous(int index)
        {
            if (index <= 0) return 0;
            if (index >= 2 && (char.IsSurrogatePair(_text[index - 2], _text[index - 1]) || _text[index - 2] == '\r' && _text[index - 1] == '\n')) return index - 2;
            return index - 1;
        }

        private int Next(int index)
        {
            if (index >= _text.Length) return _text.Length;
            if (index + 1 < _text.Length && (char.IsSurrogatePair(_text[index], _text[index + 1]) || _text[index] == '\r' && _text[index + 1] == '\n')) return index + 2;
            return index + 1;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c > 0x2E80;

        private int PreviousWord(int index)
        {
            while (index > 0 && !IsWordChar(_text[index - 1])) index--;
            while (index > 0 && IsWordChar(_text[index - 1])) index--;
            return index;
        }

        private int NextWord(int index)
        {
            while (index < _text.Length && IsWordChar(_text[index])) index++;
            while (index < _text.Length && !IsWordChar(_text[index])) index++;
            return index;
        }

        private (int Start, int End) Line(int index)
        {
            if (LineBounds != null) return LineBounds(index);
            int start = index == 0 ? 0 : _text.LastIndexOf('\n', index - 1) + 1;
            int end = _text.IndexOf('\n', index);
            if (end < 0) end = _text.Length;
            else if (end > 0 && _text[end - 1] == '\r') end--;
            return (start, end);
        }

        /// <summary>Editing and moving keys. True when the key was used (the caller then does not pass it on).</summary>
        public bool KeyDown(MirKeys key, bool shift, bool control)
        {
            switch (key)
            {
                case MirKeys.Left:
                    if (!shift && SelectionLength > 0) { MoveTo(SelectionStart, false); return true; }
                    MoveTo(control ? PreviousWord(Caret) : Previous(Caret), shift); return true;
                case MirKeys.Right:
                    if (!shift && SelectionLength > 0) { MoveTo(SelectionStart + SelectionLength, false); return true; }
                    MoveTo(control ? NextWord(Caret) : Next(Caret), shift); return true;
                case MirKeys.Home:
                    MoveTo(control ? 0 : Line(Caret).Start, shift); return true;
                case MirKeys.End:
                    MoveTo(control ? _text.Length : Line(Caret).End, shift); return true;
                case MirKeys.Up:
                case MirKeys.Down:
                    if (!Multiline) return false;
                    int dir = key == MirKeys.Up ? -1 : 1;
                    MoveTo(MoveVertically != null ? MoveVertically(Caret, dir) : Caret, shift); return true;
                case MirKeys.Delete:
                    if (shift && !control) return Cut();
                    if (SelectionLength > 0) { DeleteRange(SelectionStart, SelectionLength); return true; }
                    int to = control ? NextWord(Caret) : Next(Caret);
                    DeleteRange(Caret, to - Caret); return true;
                case MirKeys.Insert:
                    if (control) return Copy();
                    if (shift) return Paste();
                    return false;
                case MirKeys.A when control: SelectAll(); return true;
                case MirKeys.C when control: return Copy();
                case MirKeys.X when control: return Cut();
                case MirKeys.V when control: return Paste();
                case MirKeys.Z when control: Undo(); return true;
                case MirKeys.Back when control:
                    if (SelectionLength > 0) { DeleteRange(SelectionStart, SelectionLength); return true; }
                    int from = PreviousWord(Caret);
                    DeleteRange(from, Caret - from); return true;
            }
            return false;
        }

        /// <summary>A typed character (after the key handlers had their turn). True when it was used.</summary>
        public bool KeyChar(char c)
        {
            switch (c)
            {
                case '\b':
                    if (SelectionLength > 0) return DeleteRange(SelectionStart, SelectionLength);
                    int from = Previous(Caret);
                    return DeleteRange(from, Caret - from);
                case '\r':
                case '\n':
                    return Multiline && AcceptsReturn && Insert("\n");
                case '\t':
                    return false;
            }
            if (char.IsControl(c)) return false; // Ctrl+letters arrive as control characters: handled in KeyDown
            return Insert(c.ToString());
        }

        public bool Copy()
        {
            if (Password || SelectionLength == 0 || Clipboard == null) return false;
            Clipboard.SetText(SelectedText);
            return true;
        }

        public bool Cut()
        {
            if (Password || ReadOnly || SelectionLength == 0 || Clipboard == null) return false;
            Clipboard.SetText(SelectedText);
            return DeleteRange(SelectionStart, SelectionLength);
        }

        public bool Paste()
        {
            string text = Clipboard?.GetText();
            if (string.IsNullOrEmpty(text)) return false;
            return Insert(text);
        }

        /// <summary>The text as shown: a password box shows one mark per character.</summary>
        public string DisplayText => Password ? new string('●', _text.Length) : _text;
    }
}
