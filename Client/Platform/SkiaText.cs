using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using SkiaSharp;

namespace Client.Platform
{
    /// <summary>A font as the text engines need it: family, size in pixels, style. Independent of System.Drawing.Font.</summary>
    public readonly record struct MirFontSpec(string Family, float PixelSize, bool Bold, bool Italic, bool Underline)
    {
        /// <summary>The pixel size GDI's TextRenderer uses for this font (point sizes at 96 DPI).</summary>
        public static MirFontSpec From(Font font) => new(font.FontFamily.Name,
            font.Unit == GraphicsUnit.Pixel ? font.Size : font.SizeInPoints * 96F / 72F,
            font.Bold, font.Italic, font.Underline);
    }

    /// <summary>
    /// P4-2: text layout and drawing with SkiaSharp (any OS), following the GDI TextRenderer rules the game uses: the
    /// MirTextFormat alignment, WordBreak, SingleLine, EndEllipsis / WordEllipsis, NoPrefix ('&amp;' hides the next
    /// character's mnemonic otherwise), NoPadding (else a sixth of the font size on both sides) and NoClipping.
    /// Characters the font lacks (Chinese in a Latin font) use a system font that has them.
    /// </summary>
    public static class SkiaText
    {
        private static readonly ConcurrentDictionary<(string, bool, bool), SKTypeface> Typefaces = new();
        private static readonly ConcurrentDictionary<(string, bool, bool, int), SKTypeface> Fallbacks = new();
        private const string Ellipsis = "..."; // what TextRenderer draws

        /// <summary>Families without a bold face: GDI simulates bold (see <see cref="Typeface"/>).</summary>
        private static readonly ConcurrentDictionary<(string, bool), bool> SimulatedBold = new();

        private static SKTypeface Load(string family, bool bold, bool italic) =>
            SKTypeface.FromFamilyName(family, bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal,
                italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright) ?? SKTypeface.Default;

        /// <summary>
        /// The face for a family and style. When the family has no bold face (the "bold" face is the regular file, e.g.
        /// Microsoft Sans Serif on Windows), the system's bold advances do not match its regular outlines; the regular face
        /// is used and bold is simulated as GDI does: each character drawn twice one pixel apart and one pixel wider.
        /// </summary>
        private static SKTypeface Typeface(string family, bool bold, bool italic) =>
            Typefaces.GetOrAdd((family ?? "", bold, italic), k =>
            {
                SKTypeface face = Load(k.Item1, k.Item2, k.Item3);
                if (!k.Item2) return face;
                SKTypeface regular = Load(k.Item1, false, k.Item3);
                bool simulated = SameHead(face, regular);
                SimulatedBold[(k.Item1, k.Item3)] = simulated;
                return simulated ? regular : face;
            });

        private static bool SameHead(SKTypeface a, SKTypeface b)
        {
            try
            {
                const uint head = 0x68656164;
                byte[] x = a.GetTableData(head), y = b.GetTableData(head);
                return x != null && y != null && x.AsSpan().SequenceEqual(y);
            }
            catch (Exception) { return false; }
        }

        private static bool FakeBold(MirFontSpec spec, SKTypeface face) =>
            spec.Bold && SimulatedBold.TryGetValue((spec.Family ?? "", spec.Italic), out bool sim) && sim && face == Typeface(spec.Family, true, spec.Italic);

        private static SKTypeface TypefaceFor(MirFontSpec spec, int codepoint)
        {
            SKTypeface main = Typeface(spec.Family, spec.Bold, spec.Italic);
            if (codepoint < 0x20 || main.ContainsGlyph(codepoint)) return main;
            return Fallbacks.GetOrAdd((spec.Family ?? "", spec.Bold, spec.Italic, codepoint), k =>
                SKFontManager.Default.MatchCharacter(k.Item1, k.Item2 ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal,
                    k.Item3 ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright, null, k.Item4) ?? main);
        }

        private static SKFont NewFont(SKTypeface typeface, MirFontSpec spec) => new SKFont(typeface, spec.PixelSize)
        {
            Edging = SKFontEdging.Antialias,
            Hinting = SKFontHinting.Normal,
            Subpixel = false,
            Embolden = spec.Bold && !typeface.IsBold && !FakeBold(spec, typeface),
            SkewX = spec.Italic && !typeface.IsItalic ? -0.2f : 0,
        };

        /// <summary>A piece of one line drawn with one font.</summary>
        private sealed class Run
        {
            public string Text;
            public SKFont Font;
            public float Width;
            /// <summary>Simulated bold: drawn twice one pixel apart, each character one pixel wider (as GDI).</summary>
            public bool FakeBold;
        }

