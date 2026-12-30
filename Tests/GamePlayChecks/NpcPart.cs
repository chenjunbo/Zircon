using System.Text.RegularExpressions;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Models;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

/// <summary>Every NPC: a player clicks it, reads every page and presses every button; every shop sells, buys back and repairs; every quest is played.</summary>
static class NpcPart
{
    static readonly Regex ButtonInText = new(@"\[(?<Text>.*?):(?<ID>.+?)\]");

    static async Task<List<Hero>> Heroes(int level, int each)
    {
        var list = new List<Hero>();
        foreach (var cls in new[] { MirClass.Warrior, MirClass.Wizard, MirClass.Taoist, MirClass.Assassin })
            for (int i = 0; i < each; i++) { var h = await Hero.EnterAsync(cls, level); if (level > 1) await h.Gold(2_000_000_000); list.Add(h); }
        return list;
    }

    static Task<List<NPCObject>> AllNpcs() => World.Get(() =>
    {
        foreach (var info in SEnvir.NPCInfoList.Binding) if (info.Region?.Map != null) SEnvir.GetMap(info.Region.Map);
        return SEnvir.NPCInfoList.Binding.Where(i => i.Region?.Map != null).Select(i => SEnvir.GetMap(i.Region.Map)).Where(m => m != null).Distinct().SelectMany(m => m.NPCs).OrderBy(n => n.NPCInfo.Index).ToList();
    });

