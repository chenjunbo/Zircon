using System;
using System.Buffers.Binary;

namespace Shared.Rendering
{
    /// <summary>
    /// Phase 10: the game's DXT1 / DXT5 pictures as plain BGRA pixels, for graphics chips that cannot read them (most phones).
    /// Runs for every picture as it is first drawn, so it makes no garbage.
    /// </summary>
    public static class BlockDecoder
    {
        public static void Dxt1(byte[] source, byte[] destination, int width, int height) => Decode(source, destination, width, height, false);
        public static void Dxt5(byte[] source, byte[] destination, int width, int height) => Decode(source, destination, width, height, true);

        private static void Decode(ReadOnlySpan<byte> source, Span<byte> destination, int width, int height, bool dxt5)
        {
            destination.Clear();
            Span<uint> colours = stackalloc uint[4];
            Span<byte> alphas = stackalloc byte[8];
            int blockSize = dxt5 ? 16 : 8, at = 0;

            for (int top = 0; top < Math.Max(1, height); top += 4)
                for (int left = 0; left < Math.Max(1, width); left += 4, at += blockSize)
                {
                    if (at + blockSize > source.Length) return;
                    ReadOnlySpan<byte> block = source.Slice(at, blockSize);
                    ulong alphaBits = 0;
                    if (dxt5)
                    {
                        alphaBits = BinaryPrimitives.ReadUInt64LittleEndian(block) >> 16;
                        Alphas(block[0], block[1], alphas);
                        block = block.Slice(8);
                    }
                    ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(block), c1 = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(2));
                    uint bits = BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(4));
                    if (!dxt5 && bits == 0xFFFFFFFF && c0 <= c1) continue; // all clear, the most common block: already zero
                    Colours(c0, c1, dxt5, colours);

                    int rows = Math.Min(4, height - top), columns = Math.Min(4, width - left);
                    for (int y = 0; y < rows; y++)
                    {
                        int target = ((top + y) * width + left) * 4;
                        for (int x = 0; x < columns; x++, target += 4)
                        {
                            int texel = y * 4 + x;
                            uint colour = colours[(int)(bits >> (2 * texel)) & 3];
                            if (dxt5) colour = colour & 0x00FFFFFF | (uint)alphas[(int)(alphaBits >> (3 * texel)) & 7] << 24;
                            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(target, 4), colour);
                        }
                    }
                }
        }

        /// <summary>The block's four colours as 0xAARRGGBB (in memory: B, G, R, A).</summary>
        private static void Colours(ushort c0, ushort c1, bool dxt5, Span<uint> colours)
        {
            int r0 = (c0 >> 11) * 255 / 31, g0 = (c0 >> 5 & 0x3F) * 255 / 63, b0 = (c0 & 0x1F) * 255 / 31;
            int r1 = (c1 >> 11) * 255 / 31, g1 = (c1 >> 5 & 0x3F) * 255 / 63, b1 = (c1 & 0x1F) * 255 / 31;
            colours[0] = Pack(r0, g0, b0);
            colours[1] = Pack(r1, g1, b1);
            if (dxt5 || c0 > c1)
            {
                colours[2] = Pack((2 * r0 + r1) / 3, (2 * g0 + g1) / 3, (2 * b0 + b1) / 3);
                colours[3] = Pack((r0 + 2 * r1) / 3, (g0 + 2 * g1) / 3, (b0 + 2 * b1) / 3);
            }
            else
            {
                colours[2] = Pack((r0 + r1) / 2, (g0 + g1) / 2, (b0 + b1) / 2);
                colours[3] = 0;
            }
        }

        private static uint Pack(int r, int g, int b) => 0xFF000000 | (uint)r << 16 | (uint)g << 8 | (uint)b;

        private static void Alphas(int a0, int a1, Span<byte> alphas)
        {
            alphas[0] = (byte)a0;
            alphas[1] = (byte)a1;
            if (a0 > a1)
                for (int i = 1; i < 7; i++) alphas[i + 1] = (byte)(((7 - i) * a0 + i * a1) / 7);
            else
            {
                for (int i = 1; i < 5; i++) alphas[i + 1] = (byte)(((5 - i) * a0 + i * a1) / 5);
                alphas[6] = 0;
                alphas[7] = 255;
            }
        }
    }
}
