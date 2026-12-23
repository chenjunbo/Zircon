using System;
using System.Drawing;
using System.IO;
using SkiaSharp;

namespace Shared.Rendering
{
    /// <summary>
    /// P4-7: image work without System.Drawing.Common (Windows only), for the macOS / Linux build: decoding with
    /// SkiaSharp and the light texture computed directly. Pixels are 32-bit BGRA, not premultiplied, as GDI's
    /// Format32bppArgb gives them; Tests/ClientPlatformChecks compares both with GDI on Windows.
    /// </summary>
    public static class PortableImage
    {
        /// <summary>Decodes a PNG (or any format SkiaSharp reads) into BGRA rows without padding.</summary>
        public static byte[] DecodeBgra(byte[] buffer, out Size size)
        {
            using SKCodec codec = SKCodec.Create(new MemoryStream(buffer ?? Array.Empty<byte>()))
                ?? throw new InvalidDataException("The image could not be read.");
            return Decode(codec, out size);
        }

        public static byte[] DecodeBgraFile(string path, out Size size)
        {
            using SKCodec codec = SKCodec.Create(path) ?? throw new InvalidDataException($"The image {path} could not be read.");
            return Decode(codec, out size);
        }

        private static byte[] Decode(SKCodec codec, out Size size)
        {
            SKImageInfo info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            byte[] pixels = new byte[info.BytesSize];
            unsafe
            {
                fixed (byte* p = pixels)
                {
                    SKCodecResult result = codec.GetPixels(info, (IntPtr)p);
                    if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
                        throw new InvalidDataException($"The image could not be decoded ({result}).");
                }
            }

            size = new Size(info.Width, info.Height);
            return pixels;
        }

        /// <summary>
        /// The light texture: an ellipse filling the area in colour (200, 200, 200), opaque at the centre and fading
        /// linearly to transparent at its edge, transparent outside (what GDI's PathGradientBrush on the ellipse draws).
        /// </summary>
        public static byte[] CreateLightData(int width, int height)
        {
            byte[] result = new byte[Math.Max(0, width) * Math.Max(0, height) * 4];
            if (width <= 0 || height <= 0)
                return result;

            double rx = width / 2D, ry = height / 2D;
            for (int y = 0; y < height; y++)
            {
                double dy = (y + 0.5D - ry) / ry;
                for (int x = 0; x < width; x++)
                {
                    double dx = (x + 0.5D - rx) / rx;
                    double t = 1D - Math.Sqrt(dx * dx + dy * dy);
                    byte alpha = (byte)Math.Round(255D * Math.Max(0D, t));
                    if (alpha == 0) continue;

                    int i = (y * width + x) * 4;
                    // As GDI draws it (pixels not premultiplied): the colour stays, only the alpha fades.
                    result[i] = 200;
                    result[i + 1] = 200;
                    result[i + 2] = 200;
                    result[i + 3] = alpha;
                }
            }

            return result;
        }
    }
}
