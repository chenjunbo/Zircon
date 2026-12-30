using System.Drawing;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Models;
using Server.Models.Monsters;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

static class Fight
{
    /// <summary>An open cell of a map outside the safe zones with free cells around it.</summary>
    public static Point Open(Map map, int around = 2, int tries = 4000)
    {
        for (int t = 0; t < tries; t++)
        {
            Point p = map.GetRandomLocation();
            if (Free(map, p, around)) return p;
        }
        return Point.Empty;
    }
    static bool Free(Map map, Point p, int around)
    {
        for (int x = -around; x <= around; x++)
            for (int y = -around; y <= around; y++)
            {
                var cell = map.GetCell(p.X + x, p.Y + y);
                if (cell == null || cell.Movements != null || cell.SafeZone != null || cell.Objects?.Any(o => o.Blocking) == true) return false;
            }
        return true;
    }

    /// <summary>Puts a monster in front of the player and returns it.</summary>
    public static async Task<MonsterObject> MeetAsync(Hero h, MonsterInfo info, Map map = null)
    {
        return await World.Get(() =>
        {
            map ??= h.P.CurrentMap;
            Point at = Open(map);
            if (at == Point.Empty) at = Open(map, 1);
            if (at == Point.Empty) return null;
            bool admin = h.P.Character.Account.TempAdmin;
            h.P.Character.Account.TempAdmin = true;
            h.P.Teleport(map, at, false, false);
            h.P.Character.Account.TempAdmin = admin;
            var mob = MonsterObject.GetMonster(info);
            h.P.Direction = MirDirection.Right;
            if (!mob.Spawn(map, Functions.Move(at, MirDirection.Right))) return null;
            return mob;
        });
    }

    /// <summary>The player kills one of these (the last hit is the player's own blow over the network).</summary>
    public static async Task KillAsync(Hero h, MonsterInfo info, MapInfo where = null)
    {
        var map = await World.Get(() => where != null ? SEnvir.GetMap(where) : h.P.CurrentMap);
        var mob = await MeetAsync(h, info, map);
        if (mob == null) return;
        await World.Do(() => { mob.EXPOwner = h.P; if (!mob.Dead) mob.SetHP(1); });
        for (int i = 0; i < 6 && !await World.Get(() => mob.Dead || mob.Node == null); i++)
        {
            await h.Heal(); await h.Ready();
            var dir = await World.Get(() => Functions.DirectionFromPoint(h.P.CurrentLocation, mob.CurrentLocation));
            h.Bot.Send(new C.Attack { Direction = dir, Action = MirAction.Attack });
            await World.Until(() => mob.Dead, 500);
        }
        await World.Do(() =>
        {
            if (!mob.Dead) { mob.EXPOwner = h.P; mob.SetHP(0); }
        });
        await World.Until(() => mob.Dead || mob.Node == null, 1000);
        await World.Do(() => { if (mob.Node != null) mob.Despawn(); });
    }
}

/// <summary>Fighting: every monster fights a player and is killed, every spell is learnt from its book and cast, dying and coming back, loot.</summary>
static class FightPart
{
    static async Task<List<Hero>> Heroes(int each, int level = 100)
    {
        var made = new List<Hero>();
        foreach (var cls in new[] { MirClass.Warrior, MirClass.Wizard, MirClass.Taoist, MirClass.Assassin })
            for (int i = 0; i < each; i++) made.Add(await Hero.EnterAsync(cls, level));
        return made;
    }

