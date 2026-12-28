using System;
using System.Threading;
using System.Threading.Tasks;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// P9-2: stop or restart the game world after a countdown. Everyone in the game is told when it starts, at round
    /// times on the way and when it is called off. The stop is the ordinary one (players disconnected, data saved);
    /// the web admin itself keeps running. Not kept across a restart of the program.
    /// </summary>
    public static class ShutdownTimer
    {
        public sealed record Request(int? Seconds, bool? Restart, string Reason);

        private sealed class Plan
        {
            public DateTime At; public bool Restart; public string Reason, Who; public int LastTold; public bool Stopping; public DateTime GiveUp;
        }

        public const int MinSeconds = 5, MaxSeconds = 24 * 3600, MaxReason = 100;

        private static readonly object Gate = new();
        private static Plan _plan;
        private static Timer _timer;
        private static int _ticking;

        public static void Map(IEndpointRouteBuilder app)
        {
            _timer ??= new Timer(_ => Tick(), null, 500, 500);
            var g = app.MapGroup("/api/server/countdown").RequireAuthorization();
            g.MapGet("", () => { lock (Gate) return Results.Ok(View()); });
            g.MapPost("", (Request body, HttpContext c) => Begin(body, c));
            g.MapDelete("", (HttpContext c) => Cancel(c));
        }

        private static object View() => _plan == null ? new { active = false } : new
        {
            active = true, restart = _plan.Restart, reason = _plan.Reason, stopping = _plan.Stopping,
            at = _plan.At, secondsLeft = Math.Max(0, (int)Math.Ceiling((_plan.At - DateTime.UtcNow).TotalSeconds)),
        };

        private static IResult Begin(Request body, HttpContext context)
        {
            int seconds = body?.Seconds ?? 0;
            if (seconds < MinSeconds || seconds > MaxSeconds) return GameThread.Invalid($"The countdown must be {MinSeconds}–{MaxSeconds} seconds.");
            string reason = GameThread.OneLine(body.Reason)?.Trim() ?? "";
            if (reason.Length > MaxReason) return GameThread.Invalid($"The reason may have at most {MaxReason} characters.");
            if (ServerControl.State != EnvironmentState.Running) return GameThread.Stopped();
            lock (Gate)
            {
                if (_plan != null) return GameThread.Error(StatusCodes.Status409Conflict, "countdown_running", "A countdown is already running.");
                _plan = new Plan { At = DateTime.UtcNow.AddSeconds(seconds), Restart = body.Restart ?? false, Reason = reason, Who = GameThread.Who(context), LastTold = seconds };
                Tell(Text(_plan, seconds));
                SEnvir.Log($"[Web Admin] {(_plan.Restart ? "Restart" : "Stop")} in {seconds} s{(reason.Length > 0 ? $" ({reason})" : "")}; by {_plan.Who}");
                return Results.Ok(View());
            }
        }

        private static IResult Cancel(HttpContext context)
        {
            lock (Gate)
            {
                if (_plan == null) return GameThread.Error(StatusCodes.Status409Conflict, "no_countdown", "No countdown is running.");
                if (_plan.Stopping) return GameThread.Error(StatusCodes.Status409Conflict, "stopping", "The world is already stopping.");
                Tell(_plan.Restart ? "服务器重启已取消。" : "服务器停机已取消。");
                _plan = null;
            }
            SEnvir.Log($"[Web Admin] Countdown called off; by {GameThread.Who(context)}");
            return Results.NoContent();
        }

        private static string Text(Plan p, int seconds)
        {
            string left = seconds >= 3600 && seconds % 3600 == 0 ? $"{seconds / 3600} 小时" : seconds >= 60 && seconds % 60 == 0 ? $"{seconds / 60} 分钟"
                : seconds > 60 ? $"{seconds / 60} 分 {seconds % 60} 秒" : $"{seconds} 秒";
            return $"服务器将在 {left}后{(p.Restart ? "重启" : "停机")}{(p.Reason.Length > 0 ? $"：{p.Reason}" : "")}，请提前下线。";
        }

        private static void Tell(string text)
        {
            if (!MainThreadDispatcher.IsRunning) return;
            try
            {
                _ = MainThreadDispatcher.InvokeAsync(() =>
                {
                    foreach (SConnection con in SEnvir.Connections)
                        if (con.Stage == GameStage.Game || con.Stage == GameStage.Observer) con.ReceiveChat(text, MessageType.Announcement);
                    return 0;
                }).ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
            catch (InvalidOperationException) { } // the world stopped just now
        }

        private static void Tick()
        {
            if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
            try
            {
                lock (Gate)
                {
                    if (_plan == null) return;
                    if (_plan.Stopping)
                    {
                        if (ServerControl.State == EnvironmentState.Stopped)
                        {
                            bool started = ServerControl.StartEnvironment();
                            SEnvir.Log(started ? "[Countdown] The world is stopped; starting it again." : "[Countdown] The world could not be started again.");
                            _plan = null;
                        }
                        else if (DateTime.UtcNow > _plan.GiveUp)
                        {
                            SEnvir.Log("[Countdown] The world did not stop within 10 minutes; it is not started again.");
                            _plan = null;
                        }
                        return;
                    }
                    if (ServerControl.State != EnvironmentState.Running)
                    {
                        SEnvir.Log("[Countdown] The world was stopped another way; the countdown ends.");
                        _plan = null;
                        return;
                    }
                    int left = (int)Math.Ceiling((_plan.At - DateTime.UtcNow).TotalSeconds);
                    if (left <= 0)
                    {
                        if (!ServerControl.StopEnvironment()) return; // tried again at the next tick
                        SEnvir.Log($"[Countdown] Time is up: the world is stopping{(_plan.Restart ? " and will start again" : "")}; set by {_plan.Who}");
                        if (_plan.Restart) { _plan.Stopping = true; _plan.GiveUp = DateTime.UtcNow.AddMinutes(10); }
                        else _plan = null;
                        return;
                    }
                    int mark = CountdownMarks.Due(left, _plan.LastTold);
                    if (mark > 0) { _plan.LastTold = mark; Tell(Text(_plan, mark)); }
                }
            }
            catch (Exception ex) { SEnvir.Log("[Countdown] " + ex.Message); }
            finally { Interlocked.Exchange(ref _ticking, 0); }
        }
    }
}
