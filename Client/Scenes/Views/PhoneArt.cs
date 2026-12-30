using Client.Envir;
using Library;
using Shared.Rendering;
using System;
using System.Drawing;

namespace Client.Scenes.Views
{
    /// <summary>Phase 10: the round shapes of the phone's interface: circles, bars with round ends and pictures cut round.</summary>
    public static class PhoneArt
    {
        public static readonly Color Gold = Color.FromArgb(230, 200, 165, 100);
        /// <summary>The game's own red "!" (new mail, a finished quest).</summary>
        public const int NewSign = 240;

        private const int Grain = 256;
        private static RenderTexture _disc, _ring;
        private static int _renderer;

        private static void Ready()
        {
            if (_renderer != RenderingPipelineManager.Generation) _disc = _ring = default; // they went with the renderer they were made in
            _renderer = RenderingPipelineManager.Generation;
            if (!_disc.IsValid) _disc = Round(Grain, 0F);
            if (!_ring.IsValid) _ring = Round(Grain, 0.92F);
        }

        /// <summary>The game's screen goes.</summary>
        public static void Release()
        {
            if (_renderer == RenderingPipelineManager.Generation)
            {
                if (_disc.IsValid) RenderingPipelineManager.ReleaseTexture(_disc);
                if (_ring.IsValid) RenderingPipelineManager.ReleaseTexture(_ring);
            }
            _disc = _ring = default;
        }

        /// <summary>A filled circle with an edge.</summary>
        public static void Circle(RectangleF area, Color fill, Color edge)
        {
            Ready();
            var source = new Rectangle(0, 0, Grain, Grain);
            if (fill.A > 0) RenderingPipelineManager.DrawTexture(_disc, source, area, fill);
            if (edge.A > 0) RenderingPipelineManager.DrawTexture(_ring, source, area, edge);
        }

        /// <summary>A bar with round ends, of which the first <paramref name="part"/> (0-1) is drawn.</summary>
        public static void Bar(RectangleF area, Color colour, float part = 1F)
        {
            part = Math.Clamp(part, 0F, 1F);
            float shown = area.Width * part, cap = Math.Min(area.Height, area.Width) / 2F;
            if (colour.A == 0 || shown < 0.5F) return;
            Ready();
            const int half = Grain / 2;
            float left = Math.Min(cap, shown), middle = Math.Min(area.Width - cap * 2, shown - cap), right = shown - (area.Width - cap);
            int Cut(float width) => Math.Clamp((int)Math.Round(half * width / cap), 1, half);
            RenderingPipelineManager.DrawTexture(_disc, new Rectangle(0, 0, Cut(left), Grain), new RectangleF(area.X, area.Y, left, area.Height), colour);
            if (middle > 0) RenderingPipelineManager.DrawTexture(_disc, new Rectangle(half - 4, 8, 8, Grain - 16), new RectangleF(area.X + cap, area.Y, middle, area.Height), colour);
            if (right > 0) RenderingPipelineManager.DrawTexture(_disc, new Rectangle(half, 0, Cut(right), Grain), new RectangleF(area.Right - cap, area.Y, right, area.Height), colour);
        }

        /// <summary>
        /// The square <paramref name="part"/> (of the picture, 0-1) of a game picture, cut round into <paramref name="area"/>: a strip
        /// for each of its lines. A ring over its rim hides the steps. False when there is no such picture.
        /// </summary>
        public static bool Picture(LibraryFile file, int index, RectangleF part, RectangleF area, Color tint)
        {
            if (index < 0 || !CEnvir.LibraryList.TryGetValue(file, out MirLibrary library)) return false;
            if (!library.TryGetTexture(index, ImageType.Image, out MirImage image, out RenderTexture texture, out Rectangle? source) || image.Width <= 0 || image.Height <= 0) return false;
            Rectangle all = source ?? new Rectangle(0, 0, image.Width, image.Height);
            var whole = new Rectangle(all.X + (int)(all.Width * part.X), all.Y + (int)(all.Height * part.Y), Math.Max(1, (int)(all.Width * part.Width)), Math.Max(1, (int)(all.Height * part.Height)));
            int strip = Math.Max(1, whole.Height / 100); // enough lines for any phone, also of a 4x picture
            float x = area.X, y = area.Y, wide = area.Width, high = area.Height;
            for (int line = 0; line < whole.Height; line += strip)
            {
                int lines = Math.Min(strip, whole.Height - line);
                float up = (line + lines / 2F) / whole.Height * 2 - 1;
                int half = (int)Math.Round(Math.Sqrt(Math.Max(0, 1 - up * up)) * whole.Width / 2);
                if (half < 1) continue;
                int from = Math.Max(0, whole.Width / 2 - half), width = Math.Min(whole.Width - from, half * 2);
                RenderingPipelineManager.DrawTexture(texture, new Rectangle(whole.X + from, whole.Y + line, width, lines),
                    new RectangleF(x + wide * from / whole.Width, y + high * line / whole.Height, wide * width / whole.Width, high * lines / whole.Height), tint);
            }
            return true;
        }

        /// <summary>A game picture as big as fits into <paramref name="area"/>, without <paramref name="cut"/> of it at every side (its own frame).</summary>
        public static bool Fit(LibraryFile file, int index, RectangleF area, Color tint, float cut = 0F)
        {
            if (index < 0 || !CEnvir.LibraryList.TryGetValue(file, out MirLibrary library)) return false;
            if (!library.TryGetTexture(index, ImageType.Image, out MirImage image, out RenderTexture texture, out Rectangle? source) || image.Width <= 0 || image.Height <= 0) return false;
            Rectangle whole = source ?? new Rectangle(0, 0, image.Width, image.Height);
            whole.Inflate(-(int)(whole.Width * cut), -(int)(whole.Height * cut));
            float fit = Math.Min(area.Width / whole.Width, area.Height / whole.Height), wide = whole.Width * fit, high = whole.Height * fit;
            RenderingPipelineManager.DrawTexture(texture, whole, new RectangleF(area.X + (area.Width - wide) / 2, area.Y + (area.Height - high) / 2, wide, high), tint);
            return true;
        }

        /// <summary>A white circle, or from <paramref name="hole"/> of its radius on a ring, with soft edges.</summary>
        private static unsafe RenderTexture Round(int size, float hole)
        {
            RenderTexture texture = RenderingPipelineManager.CreateTexture(new Size(size, size), RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);
            using TextureLock pixels = RenderingPipelineManager.LockTexture(texture, TextureLockMode.Discard);
            float radius = size / 2F;
            for (int y = 0; y < size; y++)
            {
                uint* row = (uint*)((byte*)pixels.DataPointer + y * pixels.Pitch);
                for (int x = 0; x < size; x++)
                {
                    float far = (float)Math.Sqrt((x + 0.5F - radius) * (x + 0.5F - radius) + (y + 0.5F - radius) * (y + 0.5F - radius));
                    float solid = Math.Clamp((radius - far) / 2F, 0F, 1F);
                    if (hole > 0) solid *= Math.Clamp((far - radius * hole) / 2F, 0F, 1F);
                    row[x] = (uint)(solid * 255F + 0.5F) << 24 | 0xFFFFFF;
                }
            }
            return texture;
        }
    }
}
