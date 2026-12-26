using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Library;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MirDB;
using Server.Envir;
using Server.Models;

namespace Server.WebAdmin
{
    /// <summary>
    /// P5-19: content packs, game data written with what the game already has (its items, monsters and maps) that the web
    /// admin installs in one go: ServerCore/Content/*.json, built into the server. The first is 万事通 (Know-It-All): one
    /// NPC in each town with that town's collect and kill jobs and a choice of rewards. Installing writes ordinary rows
    /// (a region, an NPC, its page, quests) through the data editor and applies them live, so they are edited afterwards on
    /// the quest page like any other quest. A town that already has the pack's NPC is skipped, so installing again only
    /// adds what is missing (a town whose NPC was deleted).
    /// </summary>
    public static class ContentPacks
    {
        public sealed class Pack
        {
            public string Key { get; set; }
            public string Title { get; set; }
            public string TitleZh { get; set; }
            public PackNpc Npc { get; set; }
            public string Page { get; set; }
            public string Progress { get; set; }
            public string Completed { get; set; }
            public string Archive { get; set; }
            public List<PackTown> Towns { get; set; } = new();
        }

        public sealed class PackNpc
        {
            public string Name { get; set; }
            public int Image { get; set; }
        }

        public sealed class PackTown
        {
            public string Map { get; set; }
            /// <summary>An NPC of the town to stand next to.</summary>
            public string Near { get; set; }
            public List<PackQuest> Quests { get; set; } = new();
        }

        public sealed class PackQuest
        {
            public string Name { get; set; }
            public string Type { get; set; }
            public int MinLevel { get; set; }
            public string Accept { get; set; }
            public List<PackTask> Tasks { get; set; } = new();
            public int Exp { get; set; }
            /// <summary>[item, amount] or [item, amount, class]: the player picks one.</summary>
            public List<List<JsonElement>> Choices { get; set; } = new();
        }

        public sealed class PackTask
        {
            /// <summary>Monsters to kill (any of them counts), or null for a collect task.</summary>
            public List<string> Kill { get; set; }
            /// <summary>The quest item to collect, dropped by <see cref="From"/>.</summary>
            public string Collect { get; set; }
            public List<string> From { get; set; }
            public int Amount { get; set; }
            /// <summary>1 in Chance kills drops one (collect tasks).</summary>
            public int Chance { get; set; } = 1;
            /// <summary>Only on this map (its description), or anywhere.</summary>
            public string Map { get; set; }
        }

        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };

        public static readonly IReadOnlyDictionary<string, Pack> Packs = LoadPacks();

