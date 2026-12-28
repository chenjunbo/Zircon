using System;
using System.IO;
using System.Threading.Tasks;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// The server updating itself from the web admin (see <see cref="ServerUpdater"/>): check the configured address, download
    /// and verify the package, then update and restart (players warned, the world saved). A development machine can also
    /// offer its published versions at /server-update/ (<see cref="Config.ServerUpdateServe"/>, with the key if one is set).
    /// </summary>
    public static class ServerUpdateEndpoints
    {
        public record ApplyRequest(int Seconds);

        private static volatile bool _restarting;

        public static string ServeFolder => Path.GetFullPath(PathUtil.Native(string.IsNullOrWhiteSpace(Config.ServerUpdateServeFolder) ? "ServerUpdates" : Config.ServerUpdateServeFolder));

        public static bool InContainer => ServerUpdater.InContainer;

        public static void Map(IEndpointRouteBuilder app)
        {
            // Anonymous (another server fetching), only the two files a published folder holds.
            app.MapGet("/server-update/{file}", (string file, HttpContext c) =>
            {
                if (!Config.ServerUpdateServe) return Results.NotFound();
                if (!string.IsNullOrEmpty(Config.ServerUpdateKey) && c.Request.Headers[ServerUpdater.KeyHeader] != Config.ServerUpdateKey) return Results.StatusCode(403);
                if (file != ServerUpdater.ManifestName && file != ServerUpdater.PackageName) return Results.NotFound();
                string path = Path.Combine(ServeFolder, file);
                if (!File.Exists(path)) return Results.NotFound();
                return Results.File(path, file.EndsWith(".json") ? "application/json" : "application/zip");
            });

            var g = app.MapGroup("/api/server-update").RequireAuthorization();
            g.MapGet("", () => Results.Ok(Status()));
            g.MapPost("/check", async () => { await ServerUpdater.Check(); return Results.Ok(Status()); });
            g.MapPost("/download", (HttpContext c) =>
            {
                SEnvir.Log($"[Web Admin] Server update download; by {GameThread.Who(c)}");
                _ = Task.Run(ServerUpdater.Download); // can take minutes: the page polls the status
                return Results.Ok(Status());
            });
            g.MapPost("/apply", (ApplyRequest body, HttpContext c) => Apply(body, c));
        }

        private static object Status()
        {
            var s = ServerUpdater.Status();
            return new
            {
                s.Current, s.Url, s.Latest, s.NewerAvailable, s.Downloaded, s.Busy, s.Message, s.CheckedAt,
                restarting = _restarting,
                inContainer = InContainer,
                containerCanRestart = ServerUpdater.ContainerCanRestart,
                serve = Config.ServerUpdateServe,
                serveFolder = ServeFolder,
                served = Served(),
                keySet = !string.IsNullOrEmpty(Config.ServerUpdateKey),
            };
        }

        private static object Served()
        {
            try
            {
                string manifest = Path.Combine(ServeFolder, ServerUpdater.ManifestName);
                if (!File.Exists(manifest)) return null;
                var m = System.Text.Json.JsonSerializer.Deserialize<ServerUpdater.Manifest>(File.ReadAllText(manifest));
                return m == null ? null : new { m.Version, m.Size, m.Published };
            }
            catch { return null; }
        }

        private static IResult Apply(ApplyRequest body, HttpContext c)
        {
            if (InContainer && !ServerUpdater.ContainerCanRestart)
                return Results.Conflict(new { error = "container", message = "在 Docker 里更新要设置 restart: unless-stopped 和环境变量 ZIRCON_UPDATE_RESTART=1（见 docker/docker-compose.yml）。" });
            if (!ServerUpdater.ReadyToApply())
                return Results.Conflict(new { error = "not_ready", message = "还没有下载好的新版本。" });
            if (_restarting) return Results.Ok(Status());
            _restarting = true;
            int seconds = Math.Clamp(body?.Seconds ?? 0, 0, 600);
            string version = ServerUpdater.Status().Latest?.Version;
            SEnvir.Log($"[Web Admin] Server update to {version}, restart in {seconds}s; by {GameThread.Who(c)}");

            _ = Task.Run(async () =>
            {
                for (int left = seconds; left > 0; left--)
                {
                    if (left == seconds || left % 60 == 0 || left == 30 || left <= 10)
                    {
                        int now = left;
                        await GameThread.Run(() => { Warn($"服务器将在 {now} 秒后更新重启，请找安全的地方下线。"); return Results.Ok(); });
                    }
                    await Task.Delay(1000);
                }
                await GameThread.Run(() => { Warn("服务器正在更新重启，稍后再登录。"); return Results.Ok(); });
                await Task.Delay(1000);
                ServerUpdater.ApplyOnExit = true;
                ServerControl.RequestShutdown();
            });
            return Results.Ok(Status());
        }

        private static void Warn(string text)
        {
            foreach (SConnection con in SEnvir.Connections)
                if (con.Stage == GameStage.Game || con.Stage == GameStage.Observer)
                    con.ReceiveChat(text, MessageType.Announcement);
        }
    }
}
