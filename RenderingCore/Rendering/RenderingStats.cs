using System.Collections.Concurrent;
using System.Drawing;
using System.Linq;
using System.Threading;

namespace Shared.Rendering
{
    /// <summary>
    /// P8-5: live GPU resources the pipelines hold (textures, render targets, read-back copies), for the client's memory log.
    /// The picture budget only sees the game's pictures; this shows everything else (window caches, text, effects).
    /// </summary>
    public static class RenderingStats
    {
        private static long _textures, _textureBytes, _targets, _targetBytes, _staging, _stagingBytes;

        public static long Textures => Interlocked.Read(ref _textures);
        public static long TextureBytes => Interlocked.Read(ref _textureBytes);
        public static long Targets => Interlocked.Read(ref _targets);
        public static long TargetBytes => Interlocked.Read(ref _targetBytes);
        public static long Staging => Interlocked.Read(ref _staging);
        public static long StagingBytes => Interlocked.Read(ref _stagingBytes);

        // How many live textures there are of each size from a quarter of a megabyte up: names what holds the memory.
        private static readonly ConcurrentDictionary<Size, (int Count, long Bytes)> Big = new();

        internal static void Texture(long bytes, bool target, int sign, Size size = default)
        {
            if (bytes >= 256 * 1024 && !size.IsEmpty)
                Big.AddOrUpdate(size, _ => (sign, sign * bytes), (_, now) => (now.Count + sign, now.Bytes + sign * bytes));
            if (target) { Interlocked.Add(ref _targets, sign); Interlocked.Add(ref _targetBytes, sign * bytes); }
            else { Interlocked.Add(ref _textures, sign); Interlocked.Add(ref _textureBytes, sign * bytes); }
        }

        internal static void StagingCopy(long bytes, int sign)
        {
            Interlocked.Add(ref _staging, sign);
            Interlocked.Add(ref _stagingBytes, sign * bytes);
        }

        /// <summary>The sizes that take the most, e.g. "3x 3840x2160 (95 MB)".</summary>
        public static string Biggest(int most = 8) => string.Join(", ", Big.Where(x => x.Value.Count > 0).OrderByDescending(x => x.Value.Bytes).Take(most)
            .Select(x => $"{x.Value.Count}x {x.Key.Width}x{x.Key.Height} ({x.Value.Bytes / 1048576F:0.#} MB)"));

        public static string Describe()
        {
            const long MB = 1024 * 1024;
            return $"GPU textures {Textures:#,##0} ({TextureBytes / MB:#,##0} MB), render targets {Targets:#,##0} ({TargetBytes / MB:#,##0} MB), read-back copies {Staging:#,##0} ({StagingBytes / MB:#,##0} MB); biggest {Biggest()}";
        }
    }
}
