// Tools/UpscaleArt: makes high-definition copies of game art with a Real-ESRGAN compact model (4x).
// The original art is never changed; the HD copies are separate files the client uses when HD art is switched on.
//
//   dotnet run --project Tools/UpscaleArt -- png <model.onnx> <scale 2|4> <in.png> <out.png> [--cpu]
using SkiaSharp;

if (args.Length >= 5 && args[0] == "png")
{
    using var up = new Upscaler(args[1], args.Contains("--cpu"));
    int scale = int.Parse(args[2]);
    using var bmp = SKBitmap.Decode(args[3]);
    var (rgba, w, h) = Png.ToRgba(bmp);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    byte[] big = up.Upscale(rgba, w, h, scale);
    Png.Save(args[4], big, w * scale, h * scale);
    Console.WriteLine($"{args[3]}: {w}x{h} -> {w * scale}x{h * scale} on {up.Device} in {sw.ElapsedMilliseconds} ms");
    return 0;
}

Console.Error.WriteLine("usage: UpscaleArt png <model.onnx> <2|4> <in.png> <out.png> [--cpu]");
return 2;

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
