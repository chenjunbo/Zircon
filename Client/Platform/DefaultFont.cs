using System;
using System.Collections.Generic;
using System.Linq;

namespace Client.Platform
{
    /// <summary>
    /// P4-9: the built-in default font (Microsoft Sans Serif) has no Chinese glyphs, so Chinese text fell back to a
    /// substitute font that looks blurred at small sizes. With the Chinese interface and the default font left
    /// unchanged, use the first installed font made for Chinese instead. A font the player chose is never replaced.
    /// </summary>
    public static class DefaultFont
    {
        public const string BuiltIn = "Microsoft Sans Serif";
        public static readonly string[] ChineseFonts = { "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Hiragino Sans GB", "Noto Sans CJK SC", "Noto Sans SC", "Source Han Sans SC", "SimSun" };

        public static string Pick(string configured, string language, IEnumerable<string> installed)
        {
            if (!string.Equals(configured, BuiltIn, StringComparison.OrdinalIgnoreCase)) return configured;
            if (!string.Equals(language, "Chinese", StringComparison.OrdinalIgnoreCase)) return configured;
            var have = new HashSet<string>(installed ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            return ChineseFonts.FirstOrDefault(have.Contains) ?? configured;
        }

        public static IEnumerable<string> InstalledFamilies()
        {
            try { return SkiaSharp.SKFontManager.Default.GetFontFamilies(); }
            catch { return Array.Empty<string>(); }
        }
    }
}
