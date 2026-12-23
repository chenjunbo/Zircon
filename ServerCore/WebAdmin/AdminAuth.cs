using System;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Server.DBModels;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>Validates "Authorization: Bearer &lt;token&gt;" against <see cref="AdminSessionStore"/>.</summary>
    public sealed class AdminTokenHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public const string SchemeName = "AdminToken";
        public const string TokenItem = "AdminToken";

        public AdminTokenHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
            : base(options, logger, encoder)
        {
        }

        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            string header = Request.Headers.Authorization;
            if (string.IsNullOrEmpty(header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                return AuthenticateResult.NoResult();

            string token = header.Substring("Bearer ".Length).Trim();
            AdminSession session = AdminAuth.Sessions.Find(token);
            if (session == null)
                return AuthenticateResult.Fail("Invalid or expired token.");

            // An account that lost Admin, or was banned, is signed out on its next request.
            if (session.Role == AdminRole.Admin && MainThreadDispatcher.IsRunning)
            {
                bool stillAdmin;
                try
                {
                    stillAdmin = await MainThreadDispatcher.InvokeAsync(() => AdminAuth.IsUsableAdmin(AdminAuth.FindAccount(session.Account)));
                }
                catch (OperationCanceledException)
                {
                    stillAdmin = true; // environment stopping; nothing left to protect in game state
                }

                if (!stillAdmin)
                {
                    AdminAuth.Sessions.RevokeAccount(session.Account);
                    return AuthenticateResult.Fail("Account no longer has admin access.");
                }
            }

            Context.Items[TokenItem] = session;

            var claims = new[]
            {
                new Claim(ClaimTypes.Name, session.Account ?? "master"),
                new Claim(ClaimTypes.Role, session.Role.ToString()),
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
            return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
        }
    }

    public static class AdminAuth
    {
        public static readonly AdminSessionStore Sessions = new AdminSessionStore();
        public static readonly LoginThrottle Throttle = new LoginThrottle();

        /// <summary>The compiled-in MasterPassword, captured before Server.ini is read. Master logins are refused while it is unchanged.</summary>
        public static string DefaultMasterPassword { get; set; }

        private const int MinMasterPasswordLength = 8;

        public sealed record LoginRequest(string Email, string Password);
        public sealed record MasterLoginRequest(string Password);

        public static void Map(IEndpointRouteBuilder app)
        {
            var auth = app.MapGroup("/api/auth");

            auth.MapPost("/login", Login);
            auth.MapPost("/master", MasterLogin);
            auth.MapPost("/refresh", Refresh).RequireAuthorization();
            auth.MapPost("/logout", Logout).RequireAuthorization();
            auth.MapGet("/me", Me).RequireAuthorization();
        }

        internal static AccountInfo FindAccount(string email)
        {
            if (string.IsNullOrEmpty(email) || SEnvir.AccountInfoList == null) return null;

            foreach (AccountInfo account in SEnvir.AccountInfoList.Binding)
                if (string.Equals(account.EMailAddress, email, StringComparison.OrdinalIgnoreCase))
                    return account;

            return null;
        }

        internal static bool IsUsableAdmin(AccountInfo account) =>
            account != null && account.Admin && account.Activated && !(account.Banned && account.BanExpiry > SEnvir.Now);

        private static string RemoteAddress(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        private static IResult InvalidCredentials() =>
            Results.Json(new { error = "invalid_credentials", message = "Login name or password is incorrect." }, statusCode: StatusCodes.Status401Unauthorized);

        private static IResult LockedOut(HttpContext context, TimeSpan left)
        {
            context.Response.Headers.RetryAfter = ((int)Math.Ceiling(left.TotalSeconds)).ToString();
            return Results.Json(new { error = "locked_out", message = "Too many failed attempts. Try again later.", retryAfterSeconds = (int)Math.Ceiling(left.TotalSeconds) }, statusCode: StatusCodes.Status429TooManyRequests);
        }

        private static object SessionResult(AdminSession session) => new
        {
            token = session.Token,
            expiresAt = session.ExpiresUtc,
            role = session.Role.ToString(),
            account = session.Account,
        };

        private static async Task<IResult> Login(LoginRequest request, HttpContext context)
        {
            string email = request?.Email?.Trim() ?? "";
            string password = request?.Password ?? "";
            string ip = RemoteAddress(context);

            if (Throttle.LockedFor(ip, email) is TimeSpan locked)
                return LockedOut(context, locked);

            if (!MainThreadDispatcher.IsRunning)
                return Results.Json(new { error = "server_stopped", message = "Account login needs the game environment running. Use the master password instead." }, statusCode: StatusCodes.Status503ServiceUnavailable);

            // Read what we need on the game thread; hash off it.
            (bool usable, byte[] hash, string canonicalEmail) account;
            WebHook.LoginFailure? failure = null;
            try
            {
                account = await MainThreadDispatcher.InvokeAsync(() =>
                {
                    AccountInfo info = FindAccount(email);
                    failure = info == null ? WebHook.LoginFailure.AccountNotFound
                        : info.Banned && info.BanExpiry > SEnvir.Now ? WebHook.LoginFailure.AccountBanned
                        : !info.Admin || !info.Activated ? WebHook.LoginFailure.InsufficientPermission
                        : (WebHook.LoginFailure?)null;
                    return (IsUsableAdmin(info), info?.Password, info?.EMailAddress);
                });
            }
            catch (OperationCanceledException)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            // Always run the hash so unknown accounts cost the same time as wrong passwords.
            bool passwordOk = SEnvir.PasswordMatch(password, account.hash ?? new byte[36]);

            if (!account.usable || !passwordOk)
            {
                Throttle.RecordFailure(ip, email, Config.WebAdminMaxFailedLogins, Config.WebAdminLockoutTime);
                SEnvir.Log($"[Web Admin] Failed login: {GameThread.OneLine(email)}, IP: {ip}");
                // The reason goes only to the operator's own webhook; the caller still gets one uniform answer.
                // A wrong password is reported as such before permission or ban, like the fork does.
                WebHook.AdminLoginFail(email, ip, failure == WebHook.LoginFailure.AccountNotFound ? failure.Value
                    : !passwordOk ? WebHook.LoginFailure.PasswordError
                    : failure ?? WebHook.LoginFailure.PasswordError);
                return InvalidCredentials();
            }

            Throttle.RecordSuccess(ip, email);
            AdminSession session = Sessions.Create(AdminRole.Admin, account.canonicalEmail, ip, Config.WebAdminTokenLifetime);
            SEnvir.Log($"[Web Admin] Login: {account.canonicalEmail}, IP: {ip}");
            WebHook.AdminLoginSuccess(account.canonicalEmail, ip);
            return Results.Ok(SessionResult(session));
        }

        private static IResult MasterLogin(MasterLoginRequest request, HttpContext context)
        {
            const string login = "<master>";
            string ip = RemoteAddress(context);

            if (Throttle.LockedFor(ip, login) is TimeSpan locked)
                return LockedOut(context, locked);

            string configured = Config.MasterPassword ?? "";
            if (!Config.WebAdminAllowMasterPassword || configured.Length < MinMasterPasswordLength || configured == DefaultMasterPassword)
                return Results.Json(new
                {
                    error = "master_disabled",
                    message = $"Master password login is disabled. Set [System] MasterPassword in Server.ini to a private value of at least {MinMasterPasswordLength} characters (not the default) and keep [WebAdmin] WebAdminAllowMasterPassword=True.",
                }, statusCode: StatusCodes.Status403Forbidden);

            byte[] given = Encoding.UTF8.GetBytes(request?.Password ?? "");
            byte[] expected = Encoding.UTF8.GetBytes(configured);
            bool ok = given.Length == expected.Length && CryptographicOperations.FixedTimeEquals(given, expected);

            if (!ok)
            {
                Throttle.RecordFailure(ip, login, Config.WebAdminMaxFailedLogins, Config.WebAdminLockoutTime);
                SEnvir.Log($"[Web Admin] Failed master login, IP: {ip}");
                WebHook.AdminLoginFail(login, ip, WebHook.LoginFailure.PasswordError);
                return InvalidCredentials();
            }

            Throttle.RecordSuccess(ip, login);
            AdminSession session = Sessions.Create(AdminRole.Master, null, ip, Config.WebAdminTokenLifetime);
            SEnvir.Log($"[Web Admin] Master login, IP: {ip}");
            WebHook.AdminLoginSuccess(login, ip);
            return Results.Ok(SessionResult(session));
        }

        private static IResult Refresh(HttpContext context)
        {
            var current = (AdminSession)context.Items[AdminTokenHandler.TokenItem];
            Sessions.Revoke(current.Token);
            AdminSession session = Sessions.Create(current.Role, current.Account, RemoteAddress(context), Config.WebAdminTokenLifetime);
            return Results.Ok(SessionResult(session));
        }

        private static IResult Logout(HttpContext context)
        {
            var current = (AdminSession)context.Items[AdminTokenHandler.TokenItem];
            Sessions.Revoke(current.Token);
            return Results.NoContent();
        }

        private static IResult Me(HttpContext context)
        {
            var current = (AdminSession)context.Items[AdminTokenHandler.TokenItem];
            return Results.Ok(new { role = current.Role.ToString(), account = current.Account, expiresAt = current.ExpiresUtc });
        }
    }
}
