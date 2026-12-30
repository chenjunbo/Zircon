using System.Collections.Concurrent;
using System.Reflection;
using System.Numerics;
using System.Runtime.CompilerServices;
using Library;
using Library.Network;
using Library.SystemModels;
using MirDB;
using Server.DBModels;
using Server.Envir;
using Server.Envir.Translations;
using Server.Models;
using C = Library.Network.ClientPackets;

// Exercise the real handlers against disposable MirDB objects, without sockets or a live world.
string root = Path.Combine(Path.GetTempPath(), "ZirconItemChecks-" + Guid.NewGuid().ToString("N"));
var session = new Session(SessionMode.System | SessionMode.Users, root + Path.DirectorySeparatorChar);
session.Initialize(typeof(ItemInfo).Assembly, typeof(UserItem).Assembly);
foreach (FieldInfo field in typeof(SEnvir).GetFields(BindingFlags.Public | BindingFlags.Static))
    if (field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition() == typeof(DBCollection<>))
        field.SetValue(null, session.GetCollection(field.FieldType.GetGenericArguments()[0]));
SEnvir.Session = session;
SEnvir.Random = new Random(20261101);
Globals.CurrencyInfoList = SEnvir.CurrencyInfoList;

var goldItem = Definition(ItemType.Nothing, 0);
var goldInfo = SEnvir.CurrencyInfoList.CreateNewObject();
goldInfo.Type = CurrencyType.Gold;
goldInfo.DropItem = goldItem;
foreach (CurrencyType type in new[] { CurrencyType.GameGold, CurrencyType.HuntGold })
{
    var currency = SEnvir.CurrencyInfoList.CreateNewObject();
    currency.Type = type;
}
var ring = Definition(ItemType.Ring, 1);
var ore = Definition(ItemType.Ore, 1);
ore.ItemEffect = ItemEffect.Corundum;
var stack = Definition(ItemType.Consumable, 100);
int checks = 0;

PlayerObject Player()
{
    var account = SEnvir.AccountInfoList.CreateNewObject();
    account.Password = Array.Empty<byte>();
    var character = SEnvir.CharacterInfoList.CreateNewObject();
    character.Account = account;
    character.CharacterName = "PacketCheck";
    var con = (SConnection)RuntimeHelpers.GetUninitializedObject(typeof(SConnection));
    con.Observers = new();
    con.SendList = new ConcurrentQueue<Packet>();
    con.Language = new EnglishMessages();
    con.Stage = GameStage.Game;
    con.Connected = true;
    var player = (PlayerObject)RuntimeHelpers.GetUninitializedObject(typeof(CheckPlayer));
    player.Character = character;
    player.Connection = con;
    player.Inventory = new UserItem[Globals.InventorySize];
    player.Equipment = new UserItem[Globals.EquipmentSize];
    player.Storage = new UserItem[1000];
    player.PartsStorage = new UserItem[1000];
    player.TradeItems = new();
    player.NPCVals = new();
    player.Stats = new Stats();
    con.Player = player;
    return player;
}

ItemInfo Definition(ItemType type, int size)
{
    var info = SEnvir.ItemInfoList.CreateNewObject();
    info.ItemType = type;
    info.StackSize = size;
    return info;
}

UserItem Put(PlayerObject player, int slot, ItemInfo info, long count = 1)
{
    var item = SEnvir.UserItemList.CreateNewObject();
    item.Info = info;
    item.Count = count;
    item.Character = player.Character;
    item.Slot = slot;
    player.Inventory[slot] = item;
    return item;
}

CellLinkInfo Link(int slot, long count = 1) => new() { GridType = GridType.Inventory, Slot = slot, Count = count };
void Check(bool success, string name)
{
    if (!success) throw new Exception(name);
    checks++;
}

