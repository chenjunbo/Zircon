using Library;
using System;
using System.IO;
using System.Security.Cryptography;

namespace Server.Envir
{
    [ConfigPath("./Server.ini")]
    public static class Config
    {
        [ConfigSection("Network")]
        public static string IPAddress { get; set; } = "127.0.0.1";
        public static ushort Port { get; set; } = 7000;
        public static TimeSpan TimeOut { get; set; } = TimeSpan.FromSeconds(20);
        public static TimeSpan PingDelay { get; set; } = TimeSpan.FromSeconds(2);
        public static ushort UserCountPort { get; set; } = 3000;
        public static int MaxPacket { get; set; } = 50;
        public static TimeSpan PacketBanTime { get; set; } = TimeSpan.FromMinutes(5);
        public static string SyncRemotePreffix { get; set; } = "http://127.0.0.1:80/Command/";

        [ConfigSection("System")]
        public static bool CheckVersion { get; set; } = true;
        /// <summary>The client build(s) allowed in: one Zircon.dll, or several separated by ';' (Windows and Mac clients
        /// are different builds, e.g. ./Zircon.dll;./mac/arm64/Zircon.dll).</summary>
        public static string VersionPath { get; set; } = "./Zircon.dll";

        public static string MapPath { get; set; } = "./Map/";
        public static byte[] ClientHash; // the first allowed build (kept for code that shows one)
        /// <summary>Every allowed client build's hash (see <see cref="VersionPath"/>).</summary>
        public static System.Collections.Generic.List<byte[]> ClientHashes = new();
        public static string MasterPassword { get; set; } = @"REDACTED";
        public static string SyncKey { get; set; } = "REDACTED";
        /// <summary>The SyncKey shipped in the source: System.db sync refuses it (anyone could know it).</summary>
        public static readonly string BuiltInSyncKey = SyncKey;
        public const int MinSyncKeyLength = 8;
        /// <summary>A method, not a property: ConfigReader treats every static property here as a setting.</summary>
        public static bool IsSyncKeyUsable() => !string.IsNullOrEmpty(SyncKey) && SyncKey.Length >= MinSyncKeyLength && SyncKey != BuiltInSyncKey;
        public static string ClientPath { get; set; }
        public static DateTime ReleaseDate { get; set; } = new DateTime(2017, 12, 22, 18, 00, 00, DateTimeKind.Utc);
        public static bool TestServer { get; set; } = false;
        public static string StarterGuildName { get; set; } = "Starter Guild";
        public static bool LazyLoadMaps { get; set; } = true;
        /// <summary>Decision 10 ③: with lazy loading, a world map nobody has been on for this many minutes is unloaded when that loses
        /// nothing (see <see cref="SEnvir.CanUnloadMap"/>); it loads again when needed. 0: never (upstream).</summary>
        public static int UnloadIdleMapsMinutes { get; set; } = 0;
        public static DateTime EasterEventEnd { get; set; } = new DateTime(2018, 04, 09, 00, 00, 00, DateTimeKind.Utc);
        public static DateTime HalloweenEventEnd { get; set; } = new DateTime(2018, 11, 07, 00, 00, 00, DateTimeKind.Utc);
        public static DateTime ChristmasEventEnd { get; set; } = new DateTime(2019, 01, 03, 00, 00, 00, DateTimeKind.Utc);
        public static TimeSpan DBSaveDelay { get; set; } = TimeSpan.FromMinutes(5);
        public static bool EncryptionEnabled { get; set; } = false;
        public static string EncryptionKey { get; set; } = string.Empty;
        /// <summary>Users.db's own key (base64, 32 bytes). Clients get EncryptionKey to read System.db, so Users.db must not
        /// use it. Empty: Users.db uses EncryptionKey (servers encrypted before the keys were split); re-key to split.</summary>
        public static string UsersEncryptionKey { get; set; } = string.Empty;

        [ConfigSection("Control")]
        public static bool AllowLogin { get; set; } = true;
        /// <summary>P9-1: only accounts with a game master level (or web admins) can log in; players see MaintenanceMessage.</summary>
        public static bool MaintenanceMode { get; set; } = false;
        /// <summary>What players are told during maintenance. Empty: the standard text in the player's language.</summary>
        public static string MaintenanceMessage { get; set; } = "";
        /// <summary>Upstream's guard: logging in to an account that is online from another IP and another device kicks the
        /// player, sets a random password and mails it. Off: the second login only ends the first session (log in again to
        /// play), so a player on two computers (Windows and Mac) is not locked out, and a server that sends no mail never
        /// leaves a password nobody knows.</summary>
        public static bool AccountInUseResetsPassword { get; set; } = false;
        /// <summary>P2-10 (fork ConnectionLimit): refuse player logins while more connections than this are open; admin logins still work. 0: no limit.</summary>
        public static int ConnectionLimit { get; set; } = 0;
        /// <summary>P2-10 (fork 排名只显示前多少名): players only see the top N of the rankings (admins see all). 0: no limit.</summary>
        public static int RankingTopLimit { get; set; } = 0;
        /// <summary>P2-10 (fork WelcomeWordsFile): a text file; each non-empty line is sent as an announcement when a player enters the game.
        /// Re-read when the file changes. Empty: none.</summary>
        public static string WelcomeMessagesFile { get; set; } = "";
        /// <summary>P2-10 (fork 玩家数据备份间隔): Users.db keeps one backup file per this many minutes (later saves in the same window overwrite it).</summary>
        public static int UserBackupIntervalMinutes { get; set; } = 60;
        public static bool AllowNewAccount { get; set; } = true;
        public static bool AllowChangePassword { get; set; } = true;

