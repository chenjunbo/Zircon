using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MirDB
{
    /// <summary>
    /// P1-23: a System.db file as raw parts, for client data updates. Layout (after decryption, see Library.Encryption):
    /// the header (table count, then per table its type name and field list), then per table an Int32 length and its
    /// data. Parsing needs no game types, and joining the parts gives back the same bytes, so a client can swap the
    /// tables that changed (a delta) and check the result against the server's content hash.
    /// </summary>
    public sealed class SystemDbFile
    {
        public byte[] Header;
        public List<string> Tables = new();   // short type names, in file order
        public List<byte[]> Blocks = new();

        public const string DeltaMagic = "ZCDD";
        public const int DeltaVersion = 1;

        public static byte[] ReadPlain(string path)
        {
            using BinaryReader reader = Library.Encryption.GetReader(File.OpenRead(path));
            using var ms = new MemoryStream();
            reader.BaseStream.CopyTo(ms);
            return ms.ToArray();
        }

        /// <summary>Writes plain contents as System.db (encrypted when a database key is set), via a temp file.</summary>
        public static void WritePlain(string path, byte[] plain)
        {
            string temp = path + ".tmp";
            using (BinaryWriter writer = Library.Encryption.GetWriter(File.Create(temp)))
                writer.Write(plain);
            File.Move(temp, path, true);
        }

        public static SystemDbFile Parse(byte[] plain)
        {
            var file = new SystemDbFile();
            using var ms = new MemoryStream(plain);
            using var reader = new BinaryReader(ms, Encoding.UTF8);
            int count = reader.ReadInt32();
            if (count < 0 || count > 10000) throw new InvalidDataException("Not a System.db (table count).");
            for (int i = 0; i < count; i++)
            {
                string type = reader.ReadString();
                file.Tables.Add(type[(type.LastIndexOf('.') + 1)..]);
                int fields = reader.ReadInt32();
                for (int f = 0; f < fields; f++) { reader.ReadString(); reader.ReadString(); }
            }
            file.Header = plain[..(int)ms.Position];
            for (int i = 0; i < count; i++)
            {
                int length = reader.ReadInt32();
                if (length < 0 || ms.Position + length > plain.Length) throw new InvalidDataException("Not a System.db (table length).");
                file.Blocks.Add(reader.ReadBytes(length));
            }
            if (ms.Position != plain.Length) throw new InvalidDataException("Not a System.db (trailing bytes).");
            return file;
        }

        public byte[] ToBytes()
        {
            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms);
            writer.Write(Header);
            foreach (byte[] block in Blocks) { writer.Write(block.Length); writer.Write(block); }
            writer.Flush();
            return ms.ToArray();
        }

        /// <summary>The data version stored in the file (its SystemDatabaseInfo row), or null when it has none.</summary>
        public string DataVersion()
        {
            int table = Tables.IndexOf(nameof(Library.SystemModels.SystemDatabaseInfo));
            if (table < 0) return null;

            var fields = new List<(string Name, string Type)>();
            using (var header = new BinaryReader(new MemoryStream(Header), Encoding.UTF8))
            {
                header.ReadInt32();
                for (int i = 0; i <= table; i++)
                {
                    header.ReadString();
                    int count = header.ReadInt32();
                    fields.Clear();
                    for (int f = 0; f < count; f++) fields.Add((header.ReadString(), header.ReadString()));
                }
            }

            using var rows = new BinaryReader(new MemoryStream(Blocks[table]), Encoding.UTF8);
            rows.ReadInt32(); // last index
            for (int n = rows.ReadInt32(); n > 0; n--)
            {
                using var row = new BinaryReader(new MemoryStream(rows.ReadBytes(rows.ReadInt32())), Encoding.UTF8);
                string name = null, version = null;
                foreach (var (field, type) in fields)
                {
                    if (type == typeof(int).FullName) { row.ReadInt32(); continue; }
                    if (type != typeof(string).FullName) throw new InvalidDataException($"SystemDatabaseInfo has an unexpected field type {type}.");
                    string value = row.ReadString();
                    if (field == nameof(Library.SystemModels.SystemDatabaseInfo.Name)) name = value;
                    else if (field == nameof(Library.SystemModels.SystemDatabaseInfo.Version)) version = value;
                }
                if (name == Session.SystemDatabaseInfoName) return version;
            }
            return null;
        }

        public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        public string HeaderHash => Hash(Header);
        public Dictionary<string, string> TableHashes() => Tables.Select((t, i) => (t, i)).ToDictionary(x => x.t, x => Hash(Blocks[x.i]));

        /// <summary>"Header=hash" then "Table=hash" lines: what a client sends to ask for the tables it lacks.</summary>
        public string Fingerprint() => $"Header={HeaderHash}\n" + string.Join("\n", TableHashes().Select(p => $"{p.Key}={p.Value}"));

        public static Dictionary<string, string> ParseFingerprint(string text) => (text ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('=', 2)).Where(p => p.Length == 2).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]);

        /// <summary>
        /// The tables of this file that differ from <paramref name="fingerprint"/>, or null when the header (table list or
        /// fields) differs and only the whole file will do.
        /// </summary>
        public byte[] DeltaFrom(Dictionary<string, string> fingerprint, out int changed)
        {
            changed = 0;
            if (!fingerprint.TryGetValue("Header", out string header) || header != HeaderHash) return null;
            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms, Encoding.UTF8);
            writer.Write(Encoding.ASCII.GetBytes(DeltaMagic));
            writer.Write(DeltaVersion);
            writer.Write(HeaderHash);
            writer.Write(Hash(ToBytes()));
            var parts = Tables.Select((t, i) => (t, i)).Where(x => !fingerprint.TryGetValue(x.t, out string h) || h != Hash(Blocks[x.i])).ToList();
            writer.Write(parts.Count);
            foreach (var (t, i) in parts) { writer.Write(t); writer.Write(Blocks[i].Length); writer.Write(Blocks[i]); }
            writer.Flush();
            changed = parts.Count;
            return ms.ToArray();
        }

        /// <summary>Applies a delta to these contents and returns the new contents, checked against the delta's content hash.</summary>
        public byte[] Apply(byte[] delta)
        {
            using var ms = new MemoryStream(delta);
            using var reader = new BinaryReader(ms, Encoding.UTF8);
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != DeltaMagic || reader.ReadInt32() != DeltaVersion) throw new InvalidDataException("Not a client data delta.");
            if (reader.ReadString() != HeaderHash) throw new InvalidDataException("The delta is for a different table layout.");
            string target = reader.ReadString();
            int count = reader.ReadInt32();
            var result = new SystemDbFile { Header = Header, Tables = Tables.ToList(), Blocks = Blocks.ToList() };
            for (int n = 0; n < count; n++)
            {
                string table = reader.ReadString();
                byte[] block = reader.ReadBytes(reader.ReadInt32());
                int i = result.Tables.IndexOf(table);
                if (i < 0) throw new InvalidDataException($"The delta has an unknown table {table}.");
                result.Blocks[i] = block;
            }
            byte[] bytes = result.ToBytes();
            if (Hash(bytes) != target) throw new InvalidDataException("The updated data does not match the server's (hash).");
            return bytes;
        }
    }
}
