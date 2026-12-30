using System.Drawing;
using System.Reflection;
using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Models;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

/// <summary>The real server inside this process, on a copy of a game database with the real maps; players come in over the network.</summary>
static class World
{
    public static int Port;
    public static string Folder = "";
    static int _passed;
    public static readonly List<string> Failed = new();
    public static readonly List<string> Notes = new();

    public static async Task StartAsync(string systemDb, string maps)
    {
        Folder = Path.Combine(Path.GetTempPath(), "ZirconGamePlay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Folder, "Database"));
        File.Copy(systemDb, Path.Combine(Folder, "Database", "System.db"));
        // What the web admin keeps beside the database (monster settings, map spawns ...) belongs to the same game.
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(systemDb))!, "*.json"))
            File.Copy(file, Path.Combine(Folder, "Database", Path.GetFileName(file)));
        Environment.CurrentDirectory = Folder;
        AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", Folder + Path.DirectorySeparatorChar); // where the server looks for its database

        ConfigReader.Load(typeof(Config).Assembly);
        Config.MapPath = maps.TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
        Config.IPAddress = "127.0.0.1";
        Config.Port = (ushort)(Port = FreePort());
        Config.UserCountPort = (ushort)FreePort();
        Config.CheckVersion = false;
        Config.TimeOut = TimeSpan.FromMinutes(5); // a long step on the loop must not end the players' games
        Config.RelogDelay = TimeSpan.Zero;
        Config.BotGuardEnabled = false;
        Config.MaxPacket = 100000;
        Config.AllowLogin = Config.AllowNewAccount = Config.AllowNewCharacter = Config.AllowStartGame = Config.AllowDeleteCharacter = true;
        Config.AllowWarrior = Config.AllowWizard = Config.AllowTaoist = Config.AllowAssassin = true;
        SEnvir.UseLogConsole = false;
        SEnvir.StartServer();
        for (int i = 0; i < 1200 && !(SEnvir.Started && MainThreadDispatcher.IsRunning); i++)
        {
            if (SEnvir.EnvirThread == null) throw new Exception("The server did not start: " + string.Join("\n", Log(0)));
            await Task.Delay(100);
        }
        // The lists a client keeps, which name what its packets are about: here the server's own.
        await Do(() =>
        {
            foreach (var member in typeof(Globals).GetMembers(BindingFlags.Public | BindingFlags.Static))
            {
                Type type = (member as FieldInfo)?.FieldType ?? (member as PropertyInfo)?.PropertyType;
                if (type == null || !type.IsGenericType || type.GetGenericTypeDefinition() != typeof(MirDB.DBCollection<>)) continue;
                object list = SEnvir.Session.GetCollection(type.GetGenericArguments()[0]);
                if (member is FieldInfo f) f.SetValue(null, list); else ((PropertyInfo)member).SetValue(null, list);
            }
        });
        Console.WriteLine($"  world started on port {Port}: {SEnvir.MapInfoList.Count} maps, {SEnvir.NPCInfoList.Count} NPCs, {SEnvir.MonsterInfoList.Count} monsters, {SEnvir.ItemInfoList.Count} items");
    }

    public static async Task StopAsync()
    {
        SEnvir.Started = false;
        for (int i = 0; i < 600 && SEnvir.EnvirThread != null; i++) await Task.Delay(100);
        Environment.CurrentDirectory = Path.GetTempPath();
        try { Directory.Delete(Folder, true); } catch { }
    }

    static int FreePort()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        int port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    /// <summary>Runs on the game loop.</summary>
    public static Task Do(Action a) => MainThreadDispatcher.InvokeAsync(a);
    public static Task<T> Get<T>(Func<T> f) => MainThreadDispatcher.InvokeAsync(f);

    public static async Task<bool> Until(Func<bool> onLoop, int milliseconds = 5000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (true)
        {
            if (await Get(onLoop)) return true;
            if (DateTime.UtcNow > end) return false;
            await Task.Delay(15);
        }
    }

    static readonly List<string> _log = new();
    /// <summary>Takes the new log lines (the server's own queue keeps only a hundred).</summary>
    static List<string> Log(int from)
    {
        while (SEnvir.DisplayLogs.TryDequeue(out string line)) _log.Add(line);
        return _log.Skip(from).ToList();
    }
    public static IEnumerable<string> LastLog() => Log(0).TakeLast(15);
    static int _seen;
    /// <summary>The errors the server logged since the last call.</summary>
    public static List<string> Errors()
    {
        var fresh = Log(_seen);
        _seen = _log.Count;
        return fresh.Where(l => l.Contains("Exception") || l.Contains("Error in") || l.Contains("   at ") || l.Contains("[Map]") || l.Contains("Invalid", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static void Check(string name, bool ok, string detail = "")
    {
        lock (Failed)
        {
            if (ok) { _passed++; Console.WriteLine($"  ok    {name}"); }
            else { Failed.Add(name + (detail == "" ? "" : ": " + detail)); Console.WriteLine($"  FAIL  {name}" + (detail == "" ? "" : ": " + detail)); }
        }
    }
    public static int Passed => _passed;

    public static ItemInfo Item(string name) => SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.ItemName == name) ?? throw new Exception("no item " + name);

    /// <summary>A step of the game: its own errors, and any the server logs meanwhile, are failures of this step.</summary>
    public static async Task Step(string name, Func<Task> body)
    {
        Console.WriteLine($"[{name}]");
        Errors();
        try { await body(); }
        catch (Exception ex) { Check(name + " (stopped)", false, ex is TimeoutException ? ex.Message : ex.ToString()); }
        var errors = Errors();
        Check(name + ": no server errors", errors.Count == 0, string.Join("\n        ", errors.Distinct().Take(12)));
    }
}

/// <summary>A player: the network side (<see cref="Bot"/>) and the character on the server (<see cref="P"/>, game loop only).</summary>
sealed class Hero
{
    static int _count;
    public GameBot Bot = null!;
    public PlayerObject P = null!;
    public string Name = "", Email = "", Password = "Test1234";
    public int Index;

    public static async Task<Hero> EnterAsync(MirClass cls, int level = 60, string name = null)
    {
        int n = Interlocked.Increment(ref _count);
        var h = new Hero { Name = name ?? $"Hero{n}{(char)('A' + (int)cls)}", Email = $"hero{n}@test.local" };
        h.Bot = await GameBot.ConnectAsync(World.Port);
        var made = await h.Bot.RegisterAsync(h.Email, h.Password);
        if (made != NewAccountResult.Success) throw new Exception("register: " + made);
        await World.Do(() => SEnvir.AccountInfoList.Binding.First(a => a.EMailAddress == h.Email).Activated = true);
        var login = await h.Bot.LoginAsync(h.Email, h.Password);
        if (login.Result != LoginResult.Success) throw new Exception("login: " + login.Result);
        var c = await h.Bot.CreateCharacterAsync(h.Name, cls);
        if (c.Result != NewCharacterResult.Success) throw new Exception("character: " + c.Result);
        h.Index = c.Character.CharacterIndex;
        await h.PlayAsync();
        if (level > 1) await h.LevelAsync(level);
        return h;
    }

    public async Task PlayAsync()
    {
        var start = await Bot.StartGameAsync(Index);
        if (start.Result != StartGameResult.Success) throw new Exception("start: " + start.Result);
        await World.Do(() => P = SEnvir.Players.First(p => p.Name == Name));
    }

    /// <summary>Leaves and comes back, as a player closing the game does.</summary>
    public async Task RelogAsync()
    {
        await Bot.DisposeAsync();
        await World.Until(() => SEnvir.Players.All(p => p.Name != Name), 20000);
        Bot = await GameBot.ConnectAsync(World.Port);
        var login = await Bot.LoginAsync(Email, Password);
        if (login.Result != LoginResult.Success) throw new Exception("login again: " + login.Result);
        await PlayAsync();
    }

    public Task LevelAsync(int level) => World.Do(() => { P.Level = level; P.LevelUp(); P.SetHP(P.Stats[Stat.Health]); P.SetMP(P.Stats[Stat.Mana]); });

    /// <summary>Ends every wait between actions, so a test does not take a player's time.</summary>
    public Task Ready() => World.Do(() => P.ActionTime = P.MoveTime = P.AttackTime = P.MagicTime = P.UseItemTime = DateTime.MinValue);

    public Task Heal() => World.Do(() => { if (P.Dead) return; P.SetHP(P.Stats[Stat.Health]); P.SetMP(P.Stats[Stat.Mana]); });

    public Task<bool> GoAsync(Map map, Point at) => World.Get(() =>
    {
        bool admin = P.Character.Account.TempAdmin;
        P.Character.Account.TempAdmin = true; // past the level limits of maps
        try { return P.Teleport(map, at, false, false); }
        finally { P.Character.Account.TempAdmin = admin; }
    });

    public Task<bool> GoAsync(MapRegion region) => World.Get(() =>
    {
        bool admin = P.Character.Account.TempAdmin;
        P.Character.Account.TempAdmin = true;
        try { return P.Teleport(region, null, 0); }
        finally { P.Character.Account.TempAdmin = admin; }
    });

    /// <summary>Beside another object, on a free cell.</summary>
    public async Task<bool> GoBesideAsync(MapObject ob, int distance = 1)
    {
        var (map, at) = await World.Get(() =>
        {
            foreach (Cell cell in ob.CurrentMap.GetCells(ob.CurrentLocation, distance, distance + 2))
                if (cell.Movements == null && !cell.IsBlocking(P, false)) return (ob.CurrentMap, cell.Location);
            return (ob.CurrentMap, ob.CurrentLocation);
        });
        return await GoAsync(map, at);
    }

    public Task<int> Give(string item, long count = 1, UserItemFlags flags = UserItemFlags.None) => Give(World.Item(item), count, flags);
    /// <summary>Puts an item in the bag; returns its slot (-1: it does not fit).</summary>
    public Task<int> Give(ItemInfo item, long count = 1, UserItemFlags flags = UserItemFlags.None) => World.Get(() =>
    {
        var check = new ItemCheck(item, count, flags, TimeSpan.Zero);
        UserItem last = null;
        while (check.Count > 0)
        {
            last = SEnvir.CreateFreshItem(check);
            int free = Array.FindIndex(P.Inventory, 0, Globals.InventorySize, x => x == null);
            if (free < 0) return -1;
            P.GainItem(last);
        }
        int at = Array.FindIndex(P.Inventory, x => x == last);
        return at >= 0 ? at : Array.FindIndex(P.Inventory, x => x?.Info == item);
    });

    public Task EmptyBag() => World.Do(() =>
    {
        for (int i = 0; i < P.Inventory.Length; i++)
        {
            var item = P.Inventory[i];
            if (item == null) continue;
            P.RemoveItem(item);
            P.Inventory[i] = null;
            item.Delete();
        }
        P.RefreshWeight();
    });

    public Task<long> Count(ItemInfo item) => World.Get(() => P.GetItemCount(item));
    public Task Gold(long amount) => World.Do(() => { P.Gold.Amount = amount; P.GoldChanged(); });
    public static CellLinkInfo Link(int slot, long count = 1, GridType grid = GridType.Inventory) => new() { GridType = grid, Slot = slot, Count = count };

    /// <summary>The player's own chat lines since the last call (what the server told them).</summary>
    public string Told() => string.Join(" | ", Bot.Drain<S.Chat>().Select(c => c.Text));
}
