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

        internal static void Texture(long bytes, bool target, int sign)
        {
            if (target) { Interlocked.Add(ref _targets, sign); Interlocked.Add(ref _targetBytes, sign * bytes); }
            else { Interlocked.Add(ref _textures, sign); Interlocked.Add(ref _textureBytes, sign * bytes); }
        }

        internal static void StagingCopy(long bytes, int sign)
        {
            Interlocked.Add(ref _staging, sign);
            Interlocked.Add(ref _stagingBytes, sign * bytes);
        }

        public static string Describe()
        {
            const long MB = 1024 * 1024;
            return $"GPU textures {Textures:#,##0} ({TextureBytes / MB:#,##0} MB), render targets {Targets:#,##0} ({TargetBytes / MB:#,##0} MB), read-back copies {Staging:#,##0} ({StagingBytes / MB:#,##0} MB)";
        }
    }
}
