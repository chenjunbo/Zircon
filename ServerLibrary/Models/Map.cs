using Library;
using Library.Network;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Models.Monsters;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using S = Library.Network.ServerPackets;

namespace Server.Models
{
    public sealed class Map
    {
        public MapInfo Info { get; }
        public InstanceInfo Instance { get; }
        public byte InstanceSequence { get; }
        public int RespawnIndex { get; }

        public int Width { get; private set; }
        public int Height { get; private set; }

        public bool HasSafeZone { get; set; }

        // Decision 10 ②: the map keeps one bit a cell for "walkable"; a Cell object is made the first time a walkable cell is
        // asked for (GetCell), which is when something is put on it or it is marked (regions, safe zones, teleports, quests).
        // Cells live in 8x8 chunks so the empty parts of a map cost one reference per 64 cells.
        private const int ChunkShift = 3, ChunkSize = 1 << ChunkShift, ChunkMask = ChunkSize - 1;
        private System.Collections.BitArray Walkable;
        private Cell[][] Chunks;
        private int ChunkColumns;

        /// <summary>Walkable cells on the map.</summary>
        public int WalkableCount { get; private set; }
        /// <summary>Cell objects made so far (decision 10 ②: at most <see cref="WalkableCount"/>).</summary>
        public int CellObjectCount { get; private set; }

        public List<MapObject> Objects { get; } = new List<MapObject>();
        public List<PlayerObject> Players { get; } = new List<PlayerObject>();
        public List<MonsterObject> Bosses { get; } = new List<MonsterObject>();
        public List<CastleFlag> CastleFlags { get; } = new List<CastleFlag>();
        public List<CastleGate> CastleGates { get; } = new List<CastleGate>();
        public List<CastleGuard> CastleGuards { get; } = new List<CastleGuard>();
        public List<NPCObject> NPCs { get; } = new List<NPCObject>();
        public HashSet<MapObject>[] OrderedObjects;

        public DateTime LastProcess, LastPlayer;
        public DateTime InstanceExpiry;

        public DateTime HalloweenEventTime, ChristmasEventTime;

        public Map(MapInfo info, InstanceInfo instance = null, byte instanceSequence = 0, int respawnIndex = 0)
        {
            Info = info;
            RespawnIndex = respawnIndex;

            if (instance != null)
            {
                Instance = instance;
                InstanceSequence = instanceSequence;
                InstanceExpiry = instance.TimeLimitInMinutes > 0 ? SEnvir.Now.AddMinutes(instance.TimeLimitInMinutes) : DateTime.MinValue;
            }
        }

        public void Load()
        {
            MapGrid grid = MapGrid.Load(Info.FileName);

            if (grid == null)
            {
                SEnvir.Log($"Map: {MapGrid.PathFor(Info.FileName)} (or {MapGrid.CollisionExtension}) not found.");
                return;
            }

            Width = grid.Width;
            Height = grid.Height;

            Walkable = grid.Walkable;
            int count = 0;
            for (int i = 0; i < Walkable.Length; i++)
                if (Walkable[i]) count++;
            WalkableCount = count;

            ChunkColumns = (Width + ChunkMask) >> ChunkShift;
            Chunks = new Cell[ChunkColumns * ((Height + ChunkMask) >> ChunkShift)][];

            OrderedObjects = new HashSet<MapObject>[Width];
            for (int i = 0; i < OrderedObjects.Length; i++)
                OrderedObjects[i] = new HashSet<MapObject>();
        }
        /// <summary>
        /// Decision 10 ④: a rough size of the map's cell data in bytes (the cell grid, cell objects and the per-column object sets;
        /// not the objects standing on it). Cheap: no walk over the cells.
        /// </summary>
        public long EstimatedBytes()
        {
            if (Chunks == null) return 0;
            const int reference = 8, cellObject = 16 + 8 + 6 * reference, hashSet = 64, array = 24;
            long chunks = 0;
            foreach (Cell[] chunk in Chunks)
                if (chunk != null) chunks++;
            return array + (long)Width * Height / 8 + array + (long)Chunks.Length * reference
                   + chunks * (array + ChunkSize * ChunkSize * reference) + (long)CellObjectCount * cellObject + (long)Width * hashSet;
        }

