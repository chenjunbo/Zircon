// T-FORK (P2-11...): the content ported from the Chinese fork: monster AI numbers, spell numbers, enum positions.
using Library;
using Library.SystemModels;
using Server.Models;
using Server.Models.Monsters;

int passed = 0, failed = 0;
void Check(bool ok, string what)
{
    if (ok) { passed++; Console.WriteLine("  ok   " + what); }
    else { failed++; Console.WriteLine("  FAIL " + what); }
}

Server.Envir.SEnvir.Random = new Random(1); // set when the server starts
// MonsterInfo rows need a database session: an empty one in a temporary folder.
string dir = Path.Combine(Path.GetTempPath(), "ZirconForkChecks-" + Guid.NewGuid().ToString("N")) + Path.DirectorySeparatorChar;
Directory.CreateDirectory(dir);
var session = new MirDB.Session(MirDB.SessionMode.System, dir, dir + "bk" + Path.DirectorySeparatorChar) { BackUp = false };
session.Initialize(typeof(MonsterInfo).Assembly);
var monsters = session.GetCollection<MonsterInfo>();
MonsterInfo Info(int ai) { var info = monsters.CreateNewObject(); info.AI = ai; info.MonsterName = "Test " + ai; return info; }

// P2-11: the fork's AI numbers give its monsters (the converted fork database keeps them).
var expected = new Dictionary<int, Type>
{
    [153] = typeof(FireBird), [160] = typeof(GardenSoldier), [161] = typeof(GardenDefender),
    [162] = typeof(RedBlossom), [163] = typeof(BlueBlossom), [164] = typeof(Qitiandasheng),
};
foreach (var (ai, type) in expected)
{
    MonsterObject mob = MonsterObject.GetMonster(Info(ai));
    Check(mob.GetType() == type, $"AI {ai} makes a {type.Name} ({mob.GetType().Name})");
}
var qitian = (Qitiandasheng)MonsterObject.GetMonster(Info(164));
Check(qitian.CastDelay == TimeSpan.FromSeconds(8) && qitian.QierbianMin == 3000 && qitian.QierbianRandom == 0, "Qitiandasheng casts every 8 s, the strike lands 1.5 s later (as the fork)");
Check(MonsterObject.GetMonster(Info(137)).GetType() == typeof(NumaWarlord) && MonsterObject.GetMonster(Info(1001)).GetType() == typeof(CastleFlag),
      "upstream AI numbers are unchanged (137 NumaWarlord, 1001 CastleFlag)");
Check(MonsterObject.GetMonster(Info(154)).GetType() == typeof(MonsterObject), "an unused AI number is a plain monster");

// P2-12: spell numbers as the fork's, appended spell effect, upstream numbers untouched.
Check((int)MagicType.IgyuScorchedEarth == 552 && (int)MagicType.IgyuCyclone == 553 && (int)MagicType.Qierbian == 554, "fork spells keep their numbers 552-554");
Check((int)MagicType.GreenSludgeBall == 540 && (int)MagicType.DragonCharge == 700 && (int)MagicType.MonsterDeathCloud == 503, "upstream spell numbers unchanged");
var effects = Enum.GetValues<SpellEffect>();
Check(effects[^1] == SpellEffect.QierBian && effects[^2] == SpellEffect.ZombieHole, "SpellEffect.QierBian is appended after ZombieHole (earlier values unchanged)");
Check(typeof(MonsterObject).GetMethod("MassCyclone")!.GetParameters().Select(p => p.Name).SequenceEqual(new[] { "type", "chance" }),
      "MassCyclone takes the spell and the chance (FireBird uses IgyuCyclone, 1 in 45)");

// P2-13: the fork's two player skills, found by their [MagicType] like every skill.
Type SkillClass(MagicType t) => typeof(Server.Models.MagicObject).Assembly.GetTypes()
    .FirstOrDefault(c => c.GetCustomAttributes(typeof(Server.Models.MagicTypeAttribute), false).Cast<Server.Models.MagicTypeAttribute>().Any(a => a.Type == t));
Check(SkillClass(MagicType.AdvancedBloodyFlower)?.Name == "AdvancedBloodyFlower" && SkillClass(MagicType.AdvancedRenounce)?.Name == "AdvancedRenounce",
      "AdvancedBloodyFlower and AdvancedRenounce have skill classes");
var userSession = new MirDB.Session(MirDB.SessionMode.Both, dir + "u" + Path.DirectorySeparatorChar, dir + "ubk" + Path.DirectorySeparatorChar) { BackUp = false };
Directory.CreateDirectory(dir + "u");
userSession.Initialize(typeof(MonsterInfo).Assembly, typeof(Server.DBModels.UserMagic).Assembly);
var flowerInfo = userSession.GetCollection<MagicInfo>().CreateNewObject();
flowerInfo.Magic = MagicType.AdvancedBloodyFlower; flowerInfo.MinBasePower = 30; flowerInfo.MaxBasePower = 30; flowerInfo.MinLevelPower = 0; flowerInfo.MaxLevelPower = 0;
var flower = userSession.GetCollection<Server.DBModels.UserMagic>().CreateNewObject();
flower.Info = flowerInfo; flower.Level = 2;
var renounce = userSession.GetCollection<Server.DBModels.UserMagic>().CreateNewObject();
renounce.Level = 3;
Check(new Server.Models.Magics.AdvancedBloodyFlower(null, flower).GetPassiveStats()[Stat.LifeSteal] == 30
      && new Server.Models.Magics.AdvancedRenounce(null, renounce).GetPassiveStats()[Stat.MCPercent] == 40,
      "AdvancedBloodyFlower steals life by its power (30); AdvancedRenounce gives MC +(1+level)x10% (level 3: 40%), as the fork");
