using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// System.db distribution (replaces SyncForm and ConfigView's "sync local"): push the saved System.db to another server's
    /// web server (<c>?Type=SystemDBSync</c>, needs AllowSystemDBSync and the same SyncKey there), or copy it into the client
    /// folder. The target address and key come from the configuration only, never from the request.
    /// </summary>
    public static class SyncEndpoints
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };

        public static string SystemDbPath => Path.Combine(DatabaseEncryption.DefaultRoot, "System.db");

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/sync").RequireAuthorization();
            g.MapGet("", () => Results.Ok(Status()));
            g.MapPost("/local", (Delegate)((HttpContext c) => Local(c)));
            g.MapPost("/remote", (Delegate)((HttpContext c) => Remote(c)));
        }

        private static string ClientPath => Library.PathUtil.Native(Config.ClientPath);

        public static object Status()
        {
            var file = new FileInfo(SystemDbPath);
            string clientData = string.IsNullOrWhiteSpace(Config.ClientPath) ? null : Path.Combine(ClientPath, "Data");
            return new
            {
                systemDb = file.Exists ? new { size = file.Length, modified = file.LastWriteTimeUtc } : null,
                editorDirty = DbEditor.Dirty,
                clientPath = Config.ClientPath,
                clientPathExists = !string.IsNullOrWhiteSpace(Config.ClientPath) && Directory.Exists(ClientPath),
                clientCopy = clientData != null && File.Exists(Path.Combine(clientData, "System.db"))
                    ? new { modified = File.GetLastWriteTimeUtc(Path.Combine(clientData, "System.db")) } : null,
                remote = Config.SyncRemotePreffix,
                keyUsable = Config.IsSyncKeyUsable(),
                receiveEnabled = Config.AllowSystemDBSync && Config.EnableWebServer,
            };
        }

        private static IResult NotReady(string error, string message) => GameThread.Error(StatusCodes.Status409Conflict, error, message);

        private static IResult CheckSource()
        {
            if (DbEditor.Dirty) return NotReady("editor_unsaved", "The game data editor has unsaved changes; save or discard them first.");
            if (!File.Exists(SystemDbPath)) return NotReady("no_system_db", "Database/System.db was not found.");
            return null;
        }

        private static byte[] ReadSystemDb()
        {
            // Shared read: the editor or the world may hold the file open.
            using var stream = new FileStream(SystemDbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        private static IResult Local(HttpContext c)
        {
            if (CheckSource() is IResult notReady) return notReady;
            if (string.IsNullOrWhiteSpace(Config.ClientPath) || !Directory.Exists(ClientPath))
                return NotReady("no_client_path", "Set [System] ClientPath to the client folder first.");

            string dataPath = Path.Combine(ClientPath, "Data");
            Directory.CreateDirectory(dataPath);
            string target = Path.Combine(dataPath, "System.db");
            string temp = target + ".tmp";
            File.WriteAllBytes(temp, ReadSystemDb());
            File.Move(temp, target, overwrite: true);
            SEnvir.Log($"[Web Admin] System.db copied to the client folder ({target}); by {GameThread.Who(c)}");
            return Results.Ok(new { target, status = Status() });
        }

        private static async Task<IResult> Remote(HttpContext c)
        {
            if (CheckSource() is IResult notReady) return notReady;
            if (!Uri.TryCreate(Config.SyncRemotePreffix, UriKind.Absolute, out Uri remote) || (remote.Scheme != Uri.UriSchemeHttp && remote.Scheme != Uri.UriSchemeHttps))
                return NotReady("bad_remote", "[Network] SyncRemotePreffix must be an http:// or https:// address ending in /Command/.");
            if (!Config.IsSyncKeyUsable())
                return NotReady("weak_sync_key", $"Set [System] SyncKey to a private value of at least {Config.MinSyncKeyLength} characters (the same on both servers).");

            byte[] data = ReadSystemDb();
            string url = $"{Config.SyncRemotePreffix}?Type={WebServer.SystemDBSyncCommand}&Key={Uri.EscapeDataString(Config.SyncKey)}";
            string target = remote.GetLeftPart(UriPartial.Path); // logged without the key
            try
            {
                using var response = await Http.PostAsync(url, new ByteArrayContent(data));
                if (!response.IsSuccessStatusCode)
                {
                    SEnvir.Log($"[Web Admin] System.db push to {target} refused: HTTP {(int)response.StatusCode}; by {GameThread.Who(c)}");
                    return GameThread.Error(StatusCodes.Status502BadGateway, "remote_refused",
                        $"The remote server answered HTTP {(int)response.StatusCode} (check AllowSystemDBSync and SyncKey there).");
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                SEnvir.Log($"[Web Admin] System.db push to {target} failed: {ex.Message}; by {GameThread.Who(c)}");
                return GameThread.Error(StatusCodes.Status502BadGateway, "remote_unreachable", "Could not reach the remote server: " + ex.Message);
            }
            SEnvir.Log($"[Web Admin] System.db ({data.Length} bytes) pushed to {target}; by {GameThread.Who(c)}");
            return Results.Ok(new { bytes = data.Length, target, status = Status() });
        }
    }
}
