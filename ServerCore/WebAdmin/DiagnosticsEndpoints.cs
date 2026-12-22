using System;
using System.Linq;
using Library.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Diagnostics;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Diagnostics (replaces DiagnosticView and OrphanDiagnosticView): per-packet network statistics with an on/off switch and
    /// reset, and the user database orphan scan / clean. Both touch live game state, so they run on the game thread.
    /// </summary>
    public static class DiagnosticsEndpoints
    {
        public record MonitorRequest(bool Enabled);
        public record CleanRequest(bool Confirm);

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/diagnostics").RequireAuthorization();
            g.MapGet("/packets", () => GameThread.Run(Packets));
            g.MapPost("/packets/monitor", (MonitorRequest body, HttpContext c) => GameThread.Run(() =>
            {
                BaseConnection.Monitor = body?.Enabled == true;
                SEnvir.Log($"[Web Admin] Packet monitoring {(BaseConnection.Monitor ? "on" : "off")}; by {GameThread.Who(c)}");
                return Packets();
            }));
            // (Delegate): a lambda taking only HttpContext and returning a Task would bind as a RequestDelegate and drop its result.
            g.MapPost("/packets/reset", (Delegate)((HttpContext c) => GameThread.Run(() =>
            {
                foreach (DiagnosticValue v in BaseConnection.Diagnostics.Values)
                {
                    v.Count = 0; v.TotalSize = 0; v.LargestSize = 0; v.TotalTime = TimeSpan.Zero; v.LargestTime = TimeSpan.Zero;
                }
                SEnvir.Log($"[Web Admin] Packet statistics reset; by {GameThread.Who(c)}");
                return Packets();
            })));
            g.MapGet("/maps", () => GameThread.Run(Maps));
            g.MapPost("/maps/{map:int}/unload", (int map, HttpContext c) => GameThread.Run(() =>
            {
                var info = SEnvir.MapInfoList.Binding.FirstOrDefault(m => m.Index == map);
                if (info == null) return Results.NotFound(new { error = "No such map." });
                Server.Models.Map loaded = SEnvir.LoadedMap(info);
                if (loaded == null) return Results.Conflict(new { error = "The map is not loaded.", reason = "not loaded" });
                if (!SEnvir.CanUnloadMap(loaded, out string reason)) return Results.Conflict(new { error = $"The map cannot be unloaded now: {reason}.", reason });
                SEnvir.UnloadMap(loaded);
                SEnvir.Log($"[Web Admin] Map {info.FileName} unloaded; by {GameThread.Who(c)}");
                return Maps();
            }));
            g.MapPost("/orphans/scan", (Delegate)((HttpContext c) => GameThread.Run(() => Orphans(OrphanDiagnostic.Scan(), clean: false, c))));
            g.MapPost("/orphans/clean", (CleanRequest body, HttpContext c) =>
            {
                if (body?.Confirm != true) return System.Threading.Tasks.Task.FromResult(GameThread.Invalid("Set confirm to true to mark the orphan rows as temporary."));
                return GameThread.Run(() => Orphans(OrphanDiagnostic.MarkTemporaryOnCleanableOrphans(), clean: true, c));
            });
        }

        /// <summary>Decision 10 ④: every map, whether it is loaded (world copy and instance copies), and a rough size of its cell data.</summary>
        private static IResult Maps()
        {
            var process = System.Diagnostics.Process.GetCurrentProcess();
            var items = SEnvir.MapInfoList.Binding.Select(info =>
            {
                var copies = SEnvir.LoadedCopies(info).Select(m => new
                {
                    instance = m.Instance == null ? null : $"{m.Instance.Name}:{m.InstanceSequence}",
                    width = m.Width, height = m.Height, cells = m.WalkableCount, cellObjects = m.CellObjectCount,
                    players = m.Players.Count, npcs = m.NPCs.Count, monsters = m.Objects.Count(o => o.Race == Library.ObjectType.Monster), objects = m.Objects.Count,
                    idleMinutes = m.Players.Count > 0 ? 0 : Math.Round((SEnvir.Now - m.LastPlayer).TotalMinutes, 1),
                    bytes = m.EstimatedBytes(),
                    unloadBlocker = m.Instance != null ? "instance" : SEnvir.CanUnloadMap(m, out string why) ? null : why,
                }).ToList();
                return new { index = info.Index, fileName = info.FileName, description = info.Description, loaded = copies.Count > 0, bytes = copies.Sum(c => c.bytes), copies };
            }).ToList();
            return Results.Ok(new
            {
                lazyLoad = Config.LazyLoadMaps, unloadIdleMinutes = Config.UnloadIdleMapsMinutes,
                totalMaps = items.Count, loadedMaps = items.Count(i => i.loaded), loadedCopies = items.Sum(i => i.copies.Count),
                estimatedBytes = items.Sum(i => i.bytes), managedBytes = GC.GetTotalMemory(false), workingSetBytes = process.WorkingSet64,
                items,
            });
        }

        private static IResult Packets() => Results.Ok(new
        {
            monitor = BaseConnection.Monitor,
            items = BaseConnection.Diagnostics.Values
                .Where(v => v.Count > 0)
                .OrderByDescending(v => v.TotalTime).ThenByDescending(v => v.Count)
                .Select(v => new
                {
                    name = ShortName(v.Name), fullName = v.Name, count = v.Count, totalSize = v.TotalSize, largestSize = v.LargestSize,
                    totalMs = Math.Round(v.TotalTime.TotalMilliseconds, 3), largestMs = Math.Round(v.LargestTime.TotalMilliseconds, 3),
                    averageMs = v.Count == 0 ? 0 : Math.Round(v.TotalTime.TotalMilliseconds / v.Count, 4),
                    averageSize = v.Count == 0 ? 0 : v.TotalSize / v.Count,
                }).ToList(),
        });

        // "Library.Network.ClientPackets.Walk" -> "ClientPackets.Walk"
        private static string ShortName(string fullName)
        {
            string[] parts = (fullName ?? "").Split('.');
            return parts.Length >= 2 ? parts[^2] + "." + parts[^1] : fullName;
        }

        private static IResult Orphans(OrphanDiagnostic.ScanResult result, bool clean, HttpContext c)
        {
            string log = OrphanDiagnostic.FormatLog(result, clean);
            SEnvir.Log($"[Web Admin] Orphan {(clean ? "clean" : "scan")}: {result.TotalRowsScanned} rows, {result.TotalCleanableOrphans} cleanable"
                       + (clean ? $", {result.TotalMarkedTemporary} marked temporary (dropped at the next save)" : "") + $"; by {GameThread.Who(c)}");
            return Results.Ok(new
            {
                clean,
                totalRows = result.TotalRowsScanned,
                cleanable = result.TotalCleanableOrphans,
                marked = result.TotalMarkedTemporary,
                items = result.Results.Select(r => new
                {
                    type = r.ObjectType, parent = r.ParentType, link = r.ParentList, total = r.TotalRows, linked = r.LinkedRows, cleanable = r.CleanableOrphans,
                    alreadyTemporary = r.ExistingTemporaryOrphans, missingParent = r.MissingParent, deletedParent = r.DeletedParent,
                    missingLink = r.MissingParentListLink, marked = r.MarkedTemporary, samples = r.SampleIndices,
                }).ToList(),
                log,
            });
        }
    }
}