// Full check of 2026-12-30: parts keep their storage's own numbers when swapped or split; quests take only what they lack; a
// second mail unlocks its items; a binned item is gone.
{
    var p = Player();
    
    p.Character.Account.TempAdmin = true; // no safe zone here
    var partInfo = Definition(ItemType.ItemPart, 100);
    var partInfo2 = Definition(ItemType.ItemPart, 100);
    partInfo.ItemEffect = partInfo2.ItemEffect = ItemEffect.ItemPart;
    UserItem Part(int slot, ItemInfo info, long count) { var i = Put(p, 0, info, count); p.Inventory[0] = null; i.Character = null; i.Account = p.Character.Account; i.Slot = slot + Globals.PartsStorageOffset; p.PartsStorage[slot] = i; return i; }
    UserItem a = Part(3, partInfo, 10), b = Part(5, partInfo2, 1);
    p.ItemSplit(new C.ItemSplit { Grid = GridType.PartsStorage, Slot = 3, Count = 4 });
    var half = p.PartsStorage[0];
    Check(a.Count == 6 && half?.Count == 4 && half.Slot == Globals.PartsStorageOffset, "a split part stays in the parts storage");
    p.ItemMove(new C.ItemMove { FromGrid = GridType.PartsStorage, FromSlot = 3, ToGrid = GridType.PartsStorage, ToSlot = 5 });
    Check(p.PartsStorage[3] == b && p.PartsStorage[5] == a && a.Slot == 5 + Globals.PartsStorageOffset && b.Slot == 3 + Globals.PartsStorageOffset, "swapped parts stay in the parts storage");

    a.Slot = 150; b.Slot = 0; // as the old program saved them; 0 is where the normal storage's first item is
    var normal = Put(p, 0, stack, 3); p.Inventory[0] = null; normal.Character = null; normal.Account = p.Character.Account; normal.Slot = 0;
    var again = new PlayerObject(p.Character, p.Connection);
    Check(again.Storage[0] == normal && again.Storage[150] == null && again.PartsStorage.Contains(a) && again.PartsStorage.Contains(b)
        && a.Slot >= Globals.PartsStorageOffset && b.Slot >= Globals.PartsStorageOffset, "parts saved into the normal storage come back to the parts storage");
    normal.Account = null; normal.Delete();

    var quest = SEnvir.QuestInfoList.CreateNewObject();
    var task = quest.Tasks.AddNew(); task.Task = QuestTaskType.GainItem; task.ItemParameter = stack; task.Amount = 5;
    var started = SEnvir.UserQuestList.CreateNewObject(); started.QuestInfo = quest; started.Character = p.Character;
    UserItem New(long count) { var i = SEnvir.CreateFreshItem(new ItemCheck(stack, count, UserItemFlags.None, TimeSpan.Zero)); return i; }
    long Bag() => p.Inventory.Where(x => x?.Info == stack).Sum(x => x.Count);
    p.GainItem(New(2));
    Check(Bag() == 0 && started.Tasks[0].Amount == 2, "a quest takes the items it needs");
    p.GainItem(New(10));
    Check(Bag() == 7 && started.Tasks[0].Completed, "a quest takes only what it lacks, the rest goes into the bag");
    p.GainItem(New(4));
    Check(Bag() == 11, "items for a finished task go into the bag instead of vanishing");

    p.Connection.SendList.Clear();
    p.MailTime = SEnvir.Now.AddSeconds(5);
    p.MailSend(new C.MailSend { Links = new List<CellLinkInfo> { Link(0) }, Recipient = "x", Subject = "x", Message = "x" });
    Check(p.Connection.SendList.Any(x => x is Library.Network.ServerPackets.ItemsChanged) && p.Connection.SendList.Any(x => x is Library.Network.ServerPackets.Chat), "a mail too soon after another unlocks its items and says so");

    int slot = Array.FindIndex(p.Inventory, x => x?.Info == stack);
    p.ItemDelete(new C.ItemDelete { Grid = GridType.Inventory, Slot = slot });
    Check(p.Inventory[slot] == null, "a binned item is gone");
}

// P12-15: the client locks an item or stands still until it is answered: every refusal answers.
{
    var p = Player();
    p.VisibleObjects = new();
    bool Unlocks(int slot) => p.Connection.SendList.Any(x => x is Library.Network.ServerPackets.ItemChanged { Success: false } c && c.Link.GridType == GridType.Inventory && c.Link.Slot == slot);
    Put(p, 3, ring);
    p.BundleOpen(new C.BundleOpen { Slot = 3 });
    bool notBundle = Unlocks(3);
    p.Connection.SendList.Clear();
    p.LootBoxOpen(new C.LootBoxOpen { Slot = 4 });
    bool empty = Unlocks(4);
    p.Connection.SendList.Clear();
    var bundleItem = Definition(ItemType.Bundle, 1); bundleItem.Shape = 987654; Put(p, 5, bundleItem);
    var box = Definition(ItemType.LootBox, 1); box.Shape = 987654; Put(p, 6, box);
    p.BundleOpen(new C.BundleOpen { Slot = 5 }); p.LootBoxOpen(new C.LootBoxOpen { Slot = 6 });
    Check(notBundle && empty && Unlocks(5) && Unlocks(6), "a bundle or loot box that cannot be opened is unlocked again");
    p.Connection.SendList.Clear();
    p.RangeAttack(MirDirection.Up, 12345);
    bool noWeapon = p.Connection.SendList.Any(x => x is Library.Network.ServerPackets.UserLocation);
    p.Connection.SendList.Clear();
    var star = Definition(ItemType.Weapon, 1); star.Shape = Globals.ShurikenLibraryWeaponShape;
    p.Equipment[(int)EquipmentSlot.Weapon] = Put(p, 7, star); p.Inventory[7] = null;
    p.RangeAttack(MirDirection.Up, 12345);
    Check(noWeapon && p.Connection.SendList.Any(x => x is Library.Network.ServerPackets.UserLocation), "a throw at a target that is gone is answered with the place");
    p.Connection.SendList.Clear();
    p.TradePartner = Player();
    p.ItemSort(new C.ItemSort { Grid = GridType.Inventory });
    Check(p.Inventory[3] != null && !p.Connection.SendList.Any(x => x is Library.Network.ServerPackets.ItemSort), "the bag is not sorted during a trade, which names its slots");
}

