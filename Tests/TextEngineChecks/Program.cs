// T-TEXT (ROADMAP P4-2): the Skia text engine against GDI's TextRenderer, which the game used so far. Same texts, fonts,
// boxes and flags through MirText (the path DXLabel uses); compares measured sizes and where the ink lands, and writes a
// side-by-side picture (GDI left, Skia right) to look at: argument 1, or the temp folder.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Client.Platform;
using Shared.Rendering;

int checks = 0, failures = 0;
void Check(bool ok, string what)
{
    checks++;
    if (!ok) failures++;
    Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
}

const string Latin = "Microsoft Sans Serif";
var cases = new List<(string Name, string Text, Font Font, Size Box, MirTextFormat Format, bool Outline, bool Gradient)>
{
    ("left", "Level 50 Warrior", new Font(Latin, 9F), new Size(160, 18), MirTextFormat.Default, false, false),
    ("centre", "Start Game", new Font(Latin, 9F), new Size(160, 18), MirTextFormat.HorizontalCenter | MirTextFormat.VerticalCenter, false, false),
    ("right", "12,345,678", new Font(Latin, 9F), new Size(160, 18), MirTextFormat.Right | MirTextFormat.SingleLine | MirTextFormat.NoPadding, false, false),
    ("wrap", "The quick brown fox jumps over the lazy dog and keeps running across the field.", new Font(Latin, 9F), new Size(160, 60), MirTextFormat.WordBreak, false, false),
    ("chinese", "等级 50 战士 金币 12345", new Font(Latin, 9F), new Size(200, 18), MirTextFormat.Default, false, false),
    ("chinese wrap", "这是一段比较长的中文说明文字，用来检查自动换行是否和原来一样，以及标点符号的位置。", new Font(Latin, 9F), new Size(160, 80), MirTextFormat.WordBreak, false, false),
    ("prefix", "&Save && Exit", new Font(Latin, 9F), new Size(160, 18), MirTextFormat.Default, false, false),
    ("ellipsis", "A very long item name that does not fit", new Font(Latin, 9F), new Size(120, 18), MirTextFormat.EndEllipsis | MirTextFormat.SingleLine, false, false),
    ("bold", "Bold Title 标题", new Font(Latin, 10F, FontStyle.Bold), new Size(160, 20), MirTextFormat.Default, false, false),
    ("large", "Big 大字", new Font(Latin, 16F), new Size(200, 32), MirTextFormat.Default, false, false),
    ("outline", "Outlined name 名字", new Font(Latin, 9F), new Size(160, 20), MirTextFormat.Default, true, false),
    ("gradient", "Gradient 渐变", new Font(Latin, 12F, FontStyle.Bold), new Size(160, 24), MirTextFormat.Default, true, true),
};

string outDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "ZirconTextEngine");
Directory.CreateDirectory(outDir);
const int Zoom = 2, Gap = 12;
int sheetW = 0, sheetH = Gap;
foreach (var c in cases) { sheetW = Math.Max(sheetW, c.Box.Width * 2 * Zoom + Gap * 3); sheetH += c.Box.Height * Zoom + Gap; }
using var sheet = new Bitmap(sheetW, sheetH, PixelFormat.Format32bppArgb);
using var sheetG = Graphics.FromImage(sheet);
sheetG.Clear(Color.FromArgb(40, 40, 48));
sheetG.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
sheetG.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
int rowY = Gap;

