using System;
using System.Drawing;
using System.Runtime.InteropServices;
using SkiaSharp;
#if WINDOWS
using System.Drawing.Imaging;
using WF = System.Windows.Forms;
#endif

namespace Client.Platform
{
    /// <summary>Which engine measures and draws the game's text (Config [Graphics] TextEngine).</summary>
    public enum TextEngine
    {
        /// <summary>GDI TextRenderer, as before (Windows only).</summary>
        Gdi,
        /// <summary>SkiaSharp (any OS), P4-2.</summary>
        Skia,
    }

    /// <summary>A pixel buffer that text is drawn into (a label's texture), whichever engine draws it.</summary>
    public interface ITextCanvas : IDisposable
    {
        void DrawText(string text, Font font, Rectangle bounds, Color colour, MirTextFormat format);
        /// <summary>Text coloured from <paramref name="top"/> at the canvas' first row to <paramref name="bottom"/> at its last.</summary>
        void DrawGradientText(string text, Font font, Rectangle bounds, Color top, Color bottom, MirTextFormat format);
        /// <summary>A solid rectangle (selection, caret).</summary>
        void FillRectangle(Rectangle area, Color colour);
    }

    /// <summary>
    /// P4-1 / P4-2: the client's text measuring and drawing. <see cref="Engine"/> picks GDI (TextRenderer, the default on
    /// Windows) or Skia (required elsewhere); callers do not change.
    /// </summary>
    public static class MirText
    {
        public static TextEngine Engine { get; set; } = OperatingSystem.IsWindows() ? TextEngine.Gdi : TextEngine.Skia;

        /// <summary>Reads the setting ("GDI" or "Skia"); anything else keeps GDI on Windows; off Windows it is always Skia.</summary>
        public static TextEngine Parse(string value)
        {
            if (string.Equals(value?.Trim(), "Skia", StringComparison.OrdinalIgnoreCase) || !OperatingSystem.IsWindows()) return TextEngine.Skia;
            return TextEngine.Gdi;
        }

        public static System.Windows.Forms.TextFormatFlags ToWinForms(this MirTextFormat format) => (System.Windows.Forms.TextFormatFlags)(int)format;

#if WINDOWS
        public static void DrawText(IDeviceContext dc, string text, Font font, Rectangle bounds, Color foreColor, MirTextFormat format) =>
            WF.TextRenderer.DrawText(dc, text, font, bounds, foreColor, format.ToWinForms());

        public static void DrawText(IDeviceContext dc, string text, Font font, Point location, Color foreColor, MirTextFormat format) =>
            WF.TextRenderer.DrawText(dc, text, font, location, foreColor, format.ToWinForms());

        public static Size MeasureText(string text, Font font, Size proposedSize, MirTextFormat format) =>
            Engine == TextEngine.Skia
                ? SkiaText.MeasureText(text, font, proposedSize, format)
                : WF.TextRenderer.MeasureText(text, font, proposedSize, format.ToWinForms());
#else
        // P4-7: no GDI off Windows: Skia measures and draws.
        public static Size MeasureText(string text, Font font, Size proposedSize, MirTextFormat format) =>
            SkiaText.MeasureText(text, font, proposedSize, format);
#endif

        /// <summary>Measures as the text is drawn (one line, default layout).</summary>
        public static Size MeasurePipeline(string text, Font font) =>
            Engine == TextEngine.Skia
                ? SkiaText.MeasureText(text, MirFontSpec.From(font), Size.Empty, MirTextFormat.Default)
                : RenderingPipelineManager.MeasureText(text, font);

        /// <summary>Measures as the text is drawn.</summary>
        public static Size MeasurePipeline(string text, Font font, Size proposedSize, MirTextFormat format) =>
            Engine == TextEngine.Skia
                ? SkiaText.MeasureText(text, MirFontSpec.From(font), proposedSize, format)
                : RenderingPipelineManager.MeasureText(text, font, proposedSize, format.ToWinForms());

        /// <summary>
        /// A canvas over a 32-bit BGRA buffer with straight (not premultiplied) alpha, as label textures are, cleared to
        /// <paramref name="clear"/>. Dispose it to finish drawing.
        /// </summary>
        public static ITextCanvas OpenCanvas(IntPtr pixels, int width, int height, int pitch, Color clear) =>
#if WINDOWS
            Engine == TextEngine.Skia ? new SkiaCanvas(pixels, width, height, pitch, clear) : new GdiCanvas(pixels, width, height, pitch, clear);
#else
            new SkiaCanvas(pixels, width, height, pitch, clear);
#endif

#if WINDOWS
        private sealed class GdiCanvas : ITextCanvas
        {
            private readonly Bitmap _image;
            private readonly Graphics _graphics;

