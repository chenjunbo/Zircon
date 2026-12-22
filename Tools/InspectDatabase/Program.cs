using System.Reflection;
using Library;
using Library.SystemModels;
using MirDB;
using Server.DBModels;

// Read-only schema check: compares the type/field header of System.db / Users.db with the current code,
// then loads a COPY of the files with MirDB to prove they are readable. The original files are never opened for writing.
// Usage: dotnet run --project Tools/InspectDatabase -- <folder containing System.db and/or Users.db>

if (args.Length != 1) { Console.Error.WriteLine("Usage: InspectDatabase <folder>"); return 2; }
string source = Path.GetFullPath(args[0]);
Assembly[] assemblies = { typeof(ItemInfo).Assembly, typeof(AccountInfo).Assembly };

var codeTypes = assemblies.SelectMany(a => a.GetTypes())
    .Where(t => t.IsSubclassOf(typeof(DBObject)) && !t.IsAbstract)
    .ToDictionary(t => t.FullName!);

int problems = 0;

foreach (string file in new[] { "System.db", "Users.db" })
{
    string path = Path.Combine(source, file);
    if (!File.Exists(path)) { Console.WriteLine($"== {file}: not present"); continue; }
    bool isSystem = file == "System.db";

    Console.WriteLine($"== {file} ({new FileInfo(path).Length:N0} bytes)");
    var mappings = new List<(DBMapping Mapping, int Bytes)>();
    var unknownNames = new Dictionary<DBMapping, string>();
    using (BinaryReader reader = Encryption.GetReader(File.OpenRead(path)))
    {
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            long start = reader.BaseStream.Position;
            string rawName = reader.ReadString();
            reader.BaseStream.Position = start;
            var m = new DBMapping(assemblies, reader);
            if (m.Type == null) unknownNames[m] = rawName + $" [{m.Properties.Count} fields: {string.Join(", ", m.Properties.Select(x => x.PropertyName))}]";
            mappings.Add((m, 0));
        }
        for (int i = 0; i < count; i++) { int len = reader.ReadInt32(); reader.BaseStream.Seek(len, SeekOrigin.Current); mappings[i] = (mappings[i].Mapping, len); }
    }

    var expected = codeTypes.Values.Where(t => (t.GetCustomAttribute<UserObjectAttribute>() == null) == isSystem).ToList();
    var inFile = new HashSet<Type>();

    foreach (var (mapping, bytes) in mappings)
    {
        if (mapping.Type == null) { Console.WriteLine($"  GONE {unknownNames[mapping]} ({bytes:N0} bytes, dropped)"); problems++; continue; }
        inFile.Add(mapping.Type);
        var current = new DBMapping(assemblies, mapping.Type);
        var fileFields = mapping.Properties.ToDictionary(p => p.PropertyName);
        var codeFields = current.Properties.ToDictionary(p => p.PropertyName);

        var unknown = fileFields.Values.Where(p => p.Property == null).Select(p => p.PropertyName).ToList();
        var migrated = fileFields.Values.Where(p => p.IsMigration).Select(p => $"{p.PropertyName}->{p.Property!.Name}").ToList();
        var mappedNames = fileFields.Values.Where(p => p.Property != null).Select(p => p.Property!.Name).ToHashSet();
        var missing = codeFields.Keys.Where(n => !mappedNames.Contains(n)).ToList();
        var typeChanged = fileFields.Values.Where(p => p.Property != null && !p.IsMigration && codeFields.TryGetValue(p.PropertyName, out var c) && c.PropertyType != p.PropertyType)
            .Select(p => $"{p.PropertyName}:{p.PropertyType.Name}->{codeFields[p.PropertyName].PropertyType.Name}").ToList();

        string status = unknown.Count + missing.Count + typeChanged.Count == 0 ? "OK" : "DIFF";
        Console.WriteLine($"  {status,-4} {mapping.Type.Name,-28} {bytes,12:N0} bytes, fields file/code {fileFields.Count}/{codeFields.Count}");
        if (missing.Count > 0) Console.WriteLine($"       new in code (default value): {string.Join(", ", missing)}");
        if (unknown.Count > 0) Console.WriteLine($"       only in file (dropped):      {string.Join(", ", unknown)}");
        if (migrated.Count > 0) Console.WriteLine($"       renamed via migration:       {string.Join(", ", migrated)}");
        if (typeChanged.Count > 0) { Console.WriteLine($"       TYPE CHANGED:                {string.Join(", ", typeChanged)}"); problems++; }
    }

    var absent = expected.Where(t => !inFile.Contains(t)).Select(t => t.Name).OrderBy(n => n).ToList();
    Console.WriteLine($"  types in code but not in file (start empty): {absent.Count}");
    if (absent.Count > 0) Console.WriteLine($"       {string.Join(", ", absent)}");
}

// Full load from a disposable copy.
string copy = Path.Combine(Path.GetTempPath(), "ZirconInspect-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(copy);
foreach (string file in new[] { "System.db", "Users.db" })
    if (File.Exists(Path.Combine(source, file))) File.Copy(Path.Combine(source, file), Path.Combine(copy, file));

Console.WriteLine($"== Load test on copy: {copy}");
try
{
    var session = new Session(SessionMode.Both, copy + Path.DirectorySeparatorChar, Path.Combine(copy, "Backup") + Path.DirectorySeparatorChar);
    session.Initialize(assemblies);
    Globals.CurrencyInfoList = session.GetCollection<CurrencyInfo>();

    foreach (Type t in new[] { typeof(MapInfo), typeof(ItemInfo), typeof(MonsterInfo), typeof(NPCInfo), typeof(MagicInfo), typeof(DropInfo), typeof(RespawnInfo), typeof(QuestInfo), typeof(CurrencyInfo), typeof(AccountInfo), typeof(CharacterInfo), typeof(UserItem) })
        Console.WriteLine($"  {t.Name,-16} {session.GetCollection(t).Count,8:N0}");

    var gold = session.GetCollection<CurrencyInfo>().Binding.FirstOrDefault(x => x.Type == CurrencyType.Gold);
    Console.WriteLine($"  Gold currency (required by server): {(gold?.DropItem != null ? "present" : "MISSING")}");
    if (gold?.DropItem == null) problems++;
    Console.WriteLine($"  System version: {session.SystemDatabaseVersion ?? "(none)"}");
}
catch (Exception ex)
{
    Console.WriteLine($"  LOAD FAILED: {ex}");
    problems++;
}

Console.WriteLine(problems == 0 ? "Result: compatible" : $"Result: {problems} problem(s), see above");
return problems == 0 ? 0 : 1;