        private sealed class Line
        {
            public readonly List<Run> Runs = new();
            public float Width;
        }

        private sealed class Layout : IDisposable
        {
            public readonly List<Line> Lines = new();
            public readonly List<SKFont> Fonts = new();
            public float LineHeight, Ascent, Padding;
            public float Width => Lines.Count == 0 ? 0 : MaxWidth();
            private float MaxWidth() { float w = 0; foreach (Line l in Lines) w = Math.Max(w, l.Width); return w; }
            public void Dispose() { foreach (SKFont f in Fonts) f.Dispose(); }
        }

        /// <summary>Removes the mnemonic marks as GDI does without NoPrefix: "&amp;&amp;" shows '&amp;', a single '&amp;' is hidden.</summary>
        public static string StripPrefix(string text)
        {
            if (text.IndexOf('&') < 0) return text;
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '&') { sb.Append(text[i]); continue; }
                if (i + 1 < text.Length && text[i + 1] == '&') { sb.Append('&'); i++; }
            }
            return sb.ToString();
        }

        private static bool IsWide(int cp) => cp >= 0x2E80 && cp <= 0x9FFF || cp >= 0xAC00 && cp <= 0xD7AF || cp >= 0xF900 && cp <= 0xFAFF || cp >= 0xFF00 && cp <= 0xFFEF || cp >= 0x20000;

        /// <summary>Splits text into pieces with one font each; widths measured.</summary>
        private static List<Run> Shape(string text, MirFontSpec spec, Layout layout, Dictionary<SKTypeface, SKFont> fonts)
        {
            var runs = new List<Run>();
            int i = 0;
            while (i < text.Length)
            {
                int cp = char.ConvertToUtf32(text, i);
                int len = char.IsSurrogatePair(text, i) ? 2 : 1;
                SKTypeface tf = TypefaceFor(spec, cp);
                if (!fonts.TryGetValue(tf, out SKFont font)) { font = NewFont(tf, spec); fonts[tf] = font; layout.Fonts.Add(font); }
                if (runs.Count > 0 && runs[^1].Font == font) runs[^1].Text += text.Substring(i, len);
                else runs.Add(new Run { Text = text.Substring(i, len), Font = font, FakeBold = FakeBold(spec, tf) });
                i += len;
            }
            foreach (Run r in runs)
            {
                using var measure = new SKPaint(r.Font);
                r.Width = measure.MeasureText(r.Text);
                if (r.FakeBold) r.Width += TextElements(r.Text).Count;
            }
            return runs;
        }

        private static List<string> TextElements(string text)
        {
            var list = new List<string>();
            for (int i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
                list.Add(text.Substring(i, char.IsSurrogatePair(text, i) ? 2 : 1));
            return list;
        }

        private static float Measure(string text, MirFontSpec spec, Layout layout, Dictionary<SKTypeface, SKFont> fonts)
        {
            float w = 0;
            foreach (Run r in Shape(text, spec, layout, fonts)) w += r.Width;
            return w;
        }

        /// <summary>Break points: after spaces and around wide (CJK) characters; a word wider than the line breaks anywhere.</summary>
        private static List<string> Tokens(string paragraph)
        {
            var tokens = new List<string>();
            var sb = new StringBuilder();
            for (int i = 0; i < paragraph.Length; i++)
            {
                char c = paragraph[i];
                int cp = char.IsSurrogatePair(paragraph, i) ? char.ConvertToUtf32(paragraph, i) : c;
                string s = cp > 0xFFFF ? paragraph.Substring(i++, 2) : c.ToString();
                if (IsWide(cp))
                {
                    if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); }
                    tokens.Add(s);
                    continue;
                }
                sb.Append(s);
                if (c == ' ' || c == '\t' || c == '-') { tokens.Add(sb.ToString()); sb.Clear(); }
            }
            if (sb.Length > 0) tokens.Add(sb.ToString());
            return tokens;
        }

        private static Layout BuildLayout(string text, MirFontSpec spec, float maxWidth, MirTextFormat format)
        {
            var layout = new Layout();
            var fonts = new Dictionary<SKTypeface, SKFont>();
            SKFont main = NewFont(Typeface(spec.Family, spec.Bold, spec.Italic), spec);
            layout.Fonts.Add(main);
            fonts[main.Typeface] = main;
            (layout.Ascent, layout.LineHeight) = GdiMetrics(main, spec.PixelSize);
            // TextRenderer spaces lines one pixel more than the font height and puts that pixel above the text
            // (measured: a 9pt line is 15 px, three lines 45; the ink sits 1-2 px lower than the font's ascent).
            layout.LineHeight += 1;
            layout.Ascent += 1;
            // TextRenderer's side padding (measured against GDI: about a quarter of the pixel size).
            layout.Padding = (format & MirTextFormat.NoPadding) != 0 ? 0 : (float)Math.Round(spec.PixelSize / 4F);
            if ((format & MirTextFormat.LeftAndRightPadding) != 0) layout.Padding = (float)Math.Round(spec.PixelSize / 2F);

            text ??= "";
            if ((format & MirTextFormat.NoPrefix) == 0) text = StripPrefix(text);
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if ((format & MirTextFormat.ExpandTabs) != 0) text = text.Replace("\t", "        ");

            bool single = (format & MirTextFormat.SingleLine) != 0;
            bool wrap = !single && (format & MirTextFormat.WordBreak) != 0 && maxWidth > 0;
            float lineWidth = Math.Max(1, maxWidth - layout.Padding * 2);
            string[] paragraphs = single ? new[] { text.Replace("\n", "") } : text.Split('\n');

            foreach (string paragraph in paragraphs)
            {
                if (!wrap)
                {
                    AddLine(layout, paragraph, spec, fonts);
                    continue;
                }

                var current = new StringBuilder();
                float currentWidth = 0;
                foreach (string token in Tokens(paragraph))
                {
                    float w = Measure(token, spec, layout, fonts);
                    if (currentWidth + Measure(token.TrimEnd(), spec, layout, fonts) <= lineWidth || current.Length == 0 && w <= lineWidth)
                    {
                        current.Append(token); currentWidth += w;
                        continue;
                    }
                    if (current.Length > 0) { AddLine(layout, current.ToString().TrimEnd(), spec, fonts); current.Clear(); currentWidth = 0; }
                    if (Measure(token.TrimEnd(), spec, layout, fonts) <= lineWidth) { current.Append(token); currentWidth = w; continue; }

                    // A word wider than the line: break it between characters.
                    foreach (char ch in token)
                    {
                        float cw = Measure(ch.ToString(), spec, layout, fonts);
                        if (current.Length > 0 && currentWidth + cw > lineWidth) { AddLine(layout, current.ToString(), spec, fonts); current.Clear(); currentWidth = 0; }
                        current.Append(ch); currentWidth += cw;
                    }
                }
                AddLine(layout, current.ToString().TrimEnd(), spec, fonts);
            }
            return layout;
        }

        private static readonly ConcurrentDictionary<SKTypeface, (float Ascent, float Descent)> WinMetrics = new();

        /// <summary>
        /// Ascent and line height as GDI uses them: the font's OS/2 usWinAscent / usWinDescent (Skia's own metrics come from
        /// other tables and put lines about a pixel tighter and higher). Falls back to Skia's metrics.
        /// </summary>
        /// <summary>The ascent and line height used for <paramref name="spec"/> (for checks).</summary>
        public static (float Ascent, float LineHeight) LineMetrics(MirFontSpec spec)
        {
            using SKFont font = NewFont(Typeface(spec.Family, spec.Bold, spec.Italic), spec);
            return GdiMetrics(font, spec.PixelSize);
        }

        private static (float Ascent, float LineHeight) GdiMetrics(SKFont font, float pixelSize)
        {
            var win = WinMetrics.GetOrAdd(font.Typeface, tf =>
            {
                try
                {
                    uint os2 = ('O' << 24) | ('S' << 16) | ('/' << 8) | '2';
                    byte[] table = tf.GetTableData(os2);
                    int upm = tf.UnitsPerEm;
                    if (table != null && table.Length >= 78 && upm > 0)
                        return ((table[74] << 8 | table[75]) / (float)upm, (table[76] << 8 | table[77]) / (float)upm);
                }
                catch (Exception) { }
                return (0, 0);
            });
            if (win.Ascent > 0)
                return ((float)Math.Round(win.Ascent * pixelSize), (float)Math.Ceiling(win.Ascent * pixelSize + win.Descent * pixelSize));
            SKFontMetrics m = font.Metrics;
            return (-m.Ascent, (float)Math.Ceiling(-m.Ascent + m.Descent + Math.Max(0, m.Leading)));
        }

        private static void AddLine(Layout layout, string text, MirFontSpec spec, Dictionary<SKTypeface, SKFont> fonts)
        {
            var line = new Line();
            foreach (Run r in Shape(text, spec, layout, fonts)) { line.Runs.Add(r); line.Width += r.Width; }
            layout.Lines.Add(line);
        }

        /// <summary>Like TextRenderer.MeasureText: the size the text takes, wrapped to proposedSize.Width with WordBreak.</summary>
        public static Size MeasureText(string text, MirFontSpec spec, Size proposedSize, MirTextFormat format)
        {
            if (string.IsNullOrEmpty(text))
            {
                using Layout empty = BuildLayout("", spec, 0, format);
                return new Size(0, (int)empty.LineHeight);
            }
            using Layout layout = BuildLayout(text, spec, proposedSize.Width, format);
            float width = layout.Width + layout.Padding * 2;
            // With an ellipsis the text is cut to the box, and so is its measured width.
            if ((format & (MirTextFormat.EndEllipsis | MirTextFormat.WordEllipsis)) != 0 && proposedSize.Width > 0) width = Math.Min(width, proposedSize.Width);
            return new Size((int)Math.Ceiling(width), (int)Math.Ceiling(layout.LineHeight * Math.Max(1, layout.Lines.Count)));
        }

        public static Size MeasureText(string text, Font font, Size proposedSize, MirTextFormat format) => MeasureText(text, MirFontSpec.From(font), proposedSize, format);

        /// <summary>Draws text into a rectangle as TextRenderer.DrawText does; <paramref name="paint"/> sets colour or shader.</summary>
        public static void DrawText(SKCanvas canvas, string text, MirFontSpec spec, Rectangle bounds, SKPaint paint, MirTextFormat format)
        {
            if (string.IsNullOrEmpty(text)) return;
            using Layout layout = BuildLayout(text, spec, bounds.Width, format);
            ApplyEllipsis(layout, spec, bounds, format);

            float total = layout.LineHeight * layout.Lines.Count;
            float y = bounds.Y;
            if ((format & MirTextFormat.Bottom) != 0) y = bounds.Bottom - total;
            else if ((format & MirTextFormat.VerticalCenter) != 0) y = bounds.Y + (bounds.Height - total) / 2F;
            y = (float)Math.Floor(y);

            canvas.Save();
            if ((format & MirTextFormat.NoClipping) == 0) canvas.ClipRect(new SKRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom));
            foreach (Line line in layout.Lines)
            {
                float x = bounds.X + layout.Padding;
                if ((format & MirTextFormat.Right) != 0) x = bounds.Right - layout.Padding - line.Width;
                else if ((format & MirTextFormat.HorizontalCenter) != 0) x = bounds.X + (bounds.Width - line.Width) / 2F;
                x = (float)Math.Floor(x);
                float baseline = y + layout.Ascent;
                foreach (Run r in line.Runs)
                {
                    if (r.FakeBold)
                    {
                        using var measure = new SKPaint(r.Font);
                        float cx = x;
                        foreach (string ch in TextElements(r.Text))
                        {
                            canvas.DrawText(ch, cx, baseline, r.Font, paint);
                            canvas.DrawText(ch, cx + 1, baseline, r.Font, paint);
                            cx += measure.MeasureText(ch) + 1;
                        }
                    }
                    else
                        canvas.DrawText(r.Text, x, baseline, r.Font, paint);
                    if (spec.Underline) canvas.DrawLine(x, baseline + 1, x + r.Width, baseline + 1, paint);
                    x += r.Width;
                }
                y += layout.LineHeight;
                if ((format & MirTextFormat.NoClipping) == 0 && y >= bounds.Bottom) break;
            }
            canvas.Restore();
        }

        /// <summary>EndEllipsis / WordEllipsis: the last line that fits ends with "…" when the text does not fit.</summary>
        private static void ApplyEllipsis(Layout layout, MirFontSpec spec, Rectangle bounds, MirTextFormat format)
        {
            if ((format & (MirTextFormat.EndEllipsis | MirTextFormat.WordEllipsis)) == 0 || layout.Lines.Count == 0) return;
            int fit = Math.Max(1, (int)(bounds.Height / Math.Max(1, layout.LineHeight)));
            float width = bounds.Width - layout.Padding * 2;
            bool cut = layout.Lines.Count > fit;
            if (cut) layout.Lines.RemoveRange(fit, layout.Lines.Count - fit);
            Line last = layout.Lines[^1];
            if (!cut && last.Width <= width) return;

            var fonts = new Dictionary<SKTypeface, SKFont>();
            foreach (SKFont f in layout.Fonts) fonts.TryAdd(f.Typeface, f);
            var sb = new StringBuilder();
            foreach (Run r in last.Runs) sb.Append(r.Text);
            string s = sb.ToString();
            while (s.Length > 0 && Measure(s + Ellipsis, spec, layout, fonts) > width) s = s.Substring(0, s.Length - 1);
            if ((format & MirTextFormat.WordEllipsis) != 0 && s.LastIndexOf(' ') > 0) s = s.Substring(0, s.LastIndexOf(' '));
            layout.Lines.RemoveAt(layout.Lines.Count - 1);
            AddLine(layout, s + Ellipsis, spec, fonts);
        }
    }
}