        public static bool AllowRequestPasswordReset { get; set; } = true;
        public static bool AllowWebResetPassword { get; set; } = true;
        public static bool AllowManualResetPassword { get; set; } = true;

        public static bool AllowDeleteAccount { get; set; } = true;

        public static bool AllowManualActivation { get; set; } = true;
        public static bool AllowWebActivation { get; set; } = true;
        public static bool AllowRequestActivation { get; set; } = true;
        public static bool AllowSystemDBSync { get; set; } = false;

        public static bool AllowNewCharacter { get; set; } = true;
        public static bool AllowDeleteCharacter { get; set; } = true;
        public static bool AllowStartGame { get; set; }
        public static TimeSpan RelogDelay { get; set; } = TimeSpan.FromSeconds(10);
        public static bool AllowWarrior { get; set; } = true;
        public static bool AllowWizard { get; set; } = true;
        public static bool AllowTaoist { get; set; } = true;
        public static bool AllowAssassin { get; set; } = true;

        /// <summary>P9-16: limits against programs that connect, register, log in, make characters or chat in masses (see BotGuard). 0 = no limit.</summary>
        [ConfigSection("BotGuard")]
        public static bool BotGuardEnabled { get; set; } = true;
        /// <summary>During an attack: every limit below counts as a third.</summary>
        public static bool BotGuardStrict { get; set; } = false;
        /// <summary>This computer's own addresses are never limited. Keep it on when players come through a tunnel that makes them all look local.</summary>
        public static bool BotGuardExemptLocal { get; set; } = true;
        /// <summary>Addresses that are never limited (a net cafe, a proxy), separated by spaces or commas.</summary>
        public static string BotGuardExemptIPs { get; set; } = "";
        /// <summary>How long an address that connects or fails to log in too often is refused.</summary>
        public static int BotGuardBlockMinutes { get; set; } = 30;
        public static int MaxConnectionsPerIP { get; set; } = 50;
        public static int MaxConnectsPerMinutePerIP { get; set; } = 120;
        /// <summary>Wrong passwords and unknown accounts within 10 minutes.</summary>
        public static int MaxFailedLoginsPerIP { get; set; } = 30;
        /// <summary>More accounts than this in a day are refused (upstream: 6, then blocked for 7 days, which hit everyone behind the address).</summary>
        public static int MaxNewAccountsPerIPPerDay { get; set; } = 6;
        public static int MaxNewAccountsPerDevicePerDay { get; set; } = 6;
        /// <summary>By everybody together, for attacks from many addresses.</summary>
        public static int MaxNewAccountsPerMinute { get; set; } = 30;
        public static int MaxNewCharactersPerIPPerHour { get; set; } = 30;
        public static int MaxOnlinePerIP { get; set; } = 0;
        public static int MaxOnlinePerDevice { get; set; } = 0;
        public static int MaxChatPer10Seconds { get; set; } = 12;
        public static int ChatFloodMuteMinutes { get; set; } = 5;
        /// <summary>P9-17: a picture of digits to type in before an account is made. Needs a client that knows it: update the players' clients first.</summary>
        public static bool HumanCheckRegister { get; set; } = false;
        /// <summary>The same of suspicious players in the game (below, and chat floods); who does not answer is disconnected.</summary>
        public static bool HumanCheckInGame { get; set; } = false;
        public static int HumanCheckPlayersPerDevice { get; set; } = 3;
        public static int HumanCheckPlayersPerIP { get; set; } = 5;
        /// <summary>Everybody, each so many minutes in the game (0: only the suspicious). It also hits players who hunt automatically and are away.</summary>
        public static int HumanCheckEveryMinutes { get; set; } = 0;
        /// <summary>Who passed is not asked again for being suspicious in this time.</summary>
        public static int HumanCheckValidHours { get; set; } = 24;
        public static int HumanCheckSeconds { get; set; } = 180;

