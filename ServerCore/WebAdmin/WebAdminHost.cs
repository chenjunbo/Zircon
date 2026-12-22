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
    /// Hosts the browser-based admin site (replacement for the DevExpress Server manager).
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
            });

            builder.Logging.ClearProviders();
            builder.Logging.AddConsole();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.WebHost.ConfigureKestrel(options => options.Listen(address, Config.WebAdminPort));

            builder.Services
                .AddAuthentication(AdminTokenHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, AdminTokenHandler>(AdminTokenHandler.SchemeName, null);
            builder.Services.AddAuthorization();

            var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            MapEndpoints(app);

            app.StartAsync().GetAwaiter().GetResult();
            _app = app;

            SEnvir.Log($"Web admin started: http://{address}:{Config.WebAdminPort}/");
        }

        public static void Stop()
        {
            var app = _app;
            if (app == null) return;
            _app = null;

            using (var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5)))
                app.StopAsync(timeout.Token).GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        private static void MapEndpoints(WebApplication app)
        {
            // Anonymous: liveness only, no game data beyond the player count.
            app.MapGet("/api/health", GetHealth);

            AdminAuth.Map(app);
        }

        private static async Task<IResult> GetHealth()
        {
            string version = Assembly.GetAssembly(typeof(Config))?.GetName().Version?.ToString();

            if (!MainThreadDispatcher.IsRunning)
                return Results.Ok(new { status = "ok", environment = "stopped", players = (int?)null, version });

            // Round-trips through the game loop, so a reply also proves the loop is responsive.
            Task<int> players = MainThreadDispatcher.InvokeAsync(() => SEnvir.Players.Count);
            Task finished = await Task.WhenAny(players, Task.Delay(TimeSpan.FromSeconds(2)));

            if (finished != players)
                return Results.Json(new { status = "busy", environment = "running", players = (int?)null, version }, statusCode: StatusCodes.Status503ServiceUnavailable);

            try
            {
                return Results.Ok(new { status = "ok", environment = "running", players = (int?)await players, version });
            }
            catch (OperationCanceledException)
            {
                // The loop stopped while the request was queued.
                return Results.Ok(new { status = "ok", environment = "stopped", players = (int?)null, version });
            }
        }
    }
}
