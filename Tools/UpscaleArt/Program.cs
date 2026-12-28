// Tools/UpscaleArt: makes high-definition copies of game art with a Real-ESRGAN compact model (4x), and converts the
// 1.45 client's .wil interface libraries. The original art is never changed: HD copies are separate files that the client
// uses when HD art is switched on (Data/HD/<same name>.Zl).
//
//   png  <model.onnx> <2|4> <in.png> <out.png>            one picture
//   tonepng <original.png> <ai.png> <out.png> <detail>    the AI copy's detail on the original's colours (0..1)
//   tonezl  <original.Zl> <ai.Zl> <out.Zl> <detail>       the same for a whole library
//   zl   <model.onnx> <2|4> <in.Zl> <out.Zl>              a whole library
//   wil  <in.wil> <out.Zl>                                 1.45 library -> .Zl, same size (no model)
//   wil  <in.wil> <out.Zl> <model.onnx> <2|4>              1.45 library -> HD .Zl
//   export <in.Zl> <out folder> <index...>             pictures as PNG files (to look at them)
//   batchcheck <model.onnx> <in.Zl> <count>               packed upscaling against one picture at a time (differences)
//   data <model.onnx> <client Data folder> [names...]      the interface libraries (or the named ones) into <Data>/HD/,
//                                                          interface 4x, anything else named 2x; finished ones are skipped
// Add --world to the data mode for the world's art instead of the interface (characters, skills, monsters, maps; 2x);
// Add --cpu to run the model on the CPU; --out <folder> writes the data mode's HD files there instead of <Data>/HD.
using SkiaSharp;

bool cpu = args.Contains("--cpu");
bool world = args.Contains("--world");
string? outRoot = null;
int outAt = Array.IndexOf(args, "--out");
if (outAt >= 0 && outAt + 1 < args.Length) { outRoot = args[outAt + 1]; args = args.Where((_, i) => i != outAt && i != outAt + 1).ToArray(); }
args = args.Where(a => a != "--cpu" && a != "--world").ToArray();

