using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Library;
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
            g.MapGet("/progress", () => { lock (JobLock) return Results.Ok(View(_job)); });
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

        private static HashSet<CharacterInfo> Selling() => SEnvir.AuctionInfoList.Binding.Where(a => a.Character != null).Select(a => a.Character).ToHashSet();

        /// <summary>What goes with a character: its bag and equipment, and a weapon that is still being refined.</summary>
        private static List<UserItem> ItemsOf(CharacterInfo c) => c.Items.Concat(c.Refines.Select(r => r.Weapon)).Where(i => i != null).Distinct().ToList();

        private static List<(CharacterInfo Character, string Keep)> Due(int days)
        {
            DateTime before = SEnvir.Now.AddDays(-days);
            var selling = Selling();
            return SEnvir.CharacterInfoList.Binding.Where(c => c.Deleted && c.DeletedDate != DateTime.MinValue && c.DeletedDate < before)
                .OrderBy(c => c.DeletedDate).Select(c => (c, Keep(c, selling))).ToList();
        }

        private static object Preview(int days)
        {
            var due = Due(days);
            var go = due.Where(d => d.Keep == null).Select(d => d.Character).ToList();
            return new
            {
                days, count = go.Count, items = go.Sum(c => ItemsOf(c).Count), deleted = SEnvir.CharacterInfoList.Binding.Count(c => c.Deleted),
                characters = due.OrderBy(d => d.Keep != null).Take(200).Select(d => new
                {
                    index = d.Character.Index, name = d.Character.CharacterName, level = d.Character.Level, @class = d.Character.Class.ToString(), account = d.Character.Account?.EMailAddress,
                    items = ItemsOf(d.Character).Count, deletedDate = d.Character.DeletedDate, lastLogin = d.Character.LastLogin, keep = d.Keep,
                }).ToList(),
                kept = due.Count - go.Count,
            };
        }

        /// <summary>One removal. It runs beside the game in short pieces, so the players do not notice it; the page asks how far it is.</summary>
        private sealed class Job
        {
            public int Total, Done, Items;
            public string Backup, Message;
            public bool Finished;
        }

        private static readonly object JobLock = new();
        private static Job _job;
        private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(30); // of the game loop's time per piece

        private static object View(Job job) => job == null ? new { running = false, total = 0, done = 0, items = 0, backup = (string)null, message = (string)null }
            : new { running = !job.Finished, total = job.Total, done = job.Done, items = job.Items, backup = job.Backup, message = job.Message };

        private static async Task<IResult> Purge(PurgeRequest body, HttpContext context)
        {
            if (Bad(body?.Days) is IResult bad) return bad;
            int days = body.Days.Value;
            // The backup takes a while; do not make one for a request that is refused anyway.
            IResult check = await GameThread.Run(() => Refusal(days, body.Count) ?? Results.Ok());
            if (check is not Microsoft.AspNetCore.Http.HttpResults.Ok) return check;

            var job = new Job { Total = body.Count.Value };
            lock (JobLock)
            {
                if (_job is { Finished: false }) return GameThread.Error(StatusCodes.Status409Conflict, "purge_busy", "Characters are already being removed.");
                _job = job;
            }
            string who = GameThread.Who(context); // now: the request is over when the work runs
            SEnvir.Log($"[Web Admin] Removing {job.Total} characters deleted over {days} days ago started; by {who}");
            _ = Task.Run(() => Work(job, days, who));
            return Results.Accepted("/api/characters/purge/progress", View(job));
        }

        private static async Task Work(Job job, int days, string who)
        {
            try
            {
                var (backup, error) = await BackupEndpoints.Make($"before removing {job.Total} characters deleted over {days} days ago", who, mustBeCurrent: true);
                job.Backup = backup;
                if (error != null) { job.Message = (error as IValueHttpResult)?.Value is { } v ? v.GetType().GetProperty("message")?.GetValue(v) as string ?? "The backup failed." : "The backup failed."; return; }

                List<CharacterInfo> due = null;
                ILookup<CharacterInfo, UserMilestoneLog> logs = null;
                ILookup<CharacterInfo, UserConquestStats> stats = null;
                var world = await MainThreadDispatcher.InvokeAsync(() =>
                {
                    due = Due(days).Where(d => d.Keep == null).Select(d => d.Character).ToList();
                    // These two lists can be long: gone through once here, not once for each character.
                    var going = due.ToHashSet();
                    logs = SEnvir.UserMilestoneLogList.Binding.Where(l => l.Player != null && going.Contains(l.Player)).ToLookup(l => l.Player);
                    stats = SEnvir.UserConquestStatsList.Binding.Where(x => x.Character != null && going.Contains(x.Character)).ToLookup(x => x.Character);
                    return SEnvir.CharacterInfoList;
                });
                if (due.Count != job.Total) { job.Message = "The list has changed since the preview; look at it again."; return; }

                for (int next = 0; next < due.Count;)
                {
                    next = await MainThreadDispatcher.InvokeAsync(() =>
                    {
                        if (SEnvir.CharacterInfoList != world) return -1; // the world was started again: these are the old one's
                        var selling = Selling();
                        long until = Environment.TickCount64 + (long)Slice.TotalMilliseconds;
                        int at = next;
                        do
                        {
                            CharacterInfo c = due[at++];
                            // It may have been restored, or a listing made, since the list was taken.
                            if (!c.Deleted || c.DeletedDate == DateTime.MinValue || c.DeletedDate >= SEnvir.Now.AddDays(-days) || Keep(c, selling) != null) continue;
                            job.Items += Remove(c, logs[c], stats[c]);
                            job.Done++;
                        } while (at < due.Count && Environment.TickCount64 < until);
                        return at;
                    });
                    if (next < 0) { job.Message = "The game world was restarted before all were removed."; break; }
                    await Task.Delay(20); // the game's turn
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException || ex is InvalidOperationException && !MainThreadDispatcher.IsRunning) { job.Message = "The game world stopped before all were removed."; }
            catch (Exception ex) { job.Message = ex.Message; SEnvir.Log($"[Web Admin] Removing characters failed: {ex}"); }
            finally
            {
                if (job.Done > 0)
                {
                    try { await MainThreadDispatcher.InvokeAsync(SEnvir.UpdateLead); } catch (Exception) { } // the world is stopping: worked out again at its start
                }
                SEnvir.Log($"[Web Admin] {job.Done} of {job.Total} characters deleted over {days} days ago removed for good, with {job.Items} items; backup {job.Backup ?? "none"}{(job.Message == null ? "" : "; " + job.Message)}; by {who}");
                job.Finished = true;
            }
        }

        private static IResult Refusal(int days, int? expected)
        {
            int count = Due(days).Count(d => d.Keep == null);
            if (count == 0) return GameThread.Error(StatusCodes.Status409Conflict, "nothing_due", "There is nothing to remove.");
            return count == expected ? null : GameThread.Error(StatusCodes.Status409Conflict, "preview_changed", "The list has changed since the preview; look at it again.");
        }

        /// <summary>Deletes one character and what is only its own. Returns how many items went with it.</summary>
        private static int Remove(CharacterInfo c, IEnumerable<UserMilestoneLog> logs, IEnumerable<UserConquestStats> stats)
        {
            Widow(c);
            int items = 0;
            foreach (UserItem item in ItemsOf(c))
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
            SEnvir.ForgetCharacter(c, logs, stats);
            c.Delete(); // skills, quests, buffs, belt and milestones go with it
            return items;
        }

        /// <summary>
        /// Deleting a character in the game does not end its marriage. The other side's wedding ring cannot be taken off, dropped
        /// or sold while it is one, and its divorce needs a partner: end the marriage as the game does, or the ring stays stuck.
        /// </summary>
        private static void Widow(CharacterInfo c)
        {
            CharacterInfo partner = c.Partner;
            if (partner == null) return;
            if (partner.Player != null) partner.Player.MarriageLeave();
            else foreach (UserItem item in partner.Items) item.Flags &= ~UserItemFlags.Marriage;
            c.Partner = null;
            if (partner.Partner == c) partner.Partner = null;
        }
    }
}
