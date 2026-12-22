using System;
using System.Diagnostics;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>Dashboard figures and server control (replaces the DevExpress SMain window and its buttons).</summary>
    public static class DashboardEndpoints
    {
        public static void Map(IEndpointRouteBuilder app)
        {
            app.MapGet("/api/dashboard", GetDashboard).RequireAuthorization();

            var server = app.MapGroup("/api/server").RequireAuthorization();
            server.MapPost("/start", Start);
            server.MapPost("/stop", Stop);
            server.MapPost("/save", (Delegate)Save); // cast: otherwise bound as a RequestDelegate and the result is dropped
            server.MapPost("/gc", CollectGarbage);
        }

        private static string Who(HttpContext context) =>
            $"{context.User.FindFirstValue(ClaimTypes.Name)} ({context.User.FindFirstValue(ClaimTypes.Role)}, {context.Connection.RemoteIpAddress})";

        private static IResult Conflict(string error, string message) =>
            Results.Json(new { error, message, state = ServerControl.State.ToString().ToLowerInvariant() }, statusCode: StatusCodes.Status409Conflict);

        private static async Task<IResult> GetDashboard()
        {
            EnvironmentState state = ServerControl.State;
            object game = null;
            bool busy = false;

            if (state == EnvironmentState.Running)
            {
                try
                {
                    // One consistent snapshot taken on the game thread.
                    Task<object> snapshot = MainThreadDispatcher.InvokeAsync<object>(() => new
                    {
                        players = SEnvir.Players.Count,
                        connections = SEnvir.Connections.Count,
                        observers = SEnvir.Connections.Count(c => c.Stage == GameStage.Observer),
                        activeObjects = SEnvir.ActiveObjects.Count,
                        objects = SEnvir.Objects.Count,
                        processCount = SEnvir.ProcessObjectCount,
                        loopsPerSecond = SEnvir.LoopCount,
                        connectionDelayMs = SEnvir.ConDelay,
                        saveDelayMs = SEnvir.SaveDelay,
                        saving = SEnvir.Saving,
                        lastSave = SEnvir.LastSaveTime == DateTime.MinValue ? (DateTime?)null : SEnvir.LastSaveTime.ToUniversalTime(),
                        bytesReceived = SEnvir.TotalBytesReceived,
                        bytesSent = SEnvir.TotalBytesSent,
                        downloadBytesPerSecond = SEnvir.DownloadSpeed,
                        uploadBytesPerSecond = SEnvir.UploadSpeed,
                        webHook = new { enabled = Config.WebHookEnabled, sent = WebHook.Sent, failed = WebHook.Failed },
                        emailsSent = EmailService.EMailsSent,
                    });

                    if (await Task.WhenAny(snapshot, Task.Delay(TimeSpan.FromSeconds(2))) == snapshot)
                        game = await snapshot;
                    else
                        busy = true; // game loop did not answer in time: report process figures only
                }
                catch (OperationCanceledException)
                {
                    state = ServerControl.State;
                }
            }

            using Process process = Process.GetCurrentProcess();
            GCMemoryInfo gc = GC.GetGCMemoryInfo();

            return Results.Ok(new
            {
                state = state.ToString().ToLowerInvariant(),
                busy,
                environmentStarted = ServerControl.EnvironmentStartedUtc,
                serverTime = DateTime.UtcNow,
                game,
                process = new
                {
                    started = process.StartTime.ToUniversalTime(),
                    workingSetBytes = process.WorkingSet64,
                    managedHeapBytes = GC.GetTotalMemory(false),
                    gcCommittedBytes = gc.TotalCommittedBytes,
                    gen0 = GC.CollectionCount(0),
                    gen1 = GC.CollectionCount(1),
                    gen2 = GC.CollectionCount(2),
                    threads = process.Threads.Count,
                    cpuSeconds = process.TotalProcessorTime.TotalSeconds,
                },
            });
        }

        private static IResult Start(HttpContext context)
        {
            if (!ServerControl.StartEnvironment())
                return Conflict("not_stopped", "The game environment is not stopped.");

            SEnvir.Log($"[Web Admin] Environment start requested by {Who(context)}");
            return Results.Accepted(value: new { state = ServerControl.State.ToString().ToLowerInvariant() });
        }

        private static IResult Stop(HttpContext context)
        {
            if (!ServerControl.StopEnvironment())
                return Conflict("not_running", "The game environment is not running.");

            SEnvir.Log($"[Web Admin] Environment stop requested by {Who(context)} (players are disconnected and data is saved).");
            return Results.Accepted(value: new { state = ServerControl.State.ToString().ToLowerInvariant() });
        }

        private static async Task<IResult> Save(HttpContext context)
        {
            if (ServerControl.State != EnvironmentState.Running)
                return Conflict("not_running", "The game environment is not running.");

            bool started;
            try
            {
                started = await MainThreadDispatcher.InvokeAsync(SEnvir.SaveNow);
            }
            catch (OperationCanceledException)
            {
                return Conflict("not_running", "The game environment stopped.");
            }

            if (!started)
                return Conflict("already_saving", "A save is already in progress.");

            SEnvir.Log($"[Web Admin] Save requested by {Who(context)}");
            return Results.Accepted(value: new { saving = true });
        }

        private static IResult CollectGarbage(HttpContext context)
        {
            long before = GC.GetTotalMemory(false);
            var watch = Stopwatch.StartNew();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            watch.Stop();
            long after = GC.GetTotalMemory(false);

            SEnvir.Log($"[Web Admin] GC by {Who(context)}: {before / 1048576} MB -> {after / 1048576} MB in {watch.ElapsedMilliseconds} ms");
            return Results.Ok(new { elapsedMs = watch.ElapsedMilliseconds, managedHeapBeforeBytes = before, managedHeapAfterBytes = after });
        }
    }
}