        [ConfigSection("Mail")]
        public static string MailServer { get; set; } = @"smtp.gmail.com";
        public static int MailPort { get; set; } = 587;
        public static bool MailUseSSL { get; set; } = true;
        public static string MailAccount { get; set; } = @"admin@zirconserver.com";
        public static string MailPassword { get; set; } = @"REDACTED";
        public static string MailFrom { get; set; } = "admin@zirconserver.com";
        public static string MailDisplayName { get; set; } = "Admin";

        [ConfigSection("WebServer")]
        public static bool EnableWebServer { get; set; } = false;
        public static string WebPrefix { get; set; } = @"http://*:80/Command/";
        public static string WebCommandLink { get; set; } = @"https://www.zirconserver.com/Command";

        public static string ActivationSuccessLink { get; set; } = @"https://www.zirconserver.com/activation-successful/";
        public static string ActivationFailLink { get; set; } = @"https://www.zirconserver.com/activation-unsuccessful/";
        public static string ResetSuccessLink { get; set; } = @"https://www.zirconserver.com/password-reset-successful/";
        public static string ResetFailLink { get; set; } = @"https://www.zirconserver.com/password-reset-unsuccessful/";
        public static string DeleteSuccessLink { get; set; } = @"https://www.zirconserver.com/account-deletetion-successful/";
        public static string DeleteFailLink { get; set; } = @"https://www.zirconserver.com/account-deletetion-unsuccessful/";

        public static string BuyPrefix { get; set; } = @"http://*:80/BuyGameGold/";
        public static string BuyAddress { get; set; } = @"http://145.239.204.13/BuyGameGold";
        public static string IPNPrefix { get; set; } = @"http://*:80/IPN/";
        public static string ReceiverEMail { get; set; } = @"REDACTED";
        public static bool ProcessGameGold { get; set; } = true;
        public static bool AllowBuyGameGold { get; set; } = true;


        [ConfigSection("Players")]
        /// <summary>How far players see (cells): objects, broadcasts, chat. 40 fills a 4K screen (the client shows about 40 x 33 cells around the player).</summary>
        public static int MaxViewRange { get; set; } = 40;
        /// <summary>P2-17 ⑤ (fork 二手货): equipment and ore bought from NPCs have random lower durability, scaled by the
        /// goods' Rate (see SEnvir.MakeSecondHand). Off: always new (upstream).</summary>
        public static bool NpcGoodsUsed { get; set; } = false;
        /// <summary>P2-17 ⑦ (fork): characters of a banned account are left out of the ranking until the ban ends.</summary>
        public static bool RankingHideBanned { get; set; } = true;
        /// <summary>P2-17 ⑨ (fork): pets heal every 2 s while told not to attack (PetMode None), else every 10 s. Off: always as monsters (upstream).</summary>
        public static bool PetRegenByMode { get; set; } = false;
        /// <summary>P2-17 ⑧ (fork): a device typing a GM account's password wrong 5 / 8 / 10 times is refused for 1 / 7 / 30 days (DeviceBlocks).</summary>
        public static bool AdminDeviceBlock { get; set; } = true;
        /// <summary>How far the game acts (cells): monster targets and boss skills, who an attack counts from, group EXP, poison, talking to NPCs. Was MaxViewRange (18) before they were split.</summary>
        public static int MaxActionRange { get; set; } = 18;
        public static TimeSpan ShoutDelay { get; set; } = TimeSpan.FromSeconds(10);
        public static TimeSpan GlobalDelay { get; set; } = TimeSpan.FromSeconds(60);
        public static int MaxLevel { get; set; } = 10;
        public static int DayCycleCount { get; set; } = 3;
        public static int SkillExp { get; set; } = 3;
        /// <summary>Fork 技能最高等级: the highest level a skill reaches by reading its book again (levels past 3); 4 = upstream,
        /// the fork used 6. Each level past 3 needs (level - 2) × 500 book experience. Chances that some skills roll against
        /// the level (summons, pulls, Fatal Blow) still count from 4, so a higher cap only adds levels.</summary>
        public static int MagicMaxLevel { get; set; } = Globals.MagicMaxLevel;
        public static bool AllowObservation { get; set; } = true;
        public static bool AllowWaypoints { get; set; } = true;
        public static int MaxWaypoints { get; set; } = 5;
        public static TimeSpan BrownDuration { get; set; } = TimeSpan.FromSeconds(60);
        public static int PKPointRate { get; set; } = 50;
        public static TimeSpan PKPointTickRate { get; set; } = TimeSpan.FromSeconds(60);
        public static int RedPoint { get; set; } = 200;
        public static TimeSpan PvPCurseDuration { get; set; } = TimeSpan.FromMinutes(60);
        public static int PvPCurseRate { get; set; } = 4;
        public static TimeSpan AutoReviveDelay { get; set; } = TimeSpan.FromMinutes(10);
        public static TimeSpan RankChangeResetDelay { get; set; } = TimeSpan.FromHours(24);
        public static bool EnableStruck { get; set; } = false;
        public static bool EnableHermit { get; set; } = false;
        public static bool EnableGroupLoot { get; set; } = false;

