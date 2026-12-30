using System.Drawing;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Models;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

/// <summary>What players do with each other.</summary>
static class PlayersPart
{
    static Task<Map> SafeTown() => World.Get(() => SEnvir.MapInfoList.Binding.Select(m => SEnvir.GetMap(m)).First(m => m != null && m.Info.MinimumLevel <= 1 && m.Info.CanHorse && Safe(m) != Point.Empty));
    static Map _safeMap; static Point _safe;
    static Point Safe(Map m)
    {
        if (_safeMap == m) return _safe;
        for (int x = 1; x < m.Width - 2; x++)
            for (int y = 1; y < m.Height - 2; y++)
            {
                bool all = true;
                for (int i = 0; i < 2 && all; i++) { var c = m.GetCell(x + i, y); all = c is { SafeZone: not null, Movements: null } && c.Objects?.Any(o => o.Blocking) != true; }
                if (all) { _safeMap = m; return _safe = new Point(x, y); }
            }
        return Point.Empty;
    }

    /// <summary>Puts two players face to face.</summary>
    static async Task Face(Hero a, Hero b, Map map, Point at)
    {
        await a.GoAsync(map, at);
        await b.GoAsync(map, Functions.Move(at, MirDirection.Right));
        await World.Do(() => { a.P.Direction = MirDirection.Right; b.P.Direction = MirDirection.Left; });
        await a.Ready(); await b.Ready();
    }
    static async Task<bool> Sees<T>(Hero h, Func<T, bool> match = null) where T : Library.Network.Packet
    {
        try { return await h.Bot.WaitAsync(match, TimeSpan.FromSeconds(4)) != null; }
        catch (TimeoutException) { return false; }
    }

