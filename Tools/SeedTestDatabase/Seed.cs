using System.Linq;
using Library;
using Library.SystemModels;
using MirDB;
using System.Reflection;
using Server.DBModels;
using Server.Envir;

namespace ZirconTestSupport
{
    /// <summary>Creates the smallest System.db that SEnvir.LoadDatabase accepts. Shared by tools and tests.</summary>
    /// <summary>An account to create in Users.db. Passwords are hashed exactly like in-game registration.</summary>
    public sealed record TestAccount(string Email, string Password, bool Admin, bool Activated = true, DateTime? BannedUntil = null, TestCharacter[]? Characters = null);

    /// <summary>A character on a test account. Each gets a "Test Sword" equipped and 5 Gold items in bag slot 1;
    /// the account's storage gets one "Test Potion" stack when it has characters.</summary>
    public sealed record TestCharacter(string Name, MirClass Class = MirClass.Warrior, int Level = 1, bool Deleted = false, int DeletedDaysAgo = 0, bool Selling = false, string MarriedTo = null);

    public static class TestDatabaseSeeder
    {
        /// <returns>Path of the created System.db.</returns>
        public static string Seed(string serverFolder, params TestAccount[] accounts)
        {
            string root = Path.Combine(Path.GetFullPath(serverFolder), "Database") + Path.DirectorySeparatorChar;
            if (File.Exists(Path.Combine(root, "System.db")))
                throw new InvalidOperationException($"Refusing to overwrite existing database in {root}");

            var session = new Session(SessionMode.System | SessionMode.Users, root);
            session.Initialize(typeof(ItemInfo).Assembly, typeof(AccountInfo).Assembly);

            // Account creation (AccountInfo.OnCreated) uses SEnvir's static collections: point them at this session.
            foreach (FieldInfo field in typeof(SEnvir).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition() == typeof(DBCollection<>))
                    field.SetValue(null, session.GetCollection(field.FieldType.GetGenericArguments()[0]));
            SEnvir.Session = session;

            var items = session.GetCollection<ItemInfo>();
            var currencies = session.GetCollection<CurrencyInfo>();
            Globals.CurrencyInfoList = currencies;

            // Required by LoadDatabase: a Gold currency with a drop item.
            var goldItem = items.CreateNewObject();
            goldItem.ItemName = "Gold";
            goldItem.ItemType = ItemType.Nothing;
            goldItem.StackSize = 1;

            var gold = currencies.CreateNewObject();
            gold.Name = "Gold";
            gold.Type = CurrencyType.Gold;
            gold.DropItem = goldItem;

            // The client looks these up with First(): keep them present so a client can log in later.
            foreach (var (type, name) in new[] { (CurrencyType.GameGold, "GameGold"), (CurrencyType.HuntGold, "HuntGold") })
            {
                var currency = currencies.CreateNewObject();
                currency.Name = name;
                currency.Type = type;
            }

            var sword = items.CreateNewObject();
            sword.ItemName = "Test Sword";
            sword.ItemType = ItemType.Weapon;
            sword.StackSize = 1;
            sword.Durability = 10000;

            var potion = items.CreateNewObject();
            potion.ItemName = "Test Potion";
            potion.ItemType = ItemType.Consumable;
            potion.StackSize = 100;

            var characterList = session.GetCollection<CharacterInfo>();
            var userItems = session.GetCollection<UserItem>();

            var accountList = session.GetCollection<AccountInfo>();
            foreach (TestAccount spec in accounts)
            {
                var account = accountList.CreateNewObject();
                account.EMailAddress = spec.Email;
                account.Password = SEnvir.CreateHash(spec.Password);
                account.Activated = spec.Activated;
                account.Admin = spec.Admin;
                account.CreationDate = DateTime.UtcNow; // the game stores UTC (SEnvir.Now)
                if (spec.BannedUntil is DateTime until)
                {
                    account.Banned = true;
                    account.BanExpiry = until;
                    account.BanReason = "test";
                }

                foreach (TestCharacter c in spec.Characters ?? Array.Empty<TestCharacter>())
                {
                    var character = characterList.CreateNewObject();
                    character.Account = account;
                    character.CharacterName = c.Name;
                    character.Class = c.Class;
                    character.Gender = MirGender.Male;
                    character.Level = c.Level;
                    character.Deleted = c.Deleted;
                    if (c.Deleted) character.DeletedDate = c.DeletedDaysAgo > 0 ? DateTime.UtcNow.AddDays(-c.DeletedDaysAgo) : DateTime.MinValue; // 0: as before the date was kept
                    character.CreationDate = DateTime.UtcNow;

                    var weapon = userItems.CreateNewObject();
                    weapon.Info = sword;
                    weapon.Count = 1;
                    weapon.CurrentDurability = weapon.MaxDurability = sword.Durability;
                    weapon.Slot = Globals.EquipmentOffSet + (int)EquipmentSlot.Weapon;
                    weapon.Character = character;

                    if (c.Selling)
                    {
                        var forSale = userItems.CreateNewObject();
                        forSale.Info = potion;
                        forSale.Count = 3;
                        var listing = session.GetCollection<AuctionInfo>().CreateNewObject();
                        listing.Account = account;
                        listing.Character = character;
                        listing.Item = forSale;
                        listing.Price = 9;
                    }

                    var coins = userItems.CreateNewObject();
                    coins.Info = goldItem;
                    coins.Count = 5;
                    coins.Slot = 0;
                    coins.Character = character;
                }

                foreach (TestCharacter c in (spec.Characters ?? Array.Empty<TestCharacter>()).Where(x => x.MarriedTo != null))
                {
                    CharacterInfo one = characterList.Binding.First(x => x.CharacterName == c.Name), other = characterList.Binding.First(x => x.CharacterName == c.MarriedTo);
                    one.Partner = other;
                    var ring = userItems.CreateNewObject(); // the other one's wedding ring, on the finger
                    ring.Info = sword;
                    ring.Count = 1;
                    ring.Slot = Globals.EquipmentOffSet + (int)EquipmentSlot.RingL;
                    ring.Flags = UserItemFlags.Marriage;
                    ring.Character = other;
                }

                if (spec.Characters is { Length: > 0 })
                {
                    var stored = userItems.CreateNewObject();
                    stored.Info = potion;
                    stored.Count = 42;
                    stored.Slot = 0;
                    stored.Account = account;

                    // One of each player record kind, for the web admin's user data pages.
                    string first = spec.Characters[0].Name;
                    var mail = session.GetCollection<MailInfo>().CreateNewObject();
                    mail.Account = account;
                    mail.Sender = "System";
                    mail.Subject = $"Welcome {first}";
                    mail.Message = "Test mail body";
                    mail.Date = DateTime.UtcNow;
                    mail.HasItem = true;
                    var attached = userItems.CreateNewObject();
                    attached.Info = potion;
                    attached.Count = 7;
                    attached.Slot = 0;
                    attached.Mail = mail;

                    var drop = session.GetCollection<UserDrop>().CreateNewObject();
                    drop.Account = account;
                    drop.Item = sword;
                    drop.Progress = 0.5m;
                    drop.DropCount = 3;

                    var sale = session.GetCollection<GameStoreSale>().CreateNewObject();
                    sale.Account = account;
                    sale.Item = potion;
                    sale.Count = 10;
                    sale.Price = 250;
                    sale.Date = DateTime.UtcNow;

                    // Market sale prices of the test potion (P5-18), once.
                    if (session.GetCollection<AuctionHistoryInfo>().Binding.Count == 0)
                    {
                        var history = session.GetCollection<AuctionHistoryInfo>().CreateNewObject();
                        history.Info = potion.Index;
                        history.SaleCount = 4;
                        history.LastPrice = 300;
                        history.Average[0] = 300;
                        history.Average[1] = 200;
                    }

                    var payment = session.GetCollection<GameGoldPayment>().CreateNewObject();
                    payment.Account = account;
                    payment.CharacterName = first;
                    payment.GameGoldAmount = 1000;
                    payment.Price = 9.99m;
                    payment.Currency = "USD";
                    payment.Status = "Completed";
                    payment.TransactionID = "TEST-" + first;
                    payment.PaymentDate = "2026-01-01 00:00:00";
                    payment.RawMessage = "raw=test";

                    var stats = session.GetCollection<UserConquestStats>().CreateNewObject();
                    stats.Character = characterList.Binding.First(c => c.Account == account && c.CharacterName == first);
                    stats.CharacterName = first;
                    stats.CastleName = "Test Castle";
                    stats.GuildName = "Test Guild";
                    stats.WarStartDate = DateTime.UtcNow.AddDays(-1);
                    stats.Level = spec.Characters[0].Level;
                    stats.Class = spec.Characters[0].Class;
                    stats.PvPKillCount = 4;
                }
            }

            session.Save(true);
            return root + "System.db";
        }
    }
}
