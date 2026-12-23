using System;
using System.Drawing;

namespace Client.Platform
{
    /// <summary>
    /// P4-3: the editable text of a DXTextBox, as the game code uses it (DXTextBox.TextBox). Implemented by the native
    /// WinForms box (Windows) and by the client's own editor (any OS), so callers do not depend on WinForms.
    /// </summary>
    public interface ITextInput
    {
        string Text { get; set; }
        int TextLength { get; }
        int SelectionStart { get; set; }
        int SelectionLength { get; set; }
        int MaxLength { get; set; }
        bool Multiline { get; set; }
        /// <summary>Enter adds a new line (multi-line boxes) instead of being passed on.</summary>
        bool AcceptsReturn { get; set; }
        /// <summary>The box's font (sets DXTextBox.Font).</summary>
        Font Font { get; set; }
        void SelectAll();
        /// <summary>Grey text shown after the caret when it is at the end (chat completion).</summary>
        void SetSuggestion(string value);
        /// <summary>The line (from 0) holding the character at <paramref name="index"/>.</summary>
        int GetLineFromCharIndex(int index);
        /// <summary>The first line shown in a multi-line box.</summary>
        int FirstVisibleLine { get; }
        /// <summary>Scrolls a multi-line box by <paramref name="lines"/> (negative: up).</summary>
        void ScrollLines(int lines);
    }
}
