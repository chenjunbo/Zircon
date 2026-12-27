using System.Buffers.Binary;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;

/// <summary>One picture of a library: RGBA pixels and where it sits (OffSetX/Y), with its shadow and overlay when it has them.</summary>
sealed class Art
{
    public int Width, Height, OffSetX, OffSetY;
    public byte ShadowType;
    public byte[] Rgba = Array.Empty<byte>();
    public Layer? Shadow, Overlay;
    /// <summary>Every layer is only fully opaque or fully transparent: BC1 keeps it exactly at half the size of BC3.</summary>
    public bool BinaryAlpha;
}

sealed class Layer
{
    public int Width, Height, OffSetX, OffSetY;
    public byte[] Rgba = Array.Empty<byte>();
}

/// <summary>
/// Writes a .Zl in the format the client has always read: version 0 (every picture BC1) when no picture has soft edges,
/// otherwise version 1 (every picture BC3, DXT5), so soft edges keep their alpha.
/// </summary>
static class ZlWriter
{
    const int HeaderSize = 25;

    public static void Write(string path, SortedDictionary<int, Art> art)
    {
        bool bc1 = art.Count > 0 && art.Values.All(a => a.BinaryAlpha);
        var encoded = new System.Collections.Concurrent.ConcurrentDictionary<int, byte[]>();
        Parallel.ForEach(art, pair => encoded[pair.Key] = EncodePicture(pair.Value, bc1));
        Write(path, art, new SortedDictionary<int, byte[]>(encoded), bc1);
    }

    private static readonly ThreadLocal<BcEncoder> Bc1Encoders = new(() => NewEncoder(CompressionFormat.Bc1WithAlpha));
    private static readonly ThreadLocal<BcEncoder> Bc3Encoders = new(() => NewEncoder(CompressionFormat.Bc3));
    private static BcEncoder NewEncoder(CompressionFormat format)
    {
        var e = new BcEncoder();
        e.OutputOptions.GenerateMipMaps = false;
        e.OutputOptions.Quality = CompressionQuality.Balanced;
        e.OutputOptions.Format = format;
        return e;
    }

    private static byte[] Encode(byte[] rgba, int w, int h, bool bc1)
    {
        // BC blocks are 4x4: pad to whole blocks, as the client sizes the texture that way.
        int pw = w + (4 - w % 4) % 4, ph = h + (4 - h % 4) % 4;
        if (pw != w || ph != h)
        {
            var padded = new byte[pw * ph * 4];
            for (int y = 0; y < h; y++) Buffer.BlockCopy(rgba, y * w * 4, padded, y * pw * 4, w * 4);
            rgba = padded;
        }
        return (bc1 ? Bc1Encoders : Bc3Encoders).Value!.EncodeToRawBytes(rgba, pw, ph, PixelFormat.Rgba32)[0];
    }

    /// <summary>A picture's stored bytes: image, then shadow, then overlay.</summary>
    public static byte[] EncodePicture(Art a, bool bc1)
    {
        using var ms = new MemoryStream();
        ms.Write(Encode(a.Rgba, a.Width, a.Height, bc1));
        if (a.Shadow != null) ms.Write(Encode(a.Shadow.Rgba, a.Shadow.Width, a.Shadow.Height, bc1));
        if (a.Overlay != null) ms.Write(Encode(a.Overlay.Rgba, a.Overlay.Width, a.Overlay.Height, bc1));
        return ms.ToArray();
    }

    /// <summary>Writes a library from pictures already encoded (their Rgba is not needed: only sizes and offsets).</summary>
    public static void Write(string path, SortedDictionary<int, Art> art, SortedDictionary<int, byte[]> data, bool bc1)
    {
        int count = art.Count == 0 ? 0 : art.Keys.Max() + 1;
        int headerSize = 4 + count + art.Count * HeaderSize;
        int position = headerSize + 4;
        string tmp = path + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using (var writer = new BinaryWriter(File.Create(tmp)))
        {
            writer.Write(headerSize);
            writer.Write(bc1 ? count : count | (1 << 25)); // version 0: BC1 pictures; version 1: DXT5 pictures
            for (int i = 0; i < count; i++)
            {
                bool has = art.TryGetValue(i, out Art? a);
                writer.Write(has);
                if (!has) continue;
                writer.Write(position);
                writer.Write((short)a!.Width); writer.Write((short)a.Height);
                writer.Write((short)a.OffSetX); writer.Write((short)a.OffSetY);
                writer.Write(a.ShadowType);
                writer.Write((short)(a.Shadow?.Width ?? 0)); writer.Write((short)(a.Shadow?.Height ?? 0));
                writer.Write((short)(a.Shadow?.OffSetX ?? 0)); writer.Write((short)(a.Shadow?.OffSetY ?? 0));
                writer.Write((short)(a.Overlay?.Width ?? 0)); writer.Write((short)(a.Overlay?.Height ?? 0));
                position += data[i].Length;
            }
            foreach (var bytes in data.Values) writer.Write(bytes);
        }
        File.Move(tmp, path, true);
    }
}

