using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>System and chat logs (replaces SystemLogView / ChatLogView). Clients poll with ?after=lastSeq.</summary>
    public static class LogEndpoints
    {
        public static void Map(IEndpointRouteBuilder app)
        {
            var logs = app.MapGroup("/api/logs").RequireAuthorization();
            logs.MapGet("/system", (long? after, int? limit) => Read(SEnvir.SystemLog, after, limit));
            logs.MapGet("/chat", (long? after, int? limit) => Read(SEnvir.ChatLog, after, limit));
            logs.MapGet("/files", () => Results.Ok(new { files = Files().Select(f => new { name = f.Name, bytes = f.Length, changed = f.LastWriteTimeUtc }).ToList() }));
            logs.MapGet("/files/{name}", (string name, string q, long? before, int? limit) => ReadFile(name, q, before, limit));
        }

        // ---- P9-8: the log files (also from before the last start) ----

        /// <summary>The server's own .txt logs: beside the program, and in the folder it was started in (Errors.txt).</summary>
        private static List<FileInfo> Files() =>
            new[] { AppDomain.CurrentDomain.BaseDirectory, Directory.GetCurrentDirectory() }.Select(Path.GetFullPath).Select(d => d.TrimEnd(Path.DirectorySeparatorChar))
                .Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(d => new DirectoryInfo(d).GetFiles("*.txt"))
                .Where(f => f.Name.Contains("log", StringComparison.OrdinalIgnoreCase) || f.Name.StartsWith("Errors", StringComparison.OrdinalIgnoreCase))
                .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>The newest lines that contain <paramref name="q"/> (every word of it), before line number <paramref name="before"/>.</summary>
        private static IResult ReadFile(string name, string q, long? before, int? limit)
        {
            FileInfo file = Files().FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)); // only names from the list: no paths
            if (file == null) return GameThread.NotFound("File");
            int take = Math.Clamp(limit ?? 300, 1, 1000);
            string[] words = (q ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var kept = new Queue<(long Line, string Text)>();
            long line = 0, matched = 0;
            try
            {
                // The server appends to it meanwhile.
                using var reader = new StreamReader(new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
                while (reader.ReadLine() is string text)
                {
                    line++;
                    if (before != null && line >= before) break;
                    if (!words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
                    matched++;
                    kept.Enqueue((line, text.Length > 4000 ? text[..4000] + "…" : text));
                    if (kept.Count > take) kept.Dequeue();
                }
            }
            catch (IOException ex) { return GameThread.Error(StatusCodes.Status500InternalServerError, "read_failed", "The file could not be read: " + ex.Message); }
            return Results.Ok(new { name = file.Name, more = matched > kept.Count, lines = kept.Select(k => new { line = k.Line, text = k.Text }).ToList() });
        }

        /// <param name="after">Return entries after this sequence; omit or -1 for the newest entries.</param>
        /// <param name="limit">At most this many entries (1–1000, default 200).</param>
        private static IResult Read(LogBuffer buffer, long? after, int? limit)
        {
            int take = limit is null ? 200 : System.Math.Clamp(limit.Value, 1, 1000);
            var entries = buffer.Read(after ?? -1, take, out long last, out long missed);

            // A reader that fell behind gets the oldest retained entries first; `more` says to call again.
            bool more = entries.Count > 0 && entries[^1].Seq < last;

            return Results.Ok(new
            {
                entries = entries.Select(e => new { seq = e.Seq, time = e.Time, text = e.Text }),
                last = entries.Count > 0 ? entries[^1].Seq : (after is null or < 0 ? last : System.Math.Min(after.Value, last)),
                missed,
                more,
            });
        }
    }
}
