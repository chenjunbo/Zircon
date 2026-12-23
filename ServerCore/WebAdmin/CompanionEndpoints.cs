using System;
using System.Linq;
using Library;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;
using Server.Models;
using Server.Models.Monsters;
using S = Library.Network.ServerPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// Companions (P5-7): an account's companions (they belong to the account; one is out with a character), with
    /// level, experience, hunger and bag; change level, experience, hunger and name. For a companion out with an
    /// online player the game's own update packet is sent (as @SetCompanionLevel does) and its stats and skills are
    /// recalculated; its name has no update packet, so renaming it then is refused.
    /// </summary>
    public static class CompanionEndpoints
    {
        public record CompanionEdit(string Name, int? Level, int? Experience, int? Hunger);
        public record CompanionGive(string Type, string Name);

        public static void Map(IEndpointRouteBuilder app)
        {
            app.MapGet("/api/accounts/{index:int}/companions", (int index) => GameThread.Run(() => List(index))).RequireAuthorization();
            app.MapPost("/api/accounts/{index:int}/companions", (int index, CompanionGive body, HttpContext c) => GameThread.Run(() => Give(index, body, c))).RequireAuthorization();
            app.MapGet("/api/lookup/companions", () => GameThread.Run(() => Results.Ok(SEnvir.CompanionInfoList.Binding
                .Select(x => new { index = x.Index, name = x.MonsterInfo?.MonsterName, available = x.Available, price = x.Price }).ToList()))).RequireAuthorization();
            app.MapPut("/api/companions/{index:int}", (int index, CompanionEdit body, HttpContext c) => GameThread.Run(() => Edit(index, body, c))).RequireAuthorization();
        }

        private static Companion Active(UserCompanion uc) =>
            uc.Account?.Connection?.Player is PlayerObject p && p.Companion?.UserCompanion == uc ? p.Companion : null;

        private static object View(UserCompanion uc)
        {
            CompanionLevelInfo li = SEnvir.CompanionLevelInfoList.Binding.FirstOrDefault(x => x.Level == uc.Level);
            return new
            {
                index = uc.Index,
                name = uc.Name,
                type = uc.Info?.MonsterInfo?.MonsterName,
                level = uc.Level,
                maxLevel = SEnvir.CompanionLevelInfoList.Binding.Count == 0 ? 0 : SEnvir.CompanionLevelInfoList.Binding.Max(x => x.Level),
                experience = uc.Experience,
                maxExperience = li?.MaxExperience ?? 0,
                hunger = uc.Hunger,
                maxHunger = li?.MaxHunger ?? 0,
                outWith = uc.Character?.CharacterName,
                active = Active(uc) != null,
                items = uc.Items.Where(i => i != null).OrderBy(i => i.Slot).Select(i => new { index = i.Index, slot = i.Slot, name = i.Info?.ItemName, count = i.Count }).ToList(),
            };
        }

        private static IResult List(int index)
        {
            AccountInfo a = SEnvir.AccountInfoList.Binding.FirstOrDefault(x => x.Index == index);
            if (a == null) return GameThread.NotFound("Account");
            return Results.Ok(a.Companions.Select(View).ToList());
        }

        /// <summary>Gives an account a companion, free, as adopting one at the companion keeper does (level 1, hunger 100).</summary>
        private static IResult Give(int index, CompanionGive body, HttpContext context)
        {
            AccountInfo a = SEnvir.AccountInfoList.Binding.FirstOrDefault(x => x.Index == index);
            if (a == null) return GameThread.NotFound("Account");
            CompanionInfo info = int.TryParse(body?.Type, out int ci)
                ? SEnvir.CompanionInfoList.Binding.FirstOrDefault(x => x.Index == ci)
                : SEnvir.CompanionInfoList.Binding.FirstOrDefault(x => string.Equals(x.MonsterInfo?.MonsterName, body?.Type?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (info == null) return GameThread.NotFound("Companion type");
            string name = body.Name?.Trim() ?? "";
            if (!Globals.GuildNameRegex.IsMatch(name)) return GameThread.Invalid("The companion name must be letters and digits (as when adopting).");
            if (a.Connection?.Player != null && !ClientDataVisibility.Knows(a.Connection.Player, info))
                return GameThread.Error(StatusCodes.Status409Conflict, "client_lacks_data", "This companion type was added after the player's game data; they get it after logging in again.");

            UserCompanion uc = SEnvir.UserCompanionList.CreateNewObject();
            uc.Account = a;
            uc.Info = info;
            uc.Level = 1;
            uc.Hunger = 100;
            uc.Name = name;
            // An online player sees it at once, in the companion storage window (the game's adopt answer).
            a.Connection?.Player?.Enqueue(new S.CompanionAdopt { UserCompanion = uc.ToClientInfo() });
            SEnvir.Log($"[Web Admin] Companion {info.MonsterInfo?.MonsterName} '{name}' given to account #{a.Index}; by {GameThread.Who(context)}");
            return Results.Ok(View(uc));
        }

        private static IResult Edit(int index, CompanionEdit body, HttpContext context)
        {
            UserCompanion uc = SEnvir.UserCompanionList.Binding.FirstOrDefault(x => x.Index == index);
            if (uc == null) return GameThread.NotFound("Companion");
            if (body == null) return GameThread.Invalid("No request body.");
            Companion live = Active(uc);

            int level = body.Level ?? uc.Level;
            CompanionLevelInfo li = SEnvir.CompanionLevelInfoList.Binding.FirstOrDefault(x => x.Level == level);
            if (li == null) return GameThread.Invalid("That companion level does not exist in the game data.");
            int exp = body.Experience ?? (level == uc.Level ? uc.Experience : 0);
            if (exp < 0 || (li.MaxExperience > 0 && exp >= li.MaxExperience)) return GameThread.Invalid($"Experience must be 0–{Math.Max(0, li.MaxExperience - 1)} at this level.");
            int hunger = body.Hunger ?? Math.Min(uc.Hunger, li.MaxHunger);
            if (hunger < 0 || hunger > li.MaxHunger) return GameThread.Invalid($"Hunger must be 0–{li.MaxHunger} at this level.");
            string name = body.Name?.Trim();
            if (name != null && name != uc.Name)
            {
                if (!Globals.GuildNameRegex.IsMatch(name)) return GameThread.Invalid("The companion name must be letters and digits (as when adopting).");
                if (live != null) return GameThread.Error(StatusCodes.Status409Conflict, "online", "The companion is out with an online player; its name cannot change now.");
            }
            else name = null;
            if (level == uc.Level && exp == uc.Experience && hunger == uc.Hunger && name == null) return GameThread.Invalid("Nothing to change.");
            // The client keeps its own list of the account's companions; only the one that is out gets an update packet.
            if (live == null && uc.Account?.Connection != null)
                return GameThread.Error(StatusCodes.Status409Conflict, "online", "The account is logged in; only the companion that is out can be changed now.");

            string before = $"{uc.Name} Lv{uc.Level} exp {uc.Experience} hunger {uc.Hunger}";
            uc.Level = level; uc.Experience = exp; uc.Hunger = hunger;
            if (name != null) uc.Name = name;
            if (live != null)
            {
                live.RefreshStats();
                live.CheckSkills();
                live.RefreshStats();
                live.CompanionOwner?.Enqueue(new S.CompanionUpdate { Level = uc.Level, Experience = uc.Experience, Hunger = uc.Hunger });
                live.CompanionOwner?.RefreshStats();
            }
            SEnvir.Log($"[Web Admin] Companion #{uc.Index}: {before} -> {uc.Name} Lv{uc.Level} exp {uc.Experience} hunger {uc.Hunger}{(live != null ? " (online)" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(View(uc));
        }
    }
}
