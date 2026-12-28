using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
            g.MapGet("", () => View());
            g.MapPut("", (WordsRequest body, HttpContext c) => View(() => Set(body, c)));
        }

        /// <summary>The list and the names that have a word. Thousands of words times all names takes long: only the copying is done in the game loop.</summary>
        private static async Task<IResult> View(Func<IResult> first = null)
        {
            var names = new List<(string Kind, int Index, string Name, string Account)>();
            IResult read = await GameThread.Run(() =>
            {
                if (first?.Invoke() is IResult refused) return refused;
                if (NameFilter.Words.Count > 0)
                {
                    names.AddRange(SEnvir.CharacterInfoList.Binding.Where(c => !c.Deleted).Select(c => ("character", c.Index, c.CharacterName, c.Account?.EMailAddress)));
                    names.AddRange(SEnvir.GuildInfoList.Binding.Select(x => ("guild", x.Index, x.GuildName, (string)null)));
                }
                return Results.Ok();
            });
            if (read is not Microsoft.AspNetCore.Http.HttpResults.Ok) return read;
            return await Task.Run(() =>
            {
                var hits = names.AsParallel().AsOrdered().Select(n => (n.Kind, n.Index, n.Name, n.Account, Word: NameFilter.Match(n.Name))).Where(n => n.Word != null).ToList();
                return Results.Ok(new
                {
                    words = NameFilter.Words, total = hits.Count,
                    hits = hits.Take(100).Select(h => new { kind = h.Kind, index = h.Index, name = h.Name, word = h.Word, account = h.Account }).ToList(),
                });
            });
        }

        /// <summary>Saves the list; why not, or null.</summary>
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
            return null;
        }
    }
}
