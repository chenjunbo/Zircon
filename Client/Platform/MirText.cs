using System.Drawing;
using WF = System.Windows.Forms;

namespace Client.Platform
{
    /// <summary>
    /// P4-1: the client's text measuring and GDI drawing calls, taking the platform-independent MirTextFormat. Today they
    /// forward to WinForms' TextRenderer and the rendering pipeline (which still takes WinForms flags); P4-2 replaces the
    /// drawing behind these methods without changing the callers.
    /// </summary>
    public static class MirText
    {
        public static WF.TextFormatFlags ToWinForms(this MirTextFormat format) => (WF.TextFormatFlags)(int)format;

        public static void DrawText(IDeviceContext dc, string text, Font font, Rectangle bounds, Color foreColor, MirTextFormat format) =>
            WF.TextRenderer.DrawText(dc, text, font, bounds, foreColor, format.ToWinForms());

        public static void DrawText(IDeviceContext dc, string text, Font font, Point location, Color foreColor, MirTextFormat format) =>
            WF.TextRenderer.DrawText(dc, text, font, location, foreColor, format.ToWinForms());

        public static Size MeasureText(string text, Font font, Size proposedSize, MirTextFormat format) =>
            WF.TextRenderer.MeasureText(text, font, proposedSize, format.ToWinForms());

        /// <summary>Measures as the active rendering pipeline draws (one line, default layout).</summary>
        public static Size MeasurePipeline(string text, Font font) => RenderingPipelineManager.MeasureText(text, font);

        /// <summary>Measures as the active rendering pipeline draws.</summary>
        public static Size MeasurePipeline(string text, Font font, Size proposedSize, MirTextFormat format) =>
            RenderingPipelineManager.MeasureText(text, font, proposedSize, format.ToWinForms());
    }
}
