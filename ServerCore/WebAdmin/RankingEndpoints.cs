using System;
using System.Linq;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Rankings (P5-8): the game's own ranking list (SEnvir.Rankings, kept sorted by level and experience), by class,
    /// optionally online only — the same order players see in the ranking window, without its side effects
    /// (opening the game window stores the player's rank and may reset rank changes).
    /// </summary>
    public static class RankingEndpoints
    {
        public static void Map(IEndpointRouteBuilder app)
        {
            app.MapGet("/api/rankings", (string @class, bool? online, int? page, int? pageSize) => GameThread.Run(() => List(@class, online ?? false, page, pageSize))).RequireAuthorization();
        }

        private static bool Fits(CharacterInfo c, RequiredClass filter) => c.Class switch
        {
            MirClass.Warrior => (filter & RequiredClass.Warrior) != 0,
            MirClass.Wizard => (filter & RequiredClass.Wizard) != 0,
            MirClass.Taoist => (filter & RequiredClass.Taoist) != 0,
            MirClass.Assassin => (filter & RequiredClass.Assassin) != 0,
            _ => false,
        };

        private static Microsoft.AspNetCore.Http.IResult List(string cls, bool onlineOnly, int? page, int? pageSize)
        {
            RequiredClass filter = RequiredClass.All;
            if (!string.IsNullOrWhiteSpace(cls) && !Enum.TryParse(cls, true, out filter)) return GameThread.Invalid("Unknown class.");
            int size = Math.Clamp(pageSize ?? 50, 1, 200);
            int pageNo = Math.Max(page ?? 1, 1);
            int skip = (pageNo - 1) * size;

            var rows = new System.Collections.Generic.List<object>();
            int rank = 0, total = 0;
            foreach (CharacterInfo c in SEnvir.Rankings)
            {
                if (c.Deleted || !Fits(c, filter) || SEnvir.HiddenFromRanking(c)) continue;
                rank++;
                if (onlineOnly && c.Player == null) continue;
                total++;
                if (total <= skip || rows.Count >= size) continue;
                c.RankChange.TryGetValue(filter, out int change);
                rows.Add(new
                {
                    rank,
                    index = c.Index,
                    name = c.CharacterName,
                    @class = c.Class.ToString(),
                    level = c.Level,
                    rebirth = c.Rebirth,
                    experience = c.Experience,
                    maxExperience = c.Level >= Globals.ExperienceList.Count ? 0 : Globals.ExperienceList[c.Level],
                    online = c.Player != null,
                    guild = c.Account?.GuildMember?.Guild?.GuildName,
                    change,
                });
            }
            return Microsoft.AspNetCore.Http.Results.Ok(new { @class = filter.ToString(), online = onlineOnly, total, page = pageNo, pageSize = size, topLimit = Config.RankingTopLimit, items = rows });
        }
    }
}
