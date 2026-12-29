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
    /// More operations on players (P5-5): set or change any currency, PK points, revive / heal, buffs;
    /// rename an offline character. Online changes go through the game's own methods so the client sees them.
    /// </summary>
    public static class PlayerOpsEndpoints
    {
        public record PkRequest(int Points);
        /// <summary>
        /// Buff types the web can add and remove: skill buffs that carry stats. The others are kept by the game itself:
        /// some need data a web buff would not have (an item index, a fame row, a guild or castle, a map effect) and the
        /// server and client throw on a made-up one; Server, Veteran and Developer are the game's own rate, veteran and
        /// GM buffs, which one of the same type would replace; Endurance gives full poison and push immunity.
        /// </summary>
        public static readonly BuffType[] AddableBuffs =
        {
            BuffType.Defiance, BuffType.Might, BuffType.MagicResistance, BuffType.Resilience, BuffType.ElementalSuperiority,
            BuffType.BloodLust, BuffType.StrengthOfFaith, BuffType.LifeSteal, BuffType.Evasion, BuffType.RagingWind,
        };

        /// <summary>
        /// Buffs the game keeps itself (rates, account, PK, guild, castle, map, fame ...): worked out again or managed on
        /// their own pages, so they are not removed here. Any other buff can be removed, e.g. one an event gave.
        /// </summary>
        public static readonly BuffType[] GameManagedBuffs =
        {
            BuffType.None, BuffType.Server, BuffType.HuntGold, BuffType.Observable, BuffType.Brown, BuffType.PKPoint, BuffType.PvPCurse,
            BuffType.Redemption, BuffType.Companion, BuffType.Castle, BuffType.Ranking, BuffType.Developer, BuffType.MapEffect,
            BuffType.InstanceEffect, BuffType.Guild, BuffType.Fame,
        };
        public static bool CanRemoveBuff(BuffType type) => !GameManagedBuffs.Contains(type);

        public record BuffRequest(string Type, double Minutes, Dictionary<string, int> Stats);
        public record BuffRemoveRequest(string Type);
        public record RenameRequest(string Name);

        public const double MaxBuffMinutes = 60 * 24 * 30;
        public const int MaxPkPoints = 100_000;

        public static void Map(IEndpointRouteBuilder app)
        {
            var p = app.MapGroup("/api/players").RequireAuthorization();
            p.MapGet("/{index:int}/state", (int index) => GameThread.Run(() => State(index)));
            p.MapPost("/{index:int}/currency", (int index, CurrencyOps.CurrencyRequest body, HttpContext c) => GameThread.Run(() => Currency(index, body, c)));
            p.MapPost("/{index:int}/pk", (int index, PkRequest body, HttpContext c) => GameThread.Run(() => Pk(index, body, c)));
            p.MapPost("/{index:int}/human-check", (int index, HttpContext c) => GameThread.Run(() => AskHuman(index, c)));
            p.MapPost("/{index:int}/human-check/cancel", (int index, HttpContext c) => GameThread.Run(() => ExcuseHuman(index, c)));
            p.MapPost("/{index:int}/revive", (int index, HttpContext c) => GameThread.Run(() => Revive(index, c)));
            p.MapPost("/{index:int}/buffs", (int index, BuffRequest body, HttpContext c) => GameThread.Run(() => AddBuff(index, body, c)));
            p.MapPost("/{index:int}/buffs/remove", (int index, BuffRemoveRequest body, HttpContext c) => GameThread.Run(() => RemoveBuff(index, body, c)));
            app.MapPost("/api/characters/{index:int}/rename", (int index, RenameRequest body, HttpContext c) => GameThread.Run(() => Rename(index, body, c))).RequireAuthorization();
            app.MapGet("/api/lookup/currencies", () => GameThread.Run(() => Results.Ok(
                SEnvir.CurrencyInfoList.Binding.Select(x => new { index = x.Index, name = x.Name, abbreviation = x.Abbreviation, type = x.Type.ToString(), dropItem = x.DropItem?.ItemName }).ToList()))).RequireAuthorization();
            app.MapGet("/api/lookup/buffs", () => Results.Ok(new
            {
                types = AddableBuffs.Select(b => b.ToString()).ToArray(),
                all = Enum.GetNames(typeof(BuffType)), // event actions can add any buff type (P5-17 ③)
                stats = Enum.GetNames(typeof(Stat)),
            })).RequireAuthorization();
        }

        private static PlayerObject Find(int characterIndex) => SEnvir.Players.FirstOrDefault(p => p.Character.Index == characterIndex);

        private static object Snapshot(PlayerObject player) => new
        {
            index = player.Character.Index,
            name = player.Name,
            dead = player.Dead,
            hp = player.CurrentHP, maxHp = player.Stats[Stat.Health],
            mp = player.CurrentMP, maxMp = player.Stats[Stat.Mana],
            pk = player.Stats[Stat.PKPoint],
            redPoint = Config.RedPoint,
            currencies = player.Character.Account.Currencies.Where(c => c.Info != null).Select(c => new { index = c.Info.Index, name = c.Info.Name, amount = c.Amount }).ToList(),
            buffs = player.Buffs.Where(b => !b.Hidden).Select(b => new
            {
                type = b.Type.ToString(),
                remaining = b.RemainingTime == TimeSpan.MaxValue ? (double?)null : b.RemainingTime.TotalSeconds,
                visible = b.Visible,
                stats = b.Stats?.Values.Where(kv => kv.Value != 0).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value) ?? new Dictionary<string, int>(),
            }).ToList(),
        };

        private static IResult State(int index)
        {
            PlayerObject player = Find(index);
            return player == null ? GameThread.NotFound("Online player") : Results.Ok(Snapshot(player));
        }

        private static IResult Currency(int index, CurrencyOps.CurrencyRequest body, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return GameThread.NotFound("Online player");
            return CurrencyOps.Change(player.Character.Account, body, player.Name, context);
        }

        private static IResult Pk(int index, PkRequest body, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return GameThread.NotFound("Online player");
            if (body == null || body.Points < 0 || body.Points > MaxPkPoints) return GameThread.Invalid($"PK points must be 0–{MaxPkPoints}.");
            int before = player.Stats[Stat.PKPoint];
            player.BuffRemove(BuffType.PKPoint);
            if (body.Points > 0) player.IncreasePKPoints(body.Points);
            SEnvir.Log($"[Web Admin] PK points of {player.Name}: {before} -> {body.Points}; by {GameThread.Who(context)}");
            return Results.Ok(Snapshot(player));
        }

        /// <summary>P9-17: shows this player the picture of digits; who does not answer in time is disconnected.</summary>
        private static IResult AskHuman(int index, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return GameThread.NotFound("Online player");
            if (Server.Envir.Commands.CommandLevels.Rank(player.Character.Account) > Server.Envir.Commands.GMLevel.None) return GameThread.Error(StatusCodes.Status409Conflict, "human_gm", "Game masters are not asked.");
            if (!HumanCheck.Ask(player, true)) return GameThread.Error(StatusCodes.Status409Conflict, "human_asked", "This player is being asked already.");
            SEnvir.Log($"[Web Admin] Human check: {player.Name}; by {GameThread.Who(context)}");
            return Results.Ok(new { seconds = Math.Clamp(Config.HumanCheckSeconds, 30, 3600) });
        }

        /// <summary>P9-17: this player need not answer (an old client does not show the picture), nor at the next log-in.</summary>
        private static IResult ExcuseHuman(int index, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return GameThread.NotFound("Online player");
            if (!HumanCheck.Excuse(player.Character.Account)) return GameThread.Error(StatusCodes.Status409Conflict, "human_none", "This player is not being asked.");
            SEnvir.Log($"[Web Admin] Human check cancelled: {player.Name}; by {GameThread.Who(context)}");
            return Results.Ok(new { cancelled = true });
        }

        private static IResult Revive(int index, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return GameThread.NotFound("Online player");
            bool wasDead = player.Dead;
            if (wasDead)
            {
                player.Dead = false;
                player.Broadcast(new S.ObjectRevive { ObjectID = player.ObjectID, Location = player.CurrentLocation, Effect = true });
            }
            player.SetHP(player.Stats[Stat.Health]);
            player.SetMP(player.Stats[Stat.Mana]);
            SEnvir.Log($"[Web Admin] {(wasDead ? "Revived" : "Healed")} {player.Name}; by {GameThread.Who(context)}");
            return Results.Ok(new { revived = wasDead, state = Snapshot(player) });
        }

        private static IResult AddBuff(int index, BuffRequest body, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return GameThread.NotFound("Online player");
            if (body == null || !Enum.TryParse(body.Type, true, out BuffType type) || !Enum.IsDefined(type)) return GameThread.Invalid("Unknown buff type.");
            if (type == BuffType.PKPoint) return GameThread.Invalid("Set PK points with the PK action.");
            if (!AddableBuffs.Contains(type)) return GameThread.Invalid("That buff type is managed by the game (rates, GM, items, fame, guild, castle or map); it cannot be added here.");
            if (body.Minutes <= 0 || body.Minutes > MaxBuffMinutes) return GameThread.Invalid($"Minutes must be above 0 and at most {MaxBuffMinutes}.");
            var stats = new Stats();
            foreach (var kv in body.Stats ?? new Dictionary<string, int>())
            {
                if (!Enum.TryParse(kv.Key, true, out Stat stat) || !Enum.IsDefined(stat)) return GameThread.Invalid($"Unknown stat '{kv.Key}'.");
                if (stat == Stat.PKPoint) return GameThread.Invalid("Set PK points with the PK action.");
                stats[stat] = kv.Value;
            }
            player.BuffAdd(type, TimeSpan.FromMinutes(body.Minutes), stats, true, false, TimeSpan.Zero);
            SEnvir.Log($"[Web Admin] Buff {type} ({body.Minutes} min{(stats.Values.Count > 0 ? ", " + string.Join(", ", stats.Values.Select(v => v.Key + " " + v.Value)) : "")}) on {player.Name}; by {GameThread.Who(context)}");
            return Results.Ok(Snapshot(player));
        }

        private static IResult RemoveBuff(int index, BuffRemoveRequest body, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return GameThread.NotFound("Online player");
            if (body == null || !Enum.TryParse(body.Type, true, out BuffType type)) return GameThread.Invalid("Unknown buff type.");
            if (!CanRemoveBuff(type)) return GameThread.Invalid("That buff type is managed by the game (rates, PK, fame, guild, castle or map); it cannot be removed here.");
            if (!player.Buffs.Any(b => b.Type == type)) return GameThread.NotFound("Buff");
            player.BuffRemove(type);
            SEnvir.Log($"[Web Admin] Removed buff {type} from {player.Name}; by {GameThread.Who(context)}");
            return Results.Ok(Snapshot(player));
        }

        private static IResult Rename(int index, RenameRequest body, HttpContext context)
        {
            CharacterInfo character = SEnvir.CharacterInfoList.Binding.FirstOrDefault(c => c.Index == index);
            if (character == null) return GameThread.NotFound("Character");
            if (character.Deleted) return GameThread.Error(StatusCodes.Status409Conflict, "deleted", "Restore the character first.");
            if (character.Player != null || character.Account.Connection != null) return GameThread.Error(StatusCodes.Status409Conflict, "online", "The account is logged in; kick it first, then rename.");
            string name = body?.Name?.Trim() ?? "";
            if (!Globals.CharacterReg.IsMatch(name)) return GameThread.Invalid("The name does not follow the game's character name rules.");
            CharacterInfo other = SEnvir.GetCharacter(name);
            if (other != null && other != character) return GameThread.Error(StatusCodes.Status409Conflict, "name_taken", "Another character has that name.");
            string old = character.CharacterName;
            character.CharacterName = name;
            SEnvir.Log($"[Web Admin] Renamed character {old} -> {name}; by {GameThread.Who(context)}");
            return Results.Ok(new { index, old, name });
        }
    }
}
