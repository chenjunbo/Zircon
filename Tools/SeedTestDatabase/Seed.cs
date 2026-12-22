using Library;
using Library.SystemModels;
using MirDB;
using Server.DBModels;

namespace ZirconTestSupport
{
    /// <summary>Creates the smallest System.db that SEnvir.LoadDatabase accepts. Shared by tools and tests.</summary>
    public static class TestDatabaseSeeder
    {
        /// <returns>Path of the created System.db.</returns>
        public static string Seed(string serverFolder)
        {
            string root = Path.Combine(Path.GetFullPath(serverFolder), "Database") + Path.DirectorySeparatorChar;
            if (File.Exists(Path.Combine(root, "System.db")))
                throw new InvalidOperationException($"Refusing to overwrite existing database in {root}");

            var session = new Session(SessionMode.System | SessionMode.Users, root);
            session.Initialize(typeof(ItemInfo).Assembly, typeof(AccountInfo).Assembly);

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

            session.Save(true);
            return root + "System.db";
        }
    }
}
