#if !WINDOWS
// P4-7: the macOS / Linux build has no System.Drawing.Common (it only works on Windows) and no WinForms. The game uses
// Font, FontStyle and TextFormatFlags only as descriptions of text; these stand-ins carry the same members, so the
// shared code compiles unchanged. Text itself is measured and drawn with SkiaSharp (Client/Platform/SkiaText.cs).
using System;

namespace System.Drawing
{
    [Flags]
    public enum FontStyle
    {
        Regular = 0,
        Bold = 1,
        Italic = 2,
        Underline = 4,
        Strikeout = 8
    }

    public struct CharacterRange : IEquatable<CharacterRange>
    {
        public CharacterRange(int first, int length) { First = first; Length = length; }
        public int First { get; set; }
        public int Length { get; set; }
        public bool Equals(CharacterRange other) => First == other.First && Length == other.Length;
        public override bool Equals(object obj) => obj is CharacterRange other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(First, Length);
        public static bool operator ==(CharacterRange a, CharacterRange b) => a.Equals(b);
        public static bool operator !=(CharacterRange a, CharacterRange b) => !a.Equals(b);
    }

    public enum GraphicsUnit
    {
        World = 0,
        Display = 1,
        Pixel = 2,
        Point = 3,
        Inch = 4,
        Document = 5,
        Millimeter = 6
    }

    public sealed class FontFamily : IEquatable<FontFamily>
    {
        public FontFamily(string name) => Name = name ?? "";
        public string Name { get; }
        public bool Equals(FontFamily other) => other != null && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);
        public override bool Equals(object obj) => Equals(obj as FontFamily);
        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Name);
        public override string ToString() => $"[FontFamily: Name={Name}]";
    }

    /// <summary>A font description: family, size, style and unit (no system font object behind it).</summary>
    public sealed class Font : IDisposable, ICloneable, IEquatable<Font>
    {
        /// <summary>Line height in pixels for a font size in pixels; the client sets it from SkiaSharp. Default: 1.2 × size.</summary>
        public static Func<Font, float, int> HeightProvider { get; set; }

        public Font(string familyName, float emSize) : this(new FontFamily(familyName), emSize, FontStyle.Regular, GraphicsUnit.Point) { }
        public Font(string familyName, float emSize, FontStyle style) : this(new FontFamily(familyName), emSize, style, GraphicsUnit.Point) { }
        public Font(string familyName, float emSize, FontStyle style, GraphicsUnit unit) : this(new FontFamily(familyName), emSize, style, unit) { }
        public Font(string familyName, float emSize, GraphicsUnit unit) : this(new FontFamily(familyName), emSize, FontStyle.Regular, unit) { }
        public Font(FontFamily family, float emSize) : this(family, emSize, FontStyle.Regular, GraphicsUnit.Point) { }
        public Font(FontFamily family, float emSize, FontStyle style) : this(family, emSize, style, GraphicsUnit.Point) { }
        public Font(FontFamily family, float emSize, GraphicsUnit unit) : this(family, emSize, FontStyle.Regular, unit) { }
        public Font(FontFamily family, float emSize, FontStyle style, GraphicsUnit unit, byte gdiCharSet, bool gdiVerticalFont) : this(family, emSize, style, unit) { }
        public Font(string familyName, float emSize, FontStyle style, GraphicsUnit unit, byte gdiCharSet) : this(new FontFamily(familyName), emSize, style, unit) { }
        public Font(string familyName, float emSize, FontStyle style, GraphicsUnit unit, byte gdiCharSet, bool gdiVerticalFont) : this(new FontFamily(familyName), emSize, style, unit) { }
        public Font(Font prototype, FontStyle newStyle) : this(prototype?.FontFamily, prototype?.Size ?? 8F, newStyle, prototype?.Unit ?? GraphicsUnit.Point) { }

        public Font(FontFamily family, float emSize, FontStyle style, GraphicsUnit unit)
        {
            if (!(emSize > 0) || float.IsInfinity(emSize))
                throw new ArgumentException("The font size must be a positive number.", nameof(emSize));
            FontFamily = family ?? new FontFamily("");
            Size = emSize;
            Style = style;
            Unit = unit;
        }

        public FontFamily FontFamily { get; }
        public string Name => FontFamily.Name;
        public float Size { get; }
        public FontStyle Style { get; }
        public GraphicsUnit Unit { get; }
        public bool Bold => (Style & FontStyle.Bold) != 0;
        public bool Italic => (Style & FontStyle.Italic) != 0;
        public bool Underline => (Style & FontStyle.Underline) != 0;
        public bool Strikeout => (Style & FontStyle.Strikeout) != 0;
        public byte GdiCharSet => 1;
        public bool GdiVerticalFont => false;

        /// <summary>The size in points, as System.Drawing gives it (96 pixels per inch).</summary>
        public float SizeInPoints => Unit switch
        {
            GraphicsUnit.Pixel or GraphicsUnit.World or GraphicsUnit.Display => Size * 72F / 96F,
            GraphicsUnit.Inch => Size * 72F,
            GraphicsUnit.Document => Size * 72F / 300F,
            GraphicsUnit.Millimeter => Size * 72F / 25.4F,
            _ => Size
        };

        /// <summary>The size in pixels at 96 pixels per inch.</summary>
        public float SizeInPixels => SizeInPoints * 96F / 72F;

        /// <summary>The line spacing in pixels.</summary>
        public int Height => HeightProvider?.Invoke(this, SizeInPixels) ?? (int)Math.Ceiling(SizeInPixels * 1.2F);

        public object Clone() => new Font(FontFamily, Size, Style, Unit);
        public void Dispose() { }

        public bool Equals(Font other) => other != null && FontFamily.Equals(other.FontFamily) && Size == other.Size && Style == other.Style && Unit == other.Unit;
        public override bool Equals(object obj) => Equals(obj as Font);
        public override int GetHashCode() => HashCode.Combine(FontFamily, Size, Style, Unit);
        public override string ToString() => $"[Font: Name={Name}, Size={Size}, Units={(int)Unit}, Style={Style}]";
    }
}

namespace System.Windows.Forms
{
    /// <summary>The same values as WinForms' TextFormatFlags.</summary>
    [Flags]
    public enum TextFormatFlags
    {
        GlyphOverhangPadding = 0x0,
        Left = 0x0,
        Default = 0x0,
        Top = 0x0,
        HorizontalCenter = 0x1,
        Right = 0x2,
        VerticalCenter = 0x4,
        Bottom = 0x8,
        WordBreak = 0x10,
        SingleLine = 0x20,
        ExpandTabs = 0x40,
        NoClipping = 0x100,
        ExternalLeading = 0x200,
        NoPrefix = 0x800,
        Internal = 0x1000,
        TextBoxControl = 0x2000,
        PathEllipsis = 0x4000,
        EndEllipsis = 0x8000,
        ModifyString = 0x10000,
        RightToLeft = 0x20000,
        WordEllipsis = 0x40000,
        NoFullWidthCharacterBreak = 0x80000,
        HidePrefix = 0x100000,
        PrefixOnly = 0x200000,
        PreserveGraphicsClipping = 0x1000000,
        PreserveGraphicsTranslateTransform = 0x2000000,
        NoPadding = 0x10000000,
        LeftAndRightPadding = 0x20000000
    }
}
#endif