// Costume restrictions apply to direct requests and re-casts, independent of shape.
var fisher = Player();
var costume = Put(fisher, 0, Definition(ItemType.Costume, 1));
fisher.Fishing = true;
Check(!fisher.CanWearItem(costume, EquipmentSlot.Costume), "Cannot equip a costume during fishing");
fisher.Inventory[0] = null;
fisher.Equipment[(int)EquipmentSlot.Costume] = costume;
foreach (int shape in new[] { 0, 7, 13, 17, 18 })
{
    costume.Info.Shape = shape;
    fisher.Connection.SendList.Clear();
    fisher.FishingCast(FishingState.Cast, MirDirection.Up, default);
    Check(!fisher.Fishing && fisher.Connection.SendList.Any(p =>
        p is Library.Network.ServerPackets.ObjectFishing { State: FishingState.Cancel }),
        $"Fishing cancelled for costume shape {shape}");
}

// An oversized stack is normalized only when the whole split fits.
var sortPlayer = Player();
var bundle = Definition(ItemType.Bundle, 1);
var originalBundle = Put(sortPlayer, 0, bundle, 10);
for (int i = 1; i < sortPlayer.Inventory.Length - 8; i++) Put(sortPlayer, i, ring);
sortPlayer.ItemSort(new C.ItemSort { Grid = GridType.Inventory });
Check(originalBundle.Count == 10 && sortPlayer.Inventory.Count(x => x?.Info == bundle) == 1
    && sortPlayer.Inventory.Count(x => x?.Info == ring) == sortPlayer.Inventory.Length - 9,
    "Sort preserves all items when the split would exceed capacity");
int ringSlot = Array.FindIndex(sortPlayer.Inventory, x => x?.Info == ring);
sortPlayer.Inventory[ringSlot].Delete();
sortPlayer.Inventory[ringSlot] = null;
sortPlayer.ItemSort(new C.ItemSort { Grid = GridType.Inventory });
var sortedBundles = sortPlayer.Inventory.Where(x => x?.Info == bundle).ToArray();
Check(sortedBundles.Length == 10 && sortedBundles.All(x => x.Count == 1) && sortedBundles.Contains(originalBundle),
    "Sort normalizes oversized stack when it fits exactly");

var player = Player();
Check(!player.ParseLinks(new List<CellLinkInfo> { Link(0, long.MaxValue), Link(0, 1) }, 0, 5), "Duplicate quantity overflow rejected");
var validLinks = new List<CellLinkInfo> { Link(0, 2), Link(0, 3) };
Check(player.ParseLinks(validLinks, 0, 5) && validLinks.Count == 1 && validLinks[0].Count == 5, "Valid duplicate quantities combined");
Check(!player.ParseLinks(new List<CellLinkInfo> { null }, 0, 5), "Null link rejected");

for (int i = 0; i < player.Inventory.Length; i++) Put(player, i, ring);
player.Inventory[0] = null;
Put(player, 0, stack, 99);
Check(!player.CanGainItems(false, new ItemCheck(stack, 1, 0, TimeSpan.Zero), new ItemCheck(ring, 1, 0, TimeSpan.Zero)), "Later reward checked after first reward stacks");
Check(!player.CanGainItems(false, new ItemCheck(stack, 1, 0, TimeSpan.Zero), new ItemCheck(stack, 1, 0, TimeSpan.Zero)), "Stack space cannot be reused");
Check(player.CanGainItems(false, new ItemCheck(stack, 1, 0, TimeSpan.Zero)), "Available stack capacity accepted");
player.Gold.Amount = long.MaxValue - 1;
Check(!player.CanGainItems(false, new ItemCheck(goldItem, 2, 0, TimeSpan.Zero)), "Currency balance overflow rejected");
Check(!player.CanGainItems(false, new ItemCheck(goldItem, 1, 0, TimeSpan.Zero), new ItemCheck(goldItem, 1, 0, TimeSpan.Zero)), "Combined currency overflow rejected");

