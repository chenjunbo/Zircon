using System;
using System.Collections;
using System.IO;
using Server.Envir;

namespace Server.Models
{
    /// <summary>
    /// The part of a map file the server uses: its size and which cells can be walked on. Read by the game when it loads a
    /// map and by the web admin map view. Walkable bit index is y * Width + x.
    /// </summary>
    public sealed class MapGrid
    {
        public int Width { get; private init; }
        public int Height { get; private init; }
        public BitArray Walkable { get; private init; }

        public bool IsWalkable(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && Walkable[y * Width + x];

        public static string PathFor(string fileName) => Path.Combine(Library.PathUtil.Native(Config.MapPath), fileName + ".map");

        /// <summary>Null when the file does not exist.</summary>
        public static MapGrid Load(string fileName)
        {
            string path = PathFor(fileName);
            return File.Exists(path) ? Parse(File.ReadAllBytes(path)) : null;
        }

        public static MapGrid Parse(byte[] fileBytes)
        {
            if (fileBytes.Length < 28) throw new InvalidDataException("Map file is too short.");

            int width = fileBytes[23] << 8 | fileBytes[22];
            int height = fileBytes[25] << 8 | fileBytes[24];
            int offSet = 28 + width * height / 4 * 3;
            if (fileBytes.Length < offSet + (long)width * height * 14 - 13) throw new InvalidDataException("Map file is truncated.");

            var walkable = new BitArray(width * height);
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                {
                    byte flag = fileBytes[offSet + (x * height + y) * 14];
                    if ((flag & 0x02) == 2 && (flag & 0x01) == 1) walkable[y * width + x] = true;
                }

            return new MapGrid { Width = width, Height = height, Walkable = walkable };
        }
    }
}
