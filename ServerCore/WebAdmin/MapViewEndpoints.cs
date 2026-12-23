using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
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
    /// Map view for the web admin (replaces the WinForms MapViewer): the walkable grid of a map file and the cells of its
    /// regions (<see cref="MapRegion"/>), which can be repainted. Regions are edited in the content editor session
    /// (<see cref="DbEditor"/>) like any other edit: they reach System.db when the editor is saved.
    /// Cell sets travel as base64 bit sets: bit i (byte i / 8, bit i % 8, least significant first) is cell (i % width, i / width).
    /// </summary>
    public static class MapViewEndpoints
    {
        public record RegionCellsRequest(string Cells);

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/mapview").RequireAuthorization();
            g.MapGet("/{map:int}", (int map) => Run(s => Grid(s, map)));
            g.MapGet("/region/{region:int}", (int region) => Run(s => GetRegion(s, region)));
            // What is on the map in the running game (P1-24: shows hot-applied spawns). Read on the game thread; no loading.
            g.MapGet("/{map:int}/live", (int map) => GameThread.Run(() => Live(map)));
            g.MapGet("/{map:int}/cell/{x:int}/{y:int}", (int map, int x, int y) => GameThread.Run(() => CellMarks(map, x, y)));
            g.MapPut("/region/{region:int}", (int region, RegionCellsRequest body, HttpContext c) => Run(s => PutRegion(s, region, body, c)));
            // The map drawn with the client's art (Config.WebAdminClientPath), as a PNG under the walkable grid.
            g.MapGet("/{map:int}/art", (int map, int? cellPx, bool? objects) => Art(map, cellPx ?? 0, objects == true));
        }

        private static async Task<IResult> Art(int map, int cellPx, bool objects)
        {
            string fileName = await Task.Run(() => DbEditor.Run(s => (DbEditor.Find(s, typeof(MapInfo), map) as MapInfo)?.FileName));
            if (fileName == null) return GameThread.NotFound("Map");
            string why = MapArt.Unavailable(fileName);
            if (why != null)
                return GameThread.Error(StatusCodes.Status404NotFound, why, why switch
                {
                    "no_client_path" => "Set WebAdminClientPath (the game client's folder) in the settings to see the map art.",
                    "no_map_art" => "The client folder has no Data/Map Data folder.",
                    _ => "Neither the client nor the server has this map's .map file.",
                });
            try
            {
                byte[] png = await Task.Run(() => MapArt.Render(fileName, cellPx, objects, out _, out _, out _));
                return Results.File(png, "image/png");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                return GameThread.Error(StatusCodes.Status422UnprocessableEntity, "bad_map", ex.Message);
            }
        }

        private static Task<IResult> Run(Func<Session, IResult> work) => Task.Run(() => DbEditor.Run(work));

        // Map files are large (14 bytes a cell) and do not change while the server runs: keep the last few grids.
        private static readonly ConcurrentDictionary<string, (DateTime Written, MapGrid Grid)> Cache = new();
        private const int CacheSize = 8;

        public static MapGrid LoadGrid(string fileName)
        {
            string path = MapGrid.SourcePath(fileName ?? "");
            if (path == null) return null;
            DateTime written = File.GetLastWriteTimeUtc(path);
            if (Cache.TryGetValue(path, out var hit) && hit.Written == written) return hit.Grid;
            MapGrid grid = MapGrid.Load(fileName);
            if (Cache.Count >= CacheSize) Cache.Clear();
            Cache[path] = (written, grid);
            return grid;
        }

        private static string Bits(BitArray bits)
        {
            var bytes = new byte[(bits.Length + 7) / 8];
            bits.CopyTo(bytes, 0);
            return Convert.ToBase64String(bytes);
        }

        private static IResult MissingFile(MapInfo info) => GameThread.Error(StatusCodes.Status404NotFound, "map_file_missing",
            $"Neither {info.FileName}.map nor {info.FileName}.cmap was found in the map folder ({Config.MapPath}).");

        private static object RegionSummary(MapRegion r) => new { index = r.Index, label = DbEditor.Label(r), description = r.Description, type = r.RegionType.ToString(), size = r.Size };

        private static IResult Live(int mapIndex)
        {
            MapInfo info = SEnvir.MapInfoList?.Binding.FirstOrDefault(m => m.Index == mapIndex);
            if (info == null) return GameThread.NotFound("Map");
            Server.Models.Map map = SEnvir.LoadedMap(info);
            if (map == null) return Results.Ok(new { loaded = false });
            return Results.Ok(new
            {
                loaded = true,
                monsters = map.Objects.OfType<Server.Models.MonsterObject>().Where(m => !m.Dead).Select(m => new
                {
                    name = m.MonsterInfo?.MonsterName, x = m.CurrentLocation.X, y = m.CurrentLocation.Y,
                    spawn = m.SpawnInfo?.Info.Index, region = m.SpawnInfo?.Info.Region?.Index,
                }).ToList(),
                npcs = map.NPCs.Select(n => new { name = n.NPCInfo?.NPCName, x = n.CurrentLocation.X, y = n.CurrentLocation.Y }).ToList(),
                players = map.Players.Select(p => new { name = p.Name, x = p.CurrentLocation.X, y = p.CurrentLocation.Y }).ToList(),
            });
        }

        /// <summary>What the running game has marked on one cell of the world copy of a map: teleport sources, quest areas, safe zone, area regions.</summary>
        private static IResult CellMarks(int mapIndex, int x, int y)
        {
            MapInfo info = SEnvir.MapInfoList?.Binding.FirstOrDefault(m => m.Index == mapIndex);
            if (info == null) return GameThread.NotFound("Map");
            Server.Models.Map map = SEnvir.LoadedMap(info);
            if (map == null) return Results.Ok(new { loaded = false });
            if (!map.IsWalkable(x, y)) return Results.Ok(new { loaded = true, walkable = false });
            Server.Models.Cell cell = map.PeekCell(x, y); // looking does not make the cell (decision 10 ②); a cell never used has no marks
            if (cell == null) return Results.Ok(new { loaded = true, walkable = true, movements = new List<int>(), questTasks = new List<int>(), safeZone = (int?)null, regions = new List<int>(), objects = (object)null });
            return Results.Ok(new
            {
                loaded = true,
                walkable = true,
                movements = cell.Movements?.Select(m => m.Index).ToList() ?? new List<int>(),
                questTasks = cell.QuestTasks?.Select(t => t.Index).ToList() ?? new List<int>(),
                safeZone = cell.SafeZone?.Index,
                regions = cell.Regions.Select(r => r.Index).ToList(),
                objects = cell.Objects?.Select(o => new { type = o.Race.ToString(), name = o.Name }).ToList(),
            });
        }

        private static IResult Grid(Session s, int mapIndex)
        {
            if (DbEditor.Find(s, typeof(MapInfo), mapIndex) is not MapInfo info) return GameThread.NotFound("Map");
            MapGrid grid;
            try { grid = LoadGrid(info.FileName); }
            catch (InvalidDataException ex) { return GameThread.Error(StatusCodes.Status422UnprocessableEntity, "map_file_invalid", ex.Message); }
            if (grid == null) return MissingFile(info);
            return Results.Ok(new
            {
                map = new { index = info.Index, label = DbEditor.Label(info), fileName = info.FileName },
                art = MapArt.Unavailable(info.FileName), // null: the map can be drawn with the client's art (/art)
                width = grid.Width,
                height = grid.Height,
                walkable = Bits(grid.Walkable),
                regions = info.Regions.OrderBy(r => r.Index).Select(RegionSummary).ToList(),
            });
        }

        private static IResult WithRegion(Session s, int regionIndex, Func<MapRegion, MapGrid, IResult> work)
        {
            if (DbEditor.Find(s, typeof(MapRegion), regionIndex) is not MapRegion region) return GameThread.NotFound("Region");
            if (region.Map == null) return GameThread.Error(StatusCodes.Status409Conflict, "region_no_map", "This region is not attached to a map.");
            MapGrid grid;
            try { grid = LoadGrid(region.Map.FileName); }
            catch (InvalidDataException ex) { return GameThread.Error(StatusCodes.Status422UnprocessableEntity, "map_file_invalid", ex.Message); }
            return grid == null ? MissingFile(region.Map) : work(region, grid);
        }

        private static IResult GetRegion(Session s, int regionIndex) => WithRegion(s, regionIndex, (region, grid) =>
        {
            var cells = new BitArray(grid.Width * grid.Height);
            int outside = 0;
            foreach (Point p in region.GetPoints(grid.Width))
                if (p.X >= 0 && p.Y >= 0 && p.X < grid.Width && p.Y < grid.Height) cells[p.Y * grid.Width + p.X] = true;
                else outside++;
            return Results.Ok(new
            {
                region = RegionSummary(region),
                map = new { index = region.Map.Index, label = DbEditor.Label(region.Map) },
                width = grid.Width,
                height = grid.Height,
                cells = Bits(cells),
                outside, // stored points that fall outside the current map file (dropped if the region is saved here)
            });
        });

        private static IResult PutRegion(Session s, int regionIndex, RegionCellsRequest body, HttpContext c) => WithRegion(s, regionIndex, (region, grid) =>
        {
            byte[] bytes;
            try { bytes = Convert.FromBase64String(body?.Cells ?? ""); }
            catch (FormatException) { return GameThread.Invalid("cells must be base64."); }
            int total = grid.Width * grid.Height;
            if (bytes.Length != (total + 7) / 8) return GameThread.Invalid($"cells must hold {total} bits ({(total + 7) / 8} bytes) for this {grid.Width}x{grid.Height} map.");

            var selection = new List<Point>();
            for (int i = 0; i < total; i++)
                if ((bytes[i >> 3] >> (i & 7) & 1) != 0) selection.Add(new Point(i % grid.Width, i / grid.Width));

            // Same storage rule as the old MapViewer: a bit set over the whole map once the selection is dense enough,
            // otherwise a point list (smaller for small regions).
            if (selection.Count * 8 * 8 > total)
            {
                var bits = new BitArray(total);
                foreach (Point p in selection) bits[p.Y * grid.Width + p.X] = true;
                region.BitRegion = bits;
                region.PointRegion = null;
            }
            else
            {
                region.PointRegion = selection.ToArray();
                region.BitRegion = null;
            }
            region.Size = selection.Count;
            DbEditor.MarkDirty();
            SEnvir.Log($"[Web Admin] Region {DbEditor.Label(region)} #{region.Index} repainted: {selection.Count} cells; by {GameThread.Who(c)}");
            return Results.Ok(new { region = RegionSummary(region), status = DbEditorEndpoints.Status() });
        });
    }
}
