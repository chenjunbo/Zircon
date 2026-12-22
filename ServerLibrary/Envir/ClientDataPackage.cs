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
            public DateTime BuiltUtc { get; set; }
            public long SourceSize { get; set; }
            public string SourceSha256 { get; set; }
            public List<TableInfo> Tables { get; set; } = new();
            public string[] RemovedTables { get; set; } = ClientDataPackage.RemovedTables;
            public Dictionary<string, string[]> BlankedFields { get; set; } = ClientDataPackage.BlankedFields;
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

                var manifest = new Manifest
                {
                    DataVersion = version,
                    Size = new FileInfo(target).Length,
                    Sha256 = Hash(File.ReadAllBytes(target)),
                    BuiltUtc = DateTime.UtcNow,
                    SourceSize = new FileInfo(systemDb).Length,
                    SourceSha256 = Hash(File.ReadAllBytes(systemDb)),
                    Tables = TableHashes(session),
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

        private static List<TableInfo> TableHashes(Session session)
        {
            var list = new List<TableInfo>();
            foreach (Type type in SystemTypes())
            {
                object collection = session.GetCollection(type);
                const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                collection.GetType().GetMethod("SaveObjects", any).Invoke(collection, null);
                byte[] data = (byte[])collection.GetType().GetMethod("GetSaveData", any).Invoke(collection, null);
                list.Add(new TableInfo { Name = type.Name, Rows = Rows(session, type).Count, Sha256 = Hash(data) });
            }
            return list;
        }

        public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }
}