// Non-inventory rewards must ignore stack size without bypassing quantity or currency overflow checks.
var experience = Definition(ItemType.Nothing, 0);
experience.ItemEffect = ItemEffect.Experience;
Check(player.CanGainItems(false, new ItemCheck(experience, 100, 0, TimeSpan.Zero)), "Zero-stack experience accepted with full inventory");
player.Gold.Amount = 0;
Check(player.CanGainItems(false, new ItemCheck(goldItem, 100, 0, TimeSpan.Zero)), "Zero-stack currency accepted with full inventory");
Check(!player.CanGainItems(false, new ItemCheck(goldItem, 0, 0, TimeSpan.Zero)), "Zero currency quantity rejected");
Check(!player.CanGainItems(false, new ItemCheck(experience, -1, 0, TimeSpan.Zero)), "Negative experience rejected");
Check(!player.CanGainItems(false, new ItemCheck(Definition(ItemType.Ring, 0), 1, 0, TimeSpan.Zero)), "Zero-stack inventory item rejected");

// Complete a real quest through packet dispatch, including reward delivery and replay protection.
var questPlayer = Player();
for (int i = 0; i < questPlayer.Inventory.Length; i++) Put(questPlayer, i, ring);
var questNPC = session.GetCollection<NPCInfo>().CreateNewObject();
questPlayer.NPC = new NPCObject { NPCInfo = questNPC };
var questInfo = session.GetCollection<QuestInfo>().CreateNewObject();
questInfo.FinishNPC = questNPC;
var questReward = session.GetCollection<QuestReward>().CreateNewObject();
questReward.Quest = questInfo;
questReward.Item = goldItem;
questReward.Amount = 100;
questReward.Class = RequiredClass.Warrior;
var userQuest = SEnvir.UserQuestList.CreateNewObject();
userQuest.Character = questPlayer.Character;
userQuest.QuestInfo = questInfo;
questPlayer.Connection.Process(new C.QuestComplete { Index = questInfo.Index });
Check(userQuest.Completed && questPlayer.Gold.Amount == 100, "Quest currency reward completes with zero stack size and full inventory");
questPlayer.Connection.Process(new C.QuestComplete { Index = questInfo.Index });
Check(questPlayer.Gold.Amount == 100, "Completed quest reward cannot be replayed");

player = Player();
var template = Definition(ItemType.Nothing, 1);
template.ItemEffect = ItemEffect.WeaponTemplate;
var material = Put(player, 0, template);
player.Connection.Process(new C.NPCWeaponCraft { Template = Link(0), Class = RequiredClass.Warrior });
Check(player.Inventory[0] == material && player.Gold.Amount == 0, "Craft requires NPC authorization");
player.NPC = new NPCObject();
player.NPCPage = session.GetCollection<NPCPage>().CreateNewObject();
player.NPCPage.DialogType = NPCDialogType.WeaponCraft;
player.Connection.Process(new C.NPCWeaponCraft { Template = Link(0), Class = RequiredClass.Warrior });
Check(player.Inventory[0] == material && player.Gold.Amount == 0, "Craft cannot spend missing gold");

player = Player();
player.NPC = new NPCObject();
player.NPCPage = session.GetCollection<NPCPage>().CreateNewObject();
player.NPCPage.DialogType = NPCDialogType.AccessoryRefine;
player.Gold.Amount = 50000;
var target = Put(player, 0, ring);
Put(player, 1, ore);
Put(player, 2, ring);
Put(player, 3, ring);
void RejectRefine(C.NPCAccessoryRefine packet, string name)
{
    player.Connection.Process(packet);
    Check(player.Gold.Amount == 50000 && player.Inventory[0] == target && player.Inventory[1]?.Info == ore &&
        player.Inventory[2]?.Count == 1 && player.Inventory[3]?.Count == 1 && target.AddedStats.Count == 0, name);
}
RejectRefine(new() { Target = Link(0), OreTarget = Link(1), Links = new(), RefineType = RefineType.DC }, "Refine needs two materials");
RejectRefine(new() { Target = Link(0), OreTarget = null, Links = new() { Link(2), Link(3) }, RefineType = RefineType.DC }, "Null ore rejected");
RejectRefine(new() { Target = Link(0), OreTarget = Link(1), Links = new() { Link(0), Link(3) }, RefineType = RefineType.DC }, "Self consumption rejected");
RejectRefine(new() { Target = Link(0), OreTarget = Link(2), Links = new() { Link(1), Link(3) }, RefineType = RefineType.DC }, "Incorrect ore rejected");
RejectRefine(new() { Target = Link(0), OreTarget = Link(1), Links = new() { Link(2, long.MaxValue), Link(3) }, RefineType = RefineType.DC }, "Oversized materials rejected");
player.Inventory[2].Flags = UserItemFlags.Locked;
RejectRefine(new() { Target = Link(0), OreTarget = Link(1), Links = new() { Link(2), Link(3) }, RefineType = RefineType.DC }, "Invalid material cannot be skipped");

