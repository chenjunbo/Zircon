using System;
using System.Collections.Generic;
using System.Linq;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Models;
using S = Library.Network.ServerPackets;

namespace Server.Envir
{
    /// <summary>
    /// P5-19 ②: the daily Know-It-All (每日万事通). Off by default (decision 26). One NPC whose claim page gives the
    /// player a random job from a pool of quests, picked for their level, with a star rating (harder jobs, better
    /// rewards; the higher stars come up less often). A few a day (5 by default), one at a time; handed in at the same NPC.
    /// The pool quests are ordinary Daily quests (edited on the quest page) that the NPC never offers by itself: they
    /// carry "must have completed this quest" on themselves, which cannot hold, so only the claim gives them out.
    /// The web admin keeps the settings (ServerCore DailyKnowItAll.json) and sets <see cref="Current"/>.
    /// </summary>
    public static class DailyKnowItAll
    {
        public sealed class Entry
        {
            public int Quest { get; set; }
            public int MinLevel { get; set; } = 1;
            public int MaxLevel { get; set; }
            /// <summary>1 to 5.</summary>
            public int Stars { get; set; } = 1;
        }

        public sealed class Settings
        {
            public bool Enabled { get; set; }
            public int PerDay { get; set; } = 5;
            /// <summary>How often each star rating comes up (1 to 5 stars), among those the player's level has.</summary>
            public int[] StarWeights { get; set; } = { 40, 30, 15, 10, 5 };
            /// <summary>The NPC (NPCInfo index) and its claim page (NPCPage index), 0 when not placed yet.</summary>
            public int Npc { get; set; }
            public int ClaimPage { get; set; }
            public List<Entry> Pool { get; set; } = new();
        }

        /// <summary>Replaced as a whole by the web admin, read on the game thread.</summary>
        public static volatile Settings Current = new();

        // Claims today per character (character index -> (date, count)), on top of the jobs still in their quest list
        // (a job abandoned the same day still counts).
        private static readonly Dictionary<int, (DateTime Day, int Count)> Claims = new();

        public const int MaxStars = 5;

        /// <summary>Called for each NPC page shown (game thread). True when this was the claim page and it was handled.</summary>
        public static bool Handle(PlayerObject player, NPCObject npc, NPCPage page)
        {
            Settings cfg = Current;
            if (page == null || cfg.ClaimPage == 0 || page.Index != cfg.ClaimPage || npc.NPCInfo.Index != cfg.Npc) return false;
            player.Connection.ReceiveChat(Claim(player, cfg), MessageType.System);
            return true;
        }

        /// <summary>Jobs taken today: those in the quest list taken or handed in today (a job taken before midnight
        /// and handed in after counts for the new day), plus any given today and dropped or given again since (kept in
        /// memory: a restart forgets those).</summary>
        public static int TakenToday(PlayerObject player, Settings cfg)
        {
            DateTime today = SEnvir.Now.Date;
            var pool = cfg.Pool.Where(e => e != null).Select(e => e.Quest).ToHashSet();
            int inList = player.Quests.Count(q => q.QuestInfo != null && pool.Contains(q.QuestInfo.Index)
                                                  && (q.DateTaken.Date == today || (q.Completed && q.DateCompleted.Date == today)));
            lock (Claims)
                return Claims.TryGetValue(player.Character.Index, out var c) && c.Day == today ? Math.Max(c.Count, inList) : inList;
        }

        // The server's messages are in Chinese: so is the quest name (the game's Chinese table, else as written).
        private static string Zh(string name) => GameText.ChineseName(GameText.Quests, name) ?? name;

        private static string Claim(PlayerObject player, Settings cfg)
        {
            if (!cfg.Enabled) return "万事通：每日任务还没开放。";

            var pool = cfg.Pool.Where(e => e != null && e.Quest > 0).ToList();
            UserQuest open = player.Quests.FirstOrDefault(q => !q.Completed && q.QuestInfo != null && pool.Any(e => e.Quest == q.QuestInfo.Index));
            if (open != null) return $"万事通：你手上还有「{Zh(open.QuestInfo.QuestName)}」没办完，办完了来找我交差，再领下一个（不想做可以在任务栏里放弃）。";

            int perDay = Math.Max(1, cfg.PerDay);
            int taken = TakenToday(player, cfg);
            if (taken >= perDay) return $"万事通：今天的 {perDay} 个任务都给你了，明天再来（每天北京时间 8 点换新）。";

            // What fits the player's level and the quest's own other requirements (class and so on). Jobs not done
            // today come first; when the level's jobs are all done, one done today can come round again.
            var quests = SEnvir.QuestInfoList.Binding.ToDictionary(q => q.Index);
            var fits = pool.Where(e => quests.TryGetValue(e.Quest, out var qi) && player.Level >= e.MinLevel && (e.MaxLevel <= 0 || player.Level <= e.MaxLevel)
                                       && player.QuestRequirementsMet(qi, true)).ToList();
            if (fits.Count == 0) return "万事通：我这儿没有适合你这个等级的活儿。";
            var fresh = fits.Where(e => !player.Quests.Any(q => q.QuestInfo?.Index == e.Quest)).ToList();
            if (fresh.Count > 0) fits = fresh;
            else fits = fits.Where(e => player.Quests.Any(q => q.QuestInfo?.Index == e.Quest && q.Completed)).ToList();
            if (fits.Count == 0) return "万事通：今天适合你的活儿都办完了，明天再来。";

            // A star rating first (by its weight, among the ratings there are), then a job with it.
            var stars = fits.Select(e => Math.Clamp(e.Stars, 1, MaxStars)).Distinct().ToList();
            int Weight(int s) => cfg.StarWeights != null && cfg.StarWeights.Length >= s ? Math.Max(0, cfg.StarWeights[s - 1]) : 1;
            int total = stars.Sum(Weight);
            int star = stars[0];
            if (total > 0)
            {
                int roll = SEnvir.Random.Next(total);
                foreach (int s in stars) { if (roll < Weight(s)) { star = s; break; } roll -= Weight(s); }
            }
            else star = stars[SEnvir.Random.Next(stars.Count)];
            var withStar = fits.Where(e => Math.Clamp(e.Stars, 1, MaxStars) == star).ToList();
            Entry pick = withStar[SEnvir.Random.Next(withStar.Count)];
            QuestInfo quest = quests[pick.Quest];

            if (!ClientDataVisibility.Knows(player, quest)) // decision 12: a quest added after the client's data
                return "万事通：这个任务是新加的，重新登录（更新游戏数据）后再来领。";

            // Given again today: the done one leaves the list first, as the daily reset would take it tomorrow.
            UserQuest done = player.Quests.FirstOrDefault(q => q.QuestInfo == quest && q.Completed);
            if (done != null)
            {
                if (done.Character != null) done.Character = null; else done.Account = null;
                player.Enqueue(new S.QuestCancelled { Index = done.Index });
            }

            UserQuest userQuest = SEnvir.UserQuestList.CreateNewObject();
            userQuest.QuestInfo = quest;
            if (quest.QuestType == QuestType.Account) userQuest.Account = player.Character.Account;
            else userQuest.Character = player.Character;
            userQuest.DateTaken = SEnvir.Now;
            player.Enqueue(new S.QuestChanged { Quest = userQuest.ToClientInfo() });

            DateTime today = SEnvir.Now.Date;
            lock (Claims) Claims[player.Character.Index] = (today, taken + 1);
            return $"万事通：今天第 {taken + 1}/{perDay} 个任务（{new string('★', star)}）：「{Zh(quest.QuestName)}」。办完回来找我交差。";
        }
    }
}
