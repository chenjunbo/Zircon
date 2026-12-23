using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Library;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// The map's look for the web admin map view, as the old DevExpress MapViewer drew it: floor tiles, and optionally the
    /// objects standing on the map (houses, trees...), read from the client's art (<see cref="Config.WebAdminClientPath"/>).
    /// Works on any OS: the .Zl libraries are decoded here (DXT1 / DXT5 / BGRA), without DirectX.
    /// Reads the client's full <c>.map</c> file (the art layers are not in <c>.cmap</c> collision files).
    /// Library formats read: version 0, 1 and 2 libraries without atlas pages. ZL2 containers (the newest packer) are
    /// reported as not supported and drawn as nothing.
    /// </summary>
    public static class MapArt
    {
        public const int CellWidth = 48, CellHeight = 32;
        /// <summary>The picture stays at most this wide and this many pixels.</summary>
        public const int MaxWidth = 4096, MaxPixels = 16_000_000;

        private static readonly ConcurrentDictionary<string, ZlLibrary> Libraries = new(StringComparer.OrdinalIgnoreCase);
        private static readonly object CacheLock = new();
        private static (string Key, byte[] Png) _last;

        public static string ClientFolder => string.IsNullOrWhiteSpace(Config.WebAdminClientPath) ? null : PathUtil.Native(Config.WebAdminClientPath.Trim());

        /// <summary>The client's .map file of a map (client Map folder first, then the server's map folder), or null.</summary>
        public static string MapFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            string folder = ClientFolder;
            if (folder != null)
            {
                string path = Path.Combine(folder, "Map", fileName + ".map");
                if (File.Exists(path)) return path;
            }
            string server = Server.Models.MapGrid.PathFor(fileName);
            return File.Exists(server) ? server : null;
        }

        /// <summary>Why the art cannot be drawn for this map, or null when it can.</summary>
        public static string Unavailable(string fileName)
        {
            string folder = ClientFolder;
            if (folder == null) return "no_client_path";
            if (!Directory.Exists(Path.Combine(folder, "Data", "Map Data"))) return "no_map_art";
            return MapFile(fileName) == null ? "no_map_file" : null;
        }

        /// <summary>Pixels per cell width so that the whole map fits the size limits (1 to 48).</summary>
        public static int CellPixels(int width, int height, int wanted)
        {
            int px = Math.Clamp(wanted <= 0 ? 12 : wanted, 1, CellWidth);
            while (px > 1 && ((long)width * px > MaxWidth || (long)width * px * height * px * 2 / 3 > MaxPixels)) px--;
            return px;
        }

        /// <summary>The map drawn as a PNG, <paramref name="cellPx"/> pixels per cell width (cells keep their 3:2 shape).</summary>
        public static byte[] Render(string fileName, int cellPx, bool objects, out int width, out int height, out int cells)
        {
            string path = MapFile(fileName) ?? throw new FileNotFoundException(fileName);
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 28) throw new InvalidDataException("The map file is too short.");
            int w = BitConverter.ToInt16(data, 22), h = BitConverter.ToInt16(data, 24);
            if (w <= 0 || h <= 0 || 28 + (w / 2) * (h / 2) * 3 + w * h * 14 > data.Length) throw new InvalidDataException("The map file is not a client map.");
            cells = w * h;
            cellPx = CellPixels(w, h, cellPx);
            string key = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}|{cellPx}|{objects}|{Config.WebAdminClientPath}";
            lock (CacheLock)
                if (_last.Key == key) { width = w * cellPx; height = Math.Max(1, h * cellPx * 2 / 3); return _last.Png; }

            double scale = cellPx / (double)CellWidth;
            width = w * cellPx;
            height = Math.Max(1, (int)Math.Round(h * CellHeight * scale));
            var canvas = new Canvas(width, height, scale);

            int p = 28;
            for (int x = 0; x < w / 2; x++)
                for (int y = 0; y < h / 2; y++, p += 3)
                {
                    int file = data[p], image = BitConverter.ToUInt16(data, p + 1);
                    canvas.Draw(Library(file, back: true), image, x * 2 * CellWidth, y * 2 * CellHeight, bottom: false);
                }

            int cellStart = p;
            // Middle and front layers row by row, as the client draws them; cell-sized pieces are part of the floor.
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int c = cellStart + (x * h + y) * 14;
                    int middleAnim = data[c + 1], frontAnim = data[c + 2] == 255 ? 0 : data[c + 2] & 0x8F;
                    int frontFile = data[c + 3], middleFile = data[c + 4];
                    int middle = BitConverter.ToUInt16(data, c + 5), front = BitConverter.ToUInt16(data, c + 7);
                    DrawLayer(canvas, middleFile, middle, x, y, objects);
                    DrawLayer(canvas, frontFile, front, x, y, objects);
                }

            byte[] png = Png.Encode(canvas.Pixels, width, height);
            lock (CacheLock) _last = (key, png);
            return png;
        }

        private static void DrawLayer(Canvas canvas, int file, int image, int x, int y, bool objects)
        {
            ZlLibrary library = Library(file, back: false);
            if (library == null) return;
            var (w, h) = library.Size(image);
            if (w <= 0 || h <= 0) return;
            bool cellSized = (w == CellWidth && h == CellHeight) || (w == CellWidth * 2 && h == CellHeight * 2);
            if (!cellSized && !objects) return;
            int top = cellSized ? y * CellHeight : (y + 1) * CellHeight - h;
            canvas.Draw(library, image, x * CellWidth, top, bottom: true);
        }

        /// <summary>The library of a map file number (the client's KROrder); the middle and front layers never use Tilesc.</summary>
        private static ZlLibrary Library(int file, bool back)
        {
            if (!global::Library.Libraries.KROrder.TryGetValue(file, out LibraryFile lib)) return null;
            if (!back && lib == LibraryFile.Tilesc) return null;
            if (!global::Library.Libraries.LibraryList.TryGetValue(lib, out string relative)) return null;
            string folder = ClientFolder;
            if (folder == null) return null;
            string path = Path.Combine(folder, PathUtil.Native(relative));
            return Libraries.GetOrAdd(path, p => File.Exists(p) ? ZlLibrary.TryOpen(p) : null);
        }

        /// <summary>Formats of the libraries opened so far (for the status line).</summary>
        public static IEnumerable<string> Unsupported()
        {
            foreach (var pair in Libraries)
                if (pair.Value != null && !pair.Value.Supported) yield return Path.GetFileName(pair.Key);
        }

        /// <summary>Forget opened libraries (after the client path changes).</summary>
        public static void Reset()
        {
            Libraries.Clear();
            lock (CacheLock) _last = default;
        }

        private sealed class Canvas
        {
            public readonly byte[] Pixels; // RGBA
            private readonly int _w, _h;
            private readonly double _scale;

            public Canvas(int w, int h, double scale) { _w = w; _h = h; _scale = scale; Pixels = new byte[w * h * 4]; for (int i = 3; i < Pixels.Length; i += 4) Pixels[i] = 255; }

            /// <summary>Draws an image whose top left is at (px, py) in full-size map pixels, scaled down (nearest pixel).</summary>
            public void Draw(ZlLibrary library, int index, int px, int py, bool bottom)
            {
                if (library == null) return;
                var img = library.Get(index);
                if (img == null) return;
                int x0 = (int)Math.Floor(px * _scale), y0 = (int)Math.Floor(py * _scale);
                int x1 = (int)Math.Ceiling((px + img.Width) * _scale), y1 = (int)Math.Ceiling((py + img.Height) * _scale);
                for (int oy = Math.Max(0, y0); oy < Math.Min(_h, y1); oy++)
                {
                    int sy = (int)((oy + 0.5) / _scale) - py;
                    if (sy < 0 || sy >= img.Height) continue;
                    for (int ox = Math.Max(0, x0); ox < Math.Min(_w, x1); ox++)
                    {
                        int sx = (int)((ox + 0.5) / _scale) - px;
                        if (sx < 0 || sx >= img.Width) continue;
                        int s = (sy * img.Width + sx) * 4;
                        byte a = img.Rgba[s + 3];
                        if (a == 0) continue;
                        int d = (oy * _w + ox) * 4;
                        Pixels[d] = img.Rgba[s]; Pixels[d + 1] = img.Rgba[s + 1]; Pixels[d + 2] = img.Rgba[s + 2];
                    }
                }
            }
        }
    }

    /// <summary>A decoded picture: width, height and RGBA pixels.</summary>
    public sealed class ZlImage
    {
        public int Width, Height;
        public byte[] Rgba;
    }

    /// <summary>Reads images of a client .Zl library (versions 0–2 without atlas pages) on any OS.</summary>
    public sealed class ZlLibrary
    {
        private struct Entry { public int Position, Width, Height, Size; public byte Codec; }

        private readonly string _path;
        private Entry[] _entries = Array.Empty<Entry>();
        private readonly ConcurrentDictionary<int, ZlImage> _cache = new();
        public bool Supported { get; private set; } = true;
        public int Count => _entries.Length;
        public int Version { get; private set; }

        private ZlLibrary(string path) { _path = path; }

        public static ZlLibrary TryOpen(string path)
        {
            var lib = new ZlLibrary(path);
            try { lib.ReadIndex(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException or ArgumentException)
            {
                lib.Supported = false;
                SEnvir.Log($"[Web Admin] Map art: cannot read {path}: {ex.Message}");
            }
            return lib;
        }

        private void ReadIndex()
        {
            using var file = File.OpenRead(_path);
            using var reader = new BinaryReader(file);
            byte[] sig = reader.ReadBytes(3);
            if (sig.Length == 3 && sig[0] == 'Z' && sig[1] == 'L' && sig[2] == '2') { Supported = false; return; }
            file.Seek(0, SeekOrigin.Begin);
            int headerLength = reader.ReadInt32();
            if (headerLength <= 0 || headerLength > file.Length) throw new InvalidDataException("bad header length");
            using var meta = new BinaryReader(new MemoryStream(reader.ReadBytes(headerLength)));
            int value = meta.ReadInt32();
            int count = value & 0x1FFFFFF;
            Version = (value >> 25) & 0x7F;
            if (Version == 0) count = value;
            if (count < 0 || count > 10_000_000) throw new InvalidDataException("bad image count");
            var entries = new Entry[count];
            for (int i = 0; i < count; i++)
            {
                if (!meta.ReadBoolean()) continue;
                int position = meta.ReadInt32();
                short w = meta.ReadInt16(), h = meta.ReadInt16();
                meta.ReadBytes(2 + 2 + 1 + 2 + 2 + 2 + 2 + 2 + 2); // offsets, shadow and overlay sizes
                byte codec = (byte)(Version == 0 ? 0 : 1); // Dxt1 / Dxt5
                int stored = 0, atlas = -1;
                if (Version >= 2)
                {
                    atlas = meta.ReadInt32();
                    meta.ReadBytes(8 + 8); // source rectangle, visible bounds
                    codec = meta.ReadByte();
                    meta.ReadBytes(2 + 3); // shadow / overlay codecs, runtime preferences
                    stored = meta.ReadInt32();
                    meta.ReadBytes(4 * 8);
                }
                int size = stored > 0 ? stored : DataSize(w, h, codec);
                if (Version >= 2 && atlas >= 0 && position <= 0) continue; // the image lives in an atlas page
                entries[i] = new Entry { Position = position, Width = w, Height = h, Size = size, Codec = codec };
            }
            _entries = entries;
        }

        private static int Blocks(int w, int h) => ((w + 3) / 4) * ((h + 3) / 4);
        private static int DataSize(int w, int h, byte codec) => codec switch { 0 => Blocks(w, h) * 8, 2 => w * h * 4, _ => Blocks(w, h) * 16 };

        public (int Width, int Height) Size(int index) =>
            index >= 0 && index < _entries.Length ? (_entries[index].Width, _entries[index].Height) : (0, 0);

        public ZlImage Get(int index)
        {
            if (!Supported || index < 0 || index >= _entries.Length) return null;
            Entry e = _entries[index];
            if (e.Width <= 0 || e.Height <= 0 || e.Size <= 0 || e.Position <= 0) return null;
            if (_cache.TryGetValue(index, out ZlImage hit)) return hit;
            if (_cache.Count > 20000) _cache.Clear(); // keep memory bounded

            byte[] raw;
            try
            {
                using var file = File.OpenRead(_path);
                if (e.Position + (long)e.Size > file.Length) return null;
                file.Seek(e.Position, SeekOrigin.Begin);
                raw = new byte[e.Size];
                file.ReadExactly(raw);
            }
            catch (IOException) { return null; }

            ZlImage img = e.Codec switch
            {
                0 => Dxt.Decode(raw, e.Width, e.Height, dxt5: false),
                1 => Dxt.Decode(raw, e.Width, e.Height, dxt5: true),
                2 => FromBgra(raw, e.Width, e.Height),
                _ => null, // BC7 / PNG: not drawn
            };
            if (img != null) _cache[index] = img;
            return img;
        }

        private static ZlImage FromBgra(byte[] raw, int w, int h)
        {
            if (raw.Length < w * h * 4) return null;
            var rgba = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++) { rgba[i * 4] = raw[i * 4 + 2]; rgba[i * 4 + 1] = raw[i * 4 + 1]; rgba[i * 4 + 2] = raw[i * 4]; rgba[i * 4 + 3] = raw[i * 4 + 3]; }
            return new ZlImage { Width = w, Height = h, Rgba = rgba };
        }
    }

    /// <summary>DXT1 (BC1, with 1-bit alpha) and DXT5 (BC3) block decoding to RGBA.</summary>
    public static class Dxt
    {
        public static ZlImage Decode(byte[] data, int w, int h, bool dxt5)
        {
            int bw = (w + 3) / 4, bh = (h + 3) / 4, blockSize = dxt5 ? 16 : 8;
            if (data.Length < bw * bh * blockSize) return null;
            var rgba = new byte[w * h * 4];
            Span<byte> colors = stackalloc byte[16];
            Span<byte> alphas = stackalloc byte[8];
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bw; bx++)
                {
                    int o = (by * bw + bx) * blockSize;
                    ulong alphaBits = 0;
                    if (dxt5)
                    {
                        alphas[0] = data[o]; alphas[1] = data[o + 1];
                        if (alphas[0] > alphas[1]) for (int i = 1; i < 7; i++) alphas[i + 1] = (byte)(((7 - i) * alphas[0] + i * alphas[1]) / 7);
                        else { for (int i = 1; i < 5; i++) alphas[i + 1] = (byte)(((5 - i) * alphas[0] + i * alphas[1]) / 5); alphas[6] = 0; alphas[7] = 255; }
                        for (int i = 0; i < 6; i++) alphaBits |= (ulong)data[o + 2 + i] << (8 * i);
                        o += 8;
                    }
                    ushort c0 = (ushort)(data[o] | data[o + 1] << 8), c1 = (ushort)(data[o + 2] | data[o + 3] << 8);
                    Rgb(c0, colors, 0); Rgb(c1, colors, 4);
                    bool four = dxt5 || c0 > c1;
                    for (int k = 0; k < 3; k++)
                    {
                        if (four)
                        {
                            colors[8 + k] = (byte)((2 * colors[k] + colors[4 + k]) / 3);
                            colors[12 + k] = (byte)((colors[k] + 2 * colors[4 + k]) / 3);
                        }
                        else
                        {
                            colors[8 + k] = (byte)((colors[k] + colors[4 + k]) / 2);
                            colors[12 + k] = 0;
                        }
                    }
                    colors[3] = colors[7] = colors[11] = 255; colors[15] = (byte)(four ? 255 : 0);
                    uint bits = (uint)(data[o + 4] | data[o + 5] << 8 | data[o + 6] << 16 | data[o + 7] << 24);
                    for (int py = 0; py < 4; py++)
                        for (int px = 0; px < 4; px++)
                        {
                            int x = bx * 4 + px, y = by * 4 + py;
                            int n = py * 4 + px;
                            int ci = (int)((bits >> (2 * n)) & 3);
                            if (x >= w || y >= h) continue;
                            int d = (y * w + x) * 4;
                            rgba[d] = colors[ci * 4]; rgba[d + 1] = colors[ci * 4 + 1]; rgba[d + 2] = colors[ci * 4 + 2];
                            rgba[d + 3] = dxt5 ? alphas[(int)((alphaBits >> (3 * n)) & 7)] : colors[ci * 4 + 3];
                        }
                }
            return new ZlImage { Width = w, Height = h, Rgba = rgba };
        }

        private static void Rgb(ushort c, Span<byte> into, int at)
        {
            int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
            into[at] = (byte)(r << 3 | r >> 2); into[at + 1] = (byte)(g << 2 | g >> 4); into[at + 2] = (byte)(b << 3 | b >> 2);
        }
    }

    /// <summary>A minimal PNG writer (8-bit RGBA, no interlace).</summary>
    public static class Png
    {
        private static readonly uint[] CrcTable = BuildCrc();

        private static uint[] BuildCrc()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }

        public static byte[] Encode(byte[] rgba, int width, int height)
        {
            using var output = new MemoryStream();
            output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var ihdr = new byte[13];
            WriteBE(ihdr, 0, (uint)width); WriteBE(ihdr, 4, (uint)height);
            ihdr[8] = 8; ihdr[9] = 6; // 8-bit RGBA
            Chunk(output, "IHDR", ihdr);
            using (var raw = new MemoryStream())
            {
                using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
                {
                    int stride = width * 4;
                    for (int y = 0; y < height; y++)
                    {
                        z.WriteByte(0);
                        z.Write(rgba, y * stride, stride);
                    }
                }
                Chunk(output, "IDAT", raw.ToArray());
            }
            Chunk(output, "IEND", Array.Empty<byte>());
            return output.ToArray();
        }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; WriteBE(len, 0, (uint)data.Length); s.Write(len);
            byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(t); s.Write(data);
            uint crc = 0xFFFFFFFFu;
            foreach (byte b in t) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            var c = new byte[4]; WriteBE(c, 0, crc ^ 0xFFFFFFFFu); s.Write(c);
        }

        private static void WriteBE(byte[] b, int at, uint v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }
    }
}
