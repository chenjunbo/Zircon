using System;
using System.IO;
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
    /// Database encryption (replaces DatabaseEncryptionForm): status, and enable / disable / change key while the
    /// game world is stopped. The key itself is never returned; it lives in Server.ini ([System] EncryptionKey).
    /// </summary>
    public static class EncryptionEndpoints
    {
        /// <param name="Enabled">Encrypt (true) or store plain (false).</param>
        /// <param name="Key">Base64 of 32 bytes; null keeps the current key, or generates one when there is none.</param>
        /// <param name="NewKey">Generate a fresh random key (re-key).</param>
        public record EncryptionRequest(bool Enabled, string Key, bool NewKey = false);

        private static readonly SemaphoreSlim Busy = new SemaphoreSlim(1, 1);

        public static void Map(IEndpointRouteBuilder app)
        {
            var group = app.MapGroup("/api/encryption").RequireAuthorization();
            group.MapGet("", () => Results.Ok(Status()));
            group.MapPost("", (EncryptionRequest body, HttpContext context) => Change(body, context));
        }

        private static object Status()
        {
            string root = DatabaseEncryption.DefaultRoot;
            static string FileState(string path) => Encryption.IsEncryptedFile(path) switch { true => "encrypted", false => "plain", null => "missing" };
            return new
            {
                enabled = Config.EncryptionEnabled,
                keySet = SEnvir.CryptoKey != null,
                fingerprint = DatabaseEncryption.Fingerprint(SEnvir.CryptoKey),
                // Users.db has its own key, never sent to clients (false on servers encrypted before the split: re-key).
                usersKeySeparate = SEnvir.UsersCryptoKey != null,
                usersFingerprint = DatabaseEncryption.Fingerprint(SEnvir.UsersCryptoKey ?? SEnvir.CryptoKey),
                system = FileState(Path.Combine(root, "System.db")),
                users = FileState(Path.Combine(root, "Users.db")),
                worldStopped = ServerControl.State == EnvironmentState.Stopped,
            };
        }

        private static async Task<IResult> Change(EncryptionRequest body, HttpContext context)
        {
            if (body == null) return GameThread.Invalid("No request body.");

            byte[] oldKey = Config.EncryptionEnabled ? SEnvir.CryptoKey : null;
            byte[] oldUsersKey = Config.EncryptionEnabled ? SEnvir.UsersCryptoKey : null;
            byte[] newKey = null;
            if (body.Enabled)
            {
                if (body.NewKey) newKey = DatabaseEncryption.NewKey();
                else if (!string.IsNullOrEmpty(body.Key))
                {
                    newKey = DatabaseEncryption.ParseKey(body.Key);
                    if (newKey == null) return GameThread.Invalid($"The key must be base64 of exactly {DatabaseEncryption.KeyLength} bytes.");
                }
                else newKey = SEnvir.CryptoKey ?? DatabaseEncryption.NewKey();
            }

            // Users.db always gets its own key: a new one with a new System.db key, else the one it has (or a new one when it had none).
            byte[] newUsersKey = !body.Enabled ? null
                : body.NewKey || oldUsersKey == null ? DatabaseEncryption.NewKey() : oldUsersKey;

            if (Config.EncryptionEnabled == body.Enabled && (!body.Enabled || (newKey.AsSpan().SequenceEqual(SEnvir.CryptoKey) && oldUsersKey != null)))
                return GameThread.Error(StatusCodes.Status409Conflict, "no_change", "The database already uses this setting.");

            // The game data editor keeps its own copy of System.db; it must be reloaded after the files are rewritten.
            if (!DbEditor.TryRelease())
                return GameThread.Error(StatusCodes.Status409Conflict, "editor_unsaved", "The game data editor has unsaved changes; save or discard them first.");

            if (!await Busy.WaitAsync(0))
                return GameThread.Error(StatusCodes.Status409Conflict, "busy_state", "An encryption change is already running.");
            try
            {
                string backup = null;
                Exception failure = null;
                // Rewriting can take a while on large databases; keep it off the request thread pool's hot path.
                bool ran = await Task.Run(() => ServerControl.RunWhileStopped(() =>
                {
                    try { backup = DatabaseEncryption.Rewrite(oldKey, newKey, oldUsersKey, newUsersKey); }
                    catch (Exception ex) { failure = ex; }
                }));

                if (!ran) return GameThread.Error(StatusCodes.Status409Conflict, "not_stopped", "Stop the game world first; the database files are rewritten.");
                if (failure != null)
                {
                    SEnvir.Log($"[Web Admin] Database encryption change failed, files restored: {failure.Message}; by {GameThread.Who(context)}");
                    return GameThread.Error(StatusCodes.Status500InternalServerError, "rewrite_failed", "Rewriting the database failed; the previous files were restored. " + failure.Message);
                }

                Config.EncryptionEnabled = body.Enabled;
                Config.EncryptionKey = newKey == null ? string.Empty : Convert.ToBase64String(newKey);
                SEnvir.CryptoKey = newKey;
                Config.UsersEncryptionKey = newUsersKey == null ? string.Empty : Convert.ToBase64String(newUsersKey);
                SEnvir.UsersCryptoKey = newUsersKey;
                ConfigReader.Save(typeof(Config).Assembly);

                string what = !body.Enabled ? "disabled" : oldKey == null ? "enabled" : "key changed";
                SEnvir.Log($"[Web Admin] Database encryption {what} (key {DatabaseEncryption.Fingerprint(newKey) ?? "none"}, Users.db key {DatabaseEncryption.Fingerprint(newUsersKey) ?? "none"}); backup in {backup}; by {GameThread.Who(context)}");
                return Results.Ok(new { status = Status(), backup });
            }
            finally { Busy.Release(); }
        }
    }
}
