using ZirconTestSupport;

// Writes the smallest System.db that SEnvir.LoadDatabase accepts, for local and automated testing.
// Usage: dotnet run --project Tools/SeedTestDatabase -- <server folder>   (creates <server folder>/Database/System.db)
// Never point this at a deployed server: an existing System.db is refused.

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: SeedTestDatabase <server folder>");
    return 2;
}

try
{
    Console.WriteLine($"Seeded test database: {TestDatabaseSeeder.Seed(args[0])}");
    return 0;
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
