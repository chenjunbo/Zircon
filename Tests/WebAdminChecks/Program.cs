using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ZirconTestSupport;

// Black-box checks for the web admin hosted by ServerCore.
// Starts the BUILT ServerCore (build it first) in a disposable folder with a seeded test database,
// talks to it over HTTP, then shuts it down through the console "exit" command.
// Usage: dotnet run --project Tests/WebAdminChecks [-- <ServerCore output folder>]

int failures = 0, checks = 0;
void Check(bool condition, string name)
{
    checks++;
    if (condition) { Console.WriteLine($"  ok   {name}"); return; }
    failures++;
    Console.WriteLine($"  FAIL {name}");
}

string serverCoreDir = args.Length > 0 ? Path.GetFullPath(args[0]) : FindDefaultServerCoreDir();
if (!File.Exists(Path.Combine(serverCoreDir, "ServerCore.dll")))
{
    Console.Error.WriteLine($"ServerCore build not found in {serverCoreDir}. Build ServerCore first.");
    return 2;
}

string work = Path.Combine(Path.GetTempPath(), "ZirconWebAdminChecks-" + Guid.NewGuid().ToString("N"));
CopyDirectory(serverCoreDir, work);
TestDatabaseSeeder.Seed(work);

int gamePort = FreePort(), webPort = FreePort(), userCountPort = FreePort();
File.WriteAllText(Path.Combine(work, "Server.ini"),
    $"[Network]\r\nPort={gamePort}\r\nUserCountPort={userCountPort}\r\n[WebAdmin]\r\nEnableWebAdmin=True\r\nWebAdminBindAddress=127.0.0.1\r\nWebAdminPort={webPort}\r\n");
Console.WriteLine($"Work folder: {work} (game {gamePort}, web {webPort})");

var output = new StringBuilder();
var webReady = new TaskCompletionSource();
var process = new Process
{
    StartInfo = new ProcessStartInfo("dotnet", $"\"{Path.Combine(work, "ServerCore.dll")}\"")
    {
        WorkingDirectory = work,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    }
};
void OnLine(string? line)
{
    if (line == null) return;
    lock (output) output.AppendLine(line);
    if (line.Contains("Web admin started")) webReady.TrySetResult();
}
process.OutputDataReceived += (_, e) => OnLine(e.Data);
process.ErrorDataReceived += (_, e) => OnLine(e.Data);
process.Start();
process.BeginOutputReadLine();
process.BeginErrorReadLine();

try
{
    var started = await Task.WhenAny(webReady.Task, Task.Delay(TimeSpan.FromSeconds(60)), process.WaitForExitAsync());
    Check(started == webReady.Task, "server starts and reports the web admin address");
    if (started != webReady.Task) throw new TimeoutException("server did not start");

    using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{webPort}/"), Timeout = TimeSpan.FromSeconds(10) };

    // T-WEB-1: health
    var health = await http.GetAsync("api/health");
    Check(health.StatusCode == HttpStatusCode.OK, $"GET /api/health returns 200 (got {(int)health.StatusCode})");
    using (var json = JsonDocument.Parse(await health.Content.ReadAsStringAsync()))
    {
        var root = json.RootElement;
        Check(root.GetProperty("status").GetString() == "ok", "health status is ok");
        Check(root.GetProperty("environment").GetString() == "running", "environment reported as running");
        Check(root.GetProperty("players").ValueKind == JsonValueKind.Number && root.GetProperty("players").GetInt32() == 0, "player count read through the game loop (0)");
    }

    // T-WEB-2: unknown routes are 404, not served by something else.
    var missing = await http.GetAsync("api/does-not-exist");
    Check(missing.StatusCode == HttpStatusCode.NotFound, "unknown API route returns 404");

    // T-WEB-3: concurrent requests all succeed (each one round-trips through the game loop).
    var many = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => http.GetAsync("api/health")));
    Check(many.All(r => r.StatusCode == HttpStatusCode.OK), "50 concurrent health requests succeed");

    // T-WEB-4: default bind is loopback only (config written above), so the LAN address must refuse.
    var lan = Dns.GetHostAddresses(Dns.GetHostName()).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
    if (lan != null)
    {
        bool refused;
        try
        {
            using var probe = new TcpClient();
            await probe.ConnectAsync(lan, webPort).WaitAsync(TimeSpan.FromSeconds(3));
            refused = false;
        }
        catch { refused = true; }
        Check(refused, $"web admin not reachable on LAN address {lan} when bound to 127.0.0.1");
    }

    // T-SRV graceful shutdown: "exit" saves and the process exits cleanly.
    process.StandardInput.WriteLine("exit");
    var exited = await Task.WhenAny(process.WaitForExitAsync(), Task.Delay(TimeSpan.FromSeconds(60)));
    Check(exited != null && process.HasExited, "console 'exit' stops the server");
    Check(process.HasExited && process.ExitCode == 0, $"exit code 0 (got {(process.HasExited ? process.ExitCode : -1)})");
    Check(File.Exists(Path.Combine(work, "Database", "Users.db")), "Users.db saved on shutdown");
    string ini = File.ReadAllText(Path.Combine(work, "Server.ini"));
    // The test wrote only [Network] and [WebAdmin]; MapPath proves the server itself rewrote the file on shutdown.
    Check(ini.Contains("MapPath=") && ini.Contains("[WebAdmin]") && ini.Contains($"WebAdminPort={webPort}"), "Server.ini rewritten on shutdown, including the [WebAdmin] section");

    var after = await Task.WhenAny(http.GetAsync("api/health"), Task.Delay(3000)).ContinueWith(t => t.Result is Task<HttpResponseMessage> r && r.Status == TaskStatus.RanToCompletion);
    Check(!after, "web admin is closed after shutdown");
}
catch (Exception ex)
{
    failures++;
    Console.WriteLine($"  FAIL unexpected: {ex.GetType().Name}: {ex.Message}");
}
finally
{
    if (!process.HasExited) process.Kill(entireProcessTree: true);
}

if (failures > 0)
{
    Console.WriteLine("---- server output ----");
    lock (output) Console.WriteLine(output.ToString());
    Console.WriteLine($"{failures} of {checks} web admin checks failed. Work folder kept: {work}");
    return 1;
}

Console.WriteLine($"Passed {checks} web admin checks.");
try { Directory.Delete(work, true); } catch { }
return 0;

static int FreePort()
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
}

static void CopyDirectory(string source, string destination)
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

static string FindDefaultServerCoreDir()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Zircon Server.sln"))) dir = dir.Parent;
    if (dir?.Parent == null) throw new DirectoryNotFoundException("Repository root not found; pass the ServerCore folder as an argument.");
    // ServerCore.csproj writes Debug output to ..\..\Debug\ServerCore relative to the project, i.e. <repo>\..\Debug\ServerCore.
    return Path.Combine(dir.Parent.FullName, "Debug", "ServerCore");
}