        [ConfigSection("Monsters")]
        public static TimeSpan DeadDuration { get; set; } = TimeSpan.FromMinutes(1);
        /// <summary>How many monsters every spawn keeps alive, in percent (100 = as the spawn rows say; 200 = twice as
        /// many). Each map can have its own percent on top (web admin map page, MapSpawns).</summary>
        public static int MonsterSpawnPercent { get; set; } = 100;
        /// <summary>Whether the spawn percents also apply to bosses (off: bosses stay as their rows say).</summary>
        public static bool MonsterSpawnPercentBosses { get; set; } = false;
        /// <summary>P2-17 ① (fork 大BOSS暴击): critical hit chance (%) of bosses from <see cref="BigBossMinLevel"/> up; other
        /// monsters stay at 1%. 1: as upstream (the fork used 5). @大BOSS暴击 changes it in game.</summary>
        public static int BigBossCriticalChance { get; set; } = 1;
        public static int BigBossMinLevel { get; set; } = 250;
        /// <summary>P2-17 ① (fork): monsters use their own CriticalChance stat when they have one. Off: always 1 % / the big-boss value (upstream).</summary>
        public static bool MonsterCritFromStats { get; set; } = false;
        /// <summary>P2-18 (fork): casting speed +1 per 15 levels (up to +3), like attack speed. Off = upstream (only items give it).</summary>
        public static bool MagicSpeedByLevel { get; set; } = false;
        /// <summary>P2-18 (fork): pets get 40 % more health per rebirth of their owner, compounding. Off = upstream.</summary>
        public static bool PetHPByRebirth { get; set; } = false;
        /// <summary>P2-18 (fork): 7 fire spells (fire ball, fire wall, meteor shower...) wait 1.33 s after a cast instead of 2 s. Off = upstream.</summary>
        public static bool FastFireMagic { get; set; } = false;
        /// <summary>Fork: after 5 wrong passwords a player's account is shut for (tries + 5) minutes. Off = upstream (1 minute).</summary>
        public static bool WrongPasswordBanGrows { get; set; } = false;
        /// <summary>P2-10 (fork 宠物不追击距离玩家多少格以外的敌人): a pet drops a target further than this from its owner. 0: no limit.</summary>
        public static int PetChaseRange { get; set; } = 0;
        /// <summary>P2-10 (fork 不掉落低于本价格的普通药水): monsters do not drop plain common potions cheaper than this. 0: off.</summary>
        public static int MinCommonPotionDropPrice { get; set; } = 0;
        /// <summary>P2-10 (fork 道具呼唤的怪物存活分钟): a boss summoned by an item (MapSummoning) despawns after this long. 0: it stays (upstream).</summary>
        public static TimeSpan ItemSummonedMonsterLifetime { get; set; } = TimeSpan.Zero;
        /// <summary>P2-10 (fork DropLowestEquipmentsExcludeWeapon / DropLowestWeapon): common armour, helmets, shoes and jewellery
        /// (or weapons) without added stats that need a level below this are not dropped. 0: off.</summary>
        public static int DropMinArmourLevel { get; set; } = 0;
        public static int DropMinWeaponLevel { get; set; } = 0;
        /// <summary>P2-10 (fork DropNothingTypeCommonItem): drop common items of type Nothing that have no effect (true: upstream).</summary>
        public static bool DropCommonPlainItems { get; set; } = true;
        /// <summary>P2-10 (fork, hard-coded there): drop common poisons, amulets and torches (true: upstream; the fork never drops them).</summary>
        public static bool DropCommonPoisonsAmuletsTorches { get; set; } = true;
        /// <summary>P2-10 (fork Boss掉落倍率, for level 250 bosses): bosses of at least this level do not use the killer's base
        /// drop rate bonus (Stat.BaseDropRate) but <see cref="BossDropRate"/> instead. 0: off (upstream); the fork uses 250.</summary>
        public static int BossDropRateLevel { get; set; } = 0;
        /// <summary>P2-10: the drop rate bonus in percent for those bosses (fork default 0 = no bonus).</summary>
        public static int BossDropRate { get; set; } = 0;
        public static TimeSpan HarvestDuration { get; set; } = TimeSpan.FromMinutes(5);
        public static int MysteryShipRegionIndex { get; set; } = 0;
        public static int LairRegionIndex { get; set; } = 0;

