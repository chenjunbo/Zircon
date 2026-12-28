using System;
using System.Collections.Generic;
using System.Linq;
using Library;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;
using Server.Models;
using S = Library.Network.ServerPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// P5-16 ③: an account's storage size, auto-hunt time, horse, unlocked companion types and guild-join cooldown.
    /// Online changes use the game's own paths (S.StorageSize, GiveHorse, S.CompanionUnlock); taking a companion type
    /// away has no packet, so it waits for the account to be offline.
    /// </summary>
    public static class AccountAdvancedEndpoints
    {
        public record AdvancedRequest(int? StorageSize, long? AutoTimeSeconds, string Horse, long? AutoTimeAllowanceSeconds = null, long? AddAutoTimeSeconds = null, bool? ResetAutoTime = null);
        public record AutoTimeAllRequest(long? AddSeconds, bool? Reset);
        public record UnlockRequest(int Companion, bool Unlocked);

        /// <summary>The player's storage window has this many slots (PlayerObject.Storage).</summary>
        public const int MaxStorageSize = 1000;

        public static void Map(IEndpointRouteBuilder app)
        {
            var a = app.MapGroup("/api/accounts/{index:int}").RequireAuthorization();
            a.MapGet("/advanced", (int index) => GameThread.Run(() => Find(index) is AccountInfo acc ? Results.Ok(View(acc)) : GameThread.NotFound("Account")));
            a.MapPut("/advanced", (int index, AdvancedRequest body, HttpContext c) => GameThread.Run(() => Edit(index, body, c)));
            a.MapPost("/companion-unlocks", (int index, UnlockRequest body, HttpContext c) => GameThread.Run(() => Unlock(index, body, c)));
            a.MapPost("/guild-cooldown/clear", (int index, HttpContext c) => GameThread.Run(() => ClearGuildCooldown(index, c)));
            // Hunting time for every account at once: add (or take away) time, or reset everyone now.
            app.MapGet("/api/auto-hunt-time", () => GameThread.Run(() => Results.Ok(TimeSummary()))).RequireAuthorization();
            app.MapPost("/api/auto-hunt-time/all", (AutoTimeAllRequest body, HttpContext c) => GameThread.Run(() => EditAll(body, c))).RequireAuthorization();
        }

        private static AccountInfo Find(int index) => SEnvir.AccountInfoList?.Binding.FirstOrDefault(a => a.Index == index);

        private static PlayerObject Player(AccountInfo a) => a.Connection?.Player;

        /// <summary>The highest storage slot in use + 1: the size cannot go below it without hiding items.</summary>
        private static int UsedStorage(AccountInfo a) =>
            a.Items.Where(i => i != null && i.Slot < Globals.PartsStorageOffset).Select(i => i.Slot + 1).DefaultIfEmpty(0).Max();

        public static object View(AccountInfo a) => new
        {
            storageSize = a.StorageSize,
            minStorageSize = Math.Max(Globals.StorageSize, UsedStorage(a)),
            maxStorageSize = MaxStorageSize,
            autoTimeSeconds = Touched(a).AutoTime,
            autoTimeLimited = Config.AutoHuntTimeLimited,
            autoTimeAllowanceSeconds = a.AutoTimeAllowance,
            autoTimeEffectiveAllowance = AutoHuntTime.Allowance(a),
            autoTimeLastReset = Utc(a.FlashTime),
            autoTime = TimeSummary(),
            horse = a.Horse.ToString(),
            horses = Enum.GetNames(typeof(HorseType)),
            guildCooldownUntil = a.GuildTime > SEnvir.Now ? DateTime.SpecifyKind(a.GuildTime.ToUniversalTime(), DateTimeKind.Utc) : (DateTime?)null,
            companions = SEnvir.CompanionInfoList.Binding.Select(c => new
            {
                index = c.Index, name = c.MonsterInfo?.MonsterName, available = c.Available,
                unlocked = c.Available || a.CompanionUnlocks.Any(u => u.CompanionInfo == c),
            }).ToList(),
            online = Player(a) != null,
            loggedIn = a.Connection != null,
        };

        private static IResult Edit(int index, AdvancedRequest body, HttpContext context)
        {
            AccountInfo a = Find(index);
            if (a == null) return GameThread.NotFound("Account");
            if (body == null) return GameThread.Invalid("No request body.");
            int min = Math.Max(Globals.StorageSize, UsedStorage(a));
            if (body.StorageSize is int size && (size < min || size > MaxStorageSize))
                return GameThread.Invalid($"Storage size must be {min}–{MaxStorageSize} (items sit up to slot {UsedStorage(a)}).");
            if (body.AutoTimeSeconds < 0) return GameThread.Invalid("Auto-hunt time cannot be negative.");
            if (body.AutoTimeAllowanceSeconds < -1) return GameThread.Invalid("Allowance: 0 = the server's, -1 = none, more = seconds.");
            HorseType horse = a.Horse;
            if (body.Horse != null && (!Enum.TryParse(body.Horse, true, out horse) || !Enum.IsDefined(horse))) return GameThread.Invalid("Unknown horse.");

            PlayerObject p = Player(a);
            var changes = new List<string>();
            if (body.StorageSize is int s && s != a.StorageSize)
            {
                changes.Add($"storage {a.StorageSize}->{s}");
                a.StorageSize = s;
                p?.Enqueue(new S.StorageSize { Size = s }); // as the storage-increase item does
            }
            Touched(a);
            if (body.AutoTimeAllowanceSeconds is long al && al != a.AutoTimeAllowance) { changes.Add($"auto-hunt allowance {a.AutoTimeAllowance}s->{al}s"); a.AutoTimeAllowance = al; }
            if (body.ResetAutoTime == true) { AutoHuntTime.ResetNow(a, SEnvir.Now); changes.Add($"auto-hunt time reset to {a.AutoTime}s"); }
            if (body.AutoTimeSeconds is long t && t != a.AutoTime) { changes.Add($"auto-hunt time {a.AutoTime}s->{t}s"); a.AutoTime = t; }
            if (body.AddAutoTimeSeconds is long add && add != 0) { long was = a.AutoTime; a.AutoTime = Math.Max(0, a.AutoTime + add); changes.Add($"auto-hunt time {was}s->{a.AutoTime}s ({add:+#;-#}s)"); }
            if (horse != a.Horse)
            {
                changes.Add($"horse {a.Horse}->{horse}");
                if (p != null) p.GiveHorse(horse); // as the @givehorse command: dismounts, refreshes stats, mounts the new one
                else a.Horse = horse;
            }
            if (changes.Count == 0) return GameThread.Invalid("Nothing to change.");
            if (p != null && changes.Any(x => x.StartsWith("auto-hunt"))) p.Enqueue(p.AutoHuntPacket()); // the panel's time left
            SEnvir.Log($"[Web Admin] Account {a.EMailAddress}: {string.Join(", ", changes)}{(p != null ? " (online)" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(View(a));
        }

        /// <summary>A reset that is due is applied before the time is shown or changed (as the game does when hunting starts).</summary>
        private static AccountInfo Touched(AccountInfo a)
        {
            if (Config.AutoHuntTimeLimited) AutoHuntTime.Apply(a, SEnvir.Now);
            return a;
        }

        private static DateTime? Utc(DateTime t) =>
            t == DateTime.MinValue || t == DateTime.MaxValue ? null : DateTime.SpecifyKind(t.ToUniversalTime(), DateTimeKind.Utc);

        public static object TimeSummary()
        {
            DateTime? next = AutoHuntTime.NextReset(SEnvir.Now);
            return new
            {
                limited = Config.AutoHuntTimeLimited,
                schedule = AutoHuntTime.Current.ToString(),
                scheduleText = AutoHuntTime.ScheduleText(AutoHuntTime.Current),
                nextReset = next == null ? (DateTime?)null : Utc(next.Value),
                freeSeconds = (long)Config.AutoHuntFreeTime.TotalSeconds,
                goldPerHour = Config.AutoHuntGoldPerHour,
            };
        }

        private static IResult EditAll(AutoTimeAllRequest body, HttpContext context)
        {
            if (body == null || (body.Reset != true && (body.AddSeconds ?? 0) == 0)) return GameThread.Invalid("Nothing to change.");
            int count = 0;
            foreach (AccountInfo a in SEnvir.AccountInfoList.Binding)
            {
                if (a == null) continue;
                Touched(a);
                if (body.Reset == true) AutoHuntTime.ResetNow(a, SEnvir.Now);
                if (body.AddSeconds is long add && add != 0) a.AutoTime = Math.Max(0, a.AutoTime + add);
                if (Player(a) is PlayerObject p) p.Enqueue(p.AutoHuntPacket());
                count++;
            }
            SEnvir.Log($"[Web Admin] Auto-hunt time of {count} account(s):{(body.Reset == true ? " reset" : "")}{(body.AddSeconds is long s && s != 0 ? $" {s:+#;-#}s" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(new { accounts = count });
        }

        private static IResult Unlock(int index, UnlockRequest body, HttpContext context)
        {
            AccountInfo a = Find(index);
            if (a == null) return GameThread.NotFound("Account");
            CompanionInfo info = SEnvir.CompanionInfoList.Binding.FirstOrDefault(c => c.Index == body?.Companion);
            if (info == null) return GameThread.NotFound("Companion");
            if (info.Available) return GameThread.Error(StatusCodes.Status409Conflict, "always_available", "Every account can adopt this companion; there is nothing to unlock.");
            UserCompanionUnlock unlock = a.CompanionUnlocks.FirstOrDefault(u => u.CompanionInfo == info);
            if (body.Unlocked)
            {
                if (unlock != null) return GameThread.Invalid("Already unlocked.");
                unlock = SEnvir.UserCompanionUnlockList.CreateNewObject();
                unlock.Account = a;
                unlock.CompanionInfo = info;
                Player(a)?.Enqueue(new S.CompanionUnlock { Index = info.Index }); // the adopt window lists it at once
            }
            else
            {
                if (unlock == null) return GameThread.Invalid("Not unlocked.");
                // The client has no message for taking a type away; its list comes at login.
                if (a.Connection != null) return GameThread.Error(StatusCodes.Status409Conflict, "online", "The account is logged in; kick it first.");
                unlock.Delete();
            }
            SEnvir.Log($"[Web Admin] Companion {info.MonsterInfo?.MonsterName} {(body.Unlocked ? "unlocked" : "locked")} for {a.EMailAddress}; by {GameThread.Who(context)}");
            return Results.Ok(View(a));
        }

        private static IResult ClearGuildCooldown(int index, HttpContext context)
        {
            AccountInfo a = Find(index);
            if (a == null) return GameThread.NotFound("Account");
            a.GuildTime = SEnvir.Now;
            SEnvir.Log($"[Web Admin] Guild join cooldown cleared: {a.EMailAddress}; by {GameThread.Who(context)}");
            return Results.Ok(View(a));
        }
    }
}