        public void Setup()
        {
            CreateGuards();

            CreateCastleFlags();
            CreateCastleGates();
            CreateCastleGuards();

            CreateCellRegions();

            LastPlayer = SEnvir.Now;
        }

        /// <summary>The map's guards (GuardInfo), so a monster siege can take them away and put them back (P2-17 ②).</summary>
        public List<MonsterObject> Guards { get; } = new List<MonsterObject>();

        /// <summary>P2-17 ② (fork ClearGuards): despawns the map's guards; returns how many.</summary>
        public int ClearGuards()
        {
            int count = 0;
            foreach (MonsterObject guard in Guards.ToList())
            {
                if (guard.Node == null) continue;
                guard.Despawn();
                count++;
            }
            Guards.Clear();
            return count;
        }

        /// <summary>Spawns the guards that are not there (all of them at load, or after <see cref="ClearGuards"/>).</summary>
        public void CreateGuards()
        {
            Guards.RemoveAll(g => g.Node == null);
            if (Guards.Count > 0) return;
            foreach (GuardInfo info in Info.Guards)
            {
                if (info.Monster == null)
                {
                    SEnvir.Log($"Failed to spawn Unset Guard Map:{Info.Description}, Location: {info.X}, {info.Y}");
                    continue;
                }

                MonsterObject mob = MonsterObject.GetMonster(info.Monster);
                mob.Direction = info.Direction;

                if (!mob.Spawn(this, new Point(info.X, info.Y)))
                {
                    SEnvir.Log($"Failed to spawn Guard Map:{Info.Description}, Location: {info.X}, {info.Y}");
                    continue;
                }
                Guards.Add(mob);
            }
        }

        private void CreateCastleFlags()
        {
            foreach (var castle in Info.Castles)
            {
                foreach (var info in castle.Flags)
                {
                    CastleFlag mob = MonsterObject.GetMonster(info.Monster) as CastleFlag;

                    mob.Castle = castle;

                    if (!mob.Spawn(castle, info))
                    {
                        SEnvir.Log($"Failed to spawn Flag Map:{Info.Description}, Location: {info.X}, {info.Y}");
                        continue;
                    }
                }
            }
        }
        private void CreateCastleGates()
        {
            foreach (var castle in Info.Castles)
            {
                foreach (var gate in castle.Gates)
                {
                    var mob = CastleGates.FirstOrDefault(x => x.GateInfo == gate);

                    if (mob == null)
                    {
                        mob = MonsterObject.GetMonster(gate.Monster) as CastleGate;

                        mob.Spawn(castle, gate);
                    }
                    else
                    {
                        mob.RepairGate();
                    }
                }
            }
        }
        private void CreateCastleGuards()
        {
            foreach (var castle in Info.Castles)
            {
                foreach (var guard in castle.Guards)
                {
                    var mob = CastleGuards.FirstOrDefault(x => x.GuardInfo == guard);

                    if (mob == null)
                    {
                        mob = MonsterObject.GetMonster(guard.Monster) as CastleGuard;

                        mob.Spawn(castle, guard);
                    }
                    else
                    {
                        mob.RepairGuard();
                    }
                }
            }
        }

        public void CreateCellRegions()
        {
            foreach (MapRegion region in Info.Regions)
            {
                if (region.RegionType != RegionType.Area) continue;

                IEnumerable<Point> points = region.PointList ?? (IEnumerable<Point>)region.GetPoints(Width);

                foreach (Point sPoint in points)
                {
                    Cell source = GetCell(sPoint);

                    if (source == null)
                    {
                        SEnvir.Log($"[Cell] Bad Point, Source: {Info.FileName} {region.Description}, X:{sPoint.X}, Y:{sPoint.Y}");
                        continue;
                    }

                    source.AddRegion(region);
                }
            }
        }

