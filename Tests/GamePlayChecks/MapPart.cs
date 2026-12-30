using System.Drawing;
using Library;
using Library.SystemModels;
using Server.Envir;
using Server.Models;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

/// <summary>Every map: it loads, a player arrives, walks, and every way out leads where it says.</summary>
static class MapPart
{
    public static async Task RunAsync()
    {
        var heroes = new List<Hero>();
        foreach (var cls in new[] { MirClass.Warrior, MirClass.Wizard, MirClass.Taoist, MirClass.Assassin })
            for (int i = 0; i < 3; i++) heroes.Add(await Hero.EnterAsync(cls, 100));
        await World.Do(() => { foreach (var h in heroes) h.P.Character.Account.TempAdmin = false; });

        await World.Step("every map: arrive and walk", async () =>
        {
            var maps = await World.Get(() => SEnvir.MapInfoList.Binding.ToList());
            var noFile = new List<string>(); var noArrive = new List<string>(); var noWalk = new List<string>();
            int arrived = 0, walked = 0, next = -1;
            await Task.WhenAll(heroes.Select(async h =>
            {
                while (true)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= maps.Count) return;
                    var info = maps[i];
                    var (map, start, dir) = await World.Get(() =>
                    {
                        var m = SEnvir.GetMap(info);
                        if (m == null || m.Width <= 1 || m.WalkableCount() == 0) return (m, Point.Empty, MirDirection.Up);
                        for (int t = 0; t < 3000; t++)
                        {
                            Point p = m.GetRandomLocation();
                            var cell = m.GetCell(p);
                            if (cell == null || cell.Movements != null || cell.IsBlocking(h.P, false)) continue;
                            for (int d = 0; d < 8; d++)
                            {
                                var to = m.GetCell(Functions.Move(p, (MirDirection)d));
                                if (to != null && to.Movements == null && !to.IsBlocking(h.P, false)) return (m, p, (MirDirection)d);
                            }
                        }
                        return (m, Point.Empty, MirDirection.Up);
                    });
                    string name = $"{info.Index} {info.FileName} {info.Description}";
                    if (map == null || map.Width <= 1) { lock (noFile) noFile.Add(name); continue; }
                    if (start == Point.Empty || !await h.GoAsync(map, start)) { lock (noArrive) noArrive.Add(name); continue; }
                    Interlocked.Increment(ref arrived);
                    await h.Ready();
                    h.Bot.Send(new C.Move { Direction = dir, Distance = 1 });
                    Point want = Functions.Move(start, dir);
                    bool went = false;
                    for (int t = 0; t < 5 && !went; t++) // a monster may step in front, or push
                    {
                        if (t > 0) { await h.GoAsync(map, start); await h.Ready(); h.Bot.Send(new C.Move { Direction = dir, Distance = 1 }); }
                        went = await World.Until(() => h.P.CurrentMap == map && h.P.CurrentLocation == want, 1000);
                    }
                    if (went) Interlocked.Increment(ref walked);
                    else lock (noWalk) noWalk.Add(name + " " + start);
                    await h.Heal();
                }
            }));
            Console.WriteLine($"  {maps.Count} maps: arrived on {arrived}, walked on {walked}");
            World.Check("every map has its file", noFile.Count == 0, string.Join("; ", noFile));
            World.Check("a player can stand on every map", noArrive.Count == 0, string.Join("; ", noArrive));
            World.Check("and walk there", noWalk.Count == 0, string.Join("; ", noWalk));
        });

        await World.Step("every way from map to map", async () =>
        {
            var ways = await World.Get(() => SEnvir.MovementInfoList.Binding.ToList());
            var bad = new List<string>(); var condition = new List<string>(); var broken = new List<string>();
            int ok = 0, next = -1;
            await Task.WhenAll(heroes.Select(async h =>
            {
                while (true)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= ways.Count) return;
                    var way = ways[i];
                    string name = $"#{way.Index} {way.SourceRegion?.ServerDescription} -> {way.DestinationRegion?.ServerDescription}";
                    if (way.SourceRegion?.Map == null || way.DestinationRegion?.Map == null) { lock (broken) broken.Add(name + " (no region)"); continue; }
                    if (way.NeedInstance != null || way.SourceRegion.Map.Instance != null) { lock (condition) condition.Add(name + " (instance)"); continue; }

                    // Every hero can take any way but one for another class.
                    var need = way.DestinationRegion.Map.RequiredClass;
                    if (need != RequiredClass.None && need != RequiredClass.All && !need.HasFlag(Enum.Parse<RequiredClass>(h.P.Class.ToString())))
                    {
                        var other = heroes.FirstOrDefault(x => need.HasFlag(Enum.Parse<RequiredClass>(x.P.Class.ToString())));
                        lock (condition) condition.Add(name + " (class " + need + ")");
                        continue;
                    }
                    int level = await World.Get(() =>
                    {
                        var m = way.DestinationRegion.Map;
                        return m.MaximumLevel > 0 ? Math.Min(100, m.MaximumLevel) : Math.Max(100, m.MinimumLevel);
                    });
                    if (h.P.Level != level) await h.LevelAsync(level);

                    string problem = null;
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        var (map, from, dir, why) = await World.Get(() =>
                        {
                            var m = SEnvir.GetMap(way.SourceRegion.Map);
                            if (m == null) return (null, Point.Empty, MirDirection.Up, "the source map does not load");
                            if (SEnvir.GetMap(way.DestinationRegion.Map) == null) return (null, Point.Empty, MirDirection.Up, "the destination map does not load");
                            if (way.DestinationRegion.PointList.Count == 0) return (null, Point.Empty, MirDirection.Up, "the destination has no cells");
                            var points = way.SourceRegion.PointList.Where(p => m.GetCell(p) != null).ToList();
                            if (points.Count == 0) return (null, Point.Empty, MirDirection.Up, "no walkable cell on the source map");
                            foreach (Point p in points.OrderBy(_ => SEnvir.Random.Next()))
                            {
                                if (m.GetCell(p).IsBlocking(h.P, false)) continue;
                                for (int d = 0; d < 8; d++)
                                {
                                    Point stand = Functions.Move(p, Functions.ShiftDirection((MirDirection)d, 4));
                                    var cell = m.GetCell(stand);
                                    if (cell != null && cell.Movements == null && !cell.IsBlocking(h.P, false)) return (m, stand, (MirDirection)d, (string)null);
                                }
                            }
                            return (null, Point.Empty, MirDirection.Up, "no cell beside the way in to step from");
                        });
                        if (why != null) { problem = why; if (!why.StartsWith("no cell beside")) break; await Task.Delay(400); continue; } // monsters around the way move on
                        if (way.NeedItem != null) await h.Give(way.NeedItem);
                        if (!await h.GoAsync(map, from)) { problem = "could not stand at " + from; continue; }
                        await h.Heal(); await h.Ready();
                        h.Bot.Drain<S.Chat>();
                        Point step = Functions.Move(from, dir);
                        h.Bot.Send(new C.Move { Direction = dir, Distance = 1 });
                        await World.Until(() => h.P.CurrentLocation != from || h.P.CurrentMap != map, 2500);
                        var (nowMap, now, shared) = await World.Get(() => (h.P.CurrentMap, h.P.CurrentLocation, map.GetCell(step)?.Movements?.Any(o => o.DestinationRegion.Map == h.P.CurrentMap.Info) == true));
                        if (nowMap.Info == way.DestinationRegion.Map || shared && !(nowMap == map && now == step)) { problem = null; break; }
                        problem = $"stayed on {nowMap.Info.FileName} {now} after stepping from {from}: {h.Told()}";
                        if (way.NeedSpawn != null || way.NeedHole) { problem = "condition: " + (way.NeedHole ? "a hole" : "monsters " + way.NeedSpawn.Monster?.MonsterName); break; }
                    }
                    if (problem == null) Interlocked.Increment(ref ok);
                    else if (problem.StartsWith("condition")) lock (condition) condition.Add(name + " " + problem);
                    else lock (bad) bad.Add(name + ": " + problem);
                }
            }));
            Console.WriteLine($"  {ways.Count} ways: {ok} work, {condition.Count} have a condition not met here, {bad.Count} do not work, {broken.Count} have no region");
            foreach (string c in condition) World.Notes.Add("way with a condition: " + c);
            World.Check("every way leads to its map", bad.Count == 0, "\n        " + string.Join("\n        ", bad));
            World.Check("every way has both ends", broken.Count == 0, string.Join("; ", broken));
        });

        await World.Step("every spawn puts its monsters on the map", async () =>
        {
            await Task.Delay(3000);
            var (total, empty) = await World.Get(() =>
            {
                var normal = SEnvir.Spawns.Where(s => !s.Info.EventSpawn && s.Info.Delay < 1000000 && s.CurrentMap.RespawnIndex == s.Info.RespawnIndex && s.TargetCount() > 0).ToList();
                return (normal.Count, normal.Where(s => s.AliveCount == 0).Select(s => $"#{s.Info.Index} {s.Info.Monster?.MonsterName} on {s.Info.Region?.ServerDescription}").ToList());
            });
            Console.WriteLine($"  {total} spawns, {empty.Count} empty; {await World.Get(() => SEnvir.Objects.Count)} objects in the world");
            World.Check("no spawn stays empty", empty.Count == 0, "\n        " + string.Join("\n        ", empty.Take(60)));
        });
    }
}

static class MapFacts
{
    public static int WalkableCount(this Map map)
    {
        int n = 0;
        for (int y = 0; y < map.Height; y++) for (int x = 0; x < map.Width; x++) if (map.IsWalkable(x, y)) n++;
        return n;
    }
}