foreach (var c in cases)
{
    Rectangle bounds = new(0, 0, c.Box.Width, c.Box.Height);
    Size measured(TextEngine e) { MirText.Engine = e; return MirText.MeasurePipeline(c.Text, c.Font, c.Box, c.Format); }
    Size gdiSize = measured(TextEngine.Gdi), skiaSize = measured(TextEngine.Skia);

    Bitmap Render(TextEngine e)
    {
        MirText.Engine = e;
        using Font pixel = RenderingPipelineManager.CreatePixelFont(c.Font);
        var bmp = new Bitmap(c.Box.Width, c.Box.Height, PixelFormat.Format32bppArgb);
        BitmapData d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        using (ITextCanvas canvas = MirText.OpenCanvas(d.Scan0, bmp.Width, bmp.Height, d.Stride, Color.Transparent))
        {
            if (c.Outline)
            {
                canvas.DrawText(c.Text, pixel, new Rectangle(1, 0, bounds.Width, bounds.Height), Color.Black, c.Format);
                canvas.DrawText(c.Text, pixel, new Rectangle(0, 1, bounds.Width, bounds.Height), Color.Black, c.Format);
                canvas.DrawText(c.Text, pixel, new Rectangle(2, 1, bounds.Width, bounds.Height), Color.Black, c.Format);
                canvas.DrawText(c.Text, pixel, new Rectangle(1, 2, bounds.Width, bounds.Height), Color.Black, c.Format);
            }
            Rectangle inner = c.Outline ? new Rectangle(1, 1, bounds.Width, bounds.Height) : bounds;
            if (c.Gradient) canvas.DrawGradientText(c.Text, pixel, inner, Color.Gold, Color.OrangeRed, c.Format);
            else canvas.DrawText(c.Text, pixel, inner, Color.White, c.Format);
        }
        bmp.UnlockBits(d);
        return bmp;
    }
    using Bitmap gdi = Render(TextEngine.Gdi), skia = Render(TextEngine.Skia);
    Rectangle gi = Ink(gdi), si = Ink(skia);

    double wRatio = gdiSize.Width == 0 ? 1 : skiaSize.Width / (double)gdiSize.Width;
    double hRatio = gdiSize.Height == 0 ? 1 : skiaSize.Height / (double)gdiSize.Height;
    Check(wRatio is > 0.9 and < 1.1 && Math.Abs(skiaSize.Height - gdiSize.Height) <= 1,
          $"{c.Name}: measured size close to GDI (GDI {gdiSize.Width}x{gdiSize.Height}, Skia {skiaSize.Width}x{skiaSize.Height})");
    Check(!si.IsEmpty && Math.Abs(si.Left - gi.Left) <= 2 && Math.Abs(si.Top - gi.Top) <= 2 && Math.Abs(si.Right - gi.Right) <= Math.Max(6, gi.Width / 8) && Math.Abs(si.Bottom - gi.Bottom) <= Math.Max(4, gi.Height / 6),
          $"{c.Name}: ink lands where GDI puts it (GDI {Fmt(gi)}, Skia {Fmt(si)})");

    sheetG.DrawImage(gdi, new Rectangle(Gap, rowY, gdi.Width * Zoom, gdi.Height * Zoom));
    sheetG.DrawImage(skia, new Rectangle(Gap * 2 + gdi.Width * Zoom, rowY, skia.Width * Zoom, skia.Height * Zoom));
    using (var pen = new Pen(Color.FromArgb(90, 90, 110)))
    {
        sheetG.DrawRectangle(pen, Gap - 1, rowY - 1, gdi.Width * Zoom + 1, gdi.Height * Zoom + 1);
        sheetG.DrawRectangle(pen, Gap * 2 + gdi.Width * Zoom - 1, rowY - 1, skia.Width * Zoom + 1, skia.Height * Zoom + 1);
    }
    rowY += c.Box.Height * Zoom + Gap;
}

// Rules that do not depend on the font.
Check(SkiaText.StripPrefix("&Save && Exit") == "Save & Exit", "without NoPrefix a single & is hidden and && shows one &");
MirText.Engine = TextEngine.Skia;
var chinese = new Font(Latin, 9F);
Size one = MirText.MeasurePipeline("中文", chinese, new Size(400, 100), MirTextFormat.Default);
Size wrapped = MirText.MeasurePipeline("中文中文中文中文中文中文中文中文中文中文", chinese, new Size(60, 400), MirTextFormat.WordBreak);
Check(wrapped.Height >= one.Height * 3 && wrapped.Width <= 60, $"Chinese wraps between characters inside the width ({wrapped.Width}x{wrapped.Height})");
Size noPad = MirText.MeasurePipeline("abc", chinese, Size.Empty, MirTextFormat.NoPadding), pad = MirText.MeasurePipeline("abc", chinese, Size.Empty, MirTextFormat.Default);
Check(pad.Width > noPad.Width, "the default padding widens the text, NoPadding removes it");
Check(MirText.Parse("skia") == TextEngine.Skia && MirText.Parse("GDI") == TextEngine.Gdi && MirText.Parse("other") == TextEngine.Gdi, "the TextEngine setting reads GDI / Skia (GDI otherwise on Windows)");

string file = Path.Combine(outDir, "text-gdi-vs-skia.png");
sheet.Save(file, ImageFormat.Png);
Console.WriteLine("Comparison (GDI left, Skia right): " + file);
Console.WriteLine(failures == 0 ? $"Passed {checks} text engine checks." : $"{failures} of {checks} text engine checks failed.");
return failures == 0 ? 0 : 1;

static string Fmt(Rectangle r) => r.IsEmpty ? "none" : $"{r.Left},{r.Top}-{r.Right},{r.Bottom}";

// The box around every pixel with some alpha.
static Rectangle Ink(Bitmap bmp)
{
    BitmapData d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
    byte[] px = new byte[d.Stride * d.Height];
    Marshal.Copy(d.Scan0, px, 0, px.Length);
    bmp.UnlockBits(d);
    int l = int.MaxValue, t = int.MaxValue, r = -1, b = -1;
    for (int y = 0; y < bmp.Height; y++)
        for (int x = 0; x < bmp.Width; x++)
            if (px[y * d.Stride + x * 4 + 3] > 40) { l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x + 1); b = Math.Max(b, y + 1); }
    return r < 0 ? Rectangle.Empty : Rectangle.FromLTRB(l, t, r, b);
}
