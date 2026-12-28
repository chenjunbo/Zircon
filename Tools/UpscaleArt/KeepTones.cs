/// <summary>
/// The AI copy's fine detail on the original's colours: the original enlarged smoothly (Catmull-Rom) carries the
/// colours, light and contrast; the AI copy adds only what a blur of it takes away (edges, texture), scaled by
/// <c>detail</c>. Used for art whose AI copy looks too bright or redrawn (the 1.45 interface).
/// </summary>
public static class KeepTones
{
    public static byte[] Apply(byte[] original, int w, int h, byte[] ai, int scale, float detail)
    {
        int bw = w * scale, bh = h * scale;
        // Enlarged with premultiplied colour, so see-through pixels (black underneath) do not darken the edges.
        byte[] pre = new byte[original.Length];
        for (int i = 0; i < original.Length; i += 4)
        {
            int alpha = original[i + 3];
            for (int c = 0; c < 3; c++) pre[i + c] = (byte)(original[i + c] * alpha / 255);
            pre[i + 3] = (byte)alpha;
        }
        float[] smooth = Enlarge(pre, w, h, scale);
        for (int i = 0; i < smooth.Length; i += 4)
        {
            float alpha = smooth[i + 3];
            for (int c = 0; c < 3; c++) smooth[i + c] = alpha > 8 ? smooth[i + c] * 255F / alpha : float.NaN;
        }
        float[] aiF = new float[bw * bh * 4];
        for (int i = 0; i < aiF.Length; i++) aiF[i] = ai[i];
        float[] blur = Blur(aiF, bw, bh, Math.Max(1, scale / 2), 3);

        byte[] result = new byte[bw * bh * 4];
        for (int p = 0; p < bw * bh; p++)
        {
            int i = p * 4;
            for (int c = 0; c < 3; c++)
                result[i + c] = float.IsNaN(smooth[i + c]) ? ai[i + c] // where the original is see-through: the AI copy's own colour
                    : (byte)Math.Clamp(MathF.Round(smooth[i + c] + detail * (aiF[i + c] - blur[i + c])), 0, 255);
            result[i + 3] = ai[i + 3];
        }
        return result;
    }

    // Catmull-Rom enlargement, edges clamped.
    private static float[] Enlarge(byte[] src, int w, int h, int scale)
    {
        int bw = w * scale, bh = h * scale;
        float[] tmp = new float[bw * h * 4], dst = new float[bw * bh * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < bw; x++)
            {
                float sx = (x + 0.5F) / scale - 0.5F; int x0 = (int)MathF.Floor(sx); float t = sx - x0;
                for (int c = 0; c < 4; c++)
                {
                    float v = 0;
                    for (int k = -1; k <= 2; k++)
                        v += Weight(k - t) * src[(y * w + Math.Clamp(x0 + k, 0, w - 1)) * 4 + c];
                    tmp[(y * bw + x) * 4 + c] = v;
                }
            }
        for (int y = 0; y < bh; y++)
        {
            float sy = (y + 0.5F) / scale - 0.5F; int y0 = (int)MathF.Floor(sy); float t = sy - y0;
            for (int x = 0; x < bw; x++)
                for (int c = 0; c < 4; c++)
                {
                    float v = 0;
                    for (int k = -1; k <= 2; k++)
                        v += Weight(k - t) * tmp[(Math.Clamp(y0 + k, 0, h - 1) * bw + x) * 4 + c];
                    dst[(y * bw + x) * 4 + c] = v;
                }
        }
        return dst;
    }

    private static float Weight(float x)
    {
        x = MathF.Abs(x);
        if (x < 1) return 1.5F * x * x * x - 2.5F * x * x + 1;
        if (x < 2) return -0.5F * x * x * x + 2.5F * x * x - 4 * x + 2;
        return 0;
    }

    // Repeated box blur (close to a Gaussian), edges clamped.
    private static float[] Blur(float[] src, int w, int h, int radius, int passes)
    {
        float[] a = (float[])src.Clone(), b = new float[a.Length];
        for (int pass = 0; pass < passes; pass++)
        {
            Box(a, b, w, h, radius, true);
            Box(b, a, w, h, radius, false);
        }
        return a;
    }

    private static void Box(float[] src, float[] dst, int w, int h, int r, bool horizontal)
    {
        int lines = horizontal ? h : w, length = horizontal ? w : h;
        float n = 2 * r + 1;
        for (int line = 0; line < lines; line++)
            for (int c = 0; c < 4; c++)
            {
                int At(int i) => (horizontal ? line * w + Math.Clamp(i, 0, length - 1) : Math.Clamp(i, 0, length - 1) * w + line) * 4 + c;
                float sum = 0;
                for (int k = -r; k <= r; k++) sum += src[At(k)];
                for (int i = 0; i < length; i++)
                {
                    dst[At(i)] = sum / n;
                    sum += src[At(i + r + 1)] - src[At(i - r)];
                }
            }
    }
}
