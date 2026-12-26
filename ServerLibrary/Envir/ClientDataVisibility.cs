using System;
using System.Collections.Generic;
using Library.SystemModels;
using MirDB;
using Server.Models;

namespace Server.Envir
{
    /// <summary>
    /// Decision 12 ①: rows added to the running game (web admin hot apply) for tables the client also has are used by the
    /// server at once, but each client only gets to see or hold them once it has game data that contains them.
    /// <para>Every saved data version is numbered in order (the version the world started with is 0). A new row remembers
    /// the version it came with; a connection remembers the version its client reported (C.ZZClientDataVersion, sent
    /// before entering the game and after an in-game reload). Clients that never report are treated as having the start
    /// version, so they never see a row added later.</para>
    /// <para>Applied where the client would need the row: seeing a monster, NPC or ground item (MapObject.CanBeSeenBy),
    /// being attacked by such a monster, picking up or gaining an item, entering a map, and opening an NPC page.</para>
    /// </summary>
    public static class ClientDataVisibility
    {
        /// <summary>Tables whose new rows are held back from clients that do not have them yet.</summary>
        public static readonly HashSet<Type> GatedTypes = new()
        {
            typeof(ItemInfo), typeof(MonsterInfo), typeof(NPCInfo), typeof(NPCPage), typeof(MapInfo),
            // P5-17 ②: a client reading a quest it does not have fails on the packet and drops the connection.
            typeof(QuestInfo),
        };

        private static readonly object Lock = new();
        private static readonly List<string> Versions = new();
        private static readonly Dictionary<(Type, int), int> Since = new();

        /// <summary>Number of rows that are held back from at least the oldest clients.</summary>
        public static int NewRows { get { lock (Lock) return Since.Count; } }

        /// <summary>When the world starts: only the start version, no new rows.</summary>
        public static void Reset(string startVersion)
        {
            lock (Lock)
            {
                Versions.Clear();
                Versions.Add(startVersion ?? "");
                Since.Clear();
            }
        }

        /// <summary>The order number of a data version (0 when unknown, i.e. the start version or older).</summary>
        public static int Position(string version)
        {
            if (string.IsNullOrEmpty(version)) return 0;
            lock (Lock)
            {
                int i = Versions.IndexOf(version);
                return i < 0 ? 0 : i;
            }
        }

        /// <summary>After a save: the new rows of gated tables arrived with this version.</summary>
        public static void Register(string version, IEnumerable<DBObject> rows)
        {
            lock (Lock)
            {
                if (string.IsNullOrEmpty(version)) return;
                int position = Versions.IndexOf(version);
                if (position < 0) { Versions.Add(version); position = Versions.Count - 1; }
                foreach (DBObject row in rows)
                    if (row != null && GatedTypes.Contains(row.GetType()))
                        Since[(row.GetType(), row.Index)] = position;
            }
        }

        public static bool Knows(SConnection connection, DBObject row)
        {
            if (row == null) return true;
            lock (Lock)
            {
                if (Since.Count == 0 || !Since.TryGetValue((row.GetType(), row.Index), out int since)) return true;
                return connection != null && connection.ClientDataPosition >= since;
            }
        }

        /// <summary>Players without a connection (none in practice) are not held back.</summary>
        public static bool Knows(PlayerObject player, DBObject row) => player?.Connection == null || Knows(player.Connection, row);
    }
}
