using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;
using Shared.Envir;

namespace Shared.Rendering
{
    /// <summary>
    /// The pictures of one library. A library's header lists up to 135,000 pictures and a game draws a few of them, but each
    /// had an object of over 300 bytes from the moment the library was opened (586 MB with every library open). The header
    /// is kept as it is in the file, and a picture's object is made when it is first asked for; from then on it is the same one.
    /// </summary>
    public sealed class MirImageTable : IEnumerable<MirImage>
    {
        private const int PageSize = 64;

        private readonly byte[] _header;
        private readonly int _version, _recordSize;
        private readonly string _owner;
        private readonly int[] _starts;   // per page: where its first slot stands in the header
        private readonly ulong[] _filled; // per page: which slots hold a picture
        private readonly MirImage[][] _pages;
        private readonly object _lock = new();
        private Dictionary<int, int> _layers; // slot -> where its shadow / overlay atlas places stand in the header
        private bool _hd;

        public int Length { get; }

        /// <summary>Reads past the slots, leaving <paramref name="reader"/> (over <paramref name="header"/>) behind the last one.</summary>
        public MirImageTable(byte[] header, BinaryReader reader, int count, int version, string owner)
        {
            _header = header;
            _version = version;
            _owner = owner;
            Length = count;
            int pages = (count + PageSize - 1) / PageSize;
            _starts = new int[pages];
            _filled = new ulong[pages];
            _pages = new MirImage[pages][];

            int position = (int)reader.BaseStream.Position;
            for (int i = 0; i < count; i++)
            {
                if (i % PageSize == 0) _starts[i / PageSize] = position;
                if (position >= header.Length) throw new EndOfStreamException();
                if (header[position++] == 0) continue;
                _filled[i / PageSize] |= 1UL << (i % PageSize);
                if (_recordSize == 0)
                {
                    // Every picture of a library takes the same number of bytes: the first one tells how many.
                    reader.BaseStream.Position = position;
                    ZlImageMetadata.Read(reader, version);
                    _recordSize = (int)reader.BaseStream.Position - position;
                }
                position += _recordSize;
            }
            if (position > header.Length) throw new EndOfStreamException();
            reader.BaseStream.Position = position;
        }

        /// <summary>Whether there is a picture at this place; makes no object.</summary>
        public bool Has(int index) => (uint)index < (uint)Length && (_filled[index / PageSize] & 1UL << (index % PageSize)) != 0;

        public MirImage this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Length) throw new IndexOutOfRangeException();
                MirImage image = Volatile.Read(ref _pages[index / PageSize])?[index % PageSize];
                return image ?? (Has(index) ? Make(index) : null);
            }
        }

        private MirImage Make(int index)
        {
            lock (_lock)
            {
                int page = index / PageSize, slot = index % PageSize;
                MirImage[] images = _pages[page];
                if (images?[slot] is MirImage made) return made;

                int before = BitOperations.PopCount(_filled[page] & ((1UL << slot) - 1));
                using BinaryReader reader = new(new MemoryStream(_header, false));
                reader.BaseStream.Position = _starts[page] + slot + 1 + before * _recordSize;
                MirImage image = new(reader, _version) { OwnerName = _owner, Index = index };
                if (_layers != null && _layers.TryGetValue(index, out int layers))
                {
                    reader.BaseStream.Position = layers;
                    image.ShadowAtlasPage = reader.ReadInt32();
                    image.ShadowSourceRectangle = MirLibrary.ReadRectangle(reader);
                    image.OverlayAtlasPage = reader.ReadInt32();
                    image.OverlaySourceRectangle = MirLibrary.ReadRectangle(reader);
                }
                if (_hd) MarkHd(image);

                if (images == null) Volatile.Write(ref _pages[page], images = new MirImage[PageSize]);
                Volatile.Write(ref images[slot], image);
                return image;
            }
        }

        /// <summary>Where a picture's shadow and overlay places in the atlas pages are listed (while the library is read).</summary>
        internal void SetLayers(int index, int position)
        {
            if (Has(index)) (_layers ??= new Dictionary<int, int>())[index] = position;
        }

        /// <summary>Every picture of an HD copy is counted as one and keeps no pixel copy, however it gets uploaded.</summary>
        public void MarkHd()
        {
            lock (_lock)
            {
                _hd = true;
                foreach (MirImage image in Made()) MarkHd(image);
            }
        }

        private static void MarkHd(MirImage image)
        {
            image.IsHd = true;
            image.KeepData = false;
        }

        /// <summary>The pictures asked for so far: only these can hold a texture.</summary>
        public List<MirImage> Made()
        {
            lock (_lock)
            {
                List<MirImage> made = new();
                foreach (MirImage[] page in _pages)
                    if (page != null)
                        foreach (MirImage image in page)
                            if (image != null) made.Add(image);
                return made;
            }
        }

        /// <summary>Every place, null where there is no picture; makes all the objects (tools and tests).</summary>
        public IEnumerator<MirImage> GetEnumerator()
        {
            for (int i = 0; i < Length; i++) yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
