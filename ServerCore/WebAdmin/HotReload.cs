using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using Library;
using Library.SystemModels;
using MirDB;
using Server.Envir;
using Server.Models;

namespace Server.WebAdmin
{
    /// <summary>
    /// P1-24: after the content editor saves while the world runs, the saved values are copied onto the running game's
    /// objects (on the game thread), so most edits take effect without a restart.
    /// <para>Compared row by row (same table, same index): every changed field is set on the live object; references are
    /// pointed at the live object with the same index. Derived values are rebuilt afterwards: item / monster / map stat
    /// totals (StatsChanged) and the server's lookups (gold, refinement stone, fragments, bosses).</para>
    /// <para>Not applied, and listed as "needs a world restart": anything the world builds once when a map is set up
    /// (regions and their cells, safe zones, guards, castles, mines, and any field that points at a region), the map file
    /// name, new or removed rows. Monsters, NPCs and items already in the world keep values they copied when they were
    /// made (a monster's stats until it respawns), the same as in the original game.</para>
    /// </summary>
    public static class HotReload
    {
        /// <summary>Tables the world turns into runtime objects when a map is set up.</summary>
        private static readonly HashSet<Type> StartupTypes = new()
        {
            typeof(GuardInfo), typeof(CastleInfo), typeof(CastleFlagInfo),
            typeof(CastleGateInfo), typeof(CastleGuardInfo), typeof(MineInfo),
        };

        /// <summary>
        /// Tables whose new rows can be added to the running game: server-only rows the game reads when needed (stats, drops).
        /// New items, monsters, NPCs, maps, ... are not added: clients look them up in their own System.db by index and
        /// do not have them until they are updated (P1-23), and the world builds maps, spawns and NPCs only at start.
        /// </summary>
        private static readonly HashSet<Type> LiveInsertTypes = new()
        {
            typeof(ItemInfoStat), typeof(MonsterInfoStat), typeof(DropInfo), typeof(MapInfoStat), typeof(SetInfoStat),
            typeof(InstanceInfoStat), typeof(FameInfoStat), typeof(RespawnInfo),
            typeof(SafeZoneInfo), // server-only (not in the client package); its map's safe zones are marked again
            // Decision 12 ①: rows the client also has. The server uses them at once; clients only see or get the new items,
            // monsters, NPCs, NPC pages and maps once their game data has them (Server.Envir.ClientDataVisibility).
            typeof(ItemInfo), typeof(MonsterInfo), typeof(NPCInfo), typeof(NPCPage), typeof(NPCGood), typeof(NPCButton),
            typeof(NPCCheck), typeof(NPCAction), typeof(NPCRequirement), typeof(NPCValue),
            typeof(MapInfo), typeof(MapRegion), typeof(MovementInfo),
            // P5-17 ②: quests and their parts (players take a quest from what their own game data shows, so a client sees a
            // new quest once its data has it; the server accepts it at once).
            typeof(QuestInfo), typeof(QuestRequirement), typeof(QuestReward), typeof(QuestTask), typeof(QuestTaskMonsterDetails),
            // P5-17 ③: world / player / monster events (server-only; the event handler reads the trigger lists as it goes).
            typeof(WorldEventInfo), typeof(WorldEventTrigger), typeof(WorldEventAction), typeof(WorldEventInfoTriggerStat),
            typeof(PlayerEventInfo), typeof(PlayerEventTrigger), typeof(PlayerEventAction), typeof(PlayerEventInfoTriggerStat),
            typeof(MonsterEventInfo), typeof(MonsterEventTrigger), typeof(MonsterEventAction), typeof(MonsterEventInfoTriggerStat),
            // User 2026-12-29: shop rows (looked up only when someone buys; clients bring their shop up to date in game).
            typeof(StoreInfo),
        };