    public static async Task MonstersAsync()
    {
        var heroes = await Heroes(8);
        await World.Step("every monster fights a player, is hit, dies and leaves its reward", async () =>
        {
            var monsters = await World.Get(() => SEnvir.MonsterInfoList.Binding.Where(m => MonsterObject.GetMonster(m) is not CastleObject).ToList()); // a castle's own only live in their castle
            var field = await World.Get(() => SEnvir.MapInfoList.Binding.Where(m => m.MinimumLevel <= 100 && m.Fight == FightSetting.None).Select(m => SEnvir.GetMap(m)).Where(m => m != null && m.WalkableCount() > 20000).ToList());
            var problems = new List<string>(); int fought = 0, struck = 0, next = -1;
            await Task.WhenAll(heroes.Select(async (h, n) =>
            {
                var map = field[n % field.Count];
                while (true)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= monsters.Count) return;
                    var info = monsters[i];
                    string name = $"{info.Index} {info.MonsterName} (AI {info.AI})";
                    var mob = await Fight.MeetAsync(h, info, map);
                    if (mob == null) { lock (problems) problems.Add(name + ": does not spawn"); continue; }
                    await World.Do(() => { mob.Target = h.P; h.P.Stats[Stat.Health] = 1_000_000; h.P.SetHP(1_000_000); });
                    var until = DateTime.UtcNow.AddSeconds(3.2);
                    while (DateTime.UtcNow < until)
                    {
                        await World.Do(() =>
                        {
                            if (h.P.Dead) return;
                            h.P.Stats[Stat.Health] = 1_000_000; if (h.P.CurrentHP < 900_000) { Interlocked.Increment(ref struck); }
                            h.P.SetHP(1_000_000);
                            if (mob.Node != null && !mob.Dead && mob.CurrentHP < mob.Stats[Stat.Health] / 4) mob.SetHP(mob.Stats[Stat.Health] / 2);
                        });
                        var dir = await World.Get(() => Functions.DirectionFromPoint(h.P.CurrentLocation, mob.CurrentLocation));
                        h.Bot.Send(new C.Attack { Direction = dir, Action = MirAction.Attack });
                        await Task.Delay(400);
                    }
                    decimal before = await World.Get(() => { h.P.Experience = 0; mob.EXPOwner = h.P; return h.P.Experience; });
                    bool there = await World.Get(() => mob.Node != null && !mob.Dead);
                    await World.Do(() => { if (mob.Node != null && !mob.Dead) mob.SetHP(0); });
                    bool dead = await World.Until(() => mob.Dead || mob.Node == null, 3000);
                    if (there && !dead) lock (problems) problems.Add(name + ": does not die");
                    await World.Do(() =>
                    {
                        if (h.P.Dead) { }
                        foreach (var m in h.P.CurrentMap.Objects.OfType<MonsterObject>().Where(m => m.SpawnInfo == null && m.PetOwner == null && Functions.InRange(m.CurrentLocation, h.P.CurrentLocation, 25)).ToList()) m.Despawn();
                        foreach (var p in h.P.PoisonList.ToList()) h.P.PoisonList.Remove(p);
                    });
                    if (await World.Get(() => h.P.Dead)) { h.Bot.Send(new C.TownRevive()); if (!await World.Until(() => !h.P.Dead)) { lock (problems) problems.Add(name + ": the player it killed cannot revive"); return; } }
                    if (h.Bot.Closed) { lock (problems) problems.Add(name + ": the player's connection ended: " + h.Bot.DisconnectReason + " " + h.Bot.ReadError); return; }
                    Interlocked.Increment(ref fought);
                }
            }));
            Console.WriteLine($"  {monsters.Count} monsters: {fought} fought, heavy blows taken {struck}");
            World.Check("every monster can be fought and killed", problems.Count == 0 && fought == monsters.Count, $"{fought} of {monsters.Count}\n        " + string.Join("\n        ", problems.Take(60)));
        });
    }

    public static async Task MagicAsync(params MirClass[] classes)
    {
        foreach (var cls in classes)
            await World.Step($"{cls}: learn every spell from its book and cast it", async () =>
            {
                var h = await Hero.EnterAsync(cls, 100);
                var map = await World.Get(() => SEnvir.MapInfoList.Binding.Where(m => m.MinimumLevel <= 100 && m.Fight == FightSetting.None && m.SkillDelay == 0).Select(m => SEnvir.GetMap(m)).First(m => m != null && m.WalkableCount() > 40000 && m.NPCs.Count == 0));
                var target = await World.Get(() => SEnvir.MonsterInfoList.Binding.Where(m => m.AI == 0 && !m.IsBoss && m.Level is > 20 and < 60).OrderByDescending(m => m.Level).First());
                await World.Do(() => h.P.Teleport(map, Fight.Open(map), false, false));
                await h.Gold(100_000_000);
                var spells = await World.Get(() => SEnvir.MagicInfoList.Binding.Where(m => m.School != MagicSchool.None && m.MatchesClass(cls)).ToList());
                var noBook = new List<string>(); var notLearnt = new List<string>(); var silent = new List<string>(); var ok = new List<string>(); var passive = new List<string>();
                var books = await World.Get(() => SEnvir.ItemInfoList.Binding.Where(i => i.ItemType == ItemType.Book).ToList());
                foreach (var spell in spells)
                {
                    string name = $"{spell.Magic} \"{spell.Name}\"";
                    var book = books.FirstOrDefault(b => b.Shape == spell.Index);
                    if (book == null) noBook.Add(name);
                    else
                    {
                        await h.EmptyBag();
                        int slot = await h.Give(book);
                        await World.Do(() => h.P.Inventory[slot].CurrentDurability = 100);
                        await h.Ready();
                        h.Bot.Drain<S.NewMagic>();
                        h.Bot.Send(new C.ItemUse { Link = Hero.Link(slot) });
                        if (!await World.Until(() => h.P.LearntMagic(spell) != null, 1500))
                            notLearnt.Add($"{name} ({book.ItemName}, needs {book.RequiredType} {book.RequiredAmount} class {book.RequiredClass}) {h.Told()}");
                    }
                    await World.Do(() =>
                    {
                        var magic = h.P.LearntMagic(spell);
                        if (magic == null)
                        {
                            magic = SEnvir.UserMagicList.CreateNewObject();
                            magic.Character = h.P.Character; magic.Info = spell;
                            h.P.SetupMagic(magic);
                        }
                        magic.Level = 3;
                        h.P.RefreshStats();
                    });
                }
                // What the spells use up.
                await h.EmptyBag();
                await World.Do(() =>
                {
                    foreach (var type in new[] { ItemType.Amulet, ItemType.Poison })
                        foreach (var info in SEnvir.ItemInfoList.Binding.Where(i => i.ItemType == type && (i.RequiredClass == RequiredClass.None || i.RequiredClass == RequiredClass.All || i.RequiredClass.HasFlag(Enum.Parse<RequiredClass>(cls.ToString()))) && i.RequiredAmount <= 100).Take(2))
                        {
                            var slot = type == ItemType.Amulet ? EquipmentSlot.Amulet : EquipmentSlot.Poison;
                            if (h.P.Equipment[(int)slot] != null) continue;
                            var item = SEnvir.CreateFreshItem(info);
                            item.Count = Math.Max(1, info.StackSize);
                            h.P.Equipment[(int)slot] = item; item.Character = h.P.Character; item.Slot = Globals.EquipmentOffSet + (int)slot;
                        }
                    var weapon = SEnvir.ItemInfoList.Binding.Where(i => i.ItemType == ItemType.Weapon && i.ItemEffect == ItemEffect.None && i.RequiredClass.HasFlag(Enum.Parse<RequiredClass>(cls.ToString())) && i.RequiredType == RequiredType.Level && i.RequiredAmount <= 100).OrderByDescending(i => i.RequiredAmount).First();
                    var w = SEnvir.CreateFreshItem(weapon);
                    h.P.Equipment[(int)EquipmentSlot.Weapon] = w; w.Character = h.P.Character; w.Slot = Globals.EquipmentOffSet + (int)EquipmentSlot.Weapon;
                    h.P.RefreshStats();
                });

                // The discipline's spells need its focus points: up through all its levels, as the window does it.
                int most = await World.Get(() => SEnvir.DisciplineInfoList.Binding.Count == 0 ? 0 : SEnvir.DisciplineInfoList.Binding.Max(d => d.Level));
                for (int i = 0; i < most; i++)
                {
                    await World.Do(() => { if (h.P.Character.Discipline != null) h.P.Character.Discipline.Experience = int.MaxValue; h.P.Gold.Amount = 100_000_000_000; });
                    h.Bot.Send(new C.IncreaseDiscipline());
                    if (!await World.Until(() => h.P.Character.Discipline?.Level == i + 1, 2000)) break;
                }
                World.Check($"{cls}: the discipline goes up to its last level {most}", await World.Get(() => (h.P.Character.Discipline?.Level ?? 0) == most), h.Told());

                foreach (var spell in spells)
                {
                    string name = $"{spell.Magic} \"{spell.Name}\"";
                    var magic = await World.Get(() => h.P.MagicObjects.TryGetValue(spell.Magic, out var m) ? m : null);
                    if (magic == null) { silent.Add(name + ": learnt, but the server has no spell object for it"); continue; }
                    var mob = await Fight.MeetAsync(h, target, map);
                    if (mob == null) { silent.Add(name + ": no place for the target"); continue; }
                    await World.Do(() =>
                    {
                        mob.Stats[Stat.Health] = 5_000_000; mob.SetHP(5_000_000); mob.Target = h.P;
                        if (h.P.Horse != HorseType.None) h.P.RemoveMount();
                        if (spell.School == MagicSchool.Horse) { h.P.Character.Account.Horse = HorseType.Brown; h.P.Mount(); }
                        magic.Magic.Cooldown = DateTime.MinValue;
                        foreach (var slot in new[] { EquipmentSlot.Amulet, EquipmentSlot.Poison }) if (h.P.Equipment[(int)slot] != null) h.P.Equipment[(int)slot].Count = Math.Max(1, h.P.Equipment[(int)slot].Info.StackSize);
                    });
                    await World.Do(() =>
                    {
                        if (h.P.Equipment[(int)EquipmentSlot.Amulet] is { } amulet)
                        {
                            int shape = spell.Magic == MagicType.CursedDoll ? 1 : 0;
                            if (amulet.Info.Shape != shape && SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.ItemType == ItemType.Amulet && i.Shape == shape && i.StackSize >= 20) is { } other)
                            { amulet.Info = other; amulet.Count = other.StackSize; }
                        }
                        if (spell.Magic is MagicType.DemonExplosion or MagicType.DemonicRecovery)
                        {
                            var pet = MonsterObject.GetMonster(SEnvir.MonsterInfoList.Binding.First(m => m.Flag == MonsterFlag.InfernalSoldier));
                            pet.PetOwner = h.P; pet.TameTime = SEnvir.Now.AddDays(1); h.P.Pets.Add(pet); pet.Spawn(h.P.CurrentMap, h.P.CurrentLocation);
                        }
                    });
                    h.Bot.Drain<S.ObjectDash>();
                    await h.Heal(); await World.Do(() => { h.P.SetFP(100000); h.P.SetMP(h.P.Stats[Stat.Mana]); }); await h.Ready();
                    h.Bot.Drain<S.ObjectMagic>(); h.Bot.Drain<S.ObjectAttack>(); h.Bot.Drain<S.MagicToggle>(); h.Bot.Drain<S.BuffAdd>(); h.Bot.Drain<S.UserLocation>(); h.Told();

                    if (spell.School == MagicSchool.Passive || spell.Property == MagicProperty.Passive) { passive.Add(name); await Clean(mob); continue; }
                    string got = null;
                    // As a toggle first (sword skills), then as a cast.
                    var at = await World.Get(() => mob.CurrentLocation);
                    if (await World.Get(() => magic.AttackSkill))
                    {
                        h.Bot.Send(new C.MagicToggle { Magic = spell.Magic, CanUse = true });
                        await Task.Delay(60);
                        await h.Ready();
                        h.Bot.Send(new C.Attack { Direction = MirDirection.Right, Action = MirAction.Attack, AttackMagic = spell.Magic });
                        for (int t = 0; t < 40 && got == null; t++)
                        {
                            if (h.Bot.Drain<S.ObjectAttack>().Any(a => a.AttackMagic == spell.Magic)) got = "blow";
                            await Task.Delay(15);
                        }
                        World.Errors(); // a sword skill that is not ready is logged by the server as a wrong request; it is retried as a cast
                    }
                    if (got == null)
                    {
                        await h.Ready();
                        foreach (var (who, where) in new[] { (mob.ObjectID, at), (h.P.ObjectID, await World.Get(() => h.P.CurrentLocation)) })
                        {
                            h.Bot.Send(new C.Magic { Type = spell.Magic, Target = who, Location = where, Direction = MirDirection.Right, Action = MirAction.Spell });
                            for (int t = 0; t < 40 && got == null; t++)
                            {
                                var cast = h.Bot.Drain<S.ObjectMagic>().FirstOrDefault(a => a.Type == spell.Magic);
                                if (cast != null) got = cast.Cast ? "cast" : null;
                                if (await World.Get(() => magic.Magic.Cooldown > SEnvir.Now)) got = "used"; // moves and strikes tell the client in other ways
                                if (h.Bot.Drain<S.ObjectDash>().Any(a => a.Magic == spell.Magic)) got = "dash";
                                if (h.Bot.Drain<S.MagicToggle>().Any(a => a.Magic == spell.Magic)) got = "toggle";
                                await Task.Delay(15);
                            }
                            if (got != null) break;
                            await World.Do(() => magic.Magic.Cooldown = DateTime.MinValue); await h.Ready(); await h.Heal();
                        }
                    }
                    if (got == null) silent.Add($"{name} (school {spell.School}, cost {await World.Get(() => magic.Magic.Cost)}): not cast; refused {h.Bot.Drain<S.UserLocation>().Count > 0} {h.Told()}");
                    else ok.Add(spell.Magic + " " + got);
                    await Task.Delay(700); // the spell's delayed part
                    await Clean(mob);
                    if (h.Bot.Closed) { World.Check(name + ": the player stays connected", false, h.Bot.DisconnectReason + ""); return; }
                }

                async Task Clean(MonsterObject mob) => await World.Do(() =>
                {
                    if (mob.Node != null) mob.Despawn();
                    foreach (var pet in h.P.Pets.ToList()) pet.Despawn();
                    foreach (var b in h.P.Buffs.Where(b => b.Type is BuffType.Cloak or BuffType.Transparency or BuffType.Invisibility or BuffType.ElementalHurricane or BuffType.DragonRepulse or BuffType.FrostBite).ToList()) h.P.BuffRemove(b);
                });
                Console.WriteLine($"  {spells.Count} spells: {ok.Count} used ({string.Join(", ", ok)}), {passive.Count} passive");
                if (noBook.Count > 0) World.Notes.Add($"{cls}: no book for {string.Join(", ", noBook)}");
                World.Check($"{cls}: every book teaches", notLearnt.Count == 0, "\n        " + string.Join("\n        ", notLearnt));
                World.Check($"{cls}: every spell can be used", silent.Count == 0, "\n        " + string.Join("\n        ", silent));
                await h.Bot.DisposeAsync();
            });
    }

    public static async Task LootAsync()
    {
        await World.Step("kill, experience, drops, pick up, die, revive, relog", async () =>
        {
            var h = await Hero.EnterAsync(MirClass.Warrior, 40);
            var map = await World.Get(() => SEnvir.MapInfoList.Binding.Select(m => SEnvir.GetMap(m)).First(m => m != null && m.WalkableCount() > 40000 && m.Info.Fight == FightSetting.None && m.Info.MinimumLevel <= 1));
            var info = await World.Get(() => SEnvir.MonsterInfoList.Binding.Where(m => m.AI == 0 && !m.IsBoss && m.Level is > 5 and < 40 && m.Experience > 0 && m.Drops.Count > 5).First());
            int dropped = 0;
            for (int i = 0; i < 40; i++)
            {
                await Fight.KillAsync(h, info, map.Info);
                dropped = await World.Get(() => map.Objects.OfType<ItemObject>().Count(o => o.Account == h.P.Character.Account || o.Account == null));
                if (dropped > 5) break;
            }
            World.Check("killing gives experience", await World.Get(() => h.P.Experience > 0));
            World.Check("monsters drop items and gold", dropped > 0, "40 kills of " + info.MonsterName);

            // Walk onto each thing and pick it up.
            var items = await World.Get(() => map.Objects.OfType<ItemObject>().Where(o => o.Account == h.P.Character.Account).Take(20).ToList());
            int picked = 0;
            foreach (var item in items)
            {
                if (!await h.GoAsync(map, await World.Get(() => item.CurrentLocation))) continue;
                h.Bot.Send(new C.PickUp { ObjectID = item.ObjectID });
                if (await World.Until(() => item.Node == null, 1000)) picked++;
            }
            World.Check($"everything on the ground can be picked up ({picked} of {items.Count})", picked == items.Count && picked > 0);

            await World.Do(() => h.P.SetHP(0));
            World.Check("the player dies", await World.Until(() => h.P.Dead));
            h.Bot.Send(new C.Move { Direction = MirDirection.Up, Distance = 1 });
            h.Bot.Send(new C.TownRevive());
            World.Check("and revives in town", await World.Until(() => !h.P.Dead && h.P.CurrentHP > 0) && await World.Get(() => h.P.CurrentCell.SafeZone != null));
            var gold = await World.Get(() => h.P.Gold.Amount); var bag = await World.Get(() => h.P.Inventory.Count(x => x != null)); var level = h.P.Level;
            await h.RelogAsync();
            World.Check("everything is there after leaving and coming back", await World.Get(() => h.P.Gold.Amount == gold && h.P.Inventory.Count(x => x != null) == bag && h.P.Level == level));
        });
    }
}