        private static Dictionary<string, Pack> LoadPacks()
        {
            var packs = new Dictionary<string, Pack>(StringComparer.OrdinalIgnoreCase);
            var asm = typeof(ContentPacks).Assembly;
            foreach (string name in asm.GetManifestResourceNames().Where(n => n.StartsWith("Server.Content.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)))
            {
                using Stream stream = asm.GetManifestResourceStream(name);
                Pack pack = JsonSerializer.Deserialize<Pack>(stream, Json);
                if (pack?.Key != null) packs[pack.Key] = pack;
            }
            return packs;
        }

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/packs").RequireAuthorization();
            g.MapGet("", () => Task.Run(() => DbEditor.Run(List)));
            g.MapPost("/{key}/install", (string key, HttpContext c) => Task.Run(() => DbEditor.Run(s => Install(s, key, c))));
        }

        private static NPCInfo Installed(Session s, Pack pack, PackTown town) =>
            s.GetCollection<NPCInfo>().Binding.FirstOrDefault(n => n.NPCName == pack.Npc.Name && n.Region?.Map?.Description == town.Map);

        private static IResult List(Session s) => Results.Ok(Packs.Values.Select(p => new
        {
            key = p.Key, title = p.Title, titleZh = p.TitleZh,
            towns = p.Towns.Select(t =>
            {
                NPCInfo npc = Installed(s, p, t);
                return new { map = t.Map, quests = t.Quests.Count, installed = npc != null, npc = npc?.Index };
            }).ToList(),
        }).ToList());

        private static IResult Install(Session s, string key, HttpContext c)
        {
            if (!Packs.TryGetValue(key ?? "", out Pack pack)) return GameThread.NotFound("Content pack");
            if (DbEditor.Dirty) return GameThread.Error(StatusCodes.Status409Conflict, "editor_unsaved", "Save or discard the data editor's changes first.");
            // The NPC is placed on a free cell next to a town NPC, which needs the loaded map.
            if (ServerControl.State != EnvironmentState.Running) return GameThread.Error(StatusCodes.Status409Conflict, "not_running", "Start the world first: the NPCs are placed on the loaded maps.");

            var problems = new List<string>();
            var items = s.GetCollection<ItemInfo>().Binding.GroupBy(i => i.ItemName).ToDictionary(g => g.Key, g => g.First());
            // Some names are on two monsters (one unused): take the one that spawns.
            var monsters = s.GetCollection<MonsterInfo>().Binding.GroupBy(m => m.MonsterName).ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.Respawns.Count).First());
            var maps = s.GetCollection<MapInfo>().Binding.GroupBy(m => m.Description).ToDictionary(g => g.Key, g => g.First());
            ItemInfo Item(string name) { if (name != null && items.TryGetValue(name, out var i)) return i; problems.Add($"item {name}"); return null; }
            MonsterInfo Monster(string name) { if (name != null && monsters.TryGetValue(name, out var m)) return m; problems.Add($"monster {name}"); return null; }
            MapInfo MapOf(string name) { if (name == null) return null; if (maps.TryGetValue(name, out var m)) return m; problems.Add($"map {name}"); return null; }

            // Check everything first, so a pack that does not fit this game's data writes nothing.
            var towns = new List<(PackTown Town, MapInfo Map, Point Anchor)>();
            foreach (PackTown town in pack.Towns)
            {
                MapInfo map = MapOf(town.Map);
                NPCInfo near = map == null ? null : s.GetCollection<NPCInfo>().Binding.FirstOrDefault(n => n.NPCName == town.Near && n.Region?.Map == map);
                Point? anchor = near?.Region?.PointRegion is { Length: > 0 } pts ? pts[0] : null;
                if (map != null && anchor == null) problems.Add($"NPC {town.Near} on {town.Map}");
                foreach (PackQuest q in town.Quests)
                {
                    if (!Enum.TryParse(q.Type, out QuestType _)) problems.Add($"quest type {q.Type}");
                    foreach (PackTask t in q.Tasks)
                    {
                        if (t.Kill != null) t.Kill.ForEach(m => Monster(m));
                        else { Item(t.Collect); (t.From ?? new List<string>()).ForEach(m => Monster(m)); }
                        MapOf(t.Map);
                    }
                    foreach (var choice in q.Choices)
                    {
                        Item(choice.Count > 0 && choice[0].ValueKind == JsonValueKind.String ? choice[0].GetString() : null);
                        if (choice.Count > 1 && choice[1].ValueKind != JsonValueKind.Number) problems.Add($"amount of {choice[0]}");
                        if (choice.Count > 2 && !Enum.TryParse(choice[2].GetString(), out RequiredClass _)) problems.Add($"class {choice[2]}");
                    }
                }
                if (Installed(s, pack, town) == null && map != null && anchor != null) towns.Add((town, map, anchor.Value));
            }
            ItemInfo expItem = Item("Experience");
            if (problems.Count > 0)
            {
                string lacks = "This game's data lacks: " + string.Join(", ", problems.Distinct().Take(20));
                SEnvir.Log($"[Web Admin] Content pack {pack.Key} not installed: {lacks}; by {GameThread.Who(c)}");
                return GameThread.Error(StatusCodes.Status400BadRequest, "pack_invalid", lacks);
            }
            if (towns.Count == 0)
                return Results.Ok(new { installed = 0, quests = 0, skipped = pack.Towns.Count, towns = new List<object>() });

            // Free cells next to the town NPCs, from the live maps (on the game thread).
            var spots = MainThreadDispatcher.InvokeAsync(() => towns.Select(t => FindSpot(t.Map.Index, t.Anchor)).ToList());
            try
            {
                if (!spots.Wait(TimeSpan.FromSeconds(30))) return GameThread.Error(StatusCodes.Status503ServiceUnavailable, "busy", "The game loop did not answer in time.");
            }
            catch (AggregateException)
            {
                return GameThread.Error(StatusCodes.Status409Conflict, "not_running", "The world stopped during the install; nothing was written.");
            }
            for (int i = 0; i < towns.Count; i++)
                if (spots.Result[i] == null) problems.Add($"a free cell next to {towns[i].Town.Near} on {towns[i].Town.Map}");
            if (problems.Count > 0)
            {
                SEnvir.Log($"[Web Admin] Content pack {pack.Key} not installed: no room for the NPC: {string.Join(", ", problems)}; by {GameThread.Who(c)}");
                return GameThread.Error(StatusCodes.Status400BadRequest, "pack_invalid", "No room for the NPC: " + string.Join(", ", problems));
            }

            // From the first row on the editor holds unsaved changes (if anything below fails, they show as unsaved).
            DbEditor.MarkDirty();
            T New<T>() where T : DBObject, new() => s.GetCollection<T>().CreateNewObject();
            var done = new List<object>();
            int questCount = 0;
            for (int i = 0; i < towns.Count; i++)
            {
                var (town, map, _) = towns[i];
                Point spot = spots.Result[i].Value;

                MapRegion region = New<MapRegion>();
                region.Map = map;
                region.Description = pack.Npc.Name;
                region.RegionType = RegionType.Npc;
                region.PointRegion = new[] { spot };
                region.Size = 1;

                NPCPage page = New<NPCPage>();
                page.Description = $"{pack.Npc.Name} ({town.Map})";
                page.Say = pack.Page;

                NPCInfo npc = New<NPCInfo>();
                npc.Region = region;
                npc.NPCName = pack.Npc.Name;
                npc.Image = pack.Npc.Image;
                npc.EntryPage = page;

                foreach (PackQuest q in town.Quests)
                {
                    QuestInfo quest = New<QuestInfo>();
                    quest.QuestName = q.Name;
                    quest.QuestType = Enum.Parse<QuestType>(q.Type);
                    quest.AcceptText = q.Accept;
                    quest.ProgressText = pack.Progress;
                    quest.CompletedText = pack.Completed;
                    quest.ArchiveText = pack.Archive;
                    quest.StartNPC = npc;
                    quest.FinishNPC = npc;

                    if (q.MinLevel > 1)
                    {
                        QuestRequirement level = New<QuestRequirement>();
                        level.Quest = quest;
                        level.Requirement = QuestRequirementType.MinLevel;
                        level.IntParameter1 = q.MinLevel;
                    }
                    // A new quest has "not completed this quest" already (QuestInfo.OnCreated): a general quest is done once;
                    // a repeatable one leaves the player's list about 20 s after it is handed in and can be taken again.

                    foreach (PackTask t in q.Tasks)
                    {
                        QuestTask task = New<QuestTask>();
                        task.Quest = quest;
                        task.Amount = t.Amount;
                        task.Task = t.Kill != null ? QuestTaskType.KillMonster : QuestTaskType.GainItem;
                        if (t.Kill == null) task.ItemParameter = items[t.Collect];
                        foreach (string name in t.Kill ?? t.From ?? new List<string>())
                        {
                            QuestTaskMonsterDetails detail = New<QuestTaskMonsterDetails>();
                            detail.Task = task;
                            detail.Monster = monsters[name];
                            detail.Map = t.Map == null ? null : maps[t.Map];
                            detail.Chance = t.Kill != null ? 1 : Math.Max(1, t.Chance);
                            detail.Amount = 1;
                        }
                    }

                    if (q.Exp > 0)
                    {
                        QuestReward exp = New<QuestReward>();
                        exp.Quest = quest;
                        exp.Item = expItem;
                        exp.Amount = q.Exp;
                        exp.Class = RequiredClass.All;
                    }
                    foreach (var choice in q.Choices)
                    {
                        QuestReward reward = New<QuestReward>();
                        reward.Quest = quest;
                        reward.Item = items[choice[0].GetString()];
                        reward.Amount = choice.Count > 1 ? choice[1].GetInt32() : 1;
                        reward.Choice = true;
                        reward.Class = choice.Count > 2 ? Enum.Parse<RequiredClass>(choice[2].GetString()) : RequiredClass.All;
                    }
                    questCount++;
                }
                done.Add(new { map = town.Map, npc = npc.Index, x = spot.X, y = spot.Y, quests = town.Quests.Count });
            }

            SEnvir.Log($"[Web Admin] Content pack {pack.Key}: {towns.Count} towns, {questCount} quests added; by {GameThread.Who(c)}");
            object saved = DbEditorEndpoints.SaveAndApply(s, c);
            return Results.Ok(new { installed = towns.Count, quests = questCount, skipped = pack.Towns.Count - towns.Count, towns = done, save = saved });
        }

