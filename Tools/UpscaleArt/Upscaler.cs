using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

/// <summary>
/// Runs a Real-ESRGAN compact model (SRVGGNetCompact, 4x) over RGBA images.
/// Colour goes through the model after transparent pixels are filled with nearby colours (no dark fringes);
/// alpha goes through the model on its own as a grey image. Large images are cut into overlapping tiles.
/// A 2x result is the 4x result reduced by 2 with a box filter.
/// </summary>
sealed class Upscaler : IDisposable
{
    const int Model = 4, Tile = 192, Pad = 12;
    readonly InferenceSession _session;
    public string Device { get; }

    public Upscaler(string modelPath, bool cpu)
    {
        var options = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        Device = "CPU";
        if (!cpu)
        {
            try { options.AppendExecutionProvider_DML(0); Device = "DirectML"; }
            catch (Exception ex) { Console.Error.WriteLine("DirectML unavailable, using CPU: " + ex.Message); }
        }
        _session = new InferenceSession(modelPath, options);
    }

    public void Dispose() => _session.Dispose();

    /// <summary>rgba: width*height*4 bytes (R,G,B,A). Returns the image scale times bigger.</summary>
    public byte[] Upscale(byte[] rgba, int width, int height, int scale)
    {
        if (scale != 2 && scale != 4) throw new ArgumentOutOfRangeException(nameof(scale));
        int n = width * height;
        bool opaque = true;
        for (int i = 0; i < n; i++) if (rgba[i * 4 + 3] != 255) { opaque = false; break; }

        float[] colour = new float[3 * n];
        byte[] filled = Bleed(rgba, width, height);
        for (int i = 0; i < n; i++)
            for (int c = 0; c < 3; c++) colour[c * n + i] = filled[i * 4 + c] / 255F;
        float[] bigColour = Run(colour, width, height);

        int W = width * Model, H = height * Model, N = W * H;
        float[]? bigAlpha = null;
        if (!opaque)
        {
            float[] alpha = new float[3 * n];
            for (int i = 0; i < n; i++) alpha[i] = alpha[n + i] = alpha[2 * n + i] = rgba[i * 4 + 3] / 255F;
            bigAlpha = Run(alpha, width, height);
        }

        byte[] big = new byte[N * 4];
        for (int i = 0; i < N; i++)
        {
            for (int c = 0; c < 3; c++) big[i * 4 + c] = ToByte(bigColour[c * N + i]);
            big[i * 4 + 3] = bigAlpha == null ? (byte)255 : ToByte((bigAlpha[i] + bigAlpha[N + i] + bigAlpha[2 * N + i]) / 3F);
        }
        return scale == 4 ? big : Halve(big, W, H);
    }

    static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255F), 0, 255);

    float[] Run(float[] planes, int width, int height)
    {
        int W = width * Model, H = height * Model;
        float[] result = new float[3 * W * H];
        for (int ty = 0; ty < height; ty += Tile)
            for (int tx = 0; tx < width; tx += Tile)
            {
                int x0 = Math.Max(0, tx - Pad), y0 = Math.Max(0, ty - Pad);
                int x1 = Math.Min(width, tx + Tile + Pad), y1 = Math.Min(height, ty + Tile + Pad);
                int w = x1 - x0, h = y1 - y0;
                var input = new DenseTensor<float>(new[] { 1, 3, h, w });
                for (int c = 0; c < 3; c++)
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                            input[0, c, y, x] = planes[c * width * height + (y0 + y) * width + x0 + x];
                using var output = _session.Run(new[] { NamedOnnxValue.CreateFromTensor("x", input) });
                var o = output.First().AsTensor<float>();
                int cx0 = tx, cy0 = ty, cx1 = Math.Min(width, tx + Tile), cy1 = Math.Min(height, ty + Tile);
                for (int c = 0; c < 3; c++)
                    for (int y = (cy0 - y0) * Model; y < (cy1 - y0) * Model; y++)
                        for (int x = (cx0 - x0) * Model; x < (cx1 - x0) * Model; x++)
                            result[c * W * H + (y0 * Model + y) * W + x0 * Model + x] = o[0, c, y, x];
            }
        return result;
    }

    /// <summary>Gives fully transparent pixels the colour of the nearest visible pixel, so edges upscale without a dark rim.</summary>
    static byte[] Bleed(byte[] rgba, int width, int height)
    {
        byte[] img = (byte[])rgba.Clone();
        bool[] known = new bool[width * height];
        var frontier = new List<int>();
        for (int i = 0; i < known.Length; i++) if (img[i * 4 + 3] > 0) known[i] = true;
        for (int pass = 0; pass < 32; pass++)
        {
            frontier.Clear();
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    if (known[i]) continue;
                    int r = 0, g = 0, b = 0, k = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                            int j = ny * width + nx;
                            if (!known[j]) continue;
                            r += img[j * 4]; g += img[j * 4 + 1]; b += img[j * 4 + 2]; k++;
                        }
                    if (k == 0) continue;
                    img[i * 4] = (byte)(r / k); img[i * 4 + 1] = (byte)(g / k); img[i * 4 + 2] = (byte)(b / k);
                    frontier.Add(i);
                }
            if (frontier.Count == 0) break;
            foreach (int i in frontier) known[i] = true;
        }
        return img;
    }

    static byte[] Halve(byte[] big, int W, int H)
    {
        int w = W / 2, h = H / 2;
        byte[] small = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int a0 = ((2 * y) * W + 2 * x) * 4, a1 = a0 + 4, a2 = a0 + W * 4, a3 = a2 + 4;
                // Premultiplied average, so transparent neighbours do not darken the edge.
                float aSum = big[a0 + 3] + big[a1 + 3] + big[a2 + 3] + big[a3 + 3];
                int o = (y * w + x) * 4;
                for (int c = 0; c < 3; c++)
                {
                    float v = aSum > 0
                        ? (big[a0 + c] * big[a0 + 3] + big[a1 + c] * big[a1 + 3] + big[a2 + c] * big[a2 + 3] + big[a3 + c] * big[a3 + 3]) / aSum
                        : (big[a0 + c] + big[a1 + c] + big[a2 + c] + big[a3 + c]) / 4F;
                    small[o + c] = (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
                }
                small[o + 3] = (byte)Math.Clamp((int)MathF.Round(aSum / 4F), 0, 255);
            }
        return small;
    }
}