        public void RefreshFlags()
        {
            foreach (var ob in CastleFlags)
            {
                ob.Refresh();
            }
        }

        public void Process()
        {
            if (LastPlayer.AddMinutes(1) < SEnvir.Now && Players.Any())
            {
                LastPlayer = SEnvir.Now;
            }
        }

        public void AddObject(MapObject ob)
        {
            Objects.Add(ob);

            switch (ob.Race)
            {
                case ObjectType.Player:
                    Players.Add((PlayerObject)ob);
                    break;
                case ObjectType.Item:
                    break;
                case ObjectType.NPC:
                    NPCs.Add((NPCObject)ob);
                    break;
                case ObjectType.Spell:
                    break;
                case ObjectType.Monster:
                    MonsterObject mob = (MonsterObject)ob;
                    if (mob.MonsterInfo.IsBoss)
                        Bosses.Add(mob);
                    break;
            }
        }
        public void RemoveObject(MapObject ob)
        {
            Objects.Remove(ob);

            switch (ob.Race)
            {
                case ObjectType.Player:
                    Players.Remove((PlayerObject)ob);
                    break;
                case ObjectType.Item:
                    break;
                case ObjectType.NPC:
                    NPCs.Remove((NPCObject)ob);
                    break;
                case ObjectType.Spell:
                    break;
                case ObjectType.Monster:
                    MonsterObject mob = (MonsterObject)ob;
                    if (mob.MonsterInfo.IsBoss)
                        Bosses.Remove(mob);
                    break;
            }
        }

        public bool IsWalkable(int x, int y) => Walkable != null && x >= 0 && x < Width && y >= 0 && y < Height && Walkable[y * Width + x];

        /// <summary>The cell, made now if it is walkable and has not been used yet; null if it is outside the map or not walkable.</summary>
        public Cell GetCell(int x, int y)
        {
            if (x < 0 || x >= Width || y < 0 || y >= Height || Chunks == null) return null;

            int c = (y >> ChunkShift) * ChunkColumns + (x >> ChunkShift), i = ((y & ChunkMask) << ChunkShift) | (x & ChunkMask);
            Cell[] chunk = Chunks[c];
            Cell cell = chunk?[i];
            if (cell != null) return cell;
            if (!Walkable[y * Width + x]) return null;

            chunk ??= Chunks[c] = new Cell[ChunkSize * ChunkSize];
            chunk[i] = cell = new Cell(new Point(x, y)) { Map = this };
            CellObjectCount++;
            return cell;
        }

        /// <summary>
        /// The cell only if it has been made: for code that only looks for objects on cells (a cell never asked for has none).
        /// Null for cells outside the map, not walkable, or not used yet.
        /// </summary>
        public Cell PeekCell(int x, int y)
        {
            if (x < 0 || x >= Width || y < 0 || y >= Height || Chunks == null) return null;
            return Chunks[(y >> ChunkShift) * ChunkColumns + (x >> ChunkShift)]?[((y & ChunkMask) << ChunkShift) | (x & ChunkMask)];
        }

        /// <summary>Every cell object made so far (marked cells and cells something has been on).</summary>
        public IEnumerable<Cell> CreatedCells()
        {
            if (Chunks == null) yield break;
            foreach (Cell[] chunk in Chunks)
            {
                if (chunk == null) continue;
                foreach (Cell cell in chunk)
                    if (cell != null) yield return cell;
            }
        }
        public Cell GetCell(Point location)
        {
            return GetCell(location.X, location.Y);
        }