        /// <summary>
        /// A walkable cell 2 to 6 steps from the anchor with no NPC on or next to it and no map exit on it, the nearest first
        /// (game thread).
        /// </summary>
        internal static Point? FindSpot(int mapIndex, Point anchor)
        {
            MapInfo info = SEnvir.MapInfoList.Binding.FirstOrDefault(m => m.Index == mapIndex);
            Map map = info == null ? null : SEnvir.GetMap(info);
            if (map == null) return null;

            bool NpcAt(int x, int y) => map.GetCell(x, y)?.Objects?.Any(o => o.Race == ObjectType.NPC) == true;
            for (int d = 2; d <= 6; d++)
                for (int dy = -d; dy <= d; dy++)
                    for (int dx = -d; dx <= d; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != d) continue;
                        int x = anchor.X + dx, y = anchor.Y + dy;
                        Cell cell = map.GetCell(x, y);
                        if (cell == null || cell.Movements != null || cell.Objects?.Count > 0) continue;
                        bool crowded = false;
                        for (int ny = y - 1; ny <= y + 1 && !crowded; ny++)
                            for (int nx = x - 1; nx <= x + 1 && !crowded; nx++)
                                crowded = NpcAt(nx, ny);
                        if (!crowded) return new Point(x, y);
                    }
            return null;
        }
    }
}