    public static async Task RunAsync()
    {
        var a = await Hero.EnterAsync(MirClass.Warrior); var b = await Hero.EnterAsync(MirClass.Wizard);
        var c = await Hero.EnterAsync(MirClass.Taoist); var d = await Hero.EnterAsync(MirClass.Assassin);
        var town = await SafeTown(); Point at = _safe;
        foreach (var h in new[] { a, b, c, d }) await h.Gold(1_000_000_000);
        var potion = await World.Get(() => SEnvir.ItemInfoList.Binding.First(i => i.ItemType == ItemType.Consumable && i.StackSize >= 10 && i.CanTrade && i.Shape == 0));

        await World.Step("trade", async () =>
        {
            await Face(a, b, town, at);
            a.Bot.Send(new C.TradeRequest());
            World.Check("a new player takes no trades, and is told the command that allows them", await Sees<S.Chat>(b, p => p.Text.Contains("AllowTrade")));
            b.Bot.Send(new C.Chat { Text = "@AllowTrade" }); await World.Until(() => b.P.Character.Account.AllowTrade);
            int slot = await a.Give(potion, 10);
            a.Bot.Send(new C.TradeRequest());
            World.Check("the other is asked", await Sees<S.TradeRequest>(b), a.Told());
            b.Bot.Send(new C.TradeRequestResponse { Accept = true });
            World.Check("the trade opens for both", await Sees<S.TradeOpen>(a) && await Sees<S.TradeOpen>(b));
            long ga = await World.Get(() => a.P.Gold.Amount), gb = await World.Get(() => b.P.Gold.Amount);
            long pa = await a.Count(potion), pb = await b.Count(potion);
            a.Bot.Send(new C.TradeAddItem { Cell = Hero.Link(slot, 4) });
            b.Bot.Send(new C.TradeAddGold { Gold = 5000 });
            World.Check("both see what the other offers", await Sees<S.TradeItemAdded>(b, p => p.Item.Count == 4) && await Sees<S.TradeGoldAdded>(a, p => p.Gold == 5000));
            a.Bot.Send(new C.TradeConfirm()); await World.Until(() => a.P.TradeConfirmed);
            b.Bot.Send(new C.TradeConfirm()); await World.Until(() => b.P.TradePartner == null);
            World.Check("goods and gold change hands, nothing more or less", await a.Count(potion) == pa - 4 && await b.Count(potion) == pb + 4
                && await World.Get(() => a.P.Gold.Amount == ga + 5000 && b.P.Gold.Amount == gb - 5000));

            await World.Do(() => { a.P.Direction = MirDirection.Right; b.P.Direction = MirDirection.Left; });
            a.Bot.Send(new C.TradeRequest()); await Sees<S.TradeRequest>(b);
            b.Bot.Send(new C.TradeRequestResponse { Accept = true }); await World.Until(() => a.P.TradePartner != null);
            a.Bot.Send(new C.TradeAddItem { Cell = Hero.Link(slot, 2) }); await Sees<S.TradeItemAdded>(b);
            b.Bot.Send(new C.TradeClose());
            World.Check("closing the trade gives nothing away", await World.Until(() => a.P.TradePartner == null && b.P.TradePartner == null) && await a.Count(potion) == pa - 4);
        });

        await World.Step("marriage", async () =>
        {
            await Face(a, b, town, at);
            long ga = await World.Get(() => a.P.Gold.Amount);
            await World.Do(() => a.P.MarriageRequest()); // what the priest's page does
            World.Check("the partner is asked", await Sees<S.MarriageInvite>(b), a.Told());
            b.Bot.Send(new C.MarriageResponse { Accept = true });
            World.Check("they are married and both paid", await World.Until(() => a.P.Character.Partner == b.P.Character && b.P.Character.Partner == a.P.Character) && await World.Get(() => a.P.Gold.Amount) == ga - 500000);
            var ring = await World.Get(() => SEnvir.ItemInfoList.Binding.First(i => i.ItemType == ItemType.Ring && i.RequiredAmount <= 40 && i.RequiredType == RequiredType.Level && i.RequiredClass == RequiredClass.All));
            foreach (var h in new[] { a, b })
            {
                int s = await h.Give(ring);
                h.Bot.Send(new C.MarriageMakeRing { Slot = s });
            }
            Func<Hero, bool> worn = h => h.P.Equipment[(int)EquipmentSlot.RingL] is { } r && (r.Flags & UserItemFlags.Marriage) != 0;
            World.Check("both wear a wedding ring", await World.Until(() => worn(a) && worn(b)));
            var far = await World.Get(() => SEnvir.MapInfoList.Binding.Select(m => SEnvir.GetMap(m)).First(m => m != null && m != town && m.Info.CanMarriageRecall && m.Info.AllowTT && m.WalkableCount() > 40000 && m.Info.MinimumLevel <= 40));
            await b.GoAsync(far, await World.Get(() => Fight.Open(far)));
            a.Bot.Send(new C.MarriageTeleport());
            World.Check("the ring brings one to the other", await World.Until(() => a.P.CurrentMap == far && Functions.InRange(a.P.CurrentLocation, b.P.CurrentLocation, 10)), a.Told());
            await a.GoAsync(town, at); a.Told();
            a.Bot.Send(new C.MarriageTeleport()); await Task.Delay(300);
            World.Check("not again within two minutes", await World.Get(() => a.P.CurrentMap == town));
            await a.RelogAsync();
            World.Check("still married, with the ring, after leaving and coming back", await World.Get(() => a.P.Character.Partner == b.P.Character && worn(a)));
            await World.Do(() => a.P.MarriageLeave());
            World.Check("divorce ends it for both, the rings are ordinary again", await World.Get(() => a.P.Character.Partner == null && b.P.Character.Partner == null && !worn(a) && !worn(b)));
        });

        await World.Step("horse", async () =>
        {
            var field = await World.Get(() => SEnvir.MapInfoList.Binding.Select(m => SEnvir.GetMap(m)).First(m => m != null && m.Info.CanHorse && m.WalkableCount() > 40000 && m.Info.MinimumLevel <= 40));
            Point open = await World.Get(() => Fight.Open(field, 5));
            await a.GoAsync(field, open); await a.Ready();
            a.Bot.Send(new C.Mount()); await Task.Delay(300);
            World.Check("nobody rides without a horse", await World.Get(() => a.P.Horse == HorseType.None));
            foreach (HorseType kind in Enum.GetValues<HorseType>().Where(k => k != HorseType.None))
            {
                await World.Do(() => a.P.Character.Account.Horse = kind);
                await a.Ready(); a.Bot.Send(new C.Mount());
                bool up = await World.Until(() => a.P.Horse == kind);
                await a.Ready(); await World.Do(() => a.P.Teleport(field, open));
                a.Bot.Send(new C.Move { Direction = MirDirection.Right, Distance = 3 });
                bool rode = await World.Until(() => a.P.CurrentLocation == Functions.Move(open, MirDirection.Right, 3), 2500);
                await World.Until(() => SEnvir.Now >= a.P.ActionTime); a.Bot.Send(new C.Mount());
                bool down = await World.Until(() => a.P.Horse == HorseType.None);
                World.Check($"{kind}: up, three steps at once, down", up && rode && down, $"{up} {rode} {down}");
            }
            await a.Ready(); await World.Do(() => a.P.Teleport(field, open));
            a.Bot.Send(new C.Move { Direction = MirDirection.Right, Distance = 3 }); await Task.Delay(500);
            World.Check("on foot three steps at once are refused", await World.Get(() => a.P.CurrentLocation == open));
            var none = await World.Get(() => SEnvir.MapInfoList.Binding.Select(m => m.CanHorse ? null : SEnvir.GetMap(m)).FirstOrDefault(m => m != null && m.WalkableCount() > 200));
            if (none != null)
            {
                await World.Until(() => SEnvir.Now >= a.P.ActionTime); await a.Ready(); a.Bot.Send(new C.Mount()); await World.Until(() => a.P.Horse != HorseType.None);
                await a.GoAsync(none, await World.Get(() => none.GetRandomLocation()));
                World.Check("a map without horses takes the rider down", await World.Until(() => a.P.Horse == HorseType.None, 2000), none.Info.Description);
            }
        });

        await World.Step("group", async () =>
        {
            var all = new[] { a, b, c, d };
            foreach (var h in all) h.Bot.Send(new C.GroupSwitch { Allow = true });
            await World.Until(() => all.All(h => h.P.Character.Account.AllowGroup));
            foreach (var h in all.Skip(1))
            {
                a.Bot.Send(new C.GroupInvite { Name = h.Name });
                World.Check($"{h.Name} is invited", await Sees<S.GroupInvite>(h), a.Told());
                h.Bot.Send(new C.GroupResponse { Name = a.Name, Accept = true });
                await World.Until(() => h.P.GroupMembers != null);
            }
            World.Check("four in the group", await World.Get(() => a.P.GroupMembers?.Count == 4 && all.All(h => h.P.GroupMembers == a.P.GroupMembers)));

            var field = await World.Get(() => SEnvir.MapInfoList.Binding.Select(m => SEnvir.GetMap(m)).First(m => m != null && m.WalkableCount() > 40000 && m.Info.MinimumLevel <= 40));
            var info = await World.Get(() => SEnvir.MonsterInfoList.Binding.First(m => m.AI == 0 && !m.IsBoss && m.Level is > 30 and < 60 && m.Experience > 50));
            async Task<decimal> Gain(int near)
            {
                foreach (var h in all) { await h.LevelAsync(60); await h.Heal(); }
                Point spot = await World.Get(() => Fight.Open(field, 3));
                Point away = await World.Get(() => { Point p; do p = Fight.Open(field, 1); while (Functions.InRange(p, spot, Config.MaxActionRange * 2)); return p; });
                for (int i = 0; i < 4; i++) await all[i].GoAsync(field, i < near ? Functions.Move(spot, (MirDirection)(i * 2), i == 0 ? 0 : 2) : Functions.Move(away, MirDirection.Right, i - 2));
                return await World.Get(() =>
                {
                    foreach (var h in all) h.P.Experience = 0;
                    var mob = MonsterObject.GetMonster(info);
                    mob.Spawn(field, Functions.Move(spot, MirDirection.Down));
                    mob.EXPOwner = a.P; mob.Die();
                    return all.Sum(h => h.P.Experience);
                });
            }
            decimal alone = await Gain(1), two = await Gain(2), four = await Gain(4);
            // One near is as without a group; members near add 6 % each; one of every class 10 % more.
            World.Check("two members near: 12 % more experience", alone > 0 && Math.Abs(two / alone - 1.12M) < 0.03M, $"{alone} -> {two}");
            World.Check("four members, one of each class: 24 % and 10 % more", Math.Abs(four / alone - 1.24M * 1.1M) < 0.04M, $"{alone} -> {four}");

            b.Bot.Send(new C.Chat { Text = "!!to the group" });
            World.Check("group chat reaches the members", await Sees<S.Chat>(c, p => p.Text.Contains("to the group")));
            a.Bot.Send(new C.GroupRemove { Name = d.Name });
            World.Check("the leader removes a member", await World.Until(() => d.P.GroupMembers == null && a.P.GroupMembers.Count == 3));
            a.Bot.Send(new C.GroupSwitch { Allow = false });
            World.Check("the leader leaves, the others go on", await World.Until(() => a.P.GroupMembers == null && b.P.GroupMembers?.Count == 2 && b.P.GroupMembers[0] == b.P));
            b.Bot.Send(new C.GroupSwitch { Allow = false });
            World.Check("the last two part", await World.Until(() => b.P.GroupMembers == null && c.P.GroupMembers == null));
        });

        await World.Step("guild", async () =>
        {
            long before = await World.Get(() => a.P.Gold.Amount);
            a.Bot.Send(new C.GuildCreate { Name = "RedGuild", UseGold = true, Members = 5, Storage = 10 });
            c.Bot.Send(new C.GuildCreate { Name = "BlueGuild", UseGold = true });
            World.Check("two guilds are made", await World.Until(() => a.P.Character.Account.GuildMember != null && c.P.Character.Account.GuildMember != null), a.Told() + c.Told());
            World.Check("at the price that is shown", before - await World.Get(() => a.P.Gold.Amount) == Globals.GuildCreationCost + 5L * Globals.GuildMemberCost + 10L * Globals.GuildStorageCost);
            b.Bot.Send(new C.Chat { Text = "@AllowGuild" }); await World.Until(() => b.P.Character.Account.AllowGuild);
            a.Bot.Send(new C.GuildInviteMember { Name = b.Name });
            World.Check("a player is invited", await Sees<S.GuildInvite>(b), a.Told());
            b.Bot.Send(new C.GuildResponse { Accept = true });
            World.Check("and joins", await World.Until(() => a.P.InGuild(b.P)));
            a.Bot.Send(new C.Chat { Text = "!~to the guild" });
            World.Check("guild chat reaches the member", await Sees<S.Chat>(b, p => p.Type == MessageType.Guild && p.Text.Contains("to the guild")));
            a.Bot.Send(new C.GuildEditNotice { Notice = "Welcome" }); a.Bot.Send(new C.GuildTax { Tax = 10 });
            World.Check("notice and tax are kept", await World.Until(() => a.P.Character.Account.GuildMember.Guild.GuildNotice == "Welcome" && a.P.Character.Account.GuildMember.Guild.GuildTax == 0.1M));

            await Face(a, b, town, at);
            int slot = await a.Give(potion, 7); long mine = await a.Count(potion), theirs = await b.Count(potion);
            a.Bot.Send(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = slot, ToGrid = GridType.GuildStorage, ToSlot = 0 });
            World.Check("goods go into the guild's storage", await World.Until(() => a.P.Character.Account.GuildMember.Guild.Storage[0]?.Info == potion), a.Told());
            long stored = await World.Get(() => a.P.Character.Account.GuildMember.Guild.Storage[0]?.Count ?? 0);
            int free = await World.Get(() => Array.FindIndex(b.P.Inventory, x => x == null));
            b.Bot.Send(new C.ItemMove { FromGrid = GridType.GuildStorage, FromSlot = 0, ToGrid = GridType.Inventory, ToSlot = free }); await Task.Delay(300);
            World.Check("a member without the right takes nothing out", await b.Count(potion) == theirs);
            a.Bot.Send(new C.GuildEditMember { Index = await World.Get(() => b.P.Character.Account.GuildMember.Index), Rank = "Helper", Permission = GuildPermission.Storage });
            await World.Until(() => b.P.Character.Account.GuildMember.Rank == "Helper");
            b.Bot.Send(new C.ItemMove { FromGrid = GridType.GuildStorage, FromSlot = 0, ToGrid = GridType.Inventory, ToSlot = free });
            World.Check("with the right they do", await World.Until(() => b.P.Inventory[free]?.Info == potion) && await b.Count(potion) == theirs + stored && await a.Count(potion) == mine - stored, b.Told());

            a.Bot.Send(new C.GuildWar { GuildName = "BlueGuild" }); await Task.Delay(300);
            World.Check("no war without funds", await World.Get(() => !a.P.AtWar(c.P)));
            await World.Do(() => a.P.Character.Account.GuildMember.Guild.GuildFunds = 10_000_000);
            a.Bot.Send(new C.GuildIncreaseMember()); a.Bot.Send(new C.GuildIncreaseStorage());
            World.Check("room for members and goods is bought", await World.Until(() => a.P.Character.Account.GuildMember.Guild is { MemberLimit: 16, StorageSize: 21 }));
            a.Bot.Send(new C.GuildWar { GuildName = "BlueGuild" });
            World.Check("the war starts for both", await World.Until(() => a.P.AtWar(c.P) && c.P.AtWar(b.P)) && await Sees<S.GuildWarStarted>(c));
            var field = await World.Get(() => SEnvir.MapInfoList.Binding.Select(m => SEnvir.GetMap(m)).First(m => m != null && m.WalkableCount() > 40000 && m.Info.Fight == FightSetting.None && m.Info.MinimumLevel <= 40));
            await Face(a, c, field, await World.Get(() => Fight.Open(field, 3)));
            a.Bot.Send(new C.ChangeAttackMode { Mode = AttackMode.WarRedBrown }); await World.Until(() => a.P.AttackMode == AttackMode.WarRedBrown);
            await World.Do(() => c.P.SetHP(1));
            for (int i = 0; i < 40 && !await World.Get(() => c.P.Dead); i++) { await a.Ready(); a.Bot.Send(new C.Attack { Direction = MirDirection.Right, Action = MirAction.Attack }); await Task.Delay(150); }
            World.Check("an enemy is killed without becoming a murderer", await World.Get(() => c.P.Dead && a.P.Stats[Stat.PKPoint] == 0 && a.P.Stats[Stat.Brown] == 0));
            c.Bot.Send(new C.TownRevive()); await World.Until(() => !c.P.Dead);
            await World.Do(() => { foreach (var w in SEnvir.GuildWarInfoList.Binding) w.Duration = TimeSpan.Zero; });
            World.Check("the war ends", await World.Until(() => !a.P.AtWar(c.P), 8000));
        });

