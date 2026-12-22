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
            g.MapPost("/orphans/scan", (Delegate)((HttpContext c) => GameThread.Run(() => Orphans(OrphanDiagnostic.Scan(), clean: false, c))));
            g.MapPost("/orphans/clean", (CleanRequest body, HttpContext c) =>
            {
                if (body?.Confirm != true) return System.Threading.Tasks.Task.FromResult(GameThread.Invalid("Set confirm to true to mark the orphan rows as temporary."));
                return GameThread.Run(() => Orphans(OrphanDiagnostic.MarkTemporaryOnCleanableOrphans(), clean: true, c));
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
