using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>P9-10: the words that names may not contain, and the existing names that have one.</summary>
    public static class NameWordEndpoints
    {
        public sealed record WordsRequest(List<string> Words);

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/name-words").RequireAuthorization();
            g.MapGet("", () => GameThread.Run(() => Results.Ok(View())));
            g.MapPut("", (WordsRequest body, HttpContext c) => GameThread.Run(() => Set(body, c)));
        }

        private static object View()
        {
            var hits = new List<object>();
            int total = 0;
            void Add(string kind, int index, string name, string account)
            {
                if (NameFilter.Match(name) is not string word) return;
                if (++total <= 100) hits.Add(new { kind, index, name, word, account });
            }
            if (NameFilter.Words.Count > 0)
            {
                foreach (var c in SEnvir.CharacterInfoList.Binding) if (!c.Deleted) Add("character", c.Index, c.CharacterName, c.Account?.EMailAddress);
                foreach (var gi in SEnvir.GuildInfoList.Binding) Add("guild", gi.Index, gi.GuildName, null);
            }
            return new { words = NameFilter.Words, total, hits };
        }

        private static IResult Set(WordsRequest body, HttpContext context)
        {
            if (body?.Words == null) return GameThread.Invalid("No request body.");
            List<string> words = NameFilter.Clean(body.Words.Select(GameThread.OneLine));
            if (words.Count > NameFilter.MaxWords) return GameThread.Invalid($"At most {NameFilter.MaxWords} words.");
            if (words.FirstOrDefault(w => w.Length > NameFilter.MaxWordLength) is string tooLong)
                return GameThread.Invalid($"A word may have at most {NameFilter.MaxWordLength} characters: {tooLong[..NameFilter.MaxWordLength]}…");
            try { NameFilter.Set(words); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            { return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", "NameWords.json could not be written: " + ex.Message); }
            SEnvir.Log($"[Web Admin] Name word list: {words.Count} words; by {GameThread.Who(context)}");
            return Results.Ok(View());
        }
    }
}