// Purity 100 uses Random.Next(0), which returns zero and is a valid guaranteed refinement.
player.Inventory[2].Flags = UserItemFlags.None;
player.Inventory[1].CurrentDurability = 101000;
RejectRefine(new() { Target = Link(0), OreTarget = Link(1), Links = new() { Link(2), Link(3) }, RefineType = RefineType.DC }, "Purity above 100 rejected before consuming materials");
player.Inventory[1].CurrentDurability = 100000;
player.Connection.Process(new C.NPCAccessoryRefine { Target = Link(0), OreTarget = Link(1), Links = new() { Link(2), Link(3) }, RefineType = RefineType.DC });
Check(player.Inventory[0] == target && target.Stats[Stat.MaxDC] == 2 && player.Gold.Amount == 0 &&
    player.Inventory[1] == null && player.Inventory[2] == null && player.Inventory[3] == null,
    "Purity 100 refinement consumes materials and grants two stat points");

var other = Player();
player.TradePartner = other;
other.TradePartner = player;
other.TradeConfirmed = true;
player.Connection.Process(new C.TradeAddItem { Cell = Link(3) });
player.Connection.Process(new C.TradeAddGold { Gold = 100 });
Check(player.TradeItems.Count == 0 && player.TradeGold == 0, "Confirmed offers cannot be amended");

player = Player();
player.InSafeZone = true;
var moved = Put(player, 0, ring);
player.Connection.Process(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = 0, ToGrid = GridType.Storage, ToSlot = 0 });
Check(player.Inventory[0] == null && player.Storage[0] == moved && moved.Character == null && moved.Account == player.Character.Account &&
    !player.Character.Items.Contains(moved) && player.Character.Account.Items.Contains(moved), "Storage move clears old persistent owner");
var swapped = Put(player, 1, stack, 2);
player.Connection.Process(new C.ItemMove { FromGrid = GridType.Storage, FromSlot = 0, ToGrid = GridType.Inventory, ToSlot = 1 });
Check(player.Inventory[1] == moved && player.Storage[0] == swapped && moved.Account == null && moved.Character == player.Character &&
    swapped.Character == null && swapped.Account == player.Character.Account, "Swap clears both old persistent owners");
int movedIndex = moved.Index;
int swappedIndex = swapped.Index;
int characterIndex = player.Character.Index;
int accountIndex = player.Character.Account.Index;

var buyer = Player();
var listing = SEnvir.AuctionInfoList.CreateNewObject();
listing.Account = player.Character.Account;
listing.Price = int.MaxValue;
var listedItem = SEnvir.UserItemList.CreateNewObject();
listedItem.Info = ring;
listedItem.Count = long.MaxValue;
listing.Item = listedItem;
buyer.Connection.MPSearchResults = new() { listing };
buyer.Connection.Process(new C.MarketPlaceBuy { Index = listing.Index, Count = long.MaxValue });
Check(listing.Item == listedItem && listedItem.Count == long.MaxValue && buyer.Gold.Amount == 0, "Marketplace total overflow rejected before payment or transfer");

var store = SEnvir.StoreInfoList.CreateNewObject();
store.Item = stack;
store.Available = true;
store.Price = 1500000000;
buyer.GameGold.Amount = 4000000000;
buyer.Connection.Process(new C.MarketPlaceStoreBuy { Index = store.Index, Count = 2 });
Check(buyer.GameGold.Amount == 1000000000 && buyer.Inventory.Where(x => x?.Info == stack).Sum(x => x.Count) == 2,
    "Cash shop charges full 64 bit price without truncation");

player.NPC = new NPCObject();
player.NPCPage = session.GetCollection<NPCPage>().CreateNewObject();
player.NPCPage.DialogType = NPCDialogType.RollDie;
player.NPCPage.SuccessPage = session.GetCollection<NPCPage>().CreateNewObject();
var rollPage = player.NPCPage;
var rewardPage = rollPage.SuccessPage;
rewardPage.Say = "Reward";
rewardPage.SuccessPage = rewardPage;
var rewardAction = session.GetCollection<NPCAction>().CreateNewObject();
rewardAction.Page = rewardPage;
rewardAction.ActionType = NPCActionType.GiveGold;
rewardAction.IntParameter1 = 10;
player.Connection.Process(new C.NPCRollResult());
Check(player.NPCPage == rollPage && player.Gold.Amount == 0, "NPC reward continuation requires a roll");
player.Connection.Process(new C.NPCRoll { Type = 0 });
int roll = (int)player.NPCVals["ROLLRESULT"];
for (int i = 0; i < 100; i++) player.Connection.Process(new C.NPCRoll { Type = 0 });
Check((int)player.NPCVals["ROLLRESULT"] == roll, "Pending NPC roll cannot be rerolled");
player.Connection.Process(new C.NPCRollResult());
Check(player.NPCPage == rewardPage && player.Gold.Amount == 10, "Pending NPC roll pays its reward once");
player.Connection.Process(new C.NPCRollResult());
Check(player.Gold.Amount == 10, "NPC reward continuation cannot be replayed");