        await World.Step("castles", async () =>
        {
            foreach (var castle in await World.Get(() => SEnvir.CastleInfoList.Binding.ToList()))
            {
                await World.Do(() => SEnvir.StartConquest(castle, true));
                var war = await World.Get(() => SEnvir.ConquestWars.FirstOrDefault(w => w.Castle == castle));
                World.Check($"{castle.Name}: the siege starts and its target stands", await World.Get(() => war?.CastleTarget?.Node != null));
                if (war == null) continue;
                await a.GoAsync(war.Map, await World.Get(() => Functions.Move(war.CastleTarget?.CurrentLocation ?? Point.Empty, MirDirection.Down)));
                await World.Do(() => { if (war.CastleTarget == null) return; war.CastleTarget.EXPOwner = a.P; war.CastleTarget.SetHP(0); });
                World.Check($"{castle.Name}: whoever brings it down owns the castle", await World.Until(() => a.P.Character.Account.GuildMember.Guild.Castle == castle), a.Told());
                await World.Do(() => { if (!war.Ended) war.EndWar(); });
                World.Check($"{castle.Name}: the siege ends, the target is gone", await World.Get(() => SEnvir.ConquestWars.Count == 0 && war.CastleTarget == null));
                await World.Do(() => a.P.Character.Account.GuildMember.Guild.Castle = null);
            }
            c.Bot.Send(new C.GuildRequestConquest { Index = await World.Get(() => SEnvir.CastleInfoList.Binding.First().Index) });
            b.Bot.Send(new C.Chat { Text = "@LeaveGuild" });
            World.Check("a member leaves the guild", await World.Until(() => b.P.Character.Account.GuildMember == null), b.Told());
        });

