using System;

namespace Client.Scenes.Views
{
    /// <summary>
    /// The cells of the map the player is on. The map file has 14 bytes for a cell, but every cell of the map had an object
    /// of about 100 (200 MB for the biggest map, 60 for an 800 x 800 one), and only those around the player are looked at.
    /// The file's bytes are kept, and a cell's object is made when it is first asked for; from then on it is the same one.
    /// </summary>
    public sealed class MapCells
    {
        private const int HeaderSize = 28, BackSize = 3, CellSize = 14, PageBits = 4, PageMask = (1 << PageBits) - 1;

        private readonly byte[] _file;
        private readonly Cell[,][] _pages; // 16 x 16 cells each

        public int Width { get; }
        public int Height { get; }

        public MapCells(byte[] file)
        {
            _file = file;
            Width = BitConverter.ToInt16(file, 22);
            Height = BitConverter.ToInt16(file, 24);
            _pages = new Cell[(Width + PageMask) >> PageBits, (Height + PageMask) >> PageBits][];
        }

        public Cell this[int x, int y]
        {
            get
            {
                if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) throw new IndexOutOfRangeException();
                Cell[] page = _pages[x >> PageBits, y >> PageBits] ??= new Cell[1 << (2 * PageBits)];
                return page[(x & PageMask) << PageBits | y & PageMask] ??= Read(x, y);
            }
        }

        /// <summary>Whether the ground cannot be walked on; makes no object (a search for a way asks for thousands).</summary>
        public bool Blocked(int x, int y)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) throw new IndexOutOfRangeException();
            if (_pages[x >> PageBits, y >> PageBits]?[(x & PageMask) << PageBits | y & PageMask] is Cell cell) return cell.Flag;
            int at = Offset(x, y);
            return at + CellSize <= _file.Length && Blocked(_file[at]);
        }

        private static bool Blocked(byte flag) => (flag & 0x01) != 1 || (flag & 0x02) != 2;

        private int Offset(int x, int y) => HeaderSize + Width / 2 * (Height / 2) * BackSize + (x * Height + y) * CellSize;

        private Cell Read(int x, int y)
        {
            Cell cell = new();

            // The ground is listed first, one picture for 2 x 2 cells.
            int back = HeaderSize + (x / 2 * (Height / 2) + y / 2) * BackSize;
            if (x % 2 == 0 && y % 2 == 0 && x / 2 < Width / 2 && y / 2 < Height / 2 && back + BackSize <= _file.Length)
            {
                cell.BackFile = _file[back];
                cell.BackImage = BitConverter.ToUInt16(_file, back + 1);
            }

            int at = Offset(x, y);
            if (at + CellSize > _file.Length) return cell; // a file cut short

            cell.Flag = Blocked(_file[at]);
            cell.MiddleAnimationFrame = _file[at + 1];
            cell.FrontAnimationFrame = _file[at + 2] == 255 ? 0 : _file[at + 2] & 0x8F; //Probably a Blend Flag
            cell.FrontFile = _file[at + 3];
            cell.MiddleFile = _file[at + 4];
            cell.MiddleImage = BitConverter.ToUInt16(_file, at + 5) + 1;
            cell.FrontImage = BitConverter.ToUInt16(_file, at + 7) + 1;
            cell.Light = (_file[at + 12] & 0x0F) * 2;
            return cell;
        }
    }
}
