using System;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Hosts the browser-based admin site (replacement for the old Server manager window).
    /// Runs on its own threads; any access to game state must go through <see cref="MainThreadDispatcher"/>.
    /// </summary>
    public static class WebAdminHost
    {
        private static WebApplication _app;

        public static bool IsRunning => _app != null;

        public static void Start()
        {
            if (_app != null || !Config.EnableWebAdmin) return;

            if (!IPAddress.TryParse(Config.WebAdminBindAddress, out IPAddress address))
                throw new ApplicationException($"Invalid [WebAdmin] WebAdminBindAddress: {Config.WebAdminBindAddress}");

            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                ContentRootPath = AppContext.BaseDirectory,
                // Only this folder is served; Server.ini, Database\ etc. live beside it and are never exposed.
                WebRootPath = System.IO.Path.Combine(AppContext.BaseDirectory, "wwwroot"),
            });

            builder.Logging.ClearProviders();
            builder.Logging.AddConsole();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            // The patch port (PatchHttpPort) serves /patch/ only, so Launchers on other computers can update while the admin
            // pages stay on WebAdminBindAddress (127.0.0.1 by default).
            IPAddress patchAddress = null;
            int patchPort = Config.PatchHttpPort;
            if (patchPort > 0 && patchPort != Config.WebAdminPort && !IPAddress.TryParse(Config.PatchHttpBindAddress, out patchAddress))
                throw new ApplicationException($"Invalid [Patch] PatchHttpBindAddress: {Config.PatchHttpBindAddress}");
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Listen(address, Config.WebAdminPort);
                if (patchAddress != null) options.Listen(patchAddress, patchPort);
            });

            builder.Services
                .AddAuthentication(AdminTokenHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, AdminTokenHandler>(AdminTokenHandler.SchemeName, null);
            builder.Services.AddAuthorization();

            var app = builder.Build();
            if (patchAddress != null) app.Use((context, next) => PatchPortOnly(context, next, patchPort));
            app.Use(AddSecurityHeaders);
            app.UseDefaultFiles();
            app.UseStaticFiles();
            app.UseAuthentication();
            app.UseAuthorization();
            app.Use(AdminAudit.Record); // P5-13 item 8: after sign-in is known, around every endpoint
            MapEndpoints(app);

            app.StartAsync().GetAwaiter().GetResult();
            _app = app;
            StatsHistory.Start(); // P5-13 item 10: samples for the trend charts
            SEnvir.SystemEditedInGame = DbEditor.NoteGameEdit; // P2-17: GM edits reach the editor's copy

            SEnvir.Log($"Web admin started: http://{address}:{Config.WebAdminPort}/");
            if (patchAddress != null) SEnvir.Log($"Patch download started: http://{patchAddress}:{patchPort}/patch/");
        }

        public static void Stop()
        {
            var app = _app;
            if (app == null) return;
            _app = null;
            StatsHistory.Stop();

            using (var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5)))
                app.StopAsync(timeout.Token).GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        /// <summary>On the patch port only GET/HEAD of /patch/... is answered; everything else (admin pages, the API) is 404.</summary>
        private static Task PatchPortOnly(HttpContext context, Func<Task> next, int patchPort)
        {
            if (context.Connection.LocalPort != patchPort) return next();
            if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) && context.Request.Path.StartsWithSegments("/patch"))
                return next();
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        /// <summary>
        /// Strict CSP: pages may only load scripts/styles from this server and contain no inline code,
        /// which blunts injected markup. API responses are never cached (they carry account data).
        /// </summary>
        private static Task AddSecurityHeaders(HttpContext context, Func<Task> next)
        {
            var headers = context.Response.Headers;
            headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "no-referrer";

            if (context.Request.Path.StartsWithSegments("/api"))
                headers["Cache-Control"] = "no-store";
            // The admin pages and scripts: ask the server every time (a 304 when unchanged), so after an update the browser
            // never mixes an old app.html with new scripts. Without it browsers guess a freshness from Last-Modified.
            else if (!context.Request.Path.StartsWithSegments("/patch"))
                headers["Cache-Control"] = "no-cache";

            return next();
        }

        private static void MapEndpoints(WebApplication app)
        {
            // Anonymous: liveness only, no game data beyond the player count.
            app.MapGet("/api/health", GetHealth);

            AdminAuth.Map(app);
            DashboardEndpoints.Map(app);
            ShutdownTimer.Map(app); // P9-2
            OperationsEndpoints.Map(app); // P9-1, P9-3
            InvestigationEndpoints.Map(app); // P9-6, P9-7, P9-9
            LogEndpoints.Map(app);
            AccountEndpoints.Map(app);
            CharacterEndpoints.Map(app);
            CharacterPurgeEndpoints.Map(app); // P9-11
            NameWordEndpoints.Map(app); // P9-10
            PlayerEndpoints.Map(app);
            GuildEndpoints.Map(app);
            CastleEndpoints.Map(app);
            MailEndpoints.Map(app);
            MarketEndpoints.Map(app);
            PlayerOpsEndpoints.Map(app);
            ProfileEndpoints.Map(app);
            CharacterAdvancedEndpoints.Map(app);
            AccountAdvancedEndpoints.Map(app);
            RankingEndpoints.Map(app);
            ScheduledAnnouncements.Map(app);
            Activities.Map(app);
            CompanionEndpoints.Map(app);
            CharacterDataEndpoints.Map(app);
            InstanceEndpoints.Map(app);
            EventEndpoints.Map(app);
            ConfigEndpoints.Map(app);
            UserDataEndpoints.Map(app);
            EncryptionEndpoints.Map(app);
            DbEditorEndpoints.Map(app);
            ContentPacks.Map(app); // P5-19
            DailyKnowItAllEndpoints.Map(app); // P5-19 ②
            SkillUpgradeEndpoints.Map(app); // 技能导师 (2026-12-28)
            CharacterSettingsEndpoints.Map(app); // P5-20
            DiagnosticsEndpoints.Map(app);
            BackupEndpoints.Map(app);
            StatsHistory.Map(app);
            SyncEndpoints.Map(app);
            MapViewEndpoints.Map(app);
            MapSpawnEndpoints.Map(app);
            ItemEndpoints.Map(app);
            ClientDataEndpoints.Map(app);
            PatchEndpoints.Map(app);
            ServerUpdateEndpoints.Map(app);
            PluginEndpoints.Map(app); // P3-5
            GmCommandEndpoints.Map(app); // P5-13 item 7
            AdminAudit.Map(app); // P5-13 item 8
        }

        private static async Task<IResult> GetHealth()
        {
            string version = Assembly.GetAssembly(typeof(Config))?.GetName().Version?.ToString();
            EnvironmentState state = ServerControl.State;
            string environment = state.ToString().ToLowerInvariant();

            if (state != EnvironmentState.Running)
                return Results.Ok(new { status = "ok", environment, players = (int?)null, version });

            // Round-trips through the game loop, so a reply also proves the loop is responsive.
            Task<int> players = MainThreadDispatcher.InvokeAsync(() => SEnvir.Players.Count);
            Task finished = await Task.WhenAny(players, Task.Delay(TimeSpan.FromSeconds(2)));

            if (finished != players)
                return Results.Json(new { status = "busy", environment, players = (int?)null, version }, statusCode: StatusCodes.Status503ServiceUnavailable);

            try
            {
                return Results.Ok(new { status = "ok", environment, players = (int?)await players, version });
            }
            catch (OperationCanceledException)
            {
                // The loop stopped while the request was queued.
                return Results.Ok(new { status = "ok", environment = ServerControl.State.ToString().ToLowerInvariant(), players = (int?)null, version });
            }
        }
    }
}