        /// <summary>
        /// Tables whose removed rows are removed from the running game too: no player data points at them (a quest's
        /// requirements, rewards and monster details). Removing a quest or a task still needs a restart: players' quest
        /// progress points at them.
        /// </summary>
        internal static readonly HashSet<Type> LiveRemoveTypes = new()
        {
            typeof(QuestRequirement), typeof(QuestReward), typeof(QuestTaskMonsterDetails),
            // An event's triggers, actions and buff stats (progress counts kept for a removed trigger are just never used).
            typeof(WorldEventTrigger), typeof(WorldEventAction), typeof(WorldEventInfoTriggerStat),
            typeof(PlayerEventTrigger), typeof(PlayerEventAction), typeof(PlayerEventInfoTriggerStat),
            typeof(MonsterEventTrigger), typeof(MonsterEventAction), typeof(MonsterEventInfoTriggerStat),
        };

        /// <summary>The event action a buff stat row belongs to (its totals are worked out when it loads).</summary>
        private static DBObject StatOwner(DBObject ob) => ob switch
        {
            WorldEventInfoTriggerStat s => s.Action, PlayerEventInfoTriggerStat s => s.Action, MonsterEventInfoTriggerStat s => s.Action,
            WorldEventAction or PlayerEventAction or MonsterEventAction => ob,
            _ => null,
        };