var random = new Random(20261101);
long[] extremes = { long.MinValue, -1, 0, 1, 2, long.MaxValue - 1, long.MaxValue };
for (int iteration = 0; iteration < 5000; iteration++)
{
    var links = Enumerable.Range(0, random.Next(6)).Select(_ => Link(random.Next(4), extremes[random.Next(extremes.Length)])).ToList();
    var expected = links.GroupBy(x => x.Slot).ToDictionary(x => x.Key, x => x.Aggregate(BigInteger.Zero, (sum, link) => sum + link.Count));
    bool valid = links.All(x => x.Count > 0) && expected.Values.All(x => x <= long.MaxValue);
    Check(player.ParseLinks(links, 0, 5) == valid, "Random quantity validation agrees with unlimited precision arithmetic");
    if (valid) Check(links.All(x => x.Count == expected[x.Slot]) && links.Count == expected.Count, "Random quantities conserved");
    player.Connection.Process(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = random.Next(2) == 0 ? int.MinValue : int.MaxValue, ToGrid = (GridType)random.Next(256), ToSlot = random.Next() });
    player.Connection.Process(new C.ItemSplit { Grid = GridType.Inventory, Slot = 1, Count = extremes[random.Next(3)] });
    player.Connection.SendList.Clear();
}
Check(player.Inventory[1] == moved && moved.Count == 1 && swapped.Count == 2, "Random rejected packets conserve items");

session.Save(true);
var reload = new Session(SessionMode.System | SessionMode.Users, root + Path.DirectorySeparatorChar);
reload.Initialize(typeof(ItemInfo).Assembly, typeof(UserItem).Assembly);
var reloadedMove = reload.GetCollection<UserItem>().Binding.Single(x => x.Index == movedIndex);
var reloadedSwap = reload.GetCollection<UserItem>().Binding.Single(x => x.Index == swappedIndex);
Check(reloadedMove.Character?.Index == characterIndex && reloadedMove.Account == null && reloadedSwap.Character == null &&
    reloadedSwap.Account?.Index == accountIndex, "Exclusive ownership survives save and reload");

// Packet numbers: a total order, so a client and a server built from slightly different code (one packet more) still
// agree on every packet both have. Upstream's order treated C.X and S.X as equal and the unstable sort swapped them
// (a Mac client one build older than its server sent Login under the number the server reads as S.Login).
{
    var all = Packet.PacketTypes.ToList();
    bool total = true;
    for (int i = 0; i < all.Count && total; i++)
        for (int j = 0; j < all.Count; j++)
            if (i != j && Packet.ComparePackets(all[i], all[j]) == 0) { total = false; break; }
    Check(total && all.Count > 300, $"packet order: no two of the {all.Count} packets compare equal (C.Login and S.Login included)");
    var rng = new Random(7); bool sameEveryTime = true;
    for (int n = 0; n < 50 && sameEveryTime; n++)
    {
        var shuffled = all.OrderBy(_ => rng.Next()).ToList(); shuffled.Sort(Packet.ComparePackets);
        sameEveryTime = shuffled.SequenceEqual(all);
    }
    Check(sameEveryTime, "packet order: the same numbers whatever order the types are found in");
    bool keepsOthers = true;
    foreach (Type gone in all)
    {
        var rest = all.Where(t => t != gone).OrderBy(_ => rng.Next()).ToList(); rest.Sort(Packet.ComparePackets);
        if (!rest.SequenceEqual(all.Where(t => t != gone))) { keepsOthers = false; break; }
    }
    Check(keepsOthers, "packet order: one packet more or less never reorders the others");
    int cLogin = all.IndexOf(typeof(C.Login)), sLogin = all.IndexOf(typeof(Library.Network.ServerPackets.Login));
    Check(cLogin >= 0 && sLogin == cLogin + 1, $"packet order: C.Login ({cLogin}) comes right before S.Login ({sLogin})");
    // P6-1: the newest packet comes last, so every older one keeps its number; a number this program does not know
    // (from a newer program) is skipped and the packets after it are still read.
    Check(all.Last() == typeof(Library.Network.ServerPackets.ZZZZZZZZHumanCheck) && !all.Contains(typeof(UnknownPacket)),
        $"packet order: the newest packet (the human check) is the last one ({all.Last().Name}) and the skip marker has no number");
    byte[] unknown = { 6, 0, 0, 0, (byte)(all.Count & 0xFF), (byte)(all.Count >> 8) };
    byte[] known = new Library.Network.ServerPackets.ZZZZAssistRules { Display = true, Protect = true }.GetPacketBytes();
    Packet first = Packet.ReceivePacket(unknown.Concat(known).ToArray(), out byte[] afterUnknown);
    Packet second = Packet.ReceivePacket(afterUnknown, out byte[] left);
    Check(first is UnknownPacket && second is Library.Network.ServerPackets.ZZZZAssistRules r && r.Display && r.Protect && left.Length == 0,
        "packet reading: an unknown packet number is skipped (not a disconnect) and the next packet is read whole");
}

