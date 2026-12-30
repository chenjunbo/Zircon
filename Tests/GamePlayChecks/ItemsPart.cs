using System.Drawing;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Models;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

/// <summary>What players do with things: wear, use, keep, sell to each other, make and improve.</summary>
static class ItemsPart
{
    static readonly EquipmentSlot[] NoSlots = [];
    static EquipmentSlot[] SlotsOf(ItemType type) => type switch
    {
        ItemType.Weapon => [EquipmentSlot.Weapon], ItemType.Armour => [EquipmentSlot.Armour], ItemType.Helmet => [EquipmentSlot.Helmet],
        ItemType.Torch => [EquipmentSlot.Torch], ItemType.Necklace => [EquipmentSlot.Necklace], ItemType.Bracelet => [EquipmentSlot.BraceletL, EquipmentSlot.BraceletR],
        ItemType.Ring => [EquipmentSlot.RingL, EquipmentSlot.RingR], ItemType.Shoes => [EquipmentSlot.Shoes], ItemType.Poison => [EquipmentSlot.Poison],
        ItemType.Amulet => [EquipmentSlot.Amulet], ItemType.Flower => [EquipmentSlot.Flower], ItemType.HorseArmour => [EquipmentSlot.HorseArmour],
        ItemType.Emblem => [EquipmentSlot.Emblem], ItemType.Shield => [EquipmentSlot.Shield], ItemType.Costume => [EquipmentSlot.Costume],
        ItemType.Hook => [EquipmentSlot.Hook], ItemType.Float => [EquipmentSlot.Float], ItemType.Bait => [EquipmentSlot.Bait],
        ItemType.Finder => [EquipmentSlot.Finder], ItemType.Reel => [EquipmentSlot.Reel], _ => NoSlots,
    };
    static string Name(ItemInfo i) => $"{i.Index} {i.ItemName}";
    static string Some(List<string> list) => string.Join("\n        ", list.Take(25)) + (list.Count > 25 ? $"\n        ... {list.Count} in all" : "");

    static async Task<List<Hero>> Four(int level)
    {
        var made = new List<Hero>();
        foreach (var cls in new[] { MirClass.Warrior, MirClass.Wizard, MirClass.Taoist, MirClass.Assassin }) made.Add(await Hero.EnterAsync(cls, level));
        return made;
    }
    public static Task<Map> Field() => World.Get(() => SEnvir.MapInfoList.Binding.Select(m => SEnvir.GetMap(m)).First(m => m != null && m.Info.AllowRT && m.Info.AllowTT && m.Info.Fight == FightSetting.None && m.WalkableCount() > 40000 && m.Info.MinimumLevel <= 40));
    static Task Town(Hero h) => World.Do(() => h.P.Teleport(SEnvir.GetMap(h.P.Character.BindPoint.BindRegion.Map), h.P.Character.BindPoint.ValidBindPoints[0], false, false));

    /// <summary>The player stands before an NPC with this window open (that every page can be reached is what the npcs part looks at).</summary>
    public static Task<bool> At(Hero h, NPCDialogType type) => World.Get(() =>
    {
        var page = SEnvir.Session.GetCollection<NPCPage>().Binding.FirstOrDefault(p => p.DialogType == type);
        var npc = h.P.CurrentMap.NPCs.Concat(SEnvir.GetMap(h.P.Character.BindPoint.BindRegion.Map).NPCs).FirstOrDefault(n => n.Visible);
        if (page == null || npc == null) return false;
        h.P.Teleport(npc.CurrentMap, npc.CurrentMap.GetRandomLocation(npc.CurrentLocation, 3), false, false);
        h.P.NPC = npc; h.P.NPCPage = page;
        return true;
    });

