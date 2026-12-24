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
    /// A character's progress data (2026-12-24, gap list items 1-6): quests, discipline, milestones, friends and blocks,
    /// weapons at the refiner, and the account's drop progress and store purchases. Changes to an online player go to
    /// the client with the game's own packets; what has no packet (removing a milestone or discipline, a block list
    /// at character select) is refused until the account logs out.
    /// </summary>
    public static class CharacterDataEndpoints
    {
        public record DisciplineEdit(int? Level, long? Experience);

        public static void Map(IEndpointRouteBuilder app)
        {
            var c = app.MapGroup("/api/characters/{index:int}").RequireAuthorization();
            c.MapGet("/progress", (int index) => GameThread.Run(() => Progress(index)));
            c.MapPost("/quests/{quest:int}/finish-tasks", (int index, int quest, HttpContext x) => GameThread.Run(() => FinishTasks(index, quest, x)));
            c.MapPost("/quests/{quest:int}/complete", (int index, int quest, HttpContext x) => GameThread.Run(() => CompleteQuest(index, quest, x)));
            c.MapPost("/quests/{quest:int}/remove", (int index, int quest, HttpContext x) => GameThread.Run(() => RemoveQuest(index, quest, x)));
            c.MapPut("/discipline", (int index, DisciplineEdit body, HttpContext x) => GameThread.Run(() => EditDiscipline(index, body, x)));
            c.MapPost("/discipline/remove", (int index, HttpContext x) => GameThread.Run(() => RemoveDiscipline(index, x)));
            c.MapPost("/milestones/{milestone:int}/remove", (int index, int milestone, HttpContext x) => GameThread.Run(() => RemoveMilestone(index, milestone, x)));
            c.MapPost("/friends/{friend:int}/remove", (int index, int friend, HttpContext x) => GameThread.Run(() => RemoveFriend(index, friend, x)));
            c.MapPost("/blocks/{block:int}/remove", (int index, int block, HttpContext x) => GameThread.Run(() => RemoveBlock(index, block, x)));
            c.MapPost("/refines/{refine:int}/finish", (int index, int refine, HttpContext x) => GameThread.Run(() => FinishRefine(index, refine, x)));
            c.MapPost("/refines/{refine:int}/return", (int index, int refine, HttpContext x) => GameThread.Run(() => ReturnRefine(index, refine, x)));
        }

        private static CharacterInfo Find(int index) => SEnvir.CharacterInfoList?.Binding.FirstOrDefault(c => c.Index == index);

        private static DateTime? When(DateTime value) =>
            value == DateTime.MinValue ? null : DateTime.SpecifyKind(value, DateTimeKind.Utc);

        /// <summary>The account is at character select: the client has data the web cannot update there.</summary>
        private static bool AtSelect(CharacterInfo c) => c.Player == null && c.Account?.Connection != null;

        private static IResult Online(string what) =>
            GameThread.Error(StatusCodes.Status409Conflict, "needs_logout", $"The game has no way to tell a logged-in client about {what}; log the account out first.");

        private static IEnumerable<UserQuest> Quests(CharacterInfo c) =>
            c.Quests.Concat(c.Account?.Quests ?? Enumerable.Empty<UserQuest>());

        private static string TaskTarget(QuestTask t) =>
            t.ItemParameter?.ItemName
            ?? (t.MonsterDetails.Count > 0 ? string.Join(", ", t.MonsterDetails.Where(m => m.Monster != null).Select(m => m.Monster.MonsterName).Distinct()) : null)
            ?? t.RegionParameter?.ServerDescription
            ?? t.MobDescription;

        private static object QuestView(UserQuest q) => new
        {
            index = q.Index,
            quest = q.QuestInfo?.Index,
            name = q.QuestInfo?.QuestName ?? "?",
            type = q.QuestInfo?.QuestType.ToString(),
            account = q.Account != null, // account-wide quest (shared by the account's characters)
            completed = q.Completed,
            ready = !q.Completed && q.QuestInfo != null && q.IsComplete,
            track = q.Track,
            taken = When(q.DateTaken),
            done = When(q.DateCompleted),
            finishNpc = q.QuestInfo?.FinishNPC?.NPCName,
            tasks = (q.QuestInfo?.Tasks ?? Enumerable.Empty<QuestTask>()).Select(t => new
            {
                task = t.Task.ToString(),
                target = TaskTarget(t),
                amount = t.Amount,
                progress = q.Tasks.FirstOrDefault(x => x.Task == t)?.Amount ?? 0,
            }).ToList(),
        };

        private static string MilestoneTarget(UserMilestoneLog l) =>
            l.Item?.ItemName ?? l.Monster?.MonsterName ?? l.Currency?.Name ?? l.Region?.ServerDescription ?? l.Instance?.Name
            ?? l.Quest?.QuestName ?? l.Magic?.Name ?? l.Player?.CharacterName;

        private static IResult Progress(int index)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            AccountInfo a = c.Account;
            UserDiscipline d = c.Discipline;
            int maxDiscipline = SEnvir.DisciplineInfoList.Binding.Count == 0 ? 0 : SEnvir.DisciplineInfoList.Binding.Max(x => x.Level);
            DisciplineInfo next = SEnvir.DisciplineInfoList.Binding.FirstOrDefault(x => x.Level == (d?.Level ?? 0) + 1);

            return Results.Ok(new
            {
                online = c.Player != null,
                atSelect = AtSelect(c),
                quests = Quests(c).Where(q => q != null).OrderBy(q => q.Completed).ThenByDescending(q => q.DateTaken).Select(QuestView).ToList(),
                discipline = new
                {
                    level = d?.Level ?? 0,
                    maxLevel = maxDiscipline,
                    levels = SEnvir.DisciplineInfoList.Binding.OrderBy(x => x.Level).Select(x => x.Level).ToList(),
                    experience = d?.Experience ?? 0,
                    nextExperience = next?.RequiredExperience,
                    focus = d?.Info?.FocusPoints ?? 0,
                    magics = d == null ? new List<object>() : d.Magics.Where(m => m?.Info != null).Select(m => (object)new { name = m.Info.Name, magic = m.Info.Magic.ToString(), level = m.Level }).ToList(),
                },
                milestones = c.Milestones.Where(m => m?.Info != null).OrderByDescending(m => m.DateEarned).Select(m => new
                {
                    index = m.Index, title = m.Info.Title, category = m.Info.Category, grade = m.Info.Grade.ToString(),
                    earned = When(m.DateEarned), active = m.Active, claimed = m.Claimed,
                }).ToList(),
                milestoneLogs = c.MilestoneLogs.Where(l => l != null).OrderBy(l => l.Type).ThenByDescending(l => l.Count).Select(l => new
                {
                    type = l.Type.ToString(), target = MilestoneTarget(l), count = l.Count,
                }).ToList(),
                friends = c.Friends.Where(f => f != null).OrderBy(f => f.FriendName).Select(f => new
                {
                    index = f.Index, name = f.FriendName, character = f.FriendedCharacter?.Index, online = f.FriendedCharacter?.Player != null,
                }).ToList(),
                friendedBy = c.FriendedBy.Where(f => f?.Character != null).OrderBy(f => f.Character.CharacterName).Select(f => new
                {
                    name = f.Character.CharacterName, character = f.Character.Index,
                }).ToList(),
                blocks = (a?.BlockingList ?? Enumerable.Empty<BlockInfo>()).Where(b => b != null).OrderBy(b => b.BlockedName).Select(b => new
                {
                    index = b.Index, name = b.BlockedName, account = b.BlockedAccount?.EMailAddress,
                }).ToList(),
                blockedBy = (a?.BlockedByList ?? Enumerable.Empty<BlockInfo>()).Count(b => b != null),
                refines = c.Refines.Where(r => r?.Weapon != null).OrderBy(r => r.RetrieveTime).Select(r => new
                {
                    index = r.Index, weapon = r.Weapon.Info?.ItemName, type = r.Type.ToString(), quality = r.Quality.ToString(),
                    chance = r.Chance, maxChance = r.MaxChance, retrieve = When(r.RetrieveTime), ready = SEnvir.Now >= r.RetrieveTime,
                }).ToList(),
                drops = (a?.UserDrops ?? Enumerable.Empty<UserDrop>()).Where(x => x?.Item != null).OrderByDescending(x => x.DropCount).ThenByDescending(x => x.Progress).Select(x => new
                {
                    item = x.Item.ItemName, progress = x.Progress, dropCount = x.DropCount,
                }).ToList(),
                fortunes = (a?.Fortunes ?? Enumerable.Empty<UserFortuneInfo>()).Where(x => x?.Item != null).Select(x => new
                {
                    item = x.Item.ItemName, progress = x.DropProgress, dropCount = x.DropCount, checkedAt = When(x.CheckTime),
                }).ToList(),
                purchases = (a?.StoreSales ?? Enumerable.Empty<GameStoreSale>()).Where(x => x != null).OrderByDescending(x => x.Date).Take(200).Select(x => new
                {
                    date = When(x.Date), item = x.Item?.ItemName, count = x.Count, price = x.Price, huntGold = x.HuntGold,
                }).ToList(),
                purchaseCount = a?.StoreSales.Count ?? 0,
            });
        }

        private static UserQuest FindQuest(CharacterInfo c, int quest) => Quests(c).FirstOrDefault(q => q != null && q.Index == quest);

        private static void SendQuest(CharacterInfo c, UserQuest q)
        {
            // Account quests are shown by whichever of the account's characters is in the game.
            PlayerObject p = c.Player ?? c.Account?.Connection?.Player;
            if (p != null && (q.Character == p.Character || q.Account == p.Character.Account))
                p.Enqueue(new S.QuestChanged { Quest = q.ToClientInfo() });
        }

        private static PlayerObject QuestOwnerOnline(CharacterInfo c, UserQuest q) =>
            q.Account != null ? c.Account?.Connection?.Player : c.Player;

        private static IResult FinishTasks(int index, int quest, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            UserQuest q = FindQuest(c, quest);
            if (q?.QuestInfo == null) return GameThread.NotFound("Quest");
            if (q.Completed) return GameThread.Error(StatusCodes.Status409Conflict, "completed", "The quest is already completed.");
            if (QuestOwnerOnline(c, q) == null && c.Account?.Connection != null) return Online("quests");

            foreach (QuestTask task in q.QuestInfo.Tasks)
            {
                UserQuestTask userTask = q.Tasks.FirstOrDefault(x => x.Task == task);
                if (userTask == null)
                {
                    userTask = SEnvir.UserQuestTaskList.CreateNewObject();
                    userTask.Task = task;
                    userTask.Quest = q;
                }
                userTask.Amount = task.Amount;
            }
            SendQuest(c, q);
            SEnvir.Log($"[Web Admin] Quest objectives done: {q.QuestInfo.QuestName} for {c.CharacterName}; by {GameThread.Who(context)}");
            return Results.Ok(QuestView(q));
        }

        private static IResult CompleteQuest(int index, int quest, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            UserQuest q = FindQuest(c, quest);
            if (q?.QuestInfo == null) return GameThread.NotFound("Quest");
            if (q.Completed) return GameThread.Error(StatusCodes.Status409Conflict, "completed", "The quest is already completed.");
            if (QuestOwnerOnline(c, q) == null && c.Account?.Connection != null) return Online("quests");

            // As the game does on hand-in, without the rewards: the next quest of a chain becomes available.
            q.Track = false;
            q.Completed = true;
            q.DateCompleted = SEnvir.Now;
            SendQuest(c, q);
            SEnvir.Log($"[Web Admin] Quest completed (no rewards): {q.QuestInfo.QuestName} for {c.CharacterName}; by {GameThread.Who(context)}");
            return Results.Ok(QuestView(q));
        }

        private static IResult RemoveQuest(int index, int quest, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            UserQuest q = FindQuest(c, quest);
            if (q == null) return GameThread.NotFound("Quest");
            PlayerObject p = QuestOwnerOnline(c, q);
            if (p == null && c.Account?.Connection != null) return Online("quests");

            string name = q.QuestInfo?.QuestName;
            // Quest items stop counting for it (the game keeps this link on the item only while the quest exists).
            foreach (UserItem item in c.Items.Concat(c.Account?.Items ?? Enumerable.Empty<UserItem>()))
                if (item?.UserTask?.Quest == q) item.UserTask = null;
            q.Delete();
            p?.Enqueue(new S.QuestCancelled { Index = quest });
            SEnvir.Log($"[Web Admin] Quest removed: {name} from {c.CharacterName} (can be taken again); by {GameThread.Who(context)}");
            return Results.NoContent();
        }

        private static IResult EditDiscipline(int index, DisciplineEdit body, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            if (body == null || (body.Level == null && body.Experience == null)) return GameThread.Invalid("Give a level or an experience.");
            if (AtSelect(c)) return Online("discipline");
            if (body.Experience < 0) return GameThread.Invalid("Experience cannot be negative.");

            DisciplineInfo info = null;
            if (body.Level != null)
            {
                info = SEnvir.DisciplineInfoList.Binding.FirstOrDefault(x => x.Level == body.Level);
                if (info == null) return GameThread.Invalid("No discipline level " + body.Level + " is defined.");
            }

            UserDiscipline d = c.Discipline;
            if (d == null)
            {
                if (info == null) return GameThread.Error(StatusCodes.Status409Conflict, "no_discipline", "The character has no discipline yet; set a level.");
                d = SEnvir.UserDisciplineList.CreateNewObject();
                c.Discipline = d;
            }
            int old = d.Level;
            if (info != null) { d.Info = info; d.Level = info.Level; }
            if (body.Experience != null) d.Experience = body.Experience.Value;

            // Discipline skills come with the levels in the game (raising it at the NPC); the web changes only level and experience.
            if (c.Player != null)
            {
                c.Player.RefreshStats();
                c.Player.Enqueue(new S.DisciplineUpdate { Discipline = d.ToClientInfo() });
            }
            SEnvir.Log($"[Web Admin] Discipline: {c.CharacterName} level {old} -> {d.Level}, experience {d.Experience}; by {GameThread.Who(context)}");
            return Results.Ok(new { level = d.Level, experience = d.Experience });
        }

        private static IResult RemoveDiscipline(int index, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            if (c.Discipline == null) return GameThread.Error(StatusCodes.Status409Conflict, "no_discipline", "The character has no discipline.");
            // Its skills go with it, and the game cannot take a skill back from a client.
            if (c.Account?.Connection != null) return Online("removed skills");

            int level = c.Discipline.Level;
            c.Discipline.Delete();
            c.Discipline = null;
            SEnvir.Log($"[Web Admin] Discipline removed: {c.CharacterName} (was level {level}); by {GameThread.Who(context)}");
            return Results.NoContent();
        }

        private static IResult RemoveMilestone(int index, int milestone, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            UserMilestone m = c.Milestones.FirstOrDefault(x => x != null && x.Index == milestone);
            if (m == null) return GameThread.NotFound("Milestone");
            if (c.Account?.Connection != null) return Online("removed milestones");

            string title = m.Info?.Title;
            m.Delete();
            SEnvir.Log($"[Web Admin] Milestone removed: {title} from {c.CharacterName}; by {GameThread.Who(context)}");
            return Results.NoContent();
        }

        private static IResult RemoveFriend(int index, int friend, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            FriendInfo f = c.Friends.FirstOrDefault(x => x != null && x.Index == friend);
            if (f == null) return GameThread.NotFound("Friend");
            if (AtSelect(c)) return Online("friends");

            string name = f.FriendName;
            f.Delete();
            c.Player?.Enqueue(new S.FriendRemove { Index = friend, ObserverPacket = false });
            SEnvir.Log($"[Web Admin] Friend removed: {name} from {c.CharacterName}'s list; by {GameThread.Who(context)}");
            return Results.NoContent();
        }

        private static IResult RemoveBlock(int index, int block, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            BlockInfo b = c.Account?.BlockingList.FirstOrDefault(x => x != null && x.Index == block);
            if (b == null) return GameThread.NotFound("Block");
            var connection = c.Account.Connection;
            // The block list is the account's and sent at login; at character select the client has no game screen to update.
            if (connection != null && connection.Player == null) return Online("the block list");

            string name = b.BlockedName;
            b.Delete();
            connection?.Enqueue(new S.BlockRemove { Index = block, ObserverPacket = false });
            SEnvir.Log($"[Web Admin] Block removed: {name} from {c.Account.EMailAddress}'s list; by {GameThread.Who(context)}");
            return Results.NoContent();
        }

        private static IResult FinishRefine(int index, int refine, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            RefineInfo r = c.Refines.FirstOrDefault(x => x != null && x.Index == refine);
            if (r?.Weapon == null) return GameThread.NotFound("Refine");
            if (AtSelect(c)) return Online("refines");

            // Ready now; whether it succeeds is still rolled when the player collects it.
            r.RetrieveTime = SEnvir.Now;
            if (c.Player != null)
            {
                c.Player.Enqueue(new S.NPCRefineRetrieve { Index = r.Index });
                c.Player.Enqueue(new S.RefineList { List = new List<ClientRefineInfo> { r.ToClientInfo() } });
            }
            SEnvir.Log($"[Web Admin] Refine ready now: {r.Weapon.Info?.ItemName} of {c.CharacterName}; by {GameThread.Who(context)}");
            return Results.NoContent();
        }

        private static IResult ReturnRefine(int index, int refine, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            RefineInfo r = c.Refines.FirstOrDefault(x => x != null && x.Index == refine);
            if (r?.Weapon == null) return GameThread.NotFound("Refine");
            if (c.Account == null) return GameThread.Error(StatusCodes.Status409Conflict, "no_account", "The character has no account.");
            if (AtSelect(c)) return Online("refines");

            // The weapon comes back unchanged by mail, as a cancelled market listing does.
            UserItem weapon = r.Weapon;
            r.Weapon = null;
            r.Character = null;
            r.Delete();

            MailInfo mail = SEnvir.MailInfoList.CreateNewObject();
            mail.Account = c.Account;
            mail.Subject = "Refine Returned";
            mail.Sender = "Refinery";
            mail.Message = $"Your '{weapon.Info?.ItemName}' was returned unrefined by a game master.";
            weapon.Mail = mail;
            weapon.Slot = 0;
            mail.HasItem = true;

            if (c.Player != null)
            {
                c.Player.Enqueue(new S.NPCRefineRetrieve { Index = refine });
                c.Player.Connection?.Enqueue(new S.MailNew { Mail = mail.ToClientInfo(), ObserverPacket = false });
            }
            SEnvir.Log($"[Web Admin] Refine returned by mail: {weapon.Info?.ItemName} to {c.CharacterName}; by {GameThread.Who(context)}");
            return Results.NoContent();
        }
    }
}