// A weapon has one attack element; the mark left by refining follows the one that is put on.
{
    var weaponInfo = Definition(ItemType.Weapon, 1);
    var weapon = SEnvir.UserItemList.CreateNewObject(); weapon.Info = weaponInfo; weapon.Count = 1;
    weapon.AddStat(Stat.FireAttack, 5, StatSource.Refine); weapon.AddStat(Stat.WeaponElement, (int)Element.Fire, StatSource.Refine); weapon.StatsChanged();
    Stat refused = weapon.OtherWeaponElement(Stat.IceAttack), same = weapon.OtherWeaponElement(Stat.FireAttack), dc = weapon.OtherWeaponElement(Stat.MaxDC);
    weapon.AddedStats.First(s => s.Stat == Stat.FireAttack).Delete();
    Stat free = weapon.OtherWeaponElement(Stat.IceAttack);
    weapon.AddStat(Stat.IceAttack, 4, StatSource.Added); weapon.MarkWeaponElement(Stat.IceAttack); weapon.StatsChanged();
    Check(refused == Stat.FireAttack && same == Stat.None && dc == Stat.None && free == Stat.None && weapon.Stats.GetWeaponElement() == Stat.IceAttack && weapon.Stats.GetWeaponElementValue() == 4,
        "a weapon takes one attack element; with the refined one removed another counts as itself");
}

// Spells removed from the list leave its order too.
{
    var list = new MagicList();
    MagicObject Fake(MagicType type) { var m = SEnvir.UserMagicList.CreateNewObject(); m.Info = SEnvir.MagicInfoList.CreateNewObject(); m.Info.Magic = type; return new Server.Models.Magics.Slaying(null, m); }
    list.Add(MagicType.Slaying, Fake(MagicType.Slaying)); list.Add(MagicType.Thrusting, Fake(MagicType.Thrusting));
    int before = list.OrderedKeys.Count(); list.Remove(MagicType.Slaying); int after = list.OrderedKeys.Count(); list.Clear();
    Check(before == 2 && after == 1 && !list.OrderedKeys.Any(), "a spell removed from the player's list is gone from its order");
}

