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
    public byte[] Upscale(byte[] rgba, int width, int height, int scale) => Upscale(rgba, width, height, scale, out _);

    /// <summary>
    /// binaryAlpha: the picture is only fully opaque or fully transparent (most of the game's art). Its outline is then
    /// enlarged smoothly and cut at half (no model pass), and stays all-or-nothing, so the library can be stored as BC1.
    /// </summary>
    public byte[] Upscale(byte[] rgba, int width, int height, int scale, out bool binaryAlpha)
    {
        var job = Prepare(rgba, width, height, scale);
        job.BigColour = Run(job.Colour!, width, height);
        if (job.Alpha != null) job.BigAlpha = Run(job.Alpha, width, height);
        binaryAlpha = job.Binary;
        return Finish(job);
    }

    /// <summary>
    /// Many pictures at once: small ones are packed together into one tile per model pass (a game library has thousands of
    /// small pictures, and one pass each is what takes the time), big ones are upscaled as before. Pictures in a tile are
    /// <see cref="Gap"/> apart with nothing between them, as a picture upscaled alone has nothing around it.
    /// </summary>
    public byte[][] UpscaleMany(IReadOnlyList<(byte[] rgba, int width, int height)> pictures, int scale)
    {
        var results = new byte[pictures.Count][];
        var passes = new List<(float[] planes, int w, int h, Action<float[]> done)>();
        for (int i = 0; i < pictures.Count; i++)
        {
            var (rgba, w, h) = pictures[i];
            if (w == 0 || h == 0) { results[i] = Array.Empty<byte>(); continue; }
            // A big picture alone, finished at once: only one is held at a time, as before.
            if (w > Atlas || h > Atlas) { results[i] = Upscale(rgba, w, h, scale); continue; }

            var job = Prepare(rgba, w, h, scale);
            int index = i, pending = job.Alpha != null ? 2 : 1;
            void Done()
            {
                if (--pending > 0) return;
                results[index] = Finish(job);
                job.Colour = job.Alpha = job.BigColour = job.BigAlpha = null; // the floats go as soon as the picture is done
                job.CutAlpha = null;
            }
            // Colour and alpha passes have the same size, so they stay next to each other in the (stable) order below:
            // a picture waits for at most one more tile.
            passes.Add((job.Colour!, w, h, o => { job.BigColour = o; Done(); }));
            if (job.Alpha != null) passes.Add((job.Alpha, w, h, o => { job.BigAlpha = o; Done(); }));
        }
        var sorted = passes.OrderByDescending(p => p.h).ThenByDescending(p => p.w).ToList();
        passes.Clear(); // only the sorted list holds the inputs now, so RunPacked can let each go once it is done
        RunPacked(sorted);
        return results;
    }

    /// <summary>
    /// The packed tile's size (fixed, so the GPU keeps one compiled shape) and the space between pictures.
    /// Measured (batchcheck): visible colour differs from one picture at a time by about 1 in 255 on average, the most
    /// at a picture's outer pixels (alone, the model pads every layer with zeros there; packed, it sees empty space);
    /// gaps of 40 or 100 change nothing, the worst pictures look the same. About 9 times faster on small art.
    /// </summary>
    public const int Atlas = 256, Gap = 16;

    void RunPacked(List<(float[] planes, int w, int h, Action<float[]> done)> passes)
    {
        int next = 0;
        while (next < passes.Count)
        {
            // Shelves: left to right, then a new row under the tallest of the row.
            var placed = new List<(int index, int x, int y)>();
            int x = 0, y = 0, rowH = 0;
            for (; next < passes.Count; next++)
            {
                var p = passes[next];
                if (x > 0 && x + p.w > Atlas) { x = 0; y += rowH + Gap; rowH = 0; }
                if (y + p.h > Atlas) break;
                placed.Add((next, x, y));
                x += p.w + Gap;
                rowH = Math.Max(rowH, p.h);
            }
            const int n = Atlas * Atlas;
            float[] tile = new float[3 * n];
            foreach (var (index, px, py) in placed)
            {
                var p = passes[index];
                int pn = p.w * p.h;
                for (int c = 0; c < 3; c++)
                    for (int row = 0; row < p.h; row++)
                        Array.Copy(p.planes, c * pn + row * p.w, tile, c * n + (py + row) * Atlas + px, p.w);
            }
            ModelTime.Start();
            using var output = _session.Run(new[] { NamedOnnxValue.CreateFromTensor("x", new DenseTensor<float>(tile, new[] { 1, 3, Atlas, Atlas })) });
            ModelTime.Stop();
            float[] o = output.First().AsTensor<float>() is DenseTensor<float> dense ? dense.Buffer.ToArray() : output.First().AsTensor<float>().ToArray();
            const int O = Atlas * Model, ON = O * O;
            foreach (var (index, px, py) in placed)
            {
                var p = passes[index];
                int W = p.w * Model, H = p.h * Model, N = W * H;
                float[] big = new float[3 * N];
                for (int c = 0; c < 3; c++)
                    for (int row = 0; row < H; row++)
                        Array.Copy(o, c * ON + (py * Model + row) * O + px * Model, big, c * N + row * W, W);
                p.done(big);
                passes[index] = default; // its input planes go too
            }
        }
    }

    sealed class Job
    {
        public byte[] Rgba = null!;
        public int Width, Height, Scale;
        public bool Opaque, Binary;
        public float[]? Colour, Alpha, BigColour, BigAlpha;
        public byte[]? CutAlpha;
    }

    Job Prepare(byte[] rgba, int width, int height, int scale)
    {
        if (scale != 2 && scale != 4) throw new ArgumentOutOfRangeException(nameof(scale));
        var job = new Job { Rgba = rgba, Width = width, Height = height, Scale = scale, Opaque = true, Binary = true };
        int n = width * height;
        for (int i = 0; i < n; i++)
        {
            byte a = rgba[i * 4 + 3];
            if (a != 255) job.Opaque = false;
            if (a != 0 && a != 255) job.Binary = false;
        }

        job.Colour = new float[3 * n];
        byte[] filled = Bleed(rgba, width, height);
        for (int i = 0; i < n; i++)
            for (int c = 0; c < 3; c++) job.Colour[c * n + i] = filled[i * 4 + c] / 255F;

        job.CutAlpha = job.Binary && !job.Opaque ? SmoothCut(rgba, width, height, Model) : null;
        if (!job.Opaque && job.CutAlpha == null)
        {
            job.Alpha = new float[3 * n];
            for (int i = 0; i < n; i++) job.Alpha[i] = job.Alpha[n + i] = job.Alpha[2 * n + i] = rgba[i * 4 + 3] / 255F;
        }
        return job;
    }

    static byte[] Finish(Job job)
    {
        int W = job.Width * Model, H = job.Height * Model, N = W * H;
        if (N == 0) return Array.Empty<byte>();
        float[] bigColour = job.BigColour!;
        float[]? bigAlpha = job.BigAlpha;
        byte[] big = new byte[N * 4];
        for (int i = 0; i < N; i++)
        {
            for (int c = 0; c < 3; c++) big[i * 4 + c] = ToByte(bigColour[c * N + i]);
            big[i * 4 + 3] = job.CutAlpha != null ? job.CutAlpha[i] : bigAlpha == null ? (byte)255 : ToByte((bigAlpha[i] + bigAlpha[N + i] + bigAlpha[2 * N + i]) / 3F);
        }
        if (job.Scale == 4) return big;
        byte[] half = Halve(big, W, H);
        if (job.Binary) for (int i = 3; i < half.Length; i += 4) half[i] = half[i] >= 128 ? (byte)255 : (byte)0;
        return half;
    }

    /// <summary>Alpha enlarged with bilinear filtering and cut at half: smooth outlines, still all-or-nothing.</summary>
    static byte[] SmoothCut(byte[] rgba, int width, int height, int scale)
    {
        int W = width * scale, H = height * scale;
        byte[] a = new byte[W * H];
        for (int Y = 0; Y < H; Y++)
        {
            float fy = (Y + 0.5F) / scale - 0.5F;
            int y0 = Math.Clamp((int)MathF.Floor(fy), 0, height - 1), y1 = Math.Min(y0 + 1, height - 1);
            float ty = Math.Clamp(fy - y0, 0, 1);
            for (int X = 0; X < W; X++)
            {
                float fx = (X + 0.5F) / scale - 0.5F;
                int x0 = Math.Clamp((int)MathF.Floor(fx), 0, width - 1), x1 = Math.Min(x0 + 1, width - 1);
                float tx = Math.Clamp(fx - x0, 0, 1);
                float v = (rgba[(y0 * width + x0) * 4 + 3] * (1 - tx) + rgba[(y0 * width + x1) * 4 + 3] * tx) * (1 - ty)
                        + (rgba[(y1 * width + x0) * 4 + 3] * (1 - tx) + rgba[(y1 * width + x1) * 4 + 3] * tx) * ty;
                a[Y * W + X] = v >= 127.5F ? (byte)255 : (byte)0;
            }
        }
        return a;
    }

    static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255F), 0, 255);

    public static readonly System.Diagnostics.Stopwatch ModelTime = new();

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
                float[] tile = new float[3 * w * h];
                for (int c = 0; c < 3; c++)
                    for (int y = 0; y < h; y++)
                        Array.Copy(planes, c * width * height + (y0 + y) * width + x0, tile, (c * h + y) * w, w);
                ModelTime.Start();
                using var output = _session.Run(new[] { NamedOnnxValue.CreateFromTensor("x", new DenseTensor<float>(tile, new[] { 1, 3, h, w })) });
                ModelTime.Stop();
                float[] o = output.First().AsTensor<float>() is DenseTensor<float> dense ? dense.Buffer.ToArray() : output.First().AsTensor<float>().ToArray();
                int ow = w * Model, oh = h * Model;
                int cx0 = (tx - x0) * Model, cy0 = (ty - y0) * Model;
                int cw = (Math.Min(width, tx + Tile) - tx) * Model, ch = (Math.Min(height, ty + Tile) - ty) * Model;
                for (int c = 0; c < 3; c++)
                    for (int y = 0; y < ch; y++)
                        Array.Copy(o, (c * oh + cy0 + y) * ow + cx0, result, c * W * H + (ty * Model + y) * W + tx * Model, cw);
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
