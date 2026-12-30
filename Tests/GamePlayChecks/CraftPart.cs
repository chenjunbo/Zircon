using System.Drawing;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Models;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

/// <summary>What only players of a high level do: master refining, weapon crafting, the refinement stone, rebirth, fame, taming horses.</summary>
static class CraftPart
{
    static Task<ItemInfo> Of(ItemEffect effect) => World.Get(() => SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.ItemEffect == effect));
    static async Task<CellLinkInfo> Bag(Hero h, ItemInfo info, long count = 1)
    {
        int slot = await h.Give(info, count);
        if (slot < 0) throw new Exception(info.ItemName + " does not go into the bag");
        return Hero.Link(slot, count);
    }
    static Task Wear(Hero h, ItemInfo info, Action<UserItem> change = null) => World.Do(() =>
    {
        var old = h.P.Equipment[(int)EquipmentSlot.Weapon];
        if (old != null) { h.P.RemoveItem(old); h.P.Equipment[(int)EquipmentSlot.Weapon] = null; old.Delete(); }
        var item = SEnvir.CreateFreshItem(info); change?.Invoke(item); item.StatsChanged();
        h.P.Equipment[(int)EquipmentSlot.Weapon] = item; item.Character = h.P.Character; item.Slot = Globals.EquipmentOffSet + (int)EquipmentSlot.Weapon;
        h.P.RefreshStats();
    });

    public static async Task RunAsync()
    {
        var a = await Hero.EnterAsync(MirClass.Warrior, 100); await a.Gold(2_000_000_000);

        await World.Step("the refinement stone", async () =>
        {
            ItemInfo iron = await Of(ItemEffect.IronOre), silver = await Of(ItemEffect.SilverOre), diamond = await Of(ItemEffect.Diamond), gold = await Of(ItemEffect.GoldOre), crystal = await Of(ItemEffect.Crystal), stone = await Of(ItemEffect.RefinementStone);
            if (new[] { iron, silver, diamond, gold, crystal, stone }.Any(i => i == null)) { World.Notes.Add("refinement stone: a material is not in the data"); return; }
            await a.EmptyBag();
            async Task<List<CellLinkInfo>> Pile(ItemInfo info, int n)
            {
                var list = new List<CellLinkInfo>();
                for (int i = 0; i < n; i++) { var l = await Bag(a, info); await World.Do(() => a.P.Inventory[l.Slot].CurrentDurability = a.P.Inventory[l.Slot].MaxDurability); list.Add(l); }
                return list;
            }
            var p = new C.NPCRefinementStone { IronOres = await Pile(iron, 4), SilverOres = await Pile(silver, 4), DiamondOres = await Pile(diamond, 4), GoldOres = await Pile(gold, 2), Crystal = await Pile(crystal, 1), Gold = 2_500_000 };
            World.Check("its page", await ItemsPart.At(a, NPCDialogType.RefinementStone));
            long had = await World.Get(() => a.P.Gold.Amount);
            a.Bot.Send(p);
            World.Check("ores and full gold make the stone", await World.Until(() => a.P.GetItemCount(stone) == 1), a.Told());
            World.Check("the ores are used up, the gold paid", await World.Get(() => a.P.GetItemCount(iron) + a.P.GetItemCount(silver) + a.P.GetItemCount(diamond) + a.P.GetItemCount(gold) + a.P.GetItemCount(crystal) == 0 && a.P.Gold.Amount == had - 2_500_000));
        });

        await World.Step("master refining", async () =>
        {
            var parts = new[] { await Of(ItemEffect.Fragment1), await Of(ItemEffect.Fragment2), await Of(ItemEffect.Fragment3), await Of(ItemEffect.RefinementStone) };
            if (parts.Any(i => i == null)) { World.Notes.Add("master refining: a material is not in the data"); return; }
            var sword = await World.Get(() => SEnvir.ItemInfoList.Binding.First(i => i.ItemType == ItemType.Weapon && i.Rarity == Rarity.Common && i.RequiredClass.HasFlag(RequiredClass.Warrior) && i.ItemEffect == ItemEffect.None && i.Stats[Stat.MaxDC] > 5));
            var bad = new List<string>(); int better = 0, worse = 0;
            foreach (var type in new[] { RefineType.DC, RefineType.SpellPower, RefineType.Fire, RefineType.Ice, RefineType.Lightning, RefineType.Wind, RefineType.Holy, RefineType.Dark, RefineType.Phantom })
                for (int n = 0; n < 4; n++)
                {
                    await a.EmptyBag();
                    await Wear(a, sword, w => { w.Level = SEnvir.WeaponMaxLevel(sword.Rarity); w.AddStat(Stat.MaxDC, 10, StatSource.Refine); });
                    var p = new C.NPCMasterRefine { RefineType = type, Fragment1s = new() { await Bag(a, parts[0], 10) }, Fragment2s = new() { await Bag(a, parts[1], 10) }, Fragment3s = new() { await Bag(a, parts[2], 1) }, Stones = new() { await Bag(a, parts[3]) }, Specials = new() };
                    if (!await ItemsPart.At(a, NPCDialogType.MasterRefine)) { bad.Add("no page"); return; }
                    string Look() => string.Join(",", a.P.Equipment[(int)EquipmentSlot.Weapon]?.Stats.Values.OrderBy(v => v.Key).Select(v => $"{v.Key}{v.Value}") ?? []);
                    int Sum() => a.P.Equipment[(int)EquipmentSlot.Weapon]?.Stats.Values.Where(v => v.Key != Stat.WeaponElement).Sum(v => v.Value) ?? 0;
                    var (was, sum) = await World.Get(() => (Look(), Sum())); a.Told();
                    a.Bot.Send(p);
                    if (!await World.Until(() => a.P.GetItemCount(parts[3]) == 0 && a.P.GetItemCount(parts[0]) == 0, 1500)) { bad.Add($"{type}: not taken. {a.Told()}"); break; }
                    var (isNow, sumNow) = await World.Get(() => (Look(), Sum()));
                    if (sumNow > sum) better++; else worse++;
                    if (await World.Get(() => a.P.Equipment[(int)EquipmentSlot.Weapon] == null)) bad.Add($"{type}: the weapon is gone");
                    if (await World.Get(() => a.P.Character.Account.Banned)) { bad.Add($"{type}: the player is banned"); return; }
                }
            World.Check($"every kind of it ({better} better, {worse} not)", bad.Count == 0 && better > 0, string.Join("; ", bad));
        });

        await World.Step("weapon crafting", async () =>
        {
            var template = await Of(ItemEffect.WeaponTemplate);
            var kinds = new[] { (RequiredClass.Warrior, ItemEffect.WarriorWeapon), (RequiredClass.Wizard, ItemEffect.WizardWeapon), (RequiredClass.Taoist, ItemEffect.TaoistWeapon), (RequiredClass.Assassin, ItemEffect.AssassinWeapon) };
            foreach (var (cls, effect) in kinds)
            {
                var made = await Of(effect);
                if (template == null || made == null) { World.Notes.Add($"weapon crafting for {cls}: template {template?.ItemName ?? "missing"}, weapon {made?.ItemName ?? "missing"} in the data"); continue; }
                await a.EmptyBag(); await a.Gold(2_000_000_000);
                var p = new C.NPCWeaponCraft { Class = cls, Template = await Bag(a, template) };
                async Task<CellLinkInfo> Slot(ItemEffect e) { var i = await Of(e); return i == null ? null : await Bag(a, i); }
                p.Yellow = await Slot(ItemEffect.YellowSlot); p.Blue = await Slot(ItemEffect.BlueSlot); p.Red = await Slot(ItemEffect.RedSlot);
                p.Purple = await Slot(ItemEffect.PurpleSlot); p.Green = await Slot(ItemEffect.GreenSlot); p.Grey = await Slot(ItemEffect.GreySlot);
                await ItemsPart.At(a, NPCDialogType.WeaponCraft); a.Told(); a.Bot.Send(p);
                World.Check($"{cls}: {made.ItemName} is made with stats of its own", await World.Until(() => a.P.Inventory.Any(x => x?.Info == made && x.AddedStats.Count > 0) && a.P.GetItemCount(template) == 0), a.Told());
            }
        });

        await World.Step("fame", async () =>
        {
            var titles = await World.Get(() => SEnvir.FameInfoList.Binding.OrderBy(f => f.Order).ToList());
            if (titles.Count == 0) { World.Notes.Add("no fame titles in the data"); return; }
            var bad = new List<string>();
            foreach (var t in titles)
            {
                await a.EmptyBag();
                var (paid, buff) = await World.Get(() =>
                {
                    var c = a.P.GetCurrency(SEnvir.CurrencyInfoList.Binding.First(x => x.Type == CurrencyType.FP));
                    c.Amount = t.Cost - 1; if (t.Cost > 0) { a.P.PromoteFame(); if (a.P.Character.Fame == t.Index) bad.Add(t.Index + " is given for too few points"); }
                    c.Amount = t.Cost; a.P.PromoteFame();
                    return (c.Amount == 0, t.BuffStats.Count == 0 || a.P.Buffs.Any(b => b.Type == BuffType.Fame));
                });
                if (await World.Get(() => a.P.Character.Fame) != t.Index || !paid || !buff) bad.Add($"{t.Index}: fame {a.P.Character.Fame}, paid {paid}, buff {buff}. {a.Told()}");
            }
            World.Check($"every title is reached, paid and gives its stats ({titles.Count})", bad.Count == 0, string.Join("; ", bad));
        });

        await World.Step("rebirth", async () =>
        {
            await World.Do(() => { a.P.Level = 86; a.P.Experience = 1000; a.P.NPCRebirth(); });
            World.Check("level 1 again, reborn once", await World.Get(() => a.P.Level == 1 && a.P.Character.Rebirth == 1 && a.P.Stats[Stat.Rebirth] == 1), await World.Get(() => $"level {a.P.Level}, rebirth {a.P.Character.Rebirth}, stat {a.P.Stats[Stat.Rebirth]}"));
            await a.RelogAsync();
            World.Check("and so after coming back", await World.Get(() => a.P.Level == 1 && a.P.Character.Rebirth == 1));
            var potion = await World.Get(() => SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.RequiredType == RequiredType.RebirthLevel && i.RequiredAmount == 1 && i.ItemType == ItemType.Consumable));
            if (potion != null)
            {
                await a.EmptyBag(); var l = await Bag(a, potion); await World.Do(() => a.P.UseItemTime = DateTime.MinValue);
                a.Bot.Send(new C.ItemUse { Link = l });
                World.Check($"what needs a rebirth ({potion.ItemName}) can be used now", await World.Until(() => a.P.GetItemCount(potion) == 0), a.Told());
            }
            await World.Do(() => a.P.Level = 100);
        });

        await World.Step("taming wild horses", async () =>
        {
            var lasso = await Of(ItemEffect.TamingLasso);
            var wild = await World.Get(() => SEnvir.MonsterInfoList.Binding.Where(m => m.AI == 135).ToList());
            if (lasso == null || wild.Count == 0) { World.Notes.Add($"taming: lasso {lasso?.ItemName ?? "missing"}, {wild.Count} wild horses in the data"); return; }
            var field = await ItemsPart.Field(); var bad = new List<string>();
            foreach (var kind in wild)
            {
                await World.Do(() => { a.P.Horse = HorseType.None; });
                await Wear(a, lasso);
                var mob = await Fight.MeetAsync(a, kind, field);
                await a.Ready(); a.Told();
                a.Bot.Send(new C.Taming { State = TamingState.Cast, Direction = await World.Get(() => Functions.DirectionFromPoint(a.P.CurrentLocation, mob.CurrentLocation)), ObjectID = mob.ObjectID });
                await Task.Delay(300);
                a.Bot.Send(new C.TamingSuccess { ObjectID = mob.ObjectID });
                if (!await World.Until(() => mob.Node == null, 2000)) bad.Add($"{kind.Index} {kind.MonsterName}: is not tamed. {a.Told()}");
            }
            World.Check($"every wild horse is tamed ({wild.Count})", bad.Count == 0, string.Join("; ", bad));
        });
    }
}
