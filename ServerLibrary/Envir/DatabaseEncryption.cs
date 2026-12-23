using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Library.SystemModels;
using MirDB;
using Server.DBModels;

namespace Server.Envir
{
    /// <summary>
    /// Encrypts, decrypts or re-keys System.db and Users.db (replaces DatabaseEncryptionForm). The game world must be stopped.
    /// Files are backed up first and restored if the rewritten database does not read back the same.
    /// </summary>
    public static class DatabaseEncryption
    {
        public const int KeyLength = 32;

        public static string DefaultRoot => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Database/"));

        public static byte[] ParseKey(string base64)
        {
            byte[] key;
            try { key = Convert.FromBase64String(base64 ?? ""); }
            catch (FormatException) { return null; }
            return key.Length == KeyLength ? key : null;
        }

        public static byte[] NewKey() => System.Security.Cryptography.RandomNumberGenerator.GetBytes(KeyLength);

        /// <summary>Short, non-secret identifier of a key for display.</summary>
        public static string Fingerprint(byte[] key) =>
            key == null ? null : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(key), 0, 4).ToLowerInvariant();

        private static readonly Assembly[] Assemblies = { typeof(ItemInfo).Assembly, typeof(AccountInfo).Assembly };

        private static Dictionary<string, int> Counts(Session session) => new()
        {
            ["accounts"] = session.GetCollection<AccountInfo>().Count,
            ["characters"] = session.GetCollection<CharacterInfo>().Count,
            ["userItems"] = session.GetCollection<UserItem>().Count,
            ["items"] = session.GetCollection<ItemInfo>().Count,
            ["maps"] = session.GetCollection<MapInfo>().Count,
            ["monsters"] = session.GetCollection<MonsterInfo>().Count,
        };

        /// <summary>
        /// Reads the database with <paramref name="oldKey"/> and writes every file again with <paramref name="newKey"/>
        /// (null = plain). Leaves <see cref="Library.Encryption"/> set to the key the files now use.
        /// </summary>
        /// <returns>The backup folder holding the previous files.</returns>
        public static string Rewrite(byte[] oldKey, byte[] newKey, string root = null) => Rewrite(oldKey, newKey, null, null, root);

        /// <summary>
        /// As <see cref="Rewrite(byte[], byte[], string)"/>, with Users.db's own keys: <paramref name="oldUsersKey"/> /
        /// <paramref name="newUsersKey"/> null means Users.db uses the System.db key (old / new). Leaves
        /// <see cref="Library.Encryption"/> set to the keys the files now use.
        /// </summary>
        public static string Rewrite(byte[] oldKey, byte[] newKey, byte[] oldUsersKey, byte[] newUsersKey, string root = null)
        {
            if (newKey == null) newUsersKey = null; // plain files: no key at all
            void Use(byte[] system, byte[] users) { Library.Encryption.SetKey(system); Library.Encryption.SetUsersKey(users); }

            // MirDB builds file paths as Root + "System.db", so the folder must end with a separator.
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root ?? DefaultRoot)) + Path.DirectorySeparatorChar;
            string systemPath = Path.Combine(root, "System.db"), usersPath = Path.Combine(root, "Users.db");
            if (!File.Exists(systemPath)) throw new FileNotFoundException("System.db was not found.", systemPath);

            Use(oldKey, oldUsersKey);
            if (!Library.Encryption.CurrentKeyReads(systemPath))
                throw new InvalidDataException("System.db cannot be read with the current key; nothing was changed.");
            if (File.Exists(usersPath) && !Library.Encryption.CurrentUsersKeyReads(usersPath))
                throw new InvalidDataException("Users.db cannot be read with the current key; nothing was changed.");

            string backup = Path.Combine(root, "EncryptionBackup-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(backup);
            File.Copy(systemPath, Path.Combine(backup, "System.db"));
            if (File.Exists(usersPath)) File.Copy(usersPath, Path.Combine(backup, "Users.db"));

            try
            {
                Use(oldKey, oldUsersKey);
                var session = new Session(SessionMode.Both, root) { BackUp = false };
                session.Initialize(Assemblies);
                if (!session.SystemDatabaseExists) throw new InvalidDataException("System.db was not loaded from " + root);
                var before = Counts(session);

                Use(newKey, newUsersKey);
                session.RewriteAll();

                var check = new Session(SessionMode.Both, root) { BackUp = false };
                check.Initialize(Assemblies);
                var after = Counts(check);
                foreach (var pair in before)
                    if (after[pair.Key] != pair.Value)
                        throw new InvalidDataException($"Rewritten database does not match: {pair.Key} {pair.Value} before, {after[pair.Key]} after.");

                bool expectEncrypted = newKey != null;
                if (Library.Encryption.IsEncryptedFile(systemPath) != expectEncrypted ||
                    (File.Exists(usersPath) && Library.Encryption.IsEncryptedFile(usersPath) != expectEncrypted))
                    throw new InvalidDataException("Rewritten database files are not in the expected format.");
                // Each file opens with its own key only (a split Users.db must not open with the key clients get).
                if (newKey != null && File.Exists(usersPath) && newUsersKey != null && Library.Encryption.KeyReads(usersPath, newKey))
                    throw new InvalidDataException("Users.db still opens with the System.db key.");

                return backup;
            }
            catch
            {
                File.Copy(Path.Combine(backup, "System.db"), systemPath, true);
                string usersBackup = Path.Combine(backup, "Users.db");
                if (File.Exists(usersBackup)) File.Copy(usersBackup, usersPath, true);
                Use(oldKey, oldUsersKey);
                throw;
            }
        }
    }
}