        [ConfigSection("Items")]
        public static TimeSpan DropDuration { get; set; } = TimeSpan.FromMinutes(60);
        public static int DropDistance { get; set; } = 5;
        public static int DropLayers { get; set; } = 5;
        public static int TorchRate { get; set; } = 10;
        public static int MaxGemPurity { get; set; } = 100;
        /// <summary>P2-3: bag and storage sort order. false (upstream): type, name, count. true (fork): type, database order
        /// (usually low to high grade), refine level, added stats, durability; item parts grouped by the item they make.</summary>
        public static bool ItemSortByDatabaseOrder { get; set; } = false;
        /// <summary>P2-10 (fork 武器重置冷却分钟): how long a weapon must wait before it can be reset again.</summary>
        public static TimeSpan WeaponResetCoolDown { get; set; } = TimeSpan.FromDays(14);
        /// <summary>P2-7 (fork 武器重置等待分钟): how long a weapon reset at the NPC takes before it can be collected.</summary>
        public static TimeSpan WeaponResetWait { get; set; } = Globals.RefineTimes[RefineQuality.Precise];
        /// <summary>P2-7 (fork 武器重置保留五分之一属性): a reset keeps a fifth of the refined stats.</summary>
        public static bool WeaponResetKeepStats { get; set; } = true;
        /// <summary>P2-7 (fork 武器精炼最大几率基数 / 武器精炼几率基数): weapon refine chances, in percent:
        /// maximum = MaxChanceBase - weapon level; base = ChanceBase - weapon level × ChancePerLevel.</summary>
        public static int WeaponRefineMaxChanceBase { get; set; } = 90;
        public static int WeaponRefineChanceBase { get; set; } = 60;
        public static int WeaponRefineChancePerLevel { get; set; } = 5;
        /// <summary>Decision 15 (fork 武器最高精炼等级): elite weapons reach at most this level, each lower quality
        /// <see cref="WeaponRefineCapRarityStep"/> less (fork: 20 / 17 / 14). 0: no cap (upstream).</summary>
        public static int WeaponRefineCap { get; set; } = 0;
        public static int WeaponRefineCapRarityStep { get; set; } = 3;
        /// <summary>Decision 18 ①: players may turn on auto pickup (the server picks up the items their pickup filter wants,
        /// one every half second within pickup range). Off: upstream (pickup key only).</summary>
        public static bool AllowAutoPickup { get; set; } = false;
        /// <summary>Decision 18: players may turn on auto-hunt run by the server (find, walk to and attack monsters). Off: upstream.</summary>
        public static bool AllowAutoHunt { get; set; } = false;
        /// <summary>Maps where auto-hunt is not allowed: file names, descriptions or indexes, comma separated.</summary>
        public static string AutoHuntBlockedMaps { get; set; } = "";
        /// <summary>How far (cells) auto-hunt looks for monsters around the player.</summary>
        public static int AutoHuntSearchRange { get; set; } = 12;
        /// <summary>大补帖 hunt+ 定时随机: hunters may use a random scroll every N seconds (at least 30). Off: only on players, bosses or few monsters.</summary>
        public static bool AutoHuntTimedRandom { get; set; } = false;
        /// <summary>大补帖 hunt+ 定时特修: hunters may have their worn items special-repaired for gold every N minutes (at least 5), without an NPC.</summary>
        public static bool AutoHuntRepair { get; set; } = false;
        /// <summary>What the field repair costs, in percent of the NPC's special repair price (100-1000).</summary>
        public static int AutoHuntRepairCostPercent { get; set; } = 200;
        /// <summary>P2-17 ⑩ (fork 挂机时长): auto-hunt uses up the account's hunting time, bought with consumables of shape 29
        /// (Durability = seconds added) and cleared at the start of each month. Off: no time limit (decision 18).</summary>
        public static bool AutoHuntTimeLimited { get; set; } = false;
        /// <summary>When hunting time is reset (see <see cref="AutoHuntTime"/>): Monthly (the fork's, on the 1st), Weekly, Daily or
        /// Never. At a reset each account's time becomes its allowance (bought time left over is not kept).</summary>
        public static string AutoHuntTimeReset { get; set; } = "Monthly";
        /// <summary>The hour (0-23, server time) a reset happens at.</summary>
        public static int AutoHuntResetHour { get; set; } = 0;
        /// <summary>Weekly resets: the day, 1 = Monday ... 7 = Sunday.</summary>
        public static int AutoHuntResetWeekday { get; set; } = 1;
        /// <summary>Free hunting time every account gets at each reset (an account may have its own). 0: none (the fork's).</summary>
        public static TimeSpan AutoHuntFreeTime { get; set; } = TimeSpan.Zero;
        /// <summary>Game gold (元宝) for one hour of hunting time, bought by players with @挂机充值 &lt;hours&gt;. 0: not sold.</summary>
        public static int AutoHuntGoldPerHour { get; set; } = 0;
        /// <summary>P2-10 (fork 挖出的黑铁矿最小/最大纯度): purity range of ore from mining. Both 0: the item's own random purity.</summary>
        public static int MineOrePurityMin { get; set; } = 0;
        public static int MineOrePurityMax { get; set; } = 0;
        public static TimeSpan SpecialRepairDelay { get; set; } = TimeSpan.FromHours(8);
        public static int MaxLuck { get; set; } = 7;
        public static int MaxCurse { get; set; } = -10;
        public static int CurseRate { get; set; } = 20;
        public static int LuckRate { get; set; } = 10;
        /// <summary>Blessing oil by level: the % chance of +1 luck when the weapon has 0, 1, 2… luck now ("100,50,30,20,10,5,2").
        /// Empty: the old formula (luck 0 always, then 1 in luck × LuckRate). A level past the end uses the last value.</summary>
        public static string LuckChances { get; set; } = "";
        /// <summary>Blessing oil by level: the % chance of a curse (−1 luck) when the weapon has 0, 1, 2… luck now (negative
        /// luck uses the first value). Empty: the old 1 in CurseRate at every level.</summary>
        public static string CurseChances { get; set; } = "";
        /// <summary>Blessing oil never curses a weapon whose luck is below this (3: luck 0 to 2 is never cursed).
        /// -100 (the default): curses can happen at any luck, as before; MaxCurse is still the lowest a curse goes.</summary>
        public static int CurseFromLuck { get; set; } = -100;
        public static int MaxStrength { get; set; } = 5;
        public static int StrengthAddRate { get; set; } = 10;
        public static int StrengthLossRate { get; set; } = 20;
        /// <summary>Upstream capped Oil of Conservation with MaxLuck, so MaxStrength did nothing. On: MaxStrength is the cap.
        /// Off (the default, as upstream): MaxLuck.</summary>
        public static bool StrengthUsesMaxStrength { get; set; } = false;
        public static bool DropVisibleOtherPlayers { get; set; } = false;
        public static bool EnableFortune { get; set; } = true;
        public static bool AdminStartInGamemasterMode { get; set; } = true;
        public static bool AdminStartInObserverMode { get; set; } = true;
        public static bool AdminStartInSupermanMode { get; set; } = true;