        public List<Cell> GetCells(Point location, int minRadius, int maxRadius, bool randomOrder = false, bool circle = false)
        {
            List<Cell> cells = new List<Cell>();

            // Iterate over a square bounding box that covers the circle
            // Only the part inside the map; as long, or a place at the edge of int would never end the loop.
            int minX = (int)Math.Clamp((long)location.X - maxRadius, 0, Width), endX = (int)Math.Clamp((long)location.X + maxRadius, -1, Width - 1);
            int minY = (int)Math.Clamp((long)location.Y - maxRadius, 0, Height), endY = (int)Math.Clamp((long)location.Y + maxRadius, -1, Height - 1);
            for (int y = minY; y <= endY; y++)
            {
                for (int x = minX; x <= endX; x++)
                {
                    // Compute Manhattan/Euclidean distance depending on circle flag
                    int dx = x - location.X;
                    int dy = y - location.Y;

                    double distance = circle
                        ? Math.Sqrt(dx * dx + dy * dy)   // Euclidean distance for circle
                        : Math.Max(Math.Abs(dx), Math.Abs(dy)); // Chebyshev distance for square/diamond

                    // Only keep cells inside the desired radius range
                    if (distance < minRadius || distance > maxRadius)
                        continue;

                    Cell cell = GetCell(x, y);
                    if (cell == null) continue;

                    cells.Add(cell);
                }
            }

            if (randomOrder)
            {
                return cells.OrderBy(item => SEnvir.Random.Next()).ToList();
            }

            return cells;
        }

        /// <summary>A walkable cell chosen at random, each equally likely (Point.Empty if there is none).</summary>
        public Point GetRandomLocation()
        {
            if (WalkableCount == 0) return Point.Empty;

            // Pick the n-th walkable cell. Sampling until a walkable cell is hit is just as fair and much cheaper on most maps.
            for (int attempt = 0; attempt < 64; attempt++)
            {
                int i = SEnvir.Random.Next(Walkable.Length);
                if (Walkable[i]) return new Point(i % Width, i / Width);
            }

            int n = SEnvir.Random.Next(WalkableCount);
            for (int i = 0; i < Walkable.Length; i++)
                if (Walkable[i] && n-- == 0) return new Point(i % Width, i / Width);
            return Point.Empty;
        }

        public Point GetRandomLocation(Point location, int range, int attempts = 25)
        {
            int minX = Math.Max(0, location.X - range);
            int maxX = Math.Min(Width, location.X + range);
            int minY = Math.Max(0, location.Y - range);
            int maxY = Math.Min(Height, location.Y + range);

            for (int i = 0; i < attempts; i++)
            {
                Point test = new Point(SEnvir.Random.Next(minX, maxX), SEnvir.Random.Next(minY, maxY));

                if (GetCell(test) != null)
                    return test;
            }

            return Point.Empty;
        }

        public Point GetRandomLocation(int minX, int maxX, int minY, int maxY, int attempts = 25)
        {
            for (int i = 0; i < attempts; i++)
            {
                Point test = new Point(SEnvir.Random.Next(minX, maxX), SEnvir.Random.Next(minY, maxY));

                if (GetCell(test) != null)
                    return test;
            }

            return Point.Empty;
        }

        public void Broadcast(Point location, Packet p)
        {
            foreach (PlayerObject player in Players)
            {
                if (!Functions.InRange(location, player.CurrentLocation, Config.MaxViewRange)) continue;
                player.Enqueue(p);
            }
        }
        public void Broadcast(Packet p)
        {
            foreach (PlayerObject player in Players)
                player.Enqueue(p);
        }
    }

    public class SpawnInfo
    {
        public RespawnInfo Info;
        public Map CurrentMap;

        public DateTime NextSpawn;
        public int AliveCount;

        public DateTime LastCheck;

        /// <summary>The count picked at the last refill, from the row's Count to its upper count (MapSpawns); -1 before.</summary>
        public int RolledCount = -1;

        public SpawnInfo(RespawnInfo info, InstanceInfo instance, byte index)
        {
            Info = info;
            CurrentMap = SEnvir.GetMap(info.Region.Map, instance, index);
            LastCheck = SEnvir.Now;
        }

        /// <summary>How many monsters this spawn keeps alive: the count picked for this refill (a range set in the web admin)
        /// times the dungeon multiplier (non-bosses) and the server's and the map's spawn percents (MapSpawns).</summary>
        public int TargetCount()
        {
            int count = RolledCount >= 0 ? RolledCount : Info.Count;
            return MapSpawns.Target(count, Info.Monster.IsBoss, CurrentMap.Info.Dungeon?.SpawnMultiplier ?? 1M, CurrentMap.Info.Index);
        }

