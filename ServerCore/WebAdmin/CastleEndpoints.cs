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
using S = Library.Network.ServerPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// Castles and sieges (P5-2): owner, running siege, registrations; start / end a siege now (as @STARTCONQUEST /
    /// @ENDCONQUEST), give the castle to a guild or release it (as @TAKECASTLE, but the previous owner is released
    /// first), remove a registration.
    /// </summary>
    public static class CastleEndpoints
    {
        public record OwnerRequest(int? Guild);

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/castles").RequireAuthorization();
            g.MapGet("", () => GameThread.Run(List));
            g.MapPost("/{index:int}/start", (int index, HttpContext c) => GameThread.Run(() => Start(index, c)));
            g.MapPost("/{index:int}/end", (int index, HttpContext c) => GameThread.Run(() => End(index, c)));
            g.MapPost("/{index:int}/owner", (int index, OwnerRequest body, HttpContext c) => GameThread.Run(() => SetOwner(index, body, c)));
            g.MapPost("/{index:int}/registrations/{registration:int}/remove", (int index, int registration, HttpContext c) => GameThread.Run(() => RemoveRegistration(index, registration, c)));
        }

        private static CastleInfo Find(int index) => SEnvir.CastleInfoList?.Binding.FirstOrDefault(x => x.Index == index);

        private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

        private static object Row(CastleInfo c)
        {
            GuildInfo owner = SEnvir.GuildInfoList.Binding.FirstOrDefault(x => x.Castle == c);
            ConquestWar war = SEnvir.ConquestWars.FirstOrDefault(x => x.Castle == c);
            var registrations = SEnvir.UserConquestList.Binding.Where(x => x.Castle == c && x.Guild != null)
                .OrderBy(x => x.WarDate)
                .Select(x => new { index = x.Index, guild = x.Guild.GuildName, guildIndex = x.Guild.Index, warDate = Utc(x.WarDate.Date + c.StartTime) }).ToList();
            return new
            {
                index = c.Index,
                name = c.Name,
                map = c.Map?.Description,
                mapIndex = c.Map?.Index,
                startTime = c.StartTime.ToString(@"hh\:mm"),
                durationMinutes = (int)c.Duration.TotalMinutes,
                discount = c.Discount,
                owner = owner == null ? null : new { index = owner.Index, name = owner.GuildName },
                atWar = war != null,
                warEnds = war == null ? (DateTime?)null : Utc(war.EndTime),
                participants = war?.Participants.Select(p => p.GuildName).ToList(),
                registrations,
            };
        }

        private static IResult List() =>
            Results.Ok(SEnvir.CastleInfoList.Binding.OrderBy(c => c.Index).Select(Row).ToList());

        private static IResult Start(int index, HttpContext context)
        {
            CastleInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Castle");
            if (c.Map == null) return GameThread.Error(StatusCodes.Status409Conflict, "no_map", "The castle has no map.");
            if (SEnvir.ConquestWars.Any(x => x.Castle == c)) return GameThread.Error(StatusCodes.Status409Conflict, "at_war", "The siege is already running.");
            SEnvir.StartConquest(c, true);
            SEnvir.Log($"[Web Admin] Siege started: {c.Name}; by {GameThread.Who(context)}");
            return Results.Ok(Row(c));
        }

        private static IResult End(int index, HttpContext context)
        {
            CastleInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Castle");
            ConquestWar war = SEnvir.ConquestWars.FirstOrDefault(x => x.Castle == c);
            if (war == null) return GameThread.Error(StatusCodes.Status409Conflict, "not_at_war", "No siege is running.");
            war.EndWar();
            SEnvir.Log($"[Web Admin] Siege ended: {c.Name}; by {GameThread.Who(context)}");
            return Results.Ok(Row(c));
        }

        private static void Tell(Func<SConnection, string> text)
        {
            foreach (SConnection con in SEnvir.Connections)
                if (con.Stage == GameStage.Game || con.Stage == GameStage.Observer)
                    con.ReceiveChat(text(con), MessageType.System);
        }

        private static IResult SetOwner(int index, OwnerRequest body, HttpContext context)
        {
            CastleInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Castle");
            if (SEnvir.ConquestWars.Any(x => x.Castle == c)) return GameThread.Error(StatusCodes.Status409Conflict, "at_war", "End the siege before changing the owner.");
            GuildInfo guild = null;
            if (body?.Guild != null)
            {
                guild = SEnvir.GuildInfoList.Binding.FirstOrDefault(x => x.Index == body.Guild.Value);
                if (guild == null) return GameThread.NotFound("Guild");
                if (guild.StarterGuild || guild == SEnvir.StarterGuild) return GameThread.Error(StatusCodes.Status409Conflict, "starter_guild", "The starter guild new players join cannot own a castle.");
                if (guild.Castle != null && guild.Castle != c)
                    return GameThread.Error(StatusCodes.Status409Conflict, "owns_castle", $"The guild already owns {guild.Castle.Name}.");
            }

            GuildInfo previous = SEnvir.GuildInfoList.Binding.FirstOrDefault(x => x.Castle == c);
            if (previous == guild) return Results.Ok(Row(c));
            if (previous != null)
            {
                previous.Castle = null;
                Tell(con => string.Format(con.Language.ConquestLost, previous.GuildName, c.Name));
            }
            if (guild != null)
            {
                guild.Castle = c;
                // A guild does not attack its own castle: drop its registration for this one.
                foreach (UserConquest reg in SEnvir.UserConquestList.Binding.Where(x => x.Guild == guild && x.Castle == c).ToList())
                {
                    guild.Conquest = null; reg.Guild = null; reg.Castle = null; reg.Delete();
                }
                Tell(con => string.Format(con.Language.ConquestCapture, guild.GuildName, c.Name));
            }
            SEnvir.Broadcast(new S.GuildCastleInfo
            {
                Index = c.Index,
                Owner = guild?.GuildName ?? string.Empty,
                Flag = guild?.Flag ?? 0,
                Colour = guild?.Colour ?? System.Drawing.Color.White,
            });
            foreach (PlayerObject user in SEnvir.Players)
                user.ApplyCastleBuff();
            SEnvir.Log($"[Web Admin] Castle {c.Name}: owner {(guild?.GuildName ?? "none")} (was {(previous?.GuildName ?? "none")}); by {GameThread.Who(context)}");
            return Results.Ok(Row(c));
        }

        private static IResult RemoveRegistration(int index, int registration, HttpContext context)
        {
            CastleInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Castle");
            UserConquest reg = SEnvir.UserConquestList.Binding.FirstOrDefault(x => x.Index == registration && x.Castle == c);
            if (reg == null) return GameThread.NotFound("Registration");
            GuildInfo guild = reg.Guild;
            reg.Guild = null;
            reg.Castle = null;
            reg.Delete();
            foreach (GuildMemberInfo member in guild?.Members ?? Enumerable.Empty<GuildMemberInfo>())
                member.Account?.Connection?.Enqueue(new S.GuildConquestDate { Index = c.Index, WarTime = TimeSpan.MinValue, ObserverPacket = false });
            SEnvir.Log($"[Web Admin] Castle {c.Name}: registration of {guild?.GuildName} removed; by {GameThread.Who(context)}");
            return Results.Ok(Row(c));
        }
    }
}
