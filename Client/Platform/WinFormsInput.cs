using WF = System.Windows.Forms;

namespace Client.Platform
{
    /// <summary>The Windows clipboard through WinForms (the game thread is STA).</summary>
    public sealed class WinFormsClipboard : IClipboardText
    {
        public string GetText()
        {
            try { return WF.Clipboard.ContainsText() ? WF.Clipboard.GetText() : ""; }
            catch (System.Runtime.InteropServices.ExternalException) { return ""; }
        }

        public void SetText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { WF.Clipboard.SetText(text); }
            catch (System.Runtime.InteropServices.ExternalException) { }
        }
    }

    /// <summary>P4-1: converts WinForms input events to the client's own types (the only place that maps them).</summary>
    public static class WinFormsInput
    {
        public static MirMouseButtons ToMir(WF.MouseButtons buttons) => (MirMouseButtons)(int)buttons;
        public static MirKeys ToMir(WF.Keys keys) => (MirKeys)(int)keys;
        public static WF.Keys ToWinForms(MirKeys keys) => (WF.Keys)(int)keys;

        public static MirMouseEventArgs ToMir(WF.MouseEventArgs e) => new MirMouseEventArgs(ToMir(e.Button), e.Clicks, e.X, e.Y, e.Delta);
        /// <summary>Carries Handled / SuppressKeyPress over, so code after an earlier handler sees what it decided.</summary>
        public static MirKeyEventArgs ToMir(WF.KeyEventArgs e) => new MirKeyEventArgs(ToMir(e.KeyData)) { Handled = e.Handled, SuppressKeyPress = e.SuppressKeyPress };
        public static MirKeyPressEventArgs ToMir(WF.KeyPressEventArgs e) => new MirKeyPressEventArgs(e.KeyChar) { Handled = e.Handled };
        public static MirPreviewKeyEventArgs ToMir(WF.PreviewKeyDownEventArgs e) => new MirPreviewKeyEventArgs(ToMir(e.KeyData)) { IsInputKey = e.IsInputKey };

        /// <summary>Copies back what the game decided (handled / suppressed / replaced character).</summary>
        public static void CopyBack(MirKeyEventArgs from, WF.KeyEventArgs to)
        {
            if (from.SuppressKeyPress) to.SuppressKeyPress = true;
            if (from.Handled) to.Handled = true;
        }

        public static void CopyBack(MirKeyPressEventArgs from, WF.KeyPressEventArgs to)
        {
            to.KeyChar = from.KeyChar;
            if (from.Handled) to.Handled = true;
        }

        public static WF.Cursor ToWinForms(MirCursor cursor) => cursor switch
        {
            MirCursor.IBeam => WF.Cursors.IBeam,
            MirCursor.SizeNS => WF.Cursors.SizeNS,
            MirCursor.SizeWE => WF.Cursors.SizeWE,
            MirCursor.SizeNWSE => WF.Cursors.SizeNWSE,
            MirCursor.SizeNESW => WF.Cursors.SizeNESW,
            _ => WF.Cursors.Default,
        };
    }
}