        /// <summary>
        /// Decision 10 ③: whether the map could be unloaded and loaded again without changing this spawn. A loaded map starts
        /// its normal spawns full and its event and time-of-day spawns empty, so the spawn must be in that state now.
        /// </summary>
        public bool SameAfterReload()
        {
            if (CurrentMap.RespawnIndex != Info.RespawnIndex) return true; // never spawns here
            if (Info.EventSpawn || Info.Delay >= 1000000) return AliveCount == 0;
            return AliveCount >= TargetCount();
        }

        public void DoSpawn(bool eventSpawn)
        {
            if (CurrentMap.RespawnIndex != Info.RespawnIndex) return;

            if (!eventSpawn)
            {
                if (Info.EventSpawn || SEnvir.Now < NextSpawn) return;

                if (Info.Delay >= 1000000)
                {
                    TimeSpan timeofDay = TimeSpan.FromMinutes(Info.Delay - 1000000);

                    if (LastCheck.TimeOfDay >= timeofDay || SEnvir.Now.TimeOfDay < timeofDay)
                    {
                        LastCheck = SEnvir.Now;
                        return;
                    }

                    LastCheck = SEnvir.Now;
                }
                else
                {
                    if (Info.Announce)
                        NextSpawn = SEnvir.Now.AddSeconds(Info.Delay * 60);
                    else
                        NextSpawn = SEnvir.Now.AddSeconds(SEnvir.Random.Next(Info.Delay * 60) + Info.Delay * 30);

                }
            }

            // A new count from the row's range each time the spawn refills (as many as the row says when none is set).
            RolledCount = MapSpawns.Roll(Info);
            int spawnCount = TargetCount();

            for (int i = AliveCount; i < spawnCount; i++)
            {
                MonsterObject mob = MonsterObject.GetMonster(Info.Monster);

                if (!Info.Monster.IsBoss)
                {
                    if (SEnvir.Now > CurrentMap.HalloweenEventTime && SEnvir.Now <= Config.HalloweenEventEnd)
                    {
                        mob = new HalloweenMonster { MonsterInfo = Info.Monster, HalloweenEventMob = true };
                        CurrentMap.HalloweenEventTime = SEnvir.Now.AddHours(1);
                    }
                    else if (SEnvir.Now > CurrentMap.ChristmasEventTime && SEnvir.Now <= Config.ChristmasEventEnd)
                    {
                        mob = new ChristmasMonster { MonsterInfo = Info.Monster, ChristmasEventMob = true };
                        CurrentMap.ChristmasEventTime = SEnvir.Now.AddMinutes(20);
                    }
                }

                mob.SpawnInfo = this;

                if (!mob.Spawn(Info.Region, CurrentMap.Instance, CurrentMap.InstanceSequence))
                {
                    mob.SpawnInfo = null;
                    continue;
                }

                if (Info.Announce)
                {
                    if (Info.Delay >= 1000000)
                    {
                        foreach (SConnection con in SEnvir.Connections)
                            con.ReceiveChat($"{mob.MonsterInfo.MonsterName} has appeared.", MessageType.System);
                    }
                    else
                    {
                        foreach (SConnection con in SEnvir.Connections)
                            con.ReceiveChat(string.Format(con.Language.BossSpawn, con.Language.Show(GameText.Maps, CurrentMap.Info.Description)), MessageType.System);
                    }
                }

                mob.DropSet = Info.DropSet;
                AliveCount++;
            }
        }
    }

    public class Cell
    {
        private static readonly List<MapRegion> EmptyRegions = new List<MapRegion>(0);

        public Point Location;

        public Map Map;

        public List<MapObject> Objects;
        public SafeZoneInfo SafeZone;

        public List<MovementInfo> Movements;

        public List<MapRegion> Regions = EmptyRegions;

        public List<QuestTask> QuestTasks;

        public Cell(Point location)
        {
            Location = location;
        }

