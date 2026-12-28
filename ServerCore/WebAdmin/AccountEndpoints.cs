using System;
using System.Linq;
using System.Threading.Tasks;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;
using G = Library.Network.GeneralPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// Account management (replaces AccountView): search, details, ban / chat ban, flags, password reset, kick.
    /// Secrets (password hash, security question and answer, activation and reset keys) are never returned.
    /// </summary>
    public static class AccountEndpoints
    {
        public const int MaxReasonLength = 200;
        /// <summary>"Permanent" bans run this long (BanExpiry must stay a real date for the login check).</summary>
        public static readonly TimeSpan PermanentBan = TimeSpan.FromDays(365 * 100);

        public record BanRequest(int? Minutes, string Reason);
        public record ChatBanRequest(int Minutes);
        public record FlagsRequest(bool? Admin, bool? Observer, bool? Activated, int? GmLevel = null);
        public record PasswordRequest(string Password);
        public record DeviceRequest(string Key);

        public static void Map(IEndpointRouteBuilder app)
        {
            var accounts = app.MapGroup("/api/accounts").RequireAuthorization();
            accounts.MapGet("", (string q, string filter, int? page, int? pageSize) => GameThread.Run(() => List(q, filter, page, pageSize)));
            accounts.MapPost("", (CreateRequest body, HttpContext context) => GameThread.Run(() => Create(body, context))); // P9-4
            accounts.MapGet("/{index:int}", (int index) => GameThread.Run(() => Details(index)));
            // P2-17 ⑧: devices refused after wrong GM passwords.
            accounts.MapGet("/blocked-devices", () => GameThread.Run(() => Results.Ok(new
            {
                enabled = Config.AdminDeviceBlock,
                items = DeviceBlocks.Current().Select(e => new { key = e.Key, until = e.UntilUtc, reason = e.Reason }).ToList(),
            })));
            accounts.MapPost("/blocked-devices/remove", (DeviceRequest body, HttpContext context) => GameThread.Run(() =>
            {
                if (!DeviceBlocks.Remove(body?.Key)) return GameThread.NotFound("Device");
                SEnvir.Log($"[Web Admin] Device {body.Key} unblocked; by {GameThread.Who(context)}");
                return Results.Ok(new { removed = body.Key });
            }));
            accounts.MapPost("/{index:int}/ban", (int index, BanRequest body, HttpContext context) => GameThread.Run(() => Ban(index, body, context)));
            accounts.MapPost("/{index:int}/unban", (int index, HttpContext context) => GameThread.Run(() => Unban(index, context)));
            accounts.MapPost("/{index:int}/currency", (int index, CurrencyOps.CurrencyRequest body, HttpContext context) => GameThread.Run(() =>
                Find(index) is AccountInfo a ? CurrencyOps.Change(a, body, a.EMailAddress, context) : GameThread.NotFound("Account")));
            accounts.MapPost("/{index:int}/chat-ban", (int index, ChatBanRequest body, HttpContext context) => GameThread.Run(() => ChatBan(index, body, context)));
            accounts.MapPost("/{index:int}/flags", (int index, FlagsRequest body, HttpContext context) => GameThread.Run(() => Flags(index, body, context)));
            accounts.MapPost("/{index:int}/password", (int index, PasswordRequest body, HttpContext context) => GameThread.Run(() => SetPassword(index, body, context)));
            accounts.MapPost("/{index:int}/kick", (int index, HttpContext context) => GameThread.Run(() => Kick(index, context)));
        }

        // ---- helpers (game thread) ----

        private static AccountInfo Find(int index) =>
            SEnvir.AccountInfoList?.Binding.FirstOrDefault(a => a.Index == index);

        private static bool IsBanned(AccountInfo a) => a.Banned && a.BanExpiry > SEnvir.Now;
        private static bool IsChatBanned(AccountInfo a) => a.ChatBanExpiry > SEnvir.Now;
        private static bool IsOnline(AccountInfo a) => a.Connection != null;

        private static DateTime? When(DateTime value) =>
            value == DateTime.MinValue ? null : DateTime.SpecifyKind(value, DateTimeKind.Utc); // SEnvir.Now is UTC

        private static long Amount(AccountInfo a, CurrencyType type) =>
            a.Currencies.FirstOrDefault(c => c.Info?.Type == type)?.Amount ?? 0;

        private static object Summary(AccountInfo a) => new
        {
            index = a.Index,
            email = a.EMailAddress,
            admin = a.Admin,
            gmLevel = (int)a.GMLevel,
            observer = a.Observer,
            activated = a.Activated,
            banned = IsBanned(a),
            banExpiry = IsBanned(a) ? When(a.BanExpiry) : null,
            chatBanned = IsChatBanned(a),
            online = IsOnline(a),
            characters = a.Characters.Count(c => !c.Deleted),
            highestLevel = a.Characters.Where(c => !c.Deleted).Select(c => c.Level).DefaultIfEmpty(0).Max(),
            lastLogin = When(a.LastLogin),
            lastIP = a.LastIP,
            created = When(a.CreationDate),
        };

        // ---- endpoints ----

        private static IResult List(string q, string filter, int? page, int? pageSize)
        {
            int size = Math.Clamp(pageSize ?? 50, 1, 200);
            int pageNo = Math.Max(page ?? 1, 1);
            string term = q?.Trim();

            var query = SEnvir.AccountInfoList.Binding.AsEnumerable();

            if (!string.IsNullOrEmpty(term))
                query = query.Where(a =>
                    (a.EMailAddress?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (a.LastIP?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    a.Characters.Any(c => c.CharacterName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));

            query = filter switch
            {
                "online" => query.Where(IsOnline),
                "admin" => query.Where(a => a.Admin),
                "banned" => query.Where(IsBanned),
                "chat-banned" => query.Where(IsChatBanned),
                "inactive" => query.Where(a => !a.Activated),
                _ => query,
            };

            var matched = query.OrderByDescending(a => a.LastLogin).ThenBy(a => a.Index).ToList();
            var items = matched.Skip((pageNo - 1) * size).Take(size).Select(Summary).ToList();

            return Results.Ok(new { total = matched.Count, page = pageNo, pageSize = size, items });
        }

        private static IResult Details(int index)
        {
            AccountInfo a = Find(index);
            if (a == null) return GameThread.NotFound("Account");

            return Results.Ok(new
            {
                account = Summary(a),
                realName = a.RealName,
                birthDate = When(a.BirthDate),
                creationIP = a.CreationIP,
                referral = a.Referral?.EMailAddress,
                banReason = IsBanned(a) ? a.BanReason : null,
                chatBanExpiry = IsChatBanned(a) ? When(a.ChatBanExpiry) : null,
                storageSize = a.StorageSize,
                gold = Amount(a, CurrencyType.Gold),
                gameGold = Amount(a, CurrencyType.GameGold),
                huntGold = Amount(a, CurrencyType.HuntGold),
                wallet = CurrencyOps.Wallet(a),
                autoHuntSeconds = Config.AutoHuntTimeLimited ? a.AutoTime : (long?)null, // P2-17 ⑩
                characterList = a.Characters
                    .OrderBy(c => c.Deleted).ThenByDescending(c => c.Level)
                    .Select(c => new
                    {
                        index = c.Index,
                        name = c.CharacterName,
                        @class = c.Class.ToString(),
                        gender = c.Gender.ToString(),
                        level = c.Level,
                        deleted = c.Deleted,
                        online = c.Player != null,
                        map = c.CurrentMap?.Description,
                        lastLogin = When(c.LastLogin),
                    }).ToList(),
            });
        }

        private static IResult Ban(int index, BanRequest body, HttpContext context)
        {
            AccountInfo a = Find(index);
            if (a == null) return GameThread.NotFound("Account");
            if (body == null || string.IsNullOrWhiteSpace(body.Reason) || body.Reason.Length > MaxReasonLength)
                return GameThread.Invalid($"A reason of 1–{MaxReasonLength} characters is required.");
            if (body.Minutes is <= 0)
                return GameThread.Invalid("Minutes must be positive, or omitted for a permanent ban.");
            if (IsSelf(a, context))
                return GameThread.Error(StatusCodes.Status409Conflict, "self", "You cannot do this to the account you are signed in with.");

            a.Banned = true;
            a.BanReason = body.Reason.Trim();
            a.BanExpiry = body.Minutes is int m ? SEnvir.Now.AddMinutes(m) : SEnvir.Now + PermanentBan;

            bool kicked = Disconnect(a, DisconnectReason.Banned);
            AdminAuth.Sessions.RevokeAccount(a.EMailAddress);

            SEnvir.Log($"[Web Admin] Ban: {a.EMailAddress} until {a.BanExpiry:u} ({(body.Minutes is int mm ? mm + " min" : "permanent")}), reason: {GameThread.OneLine(a.BanReason)}; by {GameThread.Who(context)}{(kicked ? "; disconnected" : "")}");
            return Results.Ok(Summary(a));
        }

        private static IResult Unban(int index, HttpContext context)
        {
            AccountInfo a = Find(index);
            if (a == null) return GameThread.NotFound("Account");

            a.Banned = false;
            a.BanExpiry = DateTime.MinValue;
            a.BanReason = string.Empty;
            a.WrongPasswordCount = 0;

            SEnvir.Log($"[Web Admin] Unban: {a.EMailAddress}; by {GameThread.Who(context)}");
            return Results.Ok(Summary(a));
        }

        private static IResult ChatBan(int index, ChatBanRequest body, HttpContext context)
        {
            AccountInfo a = Find(index);
            if (a == null) return GameThread.NotFound("Account");
            if (body == null || body.Minutes < 0 || body.Minutes > 60 * 24 * 365)
                return GameThread.Invalid("Minutes must be 0 (lift) to 525600.");

            a.ChatBanExpiry = body.Minutes == 0 ? DateTime.MinValue : SEnvir.Now.AddMinutes(body.Minutes);

            SEnvir.Log($"[Web Admin] Chat ban: {a.EMailAddress} {(body.Minutes == 0 ? "lifted" : body.Minutes + " min")}; by {GameThread.Who(context)}");
            return Results.Ok(Summary(a));
        }

        private static IResult Flags(int index, FlagsRequest body, HttpContext context)
        {
            AccountInfo a = Find(index);
            if (a == null) return GameThread.NotFound("Account");
            if (body == null || (body.Admin == null && body.Observer == null && body.Activated == null && body.GmLevel == null))
                return GameThread.Invalid("Nothing to change.");
            if (body.GmLevel is < 0 or > (int)Server.Envir.Commands.GMLevel.SuperAdmin)
                return GameThread.Invalid("gmLevel must be 0 (none) to 4 (super admin).");
            if (IsSelf(a, context) && (body.Admin == false || body.Activated == false))
                return GameThread.Error(StatusCodes.Status409Conflict, "self", "You cannot remove your own admin rights or deactivate your own account.");

            var changes = new System.Collections.Generic.List<string>();
            if (body.Admin is bool admin && admin != a.Admin) { a.Admin = admin; changes.Add($"Admin={admin}"); }
            if (body.Observer is bool observer && observer != a.Observer) { a.Observer = observer; changes.Add($"Observer={observer}"); }
            if (body.GmLevel is int gm && (Server.Envir.Commands.GMLevel)gm != a.GMLevel) { a.GMLevel = (Server.Envir.Commands.GMLevel)gm; changes.Add($"GMLevel={a.GMLevel}"); } // decision 13
            if (body.Activated is bool activated && activated != a.Activated)
            {
                a.Activated = activated;
                if (activated) a.ActivationKey = null;
                changes.Add($"Activated={activated}");
            }

            // Lost admin rights: end their web admin sessions now (the per-request check would too).
            if (body.Admin == false || body.Activated == false)
                AdminAuth.Sessions.RevokeAccount(a.EMailAddress);

            if (changes.Count > 0)
                SEnvir.Log($"[Web Admin] Flags: {a.EMailAddress} {string.Join(", ", changes)}; by {GameThread.Who(context)}");
            return Results.Ok(Summary(a));
        }

        public sealed record CreateRequest(string Email, string Password, string RealName);

        /// <summary>P9-4: a new player account, activated at once (no mail). Works while registering in the game is closed.</summary>
        private static IResult Create(CreateRequest body, HttpContext context)
        {
            string email = body?.Email?.Trim() ?? "", name = body?.RealName?.Trim() ?? "";
            if (!Globals.EMailRegex.IsMatch(email)) return GameThread.Invalid("Give a valid e-mail address.");
            if (body.Password == null || !Globals.PasswordRegex.IsMatch(body.Password))
                return GameThread.Invalid($"Password must be {Globals.MinPasswordLength}–{Globals.MaxPasswordLength} characters without spaces.");
            if (name.Length > 0 && (name.Length < Globals.MinRealNameLength || name.Length > Globals.MaxRealNameLength))
                return GameThread.Invalid($"The name must be {Globals.MinRealNameLength}–{Globals.MaxRealNameLength} characters.");
            if (SEnvir.AccountInfoList.Binding.Any(x => string.Equals(x.EMailAddress, email, StringComparison.OrdinalIgnoreCase)))
                return GameThread.Error(StatusCodes.Status409Conflict, "account_exists", "An account with this e-mail address exists already.");

            AccountInfo a = SEnvir.AccountInfoList.CreateNewObject();
            a.EMailAddress = email;
            a.Password = SEnvir.CreateHash(body.Password);
            a.RealName = name;
            a.CreationIP = ""; // not the admin's: it would count towards that address's new accounts
            a.CreationDate = SEnvir.Now;
            a.Activated = true;
            SEnvir.Log($"[Web Admin] Account created: {email}; by {GameThread.Who(context)}");
            return Results.Ok(new { index = a.Index, email });
        }

        private static IResult SetPassword(int index, PasswordRequest body, HttpContext context)
        {
            AccountInfo a = Find(index);
            if (a == null) return GameThread.NotFound("Account");
            if (body?.Password == null || !Globals.PasswordRegex.IsMatch(body.Password))
                return GameThread.Invalid($"Password must be {Globals.MinPasswordLength}–{Globals.MaxPasswordLength} characters without spaces.");

            // CreateHash is slow by design (PBKDF2); a reset is rare, so doing it here is acceptable.
            a.Password = SEnvir.CreateHash(body.Password);
            a.WrongPasswordCount = 0;
            a.ResetKey = null;

            // Every session signed in with the old password ends: game connection and web admin.
            bool kicked = Disconnect(a, DisconnectReason.AnotherUserPassword);
            AdminAuth.Sessions.RevokeAccount(a.EMailAddress);

            SEnvir.Log($"[Web Admin] Password reset: {a.EMailAddress}; by {GameThread.Who(context)}{(kicked ? "; disconnected" : "")}");
            return Results.NoContent();
        }

        private static IResult Kick(int index, HttpContext context)
        {
            AccountInfo a = Find(index);
            if (a == null) return GameThread.NotFound("Account");
            if (!Disconnect(a, DisconnectReason.Kicked))
                return GameThread.Error(StatusCodes.Status409Conflict, "not_online", "The account is not online.");

            SEnvir.Log($"[Web Admin] Kick: {a.EMailAddress}; by {GameThread.Who(context)}");
            return Results.NoContent();
        }

        private static bool Disconnect(AccountInfo a, DisconnectReason reason)
        {
            if (a.Connection == null) return false;
            a.Connection.SendDisconnect(new G.Disconnect { Reason = reason });
            return true;
        }

        private static bool IsSelf(AccountInfo a, HttpContext context) =>
            string.Equals(GameThread.Account(context), a.EMailAddress, StringComparison.OrdinalIgnoreCase);
    }
}
