using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;
using Server.Envir.Commands;
using Server.Models;

namespace Server.WebAdmin
{
    /// <summary>
    /// P5-13 item 7: run game commands (@MAKE, @MOVE, @KICK, the Chinese names ...) from the web. A command needs a
    /// character to act as, which must be online; it runs with the web admin's game master level (the master password
    /// counts as 超级管理员, an admin account as at least 管理员) and its replies come back to the page.
    /// </summary>
    public static class GmCommandEndpoints
    {
        public record RunRequest(string Character, string Command);

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/gm").RequireAuthorization();
            // Typed on purpose: a lambda taking only HttpContext and returning a Task is taken as a RequestDelegate, whose
            // result (the IResult) is thrown away (an empty 200).
            g.MapGet("/commands", (Func<HttpContext, Task<IResult>>)(x => GameThread.Run(() => Commands(x))));
            g.MapPost("/run", (RunRequest body, HttpContext x) => GameThread.Run(() => RunCommand(body, x)));
        }

        /// <summary>The game master level a web admin plays commands with.</summary>
        private static GMLevel LevelOf(HttpContext context)
        {
            string email = GameThread.Account(context);
            if (email == null) return GMLevel.SuperAdmin; // master password
            AccountInfo account = SEnvir.AccountInfoList?.Binding.FirstOrDefault(a => string.Equals(a.EMailAddress, email, StringComparison.OrdinalIgnoreCase));
            GMLevel level = account == null ? GMLevel.Admin : CommandLevels.Rank(account);
            return level < GMLevel.Admin ? GMLevel.Admin : level;
        }

        private static IResult Commands(HttpContext context)
        {
            GMLevel mine = LevelOf(context);
            var body = new
            {
                level = mine.ToString(),
                levelName = CommandLevels.Name(mine),
                commands = WebCommands.List().Select(c => new
                {
                    name = c.Name,
                    kind = c.Kind,
                    level = c.Level.ToString(),
                    levelName = CommandLevels.Name(c.Level),
                    allowed = c.Level <= mine,
                    parameters = c.Parameters,
                    aliases = c.Aliases,
                    alone = c.NoCharacter,
                }).ToList(),
                online = SEnvir.Players.Where(p => p?.Character != null).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(p => new { index = p.Character.Index, name = p.Name, level = p.Level, map = p.CurrentMap?.Info?.Description }).ToList(), // built here, on the game thread
            };
            return Results.Ok(body);
        }

        private static IResult RunCommand(RunRequest body, HttpContext context)
        {
            string line = body?.Command?.Trim() ?? "";
            if (line.StartsWith("@")) line = line.Substring(1).TrimStart();
            if (line.Length == 0) return GameThread.Invalid("Type a command.");
            if (line.Length > 500) return GameThread.Invalid("The command is too long.");
            string who = body?.Character?.Trim() ?? "";
            if (who.Length == 0)
            {
                if (!WebCommands.RunsAlone(line)) return GameThread.Invalid("Choose an online character to run the command as.");
                GMLevel own = LevelOf(context);
                List<string> replies = WebCommands.RunAlone(line, own);
                SEnvir.Log($"[Web Admin] Command @{GameThread.OneLine(line)} without a character ({CommandLevels.Name(own)}); by {GameThread.Who(context)}");
                return Results.Ok(new { character = (string)null, command = "@" + line, messages = replies });
            }

            PlayerObject player = int.TryParse(who, out int index)
                ? SEnvir.Players.FirstOrDefault(p => p?.Character?.Index == index)
                : SEnvir.GetPlayerByCharacter(who);
            if (player?.Connection == null)
                return GameThread.Error(StatusCodes.Status404NotFound, "not_online", "No online player has this character.");

            GMLevel level = LevelOf(context);
            List<string> said = WebCommands.Run(player, line, level);
            SEnvir.Log($"[Web Admin] Command @{GameThread.OneLine(line)} as {player.Name} ({CommandLevels.Name(level)}); by {GameThread.Who(context)}");
            return Results.Ok(new { character = player.Name, command = "@" + line, messages = said });
        }
    }
}