        public void AddRegion(MapRegion region)
        {
            if (ReferenceEquals(Regions, EmptyRegions))
                Regions = new List<MapRegion>();

            Regions.Add(region);
        }


        public void AddObject(MapObject ob)
        {
            if (Objects == null)
                Objects = new List<MapObject>();

            Objects.Add(ob);

            ob.CurrentMap = Map;
            ob.CurrentLocation = Location;

            Map.OrderedObjects[Location.X].Add(ob);
        }
        public void RemoveObject(MapObject ob)
        {
            Objects.Remove(ob);

            if (Objects.Count == 0)
                Objects = null;

            Map.OrderedObjects[Location.X].Remove(ob);
        }
        public bool IsBlocking(MapObject checker, bool cellTime)
        {
            if (Objects == null) return false;

            foreach (MapObject ob in Objects)
            {
                if (!ob.Blocking) continue;
                if (cellTime && SEnvir.Now < ob.CellTime) continue;

                if (ob.Stats == null) return true;

                if (ob.Buffs.Any(x => x.Type == BuffType.Cloak || x.Type == BuffType.Transparency) && ob.Level > checker.Level && !ob.InGroup(checker)) continue;


                return true;
            }

            return false;
        }

        public Cell GetMovement(MapObject ob)
        {
            //TODO - This is probably not efficient for large regions. Find a better way to check when object has joined or left a region
            if (QuestTasks != null && QuestTasks.Count > 0)
            {
                if (ob.Race == ObjectType.Player)
                {
                    PlayerObject player = (PlayerObject)ob;

                    foreach (var task in QuestTasks)
                    {
                        var userQuest = player.Quests.FirstOrDefault(x => x.QuestInfo == task.Quest && !x.Completed);

                        if (userQuest == null) continue;

                        UserQuestTask userTask = userQuest.Tasks.FirstOrDefault(x => x.Task == task);

                        if (userTask?.Completed == true) continue;

                        if (userTask == null)
                        {
                            userTask = SEnvir.UserQuestTaskList.CreateNewObject();
                            userTask.Task = task;
                            userTask.Quest = userQuest;
                        }

                        userTask.Amount = 1;

                        player.Enqueue(new S.QuestChanged { Quest = userQuest.ToClientInfo() });
                    }
                }
            }

            if (ob.Race == ObjectType.Player)
            {
                PlayerObject player = (PlayerObject)ob;

                foreach (var region in Regions.Except(player.CurrentCell.Regions))
                {
                    if (region.RegionType != RegionType.None && region.RegionType != RegionType.Area) continue;

                    player.LogMilestone(MilestoneType.Region, 1, region: region);
                }
            }

            if (Movements == null || Movements.Count == 0)
                return this;

            for (int i = 0; i < 5; i++) //20 Attempts to get movement;
            {
                MovementInfo movement = Movements[SEnvir.Random.Next(Movements.Count)];

                Map map = SEnvir.GetMap(movement.DestinationRegion.Map, Map.Instance, Map.InstanceSequence);

                if (movement.NeedInstance != null)
                {
                    if (ob.Race != ObjectType.Player) break;

                    if (Map.Instance != null) //Moving from instance
                    {
                        map = SEnvir.GetMap(movement.DestinationRegion.Map, null, 0);
                    }
                    else //Moving to instance
                    {
                        var (index, result) = ((PlayerObject)ob).GetInstance(movement.NeedInstance, walkOn: true);

                        if (result != InstanceResult.Success)
                        {
                            ((PlayerObject)ob).SendInstanceMessage(movement.NeedInstance, result);
                            break;
                        }

                        map = SEnvir.GetMap(movement.DestinationRegion.Map, movement.NeedInstance, index.Value);
                    }
                }

                if (map == null) break;

                Point destination = movement.DestinationRegion.PointList[SEnvir.Random.Next(movement.DestinationRegion.PointList.Count)];

                Cell cell = map.GetCell(destination);

                if (cell == null) continue;

                if (ob.Race == ObjectType.Player)
                {
                    bool allowed = true;
                    PlayerObject player = (PlayerObject)ob;

                    if (movement.DestinationRegion.Map.MinimumLevel > ob.Level && !player.Character.Account.TempAdmin)
                    {
                        player.Connection.ReceiveChatWithObservers(con => string.Format(con.Language.NeedLevel, movement.DestinationRegion.Map.MinimumLevel), MessageType.System);
                        break;
                    }
                    if (movement.DestinationRegion.Map.MaximumLevel > 0 && movement.DestinationRegion.Map.MaximumLevel < ob.Level && !player.Character.Account.TempAdmin)
                    {
                        player.Connection.ReceiveChatWithObservers(con => string.Format(con.Language.NeedMaxLevel, movement.DestinationRegion.Map.MaximumLevel), MessageType.System);
                        break;
                    }

                    if (movement.DestinationRegion.Map.RequiredClass != RequiredClass.None && movement.DestinationRegion.Map.RequiredClass != RequiredClass.All)
                    {
                        switch (player.Class)
                        {
                            case MirClass.Warrior:
                                if ((movement.DestinationRegion.Map.RequiredClass & RequiredClass.Warrior) != RequiredClass.Warrior)
                                    allowed = false;
                                break;
                            case MirClass.Wizard:
                                if ((movement.DestinationRegion.Map.RequiredClass & RequiredClass.Wizard) != RequiredClass.Wizard)
                                    allowed = false;
                                break;
                            case MirClass.Taoist:
                                if ((movement.DestinationRegion.Map.RequiredClass & RequiredClass.Taoist) != RequiredClass.Taoist)
                                    allowed = false;
                                break;
                            case MirClass.Assassin:
                                if ((movement.DestinationRegion.Map.RequiredClass & RequiredClass.Assassin) != RequiredClass.Assassin)
                                    allowed = false;
                                break;
                        }

                        if (!allowed)
                        {
                            player.Connection.ReceiveChatWithObservers(con => string.Format(con.Language.NeedClass, movement.DestinationRegion.Map.RequiredClass.ToString()), MessageType.System);

                            break;
                        }
                    }

                    if (movement.NeedSpawn != null)
                    {
                        SpawnInfo spawn = SEnvir.Spawns.FirstOrDefault(x => x.Info == movement.NeedSpawn);

                        if (spawn == null)
                            break;

                        if (spawn.AliveCount == 0)
                        {
                            player.Connection.ReceiveChatWithObservers(con => con.Language.NeedMonster, MessageType.System);
                            break;
                        }
                    }

                    if (movement.NeedHole)
                    {
                        var holes = Objects?.OfType<SpellObject>().Any(m => m.Effect == SpellEffect.ZombieHole && m.CurrentLocation == Location) ?? false;

                        if (!holes)
                            break;
                    }

                    if (movement.NeedItem != null)
                    {
                        if (player.GetItemCount(movement.NeedItem) == 0)
                        {
                            player.Connection.ReceiveChatWithObservers(con => string.Format(con.Language.NeedItem, con.Language.Show(GameText.Items, movement.NeedItem.ItemName)), MessageType.System);
                            break;
                        }

                        player.TakeItem(movement.NeedItem, 1);
                    }

                    switch (movement.Effect)
                    {
                        case MovementEffect.SpecialRepair:
                            player.SpecialRepair(EquipmentSlot.Weapon);
                            player.SpecialRepair(EquipmentSlot.Shield);
                            player.SpecialRepair(EquipmentSlot.Helmet);
                            player.SpecialRepair(EquipmentSlot.Armour);
                            player.SpecialRepair(EquipmentSlot.Necklace);
                            player.SpecialRepair(EquipmentSlot.BraceletL);
                            player.SpecialRepair(EquipmentSlot.BraceletR);
                            player.SpecialRepair(EquipmentSlot.RingL);
                            player.SpecialRepair(EquipmentSlot.RingR);
                            player.SpecialRepair(EquipmentSlot.Shoes);

                            player.RefreshStats();
                            break;
                    }
                }

                return cell.GetMovement(ob);
            }

            return this;
        }
    }
}