            public GdiCanvas(IntPtr pixels, int width, int height, int pitch, Color clear)
            {
                _image = new Bitmap(width, height, pitch, PixelFormat.Format32bppArgb, pixels);
                _graphics = Graphics.FromImage(_image);
                RenderingPipelineManager.ConfigureGraphics(_graphics);
                _graphics.Clear(clear);
            }

            public void DrawText(string text, Font font, Rectangle bounds, Color colour, MirTextFormat format) =>
                WF.TextRenderer.DrawText(_graphics, text, font, bounds, colour, format.ToWinForms());

            public void FillRectangle(Rectangle area, Color colour)
            {
                using var brush = new SolidBrush(colour);
                _graphics.FillRectangle(brush, area);
            }

            public void DrawGradientText(string text, Font font, Rectangle bounds, Color top, Color bottom, MirTextFormat format)
            {
                using var mask = new Bitmap(_image.Width, _image.Height, PixelFormat.Format32bppArgb);
                using (Graphics maskGraphics = Graphics.FromImage(mask))
                {
                    RenderingPipelineManager.ConfigureGraphics(maskGraphics);
                    maskGraphics.Clear(Color.Transparent);
                    WF.TextRenderer.DrawText(maskGraphics, text, font, bounds, Color.White, format.ToWinForms());
                }
                ApplyGradientToMask(mask, top, bottom);
                _graphics.DrawImageUnscaled(mask, 0, 0);
            }

            private static void ApplyGradientToMask(Bitmap textMask, Color topColour, Color bottomColour)
            {
                Rectangle area = new Rectangle(Point.Empty, textMask.Size);
                BitmapData data = textMask.LockBits(area, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                try
                {
                    int byteCount = Math.Abs(data.Stride) * data.Height;
                    byte[] pixels = new byte[byteCount];
                    Marshal.Copy(data.Scan0, pixels, 0, byteCount);
                    int gradientHeight = Math.Max(1, data.Height - 1);
                    for (int y = 0; y < data.Height; y++)
                    {
                        float amount = y / (float)gradientHeight;
                        byte red = (byte)(topColour.R + (bottomColour.R - topColour.R) * amount);
                        byte green = (byte)(topColour.G + (bottomColour.G - topColour.G) * amount);
                        byte blue = (byte)(topColour.B + (bottomColour.B - topColour.B) * amount);
                        int row = y * data.Stride;
                        for (int x = 0; x < data.Width; x++)
                        {
                            int index = row + x * 4;
                            if (pixels[index + 3] == 0) continue;
                            pixels[index] = blue;
                            pixels[index + 1] = green;
                            pixels[index + 2] = red;
                        }
                    }
                    Marshal.Copy(pixels, 0, data.Scan0, byteCount);
                }
                finally
                {
                    textMask.UnlockBits(data);
                }
            }

            public void Dispose()
            {
                _graphics.Dispose();
                _image.Dispose();
            }
        }
#endif

        /// <summary>Draws on a premultiplied Skia surface, then writes straight-alpha BGRA into the buffer.</summary>
        private sealed class SkiaCanvas : ITextCanvas
        {
            private readonly IntPtr _pixels;
            private readonly int _pitch;
            private readonly SKSurface _surface;
            private readonly SKImageInfo _info;

            public SkiaCanvas(IntPtr pixels, int width, int height, int pitch, Color clear)
            {
                _pixels = pixels; _pitch = pitch;
                _info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
                _surface = SKSurface.Create(_info);
                _surface.Canvas.Clear(new SKColor(clear.R, clear.G, clear.B, clear.A));
            }

            private static SKPaint Paint(Color colour) => new SKPaint { Color = new SKColor(colour.R, colour.G, colour.B, colour.A), IsAntialias = true };

            public void DrawText(string text, Font font, Rectangle bounds, Color colour, MirTextFormat format)
            {
                using SKPaint paint = Paint(colour);
                SkiaText.DrawText(_surface.Canvas, text, MirFontSpec.From(font), bounds, paint, format);
            }

            public void FillRectangle(Rectangle area, Color colour)
            {
                using SKPaint paint = Paint(colour);
                paint.IsAntialias = false;
                _surface.Canvas.DrawRect(new SKRect(area.Left, area.Top, area.Right, area.Bottom), paint);
            }

            public void DrawGradientText(string text, Font font, Rectangle bounds, Color top, Color bottom, MirTextFormat format)
            {
                using SKPaint paint = Paint(Color.White);
                paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, Math.Max(1, _info.Height - 1)),
                    new[] { new SKColor(top.R, top.G, top.B), new SKColor(bottom.R, bottom.G, bottom.B) }, SKShaderTileMode.Clamp);
                SkiaText.DrawText(_surface.Canvas, text, MirFontSpec.From(font), bounds, paint, format);
            }

            public void Dispose()
            {
                _surface.Canvas.Flush();
                var straight = new SKImageInfo(_info.Width, _info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
                _surface.ReadPixels(straight, _pixels, _pitch, 0, 0);
                _surface.Dispose();
            }
        }
    }
}
