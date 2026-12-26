using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Library;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// P5-19 ②: settings of the daily Know-It-All (<see cref="DailyKnowItAll"/>): on or off (off by default), jobs a
    /// day, how often each star rating comes up, its NPC and claim page, and the pool (quest, level band, stars). Kept in
    /// DailyKnowItAll.json beside Server.ini. The NPC and a first pool come from the "daily" content pack.
    /// </summary>
    public static class DailyKnowItAllEndpoints
    {
        public static string FilePath { get; set; } = Path.Combine(Directory.GetCurrentDirectory(), "DailyKnowItAll.json");
        private static readonly object Gate = new();
        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public const int MaxPerDay = 50, MaxPool = 500;

        public record SettingsRequest(bool Enabled, int PerDay, int[] StarWeights, List<DailyKnowItAll.Entry> Pool);

        public static void Map(IEndpointRouteBuilder app)
        {
            Load();
            var g = app.MapGroup("/api/daily-quests").RequireAuthorization();
            g.MapGet("", () => Task.Run(() => DbEditor.Run(s => Results.Ok(View(s)))));
            g.MapPut("", (SettingsRequest body, HttpContext c) => Task.Run(() => DbEditor.Run(s => Put(s, body, c))));
        }

        private static object View(MirDB.Session s)
        {
            var cfg = DailyKnowItAll.Current;
            var quests = s.GetCollection<QuestInfo>().Binding.ToDictionary(q => q.Index);
            NPCInfo npc = cfg.Npc > 0 ? s.GetCollection<NPCInfo>().Binding.FirstOrDefault(n => n.Index == cfg.Npc) : null;
            return new
            {
                enabled = cfg.Enabled, perDay = cfg.PerDay, starWeights = cfg.StarWeights,
                npc = npc == null ? null : new { index = npc.Index, name = npc.NPCName, map = npc.Region?.Map?.Description },
                claimPage = cfg.ClaimPage,
                pool = cfg.Pool.Select(e =>
                {
                    quests.TryGetValue(e.Quest, out QuestInfo q);
                    return new
                    {
                        quest = e.Quest, name = q?.QuestName, missing = q == null, type = q?.QuestType.ToString(), minLevel = e.MinLevel, maxLevel = e.MaxLevel, stars = e.Stars,
                        // Handed in at the daily NPC, and never offered by an NPC by itself (else players also take it there).
                        finishHere = q != null && q.FinishNPC?.Index == cfg.Npc,
                        locked = q != null && q.Requirements.Any(r => r.Requirement == QuestRequirementType.HaveCompleted && r.QuestParameter == q),
                        // Other requirements (class, level...) still apply when it is given out.
                        others = q == null ? 0 : q.Requirements.Count(r => r.QuestParameter != q),
                    };
                }).ToList(),
            };
        }

        private static IResult Put(MirDB.Session s, SettingsRequest body, HttpContext c)
        {
            if (body == null) return GameThread.Invalid("No settings.");
            if (body.PerDay < 1 || body.PerDay > MaxPerDay) return GameThread.Invalid($"Jobs a day must be 1 to {MaxPerDay}.");
            if (body.StarWeights == null || body.StarWeights.Length != DailyKnowItAll.MaxStars || body.StarWeights.Any(w => w < 0 || w > 1000) || body.StarWeights.Sum() == 0)
                return GameThread.Invalid($"Give {DailyKnowItAll.MaxStars} star weights from 0 to 1000, not all 0.");
            var pool = body.Pool ?? new List<DailyKnowItAll.Entry>();
            if (pool.Count > MaxPool) return GameThread.Invalid($"At most {MaxPool} jobs in the pool.");
            var quests = s.GetCollection<QuestInfo>().Binding.Select(q => q.Index).ToHashSet();
            foreach (var e in pool)
            {
                if (e == null) return GameThread.Invalid("A job in the pool is empty.");
                if (!quests.Contains(e.Quest)) return GameThread.Invalid($"Quest #{e.Quest} does not exist (deleted? take it out of the pool).");
                if (e.Stars < 1 || e.Stars > DailyKnowItAll.MaxStars) return GameThread.Invalid($"Stars must be 1 to {DailyKnowItAll.MaxStars}.");
                if (e.MinLevel < 1 || (e.MaxLevel != 0 && e.MaxLevel < e.MinLevel)) return GameThread.Invalid("The level band must start at 1 or more and end after it starts (0: no top).");
            }
            if (pool.Select(e => e.Quest).Distinct().Count() != pool.Count) return GameThread.Invalid("A quest is in the pool twice.");

            string error;
            lock (Gate)
            {
                var old = DailyKnowItAll.Current;
                var next = new DailyKnowItAll.Settings
                {
                    Enabled = body.Enabled, PerDay = body.PerDay, StarWeights = body.StarWeights.ToArray(), Npc = old.Npc, ClaimPage = old.ClaimPage,
                    Pool = pool.Select(e => new DailyKnowItAll.Entry { Quest = e.Quest, MinLevel = e.MinLevel, MaxLevel = e.MaxLevel, Stars = e.Stars }).ToList(),
                };
                error = TryWrite(next);
                if (error == null) DailyKnowItAll.Current = next;
            }
            if (error != null) return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", error);
            SEnvir.Log($"[Web Admin] Daily Know-It-All: {(body.Enabled ? "on" : "off")}, {body.PerDay} a day, {pool.Count} jobs in the pool; by {GameThread.Who(c)}");
            return Results.Ok(View(s));
        }

        /// <summary>The daily content pack was installed: its NPC, claim page and quests (added to the pool). Null, or why
        /// the settings file could not be written (in effect until a restart; installing again links it back).</summary>
        internal static string Adopt(int npc, int claimPage, List<DailyKnowItAll.Entry> entries, HttpContext c)
        {
            string error;
            lock (Gate)
            {
                var old = DailyKnowItAll.Current;
                var next = new DailyKnowItAll.Settings
                {
                    Enabled = old.Enabled, PerDay = old.PerDay, StarWeights = old.StarWeights, Npc = npc, ClaimPage = claimPage,
                    Pool = old.Pool.Concat(entries.Where(e => old.Pool.All(o => o.Quest != e.Quest))).ToList(),
                };
                error = TryWrite(next);
                DailyKnowItAll.Current = next;
            }
            SEnvir.Log($"[Web Admin] Daily Know-It-All placed (NPC #{npc}), {entries.Count} jobs added to the pool; by {GameThread.Who(c)}");
            return error;
        }

        private static void Load()
        {
            lock (Gate)
            {
                try
                {
                    if (File.Exists(FilePath))
                    {
                        var read = JsonSerializer.Deserialize<DailyKnowItAll.Settings>(File.ReadAllText(FilePath), Json) ?? new DailyKnowItAll.Settings();
                        // A hand-edited file: no missing lists or rows.
                        read.Pool = (read.Pool ?? new List<DailyKnowItAll.Entry>()).Where(e => e != null).ToList();
                        if (read.StarWeights == null || read.StarWeights.Length != DailyKnowItAll.MaxStars) read.StarWeights = new DailyKnowItAll.Settings().StarWeights;
                        DailyKnowItAll.Current = read;
                    }
                }
                catch (Exception ex) { SEnvir.Log($"[Web Admin] {FilePath} could not be read ({ex.Message}); the daily Know-It-All stays off."); DailyKnowItAll.Current = new DailyKnowItAll.Settings(); }
            }
        }

        private static string TryWrite(DailyKnowItAll.Settings settings)
        {
            try
            {
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
                File.Move(tmp, FilePath, true);
                return null;
            }
            catch (Exception ex) { SEnvir.Log("[Web Admin] DailyKnowItAll.json could not be written: " + ex.Message); return "DailyKnowItAll.json could not be written: " + ex.Message; }
        }
    }
}
