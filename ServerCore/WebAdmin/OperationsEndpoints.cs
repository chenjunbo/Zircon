using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;
using Server.Envir.Commands;
using G = Library.Network.GeneralPackets;

namespace Server.WebAdmin
{
    /// <summary>P9-1 maintenance mode and P9-3 blocked IP addresses.</summary>
    public static class OperationsEndpoints
    {
        public sealed record MaintenanceRequest(bool? On, string Message, bool? Kick);
        public sealed record IpRequest(string Ip, int? Hours, string Reason, bool? Force);

        public const int MaxMessage = 200, MaxReason = 100, MaxHours = 24 * 3650;

        public static void Map(IEndpointRouteBuilder app)
        {
            var m = app.MapGroup("/api/maintenance").RequireAuthorization();
            m.MapGet("", () => Results.Ok(View()));
            m.MapPut("", (MaintenanceRequest body, HttpContext c) => GameThread.Run(() => Set(body, c)));

            var guard = app.MapGroup("/api/bot-guard").RequireAuthorization();
            guard.MapGet("", () => GameThread.Run(() => Results.Ok(GuardView())));
            guard.MapPut("", (StrictRequest body, HttpContext c) => GameThread.Run(() => SetStrict(body, c)));
            guard.MapPost("/ban-accounts", (BanIpRequest body, HttpContext c) => GameThread.Run(() => BanAccounts(body, c)));

            var b = app.MapGroup("/api/ip-blocks").RequireAuthorization();
            b.MapGet("", () => Results.Ok(new
            {
                items = IpBlocks.Current().Select(e => new { ip = e.Ip, until = e.Until == DateTime.MaxValue ? (DateTime?)null : e.Until, reason = e.Reason, manual = e.Manual, added = e.Added }).ToList(),
            }));
            b.MapPost("", (IpRequest body, HttpContext c) => GameThread.Run(() => Block(body, c)));
            b.MapPost("/remove", (IpRequest body, HttpContext c) =>
            {
                string ip = IpBlocks.Normalize(body?.Ip);
                if (ip == null || !IpBlocks.Remove(ip)) return GameThread.NotFound("Blocked address");
                SEnvir.Log($"[Web Admin] IP address unblocked: {ip}; by {GameThread.Who(c)}");
                return Results.NoContent();
            });
        }

        // ---- P9-16 bot guard ----

        public sealed record StrictRequest(bool? Strict);
        public sealed record BanIpRequest(string Ip, int? Days, bool? Force);

        private static object GuardView()
        {
            DateTime since = SEnvir.Now.AddDays(-1);
            var made = SEnvir.AccountInfoList.Binding.Where(a => a.CreationDate > since && !string.IsNullOrEmpty(a.CreationIP)).GroupBy(a => a.CreationIP).ToDictionary(g => g.Key, g => g.Count());
            var open = SEnvir.Connections.GroupBy(c => c.IPAddress).ToDictionary(g => g.Key, g => (All: g.Count(), Playing: g.Count(c => c.Stage == GameStage.Game)));
            return new
            {
                enabled = Config.BotGuardEnabled, strict = Config.BotGuardStrict,
                // Under attack there may be thousands of addresses: only the ones shown are looked up among the accounts.
                addresses = open.Keys.Union(made.Keys).OrderByDescending(ip => open.GetValueOrDefault(ip).All + made.GetValueOrDefault(ip)).ThenBy(ip => ip, StringComparer.Ordinal).Take(20).Select(ip => new
                {
                    ip, connections = open.GetValueOrDefault(ip).All, playing = open.GetValueOrDefault(ip).Playing, newAccounts = made.GetValueOrDefault(ip),
                    accounts = AccountsOf(ip).Count(a => !IsBannedNow(a)), banned = AccountsOf(ip).Count(a => IsBannedNow(a) && a.BanReason == BotReason),
                    exempt = BotGuard.IsExempt(ip), blocked = IpBlocks.IsBlocked(ip),
                }).ToList(),
                events = BotGuard.Recent().Take(100).Select(e => new { first = e.First, last = e.Last, kind = e.Kind, ip = e.Ip, detail = e.Detail, count = e.Count }).ToList(),
            };
        }

        private static IResult SetStrict(StrictRequest body, HttpContext context)
        {
            if (body?.Strict == null) return GameThread.Invalid("No request body.");
            bool old = Config.BotGuardStrict;
            Config.BotGuardStrict = body.Strict.Value;
            try { ConfigReader.Save(typeof(Config).Assembly); }
            catch (Exception ex)
            {
                Config.BotGuardStrict = old;
                return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", "Server.ini could not be written: " + ex.Message);
            }
            SEnvir.Log($"[Web Admin] Bot guard strict mode {(body.Strict.Value ? "on" : "off")}; by {GameThread.Who(context)}");
            return Results.Ok(GuardView());
        }

        private const string BotReason = "批量注册 / 假人";

