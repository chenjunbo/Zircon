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
        public record AdvancedRequest(int? StorageSize, long? AutoTimeSeconds, string Horse);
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
            autoTimeSeconds = a.AutoTime,
            autoTimeLimited = Config.AutoHuntTimeLimited,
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
            if (body.AutoTimeSeconds is long t && t != a.AutoTime) { changes.Add($"auto-hunt time {a.AutoTime}s->{t}s"); a.AutoTime = t; }
            if (horse != a.Horse)
            {
                changes.Add($"horse {a.Horse}->{horse}");
                if (p != null) p.GiveHorse(horse); // as the @givehorse command: dismounts, refreshes stats, mounts the new one
                else a.Horse = horse;
            }
            if (changes.Count == 0) return GameThread.Invalid("Nothing to change.");
            SEnvir.Log($"[Web Admin] Account {a.EMailAddress}: {string.Join(", ", changes)}{(p != null ? " (online)" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(View(a));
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
