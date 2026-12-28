using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// P5-13 item 9: database backups from the web admin. Lists the automatic backups the game writes on each save
    /// (Backup/System/*.db.gz, Backup/Users/*.db.gz) and manual ones (Backup/Manual/(time)/System.db, Users.db and
    /// info.json). A manual backup is made from the last save (a running world saves first). Any backup downloads (a
    /// manual one as a zip), a zip of System.db / Users.db can be uploaded as a manual backup, and one can be restored
    /// while the world is stopped: the current files are first kept as a manual backup, and a file that the configured
    /// keys cannot read is refused.
    /// </summary>
    public static class BackupEndpoints
    {
        private const long MaxUpload = 4L * 1024 * 1024 * 1024;
        private const int ListLimit = 200;
        private static readonly SemaphoreSlim Busy = new(1, 1);

        public record CreateRequest(string Note);
        public record RestoreRequest(string Kind, string Name, bool System, bool Users);
        public record DeleteRequest(string Name);

        public static string DatabaseFolder => DatabaseEncryption.DefaultRoot;
        public static string BackupFolder => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Backup"));
        public static string ManualFolder => Path.Combine(BackupFolder, "Manual");

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/backup").RequireAuthorization();
            g.MapGet("", List);
            g.MapPost("/create", (Delegate)(async (CreateRequest body, HttpContext c) => await Create(body, c)));
            g.MapGet("/download", (string kind, string name) => Download(kind, name));
            g.MapPut("/upload", (Delegate)(async (HttpContext c) => await Upload(c)));
            g.MapPost("/restore", (Delegate)(async (RestoreRequest body, HttpContext c) => await Restore(body, c)));
            g.MapPost("/delete", (DeleteRequest body, HttpContext c) => Delete(body, c));
        }

        // ---------- listing ----------

        private static object FileFacts(string path) => File.Exists(path)
            ? new { size = new FileInfo(path).Length, modified = DateTime.SpecifyKind(File.GetLastWriteTimeUtc(path), DateTimeKind.Utc) }
            : null;

        private static IResult List()
        {
            object Auto(string kind)
            {
                string folder = Path.Combine(BackupFolder, kind);
                var files = Directory.Exists(folder)
                    ? new DirectoryInfo(folder).GetFiles("*.gz").OrderByDescending(f => f.LastWriteTimeUtc).ToList()
                    : new List<FileInfo>();
                return new
                {
                    total = files.Count, totalBytes = files.Sum(f => f.Length),
                    items = files.Take(ListLimit).Select(f => new { name = f.Name, size = f.Length, time = DateTime.SpecifyKind(f.LastWriteTimeUtc, DateTimeKind.Utc) }),
                };
            }

            var manual = Directory.Exists(ManualFolder)
                ? new DirectoryInfo(ManualFolder).GetDirectories().OrderByDescending(d => d.Name, StringComparer.Ordinal).Select(d =>
                {
                    Info info = ReadInfo(d.FullName);
                    return (object)new
                    {
                        name = d.Name, created = info?.Created ?? DateTime.SpecifyKind(d.CreationTimeUtc, DateTimeKind.Utc), note = info?.Note, by = info?.By,
                        system = FileFacts(Path.Combine(d.FullName, "System.db")), users = FileFacts(Path.Combine(d.FullName, "Users.db")),
                    };
                }).ToList()
                : new List<object>();

            return Results.Ok(new
            {
                state = ServerControl.State.ToString().ToLowerInvariant(),
                database = new { folder = DatabaseFolder, system = FileFacts(Path.Combine(DatabaseFolder, "System.db")), users = FileFacts(Path.Combine(DatabaseFolder, "Users.db")) },
                backupFolder = BackupFolder,
                manual,
                automatic = new { system = Auto("System"), users = Auto("Users") },
            });
        }

        // ---------- manual backup ----------

        private sealed class Info
        {
            public DateTime Created { get; set; }
            public string By { get; set; }
            public string Note { get; set; }
            public bool WorldRunning { get; set; }
        }

        private static Info ReadInfo(string folder)
        {
            try { return JsonSerializer.Deserialize<Info>(File.ReadAllText(Path.Combine(folder, "info.json"))); }
            catch (Exception) { return null; }
        }

        /// <summary>A new folder under Backup/Manual named by the time (and a suffix), never one that exists.</summary>
        private static string NewManualFolder(string suffix)
        {
            Directory.CreateDirectory(ManualFolder);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss") + (string.IsNullOrEmpty(suffix) ? "" : "-" + suffix);
            string path = Path.Combine(ManualFolder, stamp);
            for (int i = 2; Directory.Exists(path); i++) path = Path.Combine(ManualFolder, stamp + "-" + i);
            Directory.CreateDirectory(path);
            return path;
        }

        /// <summary>Copies the database files into a new manual backup. The copy is retried while a save swaps a file in.</summary>
        private static string CopyCurrent(string suffix, string by, string note, bool running)
        {
            string folder = NewManualFolder(suffix);
            foreach (string name in new[] { "System.db", "Users.db" })
            {
                string source = Path.Combine(DatabaseFolder, name);
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (!File.Exists(source)) { if (attempt < 20) { Thread.Sleep(100); continue; } break; }
                        File.Copy(source, Path.Combine(folder, name), true);
                        break;
                    }
                    catch (IOException) when (attempt < 20) { Thread.Sleep(100); }
                }
            }
            File.WriteAllText(Path.Combine(folder, "info.json"), JsonSerializer.Serialize(new Info { Created = DateTime.UtcNow, By = by, Note = note, WorldRunning = running }));
            return folder;
        }

        private static async Task<IResult> Create(CreateRequest body, HttpContext c)
        {
            string note = body?.Note?.Trim();
            if (note?.Length > 200) note = note[..200];
            var (name, error) = await Make(note, GameThread.Who(c));
            return error ?? Results.Ok(new { name });
        }

        /// <summary>
        /// Makes a manual backup of the database as it is now; its folder name, or why not. <paramref name="mustBeCurrent"/>: for
        /// work that cannot be undone, a copy of an older save or one without the user database is an error, not a backup.
        /// </summary>
        internal static async Task<(string Name, IResult Error)> Make(string note, string who, bool mustBeCurrent = false)
        {
            if (!await Busy.WaitAsync(0)) return (null, GameThread.Error(StatusCodes.Status409Conflict, "backup_busy", "A backup or restore is already running."));
            try
            {
                string folder = null;
                bool running = ServerControl.State == EnvironmentState.Running;
                if (running)
                {
                    // The files on disk are the last save: save now, wait for it to be written, then copy.
                    bool saved = false;
                    for (int attempt = 0; attempt < 3 && !saved; attempt++)
                    {
                        // Refused while the timed save is being written: that one is older than now, so wait and save again.
                        try { saved = await MainThreadDispatcher.InvokeAsync(SEnvir.SaveNow); } catch (OperationCanceledException) { break; }
                        for (int i = 0; i < 600 && SEnvir.Saving; i++) await Task.Delay(100);
                    }
                    if (mustBeCurrent && (!saved || SEnvir.Saving))
                        return (null, GameThread.Error(StatusCodes.Status503ServiceUnavailable, "backup_failed", "The database could not be saved for the backup; nothing was changed."));
                    folder = await Task.Run(() => CopyCurrent(null, who, note, true));
                }
                else
                {
                    bool ran = await Task.Run(() => ServerControl.RunWhileStopped(() => folder = CopyCurrent(null, who, note, false)));
                    if (!ran) return (null, GameThread.Error(StatusCodes.Status409Conflict, "changing", "The game world is starting or stopping; try again in a moment."));
                }
                if (mustBeCurrent && !(File.Exists(Path.Combine(folder, "Users.db")) && new FileInfo(Path.Combine(folder, "Users.db")).Length > 0))
                    return (null, GameThread.Error(StatusCodes.Status500InternalServerError, "backup_failed", "The user database could not be copied for the backup; nothing was changed."));
                SEnvir.Log($"[Web Admin] Database backup made: {Path.GetFileName(folder)}{(string.IsNullOrEmpty(note) ? "" : " (" + note + ")")}; by {who}");
                return (Path.GetFileName(folder), null);
            }
            finally { Busy.Release(); }
        }

        // ---------- download / upload ----------

        /// <summary>The file or folder of a backup, or null when the name is not one (only plain names inside the folders).</summary>
        private static string Locate(string kind, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Contains('/') || name.Contains('\\') || name.Contains("..") || name.Trim() != name) return null;
            switch ((kind ?? "").ToLowerInvariant())
            {
                case "manual":
                    string folder = Path.Combine(ManualFolder, name);
                    return Directory.Exists(folder) ? folder : null;
                case "system":
                case "users":
                    if (!name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) return null;
                    string file = Path.Combine(BackupFolder, kind.ToLowerInvariant() == "system" ? "System" : "Users", name);
                    return File.Exists(file) ? file : null;
                default:
                    return null;
            }
        }

        private static IResult Download(string kind, string name)
        {
            string path = Locate(kind, name);
            if (path == null) return GameThread.Error(StatusCodes.Status404NotFound, "not_found", "No such backup.");
            if (File.Exists(path))
                return Results.File(path, "application/gzip", Path.GetFileName(path), enableRangeProcessing: true);

            // The zip is written to a temporary file first (ZipArchive writes synchronously, which the response does not
            // allow); the file deletes itself when the download is sent.
            string temp = Path.Combine(Path.GetTempPath(), "zircon-backup-" + Guid.NewGuid().ToString("N") + ".zip");
            var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
            try
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                    foreach (string file in new[] { "System.db", "Users.db", "info.json" })
                    {
                        string source = Path.Combine(path, file);
                        if (File.Exists(source)) zip.CreateEntryFromFile(source, file, file.EndsWith(".db") ? CompressionLevel.Fastest : CompressionLevel.Optimal);
                    }
                stream.Position = 0;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
            return Results.File(stream, "application/zip", "Zircon-backup-" + name + ".zip");
        }

        /// <summary>PUT a zip with System.db and/or Users.db (as downloaded here): kept as a new manual backup.</summary>
        private static async Task<IResult> Upload(HttpContext c)
        {
            if (c.Request.ContentLength is > MaxUpload) return GameThread.Error(StatusCodes.Status413PayloadTooLarge, "too_large", "The file is too large.");
            string temp = Path.Combine(BackupFolder, "upload-" + Guid.NewGuid().ToString("N") + ".tmp");
            Directory.CreateDirectory(BackupFolder);
            string folder = null;
            try
            {
                await using (var file = File.Create(temp))
                    await c.Request.Body.CopyToAsync(file);

                using var zip = ZipFile.OpenRead(temp);
                var wanted = zip.Entries.Where(e => e.FullName is "System.db" or "Users.db").ToList();
                if (wanted.Count == 0) return GameThread.Error(StatusCodes.Status400BadRequest, "bad_backup", "The zip has no System.db or Users.db at its top.");
                folder = NewManualFolder("upload");
                foreach (var entry in wanted) entry.ExtractToFile(Path.Combine(folder, entry.FullName), true);
                foreach (var entry in wanted)
                    if (!Readable(Path.Combine(folder, entry.FullName), entry.FullName == "Users.db"))
                    {
                        Directory.Delete(folder, true);
                        return GameThread.Error(StatusCodes.Status400BadRequest, "unreadable", $"{entry.FullName} is not a database these keys can read.");
                    }
                File.WriteAllText(Path.Combine(folder, "info.json"), JsonSerializer.Serialize(new Info { Created = DateTime.UtcNow, By = GameThread.Who(c), Note = "uploaded" }));
                SEnvir.Log($"[Web Admin] Database backup uploaded: {Path.GetFileName(folder)}; by {GameThread.Who(c)}");
                return Results.Ok(new { name = Path.GetFileName(folder) });
            }
            catch (InvalidDataException)
            {
                if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
                return GameThread.Error(StatusCodes.Status400BadRequest, "bad_backup", "The file is not a zip.");
            }
            finally { try { File.Delete(temp); } catch (Exception) { } }
        }

        private static bool Readable(string path, bool users)
        {
            try { return users ? Library.Encryption.CurrentUsersKeyReads(path) : Library.Encryption.CurrentKeyReads(path); }
            catch (Exception) { return false; }
        }

        // ---------- restore / delete ----------

        private static async Task<IResult> Restore(RestoreRequest body, HttpContext c)
        {
            if (body == null || !body.System && !body.Users) return GameThread.Error(StatusCodes.Status400BadRequest, "nothing", "Choose System.db, Users.db or both.");
            string kind = (body.Kind ?? "").ToLowerInvariant();
            if (kind == "system" && body.Users || kind == "users" && body.System)
                return GameThread.Error(StatusCodes.Status400BadRequest, "wrong_part", "An automatic backup holds only one of the files.");
            string path = Locate(kind, body.Name);
            if (path == null) return GameThread.Error(StatusCodes.Status404NotFound, "not_found", "No such backup.");

            if (!await Busy.WaitAsync(0)) return GameThread.Error(StatusCodes.Status409Conflict, "backup_busy", "A backup or restore is already running.");
            string work = Path.Combine(BackupFolder, "restore-" + Guid.NewGuid().ToString("N"));
            try
            {
                // Unpack / copy the chosen files first and check that the configured keys read them.
                Directory.CreateDirectory(work);
                var parts = new List<string>();
                if (body.System) parts.Add("System.db");
                if (body.Users) parts.Add("Users.db");
                foreach (string part in parts)
                {
                    string target = Path.Combine(work, part);
                    if (kind == "manual")
                    {
                        string source = Path.Combine(path, part);
                        if (!File.Exists(source)) return GameThread.Error(StatusCodes.Status400BadRequest, "missing_part", $"This backup has no {part}.");
                        File.Copy(source, target);
                    }
                    else
                    {
                        await using var from = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
                        await using var to = File.Create(target);
                        await from.CopyToAsync(to);
                    }
                    if (!Readable(target, part == "Users.db"))
                        return GameThread.Error(StatusCodes.Status400BadRequest, "unreadable", $"{part} in this backup cannot be read with the configured encryption keys.");
                }

                string who = GameThread.Who(c), before = null, error = null;
                bool editorBusy = false;
                bool ran = await Task.Run(() => ServerControl.RunWhileStopped(() =>
                {
                    if (body.System && !DbEditor.TryRelease()) { editorBusy = true; return; }
                    before = CopyCurrent("before-restore", who, $"before restoring {kind} {body.Name}", false);
                    try
                    {
                        foreach (string part in parts)
                            File.Copy(Path.Combine(work, part), Path.Combine(DatabaseFolder, part), true);
                    }
                    catch (Exception ex)
                    {
                        // Put the previous files back.
                        error = ex.Message;
                        foreach (string part in parts)
                            try { if (File.Exists(Path.Combine(before, part))) File.Copy(Path.Combine(before, part), Path.Combine(DatabaseFolder, part), true); } catch (Exception) { }
                    }
                }));
                if (!ran) return GameThread.Error(StatusCodes.Status409Conflict, "not_stopped", "Stop the game world first; the database files are replaced.");
                if (editorBusy) return GameThread.Error(StatusCodes.Status409Conflict, "editor_unsaved", "The database editor has unsaved changes: save or discard them first.");
                if (error != null)
                {
                    SEnvir.Log($"[Web Admin] Database restore failed, previous files put back: {error}; by {who}");
                    return GameThread.Error(StatusCodes.Status500InternalServerError, "restore_failed", "Restoring failed; the previous files were put back. " + error);
                }
                SEnvir.Log($"[Web Admin] Database restored from {kind} {body.Name} ({string.Join(", ", parts)}); previous files kept as {Path.GetFileName(before)}; by {who}");
                return Results.Ok(new { restored = parts, before = Path.GetFileName(before) });
            }
            finally
            {
                Busy.Release();
                try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch (Exception) { }
            }
        }

        private static IResult Delete(DeleteRequest body, HttpContext c)
        {
            string path = Locate("manual", body?.Name);
            if (path == null) return GameThread.Error(StatusCodes.Status404NotFound, "not_found", "No such manual backup.");
            Directory.Delete(path, true);
            SEnvir.Log($"[Web Admin] Database backup deleted: {body.Name}; by {GameThread.Who(c)}");
            return Results.Ok(new { name = body.Name });
        }
    }
}
