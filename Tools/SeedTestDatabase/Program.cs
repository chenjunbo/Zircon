using ZirconTestSupport;

// Writes the smallest System.db that SEnvir.LoadDatabase accepts, for local and automated testing.
// Usage: dotnet run --project Tools/SeedTestDatabase -- <server folder> [--admin <email> <password>]...
//   creates <server folder>/Database/System.db (and Users.db), optionally with admin accounts.
// Never point this at a deployed server: an existing System.db is refused.

if (args.Length < 1)
{
    Console.Error.WriteLine("Usage: SeedTestDatabase <server folder> [--admin <email> <password>]...");
    return 2;
}

var accounts = new List<TestAccount>();
for (int i = 1; i < args.Length; i++)
{
    if (args[i] == "--admin" && i + 2 < args.Length)
    {
        accounts.Add(new TestAccount(args[i + 1], args[i + 2], Admin: true));
        i += 2;
        continue;
    }
    Console.Error.WriteLine($"Unknown or incomplete argument: {args[i]}");
    return 2;
}

try
{
    Console.WriteLine($"Seeded test database: {TestDatabaseSeeder.Seed(args[0], accounts.ToArray())}");
    foreach (var account in accounts) Console.WriteLine($"  admin account: {account.Email}");
    return 0;
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