// The same spell twice (made by a book or ring while the first could not be cast): one is left at the log-in, the best.
{
    var twice = Player();
    UserMagic Learn(MagicInfo info, int level, bool ring, SpellKey key)
    {
        var m = SEnvir.UserMagicList.CreateNewObject();
        m.Character = twice.Character; m.Info = info; m.Level = level; m.ItemRequired = ring; m.Set1Key = key;
        return m;
    }
    MagicInfo a = SEnvir.MagicInfoList.CreateNewObject(), b = SEnvir.MagicInfoList.CreateNewObject();
    a.Name = "Twice"; b.Name = "Once";
    UserMagic best = Learn(a, 3, true, SpellKey.None), once = Learn(b, 1, false, SpellKey.Spell02);
    Learn(a, 0, false, SpellKey.Spell01);
    typeof(PlayerObject).GetMethod("MergeMagics", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(twice, null);
    Check(twice.Character.Magics.Count == 2 && twice.LearntMagic(a) == best && best.Level == 3 && !best.ItemRequired && best.Set1Key == SpellKey.Spell01
          && twice.LearntMagic(b) == once && once.Level == 1, "a spell kept twice becomes one: the best level, learnt, its key kept; others untouched");
    Check(twice.GetCurrency((CurrencyInfo)null!) == null, "a loot box without a currency: none found, no error");
}

// Second round of 2026-12-30: loot boxes, releasing companions, materials used by crafting.
{
    var p = Player();
    var box = SEnvir.LootBoxInfoList.CreateNewObject();
    box.Contents.AddNew();
    var boxInfo = Definition(ItemType.LootBox, 1); boxInfo.Shape = box.Index;
    var bought = SEnvir.CreateFreshItem(new ItemCheck(boxInfo, 1, UserItemFlags.None, TimeSpan.Zero));
    var dropped = SEnvir.CreateDropItem(new ItemCheck(boxInfo, 1, UserItemFlags.None, TimeSpan.Zero));
    var copied = SEnvir.CreateFreshItem(new ItemCheck(bought, 1, UserItemFlags.None, TimeSpan.Zero));
    Check(new[] { bought, dropped, copied }.All(x => x.Stats[Stat.Counter2] == 2 && x.Stats[Stat.Counter1] == Globals.LootBoxRerollCount) && copied.Stats[Stat.Random1] == bought.Stats[Stat.Random1],
        "a loot box bought, dropped or copied is set up once and can be opened");

    p.NPC = (NPCObject)RuntimeHelpers.GetUninitializedObject(typeof(NPCObject));
    p.NPCPage = session.GetCollection<NPCPage>().CreateNewObject();
    p.NPCPage.DialogType = NPCDialogType.CompanionManage;
    UserCompanion Pet(string name) { var c = SEnvir.UserCompanionList.CreateNewObject(); c.Account = p.Character.Account; c.Name = name; return c; }
    UserCompanion active = Pet("A"), stored = Pet("B");
    active.Character = p.Character;
    var carried = SEnvir.UserItemList.CreateNewObject(); carried.Info = stack; carried.Count = 1; carried.Companion = stored;
    p.CompanionRelease(stored.Index);
    Check(p.Character.Account.Companions.Contains(stored) && stored.Items.Count == 1, "a companion that carries items is not released");
    carried.Companion = null; carried.Delete();
    p.CompanionRelease(stored.Index);
    Check(!p.Character.Account.Companions.Contains(stored) && p.Character.Companion == active, "releasing a stored companion leaves the one that is out");

    var ringInfo = Definition(ItemType.Ring, 1);
    UserItem refined = Put(p, 0, ring), better = Put(p, 1, ring), plain = Put(p, 2, ring);
    refined.Level = 3; refined.Flags = UserItemFlags.Locked; better.Level = 2; plain.Level = 1; plain.Flags = UserItemFlags.Locked;
    var hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    var totals = (Dictionary<ItemInfo, long>)typeof(PlayerObject).GetMethod("GetCraftingMaterialTotals", hidden)!.Invoke(p, null)!;
    var take = typeof(PlayerObject).GetMethod("TakeCraftingItem", hidden, new[] { typeof(ItemInfo), typeof(long) })!;
    take.Invoke(p, new object[] { ring, 1L });
    bool plainFirst = p.Inventory[0] == refined && p.Inventory[1] == better && p.Inventory[2] == null;
    take.Invoke(p, new object[] { ring, 2L });
    Check(totals[ring] == 2 && plainFirst && p.Inventory[0] == refined && p.Inventory[1] == null, "crafting uses plain items first and never an improved one that is locked");

    // Bound materials make a bound product (user 2026-12-30); the ones not bound are used up first.
    var oreInfo = Definition(ItemType.Ore, 10); var made = Definition(ItemType.Ore, 10);
    var recipe = session.GetCollection<CraftingRecipeInfo>().CreateNewObject();
    recipe.Item = made; recipe.Amount = 1; recipe.SuccessRate = 100;
    var ingredient = recipe.Design1Ingredients.AddNew(); ingredient.Item = oreInfo; ingredient.Amount = 2;
    Array.Clear(p.Inventory); Array.Clear(p.Storage);
    typeof(MapObject).GetProperty("Node")?.SetValue(p, new LinkedListNode<MapObject>(p));
    if (p.Node == null) typeof(MapObject).GetField("Node")!.SetValue(p, new LinkedListNode<MapObject>(p));
    UserItem boundOre = Put(p, 0, oreInfo), freeOre = Put(p, 1, oreInfo);
    boundOre.Count = 5; boundOre.Flags = UserItemFlags.Bound; freeOre.Count = 3;
    void Make() { p.StartCrafting(new C.CraftingStart { RecipeIndex = recipe.Index, Design = 1 }); p.CraftingCompleteTime = DateTime.MinValue; p.ProcessCrafting(); }
    UserItem Product(UserItemFlags flags) => p.Inventory.FirstOrDefault(x => x?.Info == made && (x.Flags & UserItemFlags.Bound) == flags);
    Make();
    Check(Product(UserItemFlags.None)?.Count == 1 && Product(UserItemFlags.Bound) == null && boundOre.Count == 5 && freeOre.Count == 1, "materials not bound are used first and make a free product");
    Make(); Make();
    Check(Product(UserItemFlags.None)?.Count == 1 && Product(UserItemFlags.Bound)?.Count == 2 && boundOre.Count == 2, "a bound material makes the product bound, in a stack of its own");
}

Console.WriteLine($"Passed {checks} item packet regression checks. Disposable database: {root}");

// Stats and world broadcasts are outside these transaction checks; all item and MirDB code is production code.
sealed class CheckPlayer : PlayerObject
{
    private CheckPlayer() : base(null, null) { }
    public override void RefreshStats() { }
}
