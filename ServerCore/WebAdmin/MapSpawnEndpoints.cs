using System;
using System.Linq;
using System.Threading.Tasks;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MirDB;
using Server.Envir;
using Server.Models;

namespace Server.WebAdmin
{
    /// <summary>
    /// Monsters of one map (map page, 地图刷怪): its spawn rows (which monster, how many — a range —, how often, where),
    /// its spawn percent (MapSpawns), and spawning monsters there once.
    /// Spawn rows are edited in the content editor's copy and saved to System.db at once, which applies them to the running
    /// game (as the editor's Save does); so this refuses while the editor holds other unsaved changes.
    /// </summary>
    public static class MapSpawnEndpoints
    {
        public record PercentRequest(int Percent);
        public record SpawnRowRequest(int? Monster, int? Region, int? Count, int? CountMax, int? Delay);
        public record SpawnOnceRequest(int Monster, int Count, int? X, int? Y, int? Range);

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/mapspawns").RequireAuthorization();
            g.MapGet("/{map:int}", (int map) => Task.Run(() => DbEditor.Run(s => Get(s, map))));
            g.MapPut("/{map:int}", (int map, PercentRequest body, HttpContext c) => SetPercent(map, body, c));
            g.MapPost("/{map:int}/rows", (int map, SpawnRowRequest body, HttpContext c) => Task.Run(() => DbEditor.Run(s => Row(s, map, null, body, c))));
            g.MapPut("/{map:int}/rows/{row:int}", (int map, int row, SpawnRowRequest body, HttpContext c) => Task.Run(() => DbEditor.Run(s => Row(s, map, row, body, c))));
            g.MapPost("/{map:int}/spawn", (int map, SpawnOnceRequest body, HttpContext c) => GameThread.Run(() => SpawnOnce(map, body, c)));
        }

        private static IResult Get(Session s, int mapIndex)
        {
            if (DbEditor.Find(s, typeof(MapInfo), mapIndex) is not MapInfo map) return GameThread.NotFound("Map");
            var rows = DbEditor.Objects(s, typeof(RespawnInfo)).Cast<RespawnInfo>().Where(r => r.Region?.Map == map).OrderBy(r => r.Index).Select(r => new
            {
                index = r.Index,
                monster = r.Monster == null ? null : new { index = r.Monster.Index, name = r.Monster.MonsterName, boss = r.Monster.IsBoss, level = r.Monster.Level },
                region = new { index = r.Region.Index, name = r.Region.Description, size = r.Region.Size },
                count = r.Count,
                countMax = MapSpawns.CountMax(r),
                delay = r.Delay,
                eventSpawn = r.EventSpawn,
            }).ToList();
            var regions = DbEditor.Objects(s, typeof(MapRegion)).Cast<MapRegion>().Where(r => r.Map == map).OrderBy(r => r.Index)
                .Select(r => new { index = r.Index, name = r.Description, size = r.Size }).ToList();
            return Results.Ok(new
            {
                map = map.Index, name = map.Description,
                percent = MapSpawns.MapPercent(map.Index), serverPercent = Config.MonsterSpawnPercent, bosses = Config.MonsterSpawnPercentBosses,
                rows, regions, editorUnsaved = DbEditor.Dirty,
            });
        }

        private static async Task<IResult> SetPercent(int mapIndex, PercentRequest body, HttpContext c)
        {
            if (body == null || body.Percent < 0 || body.Percent > MapSpawns.MaxPercent) return GameThread.Invalid($"percent must be 0 to {MapSpawns.MaxPercent}");
            IResult Work()
            {
                if (SEnvir.MapInfoList == null) return null;
                if (SEnvir.MapInfoList.Binding.FirstOrDefault(m => m.Index == mapIndex) == null) return GameThread.NotFound("Map");
                MapSpawns.SetMapPercent(mapIndex, body.Percent);
                SEnvir.Log($"[Web Admin] Map #{mapIndex} spawn percent {body.Percent}; by {GameThread.Who(c)}");
                return Results.Ok(new { percent = MapSpawns.MapPercent(mapIndex) });
            }
            if (ServerControl.State == EnvironmentState.Running) return await GameThread.Run(Work);
            // World stopped: only the file (map numbers are checked once it runs).
            MapSpawns.SetMapPercent(mapIndex, body.Percent);
            return Results.Ok(new { percent = MapSpawns.MapPercent(mapIndex) });
        }