Check(new Server.Models.Magics.AdvancedBloodyFlower(null, flower).AttackSkill, "AdvancedBloodyFlower trains on melee hits (an attack skill, as BloodyFlower)");

// P2-17: the fork's other mechanics. Settings that change play start as upstream.
Check(Server.Envir.Config.BigBossCriticalChance == 1 && Server.Envir.Config.BigBossMinLevel == 250 && !Server.Envir.Config.NpcGoodsUsed
      && Server.Envir.Config.RankingHideBanned, "P2-17: boss crit 1% (upstream), second-hand goods off, banned accounts hidden from the ranking");
var sword = userSession.GetCollection<ItemInfo>().CreateNewObject();
sword.ItemName = "测试剑"; sword.ItemType = ItemType.Weapon; sword.Durability = 10000;
var potion = userSession.GetCollection<ItemInfo>().CreateNewObject();
potion.ItemName = "测试药"; potion.ItemType = ItemType.Consumable; potion.Durability = 10000;
var used = new List<int>();
for (int i = 0; i < 300; i++)
{
    var u = userSession.GetCollection<Server.DBModels.UserItem>().CreateNewObject();
    u.Info = sword; u.CurrentDurability = 10000; u.MaxDurability = 10000;
    Server.Envir.SEnvir.MakeSecondHand(u, 0.5m);
    used.Add(u.CurrentDurability);
}
var drink = userSession.GetCollection<Server.DBModels.UserItem>().CreateNewObject();
drink.Info = potion; drink.CurrentDurability = 10000;
Server.Envir.SEnvir.MakeSecondHand(drink, 0.5m);
Check(used.All(d => d >= 1 && d <= 5000) && used.Count(d => d >= 2500) > used.Count / 2 && used.Any(d => d < 2500) && drink.CurrentDurability == 10000,
      $"P2-17 ⑤: a second-hand weapon at rate 0.5 has 1-5000 of 10000 durability, mostly the upper half ({used.Count(d => d >= 2500)}/300), a potion is untouched");
Server.Envir.SEnvir.BuffInfoList = userSession.GetCollection<Server.DBModels.BuffInfo>(); // a new account gets its hunt-gold buff
var bannedAccount = userSession.GetCollection<Server.DBModels.AccountInfo>().CreateNewObject();
var bannedChar = userSession.GetCollection<Server.DBModels.CharacterInfo>().CreateNewObject();
bannedChar.Account = bannedAccount;
Server.Envir.SEnvir.Now = DateTime.Now; // the server sets it every loop
bool shownBefore = !Server.Envir.SEnvir.HiddenFromRanking(bannedChar);
bannedAccount.Banned = true; bannedAccount.BanExpiry = DateTime.Now.AddDays(1);
bool hiddenWhileBanned = Server.Envir.SEnvir.HiddenFromRanking(bannedChar);
Server.Envir.Config.RankingHideBanned = false;
bool shownWhenOff = !Server.Envir.SEnvir.HiddenFromRanking(bannedChar);
Server.Envir.Config.RankingHideBanned = true;
bannedAccount.BanExpiry = DateTime.Now.AddDays(-1);
bool shownAfterBan = !Server.Envir.SEnvir.HiddenFromRanking(bannedChar);
Check(shownBefore && hiddenWhileBanned && shownWhenOff && shownAfterBan,
      "P2-17 ⑦: a banned account's character leaves the ranking while the ban lasts, and is back when it ends (or with the switch off)");

Server.Envir.Config.PetRegenByMode = true;
bool regenOn = Server.Models.MonsterObject.PetRegenDelay(PetMode.None, TimeSpan.FromSeconds(10)) == TimeSpan.FromSeconds(2)
    && Server.Models.MonsterObject.PetRegenDelay(PetMode.Both, TimeSpan.FromSeconds(10)) == TimeSpan.FromSeconds(10)
    && Server.Models.MonsterObject.PetRegenDelay(null, TimeSpan.FromSeconds(3)) == TimeSpan.FromSeconds(3);
Server.Envir.Config.PetRegenByMode = false;
Check(regenOn && Server.Models.MonsterObject.PetRegenDelay(PetMode.None, TimeSpan.FromSeconds(10)) == TimeSpan.FromSeconds(10),
      "P2-17 ⑨: with the switch on a pet heals every 2 s when told not to attack, else 10 s; wild monsters and the switch off keep their delay");

