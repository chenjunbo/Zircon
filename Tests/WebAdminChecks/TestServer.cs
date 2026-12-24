using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ZirconTestSupport;

/// <summary>A built ServerCore running in a disposable folder, driven through its console and web admin.</summary>
sealed class TestServer : IAsyncDisposable
{
    public string Folder { get; private init; } = "";
    public int WebPort { get; private init; }
    public int GamePort { get; private init; }
    /// <summary>Server output so far (console log lines).</summary>
    public string Output { get { lock (_output) return _output.ToString(); } }
    public bool Started { get; private set; }
    public int ExitCode => _process.HasExited ? _process.ExitCode : -1;
    public bool KeepFolder { get; set; }
    public bool HasExited => _process.HasExited;
    public HttpClient Http { get; private init; } = null!;

    /// <summary>Files copied into every server folder (P3-5: the sample plugin).</summary>
    public static readonly List<string> ExtraFiles = new();

    private Process _process = null!;
    private readonly StringBuilder _output = new();

    public static Task<TestServer> StartAsync(string serverCoreDir, string systemSection, string webAdminSection, params TestAccount[] accounts) =>
        StartWithSectionsAsync(serverCoreDir, systemSection, webAdminSection, "", accounts);

    /// <summary>The same, with more ini sections (each a "[Name]\r\n..." block that is not System or WebAdmin).</summary>
    public static Task<TestServer> StartWithSectionsAsync(string serverCoreDir, string systemSection, string webAdminSection, string extraSections, params TestAccount[] accounts)
    {
        string folder = NewFolder(serverCoreDir);
        TestDatabaseSeeder.Seed(folder, accounts);
        return LaunchAsync(folder, systemSection, webAdminSection, extraSections, TimeSpan.FromSeconds(60));
    }

    /// <summary>
    /// Starts on a copy of a real System.db with real maps (no Users.db: accounts are made by the game itself).
    /// Version check off and StartGame allowed so <see cref="GameBot"/> can log in.
    /// </summary>
    public static Task<TestServer> StartOfficialAsync(string serverCoreDir, string systemDbPath, string mapPath, string systemSection)
    {
        string folder = NewFolder(serverCoreDir);
        Directory.CreateDirectory(Path.Combine(folder, "Database"));
        File.Copy(systemDbPath, Path.Combine(folder, "Database", "System.db"));
        return LaunchAsync(folder,
            $"MapPath={mapPath}\r\nCheckVersion=False\r\n{systemSection}", "",
            "[Control]\r\nAllowStartGame=True\r\nAllowNewAccount=True\r\nAllowNewCharacter=True\r\nAllowLogin=True\r\nRelogDelay=00:00:00\r\n",
            TimeSpan.FromSeconds(180));
    }

    private static string NewFolder(string serverCoreDir)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ZirconWebAdminChecks-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(serverCoreDir, folder);
        foreach (string extra in ExtraFiles) File.Copy(extra, Path.Combine(folder, Path.GetFileName(extra)), true);
        return folder;
    }

    private static async Task<TestServer> LaunchAsync(string folder, string systemSection, string webAdminSection, string extraSections, TimeSpan startTimeout)
    {
        int gamePort = FreePort(), webPort = FreePort(), userCountPort = FreePort();
        // Each section appears once: ConfigReader replaces a section wholesale when its header repeats.
        File.WriteAllText(Path.Combine(folder, "Server.ini"),
            $"[Network]\r\nIPAddress=127.0.0.1\r\nPort={gamePort}\r\nUserCountPort={userCountPort}\r\n" +
            $"[System]\r\n{systemSection}" +
            extraSections +
            $"[WebAdmin]\r\nEnableWebAdmin=True\r\nWebAdminBindAddress=127.0.0.1\r\nWebAdminPort={webPort}\r\n{webAdminSection}");

        var server = new TestServer
        {
            Folder = folder,
            WebPort = webPort,
            GamePort = gamePort,
            Http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{webPort}/"), Timeout = TimeSpan.FromSeconds(15) },
        };
        Console.WriteLine($"  work folder: {folder} (game {gamePort}, web {webPort})");

        var ready = new TaskCompletionSource();
        server._process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet", $"\"{Path.Combine(folder, "ServerCore.dll")}\"")
            {
                WorkingDirectory = folder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            }
        };
        void OnLine(string? line)
        {
            if (line == null) return;
            lock (server._output) server._output.AppendLine(line);
            if (line.Contains("Web admin started")) ready.TrySetResult();
        }
        server._process.OutputDataReceived += (_, e) => OnLine(e.Data);
        server._process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        server._process.Start();
        server._process.BeginOutputReadLine();
        server._process.BeginErrorReadLine();

        var first = await Task.WhenAny(ready.Task, Task.Delay(startTimeout), server._process.WaitForExitAsync());
        server.Started = first == ready.Task;
        return server;
    }

    public async Task<bool> ExitAsync()
    {
        if (_process.HasExited) return true;
        _process.StandardInput.WriteLine("exit");
        await Task.WhenAny(_process.WaitForExitAsync(), Task.Delay(TimeSpan.FromSeconds(60)));
        return _process.HasExited;
    }

    public void DumpOutput()
    {
        Console.WriteLine("  ---- server output ----");
        lock (_output) Console.WriteLine(_output.ToString());
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync();
        }
        Http.Dispose();
        if (!KeepFolder)
            try { Directory.Delete(Folder, true); } catch { }
    }

    public static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            // Never carry over data or config from the build folder.
            if (relative.StartsWith("Database", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("Backup", StringComparison.OrdinalIgnoreCase) || relative.Equals("Server.ini", StringComparison.OrdinalIgnoreCase)) continue;
            string target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