        private static IResult Exempt() => GameThread.Error(StatusCodes.Status409Conflict, "exempt_address", "This address is on the exempt list or is the server itself.");
        private static bool IsBannedNow(Server.DBModels.AccountInfo a) => a.Banned && a.BanExpiry > SEnvir.Now;
        private static List<Server.DBModels.AccountInfo> AccountsOf(string ip) => SEnvir.AccountInfoList.Binding
            .Where(a => (a.CreationIP == ip || a.LastIP == ip || a.Connection?.IPAddress == ip) && CommandLevels.Rank(a) == GMLevel.None).ToList();

        /// <summary>Bans every account made from or last used at this address (not GMs, not those banned already) and closes their connections; 0 days: lifts these bans again.</summary>
        private static IResult BanAccounts(BanIpRequest body, HttpContext context)
        {
            string ip = IpBlocks.Normalize(body?.Ip);
            if (ip == null) return GameThread.Invalid("Give an IPv4 address such as 203.0.113.7.");
            int days = body.Days ?? 0;
            if (days < 0 || days > 3650) return GameThread.Invalid("Days must be 0 to 3650.");
            int banned = 0;
            if (days == 0)
            {
                foreach (var a in AccountsOf(ip).Where(a => IsBannedNow(a) && a.BanReason == BotReason))
                {
                    a.Banned = false; a.BanReason = string.Empty; a.BanExpiry = DateTime.MinValue;
                    banned++;
                }
                SEnvir.Log($"[Web Admin] {banned} accounts of IP address {ip} unbanned; by {GameThread.Who(context)}");
                return Results.Ok(new { lifted = banned });
            }
            if (body.Force != true && BotGuard.IsExempt(ip)) return Exempt();
            foreach (var a in AccountsOf(ip))
            {
                if (IsBannedNow(a)) continue;
                a.Banned = true;
                a.BanReason = BotReason;
                a.BanExpiry = SEnvir.Now.AddDays(days);
                a.Connection?.SendDisconnect(new G.Disconnect { Reason = DisconnectReason.Banned });
                banned++;
            }
            SEnvir.Log($"[Web Admin] {banned} accounts of IP address {ip} banned for {days} days; by {GameThread.Who(context)}");
            return Results.Ok(new { banned });
        }

        private static object View() => new { on = Config.MaintenanceMode, message = Config.MaintenanceMessage };

        private static IResult Set(MaintenanceRequest body, HttpContext context)
        {
            if (body == null) return GameThread.Invalid("No request body.");
            string message = body.Message == null ? null : GameThread.OneLine(body.Message).Trim();
            if (message?.Length > MaxMessage) return GameThread.Invalid($"The message may have at most {MaxMessage} characters.");
            var (oldOn, oldMessage) = (Config.MaintenanceMode, Config.MaintenanceMessage);
            if (body.On != null) Config.MaintenanceMode = body.On.Value;
            if (message != null) Config.MaintenanceMessage = message;
            try { ConfigReader.Save(typeof(Config).Assembly); }
            catch (Exception ex)
            {
                (Config.MaintenanceMode, Config.MaintenanceMessage) = (oldOn, oldMessage);
                return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", "Server.ini could not be written: " + ex.Message);
            }

            int kicked = 0;
            if (Config.MaintenanceMode && body.Kick == true)
                foreach (SConnection con in SEnvir.Connections.ToList())
                {
                    if (con.Account == null || CommandLevels.Rank(con.Account) > GMLevel.None) continue;
                    con.SendDisconnect(new G.Disconnect { Reason = DisconnectReason.ServerClosing });
                    kicked++;
                }
            SEnvir.Log($"[Web Admin] Maintenance mode {(Config.MaintenanceMode ? "on" : "off")}{(kicked > 0 ? $", {kicked} players disconnected" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(new { on = Config.MaintenanceMode, message = Config.MaintenanceMessage, kicked });
        }

        private static IResult Block(IpRequest body, HttpContext context)
        {
            string ip = IpBlocks.Normalize(body?.Ip);
            if (ip == null) return GameThread.Invalid("Give an IPv4 address such as 203.0.113.7.");
            if (body.Force != true && BotGuard.IsExempt(ip)) return Exempt();
            int hours = body.Hours ?? 0;
            if (hours < 0 || hours > MaxHours) return GameThread.Invalid($"Hours must be 0 (until lifted) to {MaxHours}.");
            string reason = GameThread.OneLine(body.Reason)?.Trim() ?? "";
            if (reason.Length > MaxReason) return GameThread.Invalid($"The reason may have at most {MaxReason} characters.");
            bool saved = IpBlocks.Add(ip, hours == 0 ? DateTime.MaxValue : DateTime.UtcNow.AddHours(hours), reason, manual: true);
            int kicked = 0;
            foreach (SConnection con in SEnvir.Connections.ToList())
                if (con.IPAddress == ip) { con.SendDisconnect(new G.Disconnect { Reason = DisconnectReason.Banned }); kicked++; }
            SEnvir.Log($"[Web Admin] IP address blocked: {ip} {(hours == 0 ? "until lifted" : $"for {hours} h")}{(reason.Length > 0 ? $" ({reason})" : "")}, {kicked} connections closed; by {GameThread.Who(context)}");
            if (!saved) return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", "The address is blocked, but IpBlocks.json could not be written: the block is gone after a restart.");
            return Results.Ok(new { ip, kicked });
        }
    }
}