        /// <summary>Adds (row null) or changes a spawn row of the map, and saves it to the game at once.</summary>
        private static IResult Row(Session s, int mapIndex, int? rowIndex, SpawnRowRequest body, HttpContext c)
        {
            if (DbEditor.Dirty)
                return GameThread.Error(StatusCodes.Status409Conflict, "editor_unsaved", "The content editor has unsaved changes: save or discard them first (this saves at once).");
            if (DbEditor.Find(s, typeof(MapInfo), mapIndex) is not MapInfo map) return GameThread.NotFound("Map");
            if (body == null) return GameThread.Invalid("No values given.");

            RespawnInfo row = null;
            if (rowIndex != null)
            {
                row = DbEditor.Find(s, typeof(RespawnInfo), rowIndex.Value) as RespawnInfo;
                if (row == null || row.Region?.Map != map) return GameThread.NotFound($"Spawn #{rowIndex}");
            }

            MonsterInfo monster = null;
            if (body.Monster != null && (monster = DbEditor.Find(s, typeof(MonsterInfo), body.Monster.Value) as MonsterInfo) == null) return GameThread.NotFound($"Monster #{body.Monster}");
            MapRegion region = null;
            if (body.Region != null && ((region = DbEditor.Find(s, typeof(MapRegion), body.Region.Value) as MapRegion) == null || region.Map != map))
                return GameThread.Invalid("The area must be one of this map's regions.");
            if (row == null && (monster == null || region == null)) return GameThread.Invalid("A new spawn needs a monster and an area.");

            int count = body.Count ?? row?.Count ?? 1;
            int countMax = body.CountMax ?? (row != null ? MapSpawns.CountMax(row) : count);
            int delay = body.Delay ?? row?.Delay ?? 10;
            if (count < 0 || count > MapSpawns.MaxCount) return GameThread.Invalid($"count must be 0 to {MapSpawns.MaxCount}");
            if (countMax < count || countMax > MapSpawns.MaxCount) return GameThread.Invalid("the most must be at least the least");
            if (delay < 0) return GameThread.Invalid("the respawn time must not be negative");

            row ??= (RespawnInfo)DbEditor.Create(s, typeof(RespawnInfo));
            if (monster != null) row.Monster = monster;
            if (region != null) row.Region = region;
            row.Count = count;
            row.Delay = delay;
            DbEditor.MarkDirty();
            int index = row.Index;
            var saved = DbEditorEndpoints.SaveAndApply(s, c);
            // The upper count lives beside the database (MapSpawns), read on the game thread.
            if (ServerControl.State == EnvironmentState.Running)
                GameThread.Run(() => { MapSpawns.SetCountMax(index, countMax > count ? countMax : 0); return Results.Ok(); }).Wait();
            else MapSpawns.SetCountMax(index, countMax > count ? countMax : 0);
            SEnvir.Log($"[Web Admin] {(rowIndex == null ? "Added" : "Changed")} spawn #{index} on {map.Description}: {row.Monster?.MonsterName} {count}-{countMax}, every {delay} min, {row.Region?.Description}; by {GameThread.Who(c)}");
            return Results.Ok(new { row = index, saved });
        }

        /// <summary>Spawns monsters on the map once (they do not come back): around a cell, or anywhere on the map.</summary>
        private static IResult SpawnOnce(int mapIndex, SpawnOnceRequest body, HttpContext c)
        {
            MapInfo info = SEnvir.MapInfoList.Binding.FirstOrDefault(m => m.Index == mapIndex);
            if (info == null) return GameThread.NotFound("Map");
            MonsterInfo monster = SEnvir.MonsterInfoList.Binding.FirstOrDefault(m => m.Index == body?.Monster);
            if (monster == null) return GameThread.NotFound("Monster");
            if (body.Count < 1 || body.Count > 500) return GameThread.Invalid("count must be 1 to 500");
            Map map = SEnvir.GetMap(info);
            if (map == null) return GameThread.Error(StatusCodes.Status409Conflict, "map_unavailable", "The map could not be loaded.");
            int range = Math.Clamp(body.Range ?? 5, 0, 100);
            bool around = body.X != null && body.Y != null;
            if (around && (body.X < 0 || body.Y < 0 || body.X >= map.Width || body.Y >= map.Height)) return GameThread.Invalid("the cell is outside the map");
            int made = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MonsterObject mob = MonsterObject.GetMonster(monster);
                var at = around ? map.GetRandomLocation(new System.Drawing.Point(body.X.Value, body.Y.Value), range) : map.GetRandomLocation();
                if (at != System.Drawing.Point.Empty && mob.Spawn(map, at)) made++;
            }
            SEnvir.Log($"[Web Admin] Spawned {monster.MonsterName} ×{made} on {info.Description}{(around ? $" around {body.X},{body.Y}" : "")}; by {GameThread.Who(c)}");
            return Results.Ok(new { made });
        }
    }
}
