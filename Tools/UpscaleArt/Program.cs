// Tools/UpscaleArt: makes high-definition copies of game art with a Real-ESRGAN compact model (4x), and converts the
// 1.45 client's .wil interface libraries. The original art is never changed: HD copies are separate files that the client
// uses when HD art is switched on (Data/HD/<same name>.Zl).
//
//   png  <model.onnx> <2|4> <in.png> <out.png>            one picture
//   zl   <model.onnx> <2|4> <in.Zl> <out.Zl>              a whole library
//   wil  <in.wil> <out.Zl>                                 1.45 library -> .Zl, same size (no model)
//   wil  <in.wil> <out.Zl> <model.onnx> <2|4>              1.45 library -> HD .Zl
//   data <model.onnx> <client Data folder> [names...]      the interface libraries (or the named ones) into <Data>/HD/,
//                                                          interface 4x, anything else named 2x; finished ones are skipped
// Add --cpu to run the model on the CPU; --out <folder> writes the data mode's HD files there instead of <Data>/HD.
using SkiaSharp;

bool cpu = args.Contains("--cpu");
string? outRoot = null;
int outAt = Array.IndexOf(args, "--out");
if (outAt >= 0 && outAt + 1 < args.Length) { outRoot = args[outAt + 1]; args = args.Where((_, i) => i != outAt && i != outAt + 1).ToArray(); }
args = args.Where(a => a != "--cpu").ToArray();

try
{
    switch (args.FirstOrDefault())
    {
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
            foreach (string file in Directory.GetFiles(data, "*.Zl").OrderBy(f => new FileInfo(f).Length))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (names != null && !names.Contains(name)) continue;
                if (names == null && !Hd.IsInterface(name)) continue; // decided 2026-12-27: only the interface gets HD art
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

    public static bool IsInterface(string name)
    {
        string n = name.ToLowerInvariant();
        return n.StartsWith("interface") || n.StartsWith("gameinter") || n.StartsWith("prog") || n.StartsWith("login")
            || n is "inventory" or "equip" or "cbicons" or "help" or "micon" or "storeitem" or "npcface" || n.StartsWith("equipeffect-ui");
    }

    public static void Library(Upscaler up, SortedDictionary<int, Art> art, int scale, string target, string name)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = new SortedDictionary<int, Art>();
        long pixels = 0;
        int done = 0;
        foreach (var (i, a) in art)
        {
            var big = new Art
            {
                Width = a.Width * scale, Height = a.Height * scale, OffSetX = a.OffSetX * scale, OffSetY = a.OffSetY * scale,
                ShadowType = a.ShadowType, Rgba = up.Upscale(a.Rgba, a.Width, a.Height, scale, out bool binary),
            };
            if (a.Shadow != null)
            {
                big.Shadow = new Layer { Width = a.Shadow.Width * scale, Height = a.Shadow.Height * scale, OffSetX = a.Shadow.OffSetX * scale, OffSetY = a.Shadow.OffSetY * scale, Rgba = up.Upscale(a.Shadow.Rgba, a.Shadow.Width, a.Shadow.Height, scale, out bool b) };
                binary &= b;
            }
            if (a.Overlay != null)
            {
                big.Overlay = new Layer { Width = a.Overlay.Width * scale, Height = a.Overlay.Height * scale, Rgba = up.Upscale(a.Overlay.Rgba, a.Overlay.Width, a.Overlay.Height, scale, out bool b) };
                binary &= b;
            }
            big.BinaryAlpha = binary;
            result[i] = big;
            pixels += (long)a.Width * a.Height;
            if (++done % 200 == 0) Console.WriteLine($"  {name}: {done}/{art.Count}");
        }
        var upscaleTime = sw.Elapsed;
        ZlWriter.Write(target, result);
        Console.WriteLine($"  times: model {Upscaler.ModelTime.Elapsed.TotalSeconds:F0} s, upscale total {upscaleTime.TotalSeconds:F0} s, compress+write {(sw.Elapsed - upscaleTime).TotalSeconds:F0} s");
        Console.WriteLine($"{name}: {art.Count} pictures, {pixels / 1000000.0:F1} Mpx, {scale}x on {up.Device}, {sw.Elapsed.TotalSeconds:F0} s -> {target} ({new FileInfo(target).Length / 1048576.0:F1} MB)");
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