// P2-17 ⑧: device blacklist after wrong GM passwords.
Server.Envir.DeviceBlocks.FilePath = dir + "BlockedDevices.txt";
Server.Envir.DeviceBlocks.Reload();
Check(Server.Envir.DeviceBlocks.BlockFor(4) == TimeSpan.Zero && Server.Envir.DeviceBlocks.BlockFor(5) == TimeSpan.FromDays(1)
      && Server.Envir.DeviceBlocks.BlockFor(8) == TimeSpan.FromDays(7) && Server.Envir.DeviceBlocks.BlockFor(12) == TimeSpan.FromDays(30),
      "P2-17 ⑧: 5 / 8 / 10 wrong GM passwords block the device for 1 / 7 / 30 days");
var gmAccount = userSession.GetCollection<Server.DBModels.AccountInfo>().CreateNewObject();
gmAccount.EMailAddress = "gm@test.local"; gmAccount.GMLevel = Server.Envir.Commands.GMLevel.Admin;
var plainAccount = userSession.GetCollection<Server.DBModels.AccountInfo>().CreateNewObject();
plainAccount.EMailAddress = "player@test.local";
for (int n = 1; n <= 6; n++) { Server.Envir.DeviceBlocks.WrongPassword(gmAccount, "DEV-GM", n); Server.Envir.DeviceBlocks.WrongPassword(plainAccount, "DEV-PLAYER", n); }
bool gmBlocked = Server.Envir.DeviceBlocks.IsBlocked("DEV-GM", out TimeSpan gmLeft);
bool playerFree = !Server.Envir.DeviceBlocks.IsBlocked("DEV-PLAYER", out _);
Server.Envir.DeviceBlocks.Reload(); // read back from the file
bool kept = Server.Envir.DeviceBlocks.IsBlocked("DEV-GM", out _);
Server.Envir.Config.AdminDeviceBlock = false;
bool offLets = !Server.Envir.DeviceBlocks.IsBlocked("DEV-GM", out _);
Server.Envir.Config.AdminDeviceBlock = true;
bool removed = Server.Envir.DeviceBlocks.Remove("DEV-GM") && !Server.Envir.DeviceBlocks.IsBlocked("DEV-GM", out _);
Server.Envir.DeviceBlocks.Reload();
bool fourth = Server.Envir.DeviceBlocks.WrongPassword(gmAccount, "DEV-GM2", 4), seventh = Server.Envir.DeviceBlocks.WrongPassword(gmAccount, "DEV-GM2", 7),
     playerSaid = Server.Envir.DeviceBlocks.WrongPassword(plainAccount, "DEV-P2", 7);
Server.Envir.DeviceBlocks.Remove("DEV-GM2");
Check(!fourth && seventh && !playerSaid, "P2-17 ⑧: every GM wrong try from the 5th blocks (the 7th too, not only 5/8/10) and says so, so the login skips upstream's 1-minute account ban");
Check(gmBlocked && gmLeft > TimeSpan.FromHours(23) && playerFree && kept && offLets && removed && !Server.Envir.DeviceBlocks.IsBlocked("DEV-GM", out _),
      "P2-17 ⑧: a GM account's 5th wrong password blocks that device a day (a player's does not); the list survives a restart, the switch and @解除设备 lift it");

// P2-18: casting speed (the client and the server use the same Globals.CastDelay).
Check(Globals.CastDelay(MagicType.Heal, 0) == Globals.MagicDelay && Globals.CastDelay(MagicType.Heal, 3) == Globals.MagicDelay - TimeSpan.FromMilliseconds(63)
      && Globals.CastDelay(MagicType.Heal, 40) == Globals.MagicDelay - TimeSpan.FromMilliseconds(16 * 21) && Globals.CastDelay(MagicType.FireBall, 10) == Globals.MagicDelay
      && Globals.MagicSpeedSkills.Count == 37
      && Globals.CastDelay(MagicType.FireBall, 0, true) == TimeSpan.FromMilliseconds(1333) && Globals.CastDelay(MagicType.FireBall, 0) == Globals.MagicDelay,
      "P2-18: each MagicSpeed point takes 21 ms off the wait after the fork's 37 support spells (capped at 16), attack spells unchanged");
Check(!Server.Envir.Config.MagicSpeedByLevel && !Server.Envir.Config.PetHPByRebirth && !Server.Envir.Config.MonsterCritFromStats && !Server.Envir.Config.FastFireMagic,
      "P2-18 / P2-17 ①: casting speed by level, pet health by rebirth and monsters' own crit chance are off by default (upstream)");

// P2-17 ⑩: auto-hunt time card, cleared each month.
var hunter = userSession.GetCollection<Server.DBModels.AccountInfo>().CreateNewObject();
hunter.AutoTime = 3600;
bool firstKeeps = !Server.Models.PlayerObject.AutoHuntMonthReset(hunter, new DateTime(2026, 12, 25)) && hunter.AutoTime == 3600;
bool sameMonthKeeps = !Server.Models.PlayerObject.AutoHuntMonthReset(hunter, new DateTime(2026, 12, 31)) && hunter.AutoTime == 3600;
bool newMonthClears = Server.Models.PlayerObject.AutoHuntMonthReset(hunter, new DateTime(2027, 1, 1)) && hunter.AutoTime == 0;
Check(!Server.Envir.Config.AutoHuntTimeLimited && firstKeeps && sameMonthKeeps && newMonthClears
      && Server.Models.PlayerObject.AutoHuntTimeText(3900) == "1 小时 5 分",
      "P2-17 ⑩: hunting time is off by default; it is kept within a month (and when the month was never recorded) and cleared when a new one starts");
