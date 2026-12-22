using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Library.SystemModels;
using MirDB;

namespace Server.Envir
{
    /// <summary>
    /// P1-23: the game data clients get. A System.db with the same data version as the server's, without what only the
    /// server uses: tables the client code never reads are emptied, and drop / spawn rows keep only what the client
    /// shows (that an item drops at all; which monsters live on a map). The client loads it like any System.db.
    /// <para>The rules are a versioned profile written into the manifest, so a later client that needs more data gets
    /// a new profile number, and old packages are rebuilt (see docs/ROADMAP_zh.md, P1-23).</para>
    /// </summary>
    public static class ClientDataPackage
    {
        public const string Format = "zircon-client-data";
        public const int FormatVersion = 1;

        /// <summary>Profile 1, checked against the client code of 2026-12-22 (Tests/WebAdminChecks keeps checking it).</summary>
        public const int Profile = 1;

        /// <summary>Tables the client never reads (no use of the type or of a list holding it in Client/ or LibraryCore/).</summary>
        public static readonly string[] RemovedTables =
        {
            "WorldEventInfo", "WorldEventTrigger", "WorldEventInfoTriggerStat", "WorldEventAction",
            "PlayerEventInfo", "PlayerEventTrigger", "PlayerEventInfoTriggerStat", "PlayerEventAction",
            "MonsterEventInfo", "MonsterEventTrigger", "MonsterEventInfoTriggerStat", "MonsterEventAction", "BaseEventAction",
            "NPCCheck", "NPCAction", "NPCRequirement", "NPCValue",
            "SafeZoneInfo", "GuardInfo", "MineInfo", "CastleFlagInfo",
            "CompanionSpeech", "FishingDropInfo", "DungeonInfo", "DungeonMapInfo", "WeaponCraftStatInfo",
        };

        /// <summary>
        /// Fields cleared in the rows that stay. The client only counts an item's drop rows (fortune checker) and lists
        /// the monsters of a map's spawn rows (big map): chances, amounts, counts and timings stay on the server.
        /// Drop rows are also cut to one per item.
        /// </summary>
        public static readonly Dictionary<string, string[]> BlankedFields = new()
        {
            ["DropInfo"] = new[] { "Monster", "Chance", "Amount", "DropSet", "PartOnly", "EasterEvent" },
            ["RespawnInfo"] = new[] { "Count", "Delay", "DropSet", "EventSpawn", "Announce", "EasterEventChance", "RespawnIndex" },
        };

        public sealed class TableInfo
        {
            public string Name { get; set; }
            public int Rows { get; set; }
            public string Sha256 { get; set; }
        }

        public sealed class Manifest
        {
            public string Format { get; set; } = ClientDataPackage.Format;
            public int FormatVersion { get; set; } = ClientDataPackage.FormatVersion;
            public int Profile { get; set; } = ClientDataPackage.Profile;
            public string DataVersion { get; set; }
            public long Size { get; set; }
            public string Sha256 { get; set; }
            /// <summary>SHA-256 of the decrypted contents (equal to Sha256 when the database is not encrypted).</summary>
            public string ContentSha256 { get; set; }
            /// <summary>SHA-256 of the table layout; a delta can only be applied by a client with the same layout.</summary>
            public string HeaderSha256 { get; set; }
            public DateTime BuiltUtc { get; set; }
            public long SourceSize { get; set; }
            public string SourceSha256 { get; set; }
            public List<TableInfo> Tables { get; set; } = new();
            public string[] RemovedTables { get; set; } = ClientDataPackage.RemovedTables;
            public Dictionary<string, string[]> BlankedFields { get; set; } = ClientDataPackage.BlankedFields;
        }

        /// <summary>What a client gets for its fingerprint: the changed tables (Delta) or the whole decrypted file.</summary>
        public sealed record Reply(string DataVersion, bool Delta, string ContentSha256, byte[] Data, int Tables);

        /// <summary>Set by the host (ServerCore) that keeps the package; null means clients cannot be updated.</summary>
        public static Func<string, Reply> Provider;

        public const int PartSize = 60 * 1024;

        /// <summary>Answers a client's request in pieces. Runs off the game thread (building or reading the package takes time).</summary>
        public static void Send(SConnection connection, string fingerprint)
        {
            Reply reply = null;
            try { reply = Provider?.Invoke(fingerprint); }
            catch (Exception ex) { SEnvir.Log($"[Client Data] Could not prepare game data for {connection.IPAddress}: {ex.Message}"); }
            if (reply == null) { connection.Enqueue(new Library.Network.ServerPackets.ZClientDataPart()); return; }

            for (int offset = 0; offset < reply.Data.Length; offset += PartSize)
            {
                if (!connection.Connected) return;
                int length = Math.Min(PartSize, reply.Data.Length - offset);
                connection.Enqueue(new Library.Network.ServerPackets.ZClientDataPart
                {
                    DataVersion = reply.DataVersion, Delta = reply.Delta, ContentSha256 = reply.ContentSha256,
                    Offset = offset, Total = reply.Data.Length, Data = reply.Data.AsSpan(offset, length).ToArray(),
                });
            }
            SEnvir.Log($"[Client Data] Sent {(reply.Delta ? $"{reply.Tables} changed table(s)" : "the whole file")} of data version {reply.DataVersion} ({reply.Data.Length / 1024} KB) to {connection.IPAddress}");
        }