        [ConfigSection("Rates")]
        public static int ExperienceRate { get; set; } = 0;
        public static int DropRate { get; set; } = 0;
        public static int GoldRate { get; set; } = 0;
        public static int SkillRate { get; set; } = 0;
        public static int CompanionRate { get; set; } = 0;

        [ConfigSection("Fishing")]
        public static bool FishEnablePerfectCatch { get; set; } = true;
        public static int FishNibbleChanceBase { get; set; } = 10;
        public static int FishPointsRequired { get; set; } = 50;
        public static int FishPointSuccessRewardMin { get; set; } = 2;
        public static int FishPointSuccessRewardMax { get; set; } = 5;
        public static int FishPointFailureRewardMin { get; set; } = 0;
        public static int FishPointFailureRewardMax { get; set; } = 5;

        [ConfigSection("Conquest")]
        /// <summary>Castle sieges (ConquestRules): the days sieges are fought, 1 = Monday ... 7 = Sunday, e.g. "6" or "6,7".
        /// Empty (default, as before): each guild's siege is the lead days after it hands in the item.</summary>
        public static string ConquestWarDays { get; set; } = "";
        /// <summary>The days the item can be handed in (same numbers); empty = any day.</summary>
        public static string ConquestRegisterDays { get; set; } = "";
        /// <summary>At least this many days between handing in and the siege (2 as before; one more once today's siege
        /// time has passed).</summary>
        public static int ConquestLeadDays { get; set; } = 2;

        [ConfigSection("Assist")]
        /// <summary>P6-1 大补帖 ① 常用: players may use the assist's display options (health numbers, buff times, always light,
        /// hiding companion chatter, boss and drop alerts, running without the first walking step). Sent to clients at once.</summary>
        public static bool AssistDisplay { get; set; } = true;
        /// <summary>② 保护: the assist may use town/random teleport scrolls when health is low. Off by default.</summary>
        public static bool AssistProtect { get; set; } = false;
        /// <summary>③ 职业辅助: the assist may cast buffs and skills for the player (magic shield, flaming sword, amulets...). Off by default.</summary>
        public static bool AssistClassSkills { get; set; } = false;
        /// <summary>④ 聊天: the assist may answer whispers and shout by itself. Off by default.</summary>
        public static bool AssistAutoReply { get; set; } = false;
        /// <summary>⑥ 物品: the assist may read new skill books and revive in town after death. Off by default.</summary>
        public static bool AssistItems { get; set; } = false;

        [ConfigSection("ClientData")]
        /// <summary>Decision 12 ③: after a save, clients in the game load the new rows at once (new items, monsters,
        /// NPCs, maps become visible to them without logging in again). Changed values still apply from the next login.
        /// Off: they load the new data at the next login.</summary>
        public static bool ClientDataHotReload { get; set; } = false;

