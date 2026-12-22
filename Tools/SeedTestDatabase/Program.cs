using ZirconTestSupport;

// Writes the smallest System.db that SEnvir.LoadDatabase accepts, for local and automated testing.
// Usage: dotnet run --project Tools/SeedTestDatabase -- <server folder>
//          [--admin <email> <password>]... [--player <email> <password>]...
//          [--character <email> <name> <Warrior|Wizard|Taoist|Assassin> <level> [deleted]]...
//   creates <server folder>/Database/System.db (and Users.db) with the given accounts and characters
//   (each character gets a test sword equipped and gold in its bag; see TestCharacter).
// Never point this at a deployed server: an existing System.db is refused.

if (args.Length < 1)
{
    Console.Error.WriteLine("Usage: SeedTestDatabase <server folder> [--admin|--player <email> <password>]... [--character <email> <name> <class> <level> [deleted]]...");
    return 2;
}

var accounts = new List<TestAccount>();
for (int i = 1; i < args.Length; i++)
{
    if ((args[i] == "--admin" || args[i] == "--player") && i + 2 < args.Length)
    {
        accounts.Add(new TestAccount(args[i + 1], args[i + 2], Admin: args[i] == "--admin"));
        i += 2;
        continue;
    }
    if (args[i] == "--character" && i + 4 < args.Length
        && Enum.TryParse(args[i + 3], true, out Library.MirClass cls) && int.TryParse(args[i + 4], out int level))
    {
        int owner = accounts.FindIndex(a => string.Equals(a.Email, args[i + 1], StringComparison.OrdinalIgnoreCase));
        if (owner < 0) { Console.Error.WriteLine($"--character: declare account {args[i + 1]} first"); return 2; }
        bool deleted = i + 5 < args.Length && args[i + 5] == "deleted";
        var c = new TestCharacter(args[i + 2], cls, level, deleted);
        accounts[owner] = accounts[owner] with { Characters = [.. accounts[owner].Characters ?? [], c] };
        i += deleted ? 5 : 4;
        continue;
    }
    Console.Error.WriteLine($"Unknown or incomplete argument: {args[i]}");
    return 2;
}

try
{
    Console.WriteLine($"Seeded test database: {TestDatabaseSeeder.Seed(args[0], accounts.ToArray())}");
    foreach (var account in accounts)
        Console.WriteLine($"  {(account.Admin ? "admin" : "player")} account: {account.Email}, characters: {string.Join(", ", (account.Characters ?? []).Select(c => c.Name + (c.Deleted ? " (deleted)" : "")))}");
    return 0;
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