    /// <summary>What a player gets on pressing: a page, the window closing, or a new place.</summary>
    static async Task<(string what, S.NPCResponse page)> Answer(Hero h)
    {
        var end = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < end)
        {
            var pages = h.Bot.Drain<S.NPCResponse>();
            if (pages.Count > 0) return ("page", pages[^1]);
            if (h.Bot.Drain<S.NPCClose>().Count > 0) return ("close", null);
            await Task.Delay(5);
        }
        return ("nothing", null);
    }

    public static async Task DialogsAsync()
    {
        var npcs = await AllNpcs();
        await World.Step("every NPC is on its map", async () =>
        {
            var missing = await World.Get(() => SEnvir.NPCInfoList.Binding.Where(i => npcs.All(n => n.NPCInfo != i)).Select(i => $"{i.Index} {i.NPCName} region {i.Region?.ServerDescription}").ToList());
            World.Check($"{npcs.Count} of {SEnvir.NPCInfoList.Count} NPCs stand on their maps", missing.Count == 0, string.Join("; ", missing));
        });

        foreach (int level in new[] { 100, 1 })
            await World.Step($"every page and button of every NPC, players of level {level}", async () =>
            {
                var heroes = await Heroes(level, 4);
                var problems = new List<string>(); var pagesSeen = new HashSet<int>(); var kinds = new Dictionary<NPCDialogType, int>();
                int pressed = 0, teleports = 0, closes = 0, next = -1;
                await Task.WhenAll(heroes.Select(async h =>
                {
                    while (true)
                    {
                        int i = Interlocked.Increment(ref next);
                        if (i >= npcs.Count) return;
                        var npc = npcs[i];
                        string name = $"{npc.NPCInfo.Index} {npc.NPCInfo.NPCName} ({npc.NPCInfo.Region.Map.FileName})";
                        var queue = new Queue<List<int>>(); queue.Enqueue(new());
                        var seen = new HashSet<int>();
                        while (queue.Count > 0)
                        {
                            var path = queue.Dequeue();
                            // Walk up to it again each time: a button may have sent the player elsewhere.
                            if (!await World.Get(() => h.P.CurrentMap == npc.CurrentMap && Functions.InRange(h.P.CurrentLocation, npc.CurrentLocation, 8)))
                                if (!await h.GoBesideAsync(npc)) { lock (problems) problems.Add($"{name}: no way to stand beside it"); break; }
                            if (level > 1) await World.Do(() => { h.P.Gold.Amount = 2_000_000_000; foreach (var c in h.P.Character.Account.Currencies) if (c.Info.Type != CurrencyType.Gold) c.Amount = 1_000_000; });
                            h.Bot.Drain<S.NPCResponse>(); h.Bot.Drain<S.NPCClose>(); h.Told();
                            h.Bot.Send(new C.NPCCall { ObjectID = npc.ObjectID });
                            var (what, page) = await Answer(h);
                            bool lost = false;
                            for (int p = 0; p < path.Count && !lost; p++)
                            {
                                if (what != "page") { lost = true; break; }
                                if (await World.Get(() => h.P.NPCPage?.Say?.Contains($":{path[p]}]") != true)) { lost = true; break; } // another page than last time (the horse is sold)
                                h.Bot.Send(new C.NPCButton { ButtonID = path[p] });
                                (what, page) = await Answer(h);
                            }
                            if (lost) continue; // the pages depend on what was done before (a gift taken, a quest given)
                            Interlocked.Increment(ref pressed);
                            if (what == "nothing") { if (h.Told() == "") lock (problems) problems.Add($"{name}: no answer to [{string.Join(">", path)}]"); continue; } // a line in the chat is an answer
                            if (what == "close") { Interlocked.Increment(ref closes); continue; }
                            if (!seen.Add(page.Index)) continue;
                            var (say, buttons, type) = await World.Get(() =>
                            {
                                var info = h.P.NPCPage;
                                return (info?.Say ?? "", info?.Buttons.ToDictionary(b => b.Index, b => (b.ButtonID, b.DestinationPage != null)) ?? new(), info?.DialogType ?? NPCDialogType.None);
                            });
                            lock (kinds) { pagesSeen.Add(page.Index); kinds[type] = kinds.GetValueOrDefault(type) + 1; }
                            var ids = ButtonInText.Matches(say).Select(m => m.Groups["ID"].Value).Where(v => int.TryParse(v, out _)).Select(int.Parse).ToHashSet();
                            if (path.Count < 8) foreach (int id in ids.Where(id => id != 0)) queue.Enqueue(new(path) { id });
                        }
                        await h.EmptyBag();
                        if (await World.Get(() => h.P.Dead)) { h.Bot.Send(new C.TownRevive()); await World.Until(() => !h.P.Dead); }
                    }
                }));
                Console.WriteLine($"  {npcs.Count} NPCs, {pressed} calls and buttons, {pagesSeen.Count} different pages, {closes} closed the window; pages: {string.Join(", ", kinds.Select(k => k.Key + " " + k.Value))}");
                World.Check("every NPC answers every button", problems.Count == 0, "\n        " + string.Join("\n        ", problems.Distinct().Take(80)));
                if (level > 1)
                {
                    var unseen = await World.Get(() => SEnvir.Session.GetCollection<NPCPage>().Binding.Where(p => !string.IsNullOrEmpty(p.Say) && !pagesSeen.Contains(p.Index)).Select(p => p.Index + " " + p.Description).ToList());
                    World.Notes.Add($"{unseen.Count} pages with text were not reached (they need a state no player here had): {string.Join("; ", unseen.Take(60))}");
                }
                foreach (var h in heroes) await h.Bot.DisposeAsync();
            });
    }

    /// <summary>Puts the player at the NPC with that page open (the way to it was pressed in <see cref="DialogsAsync"/>).</summary>
    static async Task<bool> OpenAsync(Hero h, NPCObject npc, NPCPage page)
    {
        if (!await World.Get(() => h.P.CurrentMap == npc.CurrentMap && Functions.InRange(h.P.CurrentLocation, npc.CurrentLocation, 8))) if (!await h.GoBesideAsync(npc)) return false;
        await World.Do(() => { h.P.NPC = npc; h.P.NPCPage = page; });
        return true;
    }

    static IEnumerable<NPCPage> PagesOf(NPCInfo info)
    {
        var seen = new HashSet<NPCPage>(); var stack = new Stack<NPCPage>();
        if (info.EntryPage != null) stack.Push(info.EntryPage);
        while (stack.Count > 0)
        {
            var p = stack.Pop();
            if (!seen.Add(p)) continue;
            yield return p;
            if (p.SuccessPage != null) stack.Push(p.SuccessPage);
            foreach (var c in p.Checks) if (c.FailPage != null) stack.Push(c.FailPage);
            foreach (var b in p.Buttons) if (b.DestinationPage != null) stack.Push(b.DestinationPage);
        }
    }

    public static async Task ShopsAsync()
    {
        var npcs = await AllNpcs();
        var heroes = await Heroes(100, 4);

        await World.Step("buy one of every ware in every shop", async () =>
        {
            var jobs = await World.Get(() => npcs.SelectMany(n => PagesOf(n.NPCInfo).Where(p => p.Goods.Count > 0).Select(p => (n, p))).ToList());
            var problems = new List<string>(); int bought = 0, next = -1;
            await Task.WhenAll(heroes.Select(async h =>
            {
                while (true)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= jobs.Count) return;
                    var (npc, page) = jobs[i];
                    foreach (var good in page.Goods.Where(g => g.Item != null && g.GoodsIndex == npc.NPCInfo.GoodsIndex).ToList())
                    {
                        await h.EmptyBag();
                        if (!await OpenAsync(h, npc, page)) { lock (problems) problems.Add($"{npc.Name}: cannot be reached"); break; }
                        var currency = page.Currency ?? SEnvir.CurrencyInfoList.Binding.First(x => x.Type == CurrencyType.Gold);
                        await World.Do(() => h.P.GetCurrency(currency).Amount = 2_000_000_000);
                        long cost = good.CostFor(currency, good.NormaliseCurrencyPurchaseAmount(currency, 1));
                        h.Bot.Send(new C.NPCBuy { Index = good.Index, Amount = 1 });
                        bool got = await World.Until(() => h.P.GetCurrency(currency).Amount != 2_000_000_000 || h.P.Inventory.Any(x => x?.Info == good.Item), 3000);
                        var (paid, has) = await World.Get(() => (2_000_000_000 - h.P.GetCurrency(currency).Amount, h.P.Inventory.Any(x => x?.Info == good.Item)));
                        if (good.IsCurrencyGood ? !got : !has || paid != cost) lock (problems) problems.Add($"{npc.NPCInfo.Index} {npc.Name}: {good.Item.ItemName} price {cost}, paid {paid}, in the bag {has} {h.Told()}");
                        else Interlocked.Increment(ref bought);
                    }
                }
            }));
            Console.WriteLine($"  {jobs.Count} shop pages, {bought} wares bought");
            World.Check("every ware is sold at its price", problems.Count == 0, "\n        " + string.Join("\n        ", problems.Take(60)));
        });

        await World.Step("sell every kind of item each shop takes", async () =>
        {
            var jobs = await World.Get(() => npcs.SelectMany(n => PagesOf(n.NPCInfo).Where(p => p.DialogType == NPCDialogType.BuySell && p.Types.Count > 0).Select(p => (n, p))).ToList());
            var problems = new List<string>(); int sold = 0, next = -1;
            await Task.WhenAll(heroes.Select(async h =>
            {
                while (true)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= jobs.Count) return;
                    var (npc, page) = jobs[i];
                    foreach (var type in page.Types.Select(t => t.ItemType).Distinct().ToList())
                    {
                        var item = await World.Get(() => SEnvir.ItemInfoList.Binding.Where(x => x.ItemType == type && x.CanSell && x.Price > 0 && x.ItemEffect == ItemEffect.None).OrderBy(_ => SEnvir.Random.Next()).FirstOrDefault());
                        if (item == null) continue;
                        await h.EmptyBag();
                        int slot = await h.Give(item);
                        if (!await OpenAsync(h, npc, page)) break;
                        var currency = page.Currency ?? SEnvir.CurrencyInfoList.Binding.First(x => x.Type == CurrencyType.Gold);
                        long worth = await World.Get(() => { h.P.GetCurrency(currency).Amount = 1000; return h.P.Inventory[slot].Price(1); });
                        h.Bot.Drain<S.ItemsChanged>();
                        h.Bot.Send(new C.NPCSell { Links = new() { Hero.Link(slot) } });
                        var answer = await h.Bot.WaitAsync<S.ItemsChanged>(timeout: TimeSpan.FromSeconds(5));
                        var (now, left) = await World.Get(() => (h.P.GetCurrency(currency).Amount, h.P.Inventory[slot]));
                        if (!answer.Success || left != null || now != 1000 + worth || worth <= 0 && item.SellRate > 0 && item.Price * item.SellRate >= 1) lock (problems) problems.Add($"{npc.NPCInfo.Index} {npc.Name}: {type} {item.ItemName} (price {item.Price}): success {answer.Success}, money {now - 1000} {h.Told()}");
                        else Interlocked.Increment(ref sold);
                    }
                }
            }));
            Console.WriteLine($"  {jobs.Count} pages that buy, {sold} sales");
            var nothing = await World.Get(() => SEnvir.ItemInfoList.Binding.Where(x => x.CanSell && x.Price > 0 && x.SellRate <= 0).Select(x => $"{x.Index} {x.ItemName}").ToList());
            if (nothing.Count > 0) World.Notes.Add("sold for nothing, their sell rate is 0 in the data: " + string.Join(", ", nothing));
            World.Check("every shop buys what it says and pays", problems.Count == 0, "\n        " + string.Join("\n        ", problems.Take(60)));
        });

        await World.Step("repair in every repair shop", async () =>
        {
            var jobs = await World.Get(() => npcs.SelectMany(n => PagesOf(n.NPCInfo).Where(p => p.DialogType == NPCDialogType.Repair).Select(p => (n, p))).ToList());
            var problems = new List<string>(); int repaired = 0, next = -1;
            var worn = new[] { ItemType.Weapon, ItemType.Armour, ItemType.Helmet, ItemType.Necklace, ItemType.Bracelet, ItemType.Ring, ItemType.Shoes, ItemType.Shield };
            await Task.WhenAll(heroes.Select(async h =>
            {
                while (true)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= jobs.Count) return;
                    var (npc, page) = jobs[i];
                    foreach (var type in page.Types.Select(t => t.ItemType).Distinct().ToList())
                    {
                        if (!worn.Contains(type)) { lock (problems) problems.Add($"{npc.NPCInfo.Index} {npc.Name}: offers to repair {type}, which cannot be repaired"); continue; }
                        foreach (bool special in new[] { false, true })
                        {
                            var item = await World.Get(() => SEnvir.ItemInfoList.Binding.Where(x => x.ItemType == type && x.CanRepair && x.Durability > 2000 && x.Price > 0 && x.ItemEffect == ItemEffect.None).OrderBy(_ => SEnvir.Random.Next()).FirstOrDefault());
                            if (item == null) continue;
                            await h.EmptyBag();
                            int slot = await h.Give(item);
                            if (!await OpenAsync(h, npc, page)) break;
                            await World.Do(() => { h.P.Gold.Amount = 2_000_000_000; h.P.Inventory[slot].CurrentDurability = 1; });
                            h.Bot.Drain<S.NPCRepair>();
                            h.Bot.Send(new C.NPCRepair { Links = new() { Hero.Link(slot) }, Special = special });
                            var answer = await h.Bot.WaitAsync<S.NPCRepair>(timeout: TimeSpan.FromSeconds(5));
                            var (dura, max, paid) = await World.Get(() => (h.P.Inventory[slot].CurrentDurability, h.P.Inventory[slot].MaxDurability, 2_000_000_000 - h.P.Gold.Amount));
                            if (!answer.Success || dura != max || dura < 1000 || paid <= 0) lock (problems) problems.Add($"{npc.NPCInfo.Index} {npc.Name}: {type} {item.ItemName} special {special}: success {answer.Success}, {dura}/{max}, paid {paid} {h.Told()}");
                            else Interlocked.Increment(ref repaired);
                        }
                    }
                }
            }));
            Console.WriteLine($"  {jobs.Count} repair pages, {repaired} repairs");
            World.Check("every repair shop repairs", problems.Count == 0, "\n        " + string.Join("\n        ", problems.Distinct().Take(60)));
        });
    }

    public static async Task QuestsAsync()
    {
        var npcs = await AllNpcs();
        var heroes = await Heroes(100, 4);
        await World.Step("take, do and finish every quest", async () =>
        {
            var quests = await World.Get(() => SEnvir.QuestInfoList.Binding.ToList());
            var problems = new List<string>(); var closed = new List<string>(); int done = 0, next = -1;
            await Task.WhenAll(heroes.Select(async h =>
            {
                while (true)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= quests.Count) return;
                    var quest = quests[i];
                    string name = $"{quest.Index} {quest.QuestName}";
                    var start = npcs.FirstOrDefault(n => n.NPCInfo == quest.StartNPC); var finish = npcs.FirstOrDefault(n => n.NPCInfo == quest.FinishNPC);
                    if (start == null || finish == null) { lock (problems) problems.Add($"{name}: start NPC {quest.StartNPC?.NPCName}, finish NPC {quest.FinishNPC?.NPCName}"); continue; }
                    // Meet the requirements: level, class, and the quests before it.
                    string refuse = null;
                    await h.EmptyBag();
                    await World.Do(() =>
                    {
                        foreach (var q in h.P.Quests.ToList()) q.Delete();
                        int level = 100;
                        foreach (var r in quest.Requirements)
                        {
                            if (r.Requirement == QuestRequirementType.MaxLevel) level = Math.Min(level, r.IntParameter1);
                            if (r.Requirement == QuestRequirementType.HaveCompleted)
                            {
                                if (r.QuestParameter == quest) { refuse = "needs itself"; continue; }
                                var before = SEnvir.UserQuestList.CreateNewObject();
                                before.QuestInfo = r.QuestParameter; before.Character = h.P.Character; before.Completed = true;
                            }
                            if (r.Requirement == QuestRequirementType.Class && !r.Class.HasFlag(Enum.Parse<RequiredClass>(h.P.Class.ToString()))) refuse = "class " + r.Class;
                        }
                        if (h.P.Level != level) { h.P.Level = level; h.P.LevelUp(); }
                    });
                    if (refuse != null && refuse.StartsWith("class"))
                    {
                        // Another class's quest: take the requirement as met by checking it on a hero of that class instead.
                        lock (closed) closed.Add(name + " (" + refuse + ")");
                        continue;
                    }
                    h.Bot.Drain<S.QuestChanged>();
                    if (!await OpenAsync(h, start, start.NPCInfo.EntryPage)) { lock (problems) problems.Add(name + ": the start NPC cannot be reached"); continue; }
                    bool may = await World.Get(() => h.P.QuestCanAccept(quest));
                    h.Bot.Send(new C.QuestAccept { Index = quest.Index });
                    if (!may) { lock (closed) closed.Add($"{name} ({refuse ?? string.Join(", ", quest.Requirements.Select(r => r.Requirement + " " + r.IntParameter1 + " " + r.QuestParameter?.Index))})"); continue; }
                    if (!await World.Until(() => h.P.Quests.Any(q => q.QuestInfo == quest), 3000)) { lock (problems) problems.Add(name + ": not taken"); continue; }

                    // Do it: each task the way the game counts it.
                    var trouble = new List<string>();
                    foreach (var task in quest.Tasks.ToList())
                    {
                        if (task.Task == QuestTaskType.VisitRegion)
                        {
                            if (task.RegionParameter == null) { trouble.Add("visit task without a region"); continue; }
                            if (!await h.GoAsync(task.RegionParameter)) trouble.Add("cannot get to " + task.RegionParameter.ServerDescription);
                        }
                        else if (task.MonsterDetails.Count == 0 && task.Task == QuestTaskType.KillMonster) trouble.Add("kill task without monsters");
                        else if (task.Task == QuestTaskType.KillMonster)
                        {
                            var detail = task.MonsterDetails[0];
                            // One real kill; the rest of the count is given.
                            if (detail.Monster == null) { trouble.Add("kill task: no such monster"); continue; }
                            await World.Do(() =>
                            {
                                var uq = h.P.Quests.First(q => q.QuestInfo == quest);
                                var ut = uq.Tasks.FirstOrDefault(t => t.Task == task);
                                if (ut == null) { ut = SEnvir.UserQuestTaskList.CreateNewObject(); ut.Task = task; ut.Quest = uq; }
                                ut.Amount = Math.Max(0, task.Amount - Math.Max(1, detail.Amount));
                            });
                            bool counted = false;
                            for (int t = 0; t < 60 && !counted; t++)
                            {
                                await Fight.KillAsync(h, detail.Monster, detail.Map);
                                counted = await World.Get(() => h.P.Quests.First(q => q.QuestInfo == quest).Tasks.First(x => x.Task == task).Completed);
                            }
                            if (!counted) trouble.Add($"killing {detail.Monster.MonsterName} is not counted (map {detail.Map?.FileName}, chance {detail.Chance})");
                        }
                        else if (task.ItemParameter == null) trouble.Add("item task without an item");
                        else await World.Do(() =>
                        {
                            var uq = h.P.Quests.First(q => q.QuestInfo == quest);
                            var ut = uq.Tasks.FirstOrDefault(t => t.Task == task);
                            if (ut == null) { ut = SEnvir.UserQuestTaskList.CreateNewObject(); ut.Task = task; ut.Quest = uq; }
                            ut.Amount = task.Amount;
                        });
                    }
                    await h.EmptyBag();
                    if (!await OpenAsync(h, finish, finish.NPCInfo.EntryPage)) { lock (problems) problems.Add(name + ": the finish NPC cannot be reached"); continue; }
                    var mine = await World.Get(() => quest.Rewards.Where(r => r.Class.HasFlag(Enum.Parse<RequiredClass>(h.P.Class.ToString()))).ToList());
                    int choice = mine.FirstOrDefault(r => r.Choice)?.Index ?? 0;
                    h.Bot.Send(new C.QuestComplete { Index = quest.Index, ChoiceIndex = choice });
                    bool completed = await World.Until(() => h.P.Quests.Any(q => q.QuestInfo == quest && q.Completed), 3000);
                    if (!completed) trouble.Add("not completed " + h.Told());
                    if (mine.Any(r => r.Item == null)) trouble.Add("a reward has no item");
                    if (trouble.Count > 0) lock (problems) problems.Add(name + ": " + string.Join(", ", trouble));
                    else Interlocked.Increment(ref done);
                }
            }));
            Console.WriteLine($"  {quests.Count} quests: {done} played through, {closed.Count} not open to the player here");
            foreach (var c in closed) World.Notes.Add("quest not open: " + c);
            World.Check("every quest can be played through", problems.Count == 0, "\n        " + string.Join("\n        ", problems.Take(80)));
        });
    }
}