        [ConfigSection("Patch")]
        /// <summary>Decision 17: the clean client on this server, which the web admin builds the Launcher's patch from. Empty: not used.</summary>
        public static string PatchClientFolder { get; set; } = "";
        /// <summary>Where the patch is written (PList.Bin and the .gz files): put it on the patch web site, or serve it from here.</summary>
        public static string PatchOutputFolder { get; set; } = @".\Patch\";
        /// <summary>Serve the patch folder without signing in at http://(web admin address)/patch/ for the Launcher's Host. Off: upstream.</summary>
        public static bool PatchServeHttp { get; set; } = false;
        /// <summary>Patches for other systems, whose program files differ from Windows: name=folder pairs separated by ';',
        /// e.g. mac-arm64=D:\Patch\mac-arm64;mac-x64=D:\Patch\mac-x64. Each folder holds that system's program files (the
        /// Mac's Zircon.app); the shared game files (<see cref="PatchSharedFolders"/>) come from <see cref="PatchClientFolder"/>.
        /// Each is written to (output folder)\(name)\ and served at /patch/(name)/. Empty: Windows only.</summary>
        public static string PatchPlatformFolders { get; set; } = "";
        /// <summary>Folders of <see cref="PatchClientFolder"/> that every system's patch takes (game art, maps, sounds).</summary>
        public static string PatchSharedFolders { get; set; } = "Data;Map;Sound";
        /// <summary>A port that serves only the patch (/patch/), for Launchers on other computers while the web admin stays
        /// on its own address. 0: none (the patch is then only on the web admin's address).</summary>
        public static int PatchHttpPort { get; set; } = 0;
        public static string PatchHttpBindAddress { get; set; } = "0.0.0.0";
        /// <summary>Clients whose Zircon.dll is in the patch's client folders may connect, besides <see cref="VersionPath"/>, so a
        /// new patch also lets its clients in (reloaded after each build).</summary>
        public static bool PatchAllowsClientVersion { get; set; } = true;
        /// <summary>P9-13: after a patch is built, players in the game are told to update with the Launcher (once, in the chat).</summary>
        public static bool PatchNotifyPlayers { get; set; } = true;
        /// <summary>P2-16: the patch address told to a client with the wrong version, which opens its Launcher with it. It can be
        /// this server, another web server, cloud storage or a CDN holding the patch folder (PList.Bin and the .gz files, each
        /// other system's patch in a sub-folder named as its platform, e.g. osx-arm64/). <c>{host}</c> becomes the server
        /// address the client connected to. Empty: this server's patch port (http://{host}:PatchHttpPort/patch/) when
        /// PatchServeHttp and PatchHttpPort are set; otherwise none (the Launcher keeps its own Host).</summary>
        public static string PatchDownloadUrl { get; set; } = "";

        /// <summary>The patch address for a client that connected to <paramref name="serverHost"/>; null when there is none.</summary>
        public static string PatchUrlFor(string serverHost)
        {
            string url = PatchDownloadUrl?.Trim() ?? "";
            if (url.Length == 0)
            {
                if (!PatchServeHttp || PatchHttpPort <= 0) return null;
                url = "http://{host}:" + PatchHttpPort + "/patch/";
            }
            if (!string.IsNullOrEmpty(serverHost)) url = url.Replace("{host}", serverHost.Contains(':') && !serverHost.StartsWith("[") ? "[" + serverHost + "]" : serverHost);
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return null;
            return url.EndsWith("/") ? url : url + "/";
        }

