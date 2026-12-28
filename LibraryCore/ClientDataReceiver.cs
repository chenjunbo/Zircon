using System;
using System.IO;
using MirDB;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

namespace Library
{
    /// <summary>
    /// P1-23, client side (the game client and the test bot): asks for game data with the hashes of the local System.db,
    /// collects the pieces, and writes the new System.db after checking it against the server's content hash.
    /// The data version is kept next to it (Data/ClientData.version) so a client only asks when the server's differs.
    /// </summary>
    public sealed class ClientDataReceiver
    {
        private byte[] _buffer;
        private int _received;
        public string DataVersion { get; private set; }
        public bool Delta { get; private set; }
        public string ContentSha256 { get; private set; }
        public int Total => _buffer?.Length ?? 0;
        public int Received => _received;

        public static string VersionPath(string systemDbPath) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(systemDbPath))!, "ClientData.version");

        /// <summary>
        /// The data version written by the last update, or null. Also null when System.db itself holds another version
        /// (it was replaced, for example copied from another client) or cannot be read: the client then asks again.
        /// </summary>
        public static string LocalVersion(string systemDbPath)
        {
            string path = VersionPath(systemDbPath);
            if (!File.Exists(systemDbPath) || !File.Exists(path)) return null;
            try
            {
                string version = File.ReadAllText(path).Trim();
                return SystemDbFile.Parse(SystemDbFile.ReadPlain(systemDbPath)).DataVersion() == version ? version : null;
            }
            catch (Exception ex) when (IsUnreadable(ex)) { return null; }
        }

        /// <summary>What reading a damaged file, or one encrypted with another key, throws.</summary>
        private static bool IsUnreadable(Exception ex) => ex is IOException || ex is InvalidDataException || ex is FormatException || ex is ArgumentException
            || ex is ApplicationException || ex is UnauthorizedAccessException || ex is System.Security.Cryptography.CryptographicException;

        /// <summary>The request to send: hashes of the local file (empty when missing or unreadable, which asks for the whole file).</summary>
        public static C.ZClientDataRequest Request(string systemDbPath)
        {
            string fingerprint = "";
            try { if (File.Exists(systemDbPath)) fingerprint = SystemDbFile.Parse(SystemDbFile.ReadPlain(systemDbPath)).Fingerprint(); }
            catch (Exception ex) when (IsUnreadable(ex)) { }
            return new C.ZClientDataRequest { Fingerprint = fingerprint };
        }

        /// <summary>Adds a piece; true when the data is complete. Throws when the server has no data (Total 0).</summary>
        public bool Add(S.ZClientDataPart p)
        {
            if (p.Total <= 0) throw new InvalidOperationException("The server has no game data to send.");
            if (_buffer == null || _buffer.Length != p.Total || DataVersion != p.DataVersion)
            {
                _buffer = new byte[p.Total];
                _received = 0;
                DataVersion = p.DataVersion;
                Delta = p.Delta;
                ContentSha256 = p.ContentSha256;
            }
            if (p.Data == null || p.Offset < 0 || p.Offset + p.Data.Length > _buffer.Length) throw new InvalidDataException("A game data piece is out of range.");
            Buffer.BlockCopy(p.Data, 0, _buffer, p.Offset, p.Data.Length);
            _received += p.Data.Length;
            return _received >= _buffer.Length;
        }

        /// <summary>Writes the received data as <paramref name="systemDbPath"/>; returns the number of tables replaced (-1: whole file).</summary>
        public int ApplyTo(string systemDbPath)
        {
            byte[] plain;
            int changed = -1;
            if (Delta)
            {
                var local = SystemDbFile.Parse(SystemDbFile.ReadPlain(systemDbPath));
                plain = local.Apply(_buffer);
                changed = SystemDbFile.Parse(plain).Blocks.Count - CountSame(local, plain);
            }
            else
            {
                plain = _buffer;
                if (SystemDbFile.Hash(plain) != ContentSha256) throw new InvalidDataException("The game data does not match the server's (hash).");
                SystemDbFile.Parse(plain); // a readable System.db
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(systemDbPath))!);
            SystemDbFile.WritePlain(systemDbPath, plain);
            File.WriteAllText(VersionPath(systemDbPath), DataVersion ?? "");
            _buffer = null;
            return changed;
        }

        private static int CountSame(SystemDbFile before, byte[] after)
        {
            var next = SystemDbFile.Parse(after);
            int same = 0;
            for (int i = 0; i < next.Blocks.Count; i++)
                if (SystemDbFile.Hash(next.Blocks[i]) == SystemDbFile.Hash(before.Blocks[i])) same++;
            return same;
        }
    }
}