// Auto-hunt hits trees (AI 4, e.g. 栗子树: 1 damage a hit, MR 500 blocks spells) by hand instead of casting at them.
Check(Server.Models.PlayerObject.AutoHuntSpellsUseless(new Server.Models.Monsters.TreeMonster()) && Server.Models.PlayerObject.AutoHuntSpellsUseless(new Server.Models.Monsters.QuartzTree())
      && !Server.Models.PlayerObject.AutoHuntSpellsUseless(new Server.Models.MonsterObject()) && Server.Models.PlayerObject.AutoHuntNoDamageSeconds > 0,
      "auto-hunt hits trees by hand (spells do nothing to them), other monsters are cast at; a target not hurt for a while is given up on");
// 大补帖 hunt+: monster lists, town return reasons, support gaps; all new options off by default (an older client's packet keeps them).
{
    var names = Server.Models.PlayerObject.ParseMonsterNames(" 鸡；鹿,鸡 ;、稻草人;;" + new string('长', 31));
    var hpInfo = userSession.GetCollection<ItemInfo>().CreateNewObject();
    hpInfo.ItemName = "测试红药"; hpInfo.ItemType = ItemType.Consumable; hpInfo.Shape = 0; hpInfo.CanAutoPot = true; hpInfo.Stats[Stat.Health] = 50;
    var mpInfo = userSession.GetCollection<ItemInfo>().CreateNewObject();
    mpInfo.ItemName = "测试蓝药"; mpInfo.ItemType = ItemType.Consumable; mpInfo.Shape = 0; mpInfo.CanAutoPot = true; mpInfo.Stats[Stat.Mana] = 50;
    var hp = userSession.GetCollection<Server.DBModels.UserItem>().CreateNewObject(); hp.Info = hpInfo; hp.Count = 1;
    var mp = userSession.GetCollection<Server.DBModels.UserItem>().CreateNewObject(); mp.Info = mpInfo; mp.Count = 1;
    var bag = new Server.DBModels.UserItem[4];
    bag[0] = hp; bag[1] = mp;
    string none = Server.Models.PlayerObject.AutoHuntTownReason(bag, true, true, 10, 100);
    bag[1] = null;
    string noMp = Server.Models.PlayerObject.AutoHuntTownReason(bag, true, true, 10, 100);
    string warrior = Server.Models.PlayerObject.AutoHuntTownReason(bag, true, false, 10, 100); // never had MP potions
    string heavy = Server.Models.PlayerObject.AutoHuntTownReason(bag, true, false, 100, 100);
    bag[1] = bag[2] = bag[3] = hp;
    string full = Server.Models.PlayerObject.AutoHuntTownReason(bag, true, false, 10, 100);
    var onlyHp = new Server.DBModels.UserItem[4]; onlyHp[0] = hp;
    string companionMp = Server.Models.PlayerObject.AutoHuntTownReason(onlyHp, true, true, 10, 100, new[] { mp, null });
    string companionNone = Server.Models.PlayerObject.AutoHuntTownReason(onlyHp, true, true, 10, 100, new Server.DBModels.UserItem[2]);
    var gap = (Func<double, int, bool, double>)((n, sec, timed) => Server.Models.PlayerObject.AutoHuntSupportGap(TimeSpan.FromSeconds(n), sec, timed).TotalSeconds);
    var fresh = new Server.DBModels.CharacterInfo();
    var oldPacket = new Library.Network.ClientPackets.ZZAutoHuntSet();
    Check(string.Join("|", names) == "鸡|鹿|稻草人" && none == null && noMp == "蓝药用完了" && warrior == null && heavy == "背包满了" && full == "背包满了"
          && gap(30, 0, true) == 30 && gap(30, 10, true) == 10 && gap(3, 10, false) == 10 && gap(3, 1, false) == 3
          && !fresh.AutoHuntPlayerRandom && !fresh.AutoHuntBossRandom && fresh.AutoHuntFewMonsters == 0 && fresh.AutoHuntSearchRange == 0
          && fresh.AutoHuntSwitchSeconds == 0 && !fresh.AutoHuntTownReturn && !fresh.AutoHuntPoison && fresh.AutoHuntSupport1Seconds == 0
          && oldPacket.SkipMonsters == null && Server.Models.PlayerObject.AutoHuntMaxSearchRange == 30
          && !Server.Envir.Config.AutoHuntTimedRandom && !Server.Envir.Config.AutoHuntRepair && fresh.AutoHuntRandomSeconds == 0 && fresh.AutoHuntRepairMinutes == 0 && oldPacket.RandomSeconds == 0 && oldPacket.RepairMinutes == 0,
          $"大补帖 hunt+: monster names split on ; , ；，、 without repeats or over-long ones ({string.Join("|", names)}); town return when potions it started with run out or the bag is full (slots or weight) ({none}/{noMp}/{warrior}/{heavy}/{full}); support gaps; everything off by default and kept for an older client");
    Check(companionMp == null && companionNone == "蓝药用完了"
          && Server.Models.PlayerObject.AutoHuntRandomWait >= 10 && Server.Models.PlayerObject.AutoHuntFewMonstersWait >= 30 && Server.Models.PlayerObject.AutoHuntPoisonMaxTries == 2,
          $"大补帖 hunt+: potions in the companion's bag count for town return; random jumps wait {Server.Models.PlayerObject.AutoHuntRandomWait}/{Server.Models.PlayerObject.AutoHuntFewMonstersWait} s; poison gives up after 2 casts that do not take ({companionMp}/{companionNone})");
    Library.SystemModels.MonsterInfo Mon(string name, bool boss, decimal xp) { var m = Info(0); m.MonsterName = name; m.IsBoss = boss; m.Experience = xp; return m; }
    var bossInfo = Mon("Boss", true, 1000);
    var noXpInfo = Mon("防挂机使者", true, 0);
    var plainInfo = Mon("鸡", false, 10);
    bool realBoss = Server.Models.PlayerObject.AutoHuntIsRealBoss(new Server.Models.MonsterObject { MonsterInfo = bossInfo });
    bool noXp = Server.Models.PlayerObject.AutoHuntIsRealBoss(new Server.Models.MonsterObject { MonsterInfo = noXpInfo });
    bool plain = Server.Models.PlayerObject.AutoHuntIsRealBoss(new Server.Models.MonsterObject { MonsterInfo = plainInfo });
    bool gate = Server.Models.PlayerObject.AutoHuntIsRealBoss(new Server.Models.Monsters.NetherworldGate { MonsterInfo = bossInfo });
    bool flag = Server.Models.PlayerObject.AutoHuntIsRealBoss(new Server.Models.Monsters.CastleFlag { MonsterInfo = bossInfo });
    Check(realBoss && !noXp && !plain && !gate && !flag,
          $"大补帖 hunt+: 「Boss随机」 runs from a real boss only, not from one without experience (防挂机使者), a gate or a castle flag ({realBoss}/{noXp}/{plain}/{gate}/{flag})");
}

