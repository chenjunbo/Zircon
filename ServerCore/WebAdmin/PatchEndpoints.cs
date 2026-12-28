using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Decision 17 ②: the Launcher's patch from the web admin. The clean client lives on the server
    /// (<see cref="Config.PatchClientFolder"/>); files can be uploaded into it one at a time, the patch is built with
    /// <see cref="PatchBuilder"/> into <see cref="Config.PatchOutputFolder"/> in the background, and with
    /// <see cref="Config.PatchServeHttp"/> the output is served without signing in at <c>/patch/</c> (the Launcher's Host).
    /// </summary>
    public static class PatchEndpoints
    {
        private const long MaxUpload = 2L * 1024 * 1024 * 1024; // one client file (the biggest .Zl libraries are a few hundred MB)

        private static readonly object JobLock = new();
        private static Job _job, _last;

        private sealed class Job
        {
            public DateTime Started { get; init; }
            public DateTime? Finished { get; set; }
            public string Step { get; set; } = "";
            public string By { get; init; }
            public PatchBuilder.Result Result { get; set; }
            public string Error { get; set; }
            public List<object> Platforms { get; } = new();
            public bool PlatformsChanged { get; set; }
            public int? Told { get; set; } // players in the game who were told about it
        }

        public record DeleteRequest(string Path);

        public static string ClientFolder => string.IsNullOrWhiteSpace(Config.PatchClientFolder) ? null : Path.GetFullPath(PathUtil.Native(Config.PatchClientFolder));
        public static string OutputFolder => Path.GetFullPath(PathUtil.Native(string.IsNullOrWhiteSpace(Config.PatchOutputFolder) ? @".\Patch\" : Config.PatchOutputFolder));

        public static void Map(IEndpointRouteBuilder app)
        {
            // Anonymous, for Launchers: only the files of the output folder itself (PList.Bin and name-with-dashes.gz).
            app.MapGet("/patch/{file}", (string file) => Serve(OutputFolder, file));
            // Other systems' patches (PatchPlatformFolders): /patch/mac-arm64/PList.Bin and so on.
            app.MapGet("/patch/{platform}/{file}", (string platform, string file) =>
            {
                var match = Config.PatchPlatforms().FirstOrDefault(p => p.Name == platform);
                if (match.Name == null) return Results.NotFound();
                // Shared game files are compressed once, in the main patch (see the build): served from there.
                IResult own = Serve(PlatformOutput(match.Name), file);
                return own is Microsoft.AspNetCore.Http.HttpResults.NotFound ? Serve(OutputFolder, file) : own;
            });

            // P8-6 optional packs (ServerCore --build-pack): /patch/packs/hd-ui/PList.Bin and so on.
            app.MapGet("/patch/" + PatchBuilder.PacksFolder + "/{pack}/{file}", (string pack, string file) =>
                PatchBuilder.OptionalPacks.Contains(pack) ? Serve(Path.Combine(OutputFolder, PatchBuilder.PacksFolder, pack), file) : Results.NotFound());
            // The same packs under a system's folder (/patch/osx-arm64/packs/hd-ui/...): a Mac launcher whose patch site is its
            // own folder finds them there too (the art is the same for every system).
            app.MapGet("/patch/{platform}/" + PatchBuilder.PacksFolder + "/{pack}/{file}", (string platform, string pack, string file) =>
                Config.PatchPlatforms().Any(p => p.Name == platform) && PatchBuilder.OptionalPacks.Contains(pack)
                    ? Serve(Path.Combine(OutputFolder, PatchBuilder.PacksFolder, pack), file) : Results.NotFound());

            var g = app.MapGroup("/api/patch").RequireAuthorization();
            g.MapGet("", Status);
            g.MapGet("/files", (string q) => Files(q));
            g.MapPut("/files", (Delegate)(async (HttpContext c) => await Upload(c)));
            g.MapPost("/files/delete", (DeleteRequest body, HttpContext c) => Delete(body, c));
            g.MapPost("/build", (Delegate)((HttpContext c) => Build(c)));
            g.MapPost("/notify", (Delegate)((HttpContext c) => GameThread.Run(() => // P9-13
            {
                var (must, others) = ClientUpdateNotice.Send(everyone: true);
                SEnvir.Log($"[Web Admin] New client announced to {must + others} players; by {GameThread.Who(c)}");
                return Results.Ok(new { told = must + others, outdated = must });
            })));
        }

        /// <summary>Where a system's patch is written: (output folder)\(name).</summary>
        public static string PlatformOutput(string name) => Path.Combine(OutputFolder, name);

        private static IResult Serve(string folder, string file)
        {
            if (!Config.PatchServeHttp) return Results.NotFound();
            if (string.IsNullOrEmpty(file) || file.Contains('/') || file.Contains('\\') || file.Contains("..") || file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                return Results.NotFound();
            string path = Path.Combine(folder, file);
            if (!File.Exists(path)) return Results.NotFound();
            return Results.File(path, "application/octet-stream", enableRangeProcessing: true);
        }

        /// <summary>A system's patch files: the shared folders of the main client, then that system's own folder.</summary>
        public static System.Collections.Generic.Dictionary<string, string> PlatformSources(string folder) =>
            PatchBuilder.PlatformSources(ClientFolder, (Config.PatchSharedFolders ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), folder);

        private static bool Busy() { lock (JobLock) return _job != null; }
        private static IResult BusyError() => GameThread.Error(StatusCodes.Status409Conflict, "busy", "A patch is being built; try again when it is done.");

        private static IResult Status()
        {
            string client = ClientFolder, output = OutputFolder;
            List<PatchFile> list = null;
            DateTime? listWritten = null;
            try
            {
                list = PatchBuilder.ReadList(Path.Combine(output, PatchBuilder.ListFileName));
                if (list != null) listWritten = DateTime.SpecifyKind(File.GetLastWriteTimeUtc(Path.Combine(output, PatchBuilder.ListFileName)), DateTimeKind.Utc);
            }
            catch (Exception) { list = null; }

            Job job, last;
            lock (JobLock) { job = _job; last = _last; }
            return Results.Ok(new
            {
                clientFolder = client, clientExists = client != null && Directory.Exists(client),
                clientFiles = client != null && Directory.Exists(client) ? Directory.EnumerateFiles(client, "*", SearchOption.AllDirectories).Count() : 0,
                outputFolder = output, serveHttp = Config.PatchServeHttp, httpPort = Config.PatchHttpPort,
                platforms = Config.PatchPlatforms().Select(pl =>
                {
                    List<PatchFile> pList = null;
                    try { pList = PatchBuilder.ReadList(Path.Combine(PlatformOutput(pl.Name), PatchBuilder.ListFileName)); } catch (Exception) { }
                    return new { name = pl.Name, folder = pl.Folder, exists = Directory.Exists(pl.Folder),
                        files = pList?.Count, compressedBytes = pList?.Sum(f => f.CompressedLength), url = "/patch/" + pl.Name + "/" };
                }).ToList(),
                list = list == null ? null : new { files = list.Count, compressedBytes = list.Sum(f => f.CompressedLength), written = listWritten },
                running = job == null ? null : new { started = job.Started, step = job.Step, by = job.By },
                last = last == null ? null : new
                {
                    started = last.Started, finished = last.Finished, by = last.By, error = last.Error,
                    files = last.Result?.Files, changed = last.Result?.Changed, removed = last.Result?.Removed, ignored = last.Result?.Ignored,
                    changedBytes = last.Result?.ChangedBytes, told = last.Told, platforms = last.Platforms, seconds = last.Result == null ? (double?)null : Math.Round(last.Result.Elapsed.TotalSeconds, 1),
                },
            });
        }

        private static IResult Files(string q)
        {
            string client = ClientFolder;
            if (client == null || !Directory.Exists(client)) return GameThread.Error(StatusCodes.Status409Conflict, "no_client", "Set [Patch] PatchClientFolder to an existing folder first.");
            var all = Directory.EnumerateFiles(client, "*", SearchOption.AllDirectories)
                .Select(p => (Name: PatchBuilder.RelativeName(client, p), Info: new FileInfo(p)))
                .Where(f => string.IsNullOrEmpty(q) || f.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(new
            {
                total = all.Count,
                items = all.Take(500).Select(f => new { name = f.Name, size = f.Info.Length, modified = DateTime.SpecifyKind(f.Info.LastWriteTimeUtc, DateTimeKind.Utc) }),
            });
        }

        /// <summary>A path inside the client folder for a relative name typed by an admin; null when it would leave the folder.</summary>
        private static string Inside(string client, string relative)
        {
            if (string.IsNullOrWhiteSpace(relative)) return null;
            string clean = relative.Trim().Replace('\\', '/').TrimStart('/');
            if (clean.Split('/').Any(part => part == ".." || part == "." || part.Length == 0)) return null;
            string full = Path.GetFullPath(Path.Combine(client, clean.Replace('/', Path.DirectorySeparatorChar)));
            string root = Path.TrimEndingDirectorySeparator(client) + Path.DirectorySeparatorChar;
            return full.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ? full : null;
        }

        /// <summary>PUT /api/patch/files?path=Data/Interface.Zl with the file as the body: adds or replaces one client file.</summary>
        private static async Task<IResult> Upload(HttpContext c)
        {
            string client = ClientFolder;
            if (client == null || !Directory.Exists(client)) return GameThread.Error(StatusCodes.Status409Conflict, "no_client", "Set [Patch] PatchClientFolder to an existing folder first.");
            if (Busy()) return BusyError();
            string target = Inside(client, c.Request.Query["path"]);
            if (target == null) return GameThread.Invalid("path must be a file name inside the client folder, e.g. Data/Interface.Zl.");
            var limit = c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (limit != null && !limit.IsReadOnly) limit.MaxRequestBodySize = MaxUpload;

            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string temp = target + ".upload";
            long size;
            try
            {
                await using (var file = File.Create(temp))
                    await c.Request.Body.CopyToAsync(file);
                size = new FileInfo(temp).Length;
                File.Move(temp, target, overwrite: true);
            }
            catch (Exception ex)
            {
                try { File.Delete(temp); } catch { }
                return GameThread.Error(StatusCodes.Status400BadRequest, "upload_failed", ex.Message);
            }
            string name = PatchBuilder.RelativeName(client, target);
            SEnvir.Log($"[Web Admin] Patch client file uploaded: {name} ({size} bytes); by {GameThread.Who(c)}");
            return Results.Ok(new { name, size });
        }

        private static IResult Delete(DeleteRequest body, HttpContext c)
        {
            string client = ClientFolder;
            if (client == null || !Directory.Exists(client)) return GameThread.Error(StatusCodes.Status409Conflict, "no_client", "Set [Patch] PatchClientFolder to an existing folder first.");
            if (Busy()) return BusyError();
            string target = Inside(client, body?.Path);
            if (target == null || !File.Exists(target)) return GameThread.NotFound("File");
            File.Delete(target);
            string name = PatchBuilder.RelativeName(client, target);
            SEnvir.Log($"[Web Admin] Patch client file deleted: {name}; by {GameThread.Who(c)}");
            return Results.Ok(new { name });
        }

        private static IResult Build(HttpContext c)
        {
            string client = ClientFolder, output = OutputFolder;
            if (client == null || !Directory.Exists(client)) return GameThread.Error(StatusCodes.Status409Conflict, "no_client", "Set [Patch] PatchClientFolder to an existing folder first.");
            var job = new Job { Started = DateTime.UtcNow, By = GameThread.Who(c), Step = "starting" };
            lock (JobLock)
            {
                if (_job != null) return GameThread.Error(StatusCodes.Status409Conflict, "busy", "A patch is being built.");
                _job = job;
            }
            SEnvir.Log($"[Web Admin] Patch build started: {client} -> {output}; by {job.By}");
            Task.Run(() =>
            {
                try
                {
                    job.Result = PatchBuilder.Build(client, output, new Progress(job));
                    SEnvir.Log($"[Web Admin] Patch built: {job.Result.Files} files, {job.Result.Changed.Count} compressed, {job.Result.Removed.Count} removed");
                    foreach (var (name, folder) in Config.PatchPlatforms())
                    {
                        if (!Directory.Exists(folder)) { SEnvir.Log($"[Web Admin] Patch {name}: folder not found: {folder}"); continue; }
                        job.Step = $"{name}: starting";
                        var r = PatchBuilder.Build(PlatformSources(folder), PlatformOutput(name), output, new Progress(job, name + ": "));
                        if (r.Changed.Count + r.Removed.Count > 0) job.PlatformsChanged = true;
                        lock (job.Platforms) job.Platforms.Add(new { name, files = r.Files, changed = r.Changed.Count, removed = r.Removed.Count, changedBytes = r.ChangedBytes });
                        SEnvir.Log($"[Web Admin] Patch {name} built: {r.Files} files, {r.Changed.Count} compressed, {r.Removed.Count} removed");
                    }
                    Config.LoadVersion(); // PatchAllowsClientVersion: the new clients may connect
                    SEnvir.Log($"[Version] {Config.ClientHashes.Count} client versions allowed");
                    if (Config.PatchNotifyPlayers && (job.Result.Changed.Count + job.Result.Removed.Count > 0 || job.PlatformsChanged) && MainThreadDispatcher.IsRunning)
                    {
                        try { job.Told = MainThreadDispatcher.InvokeAsync(() => { var (must, others) = ClientUpdateNotice.Send(everyone: true); return must + others; }).GetAwaiter().GetResult(); }
                        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException) { } // the world stopped meanwhile
                    }
                }
                catch (Exception ex)
                {
                    job.Error = ex.Message;
                    SEnvir.Log($"[Web Admin] Patch build failed: {ex.Message}");
                }
                job.Finished = DateTime.UtcNow;
                lock (JobLock) { _last = job; _job = null; }
            });
            return Results.Accepted("/api/patch", new { started = job.Started });
        }

        private sealed class Progress : IProgress<string>
        {
            private readonly Job Job;
            private readonly string Prefix;
            public Progress(Job job, string prefix = "") { Job = job; Prefix = prefix; }
            public void Report(string value) => Job.Step = Prefix + value;
        }
    }
}
