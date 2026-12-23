// Checks for database encryption (P1-13): Session.RewriteAll and DatabaseEncryption.Rewrite.
// Usage: dotnet run --project Tests/EncryptionChecks
using Library;
using Library.SystemModels;
using MirDB;
using Server.DBModels;
using Server.Envir;
using ZirconTestSupport;

int failures = 0, checks = 0;
void Check(bool ok, string name)
{
    checks++;
    if (!ok) failures++;
    Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {name}");
}

string NewFolder()
{
    string folder = Path.Combine(Path.GetTempPath(), "ZirconEncryptionChecks-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(folder);
    TestDatabaseSeeder.Seed(folder,
        new TestAccount("a@test.local", "Password1", Admin: true, Characters: new[] { new TestCharacter("Alpha") }),
        new TestAccount("b@test.local", "Password2", Admin: false, Characters: new[] { new TestCharacter("Beta", MirClass.Wizard, 9) }));
    return folder;
}

var assemblies = new[] { typeof(ItemInfo).Assembly, typeof(AccountInfo).Assembly };
Session Open(string root)
{
    var s = new Session(SessionMode.Both, root) { BackUp = false };
    s.Initialize(assemblies);
    return s;
}

var folders = new List<string>();
try
{
    // Seed writes System.db only; give it a Users.db as the server would.
    string folder = NewFolder(); folders.Add(folder);
    string root = Path.Combine(folder, "Database") + Path.DirectorySeparatorChar;
    string systemDb = Path.Combine(root, "System.db"), usersDb = Path.Combine(root, "Users.db");
    Encryption.SetKey(null);

    Check(Encryption.IsEncryptedFile(systemDb) == false, "seeded System.db is plain");
    Check(Encryption.IsEncryptedFile(Path.Combine(root, "nope.db")) == null, "a missing file reports null");

    // What DatabaseEncryptionForm did: load, set the key, Save(true). Save skips files without changes.
    byte[] key = DatabaseEncryption.NewKey();
    var legacy = Open(root);
    Encryption.SetKey(key);
    legacy.Save(true);
    bool? legacySystem = Encryption.IsEncryptedFile(systemDb), legacyUsers = Encryption.IsEncryptedFile(usersDb);
    Console.WriteLine($"  info the old form's way left System.db {(legacySystem == true ? "encrypted" : "PLAIN")} and Users.db {(legacyUsers == true ? "encrypted" : "plain")}");
    Check(legacySystem == false, "known issue reproduced: Save(true) does not rewrite an unchanged System.db (why RewriteAll exists)");
    // Undo: reading detects each file's format, so the old key reads this mixed state.
    DatabaseEncryption.Rewrite(key, null, root);
    Check(Encryption.IsEncryptedFile(systemDb) == false && Encryption.IsEncryptedFile(usersDb) == false, "a half-encrypted database is repaired to plain");
    Encryption.SetKey(null);

    // Encrypt
    string backup = DatabaseEncryption.Rewrite(null, key, root);
    Check(Encryption.IsEncryptedFile(systemDb) == true && Encryption.IsEncryptedFile(usersDb) == true, "Rewrite encrypts System.db and Users.db");
    Check(File.Exists(Path.Combine(backup, "System.db")) && Encryption.IsEncryptedFile(Path.Combine(backup, "System.db")) == false, "the plain files are backed up first");
    Encryption.SetKey(key);
    var enc = Open(root);
    Check(enc.GetCollection<AccountInfo>().Count == 2 && enc.GetCollection<CharacterInfo>().Binding.Any(c => c.CharacterName == "Beta" && c.Level == 9),
        "the encrypted database reads back with the key");
    Check(enc.GetCollection<ItemInfo>().Binding.Any(i => i.ItemName == "Test Potion"), "system data reads back too");

    Encryption.SetKey(null);
    bool refused;
    try { Open(root); refused = false; } catch (ApplicationException) { refused = true; }
    Check(refused, "reading without a key is refused");
    bool unlocked;
    try { using (File.Open(usersDb, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } unlocked = true; } catch (IOException) { unlocked = false; }
    Check(unlocked, "a refused read does not leave the file locked");
    byte[] wrong = DatabaseEncryption.NewKey();
    Encryption.SetKey(wrong);
    bool wrongFails;
    try { var w = Open(root); wrongFails = w.GetCollection<AccountInfo>().Count != 2; } catch { wrongFails = true; }
    Check(wrongFails, "a wrong key does not read the data");

    // Re-key
    byte[] key2 = DatabaseEncryption.NewKey();
    DatabaseEncryption.Rewrite(key, key2, root);
    Encryption.SetKey(key2);
    Check(Open(root).GetCollection<CharacterInfo>().Count == 2, "re-keyed database reads with the new key");
    Encryption.SetKey(key);
    bool oldFails;
    try { var o = Open(root); oldFails = o.GetCollection<CharacterInfo>().Count != 2; } catch { oldFails = true; }
    Check(oldFails, "the old key no longer reads it");

    // A failed rewrite (wrong old key) restores the files untouched.
    byte[] before = File.ReadAllBytes(systemDb);
    bool threw;
    try { DatabaseEncryption.Rewrite(wrong, null, root); threw = false; } catch { threw = true; }
    Check(threw && File.ReadAllBytes(systemDb).SequenceEqual(before), "a rewrite with the wrong old key is refused and leaves the files as they were");
    Encryption.SetKey(wrong);
    Check(!Encryption.CurrentKeyReads(systemDb), "a wrong key is detected from the header");
    Encryption.SetKey(key2);
    Check(Encryption.CurrentKeyReads(systemDb) && Encryption.CurrentKeyReads(usersDb), "the right key is accepted");

    // Decrypt
    DatabaseEncryption.Rewrite(key2, null, root);
    Encryption.SetKey(null);
    Check(Encryption.IsEncryptedFile(systemDb) == false && Encryption.IsEncryptedFile(usersDb) == false, "Rewrite with no key stores the files plain again");
    var plain = Open(root);
    Check(plain.GetCollection<AccountInfo>().Count == 2 && plain.GetCollection<UserItem>().Count > 0, "plain database still holds all data");

    // A folder given without a trailing separator still works (MirDB appends file names directly).
    Encryption.SetKey(null);
    DatabaseEncryption.Rewrite(null, key, root.TrimEnd(Path.DirectorySeparatorChar));
    Check(Encryption.IsEncryptedFile(systemDb) == true && Encryption.IsEncryptedFile(usersDb) == true
          && !Directory.EnumerateFiles(folder).Any(f => f.EndsWith(".db")), "a folder without a trailing separator is handled (no stray files beside it)");
    DatabaseEncryption.Rewrite(key, null, root);
    Encryption.SetKey(null);

    // Users.db with its own key (risk 9): the key clients get (System.db's) must not open Users.db.
    byte[] usersKey = DatabaseEncryption.NewKey();
    DatabaseEncryption.Rewrite(null, key, null, usersKey, root);
    Check(Encryption.IsEncryptedFile(systemDb) == true && Encryption.IsEncryptedFile(usersDb) == true, "split keys: both files are encrypted");
    Check(Encryption.KeyReads(systemDb, key) && !Encryption.KeyReads(usersDb, key), "the System.db key (sent to clients) reads System.db but not Users.db");
    Check(Encryption.KeyReads(usersDb, usersKey) && !Encryption.KeyReads(systemDb, usersKey), "Users.db opens only with its own key");
    Encryption.SetKey(key); Encryption.SetUsersKey(usersKey);
    var split = Open(root);
    Check(split.GetCollection<AccountInfo>().Count == 2 && split.GetCollection<CharacterInfo>().Count == 2 && split.GetCollection<ItemInfo>().Count > 0,
        "the server opens both with their keys (accounts, characters and game data all there)");
    Encryption.SetUsersKey(null);
    bool clientOnly;
    try { var leaked = Open(root); clientOnly = leaked.GetCollection<AccountInfo>().Count == 2; } catch { clientOnly = false; }
    Check(!Encryption.CurrentUsersKeyReads(usersDb) && !clientOnly, "with only the client's key, Users.db's accounts cannot be read");
    // Splitting a server encrypted the old way (one key for both).
    DatabaseEncryption.Rewrite(key, null, usersKey, null, root);
    DatabaseEncryption.Rewrite(null, key, root);
    Check(Encryption.KeyReads(usersDb, key), "old way: one key for both files");
    DatabaseEncryption.Rewrite(key, key, null, usersKey, root);
    Check(Encryption.KeyReads(systemDb, key) && !Encryption.KeyReads(usersDb, key) && Encryption.KeyReads(usersDb, usersKey), "re-keying an old server gives Users.db its own key, System.db's key unchanged");
    bool wrongUsers;
    try { DatabaseEncryption.Rewrite(key, null, key2, null, root); wrongUsers = false; } catch (InvalidDataException) { wrongUsers = true; }
    Check(wrongUsers && Encryption.KeyReads(usersDb, usersKey), "a wrong Users.db key is refused and nothing changes");
    DatabaseEncryption.Rewrite(key, null, usersKey, null, root);
    Check(Encryption.IsEncryptedFile(systemDb) == false && Encryption.IsEncryptedFile(usersDb) == false, "turning encryption off stores both plain");
    Encryption.SetKey(null); Encryption.SetUsersKey(null);

    Check(DatabaseEncryption.ParseKey(Convert.ToBase64String(new byte[32])) != null && DatabaseEncryption.ParseKey(Convert.ToBase64String(new byte[16])) == null
          && DatabaseEncryption.ParseKey("%%%") == null, "keys must be base64 of 32 bytes");
    Check(DatabaseEncryption.Fingerprint(key)!.Length == 8 && DatabaseEncryption.Fingerprint(key) != DatabaseEncryption.Fingerprint(key2), "fingerprints are short and differ per key");
}
catch (Exception ex)
{
    failures++;
    Console.WriteLine($"  FAIL unexpected: {ex}");
}
finally
{
    Encryption.SetKey(null);
    Encryption.SetUsersKey(null);
    foreach (var f in folders) try { Directory.Delete(f, true); } catch { }
}

Console.WriteLine(failures == 0 ? $"Passed {checks} encryption checks." : $"{failures} of {checks} encryption checks failed.");
return failures == 0 ? 0 : 1;
