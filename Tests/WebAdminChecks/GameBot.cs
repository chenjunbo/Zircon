using System.Net.Sockets;
using Library;
using Library.Network;
using C = Library.Network.ClientPackets;
using G = Library.Network.GeneralPackets;
using S = Library.Network.ServerPackets;

/// <summary>
/// A headless game client speaking the real protocol (LibraryCore packets over TCP), enough to register,
/// create a character and stand in the world, so web admin actions on online players can be tested.
/// Received packets are kept until a test waits for them.
/// </summary>
sealed class GameBot : IAsyncDisposable
{
    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private readonly List<Packet> _inbox = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _sendLock = new();

    /// <summary>Why the server disconnected us, if it said so.</summary>
    public DisconnectReason? DisconnectReason { get; private set; }
    public bool Closed { get; private set; }
    /// <summary>Why the read loop stopped, if it failed (e.g. a packet it could not parse).</summary>
    public Exception? ReadError { get; private set; }

    private GameBot(TcpClient tcp)
    {
        _tcp = tcp;
        _stream = tcp.GetStream();
        _ = Task.Run(ReadLoop);
        _ = Task.Run(PingLoop);
    }

    /// <summary>
    /// Loads the game data the client keeps in Globals (item, monster, map lists ...): some server packets
    /// resolve their indexes against it while being read. Uses a temporary copy so the source is never touched.
    /// </summary>
    public static void LoadClientDatabase(string systemDbPath)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ZirconBotDb-" + Guid.NewGuid().ToString("N")) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(folder);
        File.Copy(systemDbPath, Path.Combine(folder, "System.db"));

        var session = new MirDB.Session(MirDB.SessionMode.System, folder) { BackUp = false };
        session.Initialize(typeof(Library.SystemModels.ItemInfo).Assembly);

        foreach (var field in typeof(Globals).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            if (field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition() == typeof(MirDB.DBCollection<>))
                field.SetValue(null, session.GetCollection(field.FieldType.GetGenericArguments()[0]));
        foreach (var prop in typeof(Globals).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            if (prop.CanWrite && prop.PropertyType.IsGenericType && prop.PropertyType.GetGenericTypeDefinition() == typeof(MirDB.DBCollection<>))
                prop.SetValue(null, session.GetCollection(prop.PropertyType.GetGenericArguments()[0]));

        try { Directory.Delete(folder, true); } catch { }
    }

    public static async Task<GameBot> ConnectAsync(int port)
    {
        var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync("127.0.0.1", port);
        var bot = new GameBot(tcp);
        // Handshake: the server greets with Connected, the client answers with Connected.
        await bot.WaitAsync<G.Connected>();
        bot.Send(new G.Connected());
        return bot;
    }

    /// <summary>Sends bytes as they are (a broken packet, for the server's handling of one).</summary>
    public void SendRaw(byte[] bytes)
    {
        lock (_sendLock) _stream.Write(bytes, 0, bytes.Length);
    }

    public void Send(Packet p)
    {
        byte[] bytes = p.GetPacketBytes();
        lock (_sendLock) _stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Waits for (and removes) the first received packet of type T that matches.</summary>
    public async Task<T> WaitAsync<T>(Func<T, bool>? match = null, TimeSpan? timeout = null) where T : Packet
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (true)
        {
            lock (_inbox)
            {
                for (int i = 0; i < _inbox.Count; i++)
                    if (_inbox[i] is T p && (match == null || match(p)))
                    {
                        _inbox.RemoveAt(i);
                        return p;
                    }
            }
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || Closed && !await _signal.WaitAsync(0))
                throw new TimeoutException($"No {typeof(T).Name} received" + (Closed ? $" (connection closed, reason {DisconnectReason}{(ReadError != null ? ", read error: " + ReadError : "")})" : ""));
            await _signal.WaitAsync(left < TimeSpan.FromMilliseconds(200) ? left : TimeSpan.FromMilliseconds(200));
        }
    }

    /// <summary>All received packets of type T so far (removed from the inbox).</summary>
    public List<T> Drain<T>() where T : Packet
    {
        lock (_inbox)
        {
            var found = _inbox.OfType<T>().ToList();
            _inbox.RemoveAll(p => p is T);
            return found;
        }
    }

    public async Task<bool> WaitClosedAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!Closed && DateTime.UtcNow < deadline) await Task.Delay(100);
        return Closed;
    }

    // ---- flows ----

    public async Task<NewAccountResult> RegisterAsync(string email, string password)
    {
        Send(new C.NewAccount { EMailAddress = email, Password = password, BirthDate = new DateTime(2000, 1, 1), RealName = "", Referral = "", CheckSum = "" });
        return (await WaitAsync<S.NewAccount>()).Result;
    }

    public async Task<S.Login> LoginAsync(string email, string password, string checkSum = "")
    {
        Send(new C.Login { EMailAddress = email, Password = password, CheckSum = checkSum });
        return await WaitAsync<S.Login>();
    }

    public async Task<S.NewCharacter> CreateCharacterAsync(string name, MirClass cls)
    {
        // Server rules: a hair type other than 0 needs an opaque colour; armour colour must be opaque.
        Send(new C.NewCharacter
        {
            CharacterName = name, Class = cls, Gender = MirGender.Male, HairType = 1,
            HairColour = System.Drawing.Color.FromArgb(255, 60, 40, 30), ArmourColour = cls == MirClass.Assassin ? System.Drawing.Color.Empty : System.Drawing.Color.FromArgb(255, 120, 120, 120),
            CheckSum = "",
        });
        return await WaitAsync<S.NewCharacter>();
    }

    public async Task<S.StartGame> StartGameAsync(int characterIndex)
    {
        Send(new C.StartGame { CharacterIndex = characterIndex });
        return await WaitAsync<S.StartGame>(timeout: TimeSpan.FromSeconds(60)); // first entry may load the map
    }

    // ---- plumbing ----

    private async Task ReadLoop()
    {
        byte[] buffer = new byte[64 * 1024];
        byte[] pending = Array.Empty<byte>();
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                int read = await _stream.ReadAsync(buffer, _stop.Token);
                if (read <= 0) break;

                byte[] data = new byte[pending.Length + read];
                Buffer.BlockCopy(pending, 0, data, 0, pending.Length);
                Buffer.BlockCopy(buffer, 0, data, pending.Length, read);
                pending = data;

                Packet? p;
                while ((p = Packet.ReceivePacket(pending, out pending)) != null)
                {
                    if (p is G.Disconnect d) DisconnectReason = d.Reason;
                    if (p is G.Ping) continue; // server pings are not interesting to tests
                    lock (_inbox) _inbox.Add(p);
                    _signal.Release();
                }
            }
        }
        catch (Exception) when (_stop.IsCancellationRequested || !_tcp.Connected) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { ReadError = ex; }
        finally
        {
            Closed = true;
            _signal.Release();
        }
    }

    private async Task PingLoop()
    {
        // The server times out silent connections (Config.TimeOut, 20 s by default).
        try
        {
            while (!_stop.IsCancellationRequested && !Closed)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), _stop.Token);
                if (!Closed) Send(new G.Ping());
            }
        }
        catch { }
    }

    public ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try { _tcp.Close(); } catch { }
        return ValueTask.CompletedTask;
    }
}