/// <summary>Reads a .Zl through the client's own library code (any version the client reads).</summary>
static class ZlReader
{
    public static SortedDictionary<int, Art> Read(string path)
    {
        var result = new SortedDictionary<int, Art>();
        var lib = new Shared.Rendering.MirLibrary(path);
        lib.ReadLibrary();
        if (lib.Images == null) return result;
        for (int i = 0; i < lib.Images.Length; i++)
        {
            var img = lib.Images[i];
            if (img == null || img.Width <= 0 || img.Height <= 0) continue;
            byte[]? rgba = lib.ReadPixels(i, Shared.Envir.ImageType.Image, out var size);
            if (rgba == null) continue;
            var art = new Art { Width = size.Width, Height = size.Height, OffSetX = img.OffSetX, OffSetY = img.OffSetY, ShadowType = img.ShadowType, Rgba = rgba };
            if (img.ShadowWidth > 0 && img.ShadowHeight > 0 && lib.ReadPixels(i, Shared.Envir.ImageType.Shadow, out var ss) is byte[] sh)
                art.Shadow = new Layer { Width = ss.Width, Height = ss.Height, OffSetX = img.ShadowOffSetX, OffSetY = img.ShadowOffSetY, Rgba = sh };
            if (img.OverlayWidth > 0 && img.OverlayHeight > 0 && lib.ReadPixels(i, Shared.Envir.ImageType.Overlay, out var os) is byte[] ov)
                art.Overlay = new Layer { Width = os.Width, Height = os.Height, Rgba = ov };
            result[i] = art;
        }
        lib.Dispose();
        return result;
    }
}

/// <summary>
/// Reads the old WEMADE Mir3 libraries (.wil + .wix, "ILIB v1.0"), as the 1.45 client has them.
/// .wix: 28-byte header (image count at 0x14), then one int offset per image (0 = none).
/// .wil picture: width, height, x, y (int16), shadow type (byte), shadow x, y (int16), data length in 16-bit words (int32),
/// 4 more bytes, then rows of run-length RGB565: each row starts with its length in words, then
/// C0 n = n transparent pixels, C1 n = n opaque pixels follow, C2/C3 n = n half-transparent pixels follow.
/// </summary>
static class WilReader
{
    public static SortedDictionary<int, Art> Read(string basePath)
    {
        byte[] wix = File.ReadAllBytes(basePath + ".wix"), wil = File.ReadAllBytes(basePath + ".wil");
        var result = new SortedDictionary<int, Art>();
        int count = (wix.Length - 0x1C) / 4;
        for (int i = 0; i < count; i++)
        {
            int o = BinaryPrimitives.ReadInt32LittleEndian(wix.AsSpan(0x1C + i * 4));
            if (o <= 0 || o + 21 > wil.Length) continue;
            var art = Decode(wil, o);
            if (art != null) result[i] = art;
        }
        return result;
    }

    static Art? Decode(byte[] w, int o)
    {
        short W = BinaryPrimitives.ReadInt16LittleEndian(w.AsSpan(o)), H = BinaryPrimitives.ReadInt16LittleEndian(w.AsSpan(o + 2));
        short X = BinaryPrimitives.ReadInt16LittleEndian(w.AsSpan(o + 4)), Y = BinaryPrimitives.ReadInt16LittleEndian(w.AsSpan(o + 6));
        byte shadow = w[o + 8];
        int words = BinaryPrimitives.ReadInt32LittleEndian(w.AsSpan(o + 13));
        if (W <= 0 || H <= 0) return null;
        int p = o + 21, end = Math.Min(w.Length, p + words * 2);
        var rgba = new byte[W * H * 4];
        for (int y = 0; y < H && p + 2 <= end; y++)
        {
            int rowEnd = p + 2 + BinaryPrimitives.ReadUInt16LittleEndian(w.AsSpan(p)) * 2; p += 2;
            int x = 0;
            while (p + 4 <= rowEnd && p + 4 <= end)
            {
                int type = BinaryPrimitives.ReadUInt16LittleEndian(w.AsSpan(p)), n = BinaryPrimitives.ReadUInt16LittleEndian(w.AsSpan(p + 2)); p += 4;
                if (type == 0xC0) { x += n; continue; }
                byte alpha = type == 0xC1 ? (byte)255 : (byte)128;
                for (int k = 0; k < n && p + 2 <= end; k++, x++, p += 2)
                {
                    if (x >= W) continue;
                    int v = BinaryPrimitives.ReadUInt16LittleEndian(w.AsSpan(p)), d = (y * W + x) * 4;
                    rgba[d] = (byte)(((v >> 11) & 31) * 255 / 31); rgba[d + 1] = (byte)(((v >> 5) & 63) * 255 / 63); rgba[d + 2] = (byte)((v & 31) * 255 / 31); rgba[d + 3] = alpha;
                }
            }
            p = rowEnd;
        }
        return new Art { Width = W, Height = H, OffSetX = X, OffSetY = Y, ShadowType = shadow, Rgba = rgba };
    }
}
