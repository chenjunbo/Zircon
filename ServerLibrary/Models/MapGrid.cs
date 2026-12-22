using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Server.Envir;

namespace Server.Models
{
    /// <summary>
    /// The part of a map the server uses: its size and which cells can be walked on (walkable bit index is y * Width + x).
    /// Read by the game when it loads a map and by the web admin map view.
    /// <para>Two sources, in the map folder (<see cref="Config.MapPath"/>):</para>
    /// <list type="bullet">
    /// <item><c>name.map</c>: the client's full map file (14 bytes a cell, mostly art the server never reads).</item>
    /// <item><c>name.cmap</c>: the collision layer only (1 bit a cell, about 1/112 of the size), made by
    /// <see cref="ExtractFolder"/> (<c>ServerCore --extract-maps</c>). With these the server needs no client art at all.</item>
    /// </list>
    /// When both exist the collision file is used unless the .map is newer (then the .map is read and a warning logged).
    /// </summary>
    public sealed class MapGrid
    {
        public const string MapExtension = ".map", CollisionExtension = ".cmap";
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("ZCOL");
        public const byte FormatVersion = 1;
        private const int HeaderSize = 4 + 1 + 2 + 2 + 32;

        public int Width { get; private init; }
        public int Height { get; private init; }
        public BitArray Walkable { get; private init; }
        /// <summary>SHA-256 of the .map file this grid came from (stored in collision files).</summary>
        public byte[] SourceHash { get; private init; }

        public bool IsWalkable(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && Walkable[y * Width + x];

        private static string Folder => Library.PathUtil.Native(Config.MapPath);
        public static string PathFor(string fileName) => Path.Combine(Folder, fileName + MapExtension);
        public static string CollisionPathFor(string fileName) => Path.Combine(Folder, fileName + CollisionExtension);

        /// <summary>The file <see cref="Load"/> reads for this map, or null when there is none.</summary>
        public static string SourcePath(string fileName)
        {
            string map = PathFor(fileName), col = CollisionPathFor(fileName);
            bool hasMap = File.Exists(map), hasCol = File.Exists(col);
            if (hasCol && (!hasMap || File.GetLastWriteTimeUtc(col) >= File.GetLastWriteTimeUtc(map))) return col;
            if (hasMap)
            {
                if (hasCol) SEnvir.Log($"Map: {map} is newer than {col}; reading the .map. Run --extract-maps again.");
                return map;
            }
            return null;
        }

        /// <summary>Null when the map has no file.</summary>
        public static MapGrid Load(string fileName)
        {
            string path = SourcePath(fileName);
            if (path == null) return null;
            byte[] bytes = File.ReadAllBytes(path);
            return path.EndsWith(CollisionExtension, StringComparison.OrdinalIgnoreCase) ? ReadCollision(bytes) : Parse(bytes);
        }

        /// <summary>Reads a client .map file (only the walk flags; the art layers are skipped).</summary>
        public static MapGrid Parse(byte[] fileBytes)
        {
            if (fileBytes.Length < 28) throw new InvalidDataException("Map file is too short.");

            int width = fileBytes[23] << 8 | fileBytes[22];
            int height = fileBytes[25] << 8 | fileBytes[24];
            int offSet = 28 + width * height / 4 * 3;
            if (width * height > 0 && fileBytes.Length < offSet + (long)width * height * 14 - 13) throw new InvalidDataException("Map file is truncated.");

            var walkable = new BitArray(width * height);
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                {
                    byte flag = fileBytes[offSet + (x * height + y) * 14];
                    if ((flag & 0x02) == 2 && (flag & 0x01) == 1) walkable[y * width + x] = true;
                }

            return new MapGrid { Width = width, Height = height, Walkable = walkable, SourceHash = SHA256.HashData(fileBytes) };
        }

        public byte[] ToCollision()
        {
            var bits = new byte[(Width * Height + 7) / 8];
            Walkable.CopyTo(bits, 0);
            var file = new byte[HeaderSize + bits.Length];
            Magic.CopyTo(file, 0);
            file[4] = FormatVersion;
            BitConverter.TryWriteBytes(file.AsSpan(5, 2), (ushort)Width);
            BitConverter.TryWriteBytes(file.AsSpan(7, 2), (ushort)Height);
            (SourceHash ?? new byte[32]).CopyTo(file, 9);
            bits.CopyTo(file, HeaderSize);
            return file;
        }

        public static MapGrid ReadCollision(byte[] file)
        {
            if (file.Length < HeaderSize || !file.AsSpan(0, 4).SequenceEqual(Magic)) throw new InvalidDataException("Not a collision map file.");
            if (file[4] != FormatVersion) throw new InvalidDataException($"Collision map format {file[4]} is not supported (expected {FormatVersion}).");
            int width = BitConverter.ToUInt16(file, 5), height = BitConverter.ToUInt16(file, 7);
            int length = (width * height + 7) / 8;
            if (file.Length != HeaderSize + length) throw new InvalidDataException("Collision map file has the wrong length.");
            var walkable = new BitArray(file.AsSpan(HeaderSize, length).ToArray()) { Length = width * height };
            return new MapGrid { Width = width, Height = height, Walkable = walkable, SourceHash = file.AsSpan(9, 32).ToArray() };
        }

        public bool SameCells(MapGrid other)
        {
            if (other == null || other.Width != Width || other.Height != Height) return false;
            for (int i = 0; i < Walkable.Length; i++) if (Walkable[i] != other.Walkable[i]) return false;
            return true;
        }

        public sealed record ExtractResult(int Maps, long SourceBytes, long CollisionBytes, List<string> Failed);

        /// <summary>
        /// Writes name.cmap into <paramref name="target"/> for every name.map in <paramref name="source"/>, reads each back and
        /// checks it holds exactly the same cells. Existing collision files are replaced.
        /// </summary>
        public static ExtractResult ExtractFolder(string source, string target, Action<string> log = null)
        {
            Directory.CreateDirectory(target);
            int maps = 0; long sourceBytes = 0, collisionBytes = 0; var failed = new List<string>();
            foreach (string path in Directory.EnumerateFiles(source, "*" + MapExtension).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                try
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    MapGrid grid = Parse(bytes);
                    byte[] col = grid.ToCollision();
                    if (!ReadCollision(col).SameCells(grid)) throw new InvalidDataException("Read-back check failed.");
                    string output = Path.Combine(target, name + CollisionExtension);
                    string temp = output + ".tmp";
                    File.WriteAllBytes(temp, col);
                    File.Move(temp, output, true);
                    maps++; sourceBytes += bytes.Length; collisionBytes += col.Length;
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is IndexOutOfRangeException)
                {
                    failed.Add($"{name}: {ex.Message}");
                    log?.Invoke($"  {name}{MapExtension}: {ex.Message}");
                }
            }
            return new ExtractResult(maps, sourceBytes, collisionBytes, failed);
        }
    }
}
