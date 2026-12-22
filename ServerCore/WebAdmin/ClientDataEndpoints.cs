using System;
using System.IO;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// P1-23: the client data package (see <see cref="ClientDataPackage"/>), built from the saved System.db and kept in
    /// Database/ClientData until System.db or the package rules change.
    /// <para>Clients download it without signing in: <c>GET /client-data/manifest.json</c> and <c>GET /client-data/System.db</c>
    /// (ETag is the SHA-256, so an unchanged file answers 304). It holds only what every client already gets.</para>
    /// </summary>
    public static class ClientDataEndpoints
    {
        public static string Folder => Path.Combine(DatabaseEncryption.DefaultRoot, "ClientData");

        private static readonly object CacheLock = new();
        private static (DateTime Written, long Length, ClientDataPackage.Manifest Manifest) _cache;

        public static void Map(IEndpointRouteBuilder app)
        {
            app.MapGet("/client-data/manifest.json", (Delegate)((HttpContext c) => ServeManifest(c)));
            app.MapGet("/client-data/System.db", (Delegate)((HttpContext c) => ServeFile(c)));

            var g = app.MapGroup("/api/clientdata").RequireAuthorization();
            g.MapGet("", () => Status(false));
            g.MapPost("/build", (Delegate)((HttpContext c) => { var r = Status(true); SEnvir.Log($"[Web Admin] Client data package rebuilt; by {GameThread.Who(c)}"); return r; }));
        }

        /// <summary>The package for the current System.db, built first when missing or out of date. Null without System.db.</summary>
        public static ClientDataPackage.Manifest Current(bool force = false) => DbEditor.Locked(() =>
        {
            string db = SyncEndpoints.SystemDbPath;
            if (!File.Exists(db)) return null;
            var info = new FileInfo(db);
            lock (CacheLock)
            {
                if (!force && _cache.Manifest != null && _cache.Written == info.LastWriteTimeUtc && _cache.Length == info.Length
                    && File.Exists(Path.Combine(Folder, "System.db")))
                    return _cache.Manifest;

                var manifest = force ? null : ClientDataPackage.ReadManifest(Folder);
                bool valid = manifest != null && manifest.Profile == ClientDataPackage.Profile && manifest.FormatVersion == ClientDataPackage.FormatVersion
                    && manifest.SourceSha256 == ClientDataPackage.Hash(File.ReadAllBytes(db)) && File.Exists(Path.Combine(Folder, "System.db"))
                    && new FileInfo(Path.Combine(Folder, "System.db")).Length == manifest.Size;
                if (!valid)
                {
                    manifest = ClientDataPackage.Build(db, Folder);
                    SEnvir.Log($"[Client Data] Package built for data version {manifest.DataVersion}: {manifest.SourceSize / 1024} KB → {manifest.Size / 1024} KB (profile {manifest.Profile})");
                }
                _cache = (info.LastWriteTimeUtc, info.Length, manifest);
                return manifest;
            }
        });

        private static IResult Status(bool force)
        {
            try
            {
                var m = Current(force);
                return m == null ? GameThread.Error(StatusCodes.Status404NotFound, "no_system_db", "There is no System.db.") : Results.Ok(new { manifest = m, folder = Folder });
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException)
            {
                return GameThread.Error(StatusCodes.Status500InternalServerError, "build_failed", ex.Message);
            }
        }

        private static bool NotModified(HttpContext c, string etag)
        {
            c.Response.Headers.ETag = etag;
            c.Response.Headers.CacheControl = "no-cache";
            return c.Request.Headers.IfNoneMatch.ToString() == etag;
        }

        private static IResult ServeManifest(HttpContext c)
        {
            var m = Current();
            if (m == null) return Results.NotFound();
            if (NotModified(c, $"\"{m.Sha256}\"")) return Results.StatusCode(StatusCodes.Status304NotModified);
            return Results.Text(JsonSerializer.Serialize(m, ClientDataPackage.Json), "application/json");
        }

        private static IResult ServeFile(HttpContext c)
        {
            var m = Current();
            if (m == null) return Results.NotFound();
            if (NotModified(c, $"\"{m.Sha256}\"")) return Results.StatusCode(StatusCodes.Status304NotModified);
            // Read into memory: a rebuild may replace the file while a slow client is still downloading.
            byte[] bytes = DbEditor.Locked(() => File.ReadAllBytes(Path.Combine(Folder, "System.db")));
            return Results.File(bytes, "application/octet-stream", "System.db");
        }
    }
}
