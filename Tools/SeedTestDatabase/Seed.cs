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
    public sealed record TestAccount(string Email, string Password, bool Admin, bool Activated = true, DateTime? BannedUntil = null);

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
            }

            session.Save(true);
            return root + "System.db";
        }
    }
}