        /// <summary>
        /// Removes a row from the running game. The game opens its database for player data only, so game data tables are
        /// read-only and DBObject.Delete does nothing there: the table is writable just for this delete (it unlinks the
        /// row from the rows pointing at it), then read-only again, so the game still never writes System.db.
        /// </summary>
        private static void LiveDelete(DBObject ob)
        {
            object collection = typeof(DBObject).GetProperty("Collection", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(ob)!;
            PropertyInfo readOnly = collection.GetType().GetProperty("ReadOnly", BindingFlags.Instance | BindingFlags.NonPublic)!;
            bool was = (bool)readOnly.GetValue(collection)!;
            readOnly.SetValue(collection, false);
            try { ob.Delete(); }
            finally { readOnly.SetValue(collection, was); }
            if (DbEditor.Objects(SEnvir.Session, ob.GetType()).Contains(ob)) throw new InvalidOperationException("the row was not removed");
        }

        private static void RecalculateStats(DBObject action)
        {
            switch (action)
            {
                case WorldEventAction a: a.StatsChanged(); break;
                case PlayerEventAction a: a.StatsChanged(); break;
                case MonsterEventAction a: a.StatsChanged(); break;
            }
        }

        public sealed record Pending(string Type, string Reason, int Count, List<string> Examples);
        public sealed record Applied(string Type, int Rows, int Fields);

        public sealed class Report
        {
            public bool WorldRunning { get; init; }
            public int Rows { get; set; }
            public int Fields { get; set; }
            public int Inserted { get; set; }
            public int Removed { get; set; }
            public int PlayersRefreshed { get; set; }
            public int Regions { get; set; }
            public int SpawnsAdded { get; set; }
            public int MapsRemarked { get; set; }
            public int NPCsRespawned { get; set; }
            public int SafeZoneMaps { get; set; }
            public int PlayersSafeZoneChanged { get; set; }
            /// <summary>Decision 12: new items, monsters, NPCs, pages and maps held back from clients without the new data.</summary>
            public int HeldBack { get; set; }
            public List<Applied> Applied { get; } = new();
            public List<Pending> Restart { get; } = new();
            public List<string> Errors { get; } = new();
            public string Summary => !WorldRunning ? "world not running: everything takes effect when it starts"
                : $"applied {Fields} field(s) on {Rows} row(s), {Inserted} new row(s), {Removed} removed{(HeldBack > 0 ? $" ({HeldBack} shown to clients once they have the new data)" : "")}{(Restart.Count > 0 ? $"; needs a world restart: {string.Join(", ", Restart.Select(r => $"{r.Type} ({r.Reason}, {r.Count})"))}" : "")}{(Errors.Count > 0 ? $"; {Errors.Count} error(s)" : "")}";
        }

        /// <summary>Must run on the game thread, with the editor session locked by the caller.</summary>
        public static Report Apply(Session editor)
        {
            var report = new Report { WorldRunning = true };
            Session live = SEnvir.Session;
            var liveIndex = new Dictionary<Type, Dictionary<int, DBObject>>();
            Dictionary<int, DBObject> LiveRows(Type t) =>
                liveIndex.TryGetValue(t, out var d) ? d : liveIndex[t] = DbEditor.Objects(live, t).ToDictionary(o => o.Index);
            var touched = new HashSet<DBObject>();
            var regionCells = new List<(MapRegion Source, MapRegion Target)>();
            var markerMaps = new HashSet<MapInfo>();   // maps whose teleport sources / quest areas are marked again
            var npcsToRespawn = new HashSet<NPCInfo>();
            var safeZoneMaps = new HashSet<MapInfo>(); // maps whose safe zones are marked again
            var insertedRows = new List<DBObject>();
            var statOwners = new HashSet<DBObject>(); // event actions whose buff stats changed

            // New rows first (references between them are set in the field pass below). The live collection hands out
            // ++Index, so a row appended in the editor gets the same index here when nothing newer exists in the game.
            foreach (Type type in LiveInsertTypes)
            {
                var running = LiveRows(type);
                object collection = live.GetCollection(type);
                PropertyInfo counter = collection.GetType().GetProperty("Index");
                foreach (DBObject ob in DbEditor.Objects(editor, type).Where(o => !running.ContainsKey(o.Index)).OrderBy(o => o.Index))
                {
                    if (ob.Index <= (int)counter.GetValue(collection)) continue; // reported as new_rows below
                    counter.SetValue(collection, ob.Index - 1);
                    DBObject created = DbEditor.Create(live, type);
                    if (created.Index != ob.Index) { report.Errors.Add($"{type.Name}: new row got #{created.Index}, expected #{ob.Index}"); created.Delete(); continue; }
                    running[created.Index] = created;
                    insertedRows.Add(created);
                    report.Inserted++;
                }
            }

            foreach (Type type in DbEditor.Types.Values.OrderBy(t => t.Name))
            {
                var edited = DbEditor.Objects(editor, type).ToDictionary(o => o.Index);
                var running = LiveRows(type);
                var fields = DbEditor.Fields(type);
                var restartRows = new Dictionary<string, List<string>>();
                void NeedsRestart(string reason, DBObject ob)
                {
                    if (!restartRows.TryGetValue(reason, out var list)) restartRows[reason] = list = new List<string>();
                    list.Add($"{DbEditor.Label(ob)} #{ob.Index}");
                }

                foreach (var (index, ob) in edited) if (!running.ContainsKey(index)) NeedsRestart("new_rows", ob);
                foreach (var (index, ob) in running.ToList())
                {
                    if (edited.ContainsKey(index)) continue;
                    if (!LiveRemoveTypes.Contains(type)) { NeedsRestart("removed_rows", ob); continue; }
                    if (StatOwner(ob) is DBObject owner && owner != ob) statOwners.Add(owner);
                    try { LiveDelete(ob); running.Remove(index); report.Removed++; }
                    catch (Exception ex) { report.Errors.Add($"{type.Name} #{index}: {ex.Message}"); }
                }

                int rows = 0, count = 0;
                foreach (var (index, source) in edited)
                {
                    if (!running.TryGetValue(index, out DBObject target)) continue;
                    var changes = new List<(DbEditor.Field Field, object Value)>();
                    bool restart = false, refersNew = false;
                    bool fresh = insertedRows.Contains(target); // a row just added: every value is copied (nothing uses it yet)
                    foreach (var f in fields)
                    {
                        object want = f.Property.GetValue(source), have = f.Property.GetValue(target);
                        if (Same(f, want, have)) continue;
                        bool respawnMove = type == typeof(RespawnInfo) && f.Name == nameof(RespawnInfo.Region)
                            && (SameMap(want as MapRegion, have as MapRegion) || (have == null && insertedRows.Contains(target))); // moved on its map, or a new spawn
                        // Step 3: teleport sources/destinations, quest areas and NPC places are marked again / respawned below.
                        bool remark = (type == typeof(MovementInfo) && (f.Name == nameof(MovementInfo.SourceRegion) || f.Name == nameof(MovementInfo.DestinationRegion)))
                            || (type == typeof(QuestTask) && f.Name == nameof(QuestTask.RegionParameter))
                            || (type == typeof(NPCInfo) && f.Name == nameof(NPCInfo.Region))
                            || type == typeof(SafeZoneInfo);
                        if (StartupTypes.Contains(type) || (!fresh && (f.Kind == "other" || (f.Kind == "ref" && f.RefType == typeof(MapRegion) && !respawnMove && !remark)
                            || (type == typeof(MapInfo) && f.Name == nameof(MapInfo.FileName))
                            || (type == typeof(MapRegion) && (f.Name == nameof(MapRegion.Map) || f.Name == nameof(MapRegion.RegionType))))))
                        { restart = true; continue; }
                        if (f.Kind == "ref" && want is DBObject w)
                        {
                            if (!LiveRows(f.RefType).TryGetValue(w.Index, out DBObject liveRef)) { refersNew = true; continue; } // points at a row the game does not have
                            want = liveRef;
                        }
                        if (remark)
                        {
                            if (target is NPCInfo npc) npcsToRespawn.Add(npc);
                            else if (target is SafeZoneInfo zone)
                            {
                                // Any change (region, bind region, border ...): mark the old and new maps again.
                                safeZoneMaps.Add(zone.Region?.Map);
                                if (f.Name == nameof(SafeZoneInfo.Region)) safeZoneMaps.Add((want as MapRegion)?.Map);
                                zone.ValidBindPoints.Clear();
                            }
                            else
                            {
                                if (type == typeof(MovementInfo)) markerMaps.Add(((MovementInfo)target).SourceRegion?.Map);
                                if (type == typeof(QuestTask)) markerMaps.Add(((QuestTask)target).RegionParameter?.Map);
                                markerMaps.Add((want as MapRegion)?.Map);
                            }
                        }
                        if (type == typeof(QuestTask) && f.Name == nameof(QuestTask.Task)) markerMaps.Add(((QuestTask)target).RegionParameter?.Map);
                        changes.Add((f, want));
                    }
                    if (type == typeof(MapRegion) && !SameRegion((MapRegion)source, (MapRegion)target))
                    {
                        if (fresh || RegionCellsLive((MapRegion)target, live))
                        {
                            var region = (MapRegion)target;
                            regionCells.Add(((MapRegion)source, region));
                            if (region.SourceMovements.Count > 0 || region.QuestTasks.Count > 0) markerMaps.Add(region.Map);
                            if (region.SafeZones.Count > 0) safeZoneMaps.Add(region.Map);
                            foreach (SafeZoneInfo zone in region.BindSafeZones) zone.ValidBindPoints.Clear(); // rebuilt when next needed
                            foreach (NPCInfo npc in region.NPCs) npcsToRespawn.Add(npc);
                        }
                        else NeedsRestart("region_in_use", source);
                    }
                    if (restart) NeedsRestart(StartupTypes.Contains(type) ? "startup_type" : "startup_field", source);
                    if (refersNew) NeedsRestart("refers_new_row", source);
                    if (changes.Count == 0) continue;

                    foreach (var (f, value) in changes)
                    {
                        try
                        {
                            if (f.Property.GetValue(target) is DBObject oldRef) touched.Add(oldRef);
                            f.Property.SetValue(target, value);
                            if (value is DBObject newRef) touched.Add(newRef);
                            count++;
                        }
                        catch (Exception ex)
                        {
                            report.Errors.Add($"{type.Name} #{index}.{f.Name}: {(ex is TargetInvocationException t ? t.InnerException : ex).Message}");
                        }
                    }
                    touched.Add(target);
                    rows++;
                }

                if (rows > 0) { report.Applied.Add(new Applied(type.Name, rows, count)); report.Rows += rows; report.Fields += count; }
                foreach (var (reason, list) in restartRows) report.Restart.Add(new Pending(type.Name, reason, list.Count, list.Take(5).ToList()));
            }

            // Region cells: copy them and rebuild the cell list the game picks spawn and arrival points from.
            foreach (var (source, target) in regionCells)
            {
                target.BitRegion = source.BitRegion == null ? null : new BitArray(source.BitRegion);
                target.PointRegion = source.PointRegion?.ToArray();
                if (target.PointList != null) EnsurePoints(target, rebuild: true);
                report.Regions++;
            }

            // Teleport sources and quest areas: mark the loaded copies of the affected maps again (maps that are not
            // loaded read the rows when they load). Moved NPCs: despawn and spawn at the new place.
            markerMaps.Remove(null);
            foreach (MovementInfo movement in touched.OfType<MovementInfo>()) EnsurePoints(movement.DestinationRegion, rebuild: false);
            foreach (MapInfo info in markerMaps)
                foreach (Map map in SEnvir.LoadedCopies(info))
                {
                    try { SEnvir.RebuildCellMarkers(map); report.MapsRemarked++; }
                    catch (Exception ex) { report.Errors.Add($"re-mark {info.Description}: {ex.Message}"); }
                }
            safeZoneMaps.Remove(null);
            foreach (MapInfo info in safeZoneMaps)
                foreach (Map map in SEnvir.LoadedCopies(info))
                {
                    try { report.PlayersSafeZoneChanged += SEnvir.RebuildSafeZones(map); report.SafeZoneMaps++; }
                    catch (Exception ex) { report.Errors.Add($"safe zones {info.Description}: {ex.Message}"); }
                }
            foreach (NPCInfo npc in npcsToRespawn)
            {
                try { report.NPCsRespawned += SEnvir.RespawnNPC(npc); }
                catch (Exception ex) { report.Errors.Add($"respawn NPC {npc.NPCName}: {ex.Message}"); }
            }

            // Spawns: a new spawn row on a loaded map starts spawning; a spawn moved to another region of the same map
            // uses the new region at its next spawn. Maps that are not loaded yet read the rows when they load.
            foreach (RespawnInfo ob in touched.Concat(insertedRows).OfType<RespawnInfo>().Distinct())
                EnsurePoints(ob.Region, rebuild: false);
            foreach (RespawnInfo info in insertedRows.OfType<RespawnInfo>())
            {
                if (info.Monster == null || info.Region?.Map == null || SEnvir.LoadedMap(info.Region.Map) == null) continue;
                SEnvir.Spawns.Add(new SpawnInfo(info, null, 0));
                report.SpawnsAdded++;
            }

            // Rebuild what the game derives from the changed rows, and from the rows they belong to (a stat row's item).
            foreach (DBObject ob in touched.ToList())
                foreach (var f in DbEditor.Fields(ob.GetType()))
                    if (f.Kind == "ref" && f.Property.GetValue(ob) is DBObject owner) touched.Add(owner);
            foreach (DBObject ob in touched)
            {
                try { ob.GetType().GetMethod("StatsChanged", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)?.Invoke(ob, null); }
                catch (Exception ex) { report.Errors.Add($"{ob.GetType().Name} #{ob.Index} StatsChanged: {(ex is TargetInvocationException t ? t.InnerException : ex).Message}"); }
            }
            if (report.Rows > 0 || report.Inserted > 0)
            {
                try { SEnvir.RefreshSystemLookups(); SEnvir.RefreshBossList(); }
                catch (Exception ex) { report.Errors.Add("lookups: " + ex.Message); }
            }

            // Decision 12: the new client rows arrived with the saved data version; clients see them once they have it.
            var held = insertedRows.Where(r => ClientDataVisibility.GatedTypes.Contains(r.GetType())).ToList();
            ClientDataVisibility.Register(editor.SystemDatabaseVersion, held);
            report.HeldBack = held.Count;

            // Event actions: their buff / item stats are totalled when they load; total them again.
            foreach (DBObject ob in touched) if (StatOwner(ob) is DBObject owner) statOwners.Add(owner);
            foreach (DBObject owner in statOwners)
            {
                try { RecalculateStats(owner); }
                catch (Exception ex) { report.Errors.Add($"event stats: {ex.Message}"); }
            }

            // Online players' totals come from item, set and map stats: recalculate them (sends the client a stats update).
            if (touched.Any(o => PlayerStatTypes.Contains(o.GetType())))
            {
                foreach (var player in SEnvir.Players.ToList())
                {
                    try { player.RefreshStats(); report.PlayersRefreshed++; }
                    catch (Exception ex) { report.Errors.Add($"refresh {player.Name}: {ex.Message}"); }
                }
            }
            return report;
        }

        private static readonly HashSet<Type> PlayerStatTypes = new()
        {
            typeof(ItemInfo), typeof(ItemInfoStat), typeof(SetInfo), typeof(SetInfoStat), typeof(MapInfo), typeof(MapInfoStat),
        };

        private static bool Same(DbEditor.Field f, object a, object b)
        {
            if (f.Kind == "ref") return (a as DBObject)?.Index == (b as DBObject)?.Index;
            if (a is Color ca && b is Color cb) return ca.ToArgb() == cb.ToArgb();
            if (a is IEnumerable ea && b is IEnumerable eb && a is not string) return ea.Cast<object>().SequenceEqual(eb.Cast<object>());
            return Equals(a, b);
        }

        private static bool SameMap(MapRegion a, MapRegion b) => a?.Map != null && b?.Map != null && a.Map.Index == b.Map.Index;

        /// <summary>Builds a region's cell list from its cells when its map is loaded.</summary>
        private static void EnsurePoints(MapRegion region, bool rebuild)
        {
            if (region == null || (!rebuild && region.PointList != null)) return;
            Map map = SEnvir.LoadedMap(region.Map);
            if (map == null) return;
            region.CreatePoints(map.Width);
            region.EdgePointList = null; // rebuilt on demand by roaming monsters
        }

        /// <summary>
        /// A region's cells can change in the running game when only spawns, teleports, quest areas, NPCs and safe zones
        /// use it: spawns and arrivals pick a cell from the region's list each time; teleport sources, quest areas and
        /// safe zones are marked on the map's cells again, NPCs are respawned. Area regions, castles, guards, mines and
        /// other users mark the map once when it is set up (still a restart).
        /// </summary>
        private static bool RegionCellsLive(MapRegion region, Session live)
        {
            if (region.RegionType == RegionType.Area) return false;
            if (region.Index == Config.MysteryShipRegionIndex || region.Index == Config.LairRegionIndex) return false;
            foreach (Type type in DbEditor.Types.Values)
            {
                // spawns and teleport arrivals pick a cell each time; teleport sources, quest areas and NPCs are redone after the change
                if (type == typeof(RespawnInfo) || type == typeof(MovementInfo) || type == typeof(QuestTask) || type == typeof(NPCInfo) || type == typeof(SafeZoneInfo)) continue;
                var refs = DbEditor.Fields(type).Where(f => f.Kind == "ref" && f.RefType == typeof(MapRegion)).ToList();
                if (refs.Count == 0) continue;
                foreach (DBObject ob in DbEditor.Objects(live, type))
                    foreach (var f in refs)
                        if (f.Property.GetValue(ob) == region) return false;
            }
            return true;
        }

        private static bool SameRegion(MapRegion a, MapRegion b)
        {
            bool Bits(BitArray x, BitArray y) => x == null ? y == null : y != null && x.Length == y.Length && x.Cast<bool>().SequenceEqual(y.Cast<bool>());
            bool Points(Point[] x, Point[] y) => x == null ? y == null : y != null && x.SequenceEqual(y);
            return Bits(a.BitRegion, b.BitRegion) && Points(a.PointRegion, b.PointRegion);
        }
    }
}
