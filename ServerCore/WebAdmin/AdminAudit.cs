using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// P5-13 item 8: the record of what was done through the web admin. Every request that changes something
    /// (POST, PUT, PATCH, DELETE under /api) is written to Logs/WebAdminAudit-yyyy-MM.jsonl: when, who (account or
    /// master, role, IP), what (method, path, result, time taken) and the "[Web Admin] ..." lines the change wrote to
    /// the system log (what was changed, in words). Request bodies are never stored (they can hold passwords).
    /// Kept for good: the files are only read, never trimmed.
    /// </summary>
    public static class AdminAudit
    {
        public sealed record Entry(DateTime Time, string Who, string Role, string Ip, string Method, string Path, int Status, long Ms, List<string> Details);

        private static readonly object Gate = new object();
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        public static string Folder => Path.Combine(AppContext.BaseDirectory, "Logs");
        private static string FileFor(DateTime time) => Path.Combine(Folder, $"WebAdminAudit-{time:yyyy-MM}.jsonl");

        /// <summary>The middleware: records a changing /api request after it has run.</summary>
        public static async Task Record(HttpContext context, Func<Task> next)
        {
            string method = context.Request.Method;
            bool changes = context.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method)
                           && !context.Request.Path.StartsWithSegments("/api/auth/refresh") // token renewal is no operation
                           && !(context.Request.Path.StartsWithSegments("/api/db") && context.Request.Path.Value.EndsWith("/rows", StringComparison.OrdinalIgnoreCase)); // only reads rows
            if (!changes) { await next(); return; }

            long before = SEnvir.SystemLog.LastSeq;
            var watch = Stopwatch.StartNew();
            try { await next(); }
            finally
            {
                watch.Stop();
                try { Write(context, before, watch.ElapsedMilliseconds); } catch (Exception ex) { SEnvir.Log("[Web Admin] Operation log not written: " + ex.Message); }
            }
        }

        private static void Write(HttpContext context, long before, long ms)
        {
            string role = context.User.FindFirstValue(ClaimTypes.Role) ?? "";
            string name = context.User.FindFirstValue(ClaimTypes.Name) ?? (role.Length == 0 ? "-" : role);
            string ip = context.Connection.RemoteIpAddress?.ToString() ?? "";
            string who = GameThread.Who(context);

            // What the change said about itself: its "[Web Admin] ..." lines naming this admin ("...; by <who>").
            var details = new List<string>();
            foreach (var e in SEnvir.SystemLog.Read(before, 200, out _, out _))
                if (e.Text.StartsWith("[Web Admin]") && e.Text.Contains(who))
                    details.Add(e.Text.Substring("[Web Admin]".Length).Trim());

            var entry = new Entry(DateTime.UtcNow, name, role, ip, context.Request.Method, context.Request.Path + context.Request.QueryString, context.Response.StatusCode, ms, details);
            string line = JsonSerializer.Serialize(entry, Json);
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(FileFor(entry.Time), line + "\n");
            }
        }

        /// <summary>The newest entries first, filtered (text in who/path/details, who, failed only, from/to).</summary>
        public static List<Entry> Read(string q, string who, bool failedOnly, DateTime? from, DateTime? to, int limit, out int scanned)
        {
            scanned = 0;
            var result = new List<Entry>();
            if (!Directory.Exists(Folder)) return result;
            IEnumerable<string> files;
            lock (Gate) files = Directory.GetFiles(Folder, "WebAdminAudit-*.jsonl").OrderByDescending(f => f, StringComparer.Ordinal).ToList();
            foreach (string file in files)
            {
                string[] lines;
                lock (Gate) lines = File.ReadAllLines(file);
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    if (lines[i].Length == 0) continue;
                    Entry e;
                    try { e = JsonSerializer.Deserialize<Entry>(lines[i], Json); } catch { continue; }
                    if (e == null) continue;
                    scanned++;
                    if (to.HasValue && e.Time > to.Value) continue;
                    if (from.HasValue && e.Time < from.Value) return result; // older from here on
                    if (failedOnly && e.Status < 400) continue;
                    if (!string.IsNullOrWhiteSpace(who) && !(e.Who ?? "").Contains(who, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrWhiteSpace(q) && !((e.Path ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                                                          || (e.Who ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                                                          || (e.Ip ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                                                          || (e.Details ?? new List<string>()).Any(d => d.Contains(q, StringComparison.OrdinalIgnoreCase)))) continue;
                    result.Add(e);
                    if (result.Count >= limit) return result;
                }
            }
            return result;
        }

        public static void Map(IEndpointRouteBuilder app)
        {
            app.MapGet("/api/audit", (string q = null, string who = null, bool? failed = null, DateTime? from = null, DateTime? to = null, int? limit = null) =>
            {
                int take = Math.Clamp(limit ?? 200, 1, 2000);
                var items = Read(q, who, failed ?? false, from?.ToUniversalTime(), to?.ToUniversalTime(), take, out int scanned);
                return Results.Ok(new { items, scanned, more = items.Count >= take });
            }).RequireAuthorization();
        }
    }
}
