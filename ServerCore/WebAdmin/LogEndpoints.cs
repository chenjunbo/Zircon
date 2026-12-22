using System.Linq;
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