        /// <summary>The <see cref="PatchPlatformFolders"/> entries with a valid name (letters, digits, '-').</summary>
        public static System.Collections.Generic.List<(string Name, string Folder)> PatchPlatforms()
        {
            var list = new System.Collections.Generic.List<(string, string)>();
            foreach (string part in (PatchPlatformFolders ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string name = part[..eq].Trim().ToLowerInvariant(), folder = part[(eq + 1)..].Trim();
                if (folder.Length == 0 || !System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z0-9][a-z0-9-]{0,31}$")) continue;
                if (list.Exists(x => x.Item1 == name)) continue;
                list.Add((name, Path.GetFullPath(Library.PathUtil.Native(folder))));
            }
            return list;
        }

        [ConfigSection("WebAdmin")]
        public static bool EnableWebAdmin { get; set; } = true;
        /// <summary>Address the admin site listens on. Loopback by default; set 0.0.0.0 (e.g. in Docker) to expose it.</summary>
        public static string WebAdminBindAddress { get; set; } = "127.0.0.1";
        public static ushort WebAdminPort { get; set; } = 7080;
        /// <summary>How long an admin login token stays valid. Refresh issues a new one.</summary>
        public static TimeSpan WebAdminTokenLifetime { get; set; } = TimeSpan.FromHours(1);
        /// <summary>Allow logging in with [System] MasterPassword (bootstrap before any account has Admin). Refused while it is the built-in default.</summary>
        public static bool WebAdminAllowMasterPassword { get; set; } = true;
        /// <summary>Failed logins per (IP, login name) before that pair is locked out.</summary>
        public static int WebAdminMaxFailedLogins { get; set; } = 5;
        public static TimeSpan WebAdminLockoutTime { get; set; } = TimeSpan.FromMinutes(15);
        /// <summary>
        /// The game client's folder (holding Data\Map Data and Map), for drawing maps in the web admin map view as the old
        /// MapViewer did. Empty: the map view shows the walkable grid only.
        /// </summary>
        public static string WebAdminClientPath { get; set; } = "";
        /// <summary>P5-13 item 10: seconds between the samples of the trend charts (players, connections, CPU, memory...),
        /// kept in Logs\Stats-yyyy-MM.jsonl. 0: not sampled.</summary>
        public static int StatsSampleSeconds { get; set; } = 60;
        /// <summary>Months of trend samples kept (older monthly files are deleted).</summary>
        public static int StatsKeepMonths { get; set; } = 12;

        [ConfigSection("WebHook")]
        /// <summary>P2-9: master switch for event notifications (HTTP POST, JSON) to WebHookUrl. Off: nothing is ever sent.</summary>
        public static bool WebHookEnabled { get; set; } = false;
        /// <summary>Where notifications are posted (http:// or https://). May hold a secret token, so it is shown as a secret.</summary>
        public static string WebHookUrl { get; set; } = "";
        /// <summary>How often the online count is sent (and the thresholds sampled). The first one goes out one interval after start.</summary>
        public static TimeSpan WebHookInterval { get; set; } = TimeSpan.FromMinutes(5);
        /// <summary>Send once when the online count rises above this. 0: off.</summary>
        public static int WebHookHighThreshold { get; set; } = 0;
        /// <summary>Send once when the online count falls below this. 0: off.</summary>
        public static int WebHookLowThreshold { get; set; } = 0;

        [ConfigSection("ServerUpdate")]
        /// <summary>
        /// Where this server looks for its own new versions (see <see cref="ServerUpdater"/>): a folder holding
        /// server-update.json and the package, as an http(s) address (another server's /server-update/, a GitHub release's
        /// .../releases/latest/download/, any web or file host) or a folder path (a share, a synced cloud folder). Empty: off.
        /// </summary>
        public static string ServerUpdateUrl { get; set; } = "";
        /// <summary>Sent as X-Update-Key when fetching, and required from others when this server offers updates. Empty: none.</summary>
        public static string ServerUpdateKey { get; set; } = "";
        /// <summary>Offer the packages in this folder at /server-update/ (a development machine serving its published versions).</summary>
        public static bool ServerUpdateServe { get; set; } = false;
        public static string ServerUpdateServeFolder { get; set; } = @".\ServerUpdates";

        public static void LoadVersion()
        {
            var hashes = new System.Collections.Generic.List<byte[]>();
            foreach (string part in (VersionPath ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                try
                {
                    string versionPath = Library.PathUtil.Native(part);
                    if (!File.Exists(versionPath)) { SEnvir.Log($"[Version] Client file not found: {part}"); continue; }
                    using (FileStream stream = File.OpenRead(versionPath))
                    using (SHA256 sha256 = SHA256.Create())
                        hashes.Add(sha256.ComputeHash(stream));
                }
                catch (Exception ex)
                {
                    SEnvir.Log(ex.ToString());
                }
            }

            if (PatchAllowsClientVersion)
            {
                var candidates = new System.Collections.Generic.List<string>();
                if (!string.IsNullOrWhiteSpace(PatchClientFolder))
                    candidates.Add(Path.Combine(Path.GetFullPath(Library.PathUtil.Native(PatchClientFolder)), "Zircon.dll"));
                foreach (var (_, folder) in PatchPlatforms())
                {
                    candidates.Add(Path.Combine(folder, "Zircon.dll"));
                    candidates.Add(Path.Combine(folder, "Zircon.app", "Contents", "MacOS", "Zircon.dll"));
                    candidates.Add(Path.Combine(folder, "Zircon.apk")); // Android: the package as a whole
                    candidates.Add(Path.Combine(folder, "ZirconIOS.dll")); // iOS: the game's program file inside the app
                }
                foreach (string file in candidates)
                {
                    try
                    {
                        if (!File.Exists(file)) continue;
                        byte[] hash;
                        using (FileStream stream = File.OpenRead(file))
                            hash = SHA256.HashData(stream);
                        if (!hashes.Exists(h => h.AsSpan().SequenceEqual(hash))) hashes.Add(hash);
                    }
                    catch (Exception ex) { SEnvir.Log($"[Version] {file}: {ex.Message}"); }
                }
            }
            ClientHashes = hashes;
            ClientHash = hashes.Count > 0 ? hashes[0] : null;
        }
    }
}
