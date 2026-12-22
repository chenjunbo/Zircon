using Library;
using Library.SystemModels;
using MirDB;
using Server.DBModels;

// Writes the smallest System.db that SEnvir.LoadDatabase accepts, for local and automated testing.
// Usage: dotnet run --project Tools/SeedTestDatabase -- <server folder>   (creates <server folder>/Database/System.db)
// Never point this at a deployed server: an existing System.db is refused.

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: SeedTestDatabase <server folder>");
    return 2;
}

string root = Path.Combine(Path.GetFullPath(args[0]), "Database") + Path.DirectorySeparatorChar;
if (File.Exists(Path.Combine(root, "System.db")))
{
    Console.Error.WriteLine($"Refusing to overwrite existing database in {root}");
    return 1;
}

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
Console.WriteLine($"Seeded test database: {root}System.db ({items.Binding.Count} item, {currencies.Binding.Count} currencies)");
return 0;
