using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;
using S = Library.Network.ServerPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// P9-11: removes characters for good that were deleted long ago, with their items, skills and quests. The game itself only
    /// marks a deleted character. Preview first; the database is backed up before anything goes.
    /// </summary>
    public static class CharacterPurgeEndpoints
    {
        public sealed record PurgeRequest(int? Days, int? Count);

        public const int MinDays = 7, MaxDays = 3650;

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/characters/purge").RequireAuthorization();
            g.MapGet("", (int? days) => GameThread.Run(() => Bad(days) ?? Results.Ok(Preview(days.Value))));
            g.MapPost("", (Delegate)((PurgeRequest body, HttpContext c) => Purge(body, c)));
        }

        private static IResult Bad(int? days) => days is >= MinDays and <= MaxDays ? null : GameThread.Invalid($"Days must be {MinDays} to {MaxDays}.");

        /// <summary>Why a character cannot go yet, or null.</summary>
        private static string Keep(CharacterInfo c, HashSet<CharacterInfo> selling)
        {
            if (c.Player != null) return "online";
            if (selling.Contains(c)) return "market"; // the listing names its seller
            // Guild lists name a member by its account's last character, so a guild account keeps one.
            if (c.Account?.GuildMember != null && c.Account.LastCharacter == c && Successor(c) == null) return "guild";
            return null;
        }

        private static CharacterInfo Successor(CharacterInfo c) => c.Account?.Characters.Where(x => x != c && !x.Deleted).OrderByDescending(x => x.LastLogin).FirstOrDefault();

        private static List<(CharacterInfo Character, string Keep)> Due(int days)
        {
            DateTime before = SEnvir.Now.AddDays(-days);
            var selling = SEnvir.AuctionInfoList.Binding.Where(a => a.Character != null).Select(a => a.Character).ToHashSet();
            return SEnvir.CharacterInfoList.Binding.Where(c => c.Deleted && c.DeletedDate != DateTime.MinValue && c.DeletedDate < before)
                .OrderBy(c => c.DeletedDate).Select(c => (c, Keep(c, selling))).ToList();
        }

        private static object Preview(int days)
        {
            var due = Due(days);
            var go = due.Where(d => d.Keep == null).Select(d => d.Character).ToList();
            return new
            {
                days, count = go.Count, items = go.Sum(c => c.Items.Count), deleted = SEnvir.CharacterInfoList.Binding.Count(c => c.Deleted),
                characters = due.OrderBy(d => d.Keep != null).Take(200).Select(d => new
                {
                    index = d.Character.Index, name = d.Character.CharacterName, level = d.Character.Level, @class = d.Character.Class.ToString(), account = d.Character.Account?.EMailAddress,
                    items = d.Character.Items.Count, deletedDate = d.Character.DeletedDate, lastLogin = d.Character.LastLogin, keep = d.Keep,
                }).ToList(),
                kept = due.Count - go.Count,
            };
        }

        private static async Task<IResult> Purge(PurgeRequest body, HttpContext context)
        {
            if (Bad(body?.Days) is IResult bad) return bad;
            int days = body.Days.Value;
            // The backup takes a while; do not make one for a request that is refused anyway.
            IResult check = await GameThread.Run(() => Refusal(days, body.Count));
            if (check != null) return check;

            var (backup, error) = await BackupEndpoints.Make($"before removing {body.Count} characters deleted over {days} days ago", GameThread.Who(context));
            if (error != null) return error;
            return await GameThread.Run(() =>
            {
                if (Refusal(days, body.Count) is IResult changed) return changed;
                int characters = 0, items = 0;
                foreach (var (c, keep) in Due(days))
                {
                    if (keep != null) continue;
                    items += Remove(c);
                    characters++;
                }
                SEnvir.UpdateLead();
                SEnvir.Log($"[Web Admin] {characters} characters deleted over {days} days ago removed for good, with {items} items; backup {backup}; by {GameThread.Who(context)}");
                return Results.Ok(new { removed = characters, items, backup });
            });
        }

        private static IResult Refusal(int days, int? expected)
        {
            int count = Due(days).Count(d => d.Keep == null);
            if (count == 0) return GameThread.Error(StatusCodes.Status409Conflict, "nothing_due", "There is nothing to remove.");
            return count == expected ? null : GameThread.Error(StatusCodes.Status409Conflict, "preview_changed", "The list has changed since the preview; look at it again.");
        }

        /// <summary>Deletes one character and what is only its own. Returns how many items went with it.</summary>
        private static int Remove(CharacterInfo c)
        {
            int items = 0;
            foreach (UserItem item in c.Items.Concat(c.Refines.Select(r => r.Weapon)).Where(i => i != null).ToList())
            {
                ItemEndpoints.DeleteWithGems(item);
                items++;
            }
            c.Discipline?.Delete();
            foreach (FriendInfo f in c.FriendedBy.ToList()) // an online friend's list loses the line at once
            {
                f.Character?.Player?.Enqueue(new S.FriendRemove { Index = f.Index, ObserverPacket = false });
                f.Delete();
            }
            if (c.Account != null && c.Account.LastCharacter == c) c.Account.LastCharacter = Successor(c);
            SEnvir.ForgetCharacter(c);
            c.Delete(); // skills, quests, buffs, belt and milestones go with it
            return items;
        }
    }
}