// P2-15: the fork database converter, on the fork's 2022 database when it is there (ZIRCON_TEST_DATA or D:\code\ZirconTestData).
string data = Environment.GetEnvironmentVariable("ZIRCON_TEST_DATA") ?? @"D:\code\ZirconTestData";
string forkDb = Path.Combine(data, "fork-db-2022");
string converter = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Tools", "ConvertForkDatabase"));
if (!File.Exists(Path.Combine(forkDb, "System.db")))
    Console.WriteLine($"  (no fork database in {forkDb}: converter checks skipped)");
else
{
    string outDir = Path.Combine(dir, "converted");
    byte[] before = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(forkDb, "System.db")));
    var run = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet", $"run --project \"{converter}\" -- \"{forkDb}\" \"{outDir}\"") { RedirectStandardOutput = true, RedirectStandardError = true })!;
    string report = run.StandardOutput.ReadToEnd() + run.StandardError.ReadToEnd();
    run.WaitForExit();
    byte[] after = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(forkDb, "System.db")));
    Check(run.ExitCode == 0 && report.Contains("Result: every enum value converted"), $"the fork database converts, every enum value by name (exit {run.ExitCode})");
    Check(before.SequenceEqual(after) && File.Exists(Path.Combine(outDir, "System.db")) && File.Exists(Path.Combine(outDir, "Users.db")), "the fork's files are not changed; the result is in the output folder");
    var rerun = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet", $"run --project \"{converter}\" --no-build -- \"{forkDb}\" \"{outDir}\"") { RedirectStandardOutput = true, RedirectStandardError = true })!;
    rerun.StandardOutput.ReadToEnd(); rerun.WaitForExit();
    Check(rerun.ExitCode == 2, "an output folder that is not empty is refused");

    var conv = new MirDB.Session(MirDB.SessionMode.Both, outDir + Path.DirectorySeparatorChar, Path.Combine(outDir, "bk") + Path.DirectorySeparatorChar) { BackUp = false };
    conv.Initialize(typeof(MonsterInfo).Assembly, typeof(Server.DBModels.AccountInfo).Assembly);
    var cMonsters = conv.GetCollection<MonsterInfo>().Binding;
    var cMaps = conv.GetCollection<MapInfo>().Binding;
    Check(cMonsters.Count == 461 && cMaps.Count == 354 && conv.GetCollection<DropInfo>().Count == 13136 && conv.GetCollection<RespawnInfo>().Count == 1831 && conv.GetCollection<MagicInfo>().Count == 162,
          $"every row is kept (monsters {cMonsters.Count}, maps {cMaps.Count}, drops, spawns, skills)");
    var gold = conv.GetCollection<CurrencyInfo>().Binding.FirstOrDefault(c => c.Type == CurrencyType.Gold);
    Check(gold?.DropItem != null && conv.GetCollection<CurrencyInfo>().Binding.Any(c => c.Type == CurrencyType.GameGold) && conv.GetCollection<CurrencyInfo>().Binding.Any(c => c.Type == CurrencyType.HuntGold),
          $"Gold (drop item {gold?.DropItem?.ItemName}), GameGold and HuntGold currencies are added");
    // The same rows unconverted (a copy loaded as is): their raw numbers are the fork's.
    string rawDir = Path.Combine(dir, "raw");
    Directory.CreateDirectory(rawDir);
    File.Copy(Path.Combine(forkDb, "System.db"), Path.Combine(rawDir, "System.db"));
    var raw = new MirDB.Session(MirDB.SessionMode.System, rawDir + Path.DirectorySeparatorChar, Path.Combine(rawDir, "bk") + Path.DirectorySeparatorChar) { BackUp = false };
    raw.Initialize(typeof(MonsterInfo).Assembly, typeof(Server.DBModels.AccountInfo).Assembly);
    var rawMonsters = raw.GetCollection<MonsterInfo>().Binding.ToDictionary(m => m.Index);
    // Looks by name: the fork's numbers differ throughout (its Guard is 1, here 36; its Chicken 2, here 1...).
    var forkGuards = rawMonsters.Values.Where(m => (int)m.Image == 1).Select(m => m.Index).ToList();
    var forkChickens = rawMonsters.Values.Where(m => (int)m.Image == 2).Select(m => m.Index).ToList();
    Check(forkGuards.Count > 0 && forkGuards.All(i => cMonsters.First(m => m.Index == i).Image == MonsterImage.Guard)
          && forkChickens.Count > 0 && forkChickens.All(i => cMonsters.First(m => m.Index == i).Image == MonsterImage.Chicken),
          $"looks are renumbered by name: the fork's guards ({forkGuards.Count}) and chickens ({forkChickens.Count}) look the same here");
    Check(cMonsters.Any(m => m.Image == MonsterImage.FireBird) && cMonsters.Any(m => m.Image == MonsterImage.Qitiandashen) && cMonsters.Any(m => m.Image == MonsterImage.Taishan01),
          "the fork's own monster looks (FireBird, Qitiandashen, Taishan01) are kept under their names");
    Check(cMonsters.Any(m => m.AI == 164) && cMonsters.Any(m => m.AI == 153), "the fork's monsters keep their AI numbers (Qitiandasheng 164, FireBird 153)");
    int rawDistinct = raw.GetCollection<MagicInfo>().Binding.Select(m => m.Magic).Distinct().Count();
    int convDistinct = conv.GetCollection<MagicInfo>().Binding.Select(m => m.Magic).Distinct().Count();
    Check(cMaps.Count(m => m.Music != SoundIndex.None) > 0 && convDistinct == rawDistinct,
          $"map music is set, and no two of the fork's skills turned into the same skill ({convDistinct} different skills, as in the fork)");

    // Audit 2 (2026-12-25): enums outside the fork's Enum.cs, numbers upstream gives other meanings.
    var rawActions = raw.GetCollection<NPCAction>().Binding.ToDictionary(a => a.Index);
    var convActions = conv.GetCollection<NPCAction>().Binding.ToDictionary(a => a.Index);
    var huntgold = rawActions.Values.Where(a => (int)a.ActionType == 16).Select(a => a.Index).ToList();
    var rawChecks = raw.GetCollection<NPCCheck>().Binding.ToDictionary(c => c.Index);
    var convChecks = conv.GetCollection<NPCCheck>().Binding.ToDictionary(c => c.Index);
    var weaponFull = rawChecks.Values.Where(c => (int)c.CheckType == 17).Select(c => c.Index).ToList();
    Check(huntgold.Count > 0 && huntgold.All(i => convActions[i].ActionType == NPCActionType.GiveHuntgold)
          && weaponFull.Count > 0 && weaponFull.All(i => convChecks[i].CheckType == NPCCheckType.WeaponLevelFull),
          $"NPC scripts keep their meaning: the fork's GiveHuntgold ({huntgold.Count}) is not upstream's TakeCurrency, WeaponLevelFull ({weaponFull.Count}) is not Currency");
    var statRows = conv.GetCollection<ItemInfoStat>().Binding.Select(s => s.Stat).Concat(conv.GetCollection<MonsterInfoStat>().Binding.Select(s => s.Stat))
        .Concat(conv.GetCollection<SetInfoStat>().Binding.Select(s => s.Stat)).ToList();
    Check(statRows.All(s => Enum.IsDefined(s)) && statRows.Contains(Stat.DamageReduction) && statRows.Contains(Stat.CritReduction) && statRows.Contains(Stat.Defiance),
          "every stat row names a stat this code has (tooltips need it): the fork's DamageReduction / CritReduction kept, its commented-out stats dropped");
    var rawItems = raw.GetCollection<ItemInfo>().Binding.ToDictionary(i => i.Index);
    var wings = rawItems.Values.Where(i => (int)i.ItemType == 34).Select(i => i.Index).ToList();
    var cItems = conv.GetCollection<ItemInfo>().Binding.ToDictionary(i => i.Index);
    var rawMagic = raw.GetCollection<MagicInfo>().Binding.Where(m => (int)m.Magic == 128).Select(m => m.Index).ToList();
    var cMagic = conv.GetCollection<MagicInfo>().Binding.ToDictionary(m => m.Index);
    Check(wings.Count > 0 && wings.All(i => cItems[i].ItemType == ItemType.Nothing) && rawMagic.Count > 0 && rawMagic.All(i => (int)cMagic[i].Magic == 9128),
          $"the fork's kinds with no logic stay inert: wings (item type 34, {wings.Count}) do not become fishing gear, skill 128 (神力爆发, {rawMagic.Count}) does not become PhysicalImmunity");

    // #25: the fork author's 2025 database (in the server package from the fork's Baidu share) converts too, and every map it
    // names is in that package's Map folder; its music the fork client has no file for (Kunlun 43 ...) becomes no music.
    string db2025 = Path.Combine(data, "fork-server", "datas", "Database");
    if (!File.Exists(Path.Combine(db2025, "System.db")))
        Console.WriteLine($"  (no fork 2025 database in {db2025}: skipped)");
    else
    {
        string out2025 = Path.Combine(dir, "converted2025");
        var run25 = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet", $"run --project \"{converter}\" --no-build -- \"{db2025}\" \"{out2025}\"") { RedirectStandardOutput = true, RedirectStandardError = true })!;
        string report25 = run25.StandardOutput.ReadToEnd() + run25.StandardError.ReadToEnd();
        run25.WaitForExit();
        Check(run25.ExitCode == 0 && report25.Contains("Result: every enum value converted") && report25.Contains("MapInfo.Music -> None"),
              $"the fork's 2025 database converts, its silent map music becomes no music (exit {run25.ExitCode})");
        string raw25 = Path.Combine(dir, "raw2025");
        Directory.CreateDirectory(raw25);
        File.Copy(Path.Combine(db2025, "System.db"), Path.Combine(raw25, "System.db"));
        var r25 = new MirDB.Session(MirDB.SessionMode.System, raw25 + Path.DirectorySeparatorChar, Path.Combine(raw25, "bk") + Path.DirectorySeparatorChar) { BackUp = false };
        r25.Initialize(typeof(MonsterInfo).Assembly, typeof(Server.DBModels.AccountInfo).Assembly);
        var c25 = new MirDB.Session(MirDB.SessionMode.System, out2025 + Path.DirectorySeparatorChar, Path.Combine(out2025, "bk") + Path.DirectorySeparatorChar) { BackUp = false };
        c25.Initialize(typeof(MonsterInfo).Assembly, typeof(Server.DBModels.AccountInfo).Assembly);
        var rawMusic = r25.GetCollection<MapInfo>().Binding.ToDictionary(m => m.Index, m => (int)m.Music);
        var maps25 = c25.GetCollection<MapInfo>().Binding;
        var silent = maps25.Where(m => new[] { 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52 }.Contains(rawMusic[m.Index])).ToList();
        Check(silent.Count > 0 && silent.All(m => m.Music == SoundIndex.None) && maps25.Any(m => m.Music != SoundIndex.None),
              $"music the fork has no file for is none ({silent.Count} maps), other map music is kept");
        string mapDir = Path.Combine(data, "fork-server", "datas", "Map");
        var noFile = maps25.Where(m => !File.Exists(Path.Combine(mapDir, m.FileName + ".map"))).Select(m => m.FileName).ToList();
        Check(noFile.Count == 0, $"every one of its {maps25.Count} maps is in the server package's Map folder" + (noFile.Count > 0 ? ": missing " + string.Join(", ", noFile) : ""));
    }

    // Account fields the fork kept elsewhere: a small Users.db in the fork's layout.
    string usersDir = Path.Combine(dir, "forkusers");
    Directory.CreateDirectory(usersDir);
    File.Copy(Path.Combine(forkDb, "System.db"), Path.Combine(usersDir, "System.db"));
    DateTime banEnd = DateTime.Now.AddDays(3);
    // The fork's password hash: PBKDF2-SHA1, 1354 rounds, 16-byte salt + 20-byte hash (test value only).
    byte[] forkSalt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
    byte[] forkHash = forkSalt.Concat(System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2("fork-test-pass", forkSalt, 1354, System.Security.Cryptography.HashAlgorithmName.SHA1, 20)).ToArray();
    int bagItemInfo = raw.GetCollection<ItemInfo>().Binding.First(i => i.ItemType == ItemType.Consumable).Index;
    var tables = new (string Type, (string Name, string Type)[] Fields, Action<BinaryWriter>[] Rows)[]
    {
        ("Server.DBModels.AccountInfo",
         new[] { ("Index", "System.Int32"), ("EMailAddress", "System.String"), ("Password", "System.Byte[]"), ("Activated", "System.Boolean"), ("Banned", "System.Boolean"), ("ExpiryDate", "System.DateTime"),
                 ("Gold", "System.Int64"), ("GameGold", "System.Int32"), ("HuntGold", "System.Int32"), ("Identify", "System.Int32"), ("ForceGuild", "System.Boolean") },
         new Action<BinaryWriter>[]
         {
             w => { w.Write(1); w.Write("forkgm@test.local"); w.Write(forkHash.Length); w.Write(forkHash); w.Write(true); w.Write(true); w.Write(banEnd.ToBinary()); w.Write(123456789L); w.Write(500); w.Write(70); w.Write(2); w.Write(true); },
         }),
        ("Server.DBModels.GuildInfo", new[] { ("Index", "System.Int32"), ("GuildName", "System.String") },
         new Action<BinaryWriter>[] { w => { w.Write(1); w.Write("分支行会"); } }),
        ("Server.DBModels.GuildMemberInfo", new[] { ("Index", "System.Int32"), ("Account", "System.Int32"), ("Guild", "System.Int32") },
         new Action<BinaryWriter>[] { w => { w.Write(1); w.Write(1); w.Write(1); } }),
        ("Server.DBModels.CharacterInfo", new[] { ("Index", "System.Int32"), ("Account", "System.Int32"), ("CharacterName", "System.String") },
         new Action<BinaryWriter>[] { w => { w.Write(1); w.Write(1); w.Write("分支角色"); } }),
        ("Server.DBModels.UserItem", new[] { ("Index", "System.Int32"), ("Info", "System.Int32"), ("Character", "System.Int32"), ("Slot", "System.Int32"), ("Count", "System.Int64") },
         new Action<BinaryWriter>[] { w => { w.Write(1); w.Write(bagItemInfo); w.Write(1); w.Write(48); w.Write(1L); } }),
    };
    using (var ms = new MemoryStream())
    using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8))
    {
        w.Write(tables.Length);
        foreach (var t in tables) { w.Write(t.Type); w.Write(t.Fields.Length); foreach (var f in t.Fields) { w.Write(f.Name); w.Write(f.Type); } }
        foreach (var t in tables)
        {
            using var block = new MemoryStream();
            using (var bw = new BinaryWriter(block, System.Text.Encoding.UTF8, true))
            {
                bw.Write(t.Rows.Length); bw.Write(t.Rows.Length);
                foreach (var row in t.Rows)
                {
                    using var r = new MemoryStream();
                    using (var rw = new BinaryWriter(r, System.Text.Encoding.UTF8, true)) row(rw);
                    bw.Write((int)r.Length); bw.Write(r.ToArray());
                }
            }
            w.Write((int)block.Length); w.Write(block.ToArray());
        }
        File.WriteAllBytes(Path.Combine(usersDir, "Users.db"), ms.ToArray());
    }
    string usersOut = Path.Combine(dir, "forkusers-out");
    var urun = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet", $"run --project \"{converter}\" --no-build -- \"{usersDir}\" \"{usersOut}\"") { RedirectStandardOutput = true, RedirectStandardError = true })!;
    string ureport = urun.StandardOutput.ReadToEnd() + urun.StandardError.ReadToEnd();
    urun.WaitForExit();
    if (urun.ExitCode != 0) Console.WriteLine(ureport);
    var uconv = new MirDB.Session(MirDB.SessionMode.Both, usersOut + Path.DirectorySeparatorChar, Path.Combine(usersOut, "bk") + Path.DirectorySeparatorChar) { BackUp = false };
    uconv.Initialize(typeof(MonsterInfo).Assembly, typeof(Server.DBModels.AccountInfo).Assembly);
    var acc = uconv.GetCollection<Server.DBModels.AccountInfo>().Binding.FirstOrDefault();
    long Bal(CurrencyType t) => acc?.Currencies.FirstOrDefault(c => c.Info?.Type == t)?.Amount ?? -1;
    Check(urun.ExitCode == 0 && acc != null && Bal(CurrencyType.Gold) == 123456789 && Bal(CurrencyType.GameGold) == 500 && Bal(CurrencyType.HuntGold) == 70,
          $"the fork's account gold, 元宝 and 赏金 move to currencies ({Bal(CurrencyType.Gold)}, {Bal(CurrencyType.GameGold)}, {Bal(CurrencyType.HuntGold)}; exit {urun.ExitCode})");
    Check(acc != null && acc.Banned && Math.Abs((acc.BanExpiry - banEnd).TotalSeconds) < 1 && acc.GMLevel == Server.Envir.Commands.GMLevel.Operator && acc.GuildMember?.Forced == true,
          $"its ban end, GM level (Identify 2 = 运营者) and forced guild flag carry over ({acc?.BanExpiry}, {acc?.GMLevel}, forced {acc?.GuildMember?.Forced})");
    var bagItem = uconv.GetCollection<Server.DBModels.UserItem>().Binding.FirstOrDefault();
    Check(bagItem?.Character != null && bagItem.Slot >= 0 && bagItem.Slot < Globals.InventorySize,
          $"an item in the fork's 49th bag slot moves to a slot this code has (slot {bagItem?.Slot}; the fork's slot 48 crashes the login here)");
    bool wrongRefused = acc != null && !Server.Envir.SEnvir.AccountPasswordMatch(acc, "wrong-pass") && acc.LegacyPasswordHash;
    bool forkAccepted = acc != null && Server.Envir.SEnvir.AccountPasswordMatch(acc, "fork-test-pass");
    bool rehashed = acc != null && !acc.LegacyPasswordHash && Server.Envir.SEnvir.PasswordMatch("fork-test-pass", acc.Password);
    Check(wrongRefused && forkAccepted && rehashed, "a converted account logs in with its fork password (PBKDF2-SHA1) once, then has this code's SHA256 hash; a wrong password is refused");
}

Console.WriteLine(failed == 0 ? $"Passed {passed} fork content checks." : $"{failed} of {passed + failed} fork content checks failed.");
try { Directory.Delete(dir, true); } catch { }
return failed == 0 ? 0 : 1;