try
{
    switch (args.FirstOrDefault())
    {
        case "export" when args.Length >= 4:
        {
            var pictures = ZlReader.Read(args[1]);
            Directory.CreateDirectory(args[2]);
            foreach (string index in args.Skip(3))
                if (pictures.TryGetValue(int.Parse(index), out Art? art))
                {
                    string file = Path.Combine(args[2], $"{Path.GetFileNameWithoutExtension(args[1])}-{index}.png");
                    Png.Save(file, art.Rgba, art.Width, art.Height);
                    Console.WriteLine($"{index}: {art.Width}x{art.Height} at {art.OffSetX},{art.OffSetY} -> {file}");
                }
                else Console.WriteLine($"{index}: none");
            break;
        }
        case "tonezl" when args.Length == 5:
        {
            // tonezl <original.Zl> <ai.Zl> <out.Zl> <detail>: every picture of an AI copy redone on the original's colours.
            var original = ZlReader.Read(args[1]);
            var ai = ZlReader.Read(args[2]);
            float detail = float.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture);
            int done = 0;
            Parallel.ForEach(ai, pair =>
            {
                if (!original.TryGetValue(pair.Key, out Art? o) || o.Width <= 0 || o.Height <= 0) return;
                Art a = pair.Value;
                int scale = a.Width / o.Width;
                if (scale < 2 || a.Width != o.Width * scale || a.Height != o.Height * scale) return;
                a.Rgba = KeepTones.Apply(o.Rgba, o.Width, o.Height, a.Rgba, scale, detail);
                if (a.Overlay != null && o.Overlay != null && a.Overlay.Width == o.Overlay.Width * scale && a.Overlay.Height == o.Overlay.Height * scale && o.Overlay.Width > 0)
                    a.Overlay.Rgba = KeepTones.Apply(o.Overlay.Rgba, o.Overlay.Width, o.Overlay.Height, a.Overlay.Rgba, scale, detail);
                Interlocked.Increment(ref done);
            });
            // Pictures with only see-through and solid pixels go back to BC1 (half the size), as the AI copies were.
            static bool Binary(byte[] rgba) { for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] != 0 && rgba[i] != 255) return false; return true; }
            foreach (Art a in ai.Values)
                a.BinaryAlpha = Binary(a.Rgba) && (a.Shadow == null || Binary(a.Shadow.Rgba)) && (a.Overlay == null || Binary(a.Overlay.Rgba));
            ZlWriter.Write(args[3], ai);
            Console.WriteLine($"{done} of {ai.Count} pictures on the original's colours -> {args[3]}");
            return 0;
        }
        case "tonepng" when args.Length == 5:
        {
            // tonepng <original.png> <ai.png> <out.png> <detail>: the AI copy's detail on the original's colours.
            using var o = SKBitmap.Decode(args[1]);
            using var a = SKBitmap.Decode(args[2]);
            var (orgba, ow, oh) = Png.ToRgba(o);
            var (argba, aw, ah) = Png.ToRgba(a);
            int scale = aw / ow;
            if (scale < 2 || aw != ow * scale || ah != oh * scale) { Console.WriteLine("the AI picture must be the original times 2 or 4"); return 1; }
            Png.Save(args[3], KeepTones.Apply(orgba, ow, oh, argba, scale, float.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture)), aw, ah);
            return 0;
        }
        case "png" when args.Length == 5:
        {
            using var up = new Upscaler(args[1], cpu);
            int scale = int.Parse(args[2]);
            using var bmp = SKBitmap.Decode(args[3]);
            var (rgba, w, h) = Png.ToRgba(bmp);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            byte[] big = up.Upscale(rgba, w, h, scale);
            Png.Save(args[4], big, w * scale, h * scale);
            Console.WriteLine($"{args[3]}: {w}x{h} -> {w * scale}x{h * scale} on {up.Device} in {sw.ElapsedMilliseconds} ms");
            return 0;
        }
        case "zl" when args.Length == 5:
        {
            using var up = new Upscaler(args[1], cpu);
            Hd.Library(up, ZlReader.Read(args[3]), int.Parse(args[2]), args[4], Path.GetFileName(args[3]));
            return 0;
        }
        case "batchcheck" when args.Length == 4:
        {
            // Packed pictures against pictures upscaled alone: how far apart they come out (0-255 per channel).
            using var up = new Upscaler(args[1], cpu);
            var pics = ZlReader.Read(args[2]).Values.Where(a => a.Width > 0 && a.Height > 0).Take(int.Parse(args[3])).ToList();
            var many = up.UpscaleMany(pics.Select(a => (a.Rgba, a.Width, a.Height)).ToList(), 2);
            double sum = 0; long count = 0; int max = 0, worse = 0, alphaMax = 0, alphaFlips = 0;
            for (int i = 0; i < pics.Count; i++)
            {
                byte[] alone = up.Upscale(pics[i].Rgba, pics[i].Width, pics[i].Height, 2);
                int pictureMax = 0;
                for (int b = 0; b < alone.Length; b += 4)
                {
                    int da = Math.Abs(alone[b + 3] - many[i][b + 3]);
                    alphaMax = Math.Max(alphaMax, da);
                    if (da > 64) alphaFlips++;
                    if (alone[b + 3] < 128 || many[i][b + 3] < 128) continue; // colour only where it shows
                    for (int c = 0; c < 3; c++)
                    {
                        int d = Math.Abs(alone[b + c] - many[i][b + c]);
                        sum += d; count++; pictureMax = Math.Max(pictureMax, d);
                    }
                }
                if (pictureMax > max && Environment.GetEnvironmentVariable("BATCHCHECK_SAVE") is string save)
                {
                    int w2 = pics[i].Width * 2, h2 = pics[i].Height * 2;
                    Png.Save(save + "-alone.png", alone, w2, h2);
                    Png.Save(save + "-packed.png", many[i], w2, h2);
                    Png.Save(save + "-source.png", pics[i].Rgba, pics[i].Width, pics[i].Height);
                }
                max = Math.Max(max, pictureMax);
                if (pictureMax > 32) worse++;
            }
            Console.WriteLine($"{pics.Count} pictures, visible colour: mean difference {sum / Math.Max(1, count):F2}, largest {max}, pictures over 32: {worse}; alpha: largest {alphaMax}, pixels changed by over 64: {alphaFlips}");
            return 0;
        }
        case "wil" when args.Length == 3:
        {
            var art = WilReader.Read(Strip(args[1]));
            ZlWriter.Write(args[2], art);
            Console.WriteLine($"{args[1]} -> {args[2]}: {art.Count} pictures");
            return 0;
        }
        case "wil" when args.Length == 5:
        {
            using var up = new Upscaler(args[3], cpu);
            Hd.Library(up, WilReader.Read(Strip(args[1])), int.Parse(args[4]), args[2], Path.GetFileName(args[1]));
            return 0;
        }
        case "data" when args.Length >= 3:
        {
            using var up = new Upscaler(args[1], cpu);
            string data = args[2], hd = outRoot ?? Path.Combine(data, "HD");
            var names = args.Length > 3 ? args.Skip(3).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
            foreach (string file in Directory.GetFiles(data, "*.Zl").OrderBy(f => world ? Hd.WorldOrder(Path.GetFileNameWithoutExtension(f)) : 0).ThenBy(f => new FileInfo(f).Length))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (names != null && !names.Contains(name)) continue;
                // The interface is the built-in HD pack; --world does everything else (its own patch pack, 2x).
                if (names == null && Hd.IsInterface(name) == world) continue;
                string target = Path.Combine(hd, Path.GetFileName(file));
                if (File.Exists(target) && File.GetLastWriteTimeUtc(target) >= File.GetLastWriteTimeUtc(file)) { Console.WriteLine($"{name}: done before, skipped"); continue; }
                Hd.Library(up, ZlReader.Read(file), Hd.ScaleFor(name), target, name);
            }
            return 0;
        }
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex);
    return 1;
}