        public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        /// <summary>
        /// Builds the package from <paramref name="systemDb"/> into <paramref name="outFolder"/> (System.db + manifest.json).
        /// Works on a copy; the source is only read.
        /// </summary>
        public static Manifest Build(string systemDb, string outFolder)
        {
            string work = Path.Combine(outFolder, ".build-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                File.Copy(systemDb, Path.Combine(work, "System.db"));
                var session = new Session(SessionMode.System, work + Path.DirectorySeparatorChar, Path.Combine(work, "Backup") + Path.DirectorySeparatorChar) { BackUp = false };
                session.Initialize(typeof(ItemInfo).Assembly);
                string version = session.SystemDatabaseVersion;

                Trim(session);
                session.RewriteAll(); // writes every table without a new version: clients compare it with the server's

                Directory.CreateDirectory(outFolder);
                string target = Path.Combine(outFolder, "System.db");
                File.Move(Path.Combine(work, "System.db"), target, true);

                byte[] plain = SystemDbFile.ReadPlain(target);
                SystemDbFile parts = SystemDbFile.Parse(plain);
                var rows = SystemTypes().ToDictionary(t => t.Name, t => Rows(session, t).Count);
                var manifest = new Manifest
                {
                    DataVersion = version,
                    Size = new FileInfo(target).Length,
                    Sha256 = Hash(File.ReadAllBytes(target)),
                    ContentSha256 = Hash(plain),
                    HeaderSha256 = parts.HeaderHash,
                    BuiltUtc = DateTime.UtcNow,
                    SourceSize = new FileInfo(systemDb).Length,
                    SourceSha256 = Hash(File.ReadAllBytes(systemDb)),
                    Tables = parts.Tables.Select((t, i) => new TableInfo { Name = t, Rows = rows.GetValueOrDefault(t), Sha256 = Hash(parts.Blocks[i]) }).OrderBy(t => t.Name).ToList(),
                };
                File.WriteAllText(Path.Combine(outFolder, "manifest.json"), JsonSerializer.Serialize(manifest, Json));
                return manifest;
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        public static Manifest ReadManifest(string folder)
        {
            string path = Path.Combine(folder, "manifest.json");
            if (!File.Exists(path)) return null;
            try { return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), Json); }
            catch (JsonException) { return null; }
        }

        private static IList Rows(Session session, Type type)
        {
            object collection = session.GetCollection(type);
            return (IList)collection.GetType().GetField("Binding").GetValue(collection);
        }

        private static List<Type> SystemTypes() => typeof(ItemInfo).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(DBObject)) && !t.IsAbstract && t.Namespace == typeof(ItemInfo).Namespace)
            .OrderBy(t => t.Name).ToList();

        private static IEnumerable<PropertyInfo> RefProperties(Type type) =>
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanWrite && p.SetMethod?.IsPublic == true && p.PropertyType.IsSubclassOf(typeof(DBObject)));

        public static void Trim(Session session)
        {
            var types = SystemTypes();
            var removed = new HashSet<Type>(types.Where(t => RemovedTables.Contains(t.Name)));

            // Unhook kept rows from removed rows, and removed rows from everything, before deleting: deleting follows
            // aggregate links, which must not reach a kept row.
            foreach (Type type in types)
            {
                var refs = RefProperties(type).ToList();
                foreach (DBObject ob in Rows(session, type).Cast<DBObject>().ToList())
                    foreach (PropertyInfo p in refs)
                        if (removed.Contains(type) || removed.Contains(p.PropertyType))
                            p.SetValue(ob, null);
            }
            foreach (Type type in removed)
                foreach (DBObject ob in Rows(session, type).Cast<DBObject>().ToList())
                    ob.Delete();

            foreach (var (typeName, fields) in BlankedFields)
            {
                Type type = types.First(t => t.Name == typeName);
                var props = fields.Select(f => type.GetProperty(f) ?? throw new InvalidOperationException($"{typeName}.{f} does not exist")).ToList();
                foreach (DBObject ob in Rows(session, type).Cast<DBObject>().ToList())
                    foreach (PropertyInfo p in props)
                        p.SetValue(ob, p.PropertyType.IsValueType ? Activator.CreateInstance(p.PropertyType) : null);
            }

            // One drop row per item is enough for the client (it only asks whether an item drops).
            var seen = new HashSet<ItemInfo>();
            foreach (DropInfo drop in Rows(session, typeof(DropInfo)).Cast<DropInfo>().ToList())
                if (drop.Item == null || !seen.Add(drop.Item)) drop.Delete();
        }

        public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }
}