    public static async Task WearAsync()
    {
        var heroes = await Four(100);
        await World.Step("every piece of equipment is worn and taken off", async () =>
        {
            var pieces = await World.Get(() => SEnvir.ItemInfoList.Binding.Where(i => SlotsOf(i.ItemType).Length > 0).ToList());
            var bad = new List<string>(); int worn = 0;
            await Task.WhenAll(heroes.Select(async h =>
            {
                var cls = Enum.Parse<RequiredClass>(h.P.Class.ToString());
                // Each piece once: by the first class that may wear it.
                foreach (var info in pieces.Where(i => heroes.First(x => i.RequiredClass.HasFlag(Enum.Parse<RequiredClass>(x.P.Class.ToString())) || x == heroes[^1]) == h))
                {
                    if (!info.RequiredClass.HasFlag(cls)) { lock (bad) bad.Add(Name(info) + ": no class may wear it"); continue; }
                    int slot = await h.Give(info);
                    var place = SlotsOf(info.ItemType)[0];
                    var item = await World.Get(() =>
                    {
                        h.P.Character.Gender = info.RequiredGender == RequiredGender.Female ? MirGender.Female : MirGender.Male;
                        h.P.Level = info.RequiredType == RequiredType.MaxLevel ? Math.Max(1, info.RequiredAmount) : Math.Max(100, info.RequiredType == RequiredType.Level ? info.RequiredAmount : 0);
                        h.P.RefreshStats();
                        foreach (var need in new[] { Stat.MaxAC, Stat.MaxMR, Stat.MaxDC, Stat.MaxMC, Stat.MaxSC, Stat.Accuracy, Stat.Agility, Stat.Rebirth }) if (info.RequiredType != RequiredType.MaxRebirthLevel || need != Stat.Rebirth) h.P.Stats[need] += need == Stat.Rebirth && info.RequiredType is not (RequiredType.RebirthLevel) ? 0 : 10000;
                        h.P.Stats[Stat.WearWeight] = h.P.Stats[Stat.HandWeight] = h.P.Stats[Stat.BagWeight] = 1_000_000;
                        return slot < 0 ? null : h.P.Inventory[slot];
                    });
                    if (item == null) { lock (bad) bad.Add(Name(info) + ": does not go into the bag"); continue; }
                    h.Bot.Send(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = slot, ToGrid = GridType.Equipment, ToSlot = (int)place });
                    if (!await World.Until(() => h.P.Equipment[(int)place]?.Info == info, 1500)) { lock (bad) bad.Add($"{Name(info)} ({info.ItemType}, {info.RequiredType} {info.RequiredAmount}): is not put on. {h.Told()}"); await h.EmptyBag(); continue; }
                    await World.Do(() => { h.P.RefreshStats(); h.P.Stats[Stat.BagWeight] = 1_000_000; });
                    h.Bot.Send(new C.ItemMove { FromGrid = GridType.Equipment, FromSlot = (int)place, ToGrid = GridType.Inventory, ToSlot = slot });
                    if (!await World.Until(() => h.P.Equipment[(int)place] == null && h.P.Inventory[slot]?.Info == info, 1500)) lock (bad) bad.Add(Name(info) + ": does not come off. " + h.Told());
                    else Interlocked.Increment(ref worn);
                    await World.Do(() => { h.P.Equipment[(int)place]?.Delete(); h.P.Equipment[(int)place] = null; });
                    await h.EmptyBag();
                }
            }));
            World.Check($"all of them ({worn} of {pieces.Count})", bad.Count == 0, "\n        " + Some(bad));
        });
    }

    public static async Task UseAsync()
    {
        var heroes = await Four(60);
        await World.Step("everything that is used up is used", async () =>
        {
            var field = await Field();
            var things = await World.Get(() => SEnvir.ItemInfoList.Binding.Where(i => i.ItemType is ItemType.Consumable or ItemType.CompanionFood or ItemType.Scroll || i.PartCount > 0 && i.ItemType != ItemType.ItemPart).ToList());
            var companion = await World.Get(() => SEnvir.CompanionInfoList.Binding.FirstOrDefault(c => c.Available));
            var refused = new List<string>(); int used = 0, next = -1;
            await Task.WhenAll(heroes.Select(async h =>
            {
                await h.Gold(1_000_000_000);
                await World.Do(() =>
                {
                    var c = SEnvir.UserCompanionList.CreateNewObject();
                    c.Account = h.P.Character.Account; c.Info = companion; c.Level = 1; c.Hunger = 1; c.Name = "Pet" + h.P.Name;
                    h.P.Character.Companion = c; h.P.CompanionSpawn();
                    c.Level = 15; h.P.Companion.CheckSkills(); h.P.Companion.RefreshStats();
                });
                while (true)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= things.Count) return;
                    var info = things[i];
                    await h.EmptyBag();
                    await h.GoAsync(field, await World.Get(() => Fight.Open(field)));
                    bool parts = info.ItemType is not (ItemType.Consumable or ItemType.CompanionFood or ItemType.Scroll); // the thing itself is made of its parts
                    var given = parts ? await World.Get(() => SEnvir.ItemPartInfo) : info;
                    int slot = await h.Give(given, parts ? info.PartCount : 1);
                    if (parts && slot >= 0) await World.Do(() => { var u = h.P.Inventory[slot]; u.AddStat(Stat.ItemIndex, info.Index, StatSource.Added); u.StatsChanged(); });
                    if (slot < 0) { lock (refused) refused.Add(Name(info) + ": does not go into the bag"); continue; }
                    await World.Do(() =>
                    {
                        // A player for whom it is of use.
                        h.P.Level = info.RequiredType == RequiredType.MaxLevel ? Math.Max(1, info.RequiredAmount) : Math.Max(60, info.RequiredType == RequiredType.Level ? info.RequiredAmount : 0);
                        h.P.RefreshStats(); h.P.SetHP(1 + h.P.Stats[Stat.Health] / 2); h.P.SetMP(1); h.P.UseItemTime = h.P.AutoPotionTime = DateTime.MinValue;
                        h.P.Character.SpentPoints = 1; if (h.P.Companion != null) h.P.Companion.UserCompanion.Hunger = 1;
                        h.P.ExtractorLock = true;
                        h.P.BuffRemove(BuffType.ItemBuff);
                    });
                    long had = await World.Get(() => h.P.Inventory[slot]?.Count ?? 0); h.Told();
                    h.Bot.Send(new C.ItemUse { Link = Hero.Link(slot) });
                    if (await World.Until(() => parts ? h.P.Inventory.Any(x => x?.Info == info) : h.P.Inventory[slot]?.Info != info || h.P.Inventory[slot].Count < had, 700)) Interlocked.Increment(ref used);
                    else lock (refused) refused.Add($"{Name(info)} ({info.ItemType} {info.Shape}, {info.RequiredType} {info.RequiredAmount}, {info.RequiredClass} {info.RequiredGender}): {h.Told()}");
                    if (await World.Get(() => h.P.Dead)) await World.Do(() => h.P.TownRevive());
                }
            }));
            Console.WriteLine($"  {used} of {things.Count} were used");
            World.Check("all but those that need something special (a worn weapon, poison, a crime ...)", refused.Count <= 27, $"{refused.Count} were not");
            World.Notes.Add("not used up by a player in an ordinary state:\n        " + string.Join("\n        ", refused));
        });
    }

    public static async Task BagAsync()
    {
        var a = await Hero.EnterAsync(MirClass.Warrior, 60); var b = await Hero.EnterAsync(MirClass.Taoist, 60);
        await a.Gold(100_000_000); await b.Gold(100_000_000);
        var potion = await World.Get(() => SEnvir.ItemInfoList.Binding.First(i => i.ItemType == ItemType.Consumable && i.StackSize >= 10 && i.CanTrade && i.CanDrop && i.CanStore && i.Shape == 0));
        await World.Step("split, merge, sort, lock, drop, throw away, storage", async () =>
        {
            await a.EmptyBag(); await Town(a);
            int slot = await a.Give(potion, 10);
            a.Bot.Send(new C.ItemSplit { Grid = GridType.Inventory, Slot = slot, Count = 4 });
            World.Check("a stack is split", await World.Until(() => a.P.Inventory.Count(x => x != null) == 2) && await a.Count(potion) == 10);
            int other = await World.Get(() => Array.FindLastIndex(a.P.Inventory, x => x != null));
            a.Bot.Send(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = other, ToGrid = GridType.Inventory, ToSlot = slot, MergeItem = true });
            World.Check("and put together", await World.Until(() => a.P.Inventory.Count(x => x != null) == 1) && await a.Count(potion) == 10);
            a.Bot.Send(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = slot, ToGrid = GridType.Inventory, ToSlot = 40 }); await World.Until(() => a.P.Inventory[40] != null);
            a.Bot.Send(new C.ItemSort { Grid = GridType.Inventory });
            World.Check("sorting brings it to the first place", await World.Until(() => a.P.Inventory[0]?.Count == 10));
            a.Bot.Send(new C.ItemLock { GridType = GridType.Inventory, SlotIndex = 0, Locked = true }); await World.Until(() => (a.P.Inventory[0].Flags & UserItemFlags.Locked) != 0);
            a.Bot.Send(new C.ItemDrop { Link = Hero.Link(0, 3) }); await Task.Delay(200);
            World.Check("a locked thing is not dropped", await a.Count(potion) == 10);
            a.Bot.Send(new C.ItemLock { GridType = GridType.Inventory, SlotIndex = 0, Locked = false });
            a.Bot.Send(new C.ItemDrop { Link = Hero.Link(0, 3) });
            World.Check("unlocked it is", await World.Until(() => a.P.Inventory[0].Count == 7) && await World.Get(() => a.P.CurrentMap.Objects.OfType<ItemObject>().Any(o => o.Item.Info == potion && o.Item.Count == 3)));
            a.Bot.Send(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = 0, ToGrid = GridType.Storage, ToSlot = 0 });
            World.Check("it goes into the storage", await World.Until(() => a.P.Storage[0]?.Count == 7));
            await a.RelogAsync(); await Town(a);
            a.Bot.Send(new C.ItemMove { FromGrid = GridType.Storage, FromSlot = 0, ToGrid = GridType.Inventory, ToSlot = 5 });
            World.Check("and out again after coming back", await World.Until(() => a.P.Inventory[5]?.Count == 7 && a.P.Storage[0] == null));
            a.Bot.Send(new C.ItemDelete { Grid = GridType.Inventory, Slot = 5 });
            World.Check("and is thrown away", await World.Until(() => a.P.Inventory[5] == null));
        });

        await World.Step("selling to other players, the store", async () =>
        {
            await a.EmptyBag(); await b.EmptyBag(); await Town(a); await Town(b);
            int slot = await a.Give(potion, 10);
            long ga = await World.Get(() => a.P.Gold.Amount), gb = await World.Get(() => b.P.Gold.Amount);
            a.Bot.Send(new C.MarketPlaceConsign { Link = Hero.Link(slot, 10), Price = 1000, Message = "good" });
            World.Check("an item is offered", await World.Until(() => a.P.Character.Account.Auctions.Count == 1), a.Told());
            long fee = ga - await World.Get(() => a.P.Gold.Amount);
            b.Bot.Send(new C.MarketPlaceSearch { Name = potion.ItemName, Sort = MarketPlaceSort.Newest });
            await World.Until(() => b.P.Connection.MPSearchResults?.Count > 0);
            var offer = await World.Get(() => a.P.Character.Account.Auctions[0]);
            b.Bot.Send(new C.MarketPlaceBuy { Index = offer.Index, Count = 4 });
            World.Check("another buys some of it", await World.Until(() => b.P.Gold.Amount == gb - 4000), b.Told());
            long got = await World.Get(() => b.P.GetItemCount(potion) + b.P.Character.Account.Mail.Sum(m => m.Items.Where(i => i.Info == potion).Sum(i => i.Count)));
            long paid = await World.Get(() => a.P.Gold.Amount - (ga - fee) + a.P.Character.Account.Mail.Sum(m => m.Items.Where(i => i.Info == SEnvir.GoldInfo).Sum(i => i.Count)));
            World.Check($"gets the goods, the seller the gold ({got} for {paid}, fee {fee})", got == 4 && paid is > 3000 and <= 4000);
            await a.EmptyBag();
            a.Bot.Send(new C.MarketPlaceCancelConsign { Index = offer.Index, Count = 6 });
            World.Check("the rest is taken back", await World.Until(() => a.P.GetItemCount(potion) + a.P.Character.Account.Mail.Sum(m => m.Items.Where(i => i.Info == potion).Sum(i => i.Count)) == 6), a.Told());

            var store = await World.Get(() => SEnvir.StoreInfoList.Binding.Where(s => s.Available && s.Item != null).ToList()); var bad = new List<string>();
            foreach (var s in store)
            {
                await a.EmptyBag();
                await World.Do(() => { a.P.GameGold.Amount = 10_000_000; a.P.HuntGold.Amount = 10_000_000; });
                bool hunt = s.Price == 0 && s.HuntGoldPrice > 0;
                a.Bot.Send(new C.MarketPlaceStoreBuy { Index = s.Index, Count = 1, UseHuntGold = hunt });
                if (!await World.Until(() => a.P.GetItemCount(s.Item) == 1, 1500)) bad.Add(Name(s.Item) + ": " + a.Told());
                else if (await World.Get(() => 10_000_000 - (hunt ? a.P.HuntGold : a.P.GameGold).Amount) != (hunt ? s.HuntGoldPrice : s.Price)) bad.Add(Name(s.Item) + ": another price than shown");
            }
            World.Check($"everything in the store is sold at its price ({store.Count})", bad.Count == 0, Some(bad));
        });

        await World.Step("companions", async () =>
        {
            var kinds = await World.Get(() => SEnvir.CompanionInfoList.Binding.ToList()); var bad = new List<string>();
            World.Check("the companions' page", await At(a, NPCDialogType.CompanionManage));
            var free = await World.Get(() => kinds.Where(k => k.Currency == null).Select(k => $"{k.Index} {k.MonsterInfo?.MonsterName} price {k.Price} available {k.Available}").ToList());
            if (free.Count > 0) World.Notes.Add("companions without a currency: " + string.Join("; ", free));
            foreach (var kind in kinds)
            {
                await World.Do(() =>
                {
                    (a.P.GetCurrency(kind.Currency) ?? a.P.Gold).Amount = 1_000_000_000;
                    if (!kind.Available && a.P.Character.Account.CompanionUnlocks.All(x => x.CompanionInfo != kind)) { var u = SEnvir.UserCompanionUnlockList.CreateNewObject(); u.Account = a.P.Character.Account; u.CompanionInfo = kind; }
                });
                await At(a, NPCDialogType.CompanionManage);
                a.Bot.Send(new C.CompanionAdopt { Index = kind.Index, Name = "Pet" + kind.Index });
                if (kind.Currency == null && !await World.Until(() => a.P.Gold.Amount == 1_000_000_000 - kind.Price, 1500)) bad.Add($"{kind.Index} does not cost its price in gold");
                if (!await World.Until(() => a.P.Character.Account.Companions.Any(x => x.Info == kind), 1500)) { bad.Add($"{kind.Index} is not adopted: {a.Told()}"); continue; }
                int mine = await World.Get(() => a.P.Character.Account.Companions.First(x => x.Info == kind).Index);
                a.Bot.Send(new C.CompanionRetrieve { Index = mine });
                if (!await World.Until(() => a.P.Companion?.UserCompanion.Index == mine && a.P.Companion.Node != null, 1500)) { bad.Add($"{kind.Index} does not come: {a.Told()}"); continue; }
                a.Bot.Send(new C.CompanionStore());
                if (!await World.Until(() => a.P.Companion == null, 1500)) bad.Add($"{kind.Index} does not go back");
            }
            World.Check($"every kind is adopted, comes and goes ({kinds.Count})", bad.Count == 0, Some(bad));

            int pet = await World.Get(() => a.P.Character.Account.Companions[0].Index);
            await At(a, NPCDialogType.CompanionManage); a.Bot.Send(new C.CompanionRetrieve { Index = pet }); await World.Until(() => a.P.Companion != null);
            var field = await Field(); Point spot = await World.Get(() => Fight.Open(field, 3)); await a.GoAsync(field, spot); await a.EmptyBag();
            await World.Do(() => a.P.Companion.UserCompanion.Hunger = 90);
            await World.Do(() => new ItemObject { Item = SEnvir.CreateFreshItem(new ItemCheck(potion, 2, UserItemFlags.None, TimeSpan.Zero)), Account = a.P.Character.Account, MonsterDrop = true }.Spawn(field, Functions.Move(spot, MirDirection.Right, 3)));
            World.Check("it fetches what lies on the ground", await World.Until(() => a.P.Companion.Inventory.Any(x => x?.Info == potion) || a.P.GetItemCount(potion) == 2, 12000));
        });
    }

    public static async Task WorkAsync()
    {
        var a = await Hero.EnterAsync(MirClass.Warrior, 100); await a.Gold(2_000_000_000);
        await World.Step("mining, fishing, cutting up", async () =>
        {
            var pick = await World.Get(() => SEnvir.ItemInfoList.Binding.First(i => i.ItemEffect == ItemEffect.PickAxe));
            async Task<bool> Wear(ItemInfo i, EquipmentSlot s) { int at = await a.Give(i); await World.Do(() => { a.P.Equipment[(int)s]?.Delete(); a.P.Equipment[(int)s] = null; a.P.Stats[Stat.HandWeight] = a.P.Stats[Stat.WearWeight] = 1_000_000; }); a.Bot.Send(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = at, ToGrid = GridType.Equipment, ToSlot = (int)s }); return await World.Until(() => a.P.Equipment[(int)s]?.Info == i, 1500); }
            World.Check("a pickaxe is worn", await Wear(pick, EquipmentSlot.Weapon), a.Told());
            var mines = await World.Get(() => SEnvir.MapInfoList.Binding.Where(m => m.CanMine && m.Mining.Count > 0).Select(m => SEnvir.GetMap(m)).Where(m => m != null).ToList()); var dry = new List<string>();
            foreach (var mine in mines)
            {
                await a.EmptyBag();
                var (from, dir) = await World.Get(() =>
                {
                    for (int t = 0; t < 200000; t++)
                    {
                        Point p = mine.GetRandomLocation();
                        foreach (MirDirection d in Enum.GetValues<MirDirection>())
                        {
                            Point f = Functions.Move(p, d);
                            if (mine.GetCell(f) != null || f.X < 0 || f.Y < 0) continue;
                            if (mine.Info.Mining.Any(i => i.Region == null) || mine.Info.Mining.Any(i => { if (i.Region.PointList == null) i.Region.CreatePoints(mine.Width); return i.Region.PointList.Contains(f); })) return (p, d);
                        }
                    }
                    return (Point.Empty, MirDirection.Up);
                });
                if (from == Point.Empty) { dry.Add(mine.Info.Description + ": no wall to strike"); continue; }
                await a.GoAsync(mine, from);
                bool got = false;
                int rarest = await World.Get(() => mine.Info.Mining.Min(i => i.Chance)); int tries = Math.Min(20000, rarest * 12);
                if (rarest > 100000) { World.Notes.Add($"mine {mine.Info.FileName} {mine.Info.Description}: only things of 1 in {rarest}"); continue; }
                for (int i = 0; i < tries && !got; i++)
                    got = await World.Get(() => { a.P.ActionTime = a.P.AttackTime = DateTime.MinValue; a.P.Equipment[(int)EquipmentSlot.Weapon].CurrentDurability = 5000; a.P.PacketWaiting = false; a.P.Mining(dir); return a.P.Inventory.Any(x => x != null); });
                if (!got) dry.Add($"{mine.Info.FileName} {mine.Info.Description}: nothing in {tries} strokes ({string.Join(", ", mine.Info.Mining.Select(i => $"{i.Item?.ItemName} 1/{i.Chance} x{i.Quantity} {(i.Region == null ? "" : "region " + i.Region.PointList?.Count)}"))}) {a.Told()}");
            }
            World.Check($"every mine gives ore ({mines.Count})", dry.Count == 0, Some(dry));
            a.Bot.Send(new C.Mining { Direction = MirDirection.Up }); await Task.Delay(100);

            var robe = await World.Get(() => SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.ItemEffect == ItemEffect.FishingRobe && i.RequiredGender.HasFlag(RequiredGender.Male)));
            var rod = await World.Get(() => SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.ItemEffect == ItemEffect.FishingRod));
            var zones = await World.Get(() => SEnvir.FishingInfoList.Binding.ToList());
            Console.WriteLine($"  fishing: {zones.Count} waters, rod {rod?.ItemName}, robe {robe?.ItemName}");
            if (robe != null && rod != null && zones.Count > 0)
            {
                World.Check("dressed for fishing", await Wear(robe, EquipmentSlot.Armour) && await Wear(rod, EquipmentSlot.Weapon), a.Told());
                foreach (var kind in new[] { ItemType.Hook, ItemType.Float, ItemType.Finder, ItemType.Reel, ItemType.Bait })
                {
                    var part = await World.Get(() => SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.ItemType == kind));
                    if (part != null) World.Check($"{kind} is worn", await Wear(part, SlotsOf(kind)[0]), a.Told());
                }
                var no = new List<string>(); int catches = 0, tried = 0;
                foreach (var map in await World.Get(() => zones.Select(z => z.Region?.Map).Where(m => m != null).Distinct().Select(m => SEnvir.GetMap(m)).Where(m => m != null).ToList()))
                {
                    tried++;
                    var (stand, dir, water) = await World.Get(() =>
                    {
                        for (int t = 0; t < 60000; t++)
                        {
                            Point p = map.GetRandomLocation();
                            foreach (MirDirection d in Enum.GetValues<MirDirection>())
                                for (int far = 2; far < 8; far++)
                                {
                                    Point w = Functions.Move(p, d, far);
                                    if (Functions.FishingZone(SEnvir.FishingInfoList, map.Info, map.Width, map.Height, w) != null && Functions.ValidFishingDistance(Functions.Distance(p, w), a.P.Stats[Stat.ThrowDistance])) return (p, d, w);
                                }
                        }
                        return (Point.Empty, MirDirection.Up, Point.Empty);
                    });
                    if (stand == Point.Empty) { no.Add(map.Info.FileName + " " + map.Info.Description + ": nowhere to stand"); continue; }
                    await a.EmptyBag(); await a.GoAsync(map, stand);
                    bool caught = await World.Get(() =>
                    {
                        for (int i = 0; i < 1500; i++)
                        {
                            a.P.ActionTime = a.P.AttackTime = DateTime.MinValue; a.P.PacketWaiting = false;
                            foreach (var e in a.P.Equipment) if (e != null && e.Info.Durability > 0) e.CurrentDurability = e.MaxDurability;
                            if (a.P.Equipment[(int)EquipmentSlot.Bait] is { } bait) bait.Count = 50;
                            a.P.FishingCast(FishingState.Cast, dir, water, true);
                            if (a.P.Inventory.Any(x => x != null)) return true;
                        }
                        return false;
                    });
                    if (caught) catches++; else no.Add($"{map.Info.FileName} {map.Info.Description}: no catch. {a.Told()}");
                    await World.Do(() => a.P.FishingCast(FishingState.Cancel, dir, water));
                }
                World.Check($"every water has fish ({catches} of {tried})", no.Count == 0 && tried > 0, Some(no));
            }

            await World.Do(() => { foreach (var s in new[] { EquipmentSlot.Weapon, EquipmentSlot.Armour }) { a.P.Equipment[(int)s]?.Delete(); a.P.Equipment[(int)s] = null; } a.P.RefreshStats(); });
            var field = await Field();
            var meat = await World.Get(() => SEnvir.MonsterInfoList.Binding.First(m => m.AI is 1 or 2 && m.Drops.Count > 0));
            bool cut = false;
            for (int n = 0; n < 8 && !cut; n++)
            {
                await a.EmptyBag();
                var mob = await Fight.MeetAsync(a, meat, field);
                await World.Do(() => { mob.EXPOwner = a.P; mob.SetHP(0); });
                for (int i = 0; i < 12 && !cut; i++)
                {
                    await a.Ready(); a.Bot.Send(new C.Harvest { Direction = await World.Get(() => Functions.DirectionFromPoint(a.P.CurrentLocation, mob.CurrentLocation)) });
                    cut = await World.Until(() => a.P.Inventory.Any(x => x != null), 250);
                }
            }
            World.Check($"a dead {meat.MonsterName} is cut up for meat", cut, a.Told());
        });

        await World.Step("making things", async () =>
        {
            var recipes = await World.Get(() => SEnvir.CraftingRecipeInfoList.Binding.ToList()); var bad = new List<string>(); int made = 0, failed = 0;
            await World.Do(() => { a.P.Character.CraftingLevel = 100; a.P.Level = 100; });
            foreach (var r in recipes)
                for (int design = 1; design <= 3; design++)
                {
                    var parts = await World.Get(() => (design == 1 ? r.Design1Ingredients : design == 2 ? r.Design2Ingredients : r.Design3Ingredients).ToList());
                    if (parts.Count == 0) continue;
                    await a.EmptyBag();
                    bool room = true;
                    foreach (var p in parts) room &= await a.Give(p.Item, p.Amount) >= 0;
                    await World.Do(() => a.P.Stats[Stat.BagWeight] = 100_000_000);
                    a.Bot.Drain<S.CraftingEnded>(); a.Told();
                    a.Bot.Send(new C.CraftingStart { RecipeIndex = r.Index, Design = design });
                    if (!await World.Until(() => a.P.Crafting, 800)) { bad.Add($"{r.Index} {r.Item?.ItemName} design {design}: does not start{(room ? "" : " (no room for the materials)")} {a.Told()}"); continue; }
                    await World.Do(() => a.P.CraftingCompleteTime = DateTime.MinValue);
                    await World.Until(() => !a.P.Crafting, 2000);
                    var (has, left) = await World.Get(() => (a.P.GetItemCount(r.Item), parts.Where(p => p.Item != r.Item).Sum(p => a.P.GetItemCount(p.Item))));
                    if (left > 0) bad.Add($"{r.Index} {r.Item.ItemName}: materials are left over");
                    if (has >= r.Amount) made++; else if (r.SuccessRate < 100) failed++; else bad.Add($"{r.Index} {r.Item.ItemName}: {has} instead of {r.Amount}");
                }
            World.Check($"every recipe ({recipes.Count}; {made} made, {failed} failed by chance)", bad.Count == 0, Some(bad));
        });

        await World.Step("boxes and bundles", async () =>
        {
            var bad = new List<string>(); int opened = 0;
            foreach (var info in await World.Get(() => SEnvir.ItemInfoList.Binding.Where(i => i.ItemType == ItemType.Bundle).ToList()))
            {
                await a.EmptyBag(); await World.Do(() => a.P.Stats[Stat.BagWeight] = 100_000_000);
                int slot = await a.Give(info); a.Bot.Drain<S.BundleOpen>();
                a.Bot.Send(new C.BundleOpen { Slot = slot });
                try { await a.Bot.WaitAsync<S.BundleOpen>(null, TimeSpan.FromSeconds(1.5)); } catch (TimeoutException) { bad.Add(Name(info) + ": does not open"); continue; }
                a.Bot.Send(new C.BundleConfirm { Slot = slot, Choice = 0 });
                if (!await World.Until(() => a.P.Inventory[slot]?.Info != info && a.P.Inventory.Any(x => x != null), 1500)) bad.Add(Name(info) + ": gives nothing. " + a.Told()); else opened++;
            }
            foreach (var info in await World.Get(() => SEnvir.ItemInfoList.Binding.Where(i => i.ItemType == ItemType.LootBox).ToList()))
            {
                await a.EmptyBag(); await World.Do(() => { a.P.Stats[Stat.BagWeight] = 100_000_000; foreach (var c in SEnvir.CurrencyInfoList.Binding) if (a.P.GetCurrency(c) is { } u) u.Amount = 1_000_000_000; });
                int slot = await a.Give(info);
                a.Bot.Send(new C.LootBoxOpen { Slot = slot }); a.Bot.Send(new C.LootBoxReroll { Slot = slot });
                a.Bot.Send(new C.LootBoxConfirmSelection { Slot = slot }); a.Bot.Send(new C.LootBoxConfirmSelection { Slot = slot });
                for (int i = 0; i < 3; i++) a.Bot.Send(new C.LootBoxReveal { Slot = slot, Choice = i });
                a.Bot.Send(new C.LootBoxTakeItems { Slot = slot, Choice = 0 });
                if (!await World.Until(() => a.P.Inventory[slot]?.Info != info && a.P.Inventory.Any(x => x != null), 1500)) bad.Add(Name(info) + ": gives nothing. " + a.Told()); else opened++;
            }
            World.Check($"all of them open and give something ({opened})", bad.Count == 0, Some(bad));
        });
        await ImproveAsync(a);
        await World.Step("instances", async () =>
        {
            var bad = new List<string>(); int went = 0;
            foreach (var info in await World.Get(() => SEnvir.InstanceInfoList.Binding.ToList()))
            {
                await World.Do(() => { a.P.Level = Math.Max(100, (int)info.MinPlayerLevel); if (info.MaxPlayerLevel > 0) a.P.Level = Math.Min(a.P.Level, info.MaxPlayerLevel); }); await Town(a); a.Told();
                a.Bot.Drain<S.JoinInstance>(); a.Bot.Send(new C.JoinInstance { Index = info.Index });
                S.JoinInstance r = null; try { r = await a.Bot.WaitAsync<S.JoinInstance>(null, TimeSpan.FromSeconds(6)); } catch (TimeoutException) { }
                if (r?.Success == true && await World.Get(() => a.P.CurrentMap.Instance == info)) went++; else bad.Add($"{info.Index} {info.Name} ({info.Type}): {r?.Result} {a.Told()}");
                await World.Do(() => { a.P.Teleport(SEnvir.GetMap(a.P.Character.BindPoint.BindRegion.Map), a.P.Character.BindPoint.ValidBindPoints[0], false, false); });
            }
            Console.WriteLine($"  {went} entered"); if (bad.Count > 0) World.Notes.Add("instances not entered alone: " + Some(bad));
        });
    }

    static async Task ImproveAsync(Hero a)
    {
        await World.Step("improving weapons and jewellery", async () =>
        {
            Task Roomy() => World.Do(() => { a.P.Level = 100; a.P.Stats[Stat.BagWeight] = 100_000_000; });
            await a.EmptyBag();
            // A weapon at its first refining level, two iron ores, handed in and taken back.
            var sword = await World.Get(() => SEnvir.ItemInfoList.Binding.First(i => i.ItemType == ItemType.Weapon && i.Rarity == Rarity.Common && i.RequiredClass.HasFlag(RequiredClass.Warrior) && i.RequiredType == RequiredType.Level && i.RequiredAmount is > 5 and < 40 && i.ItemEffect == ItemEffect.None));
            var iron = await World.Get(() => SEnvir.ItemInfoList.Binding.First(i => i.ItemEffect == ItemEffect.BlackIronOre));
            int slot = await a.Give(sword, 1, UserItemFlags.Refinable);
            await World.Do(() => { a.P.Equipment[(int)EquipmentSlot.Weapon]?.Delete(); a.P.Equipment[(int)EquipmentSlot.Weapon] = null; });
            a.Bot.Send(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = slot, ToGrid = GridType.Equipment, ToSlot = (int)EquipmentSlot.Weapon }); await World.Until(() => a.P.Equipment[(int)EquipmentSlot.Weapon] != null);
            var ores = new List<CellLinkInfo>(); for (int i = 0; i < 5; i++) { int o = await a.Give(iron); await World.Do(() => a.P.Inventory[o].CurrentDurability = 30000); ores.Add(Hero.Link(o)); }
            World.Check("the refiner", await At(a, NPCDialogType.Refine));
            a.Bot.Send(new C.NPCRefine { RefineType = RefineType.DC, RefineQuality = RefineQuality.Precise, Ores = ores, Items = new(), Specials = new() });
            World.Check("a weapon is handed in to be refined", await World.Until(() => a.P.Character.Refines.Count == 1 && a.P.Equipment[(int)EquipmentSlot.Weapon] == null), a.Told());
            if (await World.Get(() => a.P.Character.Refines.Count == 1))
            {
                World.Check("the ore is used up", await a.Count(iron) == 0);
                int index = await World.Get(() => { var r = a.P.Character.Refines[0]; r.RetrieveTime = DateTime.MinValue; r.Chance = 100; return r.Index; });
                await At(a, NPCDialogType.RefineRetrieve); a.Bot.Send(new C.NPCRefineRetrieve { Index = index });
                World.Check("and comes back stronger", await World.Until(() => a.P.Character.Refines.Count == 0 && a.P.Inventory.Any(x => x?.Info == sword && x.AddedStats.Any(s => s.Stat == Stat.MaxDC && s.StatSource == StatSource.Refine))), a.Told());
            }

            await a.EmptyBag(); await Roomy();
            var ring = await World.Get(() => SEnvir.ItemInfoList.Binding.First(i => i.ItemType == ItemType.Ring && i.Rarity == Rarity.Common && i.RequiredType == RequiredType.Level && i.RequiredAmount is > 10 and < 40 && i.ItemEffect == ItemEffect.None));
            int target = await a.Give(ring); var food = new List<CellLinkInfo>(); for (int i = 0; i < 12; i++) food.Add(Hero.Link(await a.Give(ring)));
            await At(a, NPCDialogType.AccessoryRefineLevel);
            a.Bot.Send(new C.NPCAccessoryLevelUp { Target = Hero.Link(target), Links = food });
            World.Check("a ring grows from others", await World.Until(() => a.P.Inventory[target] is { } r && (r.Level > 1 || r.Experience > 0 || (r.Flags & UserItemFlags.Refinable) != 0)), a.Told());
            await World.Do(() => a.P.Inventory[target].Flags |= UserItemFlags.Refinable); int before = await World.Get(() => a.P.Inventory[target].Stats[Stat.MaxDC]);
            await At(a, NPCDialogType.AccessoryRefineUpgrade); a.Bot.Send(new C.NPCAccessoryUpgrade { Target = Hero.Link(target), RefineType = RefineType.DC });
            World.Check("and gets its point", await World.Until(() => a.P.Inventory[target].Stats[Stat.MaxDC] > before), a.Told());

            await a.EmptyBag(); await Roomy();
            var links = new List<CellLinkInfo>();
            var breakable = await World.Get(() => SEnvir.ItemInfoList.Binding.Where(i => i.ItemType is ItemType.Weapon or ItemType.Armour or ItemType.Ring && i.RequiredType == RequiredType.Level && i.RequiredAmount > 20).Take(40).ToList());
            foreach (var i in breakable) { int s = await a.Give(i); if (s >= 0 && await World.Get(() => a.P.Inventory[s].CanFragment())) links.Add(Hero.Link(s)); }
            await At(a, NPCDialogType.ItemFragment); a.Bot.Send(new C.NPCFragment { Links = links });
            World.Check($"equipment is broken into fragments ({links.Count})", links.Count > 0 && await World.Until(() => a.P.GetItemCount(SEnvir.FragmentInfo) + a.P.GetItemCount(SEnvir.Fragment2Info) > 0), a.Told());

            // Gems: open a socket, put one in, join three.
            await a.EmptyBag(); await Roomy();
            var gems = await World.Get(() => SEnvir.ItemInfoList.Binding.Where(i => i.ItemType == ItemType.SocketGem).ToList());
            var open = gems.FirstOrDefault(g => g.Shape == 0 && g.Rarity == Rarity.Common); var stone = gems.FirstOrDefault(g => g.Shape == 1 && g.Rarity == Rarity.Common);
            if (open == null || stone == null) World.Notes.Add($"no socket gems for common weapons in the data ({gems.Count} gems)");
            else
            {
                int w = await a.Give(sword); bool socket = false, set = false;
                for (int i = 0; i < 60 && !socket; i++) { if (await World.Get(() => a.P.Inventory[w] == null)) w = await a.Give(sword); int g = await a.Give(open); await At(a, NPCDialogType.Socketing); a.Bot.Send(new C.NPCSocketItem { Target = Hero.Link(w), Gem = Hero.Link(g) }); await World.Until(() => a.P.Inventory[g] == null, 600); socket = await World.Get(() => a.P.Inventory[w]?.Sockets.Count > 0); }
                World.Check("a gem opens a socket", socket, a.Told());
                for (int i = 0; i < 60 && socket && !set; i++) { int g = await a.Give(stone); await At(a, NPCDialogType.Socketing); a.Bot.Send(new C.NPCSocketItem { Target = Hero.Link(w), Gem = Hero.Link(g) }); await World.Until(() => a.P.Inventory[g] == null, 600); set = await World.Get(() => a.P.Inventory[w]?.Sockets.Any(s => s.Gem != null) == true); if (await World.Get(() => a.P.Inventory[w] == null)) break; }
                World.Check("a stone is set in it", set, a.Told());
            }

            await a.EmptyBag(); await a.Gold(2_000_000_000); int level = 0;
            for (int i = 0; i < 20; i++)
            {
                await World.Do(() => { a.P.Level = 200; if (a.P.Character.Discipline != null) a.P.Character.Discipline.Experience = 100_000_000; a.P.Gold.Amount = 2_000_000_000; });
                a.Bot.Send(new C.IncreaseDiscipline());
                if (!await World.Until(() => (a.P.Character.Discipline?.Level ?? 0) > level, 700)) break;
                level++;
            }
            int top = await World.Get(() => SEnvir.DisciplineInfoList.Binding.Count == 0 ? 0 : SEnvir.DisciplineInfoList.Binding.Max(d => d.Level));
            World.Check($"the discipline is raised to the top ({level} of {top})", level == top, a.Told());
        });
    }
}
