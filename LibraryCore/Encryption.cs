using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Library
{
    public class Encryption
    {
        private static byte[] _cryptoKey = null;
        private static byte[] _usersKey = null;

        private static bool HasCryptoKey => HasKey(_cryptoKey);
        private static bool HasKey(byte[] key) => key != null && key.Length > 0;

        /// <summary>
        /// The key Users.db is read and written with: its own key when one is set (the server never sends it to clients,
        /// unlike the System.db key), otherwise the System.db key, as before the keys were split.
        /// </summary>
        public static byte[] UsersKey => HasKey(_usersKey) ? _usersKey : _cryptoKey;

        private readonly static Aes _algorithm;

        static Encryption()
        {
            _algorithm = Aes.Create();
            _algorithm.KeySize = 256;
        }

        private static bool IsEncrypted(Stream stream)
        {
            var buffer = new byte[21];
            stream.ReadExactly(buffer, 0, 21);

            return !LooksLikePlainHeader(buffer);
        }

        /// <summary>A plain MirDB file starts with the mapping count and the first mapped type's name.</summary>
        private static bool LooksLikePlainHeader(byte[] buffer)
        {
            var stringToCompare = Encoding.UTF8.GetString(buffer, 5, 16);

            if (stringToCompare.StartsWith("Plugin."))
                return true;

            return new string[] { "Server.DBModels.", "Library.SystemMo", "Client.UserModel" }.Contains(stringToCompare);
        }

        /// <summary>
        /// True if the current key reads the file: it is plain, or it decrypts to a valid header.
        /// A wrong AES key does not fail by itself; it yields garbage, so check before trusting a read.
        /// </summary>
        public static bool CurrentKeyReads(string path) => KeyReads(path, _cryptoKey);

        /// <summary>As <see cref="CurrentKeyReads"/>, with the key Users.db uses.</summary>
        public static bool CurrentUsersKeyReads(string path) => KeyReads(path, UsersKey);

        public static bool KeyReads(string path, byte[] key)
        {
            using FileStream stream = File.OpenRead(path);
            if (stream.Length < 21) return false;
            if (!IsEncrypted(stream)) return true;
            if (!HasKey(key) || stream.Length < 16 + 32) return false;

            stream.Seek(0, SeekOrigin.Begin);
            var iv = new byte[16];
            stream.ReadExactly(iv, 0, 16);
            var block = new byte[32];
            stream.ReadExactly(block, 0, 32);

            using Aes aes = Aes.Create();
            aes.Key = key;
            byte[] plain = aes.DecryptCbc(block, iv, PaddingMode.None);
            return LooksLikePlainHeader(plain);
        }

        /// <summary>True if the database file starts with an IV instead of a plain MirDB header; null if it does not exist or is too short.</summary>
        public static bool? IsEncryptedFile(string path)
        {
            if (!File.Exists(path)) return null;
            using FileStream stream = File.OpenRead(path);
            if (stream.Length < 21) return null;
            return IsEncrypted(stream);
        }

        public static BinaryReader GetReader(Stream stream) => GetReader(stream, _cryptoKey);
        public static BinaryReader GetUsersReader(Stream stream) => GetReader(stream, UsersKey);

        public static BinaryReader GetReader(Stream stream, byte[] key)
        {
            // On an error the caller never gets a reader to dispose; do not leave the file locked.
            try { return OpenReader(stream, key); }
            catch { stream.Dispose(); throw; }
        }

        private static BinaryReader OpenReader(Stream stream, byte[] key)
        {
            var isEncrypted = IsEncrypted(stream);

            if (isEncrypted && !HasKey(key))
                throw new ApplicationException("Database is encrypted but not specified Crypto Key");

            stream.Seek(0, SeekOrigin.Begin);

            BinaryReader reader;

            if (isEncrypted)
            {
                var iv = new byte[16];
                stream.ReadExactly(iv, 0, 16);

                var decryptor = _algorithm.CreateDecryptor(key, iv);

                var decStream = new CryptoStream(stream, decryptor, CryptoStreamMode.Read);
                reader = new BinaryReader(decStream);
            }
            else
            {
                reader = new BinaryReader(stream);
            }

            return reader;
        }

        public static BinaryWriter GetWriter(Stream stream) => GetWriter(stream, _cryptoKey);
        public static BinaryWriter GetUsersWriter(Stream stream) => GetWriter(stream, UsersKey);

        public static BinaryWriter GetWriter(Stream stream, byte[] key)
        {
            if (!HasKey(key)) return new BinaryWriter(stream);

            byte[] iv = GenerateIV(16);
            stream.Write(iv, 0, iv.Length);

            var encryptor = _algorithm.CreateEncryptor(key, iv);
            return new BinaryWriter(new CryptoStream(stream, encryptor, CryptoStreamMode.Write));
        }

        private static byte[] GenerateIV(int length)
        {
            byte[] iv = new byte[length];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(iv);
            }
            return iv;
        }

        public static void SetKey(byte[] databaseKey)
        {
            _cryptoKey = databaseKey;
        }

        /// <summary>Users.db's own key (null: Users.db uses the System.db key).</summary>
        public static void SetUsersKey(byte[] usersKey)
        {
            _usersKey = usersKey;
        }
    }
}