Console.Error.WriteLine("usage: see the top of Tools/UpscaleArt/Program.cs");
return 2;

static string Strip(string path) => Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path));

static class Hd
{
    /// <summary>Interface libraries get 4x (they are small and read closely); the world's art gets 2x (decided 2026-12-27).</summary>
    public static int ScaleFor(string name) => IsInterface(name) ? 4 : 2;

    public static bool IsInterface(string name) => Shared.Rendering.MirLibrary.IsInterfaceArt(name);

    private static bool Binary(byte[]? rgba)
    {
        if (rgba == null) return true;
        for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] != 0 && rgba[i] != 255) return false;
        return true;
    }

    /// <summary>
    /// Upscales a library and writes it. Each picture is compressed as soon as it is upscaled (on the CPU, while the GPU
    /// does the next), so only compressed pictures are kept: big libraries fit in memory. The format is known before:
    /// a picture's alpha stays binary when the source's is (see <see cref="Upscaler.Upscale"/>).
    /// </summary>
    public static void Library(Upscaler up, SortedDictionary<int, Art> art, int scale, string target, string name)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool bc1 = art.Count > 0 && art.Values.All(a => Binary(a.Rgba) && Binary(a.Shadow?.Rgba) && Binary(a.Overlay?.Rgba));
        var headers = new SortedDictionary<int, Art>();
        var encoded = new System.Collections.Concurrent.ConcurrentDictionary<int, byte[]>();
        var running = new List<Task>();
        using var slots = new SemaphoreSlim(Math.Max(2, Environment.ProcessorCount));
        long pixels = 0;
        int done = 0;
        // Pictures go to the GPU a group at a time, small ones packed together (see Upscaler.UpscaleMany).
        try
        {
        foreach (var group in Groups(art))
        {
            var layers = new List<(byte[] rgba, int width, int height)>();
            foreach (var (_, a) in group)
            {
                layers.Add((a.Rgba, a.Width, a.Height));
                if (a.Shadow != null) layers.Add((a.Shadow.Rgba, a.Shadow.Width, a.Shadow.Height));
                if (a.Overlay != null) layers.Add((a.Overlay.Rgba, a.Overlay.Width, a.Overlay.Height));
            }
            byte[][] upscaled = up.UpscaleMany(layers, scale);
            int k = 0;
            foreach (var (i, a) in group)
            {
            var big = new Art
            {
                Width = a.Width * scale, Height = a.Height * scale, OffSetX = a.OffSetX * scale, OffSetY = a.OffSetY * scale,
                ShadowType = a.ShadowType, Rgba = upscaled[k++],
            };
            if (a.Shadow != null)
                big.Shadow = new Layer { Width = a.Shadow.Width * scale, Height = a.Shadow.Height * scale, OffSetX = a.Shadow.OffSetX * scale, OffSetY = a.Shadow.OffSetY * scale, Rgba = upscaled[k++] };
            if (a.Overlay != null)
                big.Overlay = new Layer { Width = a.Overlay.Width * scale, Height = a.Overlay.Height * scale, Rgba = upscaled[k++] };
            big.BinaryAlpha = bc1;
            headers[i] = big;
            pixels += (long)a.Width * a.Height;
            a.Rgba = Array.Empty<byte>(); // the source picture is done with
            slots.Wait();
            running.Add(Task.Run(() =>
            {
                try
                {
                    encoded[i] = ZlWriter.EncodePicture(big, bc1);
                    big.Rgba = null!; // keep only the compressed bytes
                    if (big.Shadow != null) big.Shadow.Rgba = null!;
                    if (big.Overlay != null) big.Overlay.Rgba = null!;
                }
                finally { slots.Release(); }
            }));
            if (++done % 200 == 0) Console.WriteLine($"  {name}: {done}/{art.Count}");
            }
        }
        }
        catch
        {
            // An upscale failed: let the compressions already started finish before their semaphore goes away.
            try { Task.WaitAll(running.ToArray()); } catch { }
            throw;
        }
        Task.WaitAll(running.ToArray());
        var upscaleTime = sw.Elapsed;
        ZlWriter.Write(target, headers, new SortedDictionary<int, byte[]>(encoded), bc1);
        Console.WriteLine($"  times: model {Upscaler.ModelTime.Elapsed.TotalSeconds:F0} s, upscale+compress {upscaleTime.TotalSeconds:F0} s, write {(sw.Elapsed - upscaleTime).TotalSeconds:F0} s");
        Console.WriteLine($"{name}: {art.Count} pictures, {pixels / 1000000.0:F1} Mpx, {scale}x on {up.Device}, {sw.Elapsed.TotalSeconds:F0} s -> {target} ({new FileInfo(target).Length / 1048576.0:F1} MB)");
    }

    /// <summary>
    /// Pictures a group at a time: up to 512, and no more than 4 million source pixels, so a group of big pictures (login
    /// screens, map objects) is small and its upscaled pictures fit in memory until they are compressed.
    /// </summary>
    static IEnumerable<List<KeyValuePair<int, Art>>> Groups(SortedDictionary<int, Art> art)
    {
        var group = new List<KeyValuePair<int, Art>>();
        long pixels = 0;
        foreach (var entry in art)
        {
            Art a = entry.Value;
            long size = (long)a.Width * a.Height + (a.Shadow == null ? 0 : (long)a.Shadow.Width * a.Shadow.Height) + (a.Overlay == null ? 0 : (long)a.Overlay.Width * a.Overlay.Height);
            if (group.Count > 0 && (group.Count >= 512 || pixels + size > 4_000_000)) { yield return group; group = new(); pixels = 0; }
            group.Add(entry);
            pixels += size;
        }
        if (group.Count > 0) yield return group;
    }

    /// <summary>The order the world's art is done in: what players see most first.</summary>
    public static int WorldOrder(string name)
    {
        string n = name.ToLowerInvariant();
        if (n.StartsWith("m-") || n.StartsWith("wm-") || n.StartsWith("a-") || n.StartsWith("wa-")) return 0; // characters, hair, weapons
        if (n.StartsWith("magic")) return 1;                                                                    // skills
        if (n.StartsWith("mon-") || n.StartsWith("npc") || n.StartsWith("horse")) return 2;                      // monsters, NPCs, mounts
        if (n.StartsWith("monmagic") || n.StartsWith("equipeffect")) return 3;                                  // monster skills, gear glow
        return 4;                                                                                               // map tiles and the rest
    }
}

static class Png
{
    public static (byte[] rgba, int w, int h) ToRgba(SKBitmap bmp)
    {
        using var pixels = new SKBitmap(new SKImageInfo(bmp.Width, bmp.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (!bmp.CopyTo(pixels, SKColorType.Rgba8888)) throw new InvalidDataException("cannot convert image");
        return (pixels.Bytes, bmp.Width, bmp.Height);
    }

    public static void Save(string path, byte[] rgba, int w, int h)
    {
        using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        System.Runtime.InteropServices.Marshal.Copy(rgba, 0, bmp.GetPixels(), rgba.Length);
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        using var f = File.Create(path);
        data.SaveTo(f);
    }
}