        await World.Step("mail, friends, blocking, looking at a player", async () =>
        {
            await Face(a, b, town, at);
            int slot = await a.Give(potion, 5); long theirs = await b.Count(potion), gold = await World.Get(() => b.P.Gold.Amount);
            a.Bot.Send(new C.MailSend { Recipient = b.Name, Subject = "Hi", Message = "For you", Gold = 1234, Links = new() { Hero.Link(slot, 5) } });
            World.Check("a mail with goods and gold arrives", await World.Until(() => b.P.Character.Account.Mail.Any(m => m.Items.Count == 2)), a.Told());
            var mail = await World.Get(() => b.P.Character.Account.Mail.First());
            b.Bot.Send(new C.MailOpened { Index = mail.Index });
            foreach (int s in await World.Get(() => mail.Items.Select(i => i.Slot).ToList())) b.Bot.Send(new C.MailGetItem { Index = mail.Index, Slot = s });
            World.Check("and is emptied", await World.Until(() => mail.Items.Count == 0) && await b.Count(potion) == theirs + 5 && await World.Get(() => b.P.Gold.Amount) == gold + 1234, b.Told());
            b.Bot.Send(new C.MailDelete { Index = mail.Index });
            World.Check("and thrown away", await World.Until(() => b.P.Character.Account.Mail.Count == 0));

            a.Bot.Send(new C.FriendAdd { Name = b.Name });
            World.Check("a friend is added", await World.Until(() => a.P.Character.Friends.Count == 1));
            a.Bot.Send(new C.FriendRemove { Index = await World.Get(() => a.P.Character.Friends[0].Index) });
            World.Check("and removed", await World.Until(() => a.P.Character.Friends.Count == 0));
            a.Bot.Send(new C.Inspect { Index = b.Index });
            World.Check("a player's equipment is shown", await Sees<S.Inspect>(a, p => p.Name == b.Name));

            a.Bot.Send(new C.Chat { Text = $"/{b.Name} secret" });
            World.Check("a whisper arrives", await Sees<S.Chat>(b, p => p.Text.Contains("secret")));
            b.Bot.Send(new C.BlockAdd { Name = a.Name });
            World.Check("a player is blocked", await World.Until(() => b.P.Character.Account.BlockingList.Count == 1));
            b.Told(); a.Bot.Send(new C.Chat { Text = $"/{b.Name} hidden" }); await Task.Delay(400);
            World.Check("and is not heard any more", !b.Told().Contains("hidden"));
            b.Bot.Send(new C.BlockRemove { Index = await World.Get(() => b.P.Character.Account.BlockingList[0].Index) });
            World.Check("until unblocked", await World.Until(() => b.P.Character.Account.BlockingList.Count == 0));
        });
    }
}
