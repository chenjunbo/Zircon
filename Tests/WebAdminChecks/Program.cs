using Library;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ZirconTestSupport;
using S = Library.Network.ServerPackets;
using C = Library.Network.ClientPackets;
using G = Library.Network.GeneralPackets;
using MirDB;
using Library.SystemModels;

// Black-box checks for the web admin hosted by ServerCore.
// Starts the BUILT ServerCore (build it first) in disposable folders with seeded test databases,
// talks to it over HTTP, then shuts it down through the console "exit" command.
// Usage: dotnet run --project Tests/WebAdminChecks [-- <ServerCore output folder>]

// Manual-test helper: keep a bot player online on a running server until Enter or Ctrl+C.
//   dotnet run --project Tests/WebAdminChecks -- --bot <game port> <System.db path> <email> <password> <character>
if (args.Length >= 6 && args[0] == "--bot")
{
    GameBot.LoadClientDatabase(args[2]);
    await using var bot = await GameBot.ConnectAsync(int.Parse(args[1]));
    var reg = await bot.RegisterAsync(args[3], args[4]);
    Console.WriteLine($"register: {reg}");
    var login = await bot.LoginAsync(args[3], args[4]);
    Console.WriteLine($"login: {login.Result}");
    if (login.Result != LoginResult.Success) return 1;
    var existing = login.Characters?.FirstOrDefault(c => c.CharacterName == args[5]);
    int characterIndex;
    if (existing != null) characterIndex = existing.CharacterIndex;
    else
    {
        var made = await bot.CreateCharacterAsync(args[5], MirClass.Warrior);
        Console.WriteLine($"new character: {made.Result}");
        if (made.Result != NewCharacterResult.Success) return 1;
        characterIndex = made.Character.CharacterIndex;
    }
    var started = await bot.StartGameAsync(characterIndex);
    Console.WriteLine($"start game: {started.Result} (character {characterIndex}); online until Enter or disconnect");
    var input = Task.Run(Console.ReadLine);
    while (!bot.Closed && !input.IsCompleted) await Task.Delay(500);
    Console.WriteLine($"bot finished (closed: {bot.Closed}, reason: {bot.DisconnectReason})");
    return 0;
}

int failures = 0, checks = 0;
void Check(bool condition, string name)
{
    checks++;
    if (condition) { Console.WriteLine($"  ok   {name}"); return; }
    failures++;
    Console.WriteLine($"  FAIL {name}");
}

// "--part A" (or B to E) runs one part only: each process starts its own server, so all five can run side by side.
// A and B are the first two server runs; the third (official data, game bot) is D (up to the castles and map monsters,
// with the map view and patch checks) and C (from giving items on), which both sign the bot in first. Without the option everything runs.
string onlyPart = "";
if (args.Length >= 2 && args[0] == "--part")
{
    onlyPart = args[1].ToUpperInvariant();
    args = args[2..];
    if (onlyPart is not ("A" or "B" or "C" or "D" or "E")) { Console.Error.WriteLine("--part takes A, B, C, D or E."); return 2; }
}
bool Part(string name) => onlyPart == "" || onlyPart == name;

string serverCoreDir = args.Length > 0 ? Path.GetFullPath(args[0]) : FindDefaultServerCoreDir();
// P3-5: the sample plugin goes next to every test server.
string samplePlugin = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "PluginSample", "bin", "Debug", "net10.0", "Plugin.Sample.dll"));
if (File.Exists(samplePlugin)) TestServer.ExtraFiles.Add(samplePlugin);
if (!File.Exists(Path.Combine(serverCoreDir, "ServerCore.dll")))
{
    Console.Error.WriteLine($"ServerCore build not found in {serverCoreDir}. Build ServerCore first.");
    return 2;
}

const string MasterPassword = "Test-Master-Password-42";
const string GameEmail = "bot@test.local", GamePassword = "BotPass1", GameCharacter = "WebBot";
var admin = new TestAccount("admin@test.local", "AdminPass1", Admin: true);
var admin2 = new TestAccount("admin2@test.local", "AdminPass2", Admin: true, Characters: new[] { new TestCharacter("Twin", MirClass.Assassin, 7) });
var player = new TestAccount("player@test.local", "PlayerPass1", Admin: false, Characters: new[]
{
    new TestCharacter("Hero", MirClass.Warrior, 10),
    new TestCharacter("Ghost", MirClass.Wizard, 5, Deleted: true),
    new TestCharacter("Twin", MirClass.Taoist, 3, Deleted: true), // admin2 has a live "Twin": restoring must fail
});
var banned = new TestAccount("banned@test.local", "BannedPass1", Admin: true, BannedUntil: DateTime.UtcNow.AddDays(1));
var inactive = new TestAccount("inactive@test.local", "Inactive1", Admin: true, Activated: false);

var keptFolders = new List<string>();

// ---------- Run A: full feature set ----------
if (Part("A"))
{
Console.WriteLine("Run A: health, auth flow, shutdown");
await using (var server = await TestServer.StartAsync(serverCoreDir, $"MasterPassword={MasterPassword}\r\n", "StatsSampleSeconds=5\r\n", admin, admin2, player, banned, inactive))
{
    try
    {
        Check(server.Started, "server starts and reports the web admin address");
        if (!server.Started) throw new TimeoutException("server did not start");
        var http = server.Http;

        // Health
        var health = await http.GetAsync("api/health");
        Check(health.StatusCode == HttpStatusCode.OK, $"GET /api/health returns 200 without login (got {(int)health.StatusCode})");
        using (var json = JsonDocument.Parse(await health.Content.ReadAsStringAsync()))
        {
            var root = json.RootElement;
            Check(root.GetProperty("status").GetString() == "ok", "health status is ok");
            Check(root.GetProperty("environment").GetString() == "running", "environment reported as running");
            Check(root.GetProperty("players").ValueKind == JsonValueKind.Number && root.GetProperty("players").GetInt32() == 0, "player count read through the game loop (0)");
        }

        Check((await http.GetAsync("api/does-not-exist")).StatusCode == HttpStatusCode.NotFound, "unknown API route returns 404");

        var many = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => http.GetAsync("api/health")));
        Check(many.All(r => r.StatusCode == HttpStatusCode.OK), "50 concurrent health requests succeed");

        var lan = Dns.GetHostAddresses(Dns.GetHostName()).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (lan != null)
        {
            bool refused;
            try
            {
                using var probe = new TcpClient();
                await probe.ConnectAsync(lan, server.WebPort).WaitAsync(TimeSpan.FromSeconds(3));
                refused = false;
            }
            catch { refused = true; }
            Check(refused, $"web admin not reachable on LAN address {lan} when bound to 127.0.0.1");
        }

        // Static front end (P1-4)
        var index = await http.GetAsync("");
        string indexHtml = await index.Content.ReadAsStringAsync();
        Check(index.StatusCode == HttpStatusCode.OK && index.Content.Headers.ContentType?.MediaType == "text/html" && indexHtml.Contains("id=\"form-account\"") && indexHtml.Contains("id=\"form-master\""), "GET / serves the login page with both sign-in forms");
        var appPage = await http.GetAsync("app.html");
        string appHtml = await appPage.Content.ReadAsStringAsync();
        Check(appPage.StatusCode == HttpStatusCode.OK && appHtml.Contains("id=\"nav\""), "GET /app.html serves the app shell");
        {
            // Every page script and the editor's name list are loaded by the app shell (and served).
            var scripts = Directory.GetFiles(Path.Combine(serverCoreDir, "wwwroot", "js", "pages"), "*.js").Select(f => "js/pages/" + Path.GetFileName(f)).Append("js/i18n-db.js").ToList();
            var notLoaded = scripts.Where(sc => !appHtml.Contains("src=\"" + sc + "\"")).ToList();
            Check(notLoaded.Count == 0, $"app.html loads all {scripts.Count} page scripts and the editor names{(notLoaded.Count > 0 ? " — missing: " + string.Join(", ", notLoaded) : "")}");
        }
        {
            // i18n coverage: every key the pages use exists in Chinese and English, and every error code the server can return is translated.
            string www = Path.Combine(serverCoreDir, "wwwroot");
            string i18n = File.ReadAllText(Path.Combine(www, "js", "i18n.js"));
            int enAt = i18n.IndexOf("\n    en: {", StringComparison.Ordinal);
            var keyRx = new System.Text.RegularExpressions.Regex(@"(?<=^\s*|,\s*)'([^']+)':", System.Text.RegularExpressions.RegexOptions.Multiline);
            var zhKeys = keyRx.Matches(i18n[..enAt]).Select(m => m.Groups[1].Value).ToHashSet();
            var enKeys = keyRx.Matches(i18n[enAt..]).Select(m => m.Groups[1].Value).ToHashSet();
            var used = Directory.GetFiles(Path.Combine(www, "js"), "*.js", SearchOption.AllDirectories)
                .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"\bt\('([a-zA-Z0-9_.]+)'[,)]").Select(m => m.Groups[1].Value))
                .Concat(System.Text.RegularExpressions.Regex.Matches(appHtml + indexHtml, "data-i18n(?:-[a-z]+)?=\"([^\"]+)\"").Select(m => m.Groups[1].Value))
                .Where(k => !k.EndsWith('.')).Distinct().ToList();
            // cfg.* / cfgs.* / slot.* are Chinese-only: English shows the raw setting name.
            var missingZh = used.Where(k => !zhKeys.Contains(k)).ToList();
            var missingEn = used.Where(k => !enKeys.Contains(k) && !k.StartsWith("cfg.") && !k.StartsWith("cfgs.") && !k.StartsWith("slot.")).ToList();
            // Every script parses (one stray quote in i18n.js stopped the whole admin: sign-in did nothing). Needs Node.js.
            {
                var bad = new List<string>();
                int parsed = 0;
                foreach (string file in Directory.GetFiles(Path.Combine(www, "js"), "*.js", SearchOption.AllDirectories))
                {
                    try
                    {
                        var start = new System.Diagnostics.ProcessStartInfo("node") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
                        start.ArgumentList.Add("--check");
                        start.ArgumentList.Add(file);
                        using var checker = System.Diagnostics.Process.Start(start)!;
                        string error = checker.StandardError.ReadToEnd();
                        checker.WaitForExit();
                        parsed++;
                        if (checker.ExitCode != 0) bad.Add(Path.GetFileName(file) + ": " + error.Split('\n').FirstOrDefault(l => l.Contains("SyntaxError")));
                    }
                    catch (System.ComponentModel.Win32Exception) { break; } // no Node.js here
                }
                if (parsed == 0) Console.WriteLine("  skip script syntax: Node.js not found");
                else Check(bad.Count == 0, $"all {parsed} admin scripts parse{(bad.Count > 0 ? " — " + string.Join("; ", bad) : "")}");
            }
            Check(used.Count > 300 && missingZh.Count == 0 && missingEn.Count == 0,
                $"all {used.Count} interface keys exist in Chinese and English{(missingZh.Count + missingEn.Count > 0 ? " — zh missing: " + string.Join(", ", missingZh.Take(15)) + "; en missing: " + string.Join(", ", missingEn.Take(15)) : "")}");
            string src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "ServerCore", "WebAdmin"));
            if (!Directory.Exists(src)) src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "ServerCore", "WebAdmin"));
            if (Directory.Exists(src))
            {
                var codes = Directory.GetFiles(src, "*.cs").SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f),
                        @"(?:Error\(StatusCodes\.Status\d+\w*|NotReady\()\s*,?\s*""([a-z_]+)""|error = ""([a-z_]+)""")
                    .Select(m => m.Groups[1].Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : m.Groups[2].Value))
                    .Where(c => c.Length > 0).Distinct().ToList();
                var untranslated = codes.Where(c => !zhKeys.Contains("error." + c) || !enKeys.Contains("error." + c)).ToList();
                Check(codes.Count > 40 && untranslated.Count == 0, $"all {codes.Count} server error codes have Chinese and English text{(untranslated.Count > 0 ? " — missing: " + string.Join(", ", untranslated) : "")}");
            }
            else Console.WriteLine("  skip error-code coverage: source folder not found from " + AppContext.BaseDirectory);
        }
        foreach (string asset in new[] { "js/i18n.js", "js/api.js", "js/login.js", "js/app.js", "css/admin.css" })
        {
            var r = await http.GetAsync(asset);
            string type = r.Content.Headers.ContentType?.MediaType ?? "";
            Check(r.StatusCode == HttpStatusCode.OK && (asset.EndsWith(".css") ? type == "text/css" : type.Contains("javascript")), $"{asset} served as {type}");
        }
        // CSP forbids inline code: every <script> must have src, and no style= attributes or <style> blocks.
        bool NoInline(string html) => !System.Text.RegularExpressions.Regex.IsMatch(html, @"<script(?![^>]*\bsrc=)[^>]*>|\sstyle=|<style", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Check(NoInline(indexHtml) && NoInline(appHtml), "pages contain no inline scripts or styles (required by the CSP)");

        string csp = index.Headers.TryGetValues("Content-Security-Policy", out var cspValues) ? string.Join(";", cspValues) : "";
        Check(csp.Contains("script-src 'self'") && csp.Contains("frame-ancestors 'none'") && !csp.Contains("unsafe-inline"), "strict Content-Security-Policy on pages");
        Check(index.Headers.TryGetValues("X-Frame-Options", out var xfo) && xfo.Contains("DENY") && index.Headers.TryGetValues("X-Content-Type-Options", out var xcto) && xcto.Contains("nosniff"), "X-Frame-Options DENY and nosniff on pages");
        Check(health.Headers.CacheControl?.NoStore == true, "API responses are marked no-store");
        using (var script = await http.GetAsync("js/pages/characters.js"))
            Check(index.Headers.CacheControl?.NoCache == true && script.Headers.CacheControl?.NoCache == true && appHtml.Contains("js/pages/charadvanced.js"),
                "pages and scripts are marked no-cache (checked with the server each time), so after an update the browser does not keep an old app.html that misses new scripts");

        foreach (string secret in new[] { "Server.ini", "Database/System.db", "Database/Users.db", "ServerCore.dll", "%2e%2e/Server.ini", "wwwroot/../Server.ini" })
        {
            var r = await http.GetAsync(new Uri(http.BaseAddress!, secret).ToString().Replace("/wwwroot/../", "/wwwroot/%2e%2e/"));
            Check(r.StatusCode == HttpStatusCode.NotFound, $"{secret} is not served (got {(int)r.StatusCode})");
        }

        // Protected endpoints without a valid token
        Check((await http.GetAsync("api/auth/me")).StatusCode == HttpStatusCode.Unauthorized, "/api/auth/me without token returns 401");
        Check((await Get(http, "api/auth/me", "not-a-real-token")).StatusCode == HttpStatusCode.Unauthorized, "/api/auth/me with a forged token returns 401");

        // Rejected logins all look the same
        var unknown = await Login(http, "nobody@test.local", "Whatever1");
        var wrong = await Login(http, admin.Email, "WrongPass1");
        Check(unknown.Status == HttpStatusCode.Unauthorized && wrong.Status == HttpStatusCode.Unauthorized, "unknown account and wrong password both return 401");
        Check(unknown.Error == "invalid_credentials" && unknown.Error == wrong.Error, "unknown account and wrong password give the same error (no account enumeration)");
        Check((await Login(http, player.Email, player.Password)).Status == HttpStatusCode.Unauthorized, "correct password on a non-admin account is refused");
        Check((await Login(http, banned.Email, banned.Password)).Status == HttpStatusCode.Unauthorized, "banned admin account is refused");
        Check((await Login(http, inactive.Email, inactive.Password)).Status == HttpStatusCode.Unauthorized, "unactivated admin account is refused");

        // Successful login, session lifecycle
        var ok = await Login(http, admin.Email.ToUpperInvariant(), admin.Password);
        Check(ok.Status == HttpStatusCode.OK && !string.IsNullOrEmpty(ok.Token), "admin account logs in (e-mail is case-insensitive)");
        Check(ok.Role == "Admin" && ok.Account == admin.Email, $"login reports role Admin and the stored e-mail (got {ok.Role}, {ok.Account})");

        var me = await Get(http, "api/auth/me", ok.Token);
        Check(me.StatusCode == HttpStatusCode.OK, "/api/auth/me with the token returns 200");

        var refreshed = await Send(http, HttpMethod.Post, "api/auth/refresh", ok.Token);
        string newToken = (await ReadJson(refreshed)).GetProperty("token").GetString()!;
        Check(refreshed.StatusCode == HttpStatusCode.OK && newToken != ok.Token, "refresh issues a new token");
        Check((await Get(http, "api/auth/me", newToken)).StatusCode == HttpStatusCode.OK, "refreshed token works");
        Check((await Get(http, "api/auth/me", ok.Token)).StatusCode == HttpStatusCode.Unauthorized, "old token is revoked after refresh");

        Check((await Send(http, HttpMethod.Post, "api/auth/logout", newToken)).StatusCode == HttpStatusCode.NoContent, "logout returns 204");
        Check((await Get(http, "api/auth/me", newToken)).StatusCode == HttpStatusCode.Unauthorized, "token is revoked after logout");

        // Lockout: per (IP, login name)
        for (int i = 0; i < 5; i++) await Login(http, admin2.Email, "WrongPass1");
        var lockedOut = await Login(http, admin2.Email, admin2.Password);
        Check(lockedOut.Status == (HttpStatusCode)429, $"after 5 failures even the correct password is refused with 429 (got {(int)lockedOut.Status})");
        Check(lockedOut.RetryAfter is > 0, "lockout response carries Retry-After");
        Check((await Login(http, admin.Email, admin.Password)).Status == HttpStatusCode.OK, "a lockout on one login name does not block another");

        // Master password
        Check((await Master(http, "wrong-master-password")).Status == HttpStatusCode.Unauthorized, "wrong master password returns 401");
        var master = await Master(http, MasterPassword);
        Check(master.Status == HttpStatusCode.OK && master.Role == "Master", "configured master password logs in with role Master");
        var masterMe = await Get(http, "api/auth/me", master.Token);
        Check(masterMe.StatusCode == HttpStatusCode.OK && (await ReadJson(masterMe)).GetProperty("role").GetString() == "Master", "master session is accepted on protected routes");

        // Accounts (P1-8)
        const string NewPlayerPassword = "NewPass9";
        {
            Check((await http.GetAsync("api/accounts")).StatusCode == HttpStatusCode.Unauthorized, "/api/accounts requires login");
            string at = (await Login(http, admin.Email, admin.Password)).Token!;

            async Task<JsonElement> List(string query) => await ReadJson(await Get(http, "api/accounts" + query, at));
            var all = await List("");
            Check(all.GetProperty("total").GetInt32() == 5 && all.GetProperty("items").GetArrayLength() == 5, "account list returns all 5 seeded accounts");
            Check((await List("?q=PLAYER@")).GetProperty("total").GetInt32() == 1, "search matches e-mail, case-insensitive");
            Check((await List("?filter=admin")).GetProperty("total").GetInt32() == 4 && (await List("?filter=banned")).GetProperty("total").GetInt32() == 1 && (await List("?filter=inactive")).GetProperty("total").GetInt32() == 1, "filters: 4 admins (banned and inactive seeds are admins too), 1 banned, 1 inactive");
            var paged = await List("?pageSize=2&page=3");
            Check(paged.GetProperty("items").GetArrayLength() == 1 && paged.GetProperty("total").GetInt32() == 5, "paging returns the last partial page");

            int IndexOf(JsonElement list, string email) => list.GetProperty("items").EnumerateArray().First(a => a.GetProperty("email").GetString() == email).GetProperty("index").GetInt32();
            int playerIdx = IndexOf(all, player.Email), adminIdx = IndexOf(all, admin.Email);

            var detailResponse = await Get(http, $"api/accounts/{playerIdx}", at);
            string detailRaw = await detailResponse.Content.ReadAsStringAsync();
            Check(detailResponse.StatusCode == HttpStatusCode.OK && detailRaw.Contains(player.Email), "account details load");
            Check(!System.Text.RegularExpressions.Regex.IsMatch(detailRaw, "\"(password|question|answer|activationKey|resetKey)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "details never include password hash, security answer or keys");
            Check((await Get(http, "api/accounts/999999", at)).StatusCode == HttpStatusCode.NotFound, "unknown account returns 404");

            async Task<(HttpStatusCode Status, JsonElement Body)> Post(string path, object body)
            {
                var r = await PostJson(http, path, at, body);
                return (r.StatusCode, r.Content.Headers.ContentLength == 0 || r.StatusCode == HttpStatusCode.NoContent ? default : await ReadJson(r));
            }

            Check((await Post($"api/accounts/{playerIdx}/ban", new { minutes = 60, reason = "" })).Status == HttpStatusCode.BadRequest, "ban without a reason is rejected");
            Check((await Post($"api/accounts/{playerIdx}/ban", new { minutes = 0, reason = "x" })).Status == HttpStatusCode.BadRequest, "ban with 0 minutes is rejected");
            var selfBan = await Post($"api/accounts/{adminIdx}/ban", new { minutes = 60, reason = "test" });
            Check(selfBan.Status == HttpStatusCode.Conflict && selfBan.Body.GetProperty("error").GetString() == "self", "cannot ban your own account (409 self)");
            var ban = await Post($"api/accounts/{playerIdx}/ban", new { minutes = 60, reason = "Web admin test ban" });
            Check(ban.Status == HttpStatusCode.OK && ban.Body.GetProperty("banned").GetBoolean(), "ban sets banned");
            var banDetail = await ReadJson(await Get(http, $"api/accounts/{playerIdx}", at));
            Check(banDetail.GetProperty("banReason").GetString() == "Web admin test ban" && (await List("?filter=banned")).GetProperty("total").GetInt32() == 2, "ban reason stored and banned filter updated");
            var unban = await Post($"api/accounts/{playerIdx}/unban", new { });
            Check(unban.Status == HttpStatusCode.OK && !unban.Body.GetProperty("banned").GetBoolean(), "unban clears the ban");

            var chatBan = await Post($"api/accounts/{playerIdx}/chat-ban", new { minutes = 10 });
            Check(chatBan.Status == HttpStatusCode.OK && chatBan.Body.GetProperty("chatBanned").GetBoolean(), "chat ban applies");
            Check((await Post($"api/accounts/{playerIdx}/chat-ban", new { minutes = -1 })).Status == HttpStatusCode.BadRequest, "negative chat ban is rejected");

            // Granting admin lets the player into the web admin; revoking ends that session at once.
            Check((await Login(http, player.Email, player.Password)).Status == HttpStatusCode.Unauthorized, "player cannot use the web admin before being granted admin");
            var grant = await Post($"api/accounts/{playerIdx}/flags", new { admin = true, observer = true });
            Check(grant.Status == HttpStatusCode.OK && grant.Body.GetProperty("admin").GetBoolean() && grant.Body.GetProperty("observer").GetBoolean(), "flags: grant admin and observer");
            string? playerToken = (await Login(http, player.Email, player.Password)).Token;
            Check(playerToken != null && (await Get(http, "api/accounts", playerToken)).StatusCode == HttpStatusCode.OK, "newly granted admin can sign in and use the API");
            var selfDemote = await PostJson(http, $"api/accounts/{playerIdx}/flags", playerToken!, new { admin = false });
            Check(selfDemote.StatusCode == HttpStatusCode.Conflict, "cannot remove your own admin rights (409)");
            Check((await Post($"api/accounts/{playerIdx}/flags", new { admin = false })).Status == HttpStatusCode.OK, "flags: revoke admin");
            Check((await Get(http, "api/auth/me", playerToken!)).StatusCode == HttpStatusCode.Unauthorized, "revoking admin ends that account's web sessions");
            Check((await Post($"api/accounts/{playerIdx}/flags", new { })).Status == HttpStatusCode.BadRequest, "flags with nothing to change are rejected");

            // Password reset
            Check((await Post($"api/accounts/{playerIdx}/password", new { password = "has space" })).Status == HttpStatusCode.BadRequest, "password with a space is rejected");
            Check((await Post($"api/accounts/{playerIdx}/password", new { password = "abc" })).Status == HttpStatusCode.BadRequest, "too-short password is rejected");
            await Post($"api/accounts/{playerIdx}/flags", new { admin = true });
            playerToken = (await Login(http, player.Email, player.Password)).Token;
            var reset = await Post($"api/accounts/{playerIdx}/password", new { password = NewPlayerPassword });
            Check(reset.Status == HttpStatusCode.NoContent, $"password reset returns 204 (got {(int)reset.Status})");
            Check((await Get(http, "api/auth/me", playerToken!)).StatusCode == HttpStatusCode.Unauthorized, "password reset ends the account's web sessions");
            Check((await Login(http, player.Email, player.Password)).Status == HttpStatusCode.Unauthorized && (await Login(http, player.Email, NewPlayerPassword)).Status == HttpStatusCode.OK, "old password stops working, new one works");
            await Post($"api/accounts/{playerIdx}/flags", new { admin = false });

            var kick = await Post($"api/accounts/{playerIdx}/kick", new { });
            Check(kick.Status == HttpStatusCode.Conflict && kick.Body.GetProperty("error").GetString() == "not_online", "kicking an offline account returns 409 not_online");

            var log = await ReadJson(await Get(http, "api/logs/system?limit=1000", at));
            var lines = log.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString() ?? "").ToList();
            Check(lines.Any(l => l.Contains("[Web Admin] Ban: " + player.Email)) && lines.Any(l => l.Contains("[Web Admin] Password reset: " + player.Email)) && !lines.Any(l => l.Contains(NewPlayerPassword)), "account changes are logged, and the new password never is");
        }

        // Characters (P1-9)
        const int NewHeroLevel = 50;
        {
            Check((await http.GetAsync("api/characters")).StatusCode == HttpStatusCode.Unauthorized, "/api/characters requires login");
            string ct = (await Login(http, admin.Email, admin.Password)).Token!;
            async Task<JsonElement> CList(string query) => await ReadJson(await Get(http, "api/characters" + query, ct));
            async Task<(HttpStatusCode Status, JsonElement Body)> CPost(string path, object body)
            {
                var r = await PostJson(http, path, ct, body);
                return (r.StatusCode, r.StatusCode == HttpStatusCode.NoContent ? default : await ReadJson(r));
            }

            var all = await CList("");
            Check(all.GetProperty("total").GetInt32() == 4 && (await CList("?filter=deleted")).GetProperty("total").GetInt32() == 2, "character list: 4 characters, 2 deleted");
            var heroSearch = await CList("?q=hero");
            Check(heroSearch.GetProperty("total").GetInt32() == 1 && heroSearch.GetProperty("items")[0].GetProperty("account").GetString() == player.Email, "search by name finds Hero on the player account");
            Check((await CList("?q=" + Uri.EscapeDataString(admin2.Email))).GetProperty("total").GetInt32() == 1, "search by account e-mail");
            int maxLevel = all.GetProperty("maxLevel").GetInt32();

            int Idx(JsonElement list, string name, bool deleted) => list.GetProperty("items").EnumerateArray()
                .First(c => c.GetProperty("name").GetString() == name && c.GetProperty("deleted").GetBoolean() == deleted).GetProperty("index").GetInt32();
            int hero = Idx(all, "Hero", false), ghost = Idx(all, "Ghost", true), twin = Idx(all, "Twin", true);

            var d = await ReadJson(await Get(http, $"api/characters/{hero}", ct));
            var eq = d.GetProperty("equipment");
            Check(eq.GetArrayLength() == 1 && eq[0].GetProperty("slot").GetString() == "Weapon" && eq[0].GetProperty("name").GetString() == "Test Sword", "details: equipped weapon with its slot name");
            Check(d.GetProperty("inventory")[0].GetProperty("count").GetInt64() == 5 && d.GetProperty("storage")[0].GetProperty("name").GetString() == "Test Potion" && d.GetProperty("storage")[0].GetProperty("count").GetInt64() == 42, "details: bag item and account storage item with counts");
            Check((await Get(http, "api/characters/999999", ct)).StatusCode == HttpStatusCode.NotFound, "unknown character returns 404");

            Check((await CPost($"api/characters/{hero}/level", new { level = 0 })).Status == HttpStatusCode.BadRequest && (await CPost($"api/characters/{hero}/level", new { level = maxLevel + 1 })).Status == HttpStatusCode.BadRequest, $"level outside 1–{maxLevel} is rejected");
            var lv = await CPost($"api/characters/{hero}/level", new { level = NewHeroLevel });
            Check(lv.Status == HttpStatusCode.OK && lv.Body.GetProperty("level").GetInt32() == NewHeroLevel, "set level of an offline character");
            Check((await CPost($"api/characters/{ghost}/level", new { level = 9 })).Status == HttpStatusCode.Conflict, "level change on a deleted character is refused");

            var del = await CPost($"api/characters/{hero}/delete", new { });
            Check(del.Status == HttpStatusCode.OK && del.Body.GetProperty("deleted").GetBoolean(), "soft delete");
            Check((await CPost($"api/characters/{hero}/delete", new { })).Status == HttpStatusCode.Conflict, "deleting twice returns 409");
            Check((await CPost($"api/characters/{hero}/restore", new { })).Status == HttpStatusCode.OK, "restore brings the character back");
            var taken = await CPost($"api/characters/{twin}/restore", new { });
            Check(taken.Status == HttpStatusCode.Conflict && taken.Body.GetProperty("error").GetString() == "name_taken", "restore refused when another live character uses the name");
            Check((await CPost($"api/characters/{ghost}/restore", new { })).Status == HttpStatusCode.OK, "restore Ghost");
            Check((await CPost($"api/characters/{hero}/restore", new { })).Status == HttpStatusCode.Conflict, "restoring a live character returns 409");
            var ck = await CPost($"api/characters/{hero}/kick", new { });
            Check(ck.Status == HttpStatusCode.Conflict && ck.Body.GetProperty("error").GetString() == "not_online", "kicking an offline character returns 409 not_online");

            // Currencies of an offline character's account, from the character page and the account page; items by mail.
            {
                var hd = await ReadJson(await Get(http, $"api/characters/{hero}", ct));
                var wallet = hd.GetProperty("wallet");
                var first = wallet[0];
                int ci = first.GetProperty("index").GetInt32();
                long had = first.GetProperty("amount").GetInt64();
                var give = await CPost($"api/characters/{hero}/currency", new { currency = ci.ToString(), add = 1234, note = "test gift" });
                var take = await CPost($"api/characters/{hero}/currency", new { currency = ci.ToString(), add = -234 });
                Check(wallet.GetArrayLength() >= 3 && give.Status == HttpStatusCode.OK && give.Body.GetProperty("amount").GetInt64() == had + 1234 && !give.Body.GetProperty("online").GetBoolean()
                      && take.Status == HttpStatusCode.OK && take.Body.GetProperty("amount").GetInt64() == had + 1000,
                    $"offline character: give 1234 then take 234 of currency #{ci} (the account's wallet lists {wallet.GetArrayLength()} currencies)");
                int accIdx = (await ReadJson(await Get(http, "api/accounts?q=" + Uri.EscapeDataString(player.Email), ct))).GetProperty("items")[0].GetProperty("index").GetInt32();
                var accD = await ReadJson(await Get(http, $"api/accounts/{accIdx}", ct));
                var accSet = await CPost($"api/accounts/{accIdx}/currency", new { currency = ci.ToString(), set = 50 });
                Check(accD.GetProperty("wallet").EnumerateArray().First(w => w.GetProperty("index").GetInt32() == ci).GetProperty("amount").GetInt64() == had + 1000
                      && accSet.Status == HttpStatusCode.OK && accSet.Body.GetProperty("amount").GetInt64() == 50
                      && (await ReadJson(await Get(http, $"api/characters/{hero}", ct))).GetProperty("wallet")[0].GetProperty("amount").GetInt64() == 50,
                    "the account page shows the same wallet and can set it (characters share the account's currencies)");
                Check((await CPost($"api/characters/{hero}/currency", new { currency = ci.ToString(), add = -51 })).Status == HttpStatusCode.BadRequest
                      && (await CPost($"api/characters/{hero}/currency", new { currency = ci.ToString(), add = 0 })).Status == HttpStatusCode.BadRequest
                      && (await CPost($"api/accounts/999999/currency", new { currency = ci.ToString(), add = 1 })).Status == HttpStatusCode.NotFound,
                    "taking more than the account has, giving 0, and an unknown account are refused");
                string sword = "Test Sword";
                var gift = await CPost("api/mail", new { to = "characters", characters = new[] { "Hero" }, sender = "系统", subject = "管理员赠送", message = "", gold = 0, items = new[] { new { item = sword, count = 1 } } });
                // The mail checks further down count the seeded mails: take this one away again.
                var mails = (await ReadJson(await Get(http, "api/userdata/mail?pageSize=100", ct))).GetProperty("items").EnumerateArray()
                    .Where(m => m.EnumerateObject().Any(f => f.Value.ValueKind == JsonValueKind.String && f.Value.GetString() == "管理员赠送")).ToList();
                bool removed = false;
                foreach (var m in mails)
                {
                    using var delMail = new HttpRequestMessage(HttpMethod.Delete, $"api/userdata/mail/{m.GetProperty("index").GetInt32()}");
                    delMail.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ct);
                    removed = (await http.SendAsync(delMail)).StatusCode == HttpStatusCode.NoContent;
                }
                Check(gift.Status == HttpStatusCode.OK && gift.Body.GetProperty("sent").GetInt32() == 1 && mails.Count == 1 && removed,
                    "give an item to an offline character by mail (the character page's 赠送物品); the mail is in the mail records");
            }
        }

        // Dashboard and server control (P1-6)
        Check((await http.GetAsync("api/dashboard")).StatusCode == HttpStatusCode.Unauthorized, "/api/dashboard requires login");
        Check((await http.PostAsync("api/server/stop", null)).StatusCode == HttpStatusCode.Unauthorized, "/api/server/stop requires login");
        string token = (await Login(http, admin.Email, admin.Password)).Token!;
        string usersDbPath = Path.Combine(server.Folder, "Database", "Users.db");

        var dash = await ReadJson(await Get(http, "api/dashboard", token));
        Check(dash.GetProperty("state").GetString() == "running" && dash.GetProperty("game").GetProperty("players").GetInt32() == 0, "dashboard reports a running world with 0 players");
        Check(dash.GetProperty("process").GetProperty("workingSetBytes").GetInt64() > 0 && dash.GetProperty("game").GetProperty("loopsPerSecond").ValueKind == JsonValueKind.Number, "dashboard carries process memory and loop figures");

        DateTime beforeSave = DateTime.UtcNow;
        await Task.Delay(50);
        var save = await Send(http, HttpMethod.Post, "api/server/save", token);
        Check(save.StatusCode == HttpStatusCode.Accepted, $"save now returns 202 (got {(int)save.StatusCode})");
        bool saved = await WaitUntil(async () =>
        {
            var g = (await ReadJson(await Get(http, "api/dashboard", token))).GetProperty("game");
            return !g.GetProperty("saving").GetBoolean() && g.GetProperty("lastSave").ValueKind == JsonValueKind.String;
        }, TimeSpan.FromSeconds(20));
        Check(saved && File.GetLastWriteTimeUtc(usersDbPath) > beforeSave, "save completes, dashboard shows the last save, Users.db rewritten");

        var gcResult = await Send(http, HttpMethod.Post, "api/server/gc", token);
        Check(gcResult.StatusCode == HttpStatusCode.OK && (await ReadJson(gcResult)).GetProperty("elapsedMs").GetInt64() >= 0, "memory collection returns timing and heap sizes");

        var startWhileRunning = await Send(http, HttpMethod.Post, "api/server/start", token);
        Check(startWhileRunning.StatusCode == HttpStatusCode.Conflict && (await ReadJson(startWhileRunning)).GetProperty("error").GetString() == "not_stopped", "start while running returns 409 not_stopped");

        var stop = await Send(http, HttpMethod.Post, "api/server/stop", token);
        Check(stop.StatusCode == HttpStatusCode.Accepted, $"stop returns 202 (got {(int)stop.StatusCode})");
        bool stopped = await WaitUntil(async () => (await ReadJson(await http.GetAsync("api/health"))).GetProperty("environment").GetString() == "stopped", TimeSpan.FromSeconds(30));
        Check(stopped, "world reaches the stopped state");
        Check(!server.HasExited, "process and web admin stay up while the world is stopped");
        // Note: MirDB rewrites Users.db only when user data changed since the last save, so the file time is not
        // a valid signal here. A change -> stop -> start -> still-there round trip is added with P1-8 (account edits).

        var stoppedDash = await ReadJson(await Get(http, "api/dashboard", token));
        Check(stoppedDash.GetProperty("state").GetString() == "stopped" && stoppedDash.GetProperty("game").ValueKind == JsonValueKind.Null, "dashboard reports stopped with no game figures");
        Check((await Send(http, HttpMethod.Post, "api/server/save", token)).StatusCode == HttpStatusCode.Conflict, "save while stopped returns 409");
        Check((await Send(http, HttpMethod.Post, "api/server/stop", token)).StatusCode == HttpStatusCode.Conflict, "stop while stopped returns 409");
        var loginWhileStopped = await Login(http, admin.Email, admin.Password);
        Check(loginWhileStopped.Status == HttpStatusCode.ServiceUnavailable && loginWhileStopped.Error == "server_stopped", "account login while stopped returns 503 server_stopped");
        Check((await Master(http, MasterPassword)).Status == HttpStatusCode.OK, "master login still works while stopped");
        Check((await Get(http, "api/auth/me", token)).StatusCode == HttpStatusCode.OK, "existing admin session stays valid while stopped");

        var restart = await Send(http, HttpMethod.Post, "api/server/start", token);
        Check(restart.StatusCode == HttpStatusCode.Accepted, $"start returns 202 (got {(int)restart.StatusCode})");
        bool runningAgain = await WaitUntil(async () => (await ReadJson(await http.GetAsync("api/health"))).GetProperty("environment").GetString() == "running", TimeSpan.FromSeconds(60));
        Check(runningAgain, "world runs again after start");
        Check((await Login(http, admin.Email, admin.Password)).Status == HttpStatusCode.OK, "account login works again after restart (data reloaded)");
        // Persistence: the account changes above survived stop (save) and start (reload from disk).
        Check((await Login(http, player.Email, NewPlayerPassword)).Status == HttpStatusCode.Unauthorized, "after restart: player is still not an admin (revoke persisted)");
        string rt = (await Login(http, admin.Email, admin.Password)).Token!;
        var persisted = await ReadJson(await Get(http, "api/accounts?q=" + Uri.EscapeDataString(player.Email), rt));
        var pRow = persisted.GetProperty("items")[0];
        Check(pRow.GetProperty("observer").GetBoolean() && pRow.GetProperty("chatBanned").GetBoolean() && !pRow.GetProperty("banned").GetBoolean(), "after restart: observer flag and chat ban persisted, ban stays lifted");
        await PostJson(http, $"api/accounts/{pRow.GetProperty("index").GetInt32()}/flags", rt, new { admin = true });
        Check((await Login(http, player.Email, NewPlayerPassword)).Status == HttpStatusCode.OK, "after restart: the reset password persisted");
        var heroAfter = (await ReadJson(await Get(http, "api/characters?q=Hero", rt))).GetProperty("items")[0];
        var ghostAfter = (await ReadJson(await Get(http, "api/characters?q=Ghost", rt))).GetProperty("items")[0];
        Check(heroAfter.GetProperty("level").GetInt32() == NewHeroLevel && !ghostAfter.GetProperty("deleted").GetBoolean(), "after restart: character level and restore persisted");

        // Logs (P1-7)
        Check((await http.GetAsync("api/logs/system")).StatusCode == HttpStatusCode.Unauthorized, "/api/logs/system requires login");
        var sys1 = await ReadJson(await Get(http, "api/logs/system?limit=1000", token));
        var sysTexts = sys1.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString() ?? "").ToList();
        Check(sysTexts.Any(t => t.Contains("Web admin started")) && sysTexts.Any(t => t.Contains("Environment stop requested")), "system log holds startup and web admin action lines");
        var firstEntry = sys1.GetProperty("entries")[0];
        Check(firstEntry.GetProperty("seq").GetInt64() > 0 && firstEntry.GetProperty("time").GetDateTime().Kind != DateTimeKind.Unspecified, "log entries carry a sequence and a zoned timestamp");
        long sysLast = sys1.GetProperty("last").GetInt64();
        var caughtUp = await ReadJson(await Get(http, $"api/logs/system?after={sysLast}", token));
        Check(caughtUp.GetProperty("entries").GetArrayLength() == 0 && caughtUp.GetProperty("last").GetInt64() == sysLast, "polling after the last sequence returns nothing new");
        await Master(http, MasterPassword); // writes "[Web Admin] Master login, ..." (admin2 is locked out earlier)
        var newer = await ReadJson(await Get(http, $"api/logs/system?after={sysLast}", token));
        var newerTexts = newer.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString() ?? "").ToList();
        Check(newerTexts.Any(t => t.Contains("[Web Admin] Master login")) && newer.GetProperty("last").GetInt64() > sysLast, "new lines appear on the next poll");
        var limited = await ReadJson(await Get(http, "api/logs/system?limit=2", token));
        Check(limited.GetProperty("entries").GetArrayLength() == 2 && limited.GetProperty("entries")[1].GetProperty("seq").GetInt64() == limited.GetProperty("last").GetInt64(), "limit returns the newest lines");
        var chat = await Get(http, "api/logs/chat", token);
        Check(chat.StatusCode == HttpStatusCode.OK && (await ReadJson(chat)).GetProperty("entries").ValueKind == JsonValueKind.Array, "chat log endpoint answers (empty without players)");
        Check((await Get(http, "api/logs/system?after=abc", token)).StatusCode == HttpStatusCode.BadRequest, "malformed ?after is rejected with 400");

        // Settings (P1-11)
        Check((await http.GetAsync("api/config")).StatusCode == HttpStatusCode.Unauthorized, "/api/config requires login");
        var cfg = await ReadJson(await Get(http, "api/config", token));
        JsonElement CfgField(JsonElement doc, string name) => doc.GetProperty("sections").EnumerateArray()
            .SelectMany(sec => sec.GetProperty("fields").EnumerateArray()).First(f => f.GetProperty("name").GetString() == name);
        int sectionCount = cfg.GetProperty("sections").GetArrayLength();
        int fieldCount = cfg.GetProperty("sections").EnumerateArray().Sum(sec => sec.GetProperty("fields").GetArrayLength());
        Check(sectionCount == 18 && fieldCount >= 125, $"settings list every section and field ({sectionCount} sections, {fieldCount} fields)");
        {
            // The settings page shows each section and field by its Chinese name (ClientData and Patch once showed in English).
            string i18nJs = File.ReadAllText(Path.Combine(serverCoreDir, "wwwroot", "js", "i18n.js"));
            string zh = i18nJs[..i18nJs.IndexOf("\n    en: {", StringComparison.Ordinal)];
            var untranslated = cfg.GetProperty("sections").EnumerateArray()
                .SelectMany(sec => sec.GetProperty("fields").EnumerateArray().Select(f => "cfg." + f.GetProperty("name").GetString())
                    .Prepend("cfgs." + sec.GetProperty("name").GetString()))
                .Where(k => !zh.Contains("'" + k + "':")).ToList();
            Check(untranslated.Count == 0, $"every settings section and field has a Chinese name{(untranslated.Count > 0 ? " — missing: " + string.Join(", ", untranslated.Take(10)) : "")}");
            // English pages: no Chinese the server made up (GM level names), no setting name shown twice (name = Server.ini key).
            string gmJs = File.ReadAllText(Path.Combine(serverCoreDir, "wwwroot", "js", "pages", "gm.js"));
            string cfgJs = File.ReadAllText(Path.Combine(serverCoreDir, "wwwroot", "js", "pages", "config.js"));
            Check(!gmJs.Contains(".levelName") && gmJs.Contains("'acc.gm.'"), "GM page: level names come from the page's language (the server's are Chinese only)");
            Check(cfgJs.Contains("if (shown !== f.name)"), "settings page: the Server.ini key is shown under the name only when they differ (not twice in English)");
        }
        Check(CfgField(cfg, "WebAdminPort").GetProperty("value").GetInt32() == server.WebPort && CfgField(cfg, "WebAdminPort").GetProperty("restart").GetString() == "process",
            "settings show current values and which need a process restart");
        var mpField = CfgField(cfg, "MasterPassword");
        Check(mpField.GetProperty("value").ValueKind == JsonValueKind.Null && mpField.GetProperty("set").GetBoolean() && !cfg.GetRawText().Contains(MasterPassword),
            "secrets are never returned, only whether they are set");
        Check(CfgField(cfg, "EncryptionEnabled").GetProperty("readOnly").GetBoolean() && CfgField(cfg, "IPAddress").GetProperty("restart").GetString() == "world",
            "encryption is read-only here; network address needs a world restart");
        Check(CfgField(cfg, "MaxViewRange").GetProperty("value").GetInt32() == 40 && CfgField(cfg, "MaxActionRange").GetProperty("value").GetInt32() == 18,
            "view range 40 (what players see) and action range 18 (monster AI, boss skills, group EXP, NPCs) are separate settings");
        Check(CfgField(cfg, "ShoutDelay").GetProperty("value").GetString() == "00:00:10" && CfgField(cfg, "ReleaseDate").GetProperty("value").GetString() == "2017-12-22T18:00:00",
            "durations and dates use invariant formats");

        async Task<HttpResponseMessage> PutConfig(string tk, object values)
        {
            var request = new HttpRequestMessage(HttpMethod.Put, "api/config") { Content = JsonContent.Create(new { values }) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tk);
            return await http.SendAsync(request);
        }
        async Task<bool> Rejected(object values, string field)
        {
            var r = await PutConfig(token, values);
            return r.StatusCode == HttpStatusCode.BadRequest && (await ReadJson(r)).GetProperty("fields").TryGetProperty(field, out _);
        }
        Check(await Rejected(new Dictionary<string, object> { ["ExperienceRate"] = "lots" }, "ExperienceRate"), "a number given as text is rejected");
        Check(await Rejected(new Dictionary<string, object> { ["NoSuchSetting"] = 1 }, "NoSuchSetting"), "an unknown setting is rejected");
        Check(await Rejected(new Dictionary<string, object> { ["MaxLevel"] = 0 }, "MaxLevel"), "MaxLevel 0 is rejected");
        Check(await Rejected(new Dictionary<string, object> { ["Port"] = 0 }, "Port") && await Rejected(new Dictionary<string, object> { ["Port"] = 70000 }, "Port"), "ports outside 1-65535 are rejected");
        Check(await Rejected(new Dictionary<string, object> { ["IPAddress"] = "not-an-ip" }, "IPAddress"), "a bad IP address is rejected");
        Check(await Rejected(new Dictionary<string, object> { ["ShoutDelay"] = "soon" }, "ShoutDelay") && await Rejected(new Dictionary<string, object> { ["DBSaveDelay"] = "00:00:01" }, "DBSaveDelay"),
            "bad or too short durations are rejected");
        Check(await Rejected(new Dictionary<string, object> { ["StarterGuildName"] = "a\r\n[System]\r\nMasterPassword=x" }, "StarterGuildName"), "line breaks are rejected (no INI injection)");
        Check(await Rejected(new Dictionary<string, object> { ["EncryptionEnabled"] = true }, "EncryptionEnabled"), "encryption cannot be switched here");
        Check(await Rejected(new Dictionary<string, object> { ["FishPointSuccessRewardMin"] = 9, ["FishPointSuccessRewardMax"] = 3 }, "FishPointSuccessRewardMin"), "min above max is rejected");
        Check(await Rejected(new Dictionary<string, object> { ["MasterPassword"] = "short" }, "MasterPassword"), "a short master password is rejected");
        Check(await Rejected(new Dictionary<string, object> { ["ExperienceRate"] = 50, ["MaxLevel"] = 0 }, "MaxLevel")
              && CfgField(await ReadJson(await Get(http, "api/config", token)), "ExperienceRate").GetProperty("value").GetInt32() == 0,
            "one bad value rejects the whole change (nothing applied)");

        var cfgSaved = await PutConfig(token, new Dictionary<string, object>
            { ["ExperienceRate"] = 50, ["ShoutDelay"] = "00:00:30", ["AllowNewAccount"] = false, ["ReleaseDate"] = "2020-01-02T03:04:05", ["MaxCurse"] = -5 });
        var savedBody = await ReadJson(cfgSaved);
        Check(cfgSaved.StatusCode == HttpStatusCode.OK && savedBody.GetProperty("changed").GetArrayLength() == 5 && savedBody.GetProperty("restart").ValueKind == JsonValueKind.Null,
            "valid values are applied (5 changed, no restart needed)");
        var cfg2 = await ReadJson(await Get(http, "api/config", token));
        Check(CfgField(cfg2, "ExperienceRate").GetProperty("value").GetInt32() == 50 && CfgField(cfg2, "ShoutDelay").GetProperty("value").GetString() == "00:00:30"
              && !CfgField(cfg2, "AllowNewAccount").GetProperty("value").GetBoolean() && CfgField(cfg2, "ReleaseDate").GetProperty("value").GetString() == "2020-01-02T03:04:05",
            "the new values are live");
        string iniNow = File.ReadAllText(Path.Combine(server.Folder, "Server.ini"));
        Check(iniNow.Contains("ExperienceRate=50") && iniNow.Contains("AllowNewAccount=False") && iniNow.Contains("MaxCurse=-5"), "Server.ini is written at once");
        var same = await ReadJson(await PutConfig(token, new Dictionary<string, object> { ["ExperienceRate"] = 50 }));
        Check(same.GetProperty("changed").GetArrayLength() == 0, "saving an unchanged value changes nothing");
        var world = await ReadJson(await PutConfig(token, new Dictionary<string, object> { ["StarterGuildName"] = "Newbies" }));
        Check(world.GetProperty("restart").GetString() == "world", "changing a start-up setting reports that a world restart is needed");
        var proc = await ReadJson(await PutConfig(token, new Dictionary<string, object> { ["WebAdminBindAddress"] = "0.0.0.0" }));
        Check(proc.GetProperty("restart").GetString() == "process", "changing the web admin address reports that a process restart is needed");
        await PutConfig(token, new Dictionary<string, object> { ["WebAdminBindAddress"] = "127.0.0.1", ["AllowNewAccount"] = true });

        // Fork settings (P2-10): off by default (upstream behaviour), checked values.
        Check(CfgField(cfg, "ConnectionLimit").GetProperty("value").GetInt32() == 0 && CfgField(cfg, "PetChaseRange").GetProperty("value").GetInt32() == 0
              && CfgField(cfg, "MinCommonPotionDropPrice").GetProperty("value").GetInt32() == 0 && CfgField(cfg, "MineOrePurityMax").GetProperty("value").GetInt32() == 0
              && CfgField(cfg, "WeaponResetCoolDown").GetProperty("value").GetString() == "14.00:00:00",
            "the fork's settings default to upstream behaviour (off; weapon reset cooldown 14 days)");
        Check(await Rejected(new Dictionary<string, object> { ["PetChaseRange"] = -1 }, "PetChaseRange") && await Rejected(new Dictionary<string, object> { ["ConnectionLimit"] = -5 }, "ConnectionLimit"),
            "negative limits are rejected");
        Check(await Rejected(new Dictionary<string, object> { ["MineOrePurityMin"] = 40, ["MineOrePurityMax"] = 30 }, "MineOrePurityMin"), "ore purity min above max is rejected");
        var forkOk = await PutConfig(token, new Dictionary<string, object> { ["MineOrePurityMin"] = 25, ["MineOrePurityMax"] = 45, ["WeaponResetCoolDown"] = "1.00:00:00" });
        Check(forkOk.StatusCode == HttpStatusCode.OK && (await ReadJson(forkOk)).GetProperty("restart").ValueKind == JsonValueKind.Null, "the fork's settings apply without a restart");
        await PutConfig(token, new Dictionary<string, object> { ["MineOrePurityMin"] = 0, ["MineOrePurityMax"] = 0, ["WeaponResetCoolDown"] = "14.00:00:00" });

        // Ranking limit and user backup interval (P2-10).
        Check(CfgField(cfg, "RankingTopLimit").GetProperty("value").GetInt32() == 0 && CfgField(cfg, "UserBackupIntervalMinutes").GetProperty("value").GetInt32() == 60,
            "ranking limit off and Users.db backups every 60 minutes by default (upstream)");
        Check(CfgField(cfg, "ItemSummonedMonsterLifetime").GetProperty("value").GetString() == "00:00:00", "item-summoned bosses never expire by default (upstream)");
        Check(CfgField(cfg, "WeaponRefineCap").GetProperty("value").GetInt32() == 0 && CfgField(cfg, "WeaponRefineCapRarityStep").GetProperty("value").GetInt32() == 3,
              "weapons have no level cap by quality by default (upstream)");
        Check(await Rejected(new Dictionary<string, object> { ["WeaponRefineCap"] = -1 }, "WeaponRefineCap"), "a negative weapon cap is rejected");
        Check(CfgField(cfg, "UnloadIdleMapsMinutes").GetProperty("value").GetInt32() == 0, "idle maps are not unloaded by default (upstream)");
        Check(await Rejected(new Dictionary<string, object> { ["UnloadIdleMapsMinutes"] = -1 }, "UnloadIdleMapsMinutes"), "a negative idle map time is rejected");
        Check(CfgField(cfg, "DropMinArmourLevel").GetProperty("value").GetInt32() == 0 && CfgField(cfg, "DropMinWeaponLevel").GetProperty("value").GetInt32() == 0
              && CfgField(cfg, "DropCommonPlainItems").GetProperty("value").GetBoolean(), "drop filters are off by default (upstream drops everything)");
        Check(await Rejected(new Dictionary<string, object> { ["DropMinWeaponLevel"] = -3 }, "DropMinWeaponLevel"), "a negative drop level filter is rejected");
        var dropOk = await PutConfig(token, new Dictionary<string, object> { ["DropMinArmourLevel"] = 20, ["DropCommonPlainItems"] = false });
        Check(dropOk.StatusCode == HttpStatusCode.OK && (await ReadJson(dropOk)).GetProperty("restart").ValueKind == JsonValueKind.Null, "drop filters apply without a restart");
        await PutConfig(token, new Dictionary<string, object> { ["DropMinArmourLevel"] = 0, ["DropCommonPlainItems"] = true });
        // The fork's two hard-coded drop changes, as settings that default to upstream.
        Check(CfgField(cfg, "DropCommonPoisonsAmuletsTorches").GetProperty("value").GetBoolean() && CfgField(cfg, "BossDropRateLevel").GetProperty("value").GetInt32() == 0
              && CfgField(cfg, "BossDropRate").GetProperty("value").GetInt32() == 0, "common poisons/amulets/torches drop and bosses use the base drop rate by default (upstream)");
        Check(await Rejected(new Dictionary<string, object> { ["BossDropRateLevel"] = -1 }, "BossDropRateLevel") && await Rejected(new Dictionary<string, object> { ["BossDropRate"] = -101 }, "BossDropRate"),
            "a negative boss level and a boss drop rate below -100% are rejected");
        Check(await Rejected(new Dictionary<string, object> { ["MaxViewRange"] = 0 }, "MaxViewRange") && await Rejected(new Dictionary<string, object> { ["MaxActionRange"] = 0 }, "MaxActionRange"),
            "view and action ranges must be at least 1 cell");
        var forkDrops = await PutConfig(token, new Dictionary<string, object> { ["DropCommonPoisonsAmuletsTorches"] = false, ["BossDropRateLevel"] = 250, ["BossDropRate"] = 50 });
        Check(forkDrops.StatusCode == HttpStatusCode.OK && (await ReadJson(forkDrops)).GetProperty("restart").ValueKind == JsonValueKind.Null, "the fork's drop settings apply without a restart");
        await PutConfig(token, new Dictionary<string, object> { ["DropCommonPoisonsAmuletsTorches"] = true, ["BossDropRateLevel"] = 0, ["BossDropRate"] = 0 });
        {
            // What the filters cover (the same code Drop uses).
        {
            // Blessing oil: per-level success and curse tables, and no curse below a luck level; empty tables keep the old formula.
            string oldLuck = Server.Envir.Config.LuckChances, oldCurse = Server.Envir.Config.CurseChances; int oldFrom = Server.Envir.Config.CurseFromLuck;
            try
            {
                Func<int, int> low = n => 0, high = n => n - 1; // always the luckiest / unluckiest roll
                bool old = Server.Models.PlayerObject.BlessingOilOutcome(0, high) == 1 && Server.Models.PlayerObject.BlessingOilOutcome(3, low) == -1
                           && Server.Models.PlayerObject.BlessingOilOutcome(3, high) == 0;
                Server.Envir.Config.LuckChances = "100, 50,30%,x,10";
                Server.Envir.Config.CurseChances = "0,0,0,5";
                Server.Envir.Config.CurseFromLuck = 2;
                var table = Server.Models.PlayerObject.ParseChances(Server.Envir.Config.LuckChances);
                Func<int, int> roll49 = n => n == 100 ? 49 : 0, roll29 = n => n == 100 ? 29 : 0, roll4 = n => n == 100 ? 4 : 99;
                bool levels = table.Count == 4 && Server.Models.PlayerObject.BlessingOilOutcome(1, roll49) == 1 && Server.Models.PlayerObject.BlessingOilOutcome(2, roll29) == 1
                              && Server.Models.PlayerObject.BlessingOilOutcome(2, n => n == 100 ? 30 : 0) == 0
                              && Server.Models.PlayerObject.BlessingOilOutcome(9, n => 9) == 1;  // past the end: the last value (10%)
                bool curse = Server.Models.PlayerObject.BlessingOilOutcome(1, low) == 1      // below CurseFromLuck: never cursed
                             && Server.Models.PlayerObject.BlessingOilOutcome(2, low) != -1   // level 2: 0% curse
                             && Server.Models.PlayerObject.BlessingOilOutcome(3, roll4) == -1 // level 3: 5% curse, a 4 is a curse
                             && Server.Models.PlayerObject.BlessingOilOutcome(-10, low) != -1; // at MaxCurse: no lower
                Check(old && levels && curse, $"blessing oil: the old formula without tables; per-level success and curse %, no curse below the set luck ({old} {levels} {curse})");
            }
            finally { Server.Envir.Config.LuckChances = oldLuck; Server.Envir.Config.CurseChances = oldCurse; Server.Envir.Config.CurseFromLuck = oldFrom; }

            // P6-14: patrol points: at most eight, bad and outside-the-map points and repeats next to each other dropped.
            var pts = Server.Models.PlayerObject.ParsePatrol("10,10;10,10; 20 , 30;x,5;0,4;999,5;1,2;3,4;5,6;7,8;9,9;11,11;13,13", 500, 500);
            Check(pts.Count == 8 && pts[0] == new System.Drawing.Point(10, 10) && pts[1] == new System.Drawing.Point(20, 30) && pts[2] == new System.Drawing.Point(1, 2)
                  && Server.Models.PlayerObject.PatrolText(pts).StartsWith("10,10;20,30;1,2") && Server.Models.PlayerObject.ParsePatrol(null).Count == 0,
                  $"auto-hunt patrol points are read safely ({Server.Models.PlayerObject.PatrolText(pts)})");
        }
            bool Common(ItemType t) => Server.Models.MonsterObject.IsCommonPoisonAmuletTorch(t, Rarity.Common);
            bool covers = Common(ItemType.Poison) && Common(ItemType.Amulet) && Common(ItemType.Torch) && !Common(ItemType.Weapon) && !Common(ItemType.Consumable)
                && !Server.Models.MonsterObject.IsCommonPoisonAmuletTorch(ItemType.Amulet, Rarity.Superior);
            Check(covers, "the filter takes common poisons, amulets and torches only (not other types, not better qualities)");
            int savedLevel = Server.Envir.Config.BossDropRateLevel;
            Server.Envir.Config.BossDropRateLevel = 0;
            bool off = !Server.Models.MonsterObject.UsesBossDropRate(true, 250);
            Server.Envir.Config.BossDropRateLevel = 250;
            bool on = Server.Models.MonsterObject.UsesBossDropRate(true, 250) && Server.Models.MonsterObject.UsesBossDropRate(true, 260)
                && !Server.Models.MonsterObject.UsesBossDropRate(true, 120) && !Server.Models.MonsterObject.UsesBossDropRate(false, 250);
            Server.Envir.Config.BossDropRateLevel = savedLevel;
            Check(off && on, "the boss drop rate applies only when set, only to bosses at or above the level (not normal monsters)");
        }
        Check(await Rejected(new Dictionary<string, object> { ["UserBackupIntervalMinutes"] = 0 }, "UserBackupIntervalMinutes") && await Rejected(new Dictionary<string, object> { ["RankingTopLimit"] = -1 }, "RankingTopLimit"),
            "a backup interval of 0 and a negative ranking limit are rejected");

        // Weapon refine settings (P2-7): defaults are upstream's hard-coded values.
        Check(CfgField(cfg, "WeaponRefineMaxChanceBase").GetProperty("value").GetInt32() == 90 && CfgField(cfg, "WeaponRefineChanceBase").GetProperty("value").GetInt32() == 60
              && CfgField(cfg, "WeaponRefineChancePerLevel").GetProperty("value").GetInt32() == 5 && CfgField(cfg, "WeaponResetKeepStats").GetProperty("value").GetBoolean()
              && CfgField(cfg, "WeaponResetWait").GetProperty("value").GetString() == "1.00:00:00",
            "weapon refine settings default to upstream's values (90 / 60 / 5 per level, keep a fifth, reset takes 1 day)");
        Check(await Rejected(new Dictionary<string, object> { ["WeaponRefineChancePerLevel"] = -1 }, "WeaponRefineChancePerLevel"), "a negative refine chance setting is rejected");
        var refineOk = await PutConfig(token, new Dictionary<string, object> { ["WeaponRefineChancePerLevel"] = 4, ["WeaponResetKeepStats"] = false, ["WeaponResetWait"] = "1.00:00:00" });
        Check(refineOk.StatusCode == HttpStatusCode.OK && (await ReadJson(refineOk)).GetProperty("restart").ValueKind == JsonValueKind.Null, "weapon refine settings apply without a restart");
        await PutConfig(token, new Dictionary<string, object> { ["WeaponRefineChancePerLevel"] = 5, ["WeaponResetKeepStats"] = true });

        // Webhook notifications (P2-9), to a receiver on this machine
        {
            await using var hook = await HookReceiver.StartAsync();
            Check(CfgField(cfg, "WebHookEnabled").GetProperty("value").GetBoolean() == false, "webhook notifications are off by default");
            Check(await Rejected(new Dictionary<string, object> { ["WebHookInterval"] = "00:00:05" }, "WebHookInterval"), "a webhook interval under 10 seconds is rejected");
            var hookOn = await PutConfig(token, new Dictionary<string, object>
                { ["WebHookEnabled"] = true, ["WebHookUrl"] = hook.Url, ["WebHookInterval"] = "00:00:10", ["WebHookLowThreshold"] = 1 });
            Check(hookOn.StatusCode == HttpStatusCode.OK && (await ReadJson(hookOn)).GetProperty("restart").ValueKind == JsonValueKind.Null, "webhook settings apply without a restart");
            var urlField = CfgField(await ReadJson(await Get(http, "api/config", token)), "WebHookUrl");
            Check(urlField.GetProperty("secret").GetBoolean() && urlField.GetProperty("value").ValueKind == JsonValueKind.Null && urlField.GetProperty("set").GetBoolean(),
                "the webhook URL is treated as a secret (it can hold a token): reported as set, never returned");

            await Login(http, "nobody@test.local", "Whatever1");
            await Login(http, admin.Email, "WrongPass1");
            await Login(http, player.Email, player.Password); // reset earlier in this run: now a wrong password
            await Login(http, banned.Email, banned.Password);
            await Login(http, inactive.Email, inactive.Password);
            await Login(http, admin.Email, admin.Password);
            await Master(http, "wrong-master-password");
            await Master(http, MasterPassword);
            Check(await WaitUntil(() => Task.FromResult(hook.Events.Count(e => e.Type.StartsWith("admin_login")) >= 8), TimeSpan.FromSeconds(10)), $"every admin login attempt is posted ({hook.Events.Count} events)");
            string Reason(string email) => hook.Events.FirstOrDefault(e => e.Type == "admin_login_fail" && e.Json.GetProperty("email").GetString() == email)?.Json.GetProperty("failReason").GetString() ?? "(none)";
            Check(Reason("nobody@test.local") == "account_not_found" && Reason(player.Email) == "password_error" && Reason(banned.Email) == "account_banned"
                  && Reason(inactive.Email) == "insufficient_permission" && Reason("<master>") == "password_error"
                  && hook.Events.Any(e => e.Type == "admin_login_fail" && e.Json.GetProperty("email").GetString() == admin.Email && e.Json.GetProperty("failReason").GetString() == "password_error"),
                $"failed logins carry the fork's reasons (unknown {Reason("nobody@test.local")}, old password {Reason(player.Email)}, banned {Reason(banned.Email)}, inactive {Reason(inactive.Email)})");
            Check(hook.Events.Any(e => e.Type == "admin_login_success" && e.Json.GetProperty("email").GetString() == admin.Email && e.Json.GetProperty("ip").GetString() == "127.0.0.1")
                  && hook.Events.Any(e => e.Type == "admin_login_success" && e.Json.GetProperty("email").GetString() == "<master>"),
                "successful logins are posted with the login name and IP (master shown as <master>)");
            Check(hook.Events.All(e => e.ContentType.StartsWith("application/json") && e.Json.TryGetProperty("timestamp", out _))
                  && !hook.Events.Any(e => e.Body.Contains(admin.Password) || e.Body.Contains("WrongPass1") || e.Body.Contains(MasterPassword) || e.Body.Contains("wrong-master-password") || e.Body.Contains(player.Password)),
                "events are JSON with a timestamp and never contain a password");
            Check((await Login(http, admin.Email, admin.Password)).Status == HttpStatusCode.OK && (await Login(http, "nobody@test.local", "Whatever1")).Error == "invalid_credentials",
                "login answers are unchanged (the reason goes only to the webhook)");

            // 0 players online, low threshold 1: one crossing, then only the periodic count.
            Check(await WaitUntil(() => Task.FromResult(hook.Events.Count(e => e.Type == "online_count_periodic") >= 2), TimeSpan.FromSeconds(35)),
                "the online count is posted every interval (a shorter interval applies at once)");
            var periodic = hook.Events.Where(e => e.Type == "online_count_periodic").ToList();
            var low = hook.Events.Where(e => e.Type == "online_threshold_low").ToList();
            Check(periodic.All(e => e.Json.GetProperty("onlineCount").GetInt32() == 0) && (periodic[1].At - periodic[0].At).TotalSeconds is > 7 and < 16,
                $"periodic events carry the online count, about 10 s apart ({(periodic[1].At - periodic[0].At).TotalSeconds:0.0} s)");
            Check(low.Count == 1 && low[0].Json.GetProperty("currentCount").GetInt32() == 0 && low[0].Json.GetProperty("threshold").GetInt32() == 1 && low[0].Json.GetProperty("direction").GetString() == "down",
                $"falling below the low threshold is posted once, not on every sample ({low.Count})");
            Check(!hook.Events.Any(e => e.Type == "online_threshold_high"), "no high-threshold event while it is 0 (off)");

            hook.Status = 500;
            int sentBefore = (await ReadJson(await Get(http, "api/dashboard", token))).GetProperty("game").GetProperty("webHook").GetProperty("sent").GetInt32();
            await Login(http, admin.Email, admin.Password);
            Check(await WaitUntil(async () => (await ReadJson(await Get(http, "api/dashboard", token))).GetProperty("game").GetProperty("webHook").GetProperty("failed").GetInt32() >= 1, TimeSpan.FromSeconds(10)),
                "a receiver error is counted as failed on the dashboard");
            Check(sentBefore >= 10 && (await Login(http, admin.Email, admin.Password)).Status == HttpStatusCode.OK, $"a failing receiver does not affect logins ({sentBefore} sent before)");
            hook.Status = 200;

            await PutConfig(token, new Dictionary<string, object> { ["WebHookEnabled"] = false });
            await Task.Delay(1500); // a send already on its way when the switch went off may still land
            int before = hook.Events.Count;
            await Login(http, admin.Email, admin.Password);
            await Login(http, "nobody@test.local", "Whatever1");
            await Task.Delay(1500);
            Check(hook.Events.Count == before, "with the switch off nothing is sent");
            await PutConfig(token, new Dictionary<string, object> { ["WebHookUrl"] = "", ["WebHookInterval"] = "00:05:00", ["WebHookLowThreshold"] = 0 });
        }

        // master password: other master sessions end; master cannot lock itself out
        string mt = (await Master(http, MasterPassword)).Token!;
        Check(await Rejected2(mt), "a master session cannot turn off master password login");
        async Task<bool> Rejected2(string tk)
        {
            var r = await PutConfig(tk, new Dictionary<string, object> { ["WebAdminAllowMasterPassword"] = false });
            return r.StatusCode == HttpStatusCode.BadRequest;
        }
        const string NewMaster = "Another-Master-Password-77";
        Check((await PutConfig(token, new Dictionary<string, object> { ["MasterPassword"] = NewMaster })).StatusCode == HttpStatusCode.OK, "admin changes the master password");
        Check((await Get(http, "api/config", mt)).StatusCode == HttpStatusCode.Unauthorized, "existing master sessions are signed out");
        Check((await Master(http, MasterPassword)).Status == HttpStatusCode.Unauthorized && (await Master(http, NewMaster)).Status == HttpStatusCode.OK,
            "old master password refused, new one accepted");
        Check(File.ReadAllText(Path.Combine(server.Folder, "Server.ini")).Contains("MasterPassword=" + NewMaster), "new master password saved to Server.ini");
        await PutConfig(token, new Dictionary<string, object> { ["MasterPassword"] = MasterPassword });
        var cfgLog = await ReadJson(await Get(http, "api/logs/system?limit=200", token));
        var cfgLines = cfgLog.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString() ?? "").Where(l => l.Contains("Settings changed")).ToList();
        Check(cfgLines.Any(l => l.Contains("Rates.ExperienceRate=50")) && cfgLines.Any(l => l.Contains("System.MasterPassword=(secret)")) && !cfgLines.Any(l => l.Contains(NewMaster)),
            "settings changes are logged, secrets masked");

        // User data (P1-12): the seeder gives every account with characters one record of each kind.
        Check((await http.GetAsync("api/userdata/mail")).StatusCode == HttpStatusCode.Unauthorized, "/api/userdata requires login");
        foreach (string kind in new[] { "mail", "drops", "conquest", "payments", "sales" })
        {
            var list = await ReadJson(await Get(http, $"api/userdata/{kind}", token));
            Check(list.GetProperty("total").GetInt32() == 2 && list.GetProperty("items").GetArrayLength() == 2 && list.GetProperty("columns").GetArrayLength() >= 4,
                $"{kind}: lists both seeded records with column metadata");
        }
        Check((await Get(http, "api/userdata/nothing", token)).StatusCode == HttpStatusCode.NotFound, "unknown record kind returns 404");

        // P5-18 market sale prices: the seeded potion's record (4 sales, last 300, recent 300 and 200), search, clear.
        {
            var hist = await ReadJson(await Get(http, "api/market/history", token));
            var potionRow = hist.GetProperty("items").EnumerateArray().FirstOrDefault(h => h.GetProperty("item").GetString() == "Test Potion");
            Check(potionRow.ValueKind == JsonValueKind.Object && potionRow.GetProperty("sales").GetInt64() == 4 && potionRow.GetProperty("lastPrice").GetInt32() == 300
                  && potionRow.GetProperty("average").GetInt64() == 250 && potionRow.GetProperty("recent").GetArrayLength() == 2,
                "market sale prices: the potion's sales, last price, average of the recent prices (as buyers see it)");
            Check((await ReadJson(await Get(http, "api/market/history?q=Sword", token))).GetProperty("matched").GetInt32() == 0
                  && (await ReadJson(await Get(http, "api/market/history?q=potion", token))).GetProperty("matched").GetInt32() == 1, "sale prices can be searched by item name");
            if (potionRow.ValueKind == JsonValueKind.Object)
            {
                int hi = potionRow.GetProperty("index").GetInt32();
                var cleared = await http.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"api/market/history/{hi}/reset") { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) } });
                var after = await ReadJson(await Get(http, "api/market/history", token));
                var gone = await http.SendAsync(new HttpRequestMessage(HttpMethod.Post, "api/market/history/999999/reset") { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) } });
                Check(cleared.StatusCode == HttpStatusCode.OK && after.GetProperty("matched").GetInt32() == 0 && gone.StatusCode == HttpStatusCode.NotFound,
                    "clearing an item's sale prices empties its record; an unknown record is 404");
            }
        }
        var heroMail = await ReadJson(await Get(http, "api/userdata/mail?q=" + Uri.EscapeDataString(player.Email), token));
        Check(heroMail.GetProperty("matched").GetInt32() == 1 && heroMail.GetProperty("items")[0].GetProperty("account").GetProperty("name").GetString() == player.Email,
            "search matches the account e-mail");
        Check((await ReadJson(await Get(http, "api/userdata/mail?q=Welcome%20Hero", token))).GetProperty("matched").GetInt32() == 1, "search matches the subject");
        int mailIndex = heroMail.GetProperty("items")[0].GetProperty("index").GetInt32();
        var mailDetail = await ReadJson(await Get(http, $"api/userdata/mail/{mailIndex}", token));
        Check(mailDetail.GetProperty("message").GetString() == "Test mail body" && mailDetail.GetProperty("items")[0].GetProperty("name").GetString() == "Test Potion"
              && mailDetail.GetProperty("items")[0].GetProperty("count").GetInt32() == 7, "mail details show the body and attached items");
        Check((await Get(http, "api/userdata/mail/999999", token)).StatusCode == HttpStatusCode.NotFound, "missing mail returns 404");
        var pay = await ReadJson(await Get(http, "api/userdata/payments?q=TEST-Hero", token));
        var payDetail = await ReadJson(await Get(http, $"api/userdata/payments/{pay.GetProperty("items")[0].GetProperty("index").GetInt32()}", token));
        Check(pay.GetProperty("items")[0].GetProperty("gameGold").GetInt64() == 1000 && payDetail.GetProperty("raw").GetString() == "raw=test", "payment row and raw message");
        var conquest = await ReadJson(await Get(http, "api/userdata/conquest?q=Hero", token));
        Check(conquest.GetProperty("items")[0].GetProperty("character").GetProperty("index").GetInt32() > 0 && conquest.GetProperty("items")[0].GetProperty("pvpKills").GetInt32() == 4
              && conquest.GetProperty("items")[0].GetProperty("class").GetString() == "Warrior"
              && (await ReadJson(await Get(http, "api/userdata/conquest?q=Twin", token))).GetProperty("items")[0].GetProperty("class").GetString() == "Assassin",
            "conquest stats link to the character");
        var npcValues = await Get(http, "api/userdata/npcvalues", token);
        Check(npcValues.StatusCode == HttpStatusCode.OK && (await ReadJson(npcValues)).GetProperty("columns").GetArrayLength() == 3, "NPC script values are listed (read-only)");
        var byCount = await ReadJson(await Get(http, "api/userdata/sales?sort=account&desc=false", token));
        var names = byCount.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("account").GetProperty("name").GetString()).ToList();
        Check(names.SequenceEqual(names.OrderBy(n => n)) && byCount.GetProperty("sort").GetString() == "account", "sorting by a column works");
        var udPaged = await ReadJson(await Get(http, "api/userdata/drops?pageSize=1&page=2", token));
        Check(udPaged.GetProperty("items").GetArrayLength() == 1 && udPaged.GetProperty("page").GetInt32() == 2, "paging works");

        // P1-25: records are editable and deletable.
        async Task<HttpResponseMessage> UdSend(HttpMethod method, string path, object? body = null)
        {
            var request = new HttpRequestMessage(method, path);
            if (body != null) request.Content = JsonContent.Create(body);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await http.SendAsync(request);
        }
        var dropRow = (await ReadJson(await Get(http, "api/userdata/drops?q=" + Uri.EscapeDataString(player.Email), token))).GetProperty("items")[0];
        int dropIdx = dropRow.GetProperty("index").GetInt32();
        var dropFields = await ReadJson(await Get(http, $"api/userdata/drops/{dropIdx}/fields", token));
        Check(dropFields.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("key").GetString()).SequenceEqual(new[] { "progress", "dropCount" }), "drops: editable fields are listed");
        var dropPut = await UdSend(HttpMethod.Put, $"api/userdata/drops/{dropIdx}", new { progress = 0.75m, dropCount = 9 });
        var dropAfter = (await ReadJson(await Get(http, "api/userdata/drops?q=" + Uri.EscapeDataString(player.Email), token))).GetProperty("items")[0];
        Check(dropPut.StatusCode == HttpStatusCode.OK && dropAfter.GetProperty("dropCount").GetInt64() == 9 && dropAfter.GetProperty("progress").GetDecimal() == 0.75m, "drops: progress and count edited");
        var dropBad = await UdSend(HttpMethod.Put, $"api/userdata/drops/{dropIdx}", new { dropCount = -1, nonsense = 1 });
        var dropBadBody = await ReadJson(dropBad);
        Check(dropBad.StatusCode == HttpStatusCode.BadRequest && dropBadBody.GetProperty("fields").TryGetProperty("dropCount", out _) && dropBadBody.GetProperty("fields").TryGetProperty("nonsense", out _)
              && (await ReadJson(await Get(http, "api/userdata/drops?q=" + Uri.EscapeDataString(player.Email), token))).GetProperty("items")[0].GetProperty("dropCount").GetInt64() == 9,
            "bad values (negative, unknown field) are refused and change nothing");
        Check((await UdSend(HttpMethod.Put, $"api/userdata/drops/{dropIdx}", new { dropCount = "many" })).StatusCode == HttpStatusCode.BadRequest, "a value of the wrong type is refused");
        var mailPut = await UdSend(HttpMethod.Put, $"api/userdata/mail/{mailIndex}", new { subject = "Edited subject", message = "Edited body", opened = true });
        var mailEdited = await ReadJson(await Get(http, $"api/userdata/mail/{mailIndex}", token));
        Check(mailPut.StatusCode == HttpStatusCode.OK && mailEdited.GetProperty("subject").GetString() == "Edited subject" && mailEdited.GetProperty("message").GetString() == "Edited body"
              && mailEdited.GetProperty("opened").GetBoolean(), "mail (offline account): subject, body and opened edited");
        var conqRow = (await ReadJson(await Get(http, "api/userdata/conquest?q=Hero", token))).GetProperty("items")[0];
        Check((await UdSend(HttpMethod.Put, $"api/userdata/conquest/{conqRow.GetProperty("index").GetInt32()}", new { pvpKills = 12, guild = "Edited Guild" })).StatusCode == HttpStatusCode.OK
              && (await ReadJson(await Get(http, "api/userdata/conquest?q=Hero", token))).GetProperty("items")[0].GetProperty("pvpKills").GetInt32() == 12, "conquest stats edited");
        var payRow = pay.GetProperty("items")[0];
        Check((await UdSend(HttpMethod.Put, $"api/userdata/payments/{payRow.GetProperty("index").GetInt32()}", new { status = "Refunded", error = true })).StatusCode == HttpStatusCode.OK
              && (await ReadJson(await Get(http, $"api/userdata/payments/{payRow.GetProperty("index").GetInt32()}", token))).GetProperty("status").GetString() == "Refunded", "payment record edited");
        Check((await UdSend(HttpMethod.Put, "api/userdata/drops/999999", new { dropCount = 1 })).StatusCode == HttpStatusCode.NotFound, "editing a missing record is 404");
        // Deleting mail removes its attached items too (the orphan scan below must stay clean).
        Check((await UdSend(HttpMethod.Delete, $"api/userdata/mail/{mailIndex}")).StatusCode == HttpStatusCode.NoContent
              && (await Get(http, $"api/userdata/mail/{mailIndex}", token)).StatusCode == HttpStatusCode.NotFound
              && (await ReadJson(await Get(http, "api/userdata/mail", token))).GetProperty("total").GetInt32() == 1, "mail deleted with its attachments");
        Check((await UdSend(HttpMethod.Delete, $"api/userdata/conquest/{conqRow.GetProperty("index").GetInt32()}")).StatusCode == HttpStatusCode.NoContent
              && (await ReadJson(await Get(http, "api/userdata/conquest", token))).GetProperty("total").GetInt32() == 1, "conquest record deleted");
        Check((await UdSend(HttpMethod.Delete, "api/userdata/conquest/999999")).StatusCode == HttpStatusCode.NotFound, "deleting a missing record is 404");

        // Database encryption (P1-13)
        async Task<HttpResponseMessage> PostEnc(object body) => await PostJson(http, "api/encryption", token, body);
        async Task<bool> WaitState(string state, int seconds) =>
            await WaitUntil(async () => (await ReadJson(await http.GetAsync("api/health"))).GetProperty("environment").GetString() == state, TimeSpan.FromSeconds(seconds));
        string dbFolder = Path.Combine(server.Folder, "Database");
        Check((await http.GetAsync("api/encryption")).StatusCode == HttpStatusCode.Unauthorized, "/api/encryption requires login");
        var enc0 = await ReadJson(await Get(http, "api/encryption", token));
        Check(!enc0.GetProperty("enabled").GetBoolean() && enc0.GetProperty("system").GetString() == "plain" && enc0.GetProperty("users").GetString() == "plain",
            "encryption status: off, both files plain");
        var encRunning = await PostEnc(new { enabled = true });
        Check(encRunning.StatusCode == HttpStatusCode.Conflict && (await ReadJson(encRunning)).GetProperty("error").GetString() == "not_stopped", "changing encryption while the world runs returns 409");
        await Send(http, HttpMethod.Post, "api/server/stop", token);
        Check(await WaitState("stopped", 30), "world stopped for the encryption change");
        Check((await PostEnc(new { enabled = true, key = "bm90LWEta2V5" })).StatusCode == HttpStatusCode.BadRequest, "a key that is not 32 bytes is rejected");
        var encOn = await PostEnc(new { enabled = true });
        var encOnBody = await ReadJson(encOn);
        Check(encOn.StatusCode == HttpStatusCode.OK && encOnBody.GetProperty("status").GetProperty("system").GetString() == "encrypted"
              && encOnBody.GetProperty("status").GetProperty("users").GetString() == "encrypted", "enabling encrypts System.db and Users.db");
        Check(Directory.Exists(encOnBody.GetProperty("backup").GetString()) && !encOnBody.GetRawText().Contains("EncryptionKey"), "a backup is made; the key is not returned");
        string fp1 = encOnBody.GetProperty("status").GetProperty("fingerprint").GetString()!;
        string iniEnc = File.ReadAllText(Path.Combine(server.Folder, "Server.ini"));
        string keyLine = iniEnc.Split('\n').Select(l => l.Trim()).First(l => l.StartsWith("EncryptionKey="));
        Check(iniEnc.Contains("EncryptionEnabled=True") && keyLine.Length > "EncryptionKey=".Length + 40, "Server.ini holds the new setting and key");
        string usersKeyLine = iniEnc.Split('\n').Select(l => l.Trim()).First(l => l.StartsWith("UsersEncryptionKey="));
        string sysKey = keyLine.Substring("EncryptionKey=".Length), usrKey = usersKeyLine.Substring("UsersEncryptionKey=".Length);
        Check(usrKey.Length > 40 && usrKey != sysKey && encOnBody.GetProperty("status").GetProperty("usersKeySeparate").GetBoolean()
              && encOnBody.GetProperty("status").GetProperty("usersFingerprint").GetString() != fp1,
            "risk 9: Users.db gets its own key (UsersEncryptionKey), not the System.db key that clients receive");
        Check(Library.Encryption.KeyReads(Path.Combine(dbFolder, "System.db"), Convert.FromBase64String(sysKey))
              && !Library.Encryption.KeyReads(Path.Combine(dbFolder, "Users.db"), Convert.FromBase64String(sysKey))
              && Library.Encryption.KeyReads(Path.Combine(dbFolder, "Users.db"), Convert.FromBase64String(usrKey)),
            "the System.db key cannot open Users.db; its own key can");
        Check((await PostEnc(new { enabled = true })).StatusCode == HttpStatusCode.Conflict, "enabling again changes nothing (409)");
        Check(!(await ReadJson(await Get(http, "api/config", token))).GetRawText().Contains(keyLine.Substring("EncryptionKey=".Length)), "the settings page does not reveal the key either");

        await Send(http, HttpMethod.Post, "api/server/start", token);
        Check(await WaitState("running", 60) && (await Login(http, admin.Email, admin.Password)).Status == HttpStatusCode.OK, "the world starts on the encrypted database and logins work");

        // A database the configured key cannot read: the world refuses to start, the process stays up.
        await Send(http, HttpMethod.Post, "api/server/stop", token);
        await WaitState("stopped", 30);
        string usersPath = Path.Combine(dbFolder, "Users.db");
        byte[] goodUsers = File.ReadAllBytes(usersPath);
        string tmp = Path.Combine(Path.GetTempPath(), "ZirconEncTamper-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        File.Copy(Path.Combine(dbFolder, "System.db"), Path.Combine(tmp, "System.db"));
        File.Copy(usersPath, Path.Combine(tmp, "Users.db"));
        Server.Envir.DatabaseEncryption.Rewrite(Convert.FromBase64String(sysKey), Server.Envir.DatabaseEncryption.NewKey(), Convert.FromBase64String(usrKey), Server.Envir.DatabaseEncryption.NewKey(), tmp);
        Library.Encryption.SetKey(null); Library.Encryption.SetUsersKey(null);
        File.Copy(Path.Combine(tmp, "Users.db"), usersPath, true);
        Directory.Delete(tmp, true);
        Check(!File.ReadAllBytes(usersPath).SequenceEqual(goodUsers), "test setup: Users.db re-encrypted with another key");
        await Send(http, HttpMethod.Post, "api/server/start", token);
        await Task.Delay(3000);
        var badLog = await ReadJson(await Get(http, "api/logs/system?limit=50", token));
        Check((await ReadJson(await http.GetAsync("api/health"))).GetProperty("environment").GetString() == "stopped" && !server.HasExited
              && badLog.GetProperty("entries").EnumerateArray().Any(e => (e.GetProperty("text").GetString() ?? "").Contains("cannot be read with the configured key")),
            "a database the key cannot read is refused at start; the process stays up and logs why");
        File.WriteAllBytes(usersPath, goodUsers);

        var rekey = await ReadJson(await PostEnc(new { enabled = true, newKey = true }));
        Check(rekey.GetProperty("status").GetProperty("fingerprint").GetString() != fp1, "re-keying gives a new key fingerprint");
        string iniRekey = File.ReadAllText(Path.Combine(server.Folder, "Server.ini"));
        Check(!iniRekey.Contains("UsersEncryptionKey=" + usrKey) && rekey.GetProperty("status").GetProperty("usersKeySeparate").GetBoolean(), "re-keying gives Users.db a new key of its own too");
        var encOff = await ReadJson(await PostEnc(new { enabled = false }));
        Check(!encOff.GetProperty("status").GetProperty("enabled").GetBoolean() && encOff.GetProperty("status").GetProperty("system").GetString() == "plain"
              && encOff.GetProperty("status").GetProperty("users").GetString() == "plain", "disabling stores both files plain again");
        string iniOff = File.ReadAllText(Path.Combine(server.Folder, "Server.ini"));
        Check(iniOff.Split('\n').Select(l => l.Trim()).Any(l => l == "UsersEncryptionKey=") && !encOff.GetProperty("status").GetProperty("usersKeySeparate").GetBoolean(), "disabling clears the Users.db key as well");
        await Send(http, HttpMethod.Post, "api/server/start", token);
        Check(await WaitState("running", 60) && (await Login(http, admin.Email, admin.Password)).Status == HttpStatusCode.OK, "the world runs again on the plain database");
        var encLog = await ReadJson(await Get(http, "api/logs/system?limit=300", token));
        var encLines = encLog.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString() ?? "").Where(l => l.Contains("Database encryption")).ToList();
        Check(encLines.Count >= 3 && !encLines.Any(l => l.Contains(keyLine.Substring("EncryptionKey=".Length))), "encryption changes are logged without the key");

        // Database backups (P5-13 item 9)
        {
            Check((await http.GetAsync("api/backup")).StatusCode == HttpStatusCode.Unauthorized, "/api/backup requires login");
            var made = await PostJson(http, "api/backup/create", token, new { note = "before test" });
            string madeName = made.IsSuccessStatusCode ? (await ReadJson(made)).GetProperty("name").GetString()! : "";
            string madeDir = Path.Combine(server.Folder, "Backup", "Manual", madeName);
            Check(made.StatusCode == HttpStatusCode.OK && File.Exists(Path.Combine(madeDir, "System.db")) && File.Exists(Path.Combine(madeDir, "Users.db"))
                  && Library.Encryption.KeyReads(Path.Combine(madeDir, "Users.db"), null), $"a manual backup of a running world saves first and copies System.db and Users.db ({made.StatusCode})");
            var list = await ReadJson(await Get(http, "api/backup", token));
            var first = list.GetProperty("manual").EnumerateArray().FirstOrDefault(m => m.GetProperty("name").GetString() == madeName);
            Check(first.ValueKind == JsonValueKind.Object && first.GetProperty("note").GetString() == "before test" && list.GetProperty("state").GetString() == "running"
                  && list.GetProperty("database").GetProperty("users").ValueKind == JsonValueKind.Object, "the backup is listed with its note, beside the current files and the world state");

            var zipResp = await Get(http, "api/backup/download?kind=manual&name=" + Uri.EscapeDataString(madeName), token);
            byte[] zipBytes = await zipResp.Content.ReadAsByteArrayAsync();
            using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(zipBytes)))
                Check(zipResp.StatusCode == HttpStatusCode.OK && zip.GetEntry("System.db") != null && zip.GetEntry("Users.db") != null
                      && zip.GetEntry("Users.db")!.Length == new FileInfo(Path.Combine(madeDir, "Users.db")).Length, "a manual backup downloads as a zip of its files");
            Check((await Get(http, "api/backup/download?kind=manual&name=..%2FDatabase", token)).StatusCode == HttpStatusCode.NotFound
                  && (await Get(http, "api/backup/download?kind=system&name=..%5C..%5CServer.ini", token)).StatusCode == HttpStatusCode.NotFound
                  && (await Get(http, "api/backup/download?kind=other&name=x", token)).StatusCode == HttpStatusCode.NotFound, "only backups download: no paths out of the backup folders");

            var runningRestore = await PostJson(http, "api/backup/restore", token, new { kind = "manual", name = madeName, system = true, users = true });
            Check(runningRestore.StatusCode == HttpStatusCode.Conflict && (await ReadJson(runningRestore)).GetProperty("error").GetString() == "not_stopped", "restoring while the world runs is refused (409)");

            async Task<HttpResponseMessage> PutBytes(string path, byte[] bytes)
            {
                var req = new HttpRequestMessage(HttpMethod.Put, path) { Content = new ByteArrayContent(bytes) };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                return await http.SendAsync(req);
            }
            var upOk = await PutBytes("api/backup/upload", zipBytes);
            string upName = upOk.IsSuccessStatusCode ? (await ReadJson(upOk)).GetProperty("name").GetString()! : "";
            var junkZip = new MemoryStream();
            using (var z = new System.IO.Compression.ZipArchive(junkZip, System.IO.Compression.ZipArchiveMode.Create, true))
            using (var w = new StreamWriter(z.CreateEntry("Users.db").Open())) w.Write("not a database at all, just text that is long enough");
            var upJunk = await PutBytes("api/backup/upload", junkZip.ToArray());
            var upNotZip = await PutBytes("api/backup/upload", System.Text.Encoding.UTF8.GetBytes("hello"));
            Check(upOk.StatusCode == HttpStatusCode.OK && upName.Contains("upload") && upJunk.StatusCode == HttpStatusCode.BadRequest && upNotZip.StatusCode == HttpStatusCode.BadRequest,
                  $"a downloaded zip uploads as a new manual backup; an unreadable database or a file that is not a zip is refused ({upOk.StatusCode}, {upJunk.StatusCode}, {upNotZip.StatusCode})");

            // Make a change after the backup, stop, restore, and the change is gone.
            var bakAfter = await PostJson(http, "api/backup/create", token, new { note = "after" }); // a newer state to roll back from
            await Send(http, HttpMethod.Post, "api/server/stop", token);
            Check(await WaitState("stopped", 30), "world stopped for the restore");
            string usersNow = Path.Combine(dbFolder, "Users.db");
            File.AppendAllText(usersNow, "x"); // stands for any change made after the backup
            byte[] changedUsers = File.ReadAllBytes(usersNow);
            var restored = await PostJson(http, "api/backup/restore", token, new { kind = "manual", name = madeName, system = true, users = true });
            var restoredBody = restored.IsSuccessStatusCode ? await ReadJson(restored) : default;
            string beforeDir = restored.IsSuccessStatusCode ? Path.Combine(server.Folder, "Backup", "Manual", restoredBody.GetProperty("before").GetString()!) : "";
            Check(restored.StatusCode == HttpStatusCode.OK && File.ReadAllBytes(usersNow).SequenceEqual(File.ReadAllBytes(Path.Combine(madeDir, "Users.db")))
                  && File.ReadAllBytes(Path.Combine(dbFolder, "System.db")).SequenceEqual(File.ReadAllBytes(Path.Combine(madeDir, "System.db")))
                  && File.ReadAllBytes(Path.Combine(beforeDir, "Users.db")).SequenceEqual(changedUsers),
                  $"a stopped world restores a manual backup; the files it replaced are kept as a new backup first ({restored.StatusCode})");

            // Automatic backups: one file each (.db.gz); a part they do not hold, or an unreadable one, is refused.
            string autoUsers = Path.Combine(server.Folder, "Backup", "Users");
            Directory.CreateDirectory(autoUsers);
            string goodGz = Path.Combine(autoUsers, "Users 9999-test.db.gz"), badGz = Path.Combine(autoUsers, "Users 9998-bad.db.gz");
            using (var fs = File.Create(goodGz)) using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Compress)) gz.Write(changedUsers);
            using (var fs = File.Create(badGz)) using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Compress)) gz.Write(System.Text.Encoding.UTF8.GetBytes("garbage garbage garbage garbage garbage"));
            var autoList = await ReadJson(await Get(http, "api/backup", token));
            var autoOk = await PostJson(http, "api/backup/restore", token, new { kind = "users", name = "Users 9999-test.db.gz", system = false, users = true });
            var autoBad = await PostJson(http, "api/backup/restore", token, new { kind = "users", name = "Users 9998-bad.db.gz", system = false, users = true });
            var autoWrong = await PostJson(http, "api/backup/restore", token, new { kind = "users", name = "Users 9999-test.db.gz", system = true, users = false });
            Check(autoList.GetProperty("automatic").GetProperty("users").GetProperty("items").EnumerateArray().Any(f => f.GetProperty("name").GetString() == "Users 9999-test.db.gz")
                  && autoOk.StatusCode == HttpStatusCode.OK && File.ReadAllBytes(usersNow).SequenceEqual(changedUsers)
                  && autoBad.StatusCode == HttpStatusCode.BadRequest && (await ReadJson(autoBad)).GetProperty("error").GetString() == "unreadable"
                  && autoWrong.StatusCode == HttpStatusCode.BadRequest,
                  $"an automatic Users backup is listed and restores; an unreadable one or the wrong part is refused ({autoOk.StatusCode}, {autoBad.StatusCode}, {autoWrong.StatusCode})");
            File.WriteAllBytes(usersNow, File.ReadAllBytes(Path.Combine(madeDir, "Users.db"))); // back to the real data for the rest of the run

            var del = await PostJson(http, "api/backup/delete", token, new { name = upName });
            Check(del.StatusCode == HttpStatusCode.OK && !Directory.Exists(Path.Combine(server.Folder, "Backup", "Manual", upName))
                  && (await PostJson(http, "api/backup/delete", token, new { name = "../Database" })).StatusCode == HttpStatusCode.NotFound, "a manual backup can be deleted; nothing outside them");
            await Send(http, HttpMethod.Post, "api/server/start", token);
            Check(await WaitState("running", 60) && (await Login(http, admin.Email, admin.Password)).Status == HttpStatusCode.OK, "the world starts on the restored database and logins work");
            var bakLog = await ReadJson(await Get(http, "api/logs/system?limit=300", token));
            Check(bakLog.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString() ?? "").Count(l => l.Contains("[Web Admin] Database backup made") || l.Contains("[Web Admin] Database restored")) >= 4,
                  "backups and restores are logged");
            Check((await http.GetStringAsync("app.html")).Contains("js/pages/backup.js"), "the backup page is loaded by app.html");
        }

        // Trend charts (P5-13 item 10): samples every 5 s in this run.
        {
            Check((await http.GetAsync("api/stats/history")).StatusCode == HttpStatusCode.Unauthorized, "/api/stats/history requires login");
            JsonElement hist = default;
            bool sampled = await WaitUntil(async () =>
            {
                hist = await ReadJson(await Get(http, "api/stats/history?hours=1", token));
                return hist.GetProperty("points").EnumerateArray().Any(p => p.GetProperty("players").ValueKind == JsonValueKind.Number);
            }, TimeSpan.FromSeconds(20));
            var pt = sampled ? hist.GetProperty("points").EnumerateArray().Last(p => p.GetProperty("players").ValueKind == JsonValueKind.Number) : default;
            Check(sampled && hist.GetProperty("samples").GetInt32() >= 1 && pt.GetProperty("memoryMb").GetDouble() > 0 && pt.GetProperty("cpu").ValueKind == JsonValueKind.Number
                  && pt.GetProperty("connections").ValueKind == JsonValueKind.Number && pt.GetProperty("running").GetBoolean(),
                  $"the server samples players, connections, CPU and memory for the trend charts ({(sampled ? hist.GetProperty("samples").GetInt32() : 0)} samples)");
            // Older samples (as kept in the monthly file): bucketed into at most 240 points, a stopped world has no game figures.
            string statsFile = Path.Combine(server.Folder, "Logs", $"Stats-{DateTime.UtcNow:yyyy-MM}.jsonl");
            DateTime old = DateTime.UtcNow.AddHours(-3);
            if (old.Month == DateTime.UtcNow.Month)
            {
                File.AppendAllText(statsFile, $"{{\"t\":\"{old:O}\",\"run\":true,\"p\":7,\"c\":9,\"o\":1,\"l\":100,\"cpu\":3,\"mem\":50,\"dn\":10,\"up\":20}}\n"
                    + $"{{\"t\":\"{old.AddSeconds(1):O}\",\"run\":true,\"p\":11,\"c\":12,\"o\":1,\"l\":100,\"cpu\":5,\"mem\":50,\"dn\":10,\"up\":20}}\n"
                    + $"{{\"t\":\"{old.AddMinutes(30):O}\",\"run\":false,\"cpu\":1,\"mem\":40}}\nnot json\n");
                var h6 = await ReadJson(await Get(http, "api/stats/history?hours=6", token));
                var pts = h6.GetProperty("points").EnumerateArray().ToList();
                // (The two samples a second apart share a point unless a point boundary falls between them.)
                var near = pts.Where(p => Math.Abs((p.GetProperty("t").GetDateTime().ToUniversalTime() - old).TotalMinutes) < 2).ToList();
                bool oldOk = near.Count == 1 ? near[0].GetProperty("players").GetDouble() == 9 && near[0].GetProperty("playersMax").GetDouble() == 11
                    : near.Count == 2 && near.Max(p => p.GetProperty("playersMax").GetDouble()) == 11 && near.Min(p => p.GetProperty("players").GetDouble()) == 7;
                var stoppedPt = pts.FirstOrDefault(p => Math.Abs((p.GetProperty("t").GetDateTime().ToUniversalTime() - old.AddMinutes(30)).TotalMinutes) < 2);
                Check(h6.GetProperty("bucketSeconds").GetDouble() == 90 && pts.Count <= 240 && oldOk
                      && stoppedPt.ValueKind == JsonValueKind.Object && stoppedPt.GetProperty("players").ValueKind == JsonValueKind.Null && !stoppedPt.GetProperty("running").GetBoolean(),
                      $"6 hours make 90-second points: average and peak per point, no game figures while the world was stopped, a broken line skipped ({pts.Count} points)");
            }
            Check((await http.GetStringAsync("app.html")).Contains("js/pages/trends.js"), "the trend page is loaded by app.html");
        }

        // Diagnostics (P1-17)
        Check((await http.GetAsync("api/diagnostics/packets")).StatusCode == HttpStatusCode.Unauthorized, "/api/diagnostics requires login");
        var monOn = await ReadJson(await PostJson(http, "api/diagnostics/packets/monitor", token, new { enabled = true }));
        Check(monOn.GetProperty("monitor").GetBoolean(), "packet monitoring can be switched on");
        var pkReset = await ReadJson(await Send(http, HttpMethod.Post, "api/diagnostics/packets/reset", token));
        Check(pkReset.GetProperty("items").GetArrayLength() == 0, "reset clears the packet statistics");
        var monOff = await ReadJson(await PostJson(http, "api/diagnostics/packets/monitor", token, new { enabled = false }));
        Check(!monOff.GetProperty("monitor").GetBoolean(), "packet monitoring can be switched off");
        var scan = await ReadJson(await Send(http, HttpMethod.Post, "api/diagnostics/orphans/scan", token));
        Check(scan.GetProperty("totalRows").GetInt32() > 0 && scan.GetProperty("cleanable").GetInt32() == 0
              && scan.GetProperty("items").EnumerateArray().Any(i => i.GetProperty("type").GetString() == "CharacterInfo")
              && scan.GetProperty("log").GetString()!.Contains("orphan scan"), "orphan scan covers the user tables and finds nothing on clean data");
        Check((await PostJson(http, "api/diagnostics/orphans/clean", token, new { confirm = false })).StatusCode == HttpStatusCode.BadRequest, "orphan clean needs confirm=true");
        var clean = await ReadJson(await PostJson(http, "api/diagnostics/orphans/clean", token, new { confirm = true }));
        Check(clean.GetProperty("clean").GetBoolean() && clean.GetProperty("marked").GetInt32() == 0, "orphan clean on clean data marks nothing");

        // Game data editor (P1-14)
        async Task<HttpResponseMessage> DbSend(HttpMethod method, string path, object? body = null)
        {
            var request = new HttpRequestMessage(method, path);
            if (body != null) request.Content = JsonContent.Create(body);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await http.SendAsync(request);
        }
        async Task<JsonElement> DbRows(string type, string query = "") => await ReadJson(await Get(http, $"api/db/{type}?pageSize=500{query}", token));
        int RowIndex(JsonElement list, string label) => list.GetProperty("items").EnumerateArray().First(r => r.GetProperty("label").GetString() == label).GetProperty("index").GetInt32();

        Check((await http.GetAsync("api/db")).StatusCode == HttpStatusCode.Unauthorized, "/api/db requires login");
        var dbTypes = await ReadJson(await Get(http, "api/db", token));
        var itemType = dbTypes.GetProperty("types").EnumerateArray().FirstOrDefault(t => t.GetProperty("name").GetString() == "ItemInfo");
        Check(itemType.ValueKind == JsonValueKind.Object && itemType.GetProperty("count").GetInt32() >= 3 && !dbTypes.GetRawText().Contains("\"AccountInfo\""),
            "editor lists system tables (ItemInfo) and no user tables");
        var itemSchema = await ReadJson(await Get(http, "api/db/ItemInfo/schema", token));
        var itemTypeField = itemSchema.GetProperty("fields").EnumerateArray().First(f => f.GetProperty("name").GetString() == "ItemType");
        Check(itemTypeField.GetProperty("kind").GetString() == "enum" && itemTypeField.GetProperty("values").EnumerateArray().Any(v => v.GetString() == "Weapon")
              && itemSchema.GetProperty("fields").EnumerateArray().Any(f => f.GetProperty("name").GetString() == "ItemName" && f.GetProperty("kind").GetString() == "string"),
            "schema gives field kinds and enum values");
        Check((await Get(http, "api/db/AccountInfo", token)).StatusCode == HttpStatusCode.NotFound, "user tables are not editable here (404)");
        {
            // Chinese dbNames (js/i18n-db.js): every table, field and enum value has one; asset-like enums may keep code dbNames.
            string namesJs = await http.GetStringAsync("js/i18n-db.js");
            int from = namesJs.IndexOf("/*DATA*/") + 8, to = namesJs.IndexOf("/*END*/");
            using var dbNames = JsonDocument.Parse(namesJs[from..to]);
            var tables = dbNames.RootElement.GetProperty("tables"); var fieldNames = dbNames.RootElement.GetProperty("fields");
            var tableFields = dbNames.RootElement.GetProperty("tableFields"); var enumNames = dbNames.RootElement.GetProperty("enums");
            var exempt = new HashSet<string> { "MagicType", "MonsterImage", "SoundIndex" };
            var missing = new List<string>();
            int tableCount = 0, dbFieldCount = 0, valueCount = 0;
            foreach (var ty in dbTypes.GetProperty("types").EnumerateArray())
            {
                string tn = ty.GetProperty("name").GetString()!; tableCount++;
                if (!tables.TryGetProperty(tn, out _)) missing.Add(tn);
                var sc = await ReadJson(await Get(http, $"api/db/{tn}/schema", token));
                foreach (var f in sc.GetProperty("fields").EnumerateArray())
                {
                    string fname = f.GetProperty("name").GetString()!; dbFieldCount++;
                    if (!fieldNames.TryGetProperty(fname, out _) && !tableFields.TryGetProperty(tn + "." + fname, out _)) missing.Add(tn + "." + fname);
                    if (f.GetProperty("values").ValueKind != JsonValueKind.Array) continue;
                    string et = f.GetProperty("enumType").GetString()!;
                    if (exempt.Contains(et)) continue;
                    foreach (var v in f.GetProperty("values").EnumerateArray())
                    {
                        valueCount++;
                        if (!enumNames.TryGetProperty(et, out var en) || !en.TryGetProperty(v.GetString()!, out _)) missing.Add(et + "." + v.GetString());
                    }
                }
            }
            Check(missing.Count == 0, $"editor names: {tableCount} tables, {dbFieldCount} fields and {valueCount} enum values all have Chinese names{(missing.Count > 0 ? " — missing: " + string.Join(", ", missing.Distinct().Take(15)) : "")}");
            Check(enumNames.GetProperty("Stat").GetProperty("MinAC").GetString() == "最小物防" && enumNames.GetProperty("MirClass").GetProperty("Warrior").GetString() == "战士",
                "editor names: stats and classes read as in the game (最小物防, 战士)");
            // Two values with one Chinese name look the same in a drop-down (火焰攻击 and 火焰抗性 were both 火焰).
            var twins = new List<string>();
            foreach (var en in enumNames.EnumerateObject())
            {
                if (en.Name == "MonsterImage" || en.Name == "SoundIndex") continue; // these show their code too
                foreach (var g in en.Value.EnumerateObject().GroupBy(v => v.Value.GetString()).Where(g => g.Count() > 1))
                    twins.Add(en.Name + ": " + g.Key + " = " + string.Join("/", g.Select(v => v.Name)));
            }
            Check(twins.Count == 0, $"editor names: no two values of one type share a Chinese name{(twins.Count > 0 ? " — " + string.Join("; ", twins.Take(10)) : "")}");
            // Game data names (data/names-zh.json, Tools/BuildNameDictionary): served, every kind present.
            var nameFile = await http.GetAsync("data/names-zh.json");
            using var gameNames = JsonDocument.Parse(await nameFile.Content.ReadAsStringAsync());
            Check(nameFile.StatusCode == HttpStatusCode.OK
                  && new[] { "item", "map", "monster", "npc", "magic", "quest", "castle", "instance" }.All(k => gameNames.RootElement.TryGetProperty(k, out var kv) && kv.ValueKind == JsonValueKind.Object)
                  && gameNames.RootElement.GetProperty("item").GetProperty("Wood Sword").GetString() == "木剑",
                "game data names: data/names-zh.json is served with every kind (Wood Sword = 木剑)");
            {
                // The game's own dictionary (client and server) and the admin's names agree: the client called 半兽人 (Oma) 沃玛.
                string? repo = new DirectoryInfo(AppContext.BaseDirectory).FullName;
                while (repo != null && !File.Exists(Path.Combine(repo, "Zircon Server.sln"))) repo = Path.GetDirectoryName(repo);
                string dictPath = Path.Combine(repo ?? "", "LibraryCore", "Localization", "zh-CN.json");
                if (File.Exists(dictPath))
                {
                    using var dict = JsonDocument.Parse(File.ReadAllText(dictPath));
                    // Section by section (the same English word can be an item and a skill).
                    var pairs = new[] { ("items", "item"), ("magics", "magic"), ("maps", "map"), ("monsters", "monster"), ("npcs", "npc"), ("quests", "quest") };
                    var differ = new List<string>();
                    int compared = 0;
                    foreach (var (game, web) in pairs)
                        foreach (var e in dict.RootElement.GetProperty(game).EnumerateObject())
                            if (e.Value.ValueKind == JsonValueKind.String && gameNames.RootElement.GetProperty(web).TryGetProperty(e.Name, out var w) && w.ValueKind == JsonValueKind.String)
                            {
                                compared++;
                                if (w.GetString() != e.Value.GetString()) differ.Add($"{game} {e.Name}: {e.Value.GetString()} / {w.GetString()}");
                            }
                    Check(compared > 1500 && differ.Count == 0 && dict.RootElement.GetProperty("monsters").GetProperty("Oma").GetString() == "半兽人",
                        $"game names: the game's dictionary uses the fork's names, as the admin does ({compared} compared; Oma = 半兽人){(differ.Count > 0 ? " — " + string.Join("; ", differ.Take(10)) : "")}");
                }
                else Console.WriteLine("  skip game names agreement: LibraryCore/Localization/zh-CN.json not found");
            }
            {
                // Siege days (ConquestRules), as the NPC uses them. 2027-01-04 is a Monday.
                string w = Server.Envir.Config.ConquestWarDays, r = Server.Envir.Config.ConquestRegisterDays; int l = Server.Envir.Config.ConquestLeadDays;
                var start = TimeSpan.FromHours(20);
                var mondayMorning = new DateTime(2027, 1, 4, 10, 0, 0); var mondayNight = new DateTime(2027, 1, 4, 21, 0, 0);
                Server.Envir.Config.ConquestWarDays = ""; Server.Envir.Config.ConquestLeadDays = 2; Server.Envir.Config.ConquestRegisterDays = "";
                bool asBefore = Server.Envir.ConquestRules.WarDate(mondayMorning, start) == new DateTime(2027, 1, 6) && Server.Envir.ConquestRules.WarDate(mondayNight, start) == new DateTime(2027, 1, 7)
                    && Server.Envir.ConquestRules.CanRegister(mondayMorning);
                Server.Envir.Config.ConquestWarDays = "6";
                bool saturday = Server.Envir.ConquestRules.WarDate(mondayMorning, start) == new DateTime(2027, 1, 9) && Server.Envir.ConquestRules.WarDate(new DateTime(2027, 1, 8, 9, 0, 0), start) == new DateTime(2027, 1, 16);
                Server.Envir.Config.ConquestWarDays = "3,7"; Server.Envir.Config.ConquestLeadDays = 0;
                bool sameDay = Server.Envir.ConquestRules.WarDate(new DateTime(2027, 1, 6, 9, 0, 0), start) == new DateTime(2027, 1, 6) && Server.Envir.ConquestRules.WarDate(new DateTime(2027, 1, 6, 21, 0, 0), start) == new DateTime(2027, 1, 10);
                Server.Envir.Config.ConquestRegisterDays = "5";
                bool closedDays = !Server.Envir.ConquestRules.CanRegister(mondayMorning) && Server.Envir.ConquestRules.CanRegister(new DateTime(2027, 1, 8, 9, 0, 0))
                    && Server.Envir.ConquestRules.ParseDays("8") == null && Server.Envir.ConquestRules.ParseDays("6，7")!.Count == 2
                    && Server.Envir.ConquestRules.DayNames(Server.Envir.ConquestRules.ParseDays("7,6")!, "一,二,三,四,五,六,日", "、") == "六、日";
                Server.Envir.Config.ConquestWarDays = w; Server.Envir.Config.ConquestRegisterDays = r; Server.Envir.Config.ConquestLeadDays = l;
                Check(asBefore && saturday && sameDay && closedDays,
                    $"siege days: two days later as before (one more after the siege time); fixed days give the next one at least the lead away; closed sign-up days ({asBefore} {saturday} {sameDay} {closedDays})");
            }
            // Monster looks were keyed by number from the fork's enum (Guard = 1 there, 36 here), so upstream's Guard showed
            // 八角虫. Now by name; checked against the monsters that use each look in the official database (225 of 241 agree).
            var looks = enumNames.GetProperty("MonsterImage");
            var expect = new Dictionary<string, string> { ["Guard"] = "守卫", ["Chicken"] = "鸡", ["Oma"] = "半兽人", ["SpittingSpider"] = "喷毒蜘蛛",
                ["CaveBat"] = "洞穴蝙蝠", ["Scarecrow"] = "稻草人", ["CarnivorousPlant"] = "食人花", ["Tornado"] = "龙卷风" };
            var wrongLooks = expect.Where(e => !looks.TryGetProperty(e.Key, out var v) || v.GetString() != e.Value).Select(e => e.Key).ToList();
            Check(wrongLooks.Count == 0 && looks.EnumerateObject().Select(v => v.Value.GetString()).Distinct().Count() == looks.EnumerateObject().Count(),
                $"monster looks have the name of the monster that uses them (Guard = 守卫, not 八角虫), each name once{(wrongLooks.Count > 0 ? " — wrong: " + string.Join(", ", wrongLooks) : "")}");
            // Skills the same way (FireBounce showed 透心链): the name the game gives the skill (MagicInfo + names-zh.json).
            var skills = enumNames.GetProperty("MagicType");
            var expectSkill = new Dictionary<string, string> { ["FireBounce"] = "弹跳火球", ["SwirlingBlade"] = "旋风斩", ["AugmentDestructiveSurge"] = "强化十方斩",
                ["FourWheels"] = "四方轮斩", ["BrainStorm"] = "神识风暴", ["DragonBreath"] = "神灵守护" };
            var wrongSkills = expectSkill.Where(e => !skills.TryGetProperty(e.Key, out var v) || v.GetString() != e.Value).Select(e => e.Key).ToList();
            Check(wrongSkills.Count == 0, $"skill names follow the skill, not its number in the fork (FireBounce = 弹跳火球){(wrongSkills.Count > 0 ? " — wrong: " + string.Join(", ", wrongSkills) : "")}");
            // Quest names: the fork's were half English ("固化的毒药 Pt. 1"), and matching by number gave Haylee's key quest David's name.
            var quests = gameNames.RootElement.GetProperty("quest");
            var halfEnglish = quests.EnumerateObject().Where(q => System.Text.RegularExpressions.Regex.IsMatch(q.Value.GetString()!, "[A-Za-z]{2,}")).Select(q => q.Name).ToList();
            Check(halfEnglish.Count == 0 && quests.GetProperty("Hunting for Haylee's Key").GetString() != quests.GetProperty("Hunting for David's Key").GetString()
                  && quests.GetProperty("Curing the Poison Pt. 1").GetString() == "解毒（一）",
                $"quest names are Chinese and distinct (解毒（一）, not 固化的毒药 Pt. 1){(halfEnglish.Count > 0 ? " — still English: " + string.Join(", ", halfEnglish.Take(5)) : "")}");
            string dbJsNames = File.ReadAllText(Path.Combine(serverCoreDir, "wwwroot", "js", "pages", "db.js"));
            string cssNames = File.ReadAllText(Path.Combine(serverCoreDir, "wwwroot", "css", "admin.css"));
            Check(dbJsNames.Contains("label.split(' · ')") && dbJsNames.Contains("DbNames.anyValue(label)") && cssNames.Contains("word-break: keep-all"),
                "row names like \"Guard · Accuracy #1\" and \"Warrior #1\" show in Chinese (守卫 · 准确, 战士); Chinese words are not broken in narrow columns");
        }
        var items0 = await DbRows("ItemInfo");
        int potionIdx = RowIndex(items0, "Test Potion"), swordIdx = RowIndex(items0, "Test Sword");
        Check((await ReadJson(await Get(http, "api/db/ItemInfo?q=potion", token))).GetProperty("matched").GetInt32() == 1, "search finds a row by name");

        async Task<bool> DbRejected(string path, object values, string field)
        {
            var r = await DbSend(HttpMethod.Put, path, new { values });
            return r.StatusCode == HttpStatusCode.BadRequest && (await ReadJson(r)).GetProperty("fields").TryGetProperty(field, out _);
        }
        Check(await DbRejected($"api/db/ItemInfo/{potionIdx}", new Dictionary<string, object> { ["ItemType"] = "Spaceship" }, "ItemType"), "an unknown enum value is rejected");
        Check(await DbRejected($"api/db/ItemInfo/{potionIdx}", new Dictionary<string, object> { ["Price"] = "cheap" }, "Price"), "text in a number field is rejected");
        Check(await DbRejected($"api/db/ItemInfo/{potionIdx}", new Dictionary<string, object> { ["StackSize"] = 99999999999L }, "StackSize"), "an out-of-range number is rejected");
        Check(await DbRejected($"api/db/ItemInfo/{potionIdx}", new Dictionary<string, object> { ["Nope"] = 1 }, "Nope"), "an unknown field is rejected");
        Check(await DbRejected($"api/db/ItemInfo/{potionIdx}", new Dictionary<string, object> { ["ItemName"] = "Half", ["Price"] = "x" }, "Price")
              && (await DbRows("ItemInfo", "&q=Half")).GetProperty("matched").GetInt32() == 0, "one bad value applies nothing");

        var edit = await DbSend(HttpMethod.Put, $"api/db/ItemInfo/{potionIdx}", new { values = new Dictionary<string, object> { ["ItemName"] = "Test Elixir", ["Price"] = 77 } });
        var editBody = await ReadJson(edit);
        Check(edit.StatusCode == HttpStatusCode.OK && editBody.GetProperty("row").GetProperty("Price").GetInt32() == 77 && editBody.GetProperty("status").GetProperty("dirty").GetBoolean(),
            "an edit is applied in the editor and marked unsaved");
        Check((await ReadJson(await Get(http, "api/lookup/items?q=Elixir", token))).GetArrayLength() == 0, "the running game still has the old data before saving and restarting");
        {
            // [Flags] enums (RequiredClass) are edited as one checkbox per flag: the schema gives every name's number
            // (WizTao = 6 included, the way the server names some combinations), the page sends the sum.
            var schema = await ReadJson(await Get(http, "api/db/ItemInfo/schema", token));
            var rc = schema.GetProperty("fields").EnumerateArray().First(f => f.GetProperty("name").GetString() == "RequiredClass");
            var fv = rc.GetProperty("flagValues");
            Check(rc.GetProperty("kind").GetString() == "flags" && fv.GetProperty("Warrior").GetInt64() == 1 && fv.GetProperty("Assassin").GetInt64() == 8 && fv.GetProperty("WizTao").GetInt64() == 6,
                "a flags field lists each name's number (single flags and the named combinations)");
            var two = await ReadJson(await DbSend(HttpMethod.Put, $"api/db/ItemInfo/{potionIdx}", new { values = new Dictionary<string, object> { ["RequiredClass"] = 3 } }));
            var named = await ReadJson(await DbSend(HttpMethod.Put, $"api/db/ItemInfo/{potionIdx}", new { values = new Dictionary<string, object> { ["RequiredClass"] = 6 } }));
            Check(two.GetProperty("row").GetProperty("RequiredClass").GetString() == "Warrior, Wizard" && named.GetProperty("row").GetProperty("RequiredClass").GetString() == "WizTao",
                "ticking warrior and wizard saves both; a sum the enum names comes back by that name (the page reads either into its checkboxes)");
            string dbJsFlags = File.ReadAllText(Path.Combine(serverCoreDir, "wwwroot", "js", "pages", "db.js"));
            Check(dbJsFlags.Contains("case 'flags':") && dbJsFlags.Contains("db.unknownValue"),
                "the editor shows flags as checkboxes and keeps a number its enum no longer names (ItemInfo Effect 1) instead of an empty box that blocks saving");
            string Js(params string[] parts) => File.ReadAllText(Path.Combine(new[] { serverCoreDir, "wwwroot", "js" }.Concat(parts).ToArray()));
            string charsJs = Js("pages", "characters.js"), accJs = Js("pages", "accounts.js"), uiJs = Js("ui.js"), i18nJs = Js("i18n.js");
            Check(charsJs.Contains("Ui.walletBox(") && charsJs.Contains("Ui.giftBox(") && accJs.Contains("Ui.walletBox(") && accJs.Contains("/advanced") && Js("pages", "mail.js").Contains("currencies:") && charsJs.Contains("CharAdvanced.actions(")
                  && uiJs.Contains("'/currency'") == false && uiJs.Contains("api/mail") && i18nJs.Contains("'cur.give': '赠送'") && i18nJs.Contains("'gift.title': '赠送物品'"),
                "the character page has 货币 (give / take / set) and 赠送物品 (by mail); the account page has 货币");
        }
        var monster = await ReadJson(await DbSend(HttpMethod.Post, "api/db/MonsterInfo", new { values = new Dictionary<string, object> { ["MonsterName"] = "Web Slime" } }));
        int monsterIdx = monster.GetProperty("row").GetProperty("index").GetInt32();
        var ring = await ReadJson(await DbSend(HttpMethod.Post, "api/db/ItemInfo", new { values = new Dictionary<string, object> { ["ItemName"] = "Web Ring", ["ItemType"] = "Ring" } }));
        int ringIdx = ring.GetProperty("row").GetProperty("index").GetInt32();
        Check(ringIdx > potionIdx && ring.GetProperty("row").GetProperty("ItemType").GetString() == "Ring", "a new row is appended with its values");
        // P1-15: every system table is reachable from one of the content pages (items, monsters, maps, ...).
        string dbJs = File.ReadAllText(Path.Combine(serverCoreDir, "wwwroot", "js", "pages", "db.js"));
        string groupsBlock = dbJs[dbJs.IndexOf("const GROUPS")..dbJs.IndexOf("window.DbGroups")];
        var grouped = System.Text.RegularExpressions.Regex.Matches(groupsBlock, "'(\\w+)'").Select(m => m.Groups[1].Value).ToHashSet();
        var ungrouped = dbTypes.GetProperty("types").EnumerateArray().Select(t => t.GetProperty("name").GetString()!).Where(n => !grouped.Contains(n)).ToList();
        Check(ungrouped.Count == 0, "every editable table belongs to a content page" + (ungrouped.Count > 0 ? " (missing: " + string.Join(", ", ungrouped) + ")" : ""));
        var unknownGrouped = grouped.Where(n => !dbTypes.GetRawText().Contains("\"" + n + "\"")).ToList();
        Check(unknownGrouped.Count == 0, "content pages name only existing tables" + (unknownGrouped.Count > 0 ? " (unknown: " + string.Join(", ", unknownGrouped) + ")" : ""));

        var badRef = await DbSend(HttpMethod.Post, "api/db/DropInfo", new { values = new Dictionary<string, object> { ["Monster"] = 999999 } });
        Check(badRef.StatusCode == HttpStatusCode.BadRequest, "a reference to a missing row is rejected");
        var drop = await ReadJson(await DbSend(HttpMethod.Post, "api/db/DropInfo", new { values = new Dictionary<string, object> { ["Monster"] = monsterIdx, ["Item"] = ringIdx, ["Chance"] = 10 } }));
        Check(drop.GetProperty("row").GetProperty("Item").GetProperty("label").GetString() == "Web Ring", "reference fields come back with the target's label");
        var dropsOfSlime = await DbRows("DropInfo", $"&where=Monster:{monsterIdx}");
        Check(dropsOfSlime.GetProperty("matched").GetInt32() == 1, "rows can be filtered by a reference (child rows)");
        var monsterDetail = await ReadJson(await Get(http, $"api/db/MonsterInfo/{monsterIdx}", token));
        Check(monsterDetail.GetProperty("children").EnumerateArray().Any(c => c.GetProperty("type").GetString() == "DropInfo" && c.GetProperty("count").GetInt32() == 1),
            "a row's details list its child collections");
        var lookupRing = await ReadJson(await Get(http, "api/db/ItemInfo/lookup?q=ring", token));
        Check(lookupRing.EnumerateArray().Any(r => r.GetProperty("index").GetInt32() == ringIdx), "lookup finds rows for reference pickers");

        // P3-5: editor plugins (Tests/PluginSample) loaded from Plugin.*.dll, their actions run on the editor session.
        var plugins = await ReadJson(await Get(http, "api/plugins", token));
        var sample = plugins.GetProperty("plugins").EnumerateArray().FirstOrDefault(p => p.GetProperty("name").GetString() == "Sample");
        Check(sample.ValueKind == JsonValueKind.Object && sample.GetProperty("file").GetString() == "Plugin.Sample.dll" && sample.GetProperty("actions").GetArrayLength() == 5
              && plugins.GetProperty("errors").GetArrayLength() == 0, $"the sample plugin is loaded with its 5 actions ({File.Exists(samplePlugin)})");
        Check(sample.ValueKind == JsonValueKind.Object && sample.GetProperty("actions").EnumerateArray().Any(a => a.GetProperty("key").GetString() == "add-suffix" && a.GetProperty("table").GetString() == "ItemInfo" && a.GetProperty("changesData").GetBoolean()),
              "a row action names its table and says it changes data");
        var rep = await DbSend(HttpMethod.Post, "api/plugins/Sample/repeat", new { values = new Dictionary<string, string> { ["word"] = "ok", ["times"] = "3", ["shout"] = "true" } });
        Check(rep.StatusCode == HttpStatusCode.OK && (await ReadJson(rep)).GetProperty("message").GetString() == "OK OK OK", "a global action runs with its parameters");
        Check((await ReadJson(await DbSend(HttpMethod.Post, "api/plugins/Sample/repeat", new { values = new Dictionary<string, string>() }))).GetProperty("message").GetString() == "hi hi",
              "missing parameters take their defaults");
        Check((await DbSend(HttpMethod.Post, "api/plugins/Sample/repeat", new { values = new Dictionary<string, string> { ["times"] = "x" } })).StatusCode == HttpStatusCode.BadRequest, "a parameter of the wrong kind is refused (400)");
        var cnt = await ReadJson(await DbSend(HttpMethod.Post, "api/plugins/Sample/count-items", new { values = new Dictionary<string, string> { ["type"] = "Ring" } }));
        Check(cnt.GetProperty("message").GetString()!.Contains("of type Ring"), $"an action reads the editor's game data ({cnt.GetProperty("message").GetString()})");
        var failed = await DbSend(HttpMethod.Post, "api/plugins/Sample/fail", new { });
        var crashed = await DbSend(HttpMethod.Post, "api/plugins/Sample/crash", new { });
        Check((int)failed.StatusCode == 422 && (await ReadJson(failed)).GetProperty("message").GetString() == "The sample says no." && (int)crashed.StatusCode == 422
              && (await ReadJson(crashed)).GetProperty("message").GetString()!.Contains("boom"), "a failing or crashing action is reported (422), the server keeps running");
        Check((await DbSend(HttpMethod.Post, "api/plugins/Sample/add-suffix", new { values = new Dictionary<string, string> { ["suffix"] = "!" } })).StatusCode == HttpStatusCode.BadRequest,
              "a row action needs its table and row");
        Check((await DbSend(HttpMethod.Post, "api/plugins/Sample/add-suffix", new { table = "ItemInfo", index = ringIdx, values = new Dictionary<string, string>() })).StatusCode == HttpStatusCode.BadRequest,
              "a required parameter must be given");
        var suffixed = await DbSend(HttpMethod.Post, "api/plugins/Sample/add-suffix", new { table = "ItemInfo", index = ringIdx, values = new Dictionary<string, string> { ["suffix"] = " +1" } });
        var ringNow = (await ReadJson(await Get(http, $"api/db/ItemInfo/{ringIdx}", token))).GetProperty("row");
        Check(suffixed.StatusCode == HttpStatusCode.OK && ringNow.GetProperty("ItemName").GetString() == "Web Ring +1" && (await ReadJson(suffixed)).GetProperty("status").GetProperty("dirty").GetBoolean(),
              $"a row action changes the row in the editor, which then has unsaved changes ({(int)suffixed.StatusCode} {await suffixed.Content.ReadAsStringAsync()} / {ringNow.GetProperty("ItemName")})");
        await DbSend(HttpMethod.Put, $"api/db/ItemInfo/{ringIdx}", new { values = new Dictionary<string, object> { ["ItemName"] = "Web Ring" } });
        Check((await DbSend(HttpMethod.Post, "api/plugins/Nope/x", new { })).StatusCode == HttpStatusCode.NotFound && (await DbSend(HttpMethod.Post, "api/plugins/Sample/nope", new { })).StatusCode == HttpStatusCode.NotFound,
              "unknown plugins and actions are 404");
        Check((await Get(http, "api/plugins", "")).StatusCode == HttpStatusCode.Unauthorized, "the plugin list needs a login");
        Check((await http.GetStringAsync("app.html")).Contains("js/pages/plugins.js") && (await http.GetStringAsync("js/pages/db.js")).Contains("PluginActions.forRow"),
              "the plugins page is loaded and the content editor shows row actions");

        var badBatch = await DbSend(HttpMethod.Post, "api/db/ItemInfo/batch", new { rows = new object[] {
            new { index = (int?)null, values = new Dictionary<string, object> { ["ItemName"] = "Batch Gem 2" } },
            new { index = (int?)ringIdx, values = new Dictionary<string, object> { ["Price"] = "x" } } } });
        Check(badBatch.StatusCode == HttpStatusCode.BadRequest && (await DbRows("ItemInfo", "&q=Batch Gem 2")).GetProperty("matched").GetInt32() == 0, "a batch with one bad row applies nothing");
        var batch = await ReadJson(await DbSend(HttpMethod.Post, "api/db/ItemInfo/batch", new { rows = new object[] {
            new { index = (int?)null, values = new Dictionary<string, object> { ["ItemName"] = "Batch Gem" } },
            new { index = (int?)ringIdx, values = new Dictionary<string, object> { ["Price"] = 5 } } } }));
        Check(batch.GetProperty("created").GetInt32() == 1 && batch.GetProperty("updated").GetInt32() == 1, "a batch updates and creates rows");
        int gemIdx = RowIndex(await DbRows("ItemInfo"), "Batch Gem");

        var delRunning = await DbSend(HttpMethod.Delete, $"api/db/ItemInfo/{gemIdx}");
        Check(delRunning.StatusCode == HttpStatusCode.Conflict && (await ReadJson(delRunning)).GetProperty("error").GetString() == "not_stopped", "deleting while the world runs is refused");
        var encDirty = await PostEnc(new { enabled = true });
        Check(encDirty.StatusCode == HttpStatusCode.Conflict && (await ReadJson(encDirty)).GetProperty("error").GetString() == "editor_unsaved", "encryption waits for unsaved editor changes");
        var save1 = await DbSend(HttpMethod.Post, "api/db/save");
        var save1Body = await ReadJson(save1);
        Check(save1.StatusCode == HttpStatusCode.OK && !save1Body.GetProperty("status").GetProperty("dirty").GetBoolean(), "save writes System.db");
        // P1-24: saving while the world runs applies the changes to the running game.
        var hot1 = save1Body.GetProperty("hot");
        Check(hot1.GetProperty("worldRunning").GetBoolean() && hot1.GetProperty("fields").GetInt32() >= 2 && hot1.GetProperty("errors").GetArrayLength() == 0,
            $"hot apply: changed fields are set on the running game ({hot1.GetProperty("fields").GetInt32()} fields)");
        var elixirLive = await ReadJson(await Get(http, "api/lookup/items?q=Elixir", token));
        Check(elixirLive.GetArrayLength() == 1 && elixirLive[0].GetProperty("index").GetInt32() == potionIdx, "hot apply: the running game uses the new item name without a restart");
        var restart1 = hot1.GetProperty("restart").EnumerateArray().ToList();
        // Decision 12 ①: new items and monsters go into the running game at once; clients see them once they have the new data.
        Check(!restart1.Any(r => r.GetProperty("type").GetString() is "ItemInfo" or "MonsterInfo") && hot1.GetProperty("heldBack").GetInt32() >= 3
              && (await ReadJson(await Get(http, "api/lookup/items?q=Web Ring", token))).EnumerateArray().Any(r => r.GetProperty("index").GetInt32() == ringIdx),
            $"hot apply: new items and monsters are added to the running game, held back from clients without the new data ({hot1.GetProperty("heldBack").GetInt32()} rows)");
        Check(!restart1.Any(r => r.GetProperty("type").GetString() == "DropInfo"),
            "hot apply: a new drop row pointing at a new monster is added too (no restart)");
        Check((await DbSend(HttpMethod.Post, "api/db/save")).StatusCode == HttpStatusCode.Conflict, "saving with nothing pending returns 409");

        // P1-23: the trimmed client data package, downloadable without signing in, rebuilt when System.db changes.
        var cdManifest1 = await http.GetAsync("client-data/manifest.json");
        var cd1 = await ReadJson(cdManifest1);
        string savedVersion = save1Body.GetProperty("version").GetString()!;
        Check(cdManifest1.StatusCode == HttpStatusCode.OK && cd1.GetProperty("dataVersion").GetString() == savedVersion && cd1.GetProperty("profile").GetInt32() >= 1,
            $"client data manifest is public and has the saved data version ({savedVersion})");
        var cdFile = await http.GetAsync("client-data/System.db");
        byte[] cdBytes = await cdFile.Content.ReadAsByteArrayAsync();
        string cdHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cdBytes)).ToLowerInvariant();
        Check(cdFile.StatusCode == HttpStatusCode.OK && cdHash == cd1.GetProperty("sha256").GetString() && cdBytes.Length == cd1.GetProperty("size").GetInt64(),
            $"client data file matches the manifest ({cdBytes.Length} bytes)");
        var cdAgain = new HttpRequestMessage(HttpMethod.Get, "client-data/System.db");
        cdAgain.Headers.TryAddWithoutValidation("If-None-Match", $"\"{cdHash}\"");
        Check((await http.SendAsync(cdAgain)).StatusCode == HttpStatusCode.NotModified, "an unchanged client data file answers 304 to its ETag");
        Check((await http.GetAsync("api/clientdata")).StatusCode == HttpStatusCode.Unauthorized, "client data status for admins requires login");
        var cdBuild = await Send(http, HttpMethod.Post, "api/clientdata/build", token);
        Check(cdBuild.StatusCode == HttpStatusCode.OK && (await ReadJson(cdBuild)).GetProperty("manifest").GetProperty("sha256").GetString() == cdHash,
            "rebuilding the package from the same System.db gives the same file");
        await DbSend(HttpMethod.Put, $"api/db/ItemInfo/{potionIdx}", new { values = new Dictionary<string, object> { ["Price"] = 78 } });
        string version2 = (await ReadJson(await DbSend(HttpMethod.Post, "api/db/save"))).GetProperty("version").GetString()!;
        var cd2 = await ReadJson(await http.GetAsync("client-data/manifest.json"));
        Check(cd2.GetProperty("dataVersion").GetString() == version2 && version2 != savedVersion && cd2.GetProperty("sha256").GetString() != cdHash
              && cd2.GetProperty("tables").EnumerateArray().Count(t => t.GetProperty("sha256").GetString() != cd1.GetProperty("tables").EnumerateArray().First(o => o.GetProperty("name").GetString() == t.GetProperty("name").GetString()).GetProperty("sha256").GetString()) is >= 1 and <= 2,
            $"after a save the package follows the new data version ({version2}); only the changed tables get new hashes");

        // P1-19 setup: turn on the legacy web server (receives System.db pushes) for the next world start.
        int syncPort = TestServer.FreePort(), buyPort = TestServer.FreePort(), ipnPort = TestServer.FreePort();
        string syncPrefix = $"http://localhost:{syncPort}/Command/";
        string clientDir = Path.Combine(server.Folder, "FakeClient");
        Directory.CreateDirectory(clientDir);
        const string SyncKeyValue = "sync-key-0123456789";
        var syncCfg = await PutConfig(token, new Dictionary<string, object> {
            ["EnableWebServer"] = true, ["WebPrefix"] = syncPrefix, ["BuyPrefix"] = $"http://localhost:{buyPort}/", ["IPNPrefix"] = $"http://localhost:{ipnPort}/",
            ["AllowSystemDBSync"] = true, ["SyncKey"] = SyncKeyValue, ["SyncRemotePreffix"] = syncPrefix, ["ClientPath"] = clientDir });
        Check(syncCfg.StatusCode == HttpStatusCode.OK, $"sync settings saved (got {(int)syncCfg.StatusCode} {await syncCfg.Content.ReadAsStringAsync()})");
        await Send(http, HttpMethod.Post, "api/server/stop", token);
        Check(await WaitState("stopped", 30), "world stopped for deletes and inserts");
        var delUsed = await DbSend(HttpMethod.Delete, $"api/db/ItemInfo/{potionIdx}");
        var delUsedBody = await ReadJson(delUsed);
        Check(delUsed.StatusCode == HttpStatusCode.Conflict && delUsedBody.GetProperty("references").TryGetProperty("UserItem", out _), "a row player items use cannot be deleted (409 referenced, UserItem)");
        var delRing = await DbSend(HttpMethod.Delete, $"api/db/ItemInfo/{ringIdx}");
        Check(delRing.StatusCode == HttpStatusCode.Conflict && (await ReadJson(delRing)).GetProperty("children").GetProperty("DropInfo").GetInt32() == 1,
            "deleting a row that owns child rows asks for confirmation (409 has_children: DropInfo ×1)");
        var delMonster = await DbSend(HttpMethod.Delete, $"api/db/MonsterInfo/{monsterIdx}");
        Check(delMonster.StatusCode == HttpStatusCode.Conflict, "the monster with a drop row also asks first");
        var delRingYes = await DbSend(HttpMethod.Delete, $"api/db/ItemInfo/{ringIdx}?cascade=true");
        Check(delRingYes.StatusCode == HttpStatusCode.OK && (await DbRows("DropInfo", $"&where=Monster:{monsterIdx}")).GetProperty("matched").GetInt32() == 0,
            "with cascade=true the row and its child rows are deleted");
        Check((await DbSend(HttpMethod.Delete, $"api/db/ItemInfo/{gemIdx}")).StatusCode == HttpStatusCode.OK && (await Get(http, $"api/db/ItemInfo/{gemIdx}", token)).StatusCode == HttpStatusCode.NotFound,
            "an unused row is deleted");
        // P9-12: several rows at once
        var three = (await ReadJson(await DbSend(HttpMethod.Post, "api/db/ItemInfo/batch", new { rows = new object[] {
            new { values = new Dictionary<string, object> { ["ItemName"] = "Many One" } }, new { values = new Dictionary<string, object> { ["ItemName"] = "Many Two" } } } }))).GetProperty("created").GetInt32();
        var several = (await DbRows("ItemInfo", "&q=Many")).GetProperty("items").EnumerateArray().Select(r => r.GetProperty("index").GetInt32()).ToList();
        int manyMonster = (await ReadJson(await DbSend(HttpMethod.Post, "api/db/MonsterInfo", new { values = new Dictionary<string, object> { ["MonsterName"] = "Many Slime" } }))).GetProperty("row").GetProperty("index").GetInt32();
        await DbSend(HttpMethod.Post, "api/db/DropInfo", new { values = new Dictionary<string, object> { ["Monster"] = manyMonster, ["Item"] = several[0], ["Chance"] = 5 } });
        var manyIds = new { indexes = several.Append(potionIdx).ToArray() };
        var manyRows = (await ReadJson(await DbSend(HttpMethod.Post, "api/db/ItemInfo/rows", new { indexes = manyIds.indexes.Append(999999).ToArray() }))).EnumerateArray().ToList();
        Check(manyRows.Select(r => r.GetProperty("index").GetInt32()).OrderBy(i => i).SequenceEqual(manyIds.indexes.OrderBy(i => i)) && manyRows.All(r => r.TryGetProperty("ItemName", out _)),
            "ticked rows can be read again as they are now; one that is gone is left out");
        var manyAsk = await DbSend(HttpMethod.Post, "api/db/ItemInfo/delete-batch", manyIds);
        Check(three == 2 && several.Count == 2 && manyAsk.StatusCode == HttpStatusCode.Conflict && (await ReadJson(manyAsk)).GetProperty("children").GetProperty("DropInfo").GetInt32() == 1
              && (await DbRows("ItemInfo", "&q=Many")).GetProperty("matched").GetInt32() == 2, "deleting several rows asks first when child rows go with them; nothing is deleted yet");
        var manyDone = await ReadJson(await DbSend(HttpMethod.Post, "api/db/ItemInfo/delete-batch", new { manyIds.indexes, cascade = true }));
        Check(manyDone.GetProperty("deleted").GetArrayLength() == 2 && manyDone.GetProperty("used").GetArrayLength() == 1 && manyDone.GetProperty("used")[0].GetProperty("index").GetInt32() == potionIdx
              && manyDone.GetProperty("used")[0].GetProperty("references").TryGetProperty("UserItem", out _) && (await DbRows("DropInfo", $"&where=Monster:{manyMonster}")).GetProperty("matched").GetInt32() == 0,
              $"the free rows go with their child rows; one that players use stays and says why ({manyDone.GetProperty("used")})");
        Check((await DbSend(HttpMethod.Post, "api/db/ItemInfo/delete-batch", new { indexes = Array.Empty<int>() })).StatusCode == HttpStatusCode.BadRequest
              && (await DbSend(HttpMethod.Post, "api/db/MonsterInfo/delete-batch", new { indexes = new[] { manyMonster } })).StatusCode == HttpStatusCode.OK, "no rows is 400; a single one works too");
        var insDirty = await DbSend(HttpMethod.Post, "api/db/ItemInfo", new { values = new Dictionary<string, object> { ["ItemName"] = "Inserted Axe" }, after = swordIdx });
        Check(insDirty.StatusCode == HttpStatusCode.Conflict && (await ReadJson(insDirty)).GetProperty("error").GetString() == "editor_unsaved", "insert waits until pending changes are saved");
        await DbSend(HttpMethod.Post, "api/db/save");
        var ins = await DbSend(HttpMethod.Post, "api/db/ItemInfo", new { values = new Dictionary<string, object> { ["ItemName"] = "Inserted Axe", ["ItemType"] = "Weapon" }, after = swordIdx });
        var insBody = await ReadJson(ins);
        Check(ins.StatusCode == HttpStatusCode.OK && insBody.GetProperty("row").GetProperty("index").GetInt32() == swordIdx + 1 && !insBody.GetProperty("status").GetProperty("dirty").GetBoolean(),
            "insert after a row takes the next index and is saved at once");
        var items1 = await DbRows("ItemInfo");
        Check(RowIndex(items1, "Test Elixir") == potionIdx + 1 && RowIndex(items1, "Test Sword") == swordIdx, "later rows are renumbered, earlier ones keep their index");

        await Send(http, HttpMethod.Post, "api/server/start", token);
        Check(await WaitState("running", 60), "world starts on the edited game data");

        // System.db distribution (P1-19)
        Check((await http.GetAsync("api/sync")).StatusCode == HttpStatusCode.Unauthorized, "/api/sync requires login");
        var syncStatus = await ReadJson(await Get(http, "api/sync", token));
        Check(syncStatus.GetProperty("keyUsable").GetBoolean() && syncStatus.GetProperty("receiveEnabled").GetBoolean() && syncStatus.GetProperty("clientPathExists").GetBoolean()
              && !syncStatus.GetRawText().Contains(SyncKeyValue), "sync status shows the setup without the key");
        var local = await Send(http, HttpMethod.Post, "api/sync/local", token);
        string sysDb = Path.Combine(server.Folder, "Database", "System.db");
        Check(local.StatusCode == HttpStatusCode.OK && File.ReadAllBytes(Path.Combine(clientDir, "Data", "System.db")).SequenceEqual(File.ReadAllBytes(sysDb)),
            "System.db is copied into the client's Data folder");
        string backups = Path.Combine(server.Folder, "Backup", "System");
        DateTime pushStart = DateTime.UtcNow.AddSeconds(-1);
        byte[] beforePush = File.ReadAllBytes(sysDb);
        var push = await Send(http, HttpMethod.Post, "api/sync/remote", token);
        Check(push.StatusCode == HttpStatusCode.OK && (await ReadJson(push)).GetProperty("bytes").GetInt32() == beforePush.Length,
            $"System.db is pushed to the remote web server (here: itself) (got {(int)push.StatusCode})");
        Check(File.ReadAllBytes(sysDb).SequenceEqual(beforePush) && Directory.Exists(backups) && Directory.GetFiles(backups, "System *").Any(f => File.GetLastWriteTimeUtc(f) >= pushStart),
            "the receiving side kept a backup and wrote the same file");
        using (var raw = new HttpClient())
        {
            var wrongKey = await raw.PostAsync($"{syncPrefix}?Type=SystemDBSync&Key=wrong-key-123", new ByteArrayContent(new byte[] { 1, 2, 3 }));
            Check(wrongKey.StatusCode == HttpStatusCode.BadRequest && File.ReadAllBytes(sysDb).SequenceEqual(beforePush), "a push with the wrong key is refused and changes nothing");
            await PutConfig(token, new Dictionary<string, object> { ["SyncKey"] = "short" });
            var weakSend = await Send(http, HttpMethod.Post, "api/sync/remote", token);
            Check(weakSend.StatusCode == HttpStatusCode.Conflict && (await ReadJson(weakSend)).GetProperty("error").GetString() == "weak_sync_key", "pushing with a weak key is refused");
            var weakReceive = await raw.PostAsync($"{syncPrefix}?Type=SystemDBSync&Key=short", new ByteArrayContent(new byte[] { 1, 2, 3 }));
            Check(weakReceive.StatusCode == HttpStatusCode.Unauthorized && File.ReadAllBytes(sysDb).SequenceEqual(beforePush), "the receiver refuses pushes while its key is weak, even with the right key");
        }
        await DbSend(HttpMethod.Put, $"api/db/ItemInfo/{swordIdx}", new { values = new Dictionary<string, object> { ["Price"] = 1 } });
        var dirtyPush = await Send(http, HttpMethod.Post, "api/sync/local", token);
        Check(dirtyPush.StatusCode == HttpStatusCode.Conflict && (await ReadJson(dirtyPush)).GetProperty("error").GetString() == "editor_unsaved", "sync waits for unsaved editor changes");
        var liveElixir = await ReadJson(await Get(http, "api/lookup/items?q=Elixir", token));
        Check(liveElixir.GetArrayLength() == 1 && liveElixir[0].GetProperty("index").GetInt32() == potionIdx + 1, "the game now uses the saved data (renamed row at its new index)");
        var heroRow = (await ReadJson(await Get(http, "api/characters?q=Hero", token))).GetProperty("items")[0];
        var heroItems = await ReadJson(await Get(http, $"api/characters/{heroRow.GetProperty("index").GetInt32()}", token));
        Check(heroItems.GetProperty("storage").EnumerateArray().Any(i => i.GetProperty("name").GetString() == "Test Elixir")
              && heroItems.GetProperty("equipment").EnumerateArray().Any(i => i.GetProperty("name").GetString() == "Test Sword"),
            "player items still point at the right rows after the insert (storage: Test Elixir, weapon: Test Sword)");
        var mailAfter = await ReadJson(await Get(http, "api/userdata/sales?q=" + Uri.EscapeDataString(player.Email), token));
        Check(mailAfter.GetProperty("items")[0].GetProperty("item").GetString() == "Test Elixir", "other user records (store sales) were renumbered too");

        await DbSend(HttpMethod.Put, $"api/db/ItemInfo/{swordIdx}", new { values = new Dictionary<string, object> { ["ItemName"] = "Scratch" } });
        var discard = await ReadJson(await DbSend(HttpMethod.Post, "api/db/discard"));
        Check(!discard.GetProperty("dirty").GetBoolean() && RowIndex(await DbRows("ItemInfo"), "Test Sword") == swordIdx, "discard drops unsaved edits");
        // P1-16: JSON export / import round trip
        async Task<HttpResponseMessage> ImportJson(string type, string json)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"api/db/{type}/import") { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await http.SendAsync(request);
        }
        int itemCount = (await DbRows("ItemInfo")).GetProperty("total").GetInt32();
        var export1 = await Get(http, "api/db/ItemInfo/export", token);
        string json1 = await export1.Content.ReadAsStringAsync();
        var exported = JsonDocument.Parse(json1).RootElement;
        Check(export1.StatusCode == HttpStatusCode.OK && exported.GetArrayLength() == itemCount && json1.Contains("Test Elixir")
              && (export1.Content.Headers.ContentDisposition?.FileName ?? "").Contains("ItemInfo"), "export gives every row as a JSON file");
        var exportOne = JsonDocument.Parse(await (await Get(http, $"api/db/ItemInfo/export?indexes={swordIdx}", token)).Content.ReadAsStringAsync()).RootElement;
        Check(exportOne.GetArrayLength() == 1 && exportOne[0].GetProperty("ItemName").GetString() == "Test Sword", "export of chosen rows");
        var reimport = await ImportJson("ItemInfo", json1);
        var reimportBody = await ReadJson(reimport);
        Check(reimport.StatusCode == HttpStatusCode.OK && reimportBody.GetProperty("rows").GetInt32() == itemCount && reimportBody.GetProperty("created").GetInt32() == 0,
            "importing the export matches every row (no new rows)");
        string json2 = await (await Get(http, "api/db/ItemInfo/export", token)).Content.ReadAsStringAsync();
        Check(json2 == json1, "round trip: export → import → export is identical");
        var dirtyImport = await ImportJson("ItemInfo", json1);
        Check(dirtyImport.StatusCode == HttpStatusCode.Conflict && (await ReadJson(dirtyImport)).GetProperty("error").GetString() == "editor_unsaved", "import waits for pending changes");
        await DbSend(HttpMethod.Post, "api/db/discard");

        var node = System.Text.Json.Nodes.JsonNode.Parse(json1)!.AsArray();
        var swordNode = node.First(n => n!["ItemName"]!.GetValue<string>() == "Test Sword")!;
        swordNode["Price"] = 4321;
        var gemNode = System.Text.Json.Nodes.JsonNode.Parse(swordNode.ToJsonString())!;
        gemNode["ItemName"] = "Imported Gem";
        node.Add(gemNode);
        var changed = await ReadJson(await ImportJson("ItemInfo", node.ToJsonString()));
        var afterImport = await DbRows("ItemInfo");
        var swordRow = afterImport.GetProperty("items").EnumerateArray().First(r => r.GetProperty("label").GetString() == "Test Sword");
        Check(changed.GetProperty("created").GetInt32() == 1 && swordRow.GetProperty("Price").GetInt32() == 4321 && afterImport.GetProperty("total").GetInt32() == itemCount + 1,
            "import updates matching rows (by name) and adds new ones");
        await DbSend(HttpMethod.Post, "api/db/discard");

        var broken = await ImportJson("ItemInfo", "[{\"ItemName\": \"Broken\", \"ItemType\": \"NotAType\"}]");
        Check(broken.StatusCode == HttpStatusCode.BadRequest && (await ReadJson(broken)).GetProperty("error").GetString() == "import_failed", "a bad file is refused (400 import_failed)");
        var afterBroken = await DbRows("ItemInfo");
        Check(afterBroken.GetProperty("total").GetInt32() == itemCount && !(await ReadJson(await Get(http, "api/db/status", token))).GetProperty("dirty").GetBoolean(),
            "a failed import leaves the editor unchanged");
        Check((await ImportJson("ItemInfo", "not json")).StatusCode == HttpStatusCode.BadRequest, "text that is not JSON is refused");

        var dbLog = await ReadJson(await Get(http, "api/logs/system?limit=400", token));
        var dbLines = dbLog.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString() ?? "").ToList();
        Check(dbLines.Any(l => l.Contains("[Web Admin] Edit ItemInfo")) && dbLines.Any(l => l.Contains("[Web Admin] Insert ItemInfo")) && dbLines.Any(l => l.Contains("Game data saved")),
            "editor actions are logged");

        // Graceful shutdown
        string usersDb = Path.Combine(server.Folder, "Database", "Users.db");
        DateTime beforeExit = DateTime.UtcNow;
        await Task.Delay(50);
        var exitedCleanly = await server.ExitAsync();
        Check(exitedCleanly, "console 'exit' stops the server");
        Check(server.ExitCode == 0, $"exit code 0 (got {server.ExitCode})");
        // Holds because the restart above reloads data and loading marks user objects changed; see the note at the stop check.
        Check(File.Exists(usersDb) && File.GetLastWriteTimeUtc(usersDb) > beforeExit, "Users.db written during shutdown (newer than the exit command)");
        string ini = File.ReadAllText(Path.Combine(server.Folder, "Server.ini"));
        // The test wrote only some keys; MapPath proves the server itself rewrote the file on shutdown.
        string logFile = Path.Combine(server.Folder, "Logs.txt");
        Check(File.Exists(logFile) && File.ReadAllText(logFile).Contains("Shutdown requested from console"), "Logs.txt is written in console mode, including the final lines before exit");
        Check(!Directory.EnumerateFiles(server.Folder).Any(f => Path.GetFileName(f).StartsWith(".\\")), "no file names with a literal .\\ prefix");
        Check(ini.Contains("MapPath=") && ini.Contains("[WebAdmin]") && ini.Contains($"WebAdminPort={server.WebPort}"), "Server.ini rewritten on shutdown, including the [WebAdmin] section");
        Check(ini.Contains("ExperienceRate=50") && ini.Contains("StarterGuildName=Newbies") && ini.Contains("WebAdminBindAddress=127.0.0.1"), "settings changed on the web survive shutdown");

        bool reachable;
        try { await http.GetAsync("api/health").WaitAsync(TimeSpan.FromSeconds(3)); reachable = true; }
        catch { reachable = false; }
        Check(!reachable, "web admin is closed after shutdown");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"  FAIL unexpected: {ex.GetType().Name}: {ex.Message}");
    }
    if (failures > 0) { server.DumpOutput(); keptFolders.Add(server.Folder); server.KeepFolder = true; }
}

// ---------- Client versions: several builds allowed (Windows and Mac clients are different builds) ----------
{
    string vdir = Path.Combine(Path.GetTempPath(), "zircon-versions-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(vdir);
    string winDll = Path.Combine(vdir, "win.dll"), macDll = Path.Combine(vdir, "mac.dll");
    File.WriteAllText(winDll, "windows build"); File.WriteAllText(macDll, "mac build");
    byte[] Sha(string f) => System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f));
    await using (var server = await TestServer.StartAsync(serverCoreDir, $"CheckVersion=True\r\nVersionPath={winDll};{macDll};{Path.Combine(vdir, "missing.dll")}\r\n", "", admin))
    {
        async Task<string> TryVersion(byte[] hash)
        {
            await using var b = await GameBot.ConnectAsync(server.GamePort);
            await b.WaitAsync<G.CheckVersion>(null, TimeSpan.FromSeconds(10));
            b.Send(new G.Version { ClientHash = hash });
            try { await b.WaitAsync<G.GoodVersion>(null, TimeSpan.FromSeconds(4)); return "good"; } catch (Exception) { }
            try { return (await b.WaitAsync<G.Disconnect>(null, TimeSpan.FromSeconds(2))).Reason.ToString(); } catch (Exception) { return "no answer"; }
        }
        string winAns = await TryVersion(Sha(winDll));
        string macAns = await TryVersion(Sha(macDll));
        string otherAns = await TryVersion(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("someone else")));
        Check(winAns == "good" && macAns == "good", $"VersionPath with several client builds (a;b): each build is let in ({winAns}, {macAns})");
        Check(otherAns == nameof(DisconnectReason.WrongVersion), $"a client of another build is refused ({otherAns}); a missing file in the list is skipped");
        await using (var b = await GameBot.ConnectAsync(server.GamePort))
        {
            await b.WaitAsync<G.CheckVersion>(null, TimeSpan.FromSeconds(10));
            b.Send(new G.Version { ClientHash = new byte[32] });
            var bye = await b.WaitAsync<G.Disconnect>(null, TimeSpan.FromSeconds(5));
            Check(bye.Reason == DisconnectReason.WrongVersion && string.IsNullOrEmpty(bye.UpdateUrl), "P2-16: with no patch site set, the refused client is told none (its Launcher keeps its own)");
        }
        // A client of another build sends Login under a number this server reads as another packet: the server cannot read
        // it and closes the connection. That used to leave nothing in the log (the player was just back at the login screen).
        await using (var b = await GameBot.ConnectAsync(server.GamePort))
        {
            await b.WaitAsync<G.CheckVersion>(null, TimeSpan.FromSeconds(10));
            b.Send(new G.Version { ClientHash = Sha(winDll) });
            await b.WaitAsync<G.GoodVersion>(null, TimeSpan.FromSeconds(5));
            // What the Mac client one build older sent: a Login under the number this server gives S.Login.
            short id = (short)Library.Network.Packet.PacketTypes.ToList().IndexOf(typeof(Library.Network.ServerPackets.Login));
            byte[] login = new Library.Network.ClientPackets.Login { EMailAddress = "someone@example.test", Password = "password1", CheckSum = "device" }.GetPacketBytes();
            login[4] = (byte)id; login[5] = (byte)(id >> 8);
            b.SendRaw(login);
            string logFile = Path.Combine(server.Folder, "Logs.txt"); bool logged = false;
            for (int i = 0; i < 50 && !logged; i++)
            {
                await Task.Delay(200);
                try { using var fs = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); logged = new StreamReader(fs).ReadToEnd().Contains("[Packet] Could not read a packet from"); } catch (IOException) { }
            }
            Check(logged, "a packet the server cannot read (a client of another build) is logged, with what to do");
        }
    }

    // Patches for other systems, the patch-only port, and the patch's clients let in without editing VersionPath.
    string pclient = Path.Combine(vdir, "client"), pmac = Path.Combine(vdir, "mac-arm64"), pout = Path.Combine(vdir, "out");
    string macDllPath = Path.Combine(pmac, "Zircon.app", "Contents", "MacOS", "Zircon.dll");
    Directory.CreateDirectory(Path.Combine(pclient, "Data")); Directory.CreateDirectory(Path.Combine(pclient, "Map")); Directory.CreateDirectory(Path.GetDirectoryName(macDllPath)!);
    File.WriteAllText(Path.Combine(pclient, "Zircon.dll"), "windows patch build");
    File.WriteAllText(Path.Combine(pclient, "Zircon.exe"), "windows exe");
    File.WriteAllBytes(Path.Combine(pclient, "Data", "Interface.Zl"), Enumerable.Repeat((byte)5, 5000).ToArray());
    File.WriteAllText(Path.Combine(pclient, "Map", "0.map"), "map");
    File.WriteAllText(macDllPath, "mac patch build");
    File.WriteAllText(Path.Combine(pmac, "Zircon.app", "Contents", "MacOS", "Zircon"), "mac exe");
    File.WriteAllText(Path.Combine(pmac, "Zircon.apk"), "android package"); // phase 10
    File.WriteAllText(Path.Combine(pmac, "ZirconIOS.dll"), "ios program");
    int patchPort = TestServer.FreePort();
    string patchSection = $"[Patch]\r\nPatchClientFolder={pclient}\r\nPatchOutputFolder={pout}\r\nPatchServeHttp=True\r\nPatchPlatformFolders=mac-arm64={pmac};Bad Name=x\r\n"
        + $"PatchHttpPort={patchPort}\r\nPatchHttpBindAddress=127.0.0.1\r\n";
    await using (var server = await TestServer.StartWithSectionsAsync(serverCoreDir, $"CheckVersion=True\r\nVersionPath={winDll}\r\nMasterPassword={MasterPassword}\r\n", "", patchSection, admin))
    {
        async Task<string> TryVersion(byte[] hash)
        {
            await using var b = await GameBot.ConnectAsync(server.GamePort);
            await b.WaitAsync<G.CheckVersion>(null, TimeSpan.FromSeconds(10));
            b.Send(new G.Version { ClientHash = hash });
            try { await b.WaitAsync<G.GoodVersion>(null, TimeSpan.FromSeconds(4)); return "good"; } catch (Exception) { }
            try { return (await b.WaitAsync<G.Disconnect>(null, TimeSpan.FromSeconds(2))).Reason.ToString(); } catch (Exception) { return "no answer"; }
        }
        async Task<string?> UpdateUrl()
        {
            await using var b = await GameBot.ConnectAsync(server.GamePort);
            await b.WaitAsync<G.CheckVersion>(null, TimeSpan.FromSeconds(10));
            b.Send(new G.Version { ClientHash = new byte[32] });
            var bye = await b.WaitAsync<G.Disconnect>(null, TimeSpan.FromSeconds(5));
            return bye.Reason == DisconnectReason.WrongVersion ? bye.UpdateUrl : "reason " + bye.Reason;
        }
        string? ownUrl = await UpdateUrl();
        Check(ownUrl == $"http://127.0.0.1:{patchPort}/patch/", $"P2-16: a refused client is told this server's patch port, at the address it connected to ({ownUrl})");
        string a1 = await TryVersion(Sha(winDll)), a2 = await TryVersion(Sha(Path.Combine(pclient, "Zircon.dll"))), a3 = await TryVersion(Sha(macDllPath));
        string apk = await TryVersion(Sha(Path.Combine(pmac, "Zircon.apk")));
        string ios = await TryVersion(Sha(Path.Combine(pmac, "ZirconIOS.dll")));
        Check(apk == "good" && ios == "good", $"phase 10: the Android package and the iOS program in a system's patch folder are let in too ({apk}, {ios})");
        Check(a1 == "good" && a2 == "good" && a3 == "good", $"the clients in the patch folders (Windows Zircon.dll, the Mac's Zircon.app) are let in besides VersionPath ({a1}, {a2}, {a3})");

        string token = (await Master(server.Http, MasterPassword)).Token!;
        async Task<JsonElement> Api(HttpMethod m, string path)
        {
            var req = new HttpRequestMessage(m, path); req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var res = await server.Http.SendAsync(req); string text = await res.Content.ReadAsStringAsync();
            return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
        }
        // P2-16: the patch may live anywhere (another site, cloud storage, a CDN); {host} is the server address.
        async Task<HttpStatusCode> SetDownloadUrl(string url)
        {
            var req = new HttpRequestMessage(HttpMethod.Put, "api/config") { Content = JsonContent.Create(new { values = new Dictionary<string, object> { ["PatchDownloadUrl"] = url } }) };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return (await server.Http.SendAsync(req)).StatusCode;
        }
        var setCdn = await SetDownloadUrl("https://cdn.example.com/zircon/{host}/patch");
        string? cdnUrl = await UpdateUrl();
        await SetDownloadUrl("ftp://example.com/patch/");
        string? badUrl = await UpdateUrl();
        await SetDownloadUrl("");
        Check(setCdn == HttpStatusCode.OK && cdnUrl == "https://cdn.example.com/zircon/127.0.0.1/patch/" && string.IsNullOrEmpty(badUrl),
              $"P2-16: PatchDownloadUrl sends the client to another site at once ({{host}} filled in, a slash added); a non-http address is not sent ({cdnUrl}, {badUrl ?? "none"})");
        async Task<JsonElement> Build()
        {
            await Api(HttpMethod.Post, "api/patch/build");
            for (int i = 0; i < 100; i++)
            {
                var st = await Api(HttpMethod.Get, "api/patch");
                if (st.GetProperty("running").ValueKind == JsonValueKind.Null && st.GetProperty("last").ValueKind == JsonValueKind.Object) return st;
                await Task.Delay(200);
            }
            return default;
        }
        var built = await Build();
        var plat = built.GetProperty("platforms");
        Check(plat.GetArrayLength() == 1 && plat[0].GetProperty("name").GetString() == "mac-arm64" && built.GetProperty("last").GetProperty("platforms").GetArrayLength() == 1,
              $"each system in PatchPlatformFolders gets its own patch (a bad name is skipped): {plat}");

        using var patchHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{patchPort}/"), Timeout = TimeSpan.FromSeconds(10) };
        var macList = PatchBuilder.ReadList(new MemoryStream(await patchHttp.GetByteArrayAsync("patch/mac-arm64/PList.Bin"))).Select(f => f.FileName).ToList();
        var winList = PatchBuilder.ReadList(new MemoryStream(await patchHttp.GetByteArrayAsync("patch/PList.Bin"))).Select(f => f.FileName).ToList();
        Check(macList.Contains(@"Data\Interface.Zl") && macList.Contains(@"Map\0.map") && macList.Contains(@"Zircon.app\Contents\MacOS\Zircon.dll")
              && !macList.Contains("Zircon.exe") && !macList.Contains("Zircon.dll") && winList.Contains("Zircon.exe") && !winList.Any(n => n.StartsWith("Zircon.app")),
              $"the Mac patch has the shared Data and Map files and its own Zircon.app, not the Windows program ({string.Join(", ", macList)})");
        var gz = await patchHttp.GetByteArrayAsync("patch/mac-arm64/" + PatchBuilder.WebName(@"Zircon.app\Contents\MacOS\Zircon"));
        using (var unzip = new System.IO.Compression.GZipStream(new MemoryStream(gz), System.IO.Compression.CompressionMode.Decompress))
        using (var ms = new MemoryStream()) { unzip.CopyTo(ms); Check(System.Text.Encoding.UTF8.GetString(ms.ToArray()) == "mac exe", "the patch port serves the Mac files at /patch/mac-arm64/"); }
        var sharedGz = await patchHttp.GetAsync("patch/mac-arm64/" + PatchBuilder.WebName(@"Data\Interface.Zl"));
        Check(sharedGz.StatusCode == HttpStatusCode.OK && !File.Exists(Path.Combine(pout, "mac-arm64", PatchBuilder.WebName(@"Data\Interface.Zl")))
              && File.Exists(Path.Combine(pout, "mac-arm64", PatchBuilder.WebName(@"Zircon.app\Contents\MacOS\Zircon"))),
              "shared game files are compressed once (in the main patch) and served for the Mac from there");
        // The HD packs are served under a system's folder too (a Mac launcher's patch site is /patch/mac-arm64/).
        {
            string packDir = Path.Combine(pout, PatchBuilder.PacksFolder, "hd-ui");
            Directory.CreateDirectory(packDir);
            File.WriteAllText(Path.Combine(packDir, PatchBuilder.ListFileName), "pack list");
            var root = await patchHttp.GetAsync("patch/packs/hd-ui/" + PatchBuilder.ListFileName);
            var mac = await patchHttp.GetAsync("patch/mac-arm64/packs/hd-ui/" + PatchBuilder.ListFileName);
            var noSystem = await patchHttp.GetAsync("patch/nope/packs/hd-ui/" + PatchBuilder.ListFileName);
            var noPack = await patchHttp.GetAsync("patch/mac-arm64/packs/nope/" + PatchBuilder.ListFileName);
            Check(root.StatusCode == HttpStatusCode.OK && mac.StatusCode == HttpStatusCode.OK && await mac.Content.ReadAsStringAsync() == "pack list"
                  && noSystem.StatusCode == HttpStatusCode.NotFound && noPack.StatusCode == HttpStatusCode.NotFound,
                  "the HD packs are served at /patch/packs/ and under each system's folder (not for an unknown system or pack)");
            Directory.Delete(Path.Combine(pout, PatchBuilder.PacksFolder), true);
        }
        var apiOnPatch = await patchHttp.GetAsync("api/health");
        var pageOnPatch = await patchHttp.GetAsync("app.html");
        var postOnPatch = await patchHttp.PostAsync("api/auth/master", JsonContent.Create(new { Password = MasterPassword }));
        var unknown = await patchHttp.GetAsync("patch/nope/PList.Bin");
        Check(apiOnPatch.StatusCode == HttpStatusCode.NotFound && pageOnPatch.StatusCode == HttpStatusCode.NotFound && postOnPatch.StatusCode == HttpStatusCode.NotFound && unknown.StatusCode == HttpStatusCode.NotFound,
              "the patch port answers /patch/ only: no admin pages, API or sign-in, and no unknown system");

        File.WriteAllText(macDllPath, "mac patch build 2");
        await Build();
        string a4 = await TryVersion(Sha(macDllPath));
        Check(a4 == "good", $"after a new Mac build is put in its patch folder and the patch is built, that client is let in at once ({a4})");
    }
    try { Directory.Delete(vdir, true); } catch { }
}

// ---------- Server update: publish, check, download, apply (ServerUpdater) ----------
Console.WriteLine("Server update: publish, check, download, apply");
{
    string udir = Path.Combine(Path.GetTempPath(), "zircon-serverupdate-" + Guid.NewGuid().ToString("N"));
    string build = Path.Combine(udir, "build"), pub = Path.Combine(udir, "pub"), live = Path.Combine(udir, "live");
    Directory.CreateDirectory(Path.Combine(build, "wwwroot", "js")); Directory.CreateDirectory(Path.Combine(build, "Database"));
    File.WriteAllText(Path.Combine(build, "ServerCore.dll"), "new core"); File.WriteAllText(Path.Combine(build, "ServerLibrary.dll"), "new lib");
    File.WriteAllText(Path.Combine(build, "ServerCore.deps.json"), "{}"); File.WriteAllText(Path.Combine(build, "wwwroot", "js", "app.js"), "new js");
    File.WriteAllText(Path.Combine(build, "Server.ini"), "build ini"); File.WriteAllText(Path.Combine(build, "Database", "System.db"), "build db");
    File.WriteAllText(Path.Combine(build, "Plugin.Sample.dll"), "a plugin");
    var files = Server.Envir.ServerUpdater.ProgramFiles(build);
    Check(files.SequenceEqual(new[] { "ServerCore.deps.json", "ServerCore.dll", "ServerLibrary.dll", "wwwroot/js/app.js" }),
          $"server update: a package holds only program files, never Server.ini, databases or plugins ({string.Join(", ", files)})");
    var m = Server.Envir.ServerUpdater.Publish(build, pub, "2026.12.28.1200", "notes");
    var fetched = await Server.Envir.ServerUpdater.FetchManifest(pub);
    Check(fetched.Version == "2026.12.28.1200" && fetched.Sha256 == Server.Envir.ServerUpdater.Sha256Of(Path.Combine(pub, Server.Envir.ServerUpdater.PackageName)) && fetched.Notes == "notes",
          "server update: publishing writes the package and server-update.json, and a folder address reads it back");
    Check(Server.Envir.ServerUpdater.Compare("2026.12.28.1200", "2026.12.28.959") > 0 && Server.Envir.ServerUpdater.Compare("2026.12.28", "2026.12.28.0") == 0
          && Server.Envir.ServerUpdater.Compare("2026.1.2", "2026.01.10") < 0,
          "server update: versions compare part by part as numbers");
    Check(Server.Envir.ServerUpdater.ManifestAddress("https://github.com/o/r/releases/latest/download/") == "https://github.com/o/r/releases/latest/download/server-update.json"
          && Server.Envir.ServerUpdater.PackageAddress("http://h:1/server-update", m) == "http://h:1/server-update/ZirconServer.zip"
          && Server.Envir.ServerUpdater.PackageAddress("http://h/x/server-update.json", m) == "http://h/x/ZirconServer.zip",
          "server update: an address may be a folder (web or path) or the manifest itself");
    string staged = Path.Combine(udir, "staged");
    Server.Envir.ServerUpdater.Unpack(Path.Combine(pub, Server.Envir.ServerUpdater.PackageName), staged);
    string evil = Path.Combine(udir, "evil.zip");
    using (var z = System.IO.Compression.ZipFile.Open(evil, System.IO.Compression.ZipArchiveMode.Create))
    { using (var w = new StreamWriter(z.CreateEntry("ServerCore.dll").Open())) w.Write("x"); using (var w = new StreamWriter(z.CreateEntry("Database/System.db").Open())) w.Write("x"); }
    bool refused = false;
    try { Server.Envir.ServerUpdater.Unpack(evil, Path.Combine(udir, "evil")); } catch (InvalidDataException) { refused = true; }
    Check(refused, "server update: a package with anything but program files (a database here) is refused");

    Directory.CreateDirectory(Path.Combine(live, "Database")); Directory.CreateDirectory(Path.Combine(live, "wwwroot", "js"));
    File.WriteAllText(Path.Combine(live, "ServerCore.dll"), "old core"); File.WriteAllText(Path.Combine(live, "wwwroot", "js", "app.js"), "old js");
    File.WriteAllText(Path.Combine(live, "Server.ini"), "live ini"); File.WriteAllText(Path.Combine(live, "Database", "System.db"), "live db");
    int applied = Server.Envir.ServerUpdater.Apply(live, 0, null, staged);
    Check(applied == 0 && File.ReadAllText(Path.Combine(live, "ServerCore.dll")) == "new core" && File.ReadAllText(Path.Combine(live, "ServerLibrary.dll")) == "new lib"
          && File.ReadAllText(Path.Combine(live, "wwwroot", "js", "app.js")) == "new js" && File.ReadAllText(Path.Combine(live, "Server.ini")) == "live ini"
          && File.ReadAllText(Path.Combine(live, "Database", "System.db")) == "live db" && Server.Envir.ServerUpdater.CurrentVersion(live) == "2026.12.28.1200",
          "server update: applying copies the new program files over the server and keeps its Server.ini and database");

    // The web admin: a server offering its published versions (with a key), and another checking and downloading them.
    await using (var server = await TestServer.StartWithSectionsAsync(serverCoreDir, $"MasterPassword={MasterPassword}\r\n", "",
        $"[ServerUpdate]\r\nServerUpdateUrl={pub}\r\nServerUpdateKey=k123\r\nServerUpdateServe=True\r\nServerUpdateServeFolder={pub}\r\n", admin))
    {
        string token = (await Master(server.Http, MasterPassword)).Token!;
        async Task<JsonElement> Su(HttpMethod method, string path)
        {
            var req = new HttpRequestMessage(method, path); req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (method == HttpMethod.Post) req.Content = JsonContent.Create(new { });
            var res = await server.Http.SendAsync(req); string text = await res.Content.ReadAsStringAsync();
            return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
        }
        var noKey = await server.Http.GetAsync("server-update/server-update.json");
        var keyed = new HttpRequestMessage(HttpMethod.Get, "server-update/server-update.json"); keyed.Headers.Add("X-Update-Key", "k123");
        var withKey = await server.Http.SendAsync(keyed);
        var other = new HttpRequestMessage(HttpMethod.Get, "server-update/Server.ini"); other.Headers.Add("X-Update-Key", "k123");
        var otherFile = await server.Http.SendAsync(other);
        Check(noKey.StatusCode == HttpStatusCode.Forbidden && withKey.StatusCode == HttpStatusCode.OK && (await withKey.Content.ReadAsStringAsync()).Contains("2026.12.28.1200")
              && otherFile.StatusCode == HttpStatusCode.NotFound,
              $"server update: /server-update/ serves the published version only with the key, and nothing else ({noKey.StatusCode}, {withKey.StatusCode}, {otherFile.StatusCode})");
        var anon = await server.Http.GetAsync("api/server-update");
        var st = await Su(HttpMethod.Post, "api/server-update/check");
        Check(anon.StatusCode == HttpStatusCode.Unauthorized && st.GetProperty("latest").GetProperty("version").GetString() == "2026.12.28.1200" && st.GetProperty("keySet").GetBoolean()
              && st.GetProperty("served").GetProperty("version").GetString() == "2026.12.28.1200",
              $"server update: the web admin checks the address (signed in only) and shows the version found: {st.GetProperty("message")}");
        var applyEarly = await server.Http.SendAsync(new HttpRequestMessage(HttpMethod.Post, "api/server-update/apply")
        { Content = JsonContent.Create(new { seconds = 0 }), Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) } });
        await Su(HttpMethod.Post, "api/server-update/download");
        JsonElement after = default;
        for (int i = 0; i < 50; i++) { after = await Su(HttpMethod.Get, "api/server-update"); if (!after.GetProperty("busy").GetBoolean()) break; await Task.Delay(200); }
        Check(applyEarly.StatusCode == HttpStatusCode.Conflict && after.GetProperty("downloaded").GetBoolean()
              && File.ReadAllText(Path.Combine(server.Folder, "Updates", "next", "ServerCore.dll")) == "new core",
              $"server update: restarting is refused until a version is downloaded; the download is checked and unpacked ({after.GetProperty("message")})");
    }
    // Docker: the entrypoint installs a downloaded update into data/app and runs it; a newer image wins (needs a POSIX sh).
    {
        string? sh = new[] { "/bin/sh", @"C:\Program Files\Git\bin\sh.exe", @"C:\Program Files\Git\usr\bin\sh.exe" }.FirstOrDefault(File.Exists);
        string script = Path.GetFullPath(Path.Combine(serverCoreDir, "..", "..", "Zircon", "ServerCore", "docker-entrypoint.sh"));
        if (!File.Exists(script))
        {
            var repo = new DirectoryInfo(AppContext.BaseDirectory);
            while (repo != null && !File.Exists(Path.Combine(repo.FullName, "Zircon Server.sln"))) repo = repo.Parent;
            script = repo == null ? "" : Path.Combine(repo.FullName, "ServerCore", "docker-entrypoint.sh");
        }
        if (sh == null || !File.Exists(script)) Console.WriteLine("  skip docker entrypoint check (no sh or script)");
        else
        {
            string root = Path.Combine(udir, "docker").Replace('\\', '/');
            Directory.CreateDirectory(Path.Combine(root, "data")); Directory.CreateDirectory(Path.Combine(root, "Map"));
            File.WriteAllText(Path.Combine(root, "ServerCore.dll"), "image core"); File.WriteAllText(Path.Combine(root, "ServerVersion.txt"), "2026.12.01.0000");
            File.WriteAllText(Path.Combine(root, "Plugin.Sample.dll"), "plugin"); File.WriteAllText(Path.Combine(root, "Map", "0.map"), "map");
            string Run()
            {
                var info = new ProcessStartInfo(sh, $"\"{script.Replace('\\', '/')}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                info.Environment["ZIRCON_ROOT"] = root; info.Environment["ZIRCON_DRY_RUN"] = "1";
                using var proc = Process.Start(info)!;
                string text = proc.StandardOutput.ReadToEnd() + proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                return proc.ExitCode + " " + text;
            }
            string first = Run();
            Server.Envir.ServerUpdater.Unpack(Path.Combine(pub, Server.Envir.ServerUpdater.PackageName), Path.Combine(root, "data", "Updates", "next"));
            Directory.CreateDirectory(Path.Combine(root, "data", "Config"));
            File.WriteAllText(Path.Combine(root, "Activities.json"), "from the image"); File.WriteAllText(Path.Combine(root, "MapSpawns.json"), "old");
            File.WriteAllText(Path.Combine(root, "data", "Config", "MapSpawns.json"), "kept");
            string install = Run(), again = Run();
            Check(File.ReadAllText(Path.Combine(root, "data", "Config", "Activities.json")) == "from the image" && File.ReadAllText(Path.Combine(root, "data", "Config", "MapSpawns.json")) == "kept",
                "docker: settings files an earlier version kept beside the program are moved into the data volume, never over newer ones");
            string app = Path.Combine(root, "data", "app");
            bool installed = File.ReadAllText(Path.Combine(app, "ServerCore.dll")) == "new core" && File.Exists(Path.Combine(app, "Plugin.Sample.dll"))
                && File.Exists(Path.Combine(app, "Map", "0.map")) && File.Exists(Path.Combine(app, "Server.ini")) && !Directory.Exists(Path.Combine(root, "data", "Updates", "next"));
            File.WriteAllText(Path.Combine(root, "ServerVersion.txt"), "2027.01.02.0300");
            string image = Run();
            Check(first.StartsWith("0 ") && first.Contains($"RUN {root}/ServerCore.dll") && install.StartsWith("0 ") && install.Contains("Installed server update 2026.12.28.1200")
                  && install.Contains($"RUN {root}/data/app/ServerCore.dll") && installed && again.Contains($"RUN {root}/data/app/ServerCore.dll")
                  && image.Contains("is newer than the update") && image.Contains($"RUN {root}/ServerCore.dll") && !Directory.Exists(app),
                  $"docker: the entrypoint installs the downloaded update into data/app (plugins kept, data and maps linked), runs it after a restart too, and a newer image wins ({install.Trim()} | {image.Trim()})");
        }
    }

    // Hunting time resets (AutoHuntTime): the period each reset starts.
    {
        var S2 = Server.Envir.AutoHuntTime.Schedule.Daily; var now = new DateTime(2026, 12, 28, 3, 0, 0); // a Monday
        var d1 = Server.Envir.AutoHuntTime.PeriodStart(now, S2, 4, 1);
        var w = Server.Envir.AutoHuntTime.PeriodStart(new DateTime(2026, 12, 30, 12, 0, 0), Server.Envir.AutoHuntTime.Schedule.Weekly, 0, 1);
        var w7 = Server.Envir.AutoHuntTime.PeriodStart(now, Server.Envir.AutoHuntTime.Schedule.Weekly, 5, 1);
        var mo = Server.Envir.AutoHuntTime.PeriodStart(now, Server.Envir.AutoHuntTime.Schedule.Monthly, 0, 1);
        var never = Server.Envir.AutoHuntTime.PeriodStart(now, Server.Envir.AutoHuntTime.Schedule.Never, 0, 1);
        Check(d1 == new DateTime(2026, 12, 27, 4, 0, 0) && w == new DateTime(2026, 12, 28) && w7 == new DateTime(2026, 12, 21, 5, 0, 0)
              && mo == new DateTime(2026, 12, 1) && never == null
              && Server.Envir.AutoHuntTime.Parse("每天") == Server.Envir.AutoHuntTime.Schedule.Daily && Server.Envir.AutoHuntTime.Parse("weekly") == Server.Envir.AutoHuntTime.Schedule.Weekly
              && Server.Envir.AutoHuntTime.Parse("") == Server.Envir.AutoHuntTime.Schedule.Monthly,
              $"hunting time resets: daily at 4 before 4 o'clock is yesterday's, weekly on Monday, monthly on the 1st, never ({d1}, {w}, {w7}, {mo})");
    }
    try { Directory.Delete(udir, true); } catch { }
}

} // Part A

// ---------- Run B: default master password, short token lifetime ----------
int failuresBefore = failures;
if (Part("B"))
{
Console.WriteLine("Run B: default master password refused, token expiry");
await using (var server = await TestServer.StartAsync(serverCoreDir, "", "WebAdminTokenLifetime=00:00:03\r\n", admin))
{
    try
    {
        Check(server.Started, "server starts with the built-in master password");
        if (!server.Started) throw new TimeoutException("server did not start");
        var http = server.Http;

        var refused = await Master(http, "anything-at-all");
        Check(refused.Status == HttpStatusCode.Forbidden && refused.Error == "master_disabled", $"master login is disabled while MasterPassword is the built-in default (got {(int)refused.Status} {refused.Error})");

        var ok = await Login(http, admin.Email, admin.Password);
        Check(ok.Status == HttpStatusCode.OK, "account login still works");
        Check((await Get(http, "api/auth/me", ok.Token)).StatusCode == HttpStatusCode.OK, "token valid right after login");
        await Task.Delay(TimeSpan.FromSeconds(4));
        Check((await Get(http, "api/auth/me", ok.Token)).StatusCode == HttpStatusCode.Unauthorized, "token expires after WebAdminTokenLifetime (3 s)");

        // Console exit while the world is stopped ends the process promptly.
        string bToken = (await Login(http, admin.Email, admin.Password)).Token!;
        await Send(http, HttpMethod.Post, "api/server/stop", bToken);
        await WaitUntil(async () => (await ReadJson(await http.GetAsync("api/health"))).GetProperty("environment").GetString() == "stopped", TimeSpan.FromSeconds(30));
        Check(await server.ExitAsync() && server.ExitCode == 0, "exit while the world is stopped ends the process cleanly");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"  FAIL unexpected: {ex.GetType().Name}: {ex.Message}");
    }
    if (failures > failuresBefore) { server.DumpOutput(); keptFolders.Add(server.Folder); server.KeepFolder = true; }
}

} // Part B

// ---------- Run E: stage 9, running the server (maintenance, countdown, IP blocks, new accounts, commands without a character) ----------
if (Part("E"))
{
    Console.WriteLine("Run E: maintenance, countdown, IP blocks, new accounts");
    int failuresBeforeE = failures;
    var gmAccount = new TestAccount("gm9@test.local", "Gm9Pass12", Admin: true);
    var plain = new TestAccount("plain9@test.local", "Plain9Pass", Admin: false, Characters: new[] { new TestCharacter("Niner", MirClass.Warrior, 10),
        new TestCharacter("LongGone", MirClass.Wizard, 20, true, 400, MarriedTo: "Niner"), new TestCharacter("JustGone", MirClass.Wizard, 21, true, 30), new TestCharacter("NoDate", MirClass.Wizard, 22, true) });
    var seller = new TestAccount("seller9@test.local", "Seller9Pass", Admin: false, Characters: new[] { new TestCharacter("Seller", MirClass.Taoist, 30, true, 500, Selling: true) }); // its first character has a listing on the market
    await using var server = await TestServer.StartAsync(serverCoreDir, $"CheckVersion=False\r\nMasterPassword={MasterPassword}\r\n", "", gmAccount, plain, seller);
    try
    {
        Check(server.Started, "server starts (run E)");
        GameBot.LoadClientDatabase(Path.Combine(server.Folder, "Database", "System.db")); // the login answer names items and currencies
        if (!server.Started) throw new TimeoutException("server did not start");
        var http = server.Http;
        string token = (await Master(http, MasterPassword)).Token!;
        async Task<(HttpStatusCode Status, JsonElement Body)> Call(HttpMethod method, string path, object? body = null)
        {
            var request = new HttpRequestMessage(method, path);
            if (body != null) request.Content = JsonContent.Create(body);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var res = await http.SendAsync(request);
            return (res.StatusCode, await ReadJson(res));
        }
        async Task<S.Login> LogIn(string email, string password)
        {
            for (int i = 0; ; i++) // the connection before this one may still be leaving
            {
                await using var b = await GameBot.ConnectAsync(server.GamePort);
                var answer = await b.LoginAsync(email, password);
                if (answer.Result != LoginResult.AlreadyLoggedIn || i >= 20) return answer;
                await Task.Delay(200);
            }
        }
        async Task<string> World() => (await ReadJson(await http.GetAsync("api/health"))).GetProperty("environment").GetString()!;

        foreach (var (method, path) in new[] { (HttpMethod.Get, "api/maintenance"), (HttpMethod.Get, "api/server/countdown"), (HttpMethod.Get, "api/ip-blocks"), (HttpMethod.Post, "api/accounts") })
            Check((await http.SendAsync(new HttpRequestMessage(method, path) { Content = method == HttpMethod.Post ? JsonContent.Create(new { }) : null })).StatusCode == HttpStatusCode.Unauthorized, $"{method} {path} needs sign-in");

        // P9-1 maintenance
        Check(!(await Call(HttpMethod.Get, "api/maintenance")).Body.GetProperty("on").GetBoolean() && (await LogIn(plain.Email, plain.Password)).Result == LoginResult.Success, "maintenance is off by default and players log in");
        await using (var stays = await GameBot.ConnectAsync(server.GamePort))
        await using (var gmStays = await GameBot.ConnectAsync(server.GamePort))
        {
            await Task.Delay(4000); // the connection before this one is gone after 2 s
            var in1 = (await stays.LoginAsync(plain.Email, plain.Password)).Result; var in2 = (await gmStays.LoginAsync(gmAccount.Email, gmAccount.Password)).Result;
            var on = await Call(HttpMethod.Put, "api/maintenance", new { on = true, kick = true });
            Check(on.Status == HttpStatusCode.OK && on.Body.GetProperty("kicked").GetInt32() == 1 && await stays.WaitClosedAsync(TimeSpan.FromSeconds(10)) && !await gmStays.WaitClosedAsync(TimeSpan.FromSeconds(1)),
                $"turning maintenance on disconnects players but not GMs ({in1}, {in2}, {on.Body})");
        }
        await Call(HttpMethod.Put, "api/maintenance", new { on = false });
        await Call(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AllowStartGame"] = true } });
        await Task.Delay(3000);
        await using (var early = await GameBot.ConnectAsync(server.GamePort))
        {
            var inside = await early.LoginAsync(plain.Email, plain.Password);
            await Call(HttpMethod.Put, "api/maintenance", new { on = true });
            early.Send(new Library.Network.ClientPackets.StartGame { CharacterIndex = inside.Characters?.FirstOrDefault()?.CharacterIndex ?? -1 });
            var start = await early.WaitAsync<S.StartGame>();
            Check(inside.Result == LoginResult.Success && start.Result == StartGameResult.Disabled && !string.IsNullOrEmpty(start.Message), $"who signed in before maintenance cannot enter the game either ({inside.Result}, {start.Result})");
        }
        var refused = await LogIn(plain.Email, plain.Password);
        Check(refused.Result == LoginResult.Disabled && !string.IsNullOrEmpty(refused.Message), $"a player is refused with the standard text ({refused.Message})");
        Check((await LogIn(plain.Email, "WrongPass1")).Result == LoginResult.WrongPassword, "a wrong password is still just a wrong password");
        var gmIn = (await LogIn(gmAccount.Email, gmAccount.Password)).Result;
        Check(gmIn == LoginResult.Success, $"an account with GM rights logs in during maintenance ({gmIn})");
        await Call(HttpMethod.Put, "api/maintenance", new { message = "八点\n开服" });
        Check((await LogIn(plain.Email, plain.Password)).Message == "八点 开服", "the admin's own text is shown, on one line");
        Check(File.ReadAllText(Path.Combine(server.Folder, "Server.ini")).Contains("MaintenanceMode=True"), "maintenance is written to Server.ini, so it survives a restart");
        Check((await Call(HttpMethod.Put, "api/maintenance", new { message = new string('x', 201) })).Status == HttpStatusCode.BadRequest, "a text that is too long is refused");
        await Call(HttpMethod.Put, "api/maintenance", new { on = false, message = "" });
        Check((await LogIn(plain.Email, plain.Password)).Result == LoginResult.Success, "players log in again after maintenance");

        // P9-4 new accounts
        await Call(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AllowNewAccount"] = false } });
        var made = await Call(HttpMethod.Post, "api/accounts", new { email = "made9@test.local", password = "Made9Pass" });
        Check(made.Status == HttpStatusCode.OK && (await LogIn("made9@test.local", "Made9Pass")).Result == LoginResult.Success, "an account made on the web logs in at once, even with registration closed");
        Check((await Call(HttpMethod.Post, "api/accounts", new { email = "MADE9@test.local", password = "Made9Pass" })).Status == HttpStatusCode.Conflict
              && (await Call(HttpMethod.Post, "api/accounts", new { email = "nonsense", password = "Made9Pass" })).Status == HttpStatusCode.BadRequest
              && (await Call(HttpMethod.Post, "api/accounts", new { email = "made10@test.local", password = "x" })).Status == HttpStatusCode.BadRequest,
              "the same address (in any case) is 409; a bad address or password is 400");
        var madeInfo = (await Call(HttpMethod.Get, $"api/accounts/{made.Body.GetProperty("index").GetInt32()}")).Body;
        Check(!madeInfo.ToString().Contains("Made9Pass") && (await LogIn("made9@test.local", "Made9Pass")).Characters is null or { Count: 0 }, "the new account has no characters and its password is not shown");

        // P9-5 commands without a character
        async Task<(HttpStatusCode Status, string Said)> Gm(string line)
        {
            var r = await Call(HttpMethod.Post, "api/gm/run", new { character = "", command = line });
            return (r.Status, r.Status == HttpStatusCode.OK ? string.Join("|", r.Body.GetProperty("messages").EnumerateArray().Select(m => m.GetString())) : r.Body.ToString());
        }
        var list = (await Call(HttpMethod.Get, "api/gm/commands")).Body.GetProperty("commands").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("alone").GetBoolean());
        Check(list["CLEARIPBLOCKS"] && list["BAN"] && !list["MAKE"] && !list["MOVE"], $"the command list says which need no character ({list.Count(c => c.Value)} of {list.Count})");
        var info = await Gm("@角色信息 Niner"); var stats = await Gm("在线统计"); var none = await Gm("@BAN NoSuchOne"); var commands = await Gm("@命令列表");
        Check(info.Said.Contains("Niner") && info.Said.Contains(plain.Email) && stats.Said.Contains("在线角色") && none.Said.Contains("NoSuchOne") && commands.Said.Contains("BAN"),
            $"commands run with nobody online and reply ({info.Said} | {stats.Said} | {none.Said})");
        var crashed = new List<string>();
        foreach (var (name, _) in list.Where(c => c.Value && c.Key is not ("GCOLLECT" or "仅限管理员登录")))
            foreach (string args2 in new[] { "", " Niner", " Niner 1 1" })
                if ((await Gm("@" + name + args2)).Said.Contains("FatalCommandError")) crashed.Add(name + args2);
        Check(crashed.Where(c => c.Contains(' ')).All(c => c.Split(' ').Length < 4) , $"with all their parameters none of them needs the missing character{(crashed.Count > 0 ? " (without parameters: " + string.Join(", ", crashed) + ")" : "")}");
        await Call(HttpMethod.Post, "api/accounts/" + (await Call(HttpMethod.Get, "api/accounts?q=" + plain.Email)).Body.GetProperty("items")[0].GetProperty("index").GetInt32() + "/unban", new { });
        var needs = await Gm("@make x");
        Check(needs.Status == HttpStatusCode.BadRequest && await World() == "running", "a command that needs a character is refused without one");

        // P9-3 blocked addresses
        await using (var here = await GameBot.ConnectAsync(server.GamePort))
        {
            var block = await Call(HttpMethod.Post, "api/ip-blocks", new { ip = " 127.0.0.1 ", hours = 1, reason = "test", force = true });
            Check(block.Status == HttpStatusCode.OK && block.Body.GetProperty("kicked").GetInt32() >= 1 && await here.WaitClosedAsync(TimeSpan.FromSeconds(10)), "blocking an address closes its connections");
        }
        async Task<bool> CanConnect()
        {
            try { await using var b = await GameBot.ConnectAsync(server.GamePort).WaitAsync(TimeSpan.FromSeconds(4)); await b.LoginAsync(plain.Email, plain.Password).WaitAsync(TimeSpan.FromSeconds(4)); return true; } // any answer will do
            catch { return false; }
        }
        Check(!await CanConnect(), "a blocked address cannot connect");
        string saved = File.ReadAllText(Path.Combine(server.Folder, "IpBlocks.json"));
        var blocks = (await Call(HttpMethod.Get, "api/ip-blocks")).Body.GetProperty("items");
        Check(blocks.GetArrayLength() == 1 && blocks[0].GetProperty("manual").GetBoolean() && blocks[0].GetProperty("reason").GetString() == "test" && saved.Contains("127.0.0.1"), "the block is listed with its reason and kept in IpBlocks.json");
        Check((await Call(HttpMethod.Post, "api/ip-blocks/remove", new { ip = "127.0.0.1" })).Status == HttpStatusCode.NoContent && await CanConnect() && !File.ReadAllText(Path.Combine(server.Folder, "IpBlocks.json")).Contains("127.0.0.1"), "lifting the block lets it connect again");
        bool badIps = true;
        foreach (string bad in new[] { "", "300.1.1.1", "abc", "::1", "127", "1.2.3" }) badIps &= (await Call(HttpMethod.Post, "api/ip-blocks", new { ip = bad })).Status == HttpStatusCode.BadRequest;
        Check(badIps && (await Call(HttpMethod.Post, "api/ip-blocks/remove", new { ip = "9.9.9.9" })).Status == HttpStatusCode.NotFound, "what is no IPv4 address is refused; lifting an unknown one is 404");

        // P9-16 bot guard (the test's own address is only limited once BotGuardExemptLocal is off)
        async Task Set(params (string Name, object Value)[] values)
        {
            var r = await Call(HttpMethod.Put, "api/config", new { values = values.ToDictionary(v => v.Name, v => v.Value) });
            if (r.Status != HttpStatusCode.OK) throw new InvalidOperationException("settings refused: " + r.Body);
        }
        async Task<Dictionary<string, int>> Refused() => (await Call(HttpMethod.Get, "api/bot-guard")).Body.GetProperty("events").EnumerateArray()
            .GroupBy(e => e.GetProperty("kind").GetString()!).ToDictionary(g => g.Key, g => g.Sum(e => e.GetProperty("count").GetInt32()));
        async Task Lift() { await Call(HttpMethod.Post, "api/ip-blocks/remove", new { ip = "127.0.0.1" }); await Task.Delay(300); }
        Check((await http.GetAsync("api/bot-guard")).StatusCode == HttpStatusCode.Unauthorized && (await Refused()).Count == 0, "the bot guard needs sign-in; nothing was refused so far, though this address connected and failed a lot (local: exempt)");
        await Set(("AllowNewAccount", true), ("BotGuardExemptLocal", false), ("MaxConnectsPerMinutePerIP", 0), ("MaxFailedLoginsPerIP", 3), ("MaxNewAccountsPerIPPerDay", 0), ("MaxNewAccountsPerDevicePerDay", 2), ("MaxNewAccountsPerMinute", 4), ("MaxConnectionsPerIP", 0));
        var wrong = new List<LoginResult>();
        for (int i = 0; i < 3; i++) wrong.Add((await LogIn($"nobody{i}@test.local", "Nobody123")).Result);
        bool stillIn = await CanConnect();
        try { await LogIn("nobody9@test.local", "Nobody123"); } catch { }
        Check(wrong.All(w => w == LoginResult.AccountNotExists) && stillIn && !await CanConnect() && (await Refused()).ContainsKey("login"), "after too many failed logins the address is refused for a while");
        await Lift();
        async Task<NewAccountResult> Register(string email, string device)
        {
            await using var b = await GameBot.ConnectAsync(server.GamePort);
            b.Send(new Library.Network.ClientPackets.NewAccount { EMailAddress = email, Password = "Robot1234", BirthDate = new DateTime(2000, 1, 1), RealName = "", Referral = "", CheckSum = device });
            return (await b.WaitAsync<S.NewAccount>()).Result;
        }
        for (int way = 0; way < 2; way++) // guessing the master password, and through "change password"
        {
            var said = new List<string>();
            await Set(("MaxFailedLoginsPerIP", 6 + 3 * way)); // three more than were counted so far
            for (int i = 0; i < 4; i++)
                try
                {
                    if (way == 0) said.Add((await LogIn("Niner", "guess" + i)).Result.ToString());
                    else
                    {
                        await using var b = await GameBot.ConnectAsync(server.GamePort);
                        b.Send(new Library.Network.ClientPackets.ChangePassword { EMailAddress = "nobody@test.local", CurrentPassword = "Guess1234", NewPassword = "Guess1235", CheckSum = "" });
                        said.Add((await b.WaitAsync<S.ChangePassword>(null, TimeSpan.FromSeconds(4))).Result.ToString());
                    }
                }
                catch (Exception e) when (e is TimeoutException or IOException) { }
            Check(said.Count is 3 or 4 && !await CanConnect(), $"{(way == 0 ? "guessing the master password" : "guessing through change password")} is limited like logins ({string.Join(", ", said)})");
            await Lift();
        }
        var regs = new List<NewAccountResult>();
        foreach (var (mail, device) in new[] { ("r1", "pc1"), ("r2", "pc1"), ("r3", "pc1"), ("r4", "pc2"), ("r5", "pc3"), ("r6", "pc4") }) { regs.Add(await Register(mail + "@test.local", device)); await Task.Delay(600); }
        Check(regs.SequenceEqual(new[] { NewAccountResult.Success, NewAccountResult.Success, NewAccountResult.Disabled, NewAccountResult.Success, NewAccountResult.Success, NewAccountResult.Disabled }),
            $"registering stops per computer (3rd) and for everybody per minute (5th): {string.Join(", ", regs)}");
        await Set(("MaxNewAccountsPerMinute", 0), ("MaxNewAccountsPerIPPerDay", 4), ("MaxFailedLoginsPerIP", 0));
        var seventh = await Register("r7@test.local", "pc7");
        Check(seventh == NewAccountResult.Disabled && (await Refused()).ContainsKey("register") && await CanConnect(), "one address registering too many accounts in a day is refused, but not thrown out");
        await Lift();
        await Set(("MaxNewCharactersPerIPPerHour", 1));
        await using (var maker = await GameBot.ConnectAsync(server.GamePort))
        {
            await maker.LoginAsync("r4@test.local", "Robot1234");
            var c1 = await maker.CreateCharacterAsync("Botone", MirClass.Warrior); var c2 = await maker.CreateCharacterAsync("Bottwo", MirClass.Warrior);
            Check(c1.Result == NewCharacterResult.Success && c2.Result == NewCharacterResult.Disabled, $"new characters per address are limited ({c1.Result}, {c2.Result})");
        }
        await Set(("MaxConnectionsPerIP", 6));
        var strict = await Call(HttpMethod.Put, "api/bot-guard", new { strict = true });
        await Task.Delay(4000);
        var crowd = new List<GameBot>();
        try
        {
            for (int i = 0; i < 4; i++) { try { crowd.Add(await GameBot.ConnectAsync(server.GamePort)); } catch { } }
            await Task.Delay(4000); // a refused connection is closed after 2 s
            Check(strict.Body.GetProperty("strict").GetBoolean() && crowd.Count(b => !b.Closed) == 2 && (await Refused()).ContainsKey("connections"), $"strict mode cuts the limits to a third: 2 of 6 connections stay ({crowd.Count(b => !b.Closed)})");
        }
        finally { foreach (var b in crowd) await b.DisposeAsync(); }
        await Call(HttpMethod.Put, "api/bot-guard", new { strict = false });
        await Set(("MaxConnectionsPerIP", 0), ("MaxConnectsPerMinutePerIP", 5));
        int through = 0;
        for (int i = 0; i < 8; i++) if (await CanConnect()) through++;
        Check(through is > 0 and <= 5 && (await Refused()).ContainsKey("connect"), $"connecting too often blocks the address ({through} of 8 got through)");
        await Set(("BotGuardExemptIPs", "10.0.0.1, 127.0.0.1")); await Lift();
        bool exempt = true;
        for (int i = 0; i < 8; i++) exempt &= await CanConnect();
        Check(exempt, "an address on the exempt list is not limited");
        var banned9 = await Call(HttpMethod.Post, "api/bot-guard/ban-accounts", new { ip = "127.0.0.1", days = 3, force = true });
        Check((await Call(HttpMethod.Post, "api/bot-guard/ban-accounts", new { ip = "127.0.0.1", days = 3 })).Status == HttpStatusCode.Conflict && (await Call(HttpMethod.Post, "api/ip-blocks", new { ip = "127.0.0.1" })).Status == HttpStatusCode.Conflict, "an exempt address is not blocked or banned by mistake");
        Check(banned9.Body.GetProperty("banned").GetInt32() >= 5 && (await LogIn("r1@test.local", "Robot1234")).Result == LoginResult.Banned && (await LogIn(gmAccount.Email, gmAccount.Password)).Result == LoginResult.Success
              && (await Call(HttpMethod.Post, "api/bot-guard/ban-accounts", new { ip = "x", days = 3 })).Status == HttpStatusCode.BadRequest, $"all accounts of an address can be banned at once, GMs excepted ({banned9.Body})");
        var lifted = await Call(HttpMethod.Post, "api/bot-guard/ban-accounts", new { ip = "127.0.0.1", days = 0 });
        Check(lifted.Body.GetProperty("lifted").GetInt32() == banned9.Body.GetProperty("banned").GetInt32() && (await LogIn("r1@test.local", "Robot1234")).Result == LoginResult.Success, $"and all of them unbanned again ({lifted.Body})");
        await Set(("BotGuardExemptIPs", ""), ("BotGuardExemptLocal", true));

        // P9-6 accounts by computer and address, P9-8 log files
        {
            await using (var a = await GameBot.ConnectAsync(server.GamePort)) await a.LoginAsync("made9@test.local", "Made9Pass", "shared-pc");
            await using (var a = await GameBot.ConnectAsync(server.GamePort)) await a.LoginAsync(plain.Email, plain.Password, "shared-pc");
            var pcs = (await Call(HttpMethod.Get, "api/investigate/accounts?by=device")).Body;
            var pc = pcs.GetProperty("groups").EnumerateArray().FirstOrDefault(g => g.GetProperty("key").GetString() == "shared-pc");
            Check(pc.ValueKind == JsonValueKind.Object && pc.GetProperty("count").GetInt32() == 2 && pc.GetProperty("accounts").EnumerateArray().Any(a => a.GetProperty("characters").EnumerateArray().Any(c => c.GetProperty("name").GetString() == "Niner")),
                "two accounts used on one computer are shown together, with their characters");
            var ips = (await Call(HttpMethod.Get, "api/investigate/accounts?by=ip&q=niner")).Body.GetProperty("groups");
            Check(ips.GetArrayLength() == 1 && ips[0].GetProperty("key").GetString() == "127.0.0.1" && ips[0].GetProperty("count").GetInt32() >= 6
                  && (await Call(HttpMethod.Get, "api/investigate/accounts?by=ip&min=500")).Body.GetProperty("total").GetInt32() == 0 && (await Call(HttpMethod.Get, "api/investigate/accounts?by=x")).Status == HttpStatusCode.BadRequest,
                "accounts by address, found by a character's name; the least number counts");

            await File.WriteAllLinesAsync(Path.Combine(server.Folder, "Old Logs.txt"), Enumerable.Range(1, 1000).Select(i => $"line {i} {(i % 2 == 0 ? "even 双" : "odd")}"));
            var files = (await Call(HttpMethod.Get, "api/logs/files")).Body.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("name").GetString()).ToList();
            var end = (await Call(HttpMethod.Get, "api/logs/files/Old%20Logs.txt?limit=10")).Body;
            var evens = (await Call(HttpMethod.Get, "api/logs/files/Old%20Logs.txt?limit=10&before=991&q=" + Uri.EscapeDataString("双 LINE"))).Body;
            int First(JsonElement e) => e.GetProperty("lines")[0].GetProperty("line").GetInt32();
            Check(files.Contains("Old Logs.txt") && !files.Contains("Server.ini") && First(end) == 991 && end.GetProperty("more").GetBoolean() && First(evens) == 972 && evens.GetProperty("lines").GetArrayLength() == 10,
                $"log files: the end first, older ones and words on request ({string.Join(", ", files)})");
            Check((await Call(HttpMethod.Get, "api/logs/files/Server.ini")).Status == HttpStatusCode.NotFound && (await Call(HttpMethod.Get, "api/logs/files/..%2FServer.ini")).Status == HttpStatusCode.NotFound
                  && (await http.GetAsync("api/logs/files")).StatusCode == HttpStatusCode.Unauthorized && (await http.GetAsync("api/investigate/bosses")).StatusCode == HttpStatusCode.Unauthorized, "only log files can be read, and only signed in");
        }

        // P9-10 names
        {
            await Set(("BotGuardExemptLocal", true)); await Lift();
            var before = (await Call(HttpMethod.Get, "api/name-words")).Body;
            var put = await Call(HttpMethod.Put, "api/name-words", new { words = new[] { " Nine ", "=GM", "nine", "", "脏话" } });
            string kept = File.ReadAllText(Path.Combine(server.Folder, "NameWords.json"));
            Check(before.GetProperty("words").GetArrayLength() == 0 && put.Body.GetProperty("words").GetArrayLength() == 3 && kept.Contains("脏话") && put.Body.GetProperty("total").GetInt32() == 1
                  && put.Body.GetProperty("hits")[0].GetProperty("name").GetString() == "Niner", $"the word list starts empty, is kept in NameWords.json, and names that have a word are listed ({put.Body})");
            Check((await http.GetAsync("api/name-words")).StatusCode == HttpStatusCode.Unauthorized && (await Call(HttpMethod.Put, "api/name-words", new { words = new[] { new string('x', 31) } })).Status == HttpStatusCode.BadRequest,
                "the word list needs sign-in; an overlong word is refused");
            await Task.Delay(3000);
            await using var namer = await GameBot.ConnectAsync(server.GamePort);
            await namer.LoginAsync("made9@test.local", "Made9Pass");
            var results = new List<NewCharacterResult>();
            foreach (string n in new[] { "canINEx", "gm", "说脏话啊", "BigMan" }) results.Add((await namer.CreateCharacterAsync(n, MirClass.Warrior)).Result);
            Check(results.SequenceEqual(new[] { NewCharacterResult.BadCharacterName, NewCharacterResult.BadCharacterName, NewCharacterResult.BadCharacterName, NewCharacterResult.Success }),
                $"a name with a listed word is refused in any case, =word only as the whole name ({string.Join(", ", results)})");
            await Call(HttpMethod.Put, "api/name-words", new { words = Array.Empty<string>() });
        }

        // P9-17 are you a person?
        {
            await Set(("BotGuardExemptLocal", true)); await Lift();
            await Set(("HumanCheckRegister", true), ("HumanCheckSeconds", 30));
            var ask = new Library.Network.ClientPackets.NewAccount { EMailAddress = "human9@test.local", Password = "Robot1234", BirthDate = new DateTime(2000, 1, 1), RealName = "", Referral = "", CheckSum = "" };
            await using var robot = await GameBot.ConnectAsync(server.GamePort);
            robot.Send(ask);
            var asked = await robot.WaitAsync<S.ZZZZZZZZHumanCheck>();
            robot.Send(new C.ZZZZZZZZHumanAnswer { Number = asked.Number, Answer = "" });
            robot.Send(new C.ZZZZZZZZHumanAnswer { Number = asked.Number, Answer = "nope" }); // about the picture before: must not count
            var other = await robot.WaitAsync<S.ZZZZZZZZHumanCheck>();
            Check(asked is { State: S.HumanCheckState.Ask, Registering: true, TriesLeft: 3 } && asked.Seconds is > 20 and <= 30 && asked.Picture.Length == asked.Width * asked.Height && !other.Picture.SequenceEqual(asked.Picture) && other.TriesLeft == 3
                  && robot.Drain<S.NewAccount>().Count == 0, "registering waits for the digits in a picture; another picture can be asked for");
            var answers = new List<(S.HumanCheckState, int)>();
            int number = other.Number;
            for (int i = 0; i < 3; i++) { robot.Send(new C.ZZZZZZZZHumanAnswer { Number = number++, Answer = "nope" }); var r = await robot.WaitAsync<S.ZZZZZZZZHumanCheck>(); answers.Add((r.State, r.TriesLeft)); }
            robot.Send(new C.ZZZZZZZZHumanAnswer { Number = number, Answer = "nope" }); // nothing to answer any more
            Check(answers.SequenceEqual(new[] { (S.HumanCheckState.Ask, 2), (S.HumanCheckState.Ask, 1), (S.HumanCheckState.Failed, 0) }) && (await Refused()).ContainsKey("human-register")
                  && (await LogIn("human9@test.local", "Robot1234")).Result == LoginResult.AccountNotExists, $"three wrong answers: no account is made, and it is listed ({string.Join(", ", answers)})");
            int pictures = 0; bool ended = false;
            for (int i = 0; i < 12 && !ended; i++) { robot.Send(ask); var r = await robot.WaitAsync<S.ZZZZZZZZHumanCheck>(); if (r.State == S.HumanCheckState.Ask) pictures++; else ended = true; }
            Check(ended && pictures == Server.Envir.HumanCheck.Pictures, $"asking again and again gives no endless pictures ({pictures})");
            robot.Send(ask); var third = await robot.WaitAsync<S.ZZZZZZZZHumanCheck>();
            robot.Send(new C.ZZZZZZZZHumanAnswer { Cancel = true }); robot.Send(new C.ZZZZZZZZHumanAnswer { Number = third.Number, Answer = "" });
            bool silent = false; try { await robot.WaitAsync<S.ZZZZZZZZHumanCheck>(null, TimeSpan.FromSeconds(1)); } catch (TimeoutException) { silent = true; }
            Check(silent && !robot.Closed, "closing the window ends it");
            for (int i = 0; i < 12; i++) try { robot.Send(new C.ZZZZZZZZHumanAnswer { Cancel = true }); robot.Send(ask); } catch (IOException) { break; }
            Check(await robot.WaitClosedAsync(TimeSpan.FromSeconds(30)), "closing the window and starting again gives no endless pictures either: the connection is closed");
            await using var slow = await GameBot.ConnectAsync(server.GamePort);
            slow.Send(ask); await slow.WaitAsync<S.ZZZZZZZZHumanCheck>();
            var late = await slow.WaitAsync<S.ZZZZZZZZHumanCheck>(null, TimeSpan.FromSeconds(40));
            Check(late.State == S.HumanCheckState.Failed && !slow.Closed, "no answer in time ends it too");
            await Set(("HumanCheckRegister", false));
            slow.Send(ask);
            Check((await slow.WaitAsync<S.NewAccount>()).Result == NewAccountResult.Success, "switched off, registering needs no answer");
        }
        await HumanCheckAnswers();

        // Much data at once through the game's own connection code, and a good-bye while it is still being sent.
        {
            var (from, to) = await PipeConnection.PairAsync();
            using var sent = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            const int parts = 1700;
            for (int i = 0; i < parts; i++)
            {
                byte[] data = new byte[60 * 1024]; Random.Shared.NextBytes(data); sent.AppendData(data);
                from.Enqueue(new S.ZClientDataPart { DataVersion = "", ContentSha256 = "", Data = data, Offset = i });
            }
            var until = DateTime.UtcNow.AddSeconds(60);
            bool bye = false;
            while (DateTime.UtcNow < until && !(to.GotFarewell && to.Parts == parts) && to.Connected && to.Error == null)
            {
                if (from.Connected) from.Process();
                if (!bye) { bye = true; from.SendDisconnect(new G.Disconnect { Reason = DisconnectReason.Kicked }); from.TimeOutTime = Library.Time.Now.AddMinutes(1); } // at once: most is still waiting
                to.Process();
                await Task.Delay(1);
            }
            Check(to.Parts == parts && to.GotFarewell && to.Error == null && from.Error == null && sent.GetHashAndReset().SequenceEqual(to.Hash.GetHashAndReset()), $"100 MB in one go arrive whole, a good-bye in between does not cut a packet ({to.Parts} of {parts}, {to.Error?.Message ?? "no error"})");
            from.Disconnect(); to.Disconnect();

            // A good-bye behind other data, with the ordinary times: it is waited for, and read although the line is closed right after it.
            (from, to) = await PipeConnection.PairAsync();
            for (int i = 0; i < 15; i++) from.Enqueue(new S.ZClientDataPart { DataVersion = "", ContentSha256 = "", Data = new byte[60 * 1024], Offset = i });
            from.Process();
            from.SendDisconnect(new G.Disconnect { Reason = DisconnectReason.Kicked });
            for (int i = 0; i < 400 && from.Connected; i++) { from.Process(); await Task.Delay(10); }
            await Task.Delay(200);
            for (int i = 0; i < 100 && to.Connected; i++) { to.Process(); await Task.Delay(10); }
            Check(!from.Connected && to.GotFarewell && to.Error == null, $"the reason for a disconnect is read even when the line closed before the player's side looked ({to.Parts} parts, {to.GotFarewell}, {to.Error?.Message ?? "no error"})");
            if (to.Connected) to.Disconnect();

            // Gems in gems in gems.
            Library.ClientUserItem Nest(int levels) => new() { InfoIndex = 1, Sockets = levels == 0 ? new() : new() { new Library.ClientUserItemSocket { Gem = Nest(levels - 1) } } };
            byte[] Nested(int levels) => new S.ObjectItem { Item = Nest(levels) }.GetPacketBytes();
            string Read(int levels) { try { return Library.Network.Packet.ReceivePacket(Nested(levels), out _).GetType().Name; } catch (InvalidDataException e) { return e.Message; } }
            Check(Read(2) == "ObjectItem" && Read(100) == "A packet nested too deep", $"an item with gems reads, one nested without end does not ({Read(2)} | {Read(100)})");
            await using var nester = await GameBot.ConnectAsync(server.GamePort);
            nester.SendRaw(Nested(2));
            Check(await nester.WaitClosedAsync(TimeSpan.FromSeconds(30)) && await World() == "running", "a packet that only a server sends closes the connection, unread");
        }

        // A siege whose every step fails (no map data at all) is over all the same, once.
        {
            var war = new Server.Models.ConquestWar { Castle = (Library.SystemModels.CastleInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Library.SystemModels.CastleInfo)), Participants = new(),
                Map = (Server.Models.Map)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Server.Models.Map)), EndTime = DateTime.MinValue };
            war.CastleTarget = (Server.Models.Monsters.CastleLord)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Server.Models.Monsters.CastleLord));
            Server.Envir.SEnvir.ConquestWars.Add(war);
            string thrown = "nothing"; try { war.Process(); } catch (Exception e) { thrown = e.ToString(); }
            Check(war.Ended && war.CastleTarget == null && !Server.Envir.SEnvir.ConquestWars.Contains(war) && thrown == "nothing", $"a siege that cannot end properly ends all the same and is not ended again (thrown: {thrown})");
        }

        // Auto-hunt's way out, on a made-up open map: eight monsters around, a second one behind each but the one to the right.
        {
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            T Raw<T>() => (T)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
            void Field(object o, string name, object? value)
            {
                for (var t = o.GetType(); t != null; t = t.BaseType)
                {
                    var f = t.GetField(name, any | System.Reflection.BindingFlags.DeclaredOnly) ?? t.GetField($"<{name}>k__BackingField", any | System.Reflection.BindingFlags.DeclaredOnly);
                    if (f != null) { f.SetValue(o, value); return; }
                }
                throw new MissingFieldException(o.GetType().Name, name);
            }
            var map = Raw<Server.Models.Map>();
            int shift = (int)typeof(Server.Models.Map).GetField("ChunkShift", any | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!, columns = (32 >> shift) + 1;
            Field(map, "Width", 32); Field(map, "Height", 32); Field(map, "ChunkColumns", columns);
            Field(map, "Walkable", new System.Collections.BitArray(32 * 32, true)); Field(map, "Chunks", new Server.Models.Cell[columns * columns][]);
            var hunter = Raw<Server.Models.PlayerObject>();
            hunter.Character = Raw<Server.DBModels.CharacterInfo>();
            Field(hunter.Character, "_Level", 50); Field(hunter.Character, "_CurrentLocation", new System.Drawing.Point(16, 16));
            Field(hunter, "_CurrentMap", map);
            var kind = Raw<Library.SystemModels.MonsterInfo>(); Field(kind, "_CanPush", true);
            Server.Models.MonsterObject Stand(int x, int y, int level = 5)
            {
                var m = Raw<Server.Models.MonsterObject>();
                m.MonsterInfo = kind; m.Level = level; m.Visible = true; m.Buffs = new(); m.Stats = new();
                Field(m, "Node", new LinkedListNode<Server.Models.MapObject>(m));
                var cell = map.GetCell(x, y); (cell.Objects ??= new()).Add(m);
                return m;
            }
            bool free = !hunter.AutoHuntSurrounded();
            for (int d = 0; d < 8; d++)
            {
                var one = Functions.Move(new System.Drawing.Point(16, 16), (MirDirection)d); var two = Functions.Move(new System.Drawing.Point(16, 16), (MirDirection)d, 2);
                Stand(one.X, one.Y); if (d != (int)MirDirection.Right) Stand(two.X, two.Y);
            }
            bool around = hunter.AutoHuntSurrounded();
            var best = hunter.AutoHuntBestDash(3, false);
            int blockedTwo = hunter.AutoHuntDashMonsters(MirDirection.Up, 3, false), pushedTwo = hunter.AutoHuntDashMonsters(MirDirection.Up, 3, true);
            bool opens = hunter.AutoHuntPushOpens(MirDirection.Right) && !hunter.AutoHuntPushOpens(MirDirection.Up);
            map.GetCell(17, 16).Objects[0].Level = 80; // stronger than the hunter: cannot be pushed
            var strong = hunter.AutoHuntBestDash(3, false);
            map.GetCell(17, 16).Objects[0].Level = 5;
            // A hunting area that ends right there: no dash out of it.
            Field(hunter.Character, "_AutoHuntRange", 1); Field(hunter, "AutoHuntCenter", new System.Drawing.Point(16, 16)); Field(hunter, "AutoHuntPatrolPoints", new List<System.Drawing.Point>());
            var outside = hunter.AutoHuntBestDash(3, false);
            Field(hunter.Character, "_AutoHuntRange", 0);
            // Walls behind it instead: no way out there, and none anywhere. (Cells already looked at are kept: taken out too.)
            var walls = (System.Collections.BitArray)typeof(Server.Models.Map).GetField("Walkable", any)!.GetValue(map)!;
            var chunks = (Server.Models.Cell[][])typeof(Server.Models.Map).GetField("Chunks", any)!.GetValue(map)!;
            int size = 1 << shift;
            for (int y = 13; y < 20; y++)
            {
                walls[y * 32 + 18] = false;
                if (chunks[(y >> shift) * columns + (18 >> shift)] is { } chunk) chunk[((y & (size - 1)) << shift) | (18 & (size - 1))] = null!;
            }
            var walled = hunter.AutoHuntBestDash(3, false);
            bool opensWall = hunter.AutoHuntPushOpens(MirDirection.Right);
            Check(free && around && best == MirDirection.Right && blockedTwo == -1 && pushedTwo == 2 && opens && walled == null && !opensWall && strong == null && outside == null,
                $"auto-hunt blocked: the way with the fewest monsters that leads on is picked, not against a wall or a stronger monster (free {free}, surrounded {around}, best {best}, two deep {blockedTwo}/{pushedTwo}, a push opens {opens}, at a wall {walled?.ToString() ?? "none"}/{opensWall}, stronger {strong?.ToString() ?? "none"}, out of the area {outside?.ToString() ?? "none"})");
        }

        // Packets cut off after their number, before logging in: every kind a client can send.
        {
            var kinds = typeof(C.Login).Assembly.GetTypes().Where(x => x.IsSubclassOf(typeof(Library.Network.Packet)) && !x.IsAbstract && x.Namespace == typeof(C.Login).Namespace).ToList();
            var packets = Library.Network.Packet.PacketTypes.ToList();
            async Task<bool> Answers() { await using var b = await GameBot.ConnectAsync(server.GamePort); b.Send(new C.Login { EMailAddress = "nobody@test.local", Password = "Nobody123", CheckSum = "" }); return (await b.WaitAsync<S.Login>()).Result == LoginResult.AccountNotExists; } // no account stays logged in
            byte[] Short(Type kind) => BitConverter.GetBytes(6).Concat(BitConverter.GetBytes((short)packets.IndexOf(kind))).ToArray();
            await using (var b = await GameBot.ConnectAsync(server.GamePort))
            {
                b.SendRaw(Short(typeof(C.NewAccount)));
                Check(await b.WaitClosedAsync(TimeSpan.FromSeconds(30)) && await World() == "running" && await Answers(), "a registration cut off after its number closes that connection only; the server goes on");
            }
            foreach (Type[] some in kinds.Chunk(20)) // each on a connection of its own: one that fails closes it
                await Task.WhenAll(some.Select(async kind =>
                {
                    await using var b = await GameBot.ConnectAsync(server.GamePort);
                    b.SendRaw(Short(kind));
                    await Task.Delay(500);
                }));
            // Lengths no packet has: closed at once, nothing is made room for.
            foreach (int length in new[] { -1, int.MinValue, 0, 5, int.MaxValue, 300 * 1024 })
            {
                await using var b = await GameBot.ConnectAsync(server.GamePort);
                b.SendRaw(BitConverter.GetBytes(length).Concat(new byte[4]).ToArray());
                Check(await b.WaitClosedAsync(TimeSpan.FromSeconds(30)), $"a packet that says it is {length} bytes long closes the connection");
            }
            await Task.Delay(1000);
            Check(kinds.Count > 100 && await World() == "running" && await Answers(), $"{kinds.Count} kinds of cut-off packets do not stop the server");
        }

        // P9-11 characters deleted long ago
        {
            int Id(JsonElement e, string n) => e.GetProperty("items").EnumerateArray().FirstOrDefault(c => c.GetProperty("name").GetString() == n) is { ValueKind: JsonValueKind.Object } c ? c.GetProperty("index").GetInt32() : -1;
            async Task<JsonElement> Deleted() => (await Call(HttpMethod.Get, "api/characters?filter=deleted")).Body;
            var look = (await Call(HttpMethod.Get, "api/characters/purge?days=100")).Body;
            var names = look.GetProperty("characters").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("keep").GetString());
            Check(look.GetProperty("count").GetInt32() == 1 && look.GetProperty("items").GetInt32() == 2 && names.Count == 2 && names["LongGone"] == null && names["Seller"] == "market",
                $"the preview has the one deleted 400 days ago with its 2 items; one that still sells on the market stays ({look})");
            var soon = (await Call(HttpMethod.Get, "api/characters/purge?days=7")).Body;
            Check(soon.GetProperty("count").GetInt32() == 2 && !soon.ToString().Contains("NoDate"), "a character deleted before dates were kept counts from now, not as long ago");
            Check((await Call(HttpMethod.Get, "api/characters/purge?days=1")).Status == HttpStatusCode.BadRequest && (await http.GetAsync("api/characters/purge?days=100")).StatusCode == HttpStatusCode.Unauthorized
                  && (await Call(HttpMethod.Post, "api/characters/purge", new { days = 100, count = 2 })).Body.GetProperty("error").GetString() == "preview_changed" && Id(await Deleted(), "LongGone") > 0,
                "too few days, no sign-in or a count other than the preview's remove nothing");
            int justGone = Id(await Deleted(), "JustGone");
            // Its wife or husband in the game wears a wedding ring that only a divorce frees.
            int niner = Id((await Call(HttpMethod.Get, "api/characters?q=Niner")).Body, "Niner");
            async Task<(string? Partner, bool Bound)> Marriage()
            {
                var one = (await Call(HttpMethod.Get, $"api/characters/{niner}")).Body;
                int ring = one.GetProperty("equipment").EnumerateArray().Select(i => i.GetProperty("index").GetInt32()).Max(); // the seed made it last
                return (one.GetProperty("partner").GetString(), (await Call(HttpMethod.Get, $"api/items/{ring}")).Body.ToString().Contains("\"Marriage\""));
            }
            var married = await Marriage();
            var begunPurge = await Call(HttpMethod.Post, "api/characters/purge", new { days = 100, count = 1 });
            JsonElement purged = default;
            bool purgeEnded = await WaitUntil(async () => !(purged = (await Call(HttpMethod.Get, "api/characters/purge/progress")).Body).GetProperty("running").GetBoolean(), TimeSpan.FromSeconds(60));
            var purge = (Status: begunPurge.Status == HttpStatusCode.Accepted && purgeEnded && purged.GetProperty("message").ValueKind == JsonValueKind.Null ? HttpStatusCode.OK : HttpStatusCode.Conflict, Body: purged);
            var left = await Deleted();
            var widowed = await Marriage();
            Check(married == ("LongGone", true) && widowed == (null, false), $"the one it was married to is free again, the wedding ring an ordinary one ({married} -> {widowed})");
            Check((await http.GetAsync("api/characters/purge/progress")).StatusCode == HttpStatusCode.Unauthorized, "its progress needs sign-in");
            string backup = purge.Status == HttpStatusCode.OK ? purge.Body.GetProperty("backup").GetString()! : "";
            Check(purge.Status == HttpStatusCode.OK && purge.Body.GetProperty("done").GetInt32() == 1 && purge.Body.GetProperty("items").GetInt32() == 2 && Id(left, "LongGone") < 0 && Id(left, "JustGone") > 0 && Id(left, "Seller") > 0
                  && File.Exists(Path.Combine(server.Folder, "Backup", "Manual", backup, "Users.db")), $"it is removed after a backup, the others stay ({purge.Body})");
            Check((await Call(HttpMethod.Post, $"api/characters/{justGone}/restore", new { })).Status == HttpStatusCode.OK && (await Call(HttpMethod.Get, "api/characters/purge?days=7")).Body.GetProperty("count").GetInt32() == 0
                  && (await Call(HttpMethod.Post, $"api/characters/{justGone}/delete", new { })).Status == HttpStatusCode.OK && (await Call(HttpMethod.Get, "api/characters/purge?days=7")).Body.GetProperty("count").GetInt32() == 0,
                $"restoring clears the date and deleting again starts it anew ({(await Call(HttpMethod.Get, "api/characters/purge?days=7")).Body})");
            Check((await LogIn(plain.Email, plain.Password)).Result == LoginResult.Success, "the account still logs in");
        }

        // P9-2 countdown
        Check(Server.Envir.CountdownMarks.Due(600, 700) == 600 && Server.Envir.CountdownMarks.Due(599, 600) == 0 && Server.Envir.CountdownMarks.Due(301, 600) == 0
              && Server.Envir.CountdownMarks.Due(300, 600) == 300 && Server.Envir.CountdownMarks.Due(9, 30) == 10 && Server.Envir.CountdownMarks.Due(1, 2) == 1, "announcements fall on the round times, each once");
        Check((await Call(HttpMethod.Post, "api/server/countdown", new { seconds = 2 })).Status == HttpStatusCode.BadRequest && (await Call(HttpMethod.Delete, "api/server/countdown")).Status == HttpStatusCode.Conflict, "a countdown that is too short is 400; calling off none is 409");
        var begun = await Call(HttpMethod.Post, "api/server/countdown", new { seconds = 600, restart = true, reason = "更新" });
        Check(begun.Status == HttpStatusCode.OK && begun.Body.GetProperty("secondsLeft").GetInt32() is > 590 and <= 600 && (await Call(HttpMethod.Post, "api/server/countdown", new { seconds = 60 })).Status == HttpStatusCode.Conflict, "a countdown runs; a second one is 409");
        Check((await Call(HttpMethod.Delete, "api/server/countdown")).Status == HttpStatusCode.NoContent && !(await Call(HttpMethod.Get, "api/server/countdown")).Body.GetProperty("active").GetBoolean(), "a countdown can be called off");
        await Call(HttpMethod.Post, "api/server/countdown", new { seconds = 5, restart = true });
        bool stopped = await WaitUntil(async () => await World() != "running", TimeSpan.FromSeconds(15));
        bool back = await WaitUntil(async () => await World() == "running", TimeSpan.FromSeconds(60));
        Check(stopped && back && (await LogIn(plain.Email, plain.Password)).Result == LoginResult.Success && !(await Call(HttpMethod.Get, "api/server/countdown")).Body.GetProperty("active").GetBoolean(), "restart: the world stops, starts again by itself and players log in");
        Check((await LogIn("made9@test.local", "Made9Pass")).Result == LoginResult.Success, "the account made on the web was saved");
        var after = (await Call(HttpMethod.Get, "api/characters?filter=deleted")).Body.ToString();
        Check(!after.Contains("LongGone") && after.Contains("JustGone") && (await Call(HttpMethod.Get, "api/characters/purge?days=7")).Body.GetProperty("count").GetInt32() == 0, "after a restart the removed character is still gone and the dates were kept");
        await Call(HttpMethod.Post, "api/server/countdown", new { seconds = 5 });
        Check(await WaitUntil(async () => await World() == "stopped", TimeSpan.FromSeconds(30)), "stop: the world stops when the time is up");
        await Task.Delay(2000);
        Check(await World() == "stopped" && (await Call(HttpMethod.Post, "api/server/countdown", new { seconds = 60 })).Status == HttpStatusCode.ServiceUnavailable, "and stays stopped; no countdown without a running world");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"  FAIL unexpected: {ex}");
    }
    Check(await server.ExitAsync() && server.ExitCode == 0, "run E server exits cleanly");
    if (failures > failuresBeforeE) { server.DumpOutput(); keptFolders.Add(server.Folder); server.KeepFolder = true; }
}

// ---------- Run C: real game data + a protocol-level bot, for actions on online players ----------
// Needs the official System.db and the client's Map folder (see docs/ROADMAP_zh.md, P0-3). Skipped when absent;
// set ZIRCON_TEST_DATA to the folder holding official-db-20251014/ and client-2019/.
string testData = Environment.GetEnvironmentVariable("ZIRCON_TEST_DATA") ?? @"D:\code\ZirconTestData";
string officialDb = Path.Combine(testData, "official-db-20251014", "Database", "System.db");
string mapDir = Path.Combine(testData, "client-2019", "Map") + Path.DirectorySeparatorChar;
int gameChecks = 0;
if (!Part("C") && !Part("D")) { }
else if (!File.Exists(officialDb) || !Directory.Exists(mapDir))
{
    Console.WriteLine($"Run C: SKIPPED (no official data under {testData})");
    if (onlyPart != "") return 2; // nothing was checked
}
else
{
    Console.WriteLine("Run C: official data, game bot online");
    int failuresBeforeC = failures, checksBeforeC = checks;
    GameBot.LoadClientDatabase(officialDb);
    // P1-22: the game server runs on collision files only (made by ServerCore --extract-maps), no client .map files.
    string collisionDir = Path.Combine(Path.GetTempPath(), "ZirconCollision-" + Guid.NewGuid().ToString("N"));
    var extract = Process.Start(new ProcessStartInfo("dotnet", $"\"{Path.Combine(serverCoreDir, "ServerCore.dll")}\" --extract-maps \"{mapDir.TrimEnd(Path.DirectorySeparatorChar)}\" \"{collisionDir}\"") { RedirectStandardOutput = true, UseShellExecute = false })!;
    string extractOutput = await extract.StandardOutput.ReadToEndAsync();
    await extract.WaitForExitAsync();
    int mapFiles = Directory.GetFiles(mapDir, "*.map").Length;
    Check(extract.ExitCode == 0 && Directory.GetFiles(collisionDir, "*.cmap").Length == mapFiles && Directory.GetFiles(collisionDir, "*.map").Length == 0,
        $"ServerCore --extract-maps writes one collision file per map ({mapFiles}): {extractOutput.Trim().Split('\n').Reverse().Skip(1).FirstOrDefault()?.Trim()}");
    await using var server = await TestServer.StartOfficialAsync(serverCoreDir, officialDb, collisionDir + Path.DirectorySeparatorChar, $"MasterPassword={MasterPassword}\r\n");
    try
    {
        Check(server.Started, "server starts on the official database with real maps");
        await RunGameChecks(server);
        if (Part("D"))
        {
            await RunMapViewChecks(server, mapDir);
            await RunHuntPushChecks(server);
            await RunPatchChecks(server);
            await RunInstanceChecks(server);
        }
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"  FAIL unexpected exception: {ex}");
    }
    Check(await server.ExitAsync() && server.ExitCode == 0, "official-data server exits cleanly");
    Check(!server.Output.Contains("not found."), "no map file was missing on the collision-only server");
    try { Directory.Delete(collisionDir, true); } catch { }
    gameChecks = checks - checksBeforeC;
    if (failures > failuresBeforeC) { server.DumpOutput(); keptFolders.Add(server.Folder); server.KeepFolder = true; }
}

// P1-18: map view (walkable grid from the real map files) and repainting a MapRegion through the editor.
// Decision 17 ②: client files uploaded to the server, the Launcher patch built in the background and served at /patch/.
// P5-10: a running copy of an instance, listed and closed from the web with a player inside. The official data has one empty
// instance ("Test"): it gets an entrance and a map here, then the world starts again with it.
async Task RunInstanceChecks(TestServer server)
{
    var http = server.Http;
    string token = (await Master(http, MasterPassword)).Token!;
    async Task<(HttpStatusCode Status, JsonElement Body)> Call(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body != null) request.Content = JsonContent.Create(body);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await http.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone());
    }
    async Task World(string action, string state)
    {
        await Call(HttpMethod.Post, "api/server/" + action);
        await WaitUntil(async () => (await ReadJson(await http.GetAsync("api/health"))).GetProperty("environment").GetString() == state, TimeSpan.FromSeconds(120));
        token = (await Master(http, MasterPassword)).Token!;
    }
    // The first town's start area is both the way in (on the copy) and the way out (on the real map).
    int gate = (await Call(HttpMethod.Get, "api/db/SafeZoneInfo?pageSize=1")).Body.GetProperty("items")[0].GetProperty("BindRegion").GetProperty("index").GetInt32();
    int gateMap = (await Call(HttpMethod.Get, $"api/db/MapRegion/{gate}")).Body.GetProperty("row").GetProperty("Map").GetProperty("index").GetInt32();
    int index = (await Call(HttpMethod.Get, "api/instances")).Body.GetProperty("items")[0].GetProperty("index").GetInt32();
    await World("stop", "stopped");
    var edit = await Call(HttpMethod.Put, $"api/db/InstanceInfo/{index}", new { values = new Dictionary<string, object> { ["ConnectRegion"] = gate, ["ReconnectRegion"] = gate, ["MaxInstances"] = 2, ["AllowRejoin"] = true, ["TimeLimitInMinutes"] = 30 } });
    var addMap = await Call(HttpMethod.Post, "api/db/InstanceMapInfo", new { values = new Dictionary<string, object> { ["Instance"] = index, ["Map"] = gateMap } });
    // The official data has no bundle and no loot box either: two plain items become one of each.
    var plain = Globals.ItemInfoList.Binding.Where(i => i.ItemType == ItemType.Nothing && i.StackSize >= 5 && i.ItemName != "Runed Emblem" && i.ItemName != "Dark Banya Gem Stone").Take(3).ToList();
    async Task<int> Add(string type, Dictionary<string, object> values)
    {
        var r = await Call(HttpMethod.Post, "api/db/" + type, new { values });
        if (r.Status != HttpStatusCode.OK) Console.WriteLine($"  {type}: {r.Status} {r.Body}");
        return r.Status == HttpStatusCode.OK ? r.Body.GetProperty("row").GetProperty("index").GetInt32() : 0;
    }
    int bundle = await Add("BundleInfo", new() { ["Description"] = "Web bundle", ["Type"] = "AllOf", ["SlotSize"] = 1 });
    await Add("BundleItemInfo", new() { ["Bundle"] = bundle, ["Item"] = plain[2].Index, ["Amount"] = 1 });
    int box = await Add("LootBoxInfo", new() { ["Description"] = "Web box" });
    for (int i = 0; i < LootBoxInfo.SlotSize; i++) await Add("LootBoxItemInfo", new() { ["LootBox"] = box, ["Item"] = plain[2].Index, ["Amount"] = 1 });
    await Call(HttpMethod.Put, $"api/db/ItemInfo/{plain[0].Index}", new { values = new Dictionary<string, object> { ["ItemType"] = "Bundle", ["Shape"] = bundle } });
    await Call(HttpMethod.Put, $"api/db/ItemInfo/{plain[1].Index}", new { values = new Dictionary<string, object> { ["ItemType"] = "LootBox", ["Shape"] = box } });
    var save = await Call(HttpMethod.Post, "api/db/save");
    await World("start", "running");

    await using var player = await GameBot.ConnectAsync(server.GamePort);
    var login = await player.LoginAsync(GameEmail, GamePassword);
    for (int i = 0; i < 40 && login.Result == LoginResult.AlreadyLoggedIn; i++) { await Task.Delay(500); login = await player.LoginAsync(GameEmail, GamePassword); }
    int ch = login.Characters[0].CharacterIndex;
    await player.StartGameAsync(ch);

    // A bundle and a loot box: the box leaves the bag, then its item comes, once; opening the empty place again gives nothing.
    foreach (bool loot in new[] { false, true })
    {
        ItemInfo kind = plain[loot ? 1 : 0];
        player.Drain<S.ItemsGained>();
        var given = await Call(HttpMethod.Post, $"api/players/{ch}/give", new { item = kind.ItemName, count = 1 });
        int slot = -1, gained = 0, gainedAgain = 0;
        string used = "not used";
        try
        {
            await player.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == kind.Index), TimeSpan.FromSeconds(5));
            // The packet has no place in the bag (the client finds it itself): the web knows it.
            foreach (var i in (await Call(HttpMethod.Get, $"api/characters/{ch}")).Body.GetProperty("inventory").EnumerateArray())
                if (i.GetProperty("name").GetString() == kind.ItemName) slot = (await Call(HttpMethod.Get, $"api/items/{i.GetProperty("index").GetInt32()}")).Body.GetProperty("slot").GetInt32();
            async Task Take()
            {
                if (loot) { player.Send(new C.LootBoxConfirmSelection { Slot = slot }); player.Send(new C.LootBoxReveal { Slot = slot, Choice = 0 }); player.Send(new C.LootBoxTakeItems { Slot = slot }); }
                else player.Send(new C.BundleConfirm { Slot = slot });
                await Task.Delay(1000);
            }
            int Gained() => player.Drain<S.ItemsGained>().SelectMany(g => g.Items).Where(i => i.InfoIndex == plain[2].Index).Sum(i => (int)i.Count);
            player.Drain<S.ItemChanged>();
            await Take();
            gained = Gained();
            var gone = player.Drain<S.ItemChanged>().LastOrDefault(c => c.Link.GridType == GridType.Inventory && c.Link.Slot == slot);
            if (gone != null) used = "left " + gone.Link.Count;
            await Take();
            gainedAgain = Gained();
        }
        catch (TimeoutException) { }
        Check(given.Status == HttpStatusCode.OK && slot >= 0 && used == "left 0" && gained == 1 && gainedAgain == 0,
            $"a {(loot ? "loot box" : "bundle")} is used up and gives its item once ({given.Status}, slot {slot}, {used}, {gained} item, again {gainedAgain})");
    }

    async Task<JsonElement> Row() => (await Call(HttpMethod.Get, "api/instances")).Body.GetProperty("items").EnumerateArray().First(i => i.GetProperty("index").GetInt32() == index);
    await Call(HttpMethod.Post, $"api/players/{ch}/teleport", new { town = true });

    player.Send(new C.JoinInstance { Index = index });
    S.JoinInstance? joined = null;
    try { joined = await player.WaitAsync<S.JoinInstance>(null, TimeSpan.FromSeconds(15)); } catch (TimeoutException) { }
    var open = await Row();
    var copy = open.GetProperty("running").EnumerateArray().FirstOrDefault();
    bool inside = copy.ValueKind == JsonValueKind.Object && copy.GetProperty("players").GetArrayLength() == 1 && copy.GetProperty("maps").GetArrayLength() == 1
                  && copy.GetProperty("recorded").GetArrayLength() == 1 && copy.GetProperty("expires").ValueKind == JsonValueKind.String;
    Check(joined?.Success == true && inside, $"instances: a player inside a running copy is listed with its map and end time (edit {edit.Status}, {addMap.Status}, {save.Status}; join {joined?.Result.ToString() ?? "no answer"}; {copy})");

    player.Drain<S.MapChanged>();
    int sequence = inside ? copy.GetProperty("sequence").GetInt32() : 0;
    var closed = await Call(HttpMethod.Post, $"api/instances/{index}/{sequence}/close");
    bool moved = false;
    try { await player.WaitAsync<S.MapChanged>(null, TimeSpan.FromSeconds(10)); moved = true; } catch (TimeoutException) { }
    int left = (await Row()).GetProperty("running").GetArrayLength();
    bool online = (await Call(HttpMethod.Post, $"api/players/{ch}/message", new { text = "still here" })).Status == HttpStatusCode.NoContent;
    Check(closed.Status == HttpStatusCode.OK && closed.Body.GetProperty("players").GetInt32() == 1 && left == 0 && moved && online
          && (await Call(HttpMethod.Post, $"api/instances/{index}/{sequence}/close")).Status == HttpStatusCode.NotFound,
        $"instances: closing the running copy moves the player out, who stays in the game; a second close is 404 ({closed.Status}, {closed.Body}, left {left}, moved {moved}, online {online})");

    player.Send(new C.JoinInstance { Index = index });
    S.JoinInstance? again = null;
    try { again = await player.WaitAsync<S.JoinInstance>(null, TimeSpan.FromSeconds(15)); } catch (TimeoutException) { }
    Check(again?.Success == true && (await Row()).GetProperty("running").GetArrayLength() == 1, $"instances: a new copy opens after one was closed ({again?.Result.ToString() ?? "no answer"})");
    await Call(HttpMethod.Post, $"api/instances/{index}/0/close");
}

// Auto-hunt blocked by monsters (user 2026-12-29), on the running server: each class gets out with its own skill; and it runs.
async Task RunHuntPushChecks(TestServer server)
{
    var http = server.Http;
    string token = (await Master(http, MasterPassword)).Token!;
    async Task<(HttpStatusCode Status, JsonElement Body)> Call(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body != null) request.Content = JsonContent.Create(body);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await http.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone());
    }
    await Call(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AllowAutoHunt"] = true } });
    var weak = Globals.MonsterInfoList.Binding.Where(m => m.CanPush && m.AI == 0 && !m.IsBoss && m.Level > 0 && m.Level < 20).OrderBy(m => m.Level).First();
    var field = Globals.MapInfoList.Binding.First(m => m.FileName == "1");
    int ch = 0;
    string placed = "";
    try
    {
        foreach (var (cls, skill) in new[] { (MirClass.Wizard, MagicType.Repulsion), (MirClass.Taoist, MagicType.CombatKick), (MirClass.Warrior, MagicType.ShoulderDash) })
        {
            HttpStatusCode changed = 0;
            if (ch == 0)
            {
                await using var look = await GameBot.ConnectAsync(server.GamePort);
                var list = await look.LoginAsync(GameEmail, GamePassword);
                for (int i = 0; i < 40 && list.Result == LoginResult.AlreadyLoggedIn; i++) { await Task.Delay(500); list = await look.LoginAsync(GameEmail, GamePassword); }
                ch = list.Characters[0].CharacterIndex;
            }
            for (int i = 0; i < 40 && changed != HttpStatusCode.OK; i++) { await Task.Delay(500); changed = (await Call(HttpMethod.Put, $"api/characters/{ch}/profile", new { @class = cls.ToString(), hairType = 0 })).Status; }
            await Call(HttpMethod.Post, $"api/characters/{ch}/level", new { level = 60 });

            await using var player = await GameBot.ConnectAsync(server.GamePort);
            var login = await player.LoginAsync(GameEmail, GamePassword);
            for (int i = 0; i < 40 && login.Result == LoginResult.AlreadyLoggedIn; i++) { await Task.Delay(500); login = await player.LoginAsync(GameEmail, GamePassword); }
            var start = await player.StartGameAsync(ch);
            uint self = start.StartInformation.ObjectID;
            var info = Globals.MagicInfoList.Binding.First(m => m.Magic == skill);
            var learned = await Call(HttpMethod.Post, $"api/players/{ch}/skill", new { magic = info.Name, level = 3 });

            // Eight monsters around at an open place; a place with walls or in a safe zone is left for another.
            async Task<bool> Surround(int count, int range)
            {
                await Call(HttpMethod.Post, "api/world/clear-monsters", new { map = field.Index });
                if ((await Call(HttpMethod.Post, $"api/players/{ch}/teleport", new { map = field.FileName })).Status != HttpStatusCode.OK) return false;
                await Call(HttpMethod.Post, $"api/players/{ch}/revive", new { });
                await Task.Delay(400);
                await Call(HttpMethod.Post, "api/world/clear-monsters", new { map = field.Index });
                player.Drain<S.ObjectDash>(); player.Drain<S.ObjectMagic>(); player.Drain<S.ObjectMove>(); player.Drain<S.ObjectPushed>(); player.Drain<S.ZZAutoHunt>();
                var put = await Call(HttpMethod.Post, $"api/players/{ch}/spawn", new { monster = weak.Index.ToString(), count, range });
                placed = $"{weak.MonsterName}: {put.Status} {put.Body}";
                return put.Status == HttpStatusCode.OK;
            }
            async Task Stop() { player.Send(new C.ZZAutoHuntSet { Active = false, SkipMonsters = "" }); await Task.Delay(300); }

            string did = "nothing";
            for (int tries = 0; tries < 6 && !did.EndsWith("off") && !did.StartsWith("dashed"); tries++)
            {
                if (!await Surround(8, 1)) continue;
                player.Send(new C.ZZAutoHuntSet { Active = true, SkipMonsters = "" });
                try
                {
                    if (skill == MagicType.ShoulderDash) did = "dashed " + (await player.WaitAsync<S.ObjectDash>(m => m.ObjectID == self && m.Distance == 1, TimeSpan.FromSeconds(4))).Direction;
                    else
                    {
                        await player.WaitAsync<S.ObjectMagic>(m => m.ObjectID == self && m.Type == skill, TimeSpan.FromSeconds(4)); did = "cast";
                        await player.WaitAsync<S.ObjectPushed>(null, TimeSpan.FromSeconds(3)); did = "pushed";
                        await player.WaitAsync<S.ObjectMove>(m => m.ObjectID == self, TimeSpan.FromSeconds(3)); did = "pushed and walked off";
                    }
                }
                catch (TimeoutException) { }
                await Stop();
            }
            Check(changed == HttpStatusCode.OK && learned.Status == HttpStatusCode.OK && (did.EndsWith("off") || did.StartsWith("dashed")), $"auto-hunt surrounded by monsters: a {cls} gets out with {skill} ({changed}, {learned.Status}, {did}; {placed})");

            if (cls == MirClass.Wizard)
            {
                // A monster next to a caster: it runs two cells off, then casts.
                var bolt = Globals.MagicInfoList.Binding.First(m => m.Magic == MagicType.FireBall);
                await Call(HttpMethod.Post, $"api/players/{ch}/skill", new { magic = bolt.Name, level = 0 });
                string back = "nothing";
                for (int tries = 0; tries < 6 && back != "ran 2, then cast"; tries++)
                {
                    if (!await Surround(1, 1)) continue;
                    player.Send(new C.ZZAutoHuntSet { Active = true, SkipMonsters = "", Skill = MagicType.FireBall });
                    try
                    {
                        back = "ran " + (await player.WaitAsync<S.ObjectMove>(m => m.ObjectID == self, TimeSpan.FromSeconds(4))).Distance;
                        await player.WaitAsync<S.ObjectMagic>(m => m.ObjectID == self && m.Type == MagicType.FireBall, TimeSpan.FromSeconds(4)); back += ", then cast";
                    }
                    catch (TimeoutException) { }
                    await Stop();
                }
                Check(back == "ran 2, then cast", $"auto-hunt: a caster with a monster next to it runs two cells away before casting ({back})");
            }
            if (cls != MirClass.Warrior) continue;
            await Task.Delay(12000); // the skill's cooldown
            bool off = true; int rounds = 0;
            for (int k = 0; k < 2; k++)
            {
                if (!await Surround(8, 1)) continue;
                rounds++;
                player.Send(new C.ZZAutoHuntSet { Active = true, SkipMonsters = "", NoPush = true });
                try { await player.WaitAsync<S.ObjectDash>(m => m.ObjectID == self, TimeSpan.FromSeconds(3)); off = false; } catch (TimeoutException) { }
                await Stop();
            }
            Check(off && rounds > 0, $"auto-hunt does not push with the player's option off ({rounds} rounds)");

            // Automatic walking: closed on every map of the official data, open once the maps are ticked (user 2026-12-30).
            {
                var shops = Globals.NPCInfoList.Binding.Where(n => n.Region?.Map != null).GroupBy(n => n.Region.Map.Index).Select(g => g.First()).Take(12).ToList();
                async Task<List<AutoPathRoute>> Route(NPCInfo npc)
                {
                    player.Drain<S.AutoPathChanged>();
                    player.Send(new C.AutoPathStart { NPCIndex = npc.Index });
                    try { return (await player.WaitAsync<S.AutoPathChanged>(_ => true, TimeSpan.FromSeconds(3))).Routes ?? new(); } catch (TimeoutException) { return new(); }
                }
                bool closed = (await Route(shops[0])).Count == 0;
                await Call(HttpMethod.Post, "api/db/MapInfo/batch", new { rows = Globals.MapInfoList.Binding.Select(m => new { index = m.Index, values = new Dictionary<string, object> { ["CanAutoPath"] = true } }).ToList() });
                await Call(HttpMethod.Post, "api/db/save", new { });
                await Task.Delay(1500);
                var found = new List<AutoPathRoute>();
                foreach (var shop in shops)
                {
                    var r = await Route(shop);
                    player.Send(new C.AutoPathCancel());
                    await Task.Delay(1500); // the next search has to wait ten times as long as the last one took
                    if (r.Count > 0) found.Add(r[0]);
                    if (found.Any(x => x.Legs.Count > 1)) break;
                }
                bool joined = found.All(x => x.Legs.All(l => l.Points.Zip(l.Points.Skip(1)).All(p => Functions.Distance(p.First, p.Second) == 1)));
                Check(closed && found.Any(x => x.Legs.Count > 1) && joined, $"automatic walking: no route while the maps are closed, a route over several maps once they are open (maps on the way: {string.Join(", ", found.Select(x => x.Legs.Count))})");
                await Stop();
            }

            // On its way it runs: a walked step first, then two cells at a time.
            string moves = "";
            for (int tries = 0; tries < 6 && !moves.Contains('2'); tries++)
            {
                if (!await Surround(1, 10)) continue;
                player.Send(new C.ZZAutoHuntSet { Active = true, SkipMonsters = "", SearchRange = 15 });
                // Kept over the tries: one that follows a walked step at once may begin with a run.
                try { while (moves.Length < 24 && !moves.Contains('2')) moves += (await player.WaitAsync<S.ObjectMove>(m => m.ObjectID == self, TimeSpan.FromSeconds(4))).Distance; } catch (TimeoutException) { }
                await Stop();
            }
            Check(moves.StartsWith("1") && moves.Contains('2'), $"auto-hunt runs on its way after a first walked step (cells a step: {moves})");

            // Sword skills (user 2026-12-29: it only hit plainly), at monsters that last.
            await Call(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AssistClassSkills"] = true } });
            foreach (MagicType sword in new[] { MagicType.BladeStorm, MagicType.DragonRise, MagicType.FlamingSword, MagicType.Thrusting, MagicType.HalfMoon, MagicType.DestructiveSurge })
                await Call(HttpMethod.Post, $"api/players/{ch}/skill", new { magic = Globals.MagicInfoList.Binding.First(m => m.Magic == sword).Name, level = 3 });
            var small = weak;
            weak = Globals.MonsterInfoList.Binding.Where(m => m.AI == 0 && !m.IsBoss && m.Level is > 0 and <= 60 && m.MonsterInfoStats.Any(s => s.Stat == Stat.Health && s.Amount >= 1500))
                .OrderBy(m => m.MonsterInfoStats.Where(s => s.Stat == Stat.MaxDC).Sum(s => s.Amount)).First();
            async Task<List<(double At, MagicType Magic)>> Blows(int seconds, int count, int range, C.ZZAutoHuntSet settings, Func<List<(double At, MagicType Magic)>, bool> enough)
            {
                var blows = new List<(double, MagicType)>();
                if (!await Surround(count, range)) return blows;
                player.Drain<S.ObjectAttack>();
                player.Send(settings);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.Elapsed.TotalSeconds < seconds && !enough(blows))
                {
                    await Task.Delay(50);
                    foreach (var a in player.Drain<S.ObjectAttack>()) if (a.ObjectID == self) blows.Add((clock.Elapsed.TotalSeconds, a.AttackMagic));
                }
                await Stop();
                return blows;
            }
            string Line(List<(double At, MagicType Magic)> blows) => string.Join(", ", blows.Select(b => $"{b.At:0.0} {b.Magic}"));
            C.ZZAutoHuntSet Hunt() => new() { Active = true, SkipMonsters = "", NoPush = true };

            var many = await Blows(12, 8, 1, Hunt(), b => b.Any(x => x.Magic == MagicType.DestructiveSurge) && b.Any(x => x.Magic is MagicType.BladeStorm or MagicType.DragonRise or MagicType.FlamingSword));
            Check(many.Any(x => x.Magic == MagicType.DestructiveSurge) && many.Any(x => x.Magic is MagicType.BladeStorm or MagicType.DragonRise or MagicType.FlamingSword),
                $"auto-hunt: a Warrior among monsters uses the readied swords and Destructive Surge ({weak.MonsterName}: {Line(many)})");
            var settingsOff = Hunt(); settingsOff.NoSwords = true;
            var bare = await Blows(5, 3, 1, settingsOff, _ => false);
            Check(bare.Count > 0 && bare.All(x => x.Magic == MagicType.None), $"auto-hunt hits plainly with the sword skills off ({Line(bare)})");

            bool Combo(List<(double At, MagicType Magic)> b)
            {
                var swords = b.Where(x => x.Magic is MagicType.BladeStorm or MagicType.DragonRise or MagicType.FlamingSword).ToList();
                for (int i = 0; i < swords.Count; i++)
                {
                    var run = swords.Skip(i).TakeWhile(x => x.At - swords[i].At <= 6.5).Select(x => x.Magic).ToList();
                    if (run.Count(x => x == MagicType.BladeStorm) >= 2 && run.Contains(MagicType.FlamingSword)) return true;
                }
                return false;
            }
            var with = Hunt(); with.SwordCombo = true;
            var combo = new List<(double At, MagicType Magic)>();
            for (int tries = 0; tries < 3 && !Combo(combo); tries++) combo = await Blows(30, 6, 1, with, Combo);
            Check(Combo(combo), $"auto-hunt: Blade Storm twice and Flaming Sword within 6.5 seconds with the combo on ({Line(combo)})");

            // 隔位刺杀, first off, then ticked on the assist page while it hunts: a single monster two cells away is stabbed.
            weak = small;
            int alone = 0, stabbed = 0;
            for (int tries = 0; tries < 12 && stabbed == 0; tries++)
            {
                var far = Hunt(); far.NoSwords = true; far.Stab = tries >= 3;
                var hits = await Blows(4, 1, 3, far, b => b.Count > 0);
                if (tries < 3) alone += hits.Count(x => x.Magic == MagicType.Thrusting); else stabbed += hits.Count(x => x.Magic == MagicType.Thrusting);
            }
            Check(alone == 0 && stabbed > 0, $"auto-hunt stabs a monster two cells away only when ticked (off {alone}, on {stabbed})");

            // A book for a spell that is learnt but cannot be used at this level: the spell keeps its level.
            await Call(HttpMethod.Post, $"api/characters/{ch}/level", new { level = 35 });
            var known = Globals.MagicInfoList.Binding.First(m => m.Magic == MagicType.Defiance);
            var book = Globals.ItemInfoList.Binding.First(i => i.ItemType == ItemType.Book && i.Shape == known.Index);
            var taught = await Call(HttpMethod.Post, $"api/players/{ch}/skill", new { magic = known.Name, level = 3 });
            var bought = await Call(HttpMethod.Post, $"api/players/{ch}/give", new { item = book.ItemName, count = 1 });
            int at = -1;
            foreach (var i in (await Call(HttpMethod.Get, $"api/characters/{ch}")).Body.GetProperty("inventory").EnumerateArray())
                if (i.GetProperty("name").GetString() == book.ItemName) at = (await Call(HttpMethod.Get, $"api/items/{i.GetProperty("index").GetInt32()}")).Body.GetProperty("slot").GetInt32();
            player.Drain<S.NewMagic>();
            player.Send(new C.ItemUse { Link = new CellLinkInfo { GridType = GridType.Inventory, Slot = at, Count = 1 } });
            await Task.Delay(1500);
            bool shown = player.Drain<S.NewMagic>().Any(m => m.Magic.Level == 0);
            var levels = (await Call(HttpMethod.Get, $"api/characters/{ch}")).Body.GetProperty("magics").EnumerateArray().Where(m => m.GetProperty("magic").GetString() == "Defiance").Select(m => m.GetProperty("level").GetInt32()).ToList();
            Check(taught.Status == HttpStatusCode.OK && at >= 0 && known.NeedLevel1 > 35 && !shown && levels.Count == 1 && levels[0] >= 3,
                $"a book for a learnt spell above the character's level leaves its level alone ({bought.Status}, needs {known.NeedLevel1}, slot {at}, levels {string.Join("/", levels)}, new at 0: {shown})");
        }
    }
    finally
    {
        await Call(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AllowAutoHunt"] = false, ["AssistClassSkills"] = false } });
        await Call(HttpMethod.Post, "api/world/clear-monsters", new { map = field.Index });
        await Task.Delay(1500);
    }
}

async Task RunPatchChecks(TestServer server)
{
    var http = server.Http;
    string token = (await Master(http, MasterPassword)).Token!;
    string client = Path.Combine(server.Folder, "PatchClient"), output = Path.Combine(server.Folder, "PatchOut");
    Directory.CreateDirectory(client);
    async Task<(HttpStatusCode Status, JsonElement Body)> Call(HttpMethod method, string path, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await http.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone());
    }
    Task<(HttpStatusCode Status, JsonElement Body)> Upload(string path, byte[] bytes) =>
        Call(HttpMethod.Put, "api/patch/files?path=" + Uri.EscapeDataString(path), new ByteArrayContent(bytes));
    async Task<JsonElement> Built()
    {
        for (int i = 0; i < 100; i++)
        {
            var st = (await Call(HttpMethod.Get, "api/patch")).Body;
            if (st.GetProperty("running").ValueKind == JsonValueKind.Null && st.GetProperty("last").ValueKind == JsonValueKind.Object) return st;
            await Task.Delay(200);
        }
        return default;
    }

    Check((await http.GetAsync("api/patch")).StatusCode == HttpStatusCode.Unauthorized, "the patch page API needs a sign-in");
    Check((await Call(HttpMethod.Post, "api/patch/build")).Status == HttpStatusCode.Conflict, "building without a client folder is refused");
    var cfg = await Call(HttpMethod.Put, "api/config", JsonContent.Create(new { values = new Dictionary<string, object> { ["PatchClientFolder"] = client, ["PatchOutputFolder"] = output } }));
    Check(cfg.Status == HttpStatusCode.OK, "the client and output folders are set in the server settings");

    var exe = new byte[300_000]; new Random(3).NextBytes(exe);
    var lib = Enumerable.Repeat((byte)7, 200_000).ToArray();
    var up1 = await Upload("Zircon.exe", exe);
    var up2 = await Upload("Data/Interface.Zl", lib);
    Check(up1.Status == HttpStatusCode.OK && up2.Status == HttpStatusCode.OK && up2.Body.GetProperty("name").GetString() == @"Data\Interface.Zl"
          && File.ReadAllBytes(Path.Combine(client, "Data", "Interface.Zl")).SequenceEqual(lib), "files upload into the client folder, also into a subfolder");
    Check((await Upload("../escape.txt", new byte[] { 1 })).Status == HttpStatusCode.BadRequest && (await Upload("Data/../../x", new byte[] { 1 })).Status == HttpStatusCode.BadRequest
          && !File.Exists(Path.Combine(server.Folder, "escape.txt")), "upload paths outside the client folder are refused");
    var list = (await Call(HttpMethod.Get, "api/patch/files")).Body;
    Check(list.GetProperty("total").GetInt32() == 2, "the client files are listed");

    var start = await Call(HttpMethod.Post, "api/patch/build");
    var done = await Built();
    Check(start.Status == HttpStatusCode.Accepted && done.ValueKind == JsonValueKind.Object && done.GetProperty("last").GetProperty("error").ValueKind == JsonValueKind.Null
          && done.GetProperty("last").GetProperty("changed").GetArrayLength() == 2 && done.GetProperty("list").GetProperty("files").GetInt32() == 2,
          "the patch is built in the background: 2 files compressed, the list has 2 files");

    Check((await http.GetAsync("patch/PList.Bin")).StatusCode == HttpStatusCode.NotFound, "the patch is not served while PatchServeHttp is off (upstream)");
    await Call(HttpMethod.Put, "api/config", JsonContent.Create(new { values = new Dictionary<string, object> { ["PatchServeHttp"] = true } }));
    var plist = await http.GetAsync("patch/PList.Bin");
    var served = PatchBuilder.ReadList(new MemoryStream(await plist.Content.ReadAsByteArrayAsync()));
    var gz = await http.GetByteArrayAsync("patch/" + PatchBuilder.WebName(@"Data\Interface.Zl"));
    using (var unzip = new System.IO.Compression.GZipStream(new MemoryStream(gz), System.IO.Compression.CompressionMode.Decompress))
    using (var ms = new MemoryStream())
    {
        unzip.CopyTo(ms);
        Check(plist.StatusCode == HttpStatusCode.OK && served.Count == 2 && ms.ToArray().SequenceEqual(lib),
              "with PatchServeHttp on, a Launcher gets PList.Bin and the .gz files from /patch/ without signing in (no restart)");
    }
    Check((await http.GetAsync("patch/..%2FServer.ini")).StatusCode == HttpStatusCode.NotFound && (await http.GetAsync("patch/PList.Bin.tmp")).StatusCode == HttpStatusCode.NotFound,
          "only the patch files are served, nothing outside the output folder");

    Check((await Call(HttpMethod.Post, "api/patch/files/delete", JsonContent.Create(new { path = "Zircon.exe" }))).Status == HttpStatusCode.OK, "a client file can be deleted");
    await Call(HttpMethod.Post, "api/patch/build");
    done = await Built();
    Check(done.GetProperty("last").GetProperty("changed").GetArrayLength() == 0 && done.GetProperty("last").GetProperty("removed").EnumerateArray().Select(e => e.GetString()).SequenceEqual(new[] { "Zircon.exe" }),
          "building again compresses nothing unchanged and drops the deleted file from the list");
    Check((await http.GetStringAsync("app.html")).Contains("js/pages/patch.js"), "the client patch page is loaded by app.html");

    // P9-13: players in the game hear about a new client
    {
        async Task SetCheck(bool on) => await Call(HttpMethod.Put, "api/config", JsonContent.Create(new { values = new Dictionary<string, object> { ["CheckVersion"] = on } }));
        byte[] v1 = { 1, 1, 1 }, v2 = { 2, 2, 2 };
        await Upload("Zircon.dll", v1);
        await Call(HttpMethod.Post, "api/patch/build"); await Built();
        await SetCheck(true);
        try
        {
            await Task.Delay(4000); // the bot of the checks before may still be leaving
            await using var player = await GameBot.ConnectAsync(server.GamePort);
            await player.WaitAsync<G.CheckVersion>(null, TimeSpan.FromSeconds(10));
            player.Send(new G.Version { ClientHash = System.Security.Cryptography.SHA256.HashData(v1) });
            await player.WaitAsync<G.GoodVersion>(null, TimeSpan.FromSeconds(10));
            var login = await player.LoginAsync(GameEmail, GamePassword);
            var into = login.Characters?.Count > 0 ? await player.StartGameAsync(login.Characters[0].CharacterIndex) : null;
            var told = await Call(HttpMethod.Post, "api/patch/notify", JsonContent.Create(new { }));
            string soft = (await player.WaitAsync<S.Chat>(c => c.Type == MessageType.Announcement && c.Text.StartsWith("The game has been updated"), TimeSpan.FromSeconds(10))).Text;
            await Upload("Zircon.dll", v2);
            await Call(HttpMethod.Post, "api/patch/build");
            var last = (await Built()).GetProperty("last");
            string hard = (await player.WaitAsync<S.Chat>(c => c.Type == MessageType.Announcement && c.Text.Contains("cannot log in again"), TimeSpan.FromSeconds(10))).Text;
            Check(into?.Result == StartGameResult.Success && told.Body.GetProperty("told").GetInt32() == 1 && told.Body.GetProperty("outdated").GetInt32() == 0 && last.GetProperty("told").GetInt32() == 1 && hard.Length > 0,
                $"the button tells players; after a build whose client replaces theirs they are told they cannot log in again ({soft} | {hard})");
            await Call(HttpMethod.Post, "api/patch/build");
            Check((await Built()).GetProperty("last").GetProperty("told").ValueKind == JsonValueKind.Null, "a build that changes nothing tells nobody");
        }
        finally { await SetCheck(false); }
        Check((await http.PostAsync("api/patch/notify", null)).StatusCode == HttpStatusCode.Unauthorized, "telling players needs sign-in");

        // P9-17: a player in the game who does not know the digits is disconnected, and asked again after coming back.
        await Task.Delay(4000);
        for (int round = 0; round < 2; round++)
        {
            await using var player = await GameBot.ConnectAsync(server.GamePort);
            var login = await player.LoginAsync(GameEmail, GamePassword);
            var ch = login.Characters[0];
            var into = await player.StartGameAsync(ch.CharacterIndex);
            var sent = round == 0 ? await Call(HttpMethod.Post, $"api/players/{ch.CharacterIndex}/human-check", JsonContent.Create(new { })) : default;
            var again = round == 0 ? await Call(HttpMethod.Post, $"api/players/{ch.CharacterIndex}/human-check", JsonContent.Create(new { })) : default;
            var asked = await player.WaitAsync<S.ZZZZZZZZHumanCheck>(null, TimeSpan.FromSeconds(30));
            for (int i = 0; i < 3; i++) player.Send(new C.ZZZZZZZZHumanAnswer { Number = asked.Number + i, Answer = "nope" });
            bool gone = await player.WaitClosedAsync(TimeSpan.FromSeconds(20));
            Check(into.Result == StartGameResult.Success && asked is { State: S.HumanCheckState.Ask, Registering: false } && gone && (round == 1 || sent.Status == HttpStatusCode.OK && again.Status == HttpStatusCode.Conflict),
                round == 0 ? $"a player picked on the web is asked once and leaves the game after three wrong answers ({sent.Status}, {again.Status}, closed {gone})" : $"it is asked again by itself at the next log-in (closed {gone})");
            await Task.Delay(4000);
        }
        // The same cut-off packets as in run E, from a player in the game; who is thrown out comes back and goes on.
        {
            var kinds = new Queue<Type>(typeof(C.Login).Assembly.GetTypes().Where(x => x.IsSubclassOf(typeof(Library.Network.Packet)) && !x.IsAbstract && x.Namespace == typeof(C.Login).Namespace
                && typeof(Server.Envir.SConnection).GetMethod("Process", new[] { x }) != null // one without a handler is closed too, but the character stays for 20 s
                && x != typeof(C.Logout) && x != typeof(C.ZZZZZZZZHumanAnswer)));
            int all = kinds.Count, entries = 0;
            var failed = new List<string>();
            while (kinds.Count > 0 && entries++ < 60)
            {
                await using var player = await GameBot.ConnectAsync(server.GamePort);
                S.Login login = null!;
                for (int i = 0; i < 60 && (login = await player.LoginAsync(GameEmail, GamePassword)).Result == LoginResult.AlreadyLoggedIn; i++) await Task.Delay(500);
                if (login.Result == LoginResult.Banned) // made-up refining gets a ban, rightly
                {
                    int account = (await ReadJson(await Get(http, "api/accounts?q=" + GameEmail, token))).GetProperty("items")[0].GetProperty("index").GetInt32();
                    await Call(HttpMethod.Post, $"api/accounts/{account}/unban");
                    failed[^1] += " (banned)";
                    login = await player.LoginAsync(GameEmail, GamePassword);
                }
                if (login.Result != LoginResult.Success) { failed.Add($"login: {login.Result} {login.Message}"); break; }
                await player.StartGameAsync(login.Characters[0].CharacterIndex);
                while (kinds.Count > 0)
                {
                    Type kind = kinds.Dequeue();
                    try { player.SendRaw(BitConverter.GetBytes(6).Concat(BitConverter.GetBytes((short)Library.Network.Packet.PacketTypes.ToList().IndexOf(kind))).ToArray()); } catch (IOException) { }
                    if (!await player.WaitClosedAsync(TimeSpan.FromMilliseconds(60))) continue;
                    failed.Add(kind.Name);
                    break;
                }
            }
            string world = (await ReadJson(await http.GetAsync("api/health"))).GetProperty("environment").GetString()!;
            Check(kinds.Count == 0 && world == "running", $"{all} kinds of cut-off packets from a player in the game do not stop the server; closed at: {string.Join(", ", failed)}");
            await Task.Delay(4000);
        }
        // Places at the end of what a number holds, right after a turn, so that they are worked on later, outside the packet.
        {
            await using var player = await GameBot.ConnectAsync(server.GamePort);
            var login = await player.LoginAsync(GameEmail, GamePassword);
            for (int i = 0; i < 40 && login.Result == LoginResult.AlreadyLoggedIn; i++) { await Task.Delay(500); login = await player.LoginAsync(GameEmail, GamePassword); } // after a fight the character stays 10 s
            if (login.Result == LoginResult.Banned) // on a busy computer the ban for made-up refining comes after the loop above
            {
                int account = (await ReadJson(await Get(http, "api/accounts?q=" + GameEmail, token))).GetProperty("items")[0].GetProperty("index").GetInt32();
                await Call(HttpMethod.Post, $"api/accounts/{account}/unban");
                login = await player.LoginAsync(GameEmail, GamePassword);
            }
            var into = await player.StartGameAsync(login.Characters[0].CharacterIndex);
            foreach (int far in new[] { int.MinValue, int.MaxValue, int.MaxValue - 1 })
                for (int shift = 0; shift < 2; shift++)
                {
                    var place = new System.Drawing.Point(unchecked(far + shift * into.StartInformation.Location.X), unchecked(far + shift * into.StartInformation.Location.Y));
                    player.Send(new C.Turn { Direction = MirDirection.Down });
                    player.Send(new C.FishingCast { State = FishingState.Cast, Direction = MirDirection.Up, FloatLocation = place });
                    player.Send(new C.Magic { Type = MagicType.FireWall, Direction = MirDirection.Up, Location = place });
                    await Task.Delay(700);
                }
            string world = (await ReadJson(await http.GetAsync("api/health"))).GetProperty("environment").GetString()!;
            Check(into.Result == StartGameResult.Success && world == "running" && !player.Closed, "impossible places in fishing and spells do not stop the server");
            var map = (Server.Models.Map)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Server.Models.Map));
            bool ends = Task.Run(() => map.GetCells(new System.Drawing.Point(int.MaxValue - 1, int.MaxValue - 1), 0, 1).Count + map.GetCells(new System.Drawing.Point(int.MinValue, int.MinValue), 0, 1).Count).Wait(TimeSpan.FromSeconds(5));
            Check(ends && Library.Functions.Distance(new System.Drawing.Point(0, 0), new System.Drawing.Point(int.MinValue, 0)) == int.MaxValue && !Library.Functions.InRange(0, 0, int.MinValue, 0, 10), "looking at cells there ends, distances are calculated");
            await Task.Delay(4000);
        }
        // Back to choosing a character and in again: a new picture, not a silent end. Cancelled on the web: nothing more.
        {
            await using var player = await GameBot.ConnectAsync(server.GamePort);
            var login = await player.LoginAsync(GameEmail, GamePassword);
            for (int i = 0; i < 40 && login.Result == LoginResult.AlreadyLoggedIn; i++) { await Task.Delay(500); login = await player.LoginAsync(GameEmail, GamePassword); }
            var ch = login.Characters[0];
            await player.StartGameAsync(ch.CharacterIndex);
            var one = await player.WaitAsync<S.ZZZZZZZZHumanCheck>(null, TimeSpan.FromSeconds(30));
            player.Send(new C.Logout());
            await player.WaitAsync<S.GameLogout>(null, TimeSpan.FromSeconds(10));
            await player.StartGameAsync(ch.CharacterIndex);
            var two = await player.WaitAsync<S.ZZZZZZZZHumanCheck>(null, TimeSpan.FromSeconds(30));
            var off = await Call(HttpMethod.Post, $"api/players/{ch.CharacterIndex}/human-check/cancel", JsonContent.Create(new { }));
            var end = await player.WaitAsync<S.ZZZZZZZZHumanCheck>(null, TimeSpan.FromSeconds(10));
            var none = await Call(HttpMethod.Post, $"api/players/{ch.CharacterIndex}/human-check/cancel", JsonContent.Create(new { }));
            Check(one.State == S.HumanCheckState.Ask && two is { State: S.HumanCheckState.Ask, TriesLeft: 3 } && two.Number > one.Number && off.Status == HttpStatusCode.OK && end.State == S.HumanCheckState.Passed && none.Status == HttpStatusCode.Conflict && !player.Closed,
                $"asked again after choosing a character; cancelled on the web it ends ({off.Status}, {end.State}, {none.Status})");
        }
    }
    await Call(HttpMethod.Put, "api/config", JsonContent.Create(new { values = new Dictionary<string, object> { ["PatchServeHttp"] = false, ["PatchClientFolder"] = "" } }));
}

async Task RunMapViewChecks(TestServer server, string maps)
{
    var http = server.Http;
    string token = (await Master(http, MasterPassword)).Token!;
    async Task<HttpResponseMessage> PutCells(int region, string cells)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"api/mapview/region/{region}") { Content = JsonContent.Create(new { cells }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await http.SendAsync(request);
    }
    static int Bits(byte[] a, int n) { int c = 0; for (int i = 0; i < n; i++) c += a[i >> 3] >> (i & 7) & 1; return c; }

    var regions = await ReadJson(await Get(http, "api/db/MapRegion?sort=Size&desc=true&pageSize=200", token));
    // Every region of the official data has a Chinese name (built from words by Tools/BuildNameDictionary).
    using (var regionNameFile = JsonDocument.Parse(await (await http.GetAsync("data/names-zh.json")).Content.ReadAsStringAsync()))
    {
        var regionNames = regionNameFile.RootElement.GetProperty("region");
        var untranslated = new List<string>();
        int regionRows = 0;
        for (int pg = 1; ; pg++)
        {
            var pageRows = await ReadJson(await Get(http, $"api/db/MapRegion?pageSize=500&page={pg}", token));
            foreach (var r in pageRows.GetProperty("items").EnumerateArray())
            {
                regionRows++;
                string d = r.TryGetProperty("Description", out var dv) ? dv.GetString() : null;
                if (!string.IsNullOrWhiteSpace(d) && !regionNames.TryGetProperty(d, out _)) untranslated.Add(d);
            }
            if (pg * 500 >= pageRows.GetProperty("matched").GetInt32()) break;
        }
        Check(regionRows > 1000 && untranslated.Count == 0 && regionNames.GetProperty("Player Spawns").GetString() == "玩家出生点"
              && regionNames.GetProperty("Floor 3 Door W").GetString() == "3层西入口",
            $"every region of the official data ({regionRows}) has a Chinese name (Floor 3 Door W = 3层西入口){(untranslated.Count > 0 ? " — missing: " + string.Join("; ", untranslated.Take(10)) : "")}");
    }
    int regionIdx = -1, mapIdx = -1, regionSize = 0; string fileName = "";
    foreach (var r in regions.GetProperty("items").EnumerateArray())
    {
        if (r.GetProperty("Map").ValueKind != JsonValueKind.Object || r.GetProperty("Size").GetInt32() < 10) continue;
        int mi = r.GetProperty("Map").GetProperty("index").GetInt32();
        var mapRow = await ReadJson(await Get(http, $"api/db/MapInfo/{mi}", token));
        string fn = mapRow.GetProperty("row").GetProperty("FileName").GetString()!;
        if (!File.Exists(Path.Combine(maps, fn + ".map"))) continue;
        regionIdx = r.GetProperty("index").GetInt32(); mapIdx = mi; regionSize = r.GetProperty("Size").GetInt32(); fileName = fn;
        break;
    }
    Check(regionIdx >= 0, "official data has a region on a map whose file exists");
    if (regionIdx < 0) return;

    var gridRes = await Get(http, $"api/mapview/{mapIdx}", token);
    Check(gridRes.StatusCode == HttpStatusCode.OK, $"map view grid returns 200 (got {(int)gridRes.StatusCode})");
    var grid = await ReadJson(gridRes);
    byte[] file = File.ReadAllBytes(Path.Combine(maps, fileName + ".map"));
    int w = file[23] << 8 | file[22], h = file[25] << 8 | file[24], offset = 28 + w * h / 4 * 3;
    Check(grid.GetProperty("width").GetInt32() == w && grid.GetProperty("height").GetInt32() == h, $"grid size matches the map file header ({w}x{h})");
    byte[] walk = Convert.FromBase64String(grid.GetProperty("walkable").GetString()!);
    // Independent reading of the file (cells are stored column by column, 14 bytes each; walkable = flag bits 0 and 1).
    int expected = 0; bool layoutOk = true;
    for (int x = 0; x < w; x++)
        for (int y = 0; y < h; y++)
        {
            byte flag = file[offset + (x * h + y) * 14];
            bool ok = (flag & 3) == 3;
            if (ok) expected++;
            if (ok != ((walk[(y * w + x) >> 3] >> ((y * w + x) & 7) & 1) == 1)) layoutOk = false;
        }
    Check(walk.Length == (w * h + 7) / 8 && layoutOk && Bits(walk, w * h) == expected, $"walkable bits match the map file cell by cell ({expected} walkable)");
    Check(grid.GetProperty("regions").EnumerateArray().Any(r => r.GetProperty("index").GetInt32() == regionIdx), "grid lists the map's regions");

    var region = await ReadJson(await Get(http, $"api/mapview/region/{regionIdx}", token));
    byte[] original = Convert.FromBase64String(region.GetProperty("cells").GetString()!);
    Check(region.GetProperty("outside").GetInt32() == 0 && Bits(original, w * h) == regionSize, $"region cells match its stored size ({regionSize})");

    var same = await PutCells(regionIdx, Convert.ToBase64String(original));
    Check(same.StatusCode == HttpStatusCode.OK && (await ReadJson(same)).GetProperty("region").GetProperty("size").GetInt32() == regionSize, "re-applying the same cells keeps the region size");

    // Small selection (stored as a point list): three walkable cells.
    var three = new byte[walk.Length]; var picked = new List<int>();
    for (int i = 0; i < w * h && picked.Count < 3; i++) if ((walk[i >> 3] >> (i & 7) & 1) == 1) { three[i >> 3] |= (byte)(1 << (i & 7)); picked.Add(i); }
    var small = await PutCells(regionIdx, Convert.ToBase64String(three));
    Check(small.StatusCode == HttpStatusCode.OK, "repainting a region to three cells succeeds");
    var back = Convert.FromBase64String((await ReadJson(await Get(http, $"api/mapview/region/{regionIdx}", token))).GetProperty("cells").GetString()!);
    Check(back.SequenceEqual(three), "the three painted cells read back exactly");
    var row = (await ReadJson(await Get(http, $"api/db/MapRegion/{regionIdx}", token))).GetProperty("row");
    Check(row.GetProperty("Size").GetInt32() == 3, "editor row shows the new size");
    var status = await ReadJson(await Get(http, "api/db/status", token));
    Check(status.GetProperty("dirty").GetBoolean(), "repainting marks the editor as having unsaved changes");

    // Dense selection (stored as a bit set over the whole map): every walkable cell.
    var dense = await PutCells(regionIdx, Convert.ToBase64String(walk));
    Check(dense.StatusCode == HttpStatusCode.OK && (await ReadJson(dense)).GetProperty("region").GetProperty("size").GetInt32() == expected, "repainting to every walkable cell succeeds");
    back = Convert.FromBase64String((await ReadJson(await Get(http, $"api/mapview/region/{regionIdx}", token))).GetProperty("cells").GetString()!);
    Check(back.SequenceEqual(walk), "the dense region reads back exactly");

    Check((await PutCells(regionIdx, Convert.ToBase64String(new byte[3]))).StatusCode == HttpStatusCode.BadRequest, "cells of the wrong length are refused (400)");
    Check((await PutCells(regionIdx, "not base64!")).StatusCode == HttpStatusCode.BadRequest, "cells that are not base64 are refused (400)");
    Check((await Get(http, "api/mapview/region/99999999", token)).StatusCode == HttpStatusCode.NotFound, "unknown region is 404");
    Check((await Get(http, "api/mapview/99999999", token)).StatusCode == HttpStatusCode.NotFound, "unknown map is 404");
    Check((await Get(http, $"api/mapview/{mapIdx}", "")).StatusCode == HttpStatusCode.Unauthorized, "map view needs a login");

    await Send(http, HttpMethod.Post, "api/db/discard", token);
    back = Convert.FromBase64String((await ReadJson(await Get(http, $"api/mapview/region/{regionIdx}", token))).GetProperty("cells").GetString()!);
    Check(back.SequenceEqual(original), "discarding the editor restores the original region");

    var page = await http.GetAsync("js/pages/mapview.js");
    Check(page.StatusCode == HttpStatusCode.OK && (await http.GetStringAsync("app.html")).Contains("js/pages/mapview.js"), "map view page is served and loaded by app.html");
    Check((await http.GetStringAsync("js/pages/diagnostics.js")).Contains("api/diagnostics/maps"), "the diagnostics page shows map loading and memory");

    // The old MapViewer's look: the map drawn with the client's art, decoded on the server (WebAdminClientPath).
    Check(grid.GetProperty("art").GetString() == "no_client_path" && (await Get(http, $"api/mapview/{mapIdx}/art", token)).StatusCode == HttpStatusCode.NotFound,
          "without a client folder the map art is off and the grid says why");
    string clientDir = Directory.GetParent(maps.TrimEnd(Path.DirectorySeparatorChar))!.FullName;
    var setClient = new HttpRequestMessage(HttpMethod.Put, "api/config") { Content = JsonContent.Create(new { values = new Dictionary<string, object> { ["WebAdminClientPath"] = clientDir } }) };
    setClient.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    await http.SendAsync(setClient);
    Check((await ReadJson(await Get(http, $"api/mapview/{mapIdx}", token))).GetProperty("art").ValueKind == JsonValueKind.Null, "with the client folder set the grid says the art can be drawn");
    static (int W, int H, byte[] Rgba) ReadPng(byte[] png)
    {
        int pos = 8, w = 0, h = 0; var idat = new MemoryStream();
        while (pos + 8 <= png.Length)
        {
            int len = png[pos] << 24 | png[pos + 1] << 16 | png[pos + 2] << 8 | png[pos + 3];
            string type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            if (type == "IHDR") { w = png[pos + 8] << 24 | png[pos + 9] << 16 | png[pos + 10] << 8 | png[pos + 11]; h = png[pos + 12] << 24 | png[pos + 13] << 16 | png[pos + 14] << 8 | png[pos + 15]; }
            if (type == "IDAT") idat.Write(png, pos + 8, len);
            pos += 12 + len;
        }
        idat.Position = 0;
        var raw = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(idat, System.IO.Compression.CompressionMode.Decompress)) z.CopyTo(raw);
        byte[] rows = raw.ToArray(), rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++) Buffer.BlockCopy(rows, y * (w * 4 + 1) + 1, rgba, y * w * 4, w * 4); // filter 0 rows
        return (w, h, rgba);
    }
    var artRes = await Get(http, $"api/mapview/{mapIdx}/art?cellPx=4", token);
    byte[] floorPng = await artRes.Content.ReadAsByteArrayAsync();
    var floor = ReadPng(floorPng);
    int lit = 0; for (int i = 0; i < floor.W * floor.H; i++) if (floor.Rgba[i * 4] + floor.Rgba[i * 4 + 1] + floor.Rgba[i * 4 + 2] > 30) lit++;
    Check(artRes.StatusCode == HttpStatusCode.OK && artRes.Content.Headers.ContentType?.MediaType == "image/png" && floor.W == w * 4 && floor.H == h * 4 * 2 / 3,
          $"the map art is a PNG, 4 pixels a cell wide, cells 3:2 ({floor.W}x{floor.H}, {floorPng.Length / 1024} KB)");
    Check(lit > floor.W * floor.H / 2, $"the floor is drawn from the client's tiles ({lit * 100L / Math.Max(1, floor.W * floor.H)}% of the picture)");
    byte[] objectsPng = await (await Get(http, $"api/mapview/{mapIdx}/art?cellPx=4&objects=true", token)).Content.ReadAsByteArrayAsync();
    var withObjects = ReadPng(objectsPng);
    int differ = 0; for (int i = 0; i < floor.Rgba.Length; i += 4) if (floor.Rgba[i] != withObjects.Rgba[i] || floor.Rgba[i + 1] != withObjects.Rgba[i + 1]) differ++;
    Check(withObjects.W == floor.W && differ > 0, $"with objects, houses and trees are drawn over the floor ({differ} pixels differ)");
    var big = ReadPng(await (await Get(http, $"api/mapview/{mapIdx}/art?cellPx=48", token)).Content.ReadAsByteArrayAsync());
    Check(big.W <= 4096 && (long)big.W * big.H <= 16_000_000, $"a big picture is kept within 4096 pixels wide and 16 million pixels ({big.W}x{big.H})");
    Check((await Get(http, $"api/mapview/{mapIdx}/art", "")).StatusCode == HttpStatusCode.Unauthorized, "the map art needs a login");
    // The same tile decoded independently from the library: the first back tile of the map, at full size, matches.
    {
        int firstFile = file[28], firstImage = file[29] | file[30] << 8;
        string lib = Path.Combine(clientDir, Library.PathUtil.Native(Library.Libraries.LibraryList[Library.Libraries.KROrder[firstFile]]));
        using var br = new BinaryReader(File.OpenRead(lib));
        int headerLen = br.ReadInt32(); var meta = new BinaryReader(new MemoryStream(br.ReadBytes(headerLen)));
        int count = meta.ReadInt32(); int position = 0; short tw = 0, th = 0;
        for (int i = 0; i <= firstImage && i < count; i++)
        {
            if (!meta.ReadBoolean()) continue;
            int pPos = meta.ReadInt32(); short pw = meta.ReadInt16(), ph = meta.ReadInt16(); meta.ReadBytes(17); // offsets 4, shadow type 1, shadow size and offset 8, overlay size 4
            if (i == firstImage) { position = pPos; tw = pw; th = ph; }
        }
        // Output pixel (0,0) at 4 pixels a cell (scale 1/12) samples source pixel (6,6): block (1,1), pixel (2,2) in it.
        int blocksPerRow = (tw + 3) / 4;
        br.BaseStream.Seek(position + (1 * blocksPerRow + 1) * 8, SeekOrigin.Begin);
        byte[] block = br.ReadBytes(8);
        int c0 = block[0] | block[1] << 8, c1 = block[2] | block[3] << 8;
        int bits = block[4] | block[5] << 8 | block[6] << 16 | block[7] << 24, idx = (bits >> (2 * (2 * 4 + 2))) & 3;
        int[] Rgb(int c) { int r = (c >> 11) & 31, g = (c >> 5) & 63, bl = c & 31; return new[] { r << 3 | r >> 2, g << 2 | g >> 4, bl << 3 | bl >> 2 }; }
        int[] p0 = Rgb(c0), p1 = Rgb(c1), e = new int[3];
        for (int k = 0; k < 3; k++)
            e[k] = idx == 0 ? p0[k] : idx == 1 ? p1[k] : c0 > c1 ? (idx == 2 ? (2 * p0[k] + p1[k]) / 3 : (p0[k] + 2 * p1[k]) / 3) : (idx == 2 ? (p0[k] + p1[k]) / 2 : 0);
        // Cell (0,0) may have a cell-sized middle or front piece drawn over the floor; then the check does not apply.
        int c00 = 28 + (w / 2) * (h / 2) * 3;
        bool overlaid = new[] { file[c00 + 3], file[c00 + 4] }.Any(f => Library.Libraries.KROrder.TryGetValue(f, out var lf) && lf != Library.LibraryFile.Tilesc);
        Check(tw == 96 && (overlaid || (floor.Rgba[0] == e[0] && floor.Rgba[1] == e[1] && floor.Rgba[2] == e[2])),
              $"a floor pixel is the library's DXT1 colour, decoded independently (tile {firstImage}: {e[0]},{e[1]},{e[2]}; drawn {floor.Rgba[0]},{floor.Rgba[1]},{floor.Rgba[2]}{(overlaid ? "; covered by a middle piece" : "")})");
    }
    var clearClient = new HttpRequestMessage(HttpMethod.Put, "api/config") { Content = JsonContent.Create(new { values = new Dictionary<string, object> { ["WebAdminClientPath"] = "" } }) };
    clearClient.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    await http.SendAsync(clearClient);
    Check((await http.GetStringAsync("js/pages/mapview.js")).Contains("/art?objects="), "the map view page offers the art backdrop");

    // The old MovementInfo window's "Hide Used Sources / Destinations": the region picker can leave out used regions.
    var move = (await ReadJson(await Get(http, "api/db/MovementInfo?pageSize=50", token))).GetProperty("items").EnumerateArray()
        .First(m => m.GetProperty("SourceRegion").ValueKind == JsonValueKind.Object);
    int usedRegion = move.GetProperty("SourceRegion").GetProperty("index").GetInt32();
    var plain = await ReadJson(await Get(http, $"api/db/MapRegion/lookup?q={usedRegion}", token));
    var unused = await ReadJson(await Get(http, $"api/db/MapRegion/lookup?q={usedRegion}&unusedBy=MovementInfo.SourceRegion", token));
    Check(plain.EnumerateArray().Any(r => r.GetProperty("index").GetInt32() == usedRegion) && !unused.EnumerateArray().Any(r => r.GetProperty("index").GetInt32() == usedRegion),
          $"lookup with unusedBy leaves out a region already used as a teleport source (#{usedRegion})");
    Check((await Get(http, "api/db/MapRegion/lookup?q=a&unusedBy=MovementInfo.Nope", token)).StatusCode == HttpStatusCode.BadRequest
          && (await Get(http, "api/db/MapRegion/lookup?q=a&unusedBy=ItemInfo.ItemName", token)).StatusCode == HttpStatusCode.BadRequest,
          "unusedBy must name a field that refers to the table");
    var goldRow = (await ReadJson(await Get(http, "api/db/ItemInfo?q=Gold&pageSize=50", token))).GetProperty("items").EnumerateArray().First(r => r.GetProperty("ItemName").GetString() == "Gold");
    object GoldBatch(int effect) => new { rows = new[] { new { index = goldRow.GetProperty("index").GetInt32(), values = new Dictionary<string, object> { ["Effect"] = effect } } } };
    var sameEffect = await PostJson(http, "api/db/ItemInfo/batch", token, GoldBatch(1));
    var newEffect = await PostJson(http, "api/db/ItemInfo/batch", token, GoldBatch(987654));
    await PostJson(http, "api/db/discard", token, new { });
    Check(goldRow.GetProperty("Effect").GetString() == "1" && sameEffect.StatusCode == HttpStatusCode.OK && newEffect.StatusCode == HttpStatusCode.BadRequest,
          "a stored value the enum no longer names can be pasted back unchanged; another unknown one is refused");
    Check((await http.GetStringAsync("js/pages/db.js")).Contains("UNUSED_FILTERS") && (await http.GetStringAsync("js/app.js")).Contains("g.processCount"),
          "the content editor offers the filter for MovementInfo regions; the dashboard shows the objects processed");
}

async Task RunGameChecks(TestServer server)
{
    var http = server.Http;
    string token = (await Master(http, MasterPassword)).Token!;

    await using var bot = await GameBot.ConnectAsync(server.GamePort);
    Check(await bot.RegisterAsync(GameEmail, GamePassword) == NewAccountResult.Success, "bot registers an account (local IP: activated at once)");
    var login = await bot.LoginAsync(GameEmail, GamePassword);
    Check(login.Result == LoginResult.Success, $"bot logs in (got {login.Result})");
    if (login.Result != LoginResult.Success) return;
    var created = await bot.CreateCharacterAsync(GameCharacter, MirClass.Warrior);
    Check(created.Result == NewCharacterResult.Success, $"bot creates a character (got {created.Result})");
    if (created.Result != NewCharacterResult.Success) return;
    // Decision 7: letters and digits 3-15, or a name with Chinese characters 2-8.
    foreach (var (name, ok) in new[] { ("测试", true), ("测试角色ab12", true), ("测试角色ab123", false), ("测试角色测试角色", true), ("测试角色测试角色测", false), ("测", false), ("ab", false),
                                       ("测试_1", false), ("Abcdefghijklmn1", true) })
    {
        var made = await bot.CreateCharacterAsync(name, MirClass.Wizard);
        Check((made.Result == NewCharacterResult.Success) == ok && (ok || made.Result == NewCharacterResult.BadCharacterName),
              $"character name '{name}' is {(ok ? "accepted" : "refused")} (got {made.Result})");
        if (made.Result == NewCharacterResult.Success)
        {
            bot.Send(new C.DeleteCharacter { CharacterIndex = made.Character.CharacterIndex, CheckSum = "" });
            Check((await bot.WaitAsync<S.DeleteCharacter>()).Result == DeleteCharacterResult.Success, $"the test character '{name}' is deleted again");
        }
    }
    var start = await bot.StartGameAsync(created.Character.CharacterIndex);
    Check(start.Result == StartGameResult.Success, $"bot enters the game (got {start.Result} {start.Message})");
    if (start.Result != StartGameResult.Success) return;
    // Decision 15: the weapon cap by quality reaches the client on entering the game (0 = none) and when it changes.
    {
        var limit = await bot.WaitAsync<S.ZWeaponRefineLimit>(null, TimeSpan.FromSeconds(5));
        Check(limit.Cap == 0 && limit.RarityStep == 3, $"entering the game sends the weapon cap (cap {limit.Cap}, step {limit.RarityStep}: none, upstream)");
        int top = Globals.WeaponExperienceList.Count;
        Check(Globals.WeaponMaxLevel(Rarity.Common, 0, 3) == top && Globals.WeaponMaxLevel(Rarity.Elite, 0, 3) == top
              && Globals.WeaponMaxLevel(Rarity.Elite, 20, 3) == Math.Min(20, top) && Globals.WeaponMaxLevel(Rarity.Superior, 20, 3) == Math.Min(17, top)
              && Globals.WeaponMaxLevel(Rarity.Common, 20, 3) == Math.Min(14, top) && Globals.WeaponMaxLevel(Rarity.Common, 2, 3) == 1 && Globals.WeaponMaxLevel(Rarity.Elite, 999, 3) == top,
              $"weapon cap by quality: none by default, fork values 20 / 17 / 14, never below 1 or above {top}");
        var capOk = await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["WeaponRefineCap"] = 20 } });
        var pushed = await bot.WaitAsync<S.ZWeaponRefineLimit>(l => l.Cap == 20, TimeSpan.FromSeconds(5));
        Check(capOk.Status == HttpStatusCode.OK && pushed.Cap == 20 && pushed.RarityStep == 3, "changing the weapon cap tells the players in the game at once");
        await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["WeaponRefineCap"] = 0 } });
        await bot.WaitAsync<S.ZWeaponRefineLimit>(l => l.Cap == 0, TimeSpan.FromSeconds(5));
    }
    Check((await ReadJson(await http.GetAsync("api/health"))).GetProperty("players").GetInt32() == 1, "health reports 1 player online");
    var monitorOn = await PostJson(http, "api/diagnostics/packets/monitor", token, new { enabled = true });
    Check(monitorOn.StatusCode == HttpStatusCode.OK, $"packet monitoring switched on with a player online (got {(int)monitorOn.StatusCode})");
    // Decision 10 ④: map loading and memory.
    {
        var mapsResp = await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "api/diagnostics/maps") { Headers = { Authorization = new("Bearer", token) } });
        var mapStatus = await ReadJson(mapsResp);
        var items = mapStatus.GetProperty("items").EnumerateArray().ToList();
        var loaded = items.Where(i => i.GetProperty("loaded").GetBoolean()).ToList();
        var withPlayer = loaded.SelectMany(i => i.GetProperty("copies").EnumerateArray()).Where(c => c.GetProperty("players").GetInt32() == 1).ToList();
        Check(mapsResp.StatusCode == HttpStatusCode.OK && mapStatus.GetProperty("totalMaps").GetInt32() == items.Count && items.Count > 100
              && mapStatus.GetProperty("lazyLoad").GetBoolean() && loaded.Count >= 1 && loaded.Count < items.Count && mapStatus.GetProperty("loadedMaps").GetInt32() == loaded.Count,
              $"map status lists every map and which are loaded ({loaded.Count} of {items.Count} loaded with lazy loading)");
        Check(withPlayer.Count == 1 && withPlayer[0].GetProperty("cellObjects").GetInt32() > 0 && withPlayer[0].GetProperty("cellObjects").GetInt32() < withPlayer[0].GetProperty("cells").GetInt32(),
              $"decision 10 ②: cell objects are made only where needed ({withPlayer.FirstOrDefault().GetProperty("cellObjects")} of {withPlayer.FirstOrDefault().GetProperty("cells")} walkable cells)");
        Check(withPlayer.Count == 1 && withPlayer[0].GetProperty("bytes").GetInt64() > 0 && withPlayer[0].GetProperty("cells").GetInt32() > 0
              && withPlayer[0].GetProperty("idleMinutes").GetDouble() == 0, "the bot's map shows one player, its walkable cells and a size estimate");
        Check(items.Where(i => !i.GetProperty("loaded").GetBoolean()).All(i => i.GetProperty("bytes").GetInt64() == 0 && i.GetProperty("copies").GetArrayLength() == 0)
              && mapStatus.GetProperty("estimatedBytes").GetInt64() == loaded.Sum(i => i.GetProperty("bytes").GetInt64()) && mapStatus.GetProperty("workingSetBytes").GetInt64() > 0,
              "maps not loaded take no cell memory; the total is the sum of the loaded maps");
    }

    // ---- Online players (P1-10) ----
    async Task<(HttpStatusCode Status, JsonElement Body)> Post(string path, object body)
    {
        var r = await PostJson(http, path, token, body);
        return (r.StatusCode, r.StatusCode == HttpStatusCode.NoContent ? default : await ReadJson(r));
    }
    async Task<(HttpStatusCode Status, JsonElement Body)> Put(string path, object body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        var r = await http.SendAsync(req);
        return (r.StatusCode, await ReadJson(r));
    }
    async Task<JsonElement> Me() => (await ReadJson(await Get(http, "api/players", token))).GetProperty("items").EnumerateArray().First(p => p.GetProperty("name").GetString() == GameCharacter);

    var players = await ReadJson(await Get(http, "api/players", token));
    Check(players.GetProperty("count").GetInt32() == 1 && players.GetProperty("stages").GetProperty("Game").GetInt32() == 1, "online list: 1 player, 1 connection in the Game stage");
    var me = await Me();
    int idx = me.GetProperty("index").GetInt32();
    int accountIdx = me.GetProperty("accountIndex").GetInt32();
    string startMap = me.GetProperty("mapFile").GetString()!;
    Check(me.GetProperty("account").GetString() == GameEmail && me.GetProperty("ip").GetString() == "127.0.0.1" && !string.IsNullOrEmpty(startMap), $"online row: account, IP and map ({me.GetProperty("map").GetString()})");

    // Message and announcement reach the client as chat packets.
    Check((await Post($"api/players/{idx}/message", new { text = "hello from the web" })).Status == HttpStatusCode.NoContent, "private message accepted");
    var whisper = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("hello from the web"));
    Check(whisper.Type == MessageType.GMWhisperIn && whisper.Text.StartsWith("[GM]"), "client receives the GM whisper");
    var ann = await Post("api/players/announce", new { text = "server restarts soon" });
    Check(ann.Status == HttpStatusCode.OK && ann.Body.GetProperty("sent").GetInt32() == 1, "announcement sent to 1 connection");
    Check((await bot.WaitAsync<S.Chat>(c => c.Text == "server restarts soon")).Type == MessageType.Announcement, "client receives the announcement");

    // The fork's web admin actions: grant a skill, spawn monsters near the player, clear monsters.
    if (Part("D"))
    {
        var magics = (await ReadJson(await Get(http, "api/lookup/magics?q=a", token))).EnumerateArray().ToList();
        var mobs = (await ReadJson(await Get(http, "api/lookup/monsters?q=a", token))).EnumerateArray().Where(m => !m.GetProperty("boss").GetBoolean()).ToList();
        if (magics.Count == 0 || mobs.Count == 0) Console.WriteLine($"  skip skill/spawn checks: no skills ({magics.Count}) or monsters ({mobs.Count}) in this data");
        else
        {
            var botClass = Enum.Parse<MirClass>((await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0].GetProperty("class").GetString()!);
            bool Fits(JsonElement m) { var rc = Enum.Parse<RequiredClass>(m.GetProperty("class").GetString()!); return rc == RequiredClass.None || ((int)rc & (1 << (int)botClass)) != 0; }
            var magicRow = magics.First(Fits);
            string magicName = magicRow.GetProperty("name").GetString()!;
            var otherMagic = magics.FirstOrDefault(m => !Fits(m));
            if (otherMagic.ValueKind == JsonValueKind.Object)
                Check((await Post($"api/players/{idx}/skill", new { magic = otherMagic.GetProperty("name").GetString(), level = 1 })).Status == HttpStatusCode.Conflict,
                    $"a {botClass} cannot be given another class's skill ({otherMagic.GetProperty("name").GetString()})");
            bot.Drain<S.NewMagic>();
            var skill = await Post($"api/players/{idx}/skill", new { magic = magicName, level = 3 });
            var newMagic = await bot.WaitAsync<S.NewMagic>(null, TimeSpan.FromSeconds(5));
            Check(skill.Status == HttpStatusCode.OK && skill.Body.GetProperty("level").GetInt32() == 3 && newMagic.Magic.Level == 3 && newMagic.Magic.InfoIndex == magicRow.GetProperty("index").GetInt32(),
                $"grant skill: {magicName} level 3 reaches the client");
            var relevel = await Post($"api/players/{idx}/skill", new { magic = magicName, level = 1 });
            Check(relevel.Status == HttpStatusCode.OK && !relevel.Body.GetProperty("added").GetBoolean() && relevel.Body.GetProperty("level").GetInt32() == 1, $"granting a skill the player has sets its level ({relevel.Status} {(relevel.Status == HttpStatusCode.OK ? relevel.Body.ToString() : "")})");
            Check((await Post($"api/players/{idx}/skill", new { magic = magicName, level = 9 })).Status == HttpStatusCode.BadRequest
                  && (await Post($"api/players/{idx}/skill", new { magic = "no such skill", level = 1 })).Status == HttpStatusCode.NotFound, "skill level above 4 and unknown skills are rejected");
            // Fork 技能最高等级: the cap is a setting; the players in the game hear it at once; out of range is refused.
            var tooLow = await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["MagicMaxLevel"] = 3 } });
            var tooHigh = await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["MagicMaxLevel"] = 11 } });
            bot.Drain<S.ZZZCastSettings>();
            var capSix = await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["MagicMaxLevel"] = 6 } });
            var heard = await bot.WaitAsync<S.ZZZCastSettings>(c => c.MagicMaxLevel == 6, TimeSpan.FromSeconds(5));
            var six = await Post($"api/players/{idx}/skill", new { magic = magicName, level = 6 });
            var seven = await Post($"api/players/{idx}/skill", new { magic = magicName, level = 7 });
            Check(tooLow.Status == HttpStatusCode.BadRequest && tooHigh.Status == HttpStatusCode.BadRequest && capSix.Status == HttpStatusCode.OK
                  && heard.MagicMaxLevel == 6 && six.Status == HttpStatusCode.OK && seven.Status == HttpStatusCode.BadRequest,
                  $"skill cap 6: players are told, level 6 is accepted and 7 refused; 3 and 11 are not allowed ({tooLow.Status}/{tooHigh.Status}/{capSix.Status}/{six.Status}/{seven.Status})");
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["MagicMaxLevel"] = 4 } });
            await bot.WaitAsync<S.ZZZCastSettings>(c => c.MagicMaxLevel == 4, TimeSpan.FromSeconds(5));
            await Post($"api/players/{idx}/skill", new { magic = magicName, level = 1 });

            int mobIdx = mobs[0].GetProperty("index").GetInt32();
            string mobName = mobs[0].GetProperty("name").GetString()!;
            bot.Drain<S.ObjectMonster>();
            var spawn = await Post($"api/players/{idx}/spawn", new { monster = mobIdx.ToString(), count = 3, range = 2 });
            await Task.Delay(800);
            var appeared = bot.Drain<S.ObjectMonster>().Where(m => m.MonsterIndex == mobIdx).ToList();
            Check(spawn.Status == HttpStatusCode.OK && spawn.Body.GetProperty("spawned").GetInt32() == 3 && appeared.Count >= 3,
                $"spawn: 3 {mobName} appear near the player ({appeared.Count} seen)");
            Check((await Post($"api/players/{idx}/spawn", new { monster = mobName, count = 101 })).Status == HttpStatusCode.BadRequest
                  && (await Post($"api/players/{idx}/spawn", new { monster = mobName, count = 1, range = 11 })).Status == HttpStatusCode.BadRequest, "spawn count over 100 or range over 10 is rejected");
            bot.Drain<S.ObjectRemove>();
            var clearKind = await Post("api/world/clear-monsters", new { monster = mobIdx.ToString() });
            await Task.Delay(800);
            var removed = bot.Drain<S.ObjectRemove>().Select(r => r.ObjectID).ToHashSet();
            Check(clearKind.Status == HttpStatusCode.OK && clearKind.Body.GetProperty("cleared").GetInt32() >= 3 && appeared.All(m => removed.Contains(m.ObjectID)),
                $"clear by kind: the spawned {mobName} are removed ({clearKind.Body.GetProperty("cleared").GetInt32()} on the server)");
            Check((await Post("api/world/clear-monsters", new { })).Status == HttpStatusCode.BadRequest, "clearing needs a map or a monster");
        }
    }

    const string MateEmail = "mate@test.local", MateCharacter = "WebMate";
    // P5-1 guilds: the bot leads a new guild, an offline character joins, settings and members change, then it is disbanded.
    if (Part("D"))
    {
        await using (var reg = await GameBot.ConnectAsync(server.GamePort))
        {
            await reg.RegisterAsync(MateEmail, "MatePass1");
            await reg.LoginAsync(MateEmail, "MatePass1");
            await reg.CreateCharacterAsync(MateCharacter, MirClass.Warrior);
        }
        // The server lets a closed connection go up to its 20 s time-out after the last data; until then the account
        // counts as logged in (at character select), and offline-only edits are refused.
        int mateAccount = (await ReadJson(await Get(http, "api/accounts?q=" + MateEmail, token))).GetProperty("items")[0].GetProperty("index").GetInt32();
        var mateGone = System.Diagnostics.Stopwatch.StartNew();
        Check(await WaitUntil(async () => !(await ReadJson(await Get(http, $"api/accounts/{mateAccount}", token))).GetProperty("account").GetProperty("online").GetBoolean(), TimeSpan.FromSeconds(40)),
            $"the closed registration connection leaves within the server's time-out ({mateGone.ElapsedMilliseconds} ms)");
        async Task<JsonElement> Guild(int gi) => await ReadJson(await Get(http, $"api/guilds/{gi}", token));
        // A GuildUpdate matching the test, or null; on a miss the packet types seen go into the message.
        string seenTypes = "";
        async Task<S.GuildUpdate?> GuildUpdate(Func<S.GuildUpdate, bool> match)
        {
            try { return await bot.WaitAsync(match, TimeSpan.FromSeconds(5)); }
            catch (TimeoutException)
            {
                var all = bot.Drain<Library.Network.Packet>();
                seenTypes = " — seen: " + string.Join(", ", all.Select(x => x is S.GuildUpdate u ? $"GuildUpdate(funds {u.GuildFunds}, members {u.Members?.Count})" : x.GetType().Name).Distinct().Take(20));
                return null;
            }
        }
        JsonElement MemberNamed(JsonElement d, string name) => d.GetProperty("members").EnumerateArray().First(m => m.GetProperty("character").GetProperty("name").GetString() == name);

        bot.Drain<S.GuildInfo>();
        var made = await Post("api/guilds", new { name = "WebGuild", leader = GameCharacter });
        var info = await bot.WaitAsync<S.GuildInfo>(g => g.Guild != null, TimeSpan.FromSeconds(5));
        Check(made.Status == HttpStatusCode.OK && info.Guild.GuildName == "WebGuild", "create a guild: the online leader gets the guild window");
        int gi = made.Body.GetProperty("index").GetInt32();
        Check((await Post("api/guilds", new { name = "WebGuild", leader = MateCharacter })).Status == HttpStatusCode.Conflict
              && (await Post("api/guilds", new { name = "Other", leader = GameCharacter })).Status == HttpStatusCode.Conflict
              && (await Post("api/guilds", new { name = "bad name!!", leader = MateCharacter })).Status == HttpStatusCode.BadRequest
              && (await Post("api/guilds", new { name = "Other", leader = "nobody" })).Status == HttpStatusCode.NotFound,
            "create refuses a taken name, a leader already in a guild, a bad name and an unknown character");
        var glist = await ReadJson(await Get(http, "api/guilds?q=WebGuild", token));
        Check(glist.GetProperty("total").GetInt32() == 1 && glist.GetProperty("items")[0].GetProperty("leader").GetString() == GameCharacter
              && glist.GetProperty("items")[0].GetProperty("online").GetInt32() == 1, "guild list: leader and online count");

        bot.Drain<S.GuildNoticeChanged>(); bot.Drain<S.GuildUpdate>();
        var edit = await ItemCall(HttpMethod.Put, $"api/guilds/{gi}", new { notice = "hello guild", funds = 5000, memberLimit = 20, tax = 5 });
        var noticePkt = await bot.WaitAsync<S.GuildNoticeChanged>(null, TimeSpan.FromSeconds(5));
        var upd = await GuildUpdate(u => u.GuildFunds == 5000);
        Check(edit.Status == HttpStatusCode.OK && noticePkt.Notice == "hello guild" && upd?.MemberLimit == 20 && upd.Tax == 5, $"edit settings: the online member gets the new notice, funds, limit and tax{(upd == null ? seenTypes : "")}");
        Check((await ItemCall(HttpMethod.Put, $"api/guilds/{gi}", new { memberLimit = 0 })).Status == HttpStatusCode.BadRequest
              && (await ItemCall(HttpMethod.Put, $"api/guilds/{gi}", new { funds = -1 })).Status == HttpStatusCode.BadRequest
              && (await ItemCall(HttpMethod.Put, $"api/guilds/{gi}", new { })).Status == HttpStatusCode.BadRequest, "edit refuses bad values and empty edits");

        bot.Drain<S.GuildUpdate>();
        var add = await Post($"api/guilds/{gi}/members", new { character = MateCharacter });
        var joined = await GuildUpdate(u => u.Members.Any(m => m.Name == MateCharacter));
        Check(add.Status == HttpStatusCode.OK && joined != null, $"add an offline character: online members see the new member{(joined == null ? seenTypes : "")}");
        var d1 = await Guild(gi);
        int mateMember = MemberNamed(d1, MateCharacter).GetProperty("index").GetInt32();
        int botMember = MemberNamed(d1, GameCharacter).GetProperty("index").GetInt32();
        var perm = await ItemCall(HttpMethod.Put, $"api/guilds/{gi}/members/{mateMember}", new { rank = "Officer", permissions = new[] { "EditNotice", "Storage" } });
        var mateNow = MemberNamed(await Guild(gi), MateCharacter);
        Check(perm.Status == HttpStatusCode.OK && mateNow.GetProperty("rank").GetString() == "Officer"
              && mateNow.GetProperty("permissions").EnumerateArray().Select(x => x.GetString()).OrderBy(x => x).SequenceEqual(new[] { "EditNotice", "Storage" }),
            "member rank and permissions change");
        Check((await ItemCall(HttpMethod.Put, $"api/guilds/{gi}/members/{botMember}", new { permissions = Array.Empty<string>() })).Status == HttpStatusCode.Conflict
              && (await Post($"api/guilds/{gi}/members/{botMember}/remove", new { })).Status == HttpStatusCode.Conflict
              && (await ItemCall(HttpMethod.Put, $"api/guilds/{gi}/members/{mateMember}", new { permissions = new[] { "Fly" } })).Status == HttpStatusCode.BadRequest,
            "the only leader cannot lose leadership or be removed; unknown permissions are refused");
        bot.Drain<S.GuildUpdate>();
        var lead = await Post($"api/guilds/{gi}/members/{mateMember}/leader", new { });
        var leadPkt = await GuildUpdate(u => u.Members.Any(m => m.Name == GameCharacter && m.Permission != GuildPermission.Leader));
        var d2 = await Guild(gi);
        Check(lead.Status == HttpStatusCode.OK && MemberNamed(d2, MateCharacter).GetProperty("leader").GetBoolean() && !MemberNamed(d2, GameCharacter).GetProperty("leader").GetBoolean() && leadPkt != null,
            $"make leader: the old leader becomes a member and is told{(leadPkt == null ? seenTypes : "")}");
        bot.Drain<S.GuildInfo>();
        var rm = await Post($"api/guilds/{gi}/members/{botMember}/remove", new { });
        var left = await bot.WaitAsync<S.GuildInfo>(g => g.Guild == null, TimeSpan.FromSeconds(5));
        Check(rm.Status == HttpStatusCode.OK && left != null && (await Guild(gi)).GetProperty("members").GetArrayLength() == 1, "remove a member: their guild window closes");
        var re = await Post($"api/guilds/{gi}/members", new { character = GameCharacter });
        Check(re.Status == HttpStatusCode.OK, "a removed member can be added again at once (no one-day wait for admin removals)");
        // P2-17 ⑥: a member added as forced (the fork's 强行邀请入会) cannot leave by themselves.
        int reMember = re.Body.GetProperty("index").GetInt32();
        await Post($"api/guilds/{gi}/members/{reMember}/remove", new { });
        var forcedAdd = await Post($"api/guilds/{gi}/members", new { character = GameCharacter, forced = true });
        bot.Drain<S.Chat>(); bot.Drain<S.GuildInfo>();
        bot.Send(new C.Chat { Text = "@LEAVEGUILD", LinkedItemIndexes = new List<int>() });
        S.Chat? refusedLeave = null;
        try { refusedLeave = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("不能自己退出"), TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
        var forcedDetail = await Guild(gi);
        Check(forcedAdd.Status == HttpStatusCode.OK && forcedAdd.Body.GetProperty("forced").GetBoolean() && refusedLeave != null
              && MemberNamed(forcedDetail, GameCharacter).GetProperty("forced").GetBoolean(),
              "P2-17 ⑥: a member added as forced is marked so, and @LEAVEGUILD is refused (an admin can still remove them)");
        bot.Drain<S.GuildInfo>();
        var dis = await Post($"api/guilds/{gi}/disband", new { });
        var gone = await bot.WaitAsync<S.GuildInfo>(g => g.Guild == null, TimeSpan.FromSeconds(5));
        Check(dis.Status == HttpStatusCode.OK && gone != null && (await Get(http, $"api/guilds/{gi}", token)).StatusCode == HttpStatusCode.NotFound
              && (await ReadJson(await Get(http, "api/guilds?q=WebGuild", token))).GetProperty("total").GetInt32() == 0, "disband: members leave and the guild is gone");
        var again = await Post("api/guilds", new { name = "WebGuild", leader = MateCharacter });
        Check(again.Status == HttpStatusCode.OK, "after disbanding, the name and the members are free again");
        int againIndex = again.Body.GetProperty("index").GetInt32();
        int lastMember = (await Guild(againIndex)).GetProperty("members")[0].GetProperty("index").GetInt32();
        var lastRm = await Post($"api/guilds/{againIndex}/members/{lastMember}/remove", new { });
        Check(lastRm.Status == HttpStatusCode.Conflict && lastRm.Body.GetProperty("error").GetString() == "last_member", "the last member cannot be removed (disband instead): no empty guilds");
        await Post($"api/guilds/{againIndex}/disband", new { });
        var starter = (await ReadJson(await Get(http, "api/guilds?pageSize=200", token))).GetProperty("items").EnumerateArray().FirstOrDefault(g => g.GetProperty("starter").GetBoolean());
        if (starter.ValueKind == JsonValueKind.Object)
            Check((await Post($"api/guilds/{starter.GetProperty("index").GetInt32()}/disband", new { })).Status == HttpStatusCode.Conflict, "the starter guild cannot be disbanded");
    }

    // P5-3 system mail: gold and items to a character, to everyone online, to every account.
    if (Part("D"))
    {
        var potion = (await ReadJson(await Get(http, "api/lookup/items?q=potion", token))).EnumerateArray().FirstOrDefault();
        string potionName = potion.ValueKind == JsonValueKind.Object ? potion.GetProperty("name").GetString()! : "Gold";
        bot.Drain<S.MailNew>();
        var m1 = await Post("api/mail", new { to = "characters", characters = new[] { GameCharacter }, sender = "GM", subject = "Welcome", message = "Gift", gold = 1000, items = new[] { new { item = potionName, count = 3 } } });
        var mailPkt = await bot.WaitAsync<S.MailNew>(m => m.Mail.Subject == "Welcome", TimeSpan.FromSeconds(5));
        Check(m1.Status == HttpStatusCode.OK && m1.Body.GetProperty("sent").GetInt32() == 1 && mailPkt.Mail.Sender == "GM" && mailPkt.Mail.HasItem
              && mailPkt.Mail.Items.Count >= 2 && mailPkt.Mail.Items.Any(i => i.Count == 1000),
            $"mail to a character with gold and {potionName}: the online player gets it at once ({mailPkt.Mail.Items.Count} attachments)");
        // P5-16 ④: any currency in a mail, carried by its drop item (the game adds it to the wallet when taken).
        var currencies = (await ReadJson(await Get(http, "api/lookup/currencies", token))).EnumerateArray().ToList();
        var carried = currencies.FirstOrDefault(c => c.GetProperty("type").GetString() != "Gold" && c.GetProperty("dropItem").ValueKind == JsonValueKind.String);
        var bare = currencies.FirstOrDefault(c => c.GetProperty("type").GetString() != "Gold" && c.GetProperty("dropItem").ValueKind != JsonValueKind.String);
        if (carried.ValueKind == JsonValueKind.Object)
        {
            string carrier = carried.GetProperty("dropItem").GetString()!;
            int carrierIdx = (await ReadJson(await Get(http, "api/lookup/items?q=" + Uri.EscapeDataString(carrier), token))).EnumerateArray().First(i => i.GetProperty("name").GetString() == carrier).GetProperty("index").GetInt32();
            var mc = await Post("api/mail", new { to = "characters", characters = new[] { GameCharacter }, subject = "Money", currencies = new[] { new { currency = carried.GetProperty("index").GetInt32().ToString(), amount = 321 }, new { currency = currencies.First(c => c.GetProperty("type").GetString() == "Gold").GetProperty("index").GetInt32().ToString(), amount = 50 } } });
            var moneyPkt = await bot.WaitAsync<S.MailNew>(m => m.Mail.Subject == "Money", TimeSpan.FromSeconds(5));
            Check(mc.Status == HttpStatusCode.OK && mc.Body.GetProperty("attachments").GetInt32() == 2 && moneyPkt.Mail.Items.Any(i => i.InfoIndex == carrierIdx && i.Count == 321) && moneyPkt.Mail.Items.Any(i => i.Count == 50),
                $"mail with 321 {carried.GetProperty("name").GetString()} (as {carrier}) and 50 gold: two attachments");
        }
        if (bare.ValueKind == JsonValueKind.Object)
            Check((await Post("api/mail", new { to = "characters", characters = new[] { GameCharacter }, subject = "x", currencies = new[] { new { currency = bare.GetProperty("index").GetInt32().ToString(), amount = 1 } } })).Body.GetProperty("error").GetString() == "no_drop_item",
                $"a currency with no item to carry it ({bare.GetProperty("name").GetString()}) cannot be mailed");
        Check(carried.ValueKind == JsonValueKind.Object || bare.ValueKind == JsonValueKind.Object, $"the data has currencies besides gold ({currencies.Count})");
        // Straight into wallets, for currencies a mail cannot carry (元宝): to everyone online, then by name.
        var gameGold = currencies.First(c => c.GetProperty("type").GetString() == "GameGold");
        string ggIdx = gameGold.GetProperty("index").GetInt32().ToString();
        long ggBefore = (await ReadJson(await Get(http, $"api/players/{idx}/state", token))).GetProperty("currencies").EnumerateArray().First(c => c.GetProperty("index").GetInt32().ToString() == ggIdx).GetProperty("amount").GetInt64();
        bot.Drain<S.CurrencyChanged>(); bot.Drain<S.Chat>();
        var bulk = await Post("api/currency/bulk", new { to = "online", currency = ggIdx, amount = 88, note = "维护补偿" });
        var ggPkt = await bot.WaitAsync<S.CurrencyChanged>(c => c.Amount == ggBefore + 88, TimeSpan.FromSeconds(5));
        var ggChat = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("88") && c.Text.Contains("维护补偿"), TimeSpan.FromSeconds(5));
        Check(bulk.Status == HttpStatusCode.OK && bulk.Body.GetProperty("accounts").GetInt32() >= 1 && bulk.Body.GetProperty("online").GetInt32() >= 1 && ggPkt != null && ggChat != null,
            $"88 game gold to everyone online, straight into the wallet; the bot sees it and the note ({ggChat?.Text})");
        var bulkNamed = await Post("api/currency/bulk", new { to = "characters", characters = new[] { GameCharacter, GameCharacter }, currency = ggIdx, amount = 2 });
        Check(bulkNamed.Status == HttpStatusCode.OK && bulkNamed.Body.GetProperty("accounts").GetInt32() == 1
              && (await Post("api/currency/bulk", new { to = "online", currency = ggIdx, amount = 0 })).Status == HttpStatusCode.BadRequest
              && (await Post("api/currency/bulk", new { to = "characters", characters = new[] { "nobody" }, currency = ggIdx, amount = 1 })).Status == HttpStatusCode.NotFound,
            "by name each account gets it once; 0 and unknown characters are refused");
        var m2 = await Post("api/mail", new { to = "online", subject = "Online", message = "" });
        Check(m2.Status == HttpStatusCode.OK && m2.Body.GetProperty("sent").GetInt32() >= 1 && (await bot.WaitAsync<S.MailNew>(m => m.Mail.Subject == "Online", TimeSpan.FromSeconds(5))) != null, "mail to everyone online");
        var m3 = await Post("api/mail", new { to = "all", subject = "Everyone", message = "hi" });
        Check(m3.Status == HttpStatusCode.OK && m3.Body.GetProperty("sent").GetInt32() >= 2, $"mail to every account ({m3.Body.GetProperty("sent").GetInt32()}), offline ones included");
        var tooMany = Enumerable.Range(0, 8).Select(_ => new { item = potionName, count = 1 }).ToArray();
        Check((await Post("api/mail", new { to = "characters", characters = new[] { GameCharacter }, subject = "x", items = tooMany })).Status == HttpStatusCode.BadRequest
              && (await Post("api/mail", new { to = "characters", characters = new[] { "nobody" }, subject = "x" })).Status == HttpStatusCode.NotFound
              && (await Post("api/mail", new { to = "characters", characters = new[] { GameCharacter }, subject = "" })).Status == HttpStatusCode.BadRequest
              && (await Post("api/mail", new { to = "someone", subject = "x" })).Status == HttpStatusCode.BadRequest
              && (await Post("api/mail", new { to = "characters", characters = new[] { GameCharacter }, subject = "x", items = new[] { new { item = "no such item", count = 1 } } })).Status == HttpStatusCode.NotFound,
            "mail refuses more than 7 attachments, unknown characters and items, an empty subject and unknown recipient groups");
        var listed = await ReadJson(await Get(http, "api/userdata/mail?q=Welcome", token));
        Check(listed.GetProperty("matched").GetInt32() == 1, "sent mail shows in the user data mail list");
    }

    // P5-4 market: the bot lists an item; the web lists it and takes it down (the item goes back by mail).
    if (Part("D"))
    {
        var sellable = (await ReadJson(await Get(http, "api/lookup/items?q=potion", token))).EnumerateArray().FirstOrDefault(i => !i.GetProperty("currency").GetBoolean());
        if (sellable.ValueKind != JsonValueKind.Object) Console.WriteLine("  skip market checks: no potion in this data");
        else
        {
            int sellIndex = sellable.GetProperty("index").GetInt32();
            int seller = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0].GetProperty("index").GetInt32();
            bot.Drain<S.ItemsGained>();
            var sellGive = await Post($"api/players/{seller}/give", new { item = sellable.GetProperty("name").GetString(), count = 2 });
            Check(sellGive.Status == HttpStatusCode.OK, $"give the bot 2 {sellable.GetProperty("name").GetString()} to sell ({sellGive.Status} {sellGive.Body})");
            await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == sellIndex), TimeSpan.FromSeconds(5));
            bot.Drain<S.ItemSort>();
            bot.Send(new C.ItemSort { Grid = GridType.Inventory });
            var bagItem = (await bot.WaitAsync<S.ItemSort>(null, TimeSpan.FromSeconds(5))).Items.First(i => i.InfoIndex == sellIndex);
            bot.Drain<S.MarketPlaceConsign>();
            bot.Send(new C.MarketPlaceConsign { Link = new CellLinkInfo { GridType = GridType.Inventory, Slot = bagItem.Slot, Count = bagItem.Count }, Price = 123, Message = "web test" });
            S.MarketPlaceConsign consigned = null;
            try { consigned = await bot.WaitAsync<S.MarketPlaceConsign>(null, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
            Check(consigned != null, "the bot puts an item on the market");
            var market = await ReadJson(await Get(http, "api/market?q=" + Uri.EscapeDataString(GameCharacter), token));
            var listing = market.GetProperty("items").EnumerateArray().FirstOrDefault(l => l.GetProperty("price").GetInt32() == 123);
            Check(listing.ValueKind == JsonValueKind.Object && listing.GetProperty("seller").GetProperty("name").GetString() == GameCharacter && listing.GetProperty("online").GetBoolean()
                  && listing.GetProperty("message").GetString() == "web test", "the market page lists it with seller, price and message");
            if (listing.ValueKind == JsonValueKind.Object)
            {
                int li = listing.GetProperty("index").GetInt32();
                bot.Drain<S.MailNew>(); bot.Drain<S.MarketPlaceConsignChanged>();
                var cancel = await Post($"api/market/{li}/cancel", new { reason = "test" });
                var back = await bot.WaitAsync<S.MailNew>(m => m.Mail.Subject == "Listing Cancelled", TimeSpan.FromSeconds(5));
                var changed = await bot.WaitAsync<S.MarketPlaceConsignChanged>(c => c.Index == li, TimeSpan.FromSeconds(5));
                Check(cancel.Status == HttpStatusCode.OK && back.Mail.Items.Any(i => i.InfoIndex == sellIndex && i.Count == bagItem.Count) && changed.Count == 0
                      && back.Mail.Message.Contains("test"), "take a listing down: the seller gets the item back by mail and the listing leaves their window");
                var after = await ReadJson(await Get(http, "api/market?q=" + Uri.EscapeDataString(GameCharacter), token));
                Check(!after.GetProperty("items").EnumerateArray().Any(l => l.GetProperty("index").GetInt32() == li)
                      && (await Post($"api/market/{li}/cancel", new { })).Status == HttpStatusCode.NotFound, "it is gone from the market; taking it down again is 404");
            }
        }
    }

    // P5-5 more player actions: currencies, PK points, buffs, revive / heal; rename an offline character.
    if (Part("D"))
    {
        int pi = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0].GetProperty("index").GetInt32();
        var st = await ReadJson(await Get(http, $"api/players/{pi}/state", token));
        var gold = st.GetProperty("currencies").EnumerateArray().First(c => c.GetProperty("index").GetInt32() == st.GetProperty("currencies")[0].GetProperty("index").GetInt32());
        string cur = gold.GetProperty("name").GetString()!;
        bot.Drain<S.CurrencyChanged>();
        var set = await Post($"api/players/{pi}/currency", new { currency = cur, set = 5000 });
        var curPkt = await bot.WaitAsync<S.CurrencyChanged>(c => c.Amount == 5000, TimeSpan.FromSeconds(5));
        var sub = await Post($"api/players/{pi}/currency", new { currency = cur, add = -1200 });
        Check(set.Status == HttpStatusCode.OK && curPkt != null && sub.Status == HttpStatusCode.OK && sub.Body.GetProperty("amount").GetInt64() == 3800,
            $"currency {cur}: set to 5000 (the client is told), then take 1200 away");
        Check((await Post($"api/players/{pi}/currency", new { currency = cur, add = -999999 })).Status == HttpStatusCode.BadRequest
              && (await Post($"api/players/{pi}/currency", new { currency = cur, add = 1, set = 2 })).Status == HttpStatusCode.BadRequest
              && (await Post($"api/players/{pi}/currency", new { currency = "no such money", add = 1 })).Status == HttpStatusCode.NotFound,
            "currency refuses going below 0, add+set together and unknown currencies");
        bot.Drain<S.Chat>();
        var cg = await Post($"api/characters/{pi}/currency", new { currency = cur, add = 77, note = "节日礼物" });
        var told = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("77") && c.Text.Contains("节日礼物"), TimeSpan.FromSeconds(5));
        Check(cg.Status == HttpStatusCode.OK && cg.Body.GetProperty("online").GetBoolean() && cg.Body.GetProperty("amount").GetInt64() == 3877 && told != null && told.Type == MessageType.System,
            $"currency from the character page while online: the amount changes at once and the player gets a system message ({told?.Text})");
        var pkSet = await Post($"api/players/{pi}/pk", new { points = 250 });
        Check(pkSet.Status == HttpStatusCode.OK && pkSet.Body.GetProperty("pk").GetInt32() == 250, "set PK points to 250 (turns the name red)");
        var pk0 = await Post($"api/players/{pi}/pk", new { points = 0 });
        Check(pk0.Status == HttpStatusCode.OK && pk0.Body.GetProperty("pk").GetInt32() == 0 && (await Post($"api/players/{pi}/pk", new { points = -1 })).Status == HttpStatusCode.BadRequest, "clear PK points; negative is refused");
        bot.Drain<S.BuffAdd>();
        var buff = await Post($"api/players/{pi}/buffs", new { type = "Defiance", minutes = 5, stats = new Dictionary<string, int> { ["MaxAC"] = 10 } });
        var buffPkt = await bot.WaitAsync<S.BuffAdd>(null, TimeSpan.FromSeconds(5));
        Check(buff.Status == HttpStatusCode.OK && buff.Body.GetProperty("buffs").EnumerateArray().Any(b => b.GetProperty("type").GetString() == "Defiance") && buffPkt != null,
            "add a 5-minute buff with +10 MaxAC: the client is told");
        var unbuff = await Post($"api/players/{pi}/buffs/remove", new { type = "Defiance" });
        Check(unbuff.Status == HttpStatusCode.OK && !unbuff.Body.GetProperty("buffs").EnumerateArray().Any(b => b.GetProperty("type").GetString() == "Defiance")
              && (await Post($"api/players/{pi}/buffs/remove", new { type = "Defiance" })).Status == HttpStatusCode.NotFound
              && (await Post($"api/players/{pi}/buffs", new { type = "ItemBuff", minutes = 5 })).Status == HttpStatusCode.BadRequest
              && (await Post($"api/players/{pi}/buffs", new { type = "Fame", minutes = 5 })).Status == HttpStatusCode.BadRequest
              && (await Post($"api/players/{pi}/buffs", new { type = "Server", minutes = 5 })).Status == HttpStatusCode.BadRequest
              && (await Post($"api/players/{pi}/buffs/remove", new { type = "Server" })).Status == HttpStatusCode.BadRequest
              && (await Post($"api/players/{pi}/buffs", new { type = "Nope", minutes = 5 })).Status == HttpStatusCode.BadRequest
              && (await Post($"api/players/{pi}/buffs", new { type = "Defiance", minutes = 5, stats = new Dictionary<string, int> { ["Nope"] = 1 } })).Status == HttpStatusCode.BadRequest,
            "remove the buff; removing again is 404; unknown buff types and stats, and buffs the game manages (item, fame), are refused");
        // P5-18 buffs on the character page: offline (saved; starts at login) and in the game (at once).
        {
            int mateIdx = (await ReadJson(await Get(http, "api/characters?q=" + MateCharacter, token))).GetProperty("items")[0].GetProperty("index").GetInt32();
            var offAdd = await Post($"api/characters/{mateIdx}/buffs", new { type = "Defiance", minutes = 30, stats = new Dictionary<string, int> { ["MaxDC"] = 4 } });
            var offBuff = offAdd.Status == HttpStatusCode.OK ? offAdd.Body.GetProperty("buffs").EnumerateArray().FirstOrDefault(b => b.GetProperty("type").GetString() == "Defiance") : default;
            Check(offBuff.ValueKind == JsonValueKind.Object && offBuff.GetProperty("stats").GetProperty("MaxDC").GetInt32() == 4 && offBuff.GetProperty("remaining").GetDouble() > 1700
                  && offBuff.GetProperty("removable").GetBoolean(), "a buff added to an offline character is saved with its stats and time");
            Check((await Post($"api/characters/{mateIdx}/buffs", new { type = "Server", minutes = 5 })).Status == HttpStatusCode.BadRequest
                  && (await Post($"api/characters/{mateIdx}/buffs", new { type = "Defiance", minutes = 0 })).Status == HttpStatusCode.BadRequest
                  && (await Post($"api/characters/{mateIdx}/buffs/999999/remove", new { })).Status == HttpStatusCode.NotFound,
                "buffs the game manages, a zero time and an unknown buff are refused");
            var offRemove = offBuff.ValueKind == JsonValueKind.Object ? await Post($"api/characters/{mateIdx}/buffs/{offBuff.GetProperty("index").GetInt32()}/remove", new { }) : default;
            Check(offRemove.Status == HttpStatusCode.OK && !offRemove.Body.GetProperty("buffs").EnumerateArray().Any(b => b.GetProperty("type").GetString() == "Defiance"),
                "the offline character's buff is removed");
            bot.Drain<S.BuffAdd>();
            var onAdd = await Post($"api/characters/{pi}/buffs", new { type = "Might", minutes = 5 });
            S.BuffAdd? might = null;
            try { might = await bot.WaitAsync<S.BuffAdd>(b => b.Buff.Type == BuffType.Might, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
            Check(onAdd.Status == HttpStatusCode.OK && might != null, "a buff added on the character page to a character in the game reaches it at once");
            var onBuff = onAdd.Status == HttpStatusCode.OK ? onAdd.Body.GetProperty("buffs").EnumerateArray().FirstOrDefault(b => b.GetProperty("type").GetString() == "Might") : default;
            bot.Drain<S.BuffRemove>();
            var onDel = onBuff.ValueKind == JsonValueKind.Object ? await Post($"api/characters/{pi}/buffs/{onBuff.GetProperty("index").GetInt32()}/remove", new { }) : default;
            S.BuffRemove? buffGone = null;
            try { buffGone = await bot.WaitAsync<S.BuffRemove>(null, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
            Check(onDel.Status == HttpStatusCode.OK && buffGone != null, "and removing it there takes it off in the game");
        }
        // P5-20: the player's own settings: belt, auto-potions (out of the game only), companion and pickup filters (live), store favourites.
        {
            int mateIdx = (await ReadJson(await Get(http, "api/characters?q=" + MateCharacter, token))).GetProperty("items")[0].GetProperty("index").GetInt32();
            var potions = await ReadJson(await Get(http, "api/lookup/items?q=Potion&type=Consumable", token));
            var autoPots = await ReadJson(await Get(http, "api/lookup/items?q=Potion&autopot=true", token));
            int potion = autoPots.EnumerateArray().First().GetProperty("index").GetInt32();
            Check(autoPots.GetArrayLength() > 0 && (await Get(http, "api/lookup/items?q=Potion", token)).StatusCode == HttpStatusCode.OK,
                "the item lookup can list only auto-potion items, and still works without the filters");
            var anyItems = await ReadJson(await Get(http, "api/lookup/items?q=Sword", token));
            int notPotion = anyItems.EnumerateArray().First(i => i.GetProperty("type").GetString() != "Consumable").GetProperty("index").GetInt32();
            Check(potions.EnumerateArray().All(i => i.GetProperty("type").GetString() == "Consumable"), "the item lookup can be narrowed to one item type (potions)");
            bot.Send(new C.BeltLinkChanged { Slot = 0, LinkIndex = potion });
            bot.Send(new C.AutoPotionLinkChanged { Slot = 0, LinkIndex = potion, Health = 120, Mana = 0, Enabled = true });
            await Task.Delay(500);
            var mine = await ReadJson(await Get(http, $"api/characters/{pi}/settings", token));
            Check(mine.GetProperty("online").GetBoolean() && mine.GetProperty("belt").EnumerateArray().Any(b => b.GetProperty("slot").GetInt32() == 0 && b.GetProperty("item").GetProperty("index").GetInt32() == potion)
                  && mine.GetProperty("autoPotions").EnumerateArray().Any(a => a.GetProperty("slot").GetInt32() == 0 && a.GetProperty("health").GetInt32() == 120 && a.GetProperty("enabled").GetBoolean()),
                "the settings show the belt slot and auto-potion the player set in the game");
            Check((await Post($"api/characters/{pi}/belt/0/clear", new { })).Status == HttpStatusCode.Conflict
                  && (await Put($"api/characters/{pi}/auto-potions/0", new { item = potion, health = 50, mana = 0, enabled = false })).Status == HttpStatusCode.Conflict,
                "while the character is in the game its belt and auto-potions are refused (the client keeps them)");
            var offAuto = await Put($"api/characters/{mateIdx}/auto-potions/2", new { item = potion, health = 300, mana = 40, enabled = true });
            Check(offAuto.Status == HttpStatusCode.OK && offAuto.Body.GetProperty("autoPotions").EnumerateArray().Any(a => a.GetProperty("slot").GetInt32() == 2 && a.GetProperty("health").GetInt32() == 300 && a.GetProperty("mana").GetInt32() == 40),
                "an offline character's auto-potion slot is set");
            Check((await Put($"api/characters/{mateIdx}/auto-potions/2", new { item = notPotion, health = 1, mana = 1, enabled = true })).Status == HttpStatusCode.BadRequest
                  && (await Put($"api/characters/{mateIdx}/auto-potions/99", new { item = potion, health = 1, mana = 1, enabled = true })).Status == HttpStatusCode.BadRequest
                  && (await Put($"api/characters/{mateIdx}/auto-potions/1", new { item = potion, health = -1, mana = 0, enabled = true })).Status == HttpStatusCode.BadRequest
                  && (await Put($"api/characters/{mateIdx}/auto-potions/1", new { item = potion, health = 60000, mana = 0, enabled = true })).Status == HttpStatusCode.BadRequest
                  && (await Post($"api/characters/{mateIdx}/belt/5/clear", new { })).Status == HttpStatusCode.NotFound,
                "auto-potions refuse what is not an auto-potion item, a slot out of range, a negative HP and one above 50000 (the client's limit); clearing an empty belt slot is 404");
            var offClear = await Put($"api/characters/{mateIdx}/auto-potions/2", new { item = 0, health = 0, mana = 0, enabled = false });
            Check(offClear.Status == HttpStatusCode.OK && !offClear.Body.GetProperty("autoPotions").EnumerateArray().Any(a => a.GetProperty("slot").GetInt32() == 2 && a.GetProperty("item").ValueKind != JsonValueKind.Null),
                "and the slot is emptied again");

            bot.Drain<S.SendCompanionFilters>();
            var cf = await Put($"api/characters/{pi}/companion-filter", new { classes = new[] { "Warrior" }, rarities = new[] { "Common", "Superior" }, itemTypes = new[] { "Weapon" } });
            S.SendCompanionFilters? cfPkt = null;
            try { cfPkt = await bot.WaitAsync<S.SendCompanionFilters>(null, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
            Check(cf.Status == HttpStatusCode.OK && cf.Body.GetProperty("companionFilter").GetProperty("rarities").GetArrayLength() == 2
                  && cfPkt != null && cfPkt.FilterClass.SequenceEqual(new[] { MirClass.Warrior }) && cfPkt.FilterItemType.SequenceEqual(new[] { ItemType.Weapon }),
                "the companion filter changes while online and the client is told");
            Check((await Put($"api/characters/{pi}/companion-filter", new { classes = new[] { "Nope" }, rarities = new string[0], itemTypes = new string[0] })).Status == HttpStatusCode.BadRequest
                  && (await Put($"api/characters/{pi}/companion-filter", new { classes = new string[0], rarities = new string[0], itemTypes = new[] { "Consumable" } })).Status == HttpStatusCode.BadRequest
                  && !cf.Body.GetProperty("choices").GetProperty("companionTypes").EnumerateArray().Any(x => x.GetString() == "Consumable"),
                "the companion filter refuses an unknown class and a type the player's window does not show (consumables)");
            await Put($"api/characters/{pi}/companion-filter", new { classes = new string[0], rarities = new string[0], itemTypes = new string[0] });

            bot.Drain<S.ZPickupFilter>();
            var pf = await Put($"api/characters/{pi}/pickup-filter", new { autoPickup = false, types = new[] { "Consumable" }, rarities = new string[0], items = new[] { notPotion } });
            S.ZPickupFilter? pfPkt = null;
            try { pfPkt = await bot.WaitAsync<S.ZPickupFilter>(null, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
            Check(pf.Status == HttpStatusCode.OK && pfPkt != null && pfPkt.SkipTypes.SequenceEqual(new[] { ItemType.Consumable }) && pfPkt.SkipItems.SequenceEqual(new[] { notPotion })
                  && pf.Body.GetProperty("pickupFilter").GetProperty("items")[0].GetProperty("name").GetString() != null,
                "the pickup filter changes while online and the client is told");
            Check((await Put($"api/characters/{pi}/pickup-filter", new { autoPickup = false, types = new string[0], rarities = new string[0], items = new[] { 99999999 } })).Status == HttpStatusCode.BadRequest,
                "an unknown item in the pickup filter is refused");
            await Put($"api/characters/{pi}/pickup-filter", new { autoPickup = false, types = new string[0], rarities = new string[0], items = new int[0] });

            int account = (await ReadJson(await Get(http, "api/players", token))).GetProperty("items").EnumerateArray().First(p => p.GetProperty("index").GetInt32() == pi).GetProperty("accountIndex").GetInt32();
            int store = (await ReadJson(await Get(http, "api/db/StoreInfo?pageSize=50", token))).GetProperty("items").EnumerateArray()
                .First(r => r.GetProperty("Item").ValueKind == JsonValueKind.Object).GetProperty("index").GetInt32();
            int favsBefore = (await ReadJson(await Get(http, $"api/accounts/{account}/favourites", token))).GetProperty("favourites").GetArrayLength();
            bot.Send(new C.GameStoreFavouriteToggle { Index = store });
            await Task.Delay(500);
            var favs = await ReadJson(await Get(http, $"api/accounts/{account}/favourites", token));
            Check(favs.GetProperty("favourites").EnumerateArray().Any(f => f.GetProperty("store").GetInt32() == store), "the store favourite the player ticked is listed on the account");
            bot.Drain<S.GameStoreFavouriteChanged>();
            var unfav = await Post($"api/accounts/{account}/favourites/{store}/remove", new { });
            S.GameStoreFavouriteChanged? favPkt = null;
            try { favPkt = await bot.WaitAsync<S.GameStoreFavouriteChanged>(f => f.Index == store, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
            Check(unfav.Status == HttpStatusCode.OK && unfav.Body.GetProperty("favourites").GetArrayLength() == favsBefore && favPkt != null && !favPkt.Favourited
                  && (await Post($"api/accounts/{account}/favourites/{store}/remove", new { })).Status == HttpStatusCode.NotFound,
                "removing it tells the client; removing again is 404");
        }
        var heal = await Post($"api/players/{pi}/revive", new { });
        Check(heal.Status == HttpStatusCode.OK && heal.Body.GetProperty("state").GetProperty("hp").GetInt32() == heal.Body.GetProperty("state").GetProperty("maxHp").GetInt32(), "revive / heal: HP is full");
        var mate = (await ReadJson(await Get(http, "api/characters?q=" + MateCharacter, token))).GetProperty("items")[0].GetProperty("index").GetInt32();
        var ren = await Post($"api/characters/{mate}/rename", new { name = "WebMate2" });
        Check(ren.Status == HttpStatusCode.OK && (await ReadJson(await Get(http, "api/characters?q=WebMate2", token))).GetProperty("items").GetArrayLength() == 1, "rename an offline character");
        Check((await Post($"api/characters/{mate}/rename", new { name = GameCharacter })).Status == HttpStatusCode.Conflict
              && (await Post($"api/characters/{mate}/rename", new { name = "a b!" })).Status == HttpStatusCode.BadRequest
              && (await Post($"api/characters/{pi}/rename", new { name = "Another1" })).Status == HttpStatusCode.Conflict,
            "rename refuses a taken name, an invalid name and an online character");
        await Post($"api/characters/{mate}/rename", new { name = MateCharacter });
    }

    // P5-9 scheduled announcements: a daily time of "now" is sent within seconds, kept in Announcements.json.
    if (Part("D"))
    {
        string nowHm = DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        if (DateTime.Now.Second > 50) { await Task.Delay(TimeSpan.FromSeconds(11)); nowHm = DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture); }
        bot.Drain<S.Chat>();
        var sa = await ItemCall(HttpMethod.Post, "api/announcements", new { text = "scheduled hello", times = new[] { nowHm } });
        S.Chat? said = null;
        try { said = await bot.WaitAsync<S.Chat>(c => c.Text == "scheduled hello", TimeSpan.FromSeconds(15)); } catch (TimeoutException) { }
        int saId = sa.Status == HttpStatusCode.OK ? sa.Body.GetProperty("id").GetInt32() : -1;
        Check(sa.Status == HttpStatusCode.OK && said != null && said.Type == MessageType.Announcement, $"scheduled announcement at {nowHm} reaches the player");
        string saFile = Path.Combine(server.Folder, "Announcements.json");
        Check(File.Exists(saFile) && File.ReadAllText(saFile).Contains("scheduled hello"), "scheduled announcements are saved in Announcements.json");
        var listed = (await ItemCall(HttpMethod.Get, "api/announcements")).Body.GetProperty("items").EnumerateArray().First(i => i.GetProperty("id").GetInt32() == saId);
        Check(listed.GetProperty("sentCount").GetInt32() == 1 && listed.GetProperty("next").ValueKind == JsonValueKind.String, "the list shows it was sent once and when it is next due (tomorrow)");
        var off = await ItemCall(HttpMethod.Put, $"api/announcements/{saId}", new { enabled = false, intervalMinutes = 30 });
        Check(off.Status == HttpStatusCode.OK && !off.Body.GetProperty("enabled").GetBoolean() && off.Body.GetProperty("next").ValueKind == JsonValueKind.Null, "turned off: no next time");
        bot.Drain<S.Chat>();
        var now = await ItemCall(HttpMethod.Post, $"api/announcements/{saId}/send");
        Check(now.Status == HttpStatusCode.OK && (await bot.WaitAsync<S.Chat>(c => c.Text == "scheduled hello", TimeSpan.FromSeconds(5))) != null, "send now works even while it is off");
        Check((await ItemCall(HttpMethod.Post, "api/announcements", new { text = "x" })).Status == HttpStatusCode.BadRequest
              && (await ItemCall(HttpMethod.Post, "api/announcements", new { text = "x", times = new[] { "25:00" } })).Status == HttpStatusCode.BadRequest
              && (await ItemCall(HttpMethod.Post, "api/announcements", new { text = "", intervalMinutes = 5 })).Status == HttpStatusCode.BadRequest,
            "an announcement needs an interval or a valid daily time, and text");
        Check((await ItemCall(HttpMethod.Delete, $"api/announcements/{saId}")).Status == HttpStatusCode.NoContent
              && (await ItemCall(HttpMethod.Delete, $"api/announcements/{saId}")).Status == HttpStatusCode.NotFound, "delete it; again is 404");
    }

    // P5-17 ① activities: any mix of contents on a schedule; the bot sees the start, the bonus, the reward, the reminder,
    // the monsters, an extra drop when it kills one, and the end.
    if (Part("D"))
    {
        var actMobs = (await ReadJson(await Get(http, "api/lookup/monsters?q=a", token))).EnumerateArray()
            .Where(m => !m.GetProperty("boss").GetBoolean()).OrderBy(m => m.GetProperty("level").GetInt32()).ToList();
        var actItem = (await ReadJson(await Get(http, "api/lookup/items?q=potion", token))).EnumerateArray().FirstOrDefault();
        var gameGoldIdx = (await ItemCall(HttpMethod.Get, "api/lookup/currencies")).Body.EnumerateArray().First(c => c.GetProperty("type").GetString() == "GameGold").GetProperty("index").GetInt32();
        var meNow = await Me();
        string actMap = meNow.GetProperty("mapFile").ValueKind == JsonValueKind.String ? meNow.GetProperty("mapFile").GetString()! : "#" + meNow.GetProperty("mapIndex").GetInt32();
        if (actMobs.Count == 0 || actItem.ValueKind != JsonValueKind.Object) Console.WriteLine("  skip activity checks: no monsters or potions in this data");
        else
        {
            string mobName = actMobs[0].GetProperty("name").GetString()!;
            int mobIndex = actMobs[0].GetProperty("index").GetInt32();
            string itemName = actItem.GetProperty("name").GetString()!;
            int itemIndex = actItem.GetProperty("index").GetInt32();
            Check((await ItemCall(HttpMethod.Post, "api/activities", new { name = "空", enabled = true, schedule = "always" })).Status == HttpStatusCode.BadRequest
                  && (await ItemCall(HttpMethod.Post, "api/activities", new { name = "x", schedule = "window", from = "2026-01-02T00:00", to = "2026-01-01T00:00", rates = new { experience = 100 } })).Status == HttpStatusCode.BadRequest
                  && (await ItemCall(HttpMethod.Post, "api/activities", new { name = "x", schedule = "weekly", start = "20:00", end = "22:00", rates = new { experience = 100 } })).Status == HttpStatusCode.BadRequest
                  && (await ItemCall(HttpMethod.Post, "api/activities", new { name = "x", schedule = "always", rates = new { experience = 2000 } })).Status == HttpStatusCode.BadRequest
                  && (await ItemCall(HttpMethod.Post, "api/activities", new { name = "x", schedule = "always", drops = new[] { new { item = "no such item", chance = 1, amount = 1 } } })).Status == HttpStatusCode.NotFound,
                "an activity needs a content, a valid time (end after start, a weekday) and known items; bonuses are at most 1000%");

            bot.Drain<S.Chat>(); bot.Drain<S.BuffAdd>(); bot.Drain<S.MailNew>(); bot.Drain<S.CurrencyChanged>(); bot.Drain<S.ObjectMonster>();
            var act = await ItemCall(HttpMethod.Post, "api/activities", new
            {
                name = "周末狂欢", enabled = true, schedule = "always", startMessage = "周末狂欢开始啦",
                rates = new { experience = 100, drop = 50 },
                drops = new[] { new { item = itemName, chance = 1, amount = 2, monster = mobName } },
                reward = new { intervalMinutes = 60, atStart = true, items = new[] { new { item = itemName, count = 3 } }, currencies = new[] { new { currency = gameGoldIdx.ToString(), amount = 5L } } },
                spawns = new[] { new { monster = mobName, map = actMap, count = 2, removeAtEnd = true } },
                reminder = new { intervalMinutes = 60, text = "狂欢进行中" },
            });
            int actId = act.Status == HttpStatusCode.OK ? act.Body.GetProperty("id").GetInt32() : -1;
            var started = await bot.WaitAsync<S.Chat>(c => c.Text == "周末狂欢开始啦", TimeSpan.FromSeconds(10));
            var serverBuff = await bot.WaitAsync<S.BuffAdd>(b => b.Buff.Type == BuffType.Server && b.Buff.Stats[Stat.BaseExperienceRate] >= 100, TimeSpan.FromSeconds(10));
            var mailed = await bot.WaitAsync<S.MailNew>(m => m.Mail.Sender == "周末狂欢", TimeSpan.FromSeconds(10));
            var gg = await bot.WaitAsync<S.CurrencyChanged>(null, TimeSpan.FromSeconds(10));
            var rewardSaid = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("周末狂欢") && c.Text.Contains("5"), TimeSpan.FromSeconds(10));
            Check(act.Status == HttpStatusCode.OK && started.Type == MessageType.Announcement && serverBuff.Buff.Stats[Stat.BaseDropRate] >= 50
                  && mailed.Mail.Items.Sum(i => i.Count) == 3 && gg != null && rewardSaid.Type == MessageType.System,
                $"an activity turned on starts at once: start announcement, +100% experience and +50% drop in the server buff, the start reward (3 x {itemName} by mail, 5 game gold, a system message: {rewardSaid.Text})");
            var actList = (await ItemCall(HttpMethod.Get, "api/activities")).Body;
            var actRow = actList.GetProperty("items").EnumerateArray().First(a => a.GetProperty("id").GetInt32() == actId);
            Check(actRow.GetProperty("running").GetBoolean() && actRow.GetProperty("spawned").GetInt32() == 2 && actRow.GetProperty("alive").GetInt32() == 2
                  && actList.GetProperty("bonus").GetProperty("experience").GetInt32() == 100 && File.ReadAllText(Path.Combine(server.Folder, "Activities.json")).Contains("周末狂欢"),
                "the list shows it running with its 2 monsters alive and the bonus now; it is kept in Activities.json");

            // The extra drop: a sturdy bot kills one of the monsters next to it; the activity's item drops (chance 1 in 1).
            await Post($"api/players/{idx}/buffs", new { type = "Resilience", minutes = 5, stats = new Dictionary<string, int> { ["Health"] = 5000, ["MinAC"] = 200, ["MaxAC"] = 200, ["MinDC"] = 5000, ["MaxDC"] = 5000 } });
            bot.Drain<S.ObjectMonster>(); bot.Drain<S.ObjectItem>();
            await Post($"api/players/{idx}/spawn", new { monster = mobIndex.ToString(), count = 1, range = 1 });
            S.ObjectItem? dropped = null;
            try
            {
                var target = await bot.WaitAsync<S.ObjectMonster>(m => m.MonsterIndex == mobIndex, TimeSpan.FromSeconds(5));
                System.Drawing.Point at = target.Location;
                for (int swing = 0; swing < 12 && dropped == null; swing++)
                {
                    foreach (var mv in bot.Drain<S.ObjectMove>()) if (mv.ObjectID == target.ObjectID) at = mv.Location;
                    var me2 = await Me();
                    var mine = new System.Drawing.Point(me2.GetProperty("x").GetInt32(), me2.GetProperty("y").GetInt32());
                    bot.Send(new C.Attack { Direction = Functions.DirectionFromPoint(mine, at), Action = MirAction.Attack, AttackMagic = MagicType.None });
                    try { dropped = await bot.WaitAsync<S.ObjectItem>(o => o.Item.InfoIndex == itemIndex, TimeSpan.FromSeconds(1.5)); } catch (TimeoutException) { }
                }
            }
            catch (TimeoutException) { }
            Check(dropped != null && dropped.Item.Count == 2, $"killing {mobName} drops the activity's extra item ({itemName} x2)");
            await Post($"api/players/{idx}/buffs/remove", new { type = "Resilience" });

            bot.Drain<S.Chat>(); bot.Drain<S.BuffAdd>();
            var offAct = await ItemCall(HttpMethod.Post, $"api/activities/{actId}/enabled", new { enabled = false });
            var ended = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("周末狂欢") && c.Type == MessageType.Announcement, TimeSpan.FromSeconds(10));
            var plainBuff = await bot.WaitAsync<S.BuffAdd>(b => b.Buff.Type == BuffType.Server, TimeSpan.FromSeconds(10)).ContinueWith(x => x.IsCompletedSuccessfully ? x.Result : null);
            var offRow = (await ItemCall(HttpMethod.Get, "api/activities")).Body.GetProperty("items").EnumerateArray().First(a => a.GetProperty("id").GetInt32() == actId);
            Check(offAct.Status == HttpStatusCode.OK && !offRow.GetProperty("running").GetBoolean() && offRow.GetProperty("alive").GetInt32() == 0
                  && (plainBuff == null || plainBuff.Buff.Stats[Stat.BaseExperienceRate] < 100),
                $"turned off it ends at once: end announcement ({ended.Text}), the bonus goes, its monsters are taken back");

            // Times: on now (daily, around now) and off now (weekly, not today); the next start is shown.
            DateTime nowT = DateTime.Now;
            string hm(DateTime d) => d.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            var daily = await ItemCall(HttpMethod.Post, "api/activities", new { name = "每日", enabled = true, schedule = "daily", start = hm(nowT.AddMinutes(-5)), end = hm(nowT.AddMinutes(10)), rates = new { gold = 20 } });
            int notToday = ((int)nowT.DayOfWeek + 3) % 7;
            var weekly = await ItemCall(HttpMethod.Post, "api/activities", new { name = "每周", enabled = true, schedule = "weekly", days = new[] { notToday }, start = "20:00", end = "22:00", rates = new { gold = 20 } });
            Check(daily.Status == HttpStatusCode.OK && daily.Body.GetProperty("running").GetBoolean() && daily.Body.GetProperty("next").ValueKind == JsonValueKind.String
                  && weekly.Status == HttpStatusCode.OK && !weekly.Body.GetProperty("running").GetBoolean()
                  && weekly.Body.GetProperty("next").GetString()!.EndsWith("T20:00") && (int)DateTime.Parse(weekly.Body.GetProperty("next").GetString()!).DayOfWeek == notToday,
                $"a daily activity around now runs (ends {daily.Body.GetProperty("next")}); a weekly one on another day waits for that day at 20:00 ({weekly.Body.GetProperty("next")})");
            foreach (int id in new[] { actId, daily.Body.GetProperty("id").GetInt32(), weekly.Body.GetProperty("id").GetInt32() })
                await ItemCall(HttpMethod.Delete, $"api/activities/{id}");
            Check((await ItemCall(HttpMethod.Get, "api/activities")).Body.GetProperty("items").GetArrayLength() == 0
                  && (await ItemCall(HttpMethod.Delete, $"api/activities/{actId}")).Status == HttpStatusCode.NotFound, "delete them; again is 404");
        }
    }

    // P5-7 companions: give one to the bot's account (the client is told), edit it.
    if (Part("D"))
    {
        var types = (await ItemCall(HttpMethod.Get, "api/lookup/companions")).Body.EnumerateArray().ToList();
        if (types.Count == 0) Console.WriteLine("  skip companion checks: no companion types in this data");
        else
        {
            int botAccount = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0].GetProperty("accountIndex").GetInt32();
            bot.Drain<S.CompanionAdopt>();
            var giveC = await ItemCall(HttpMethod.Post, $"api/accounts/{botAccount}/companions", new { type = types[0].GetProperty("index").GetInt32().ToString(), name = "WebPet" });
            var adopt = await bot.WaitAsync<S.CompanionAdopt>(p => p.UserCompanion != null, TimeSpan.FromSeconds(5));
            Check(giveC.Status == HttpStatusCode.OK && adopt.UserCompanion.Name == "WebPet" && giveC.Body.GetProperty("level").GetInt32() == 1, "give a companion: the online player's client gets it");
            int cmpIdx = giveC.Body.GetProperty("index").GetInt32();
            var cmpList = (await ItemCall(HttpMethod.Get, $"api/accounts/{botAccount}/companions")).Body.EnumerateArray().ToList();
            Check(cmpList.Any(c => c.GetProperty("index").GetInt32() == cmpIdx && c.GetProperty("name").GetString() == "WebPet"), "the account's companions list it");
            int maxLv = cmpList.First(c => c.GetProperty("index").GetInt32() == cmpIdx).GetProperty("maxLevel").GetInt32();
            Check((await ItemCall(HttpMethod.Put, $"api/companions/{cmpIdx}", new { hunger = 5 })).Status == HttpStatusCode.Conflict,
                "a stored companion of a logged-in account is not changed (its client's list would go stale)");
            // An offline account's companion can be changed freely.
            int mateAccC = (await ItemCall(HttpMethod.Get, "api/accounts?q=" + MateEmail)).Body.GetProperty("items")[0].GetProperty("index").GetInt32();
            var mateC = await ItemCall(HttpMethod.Post, $"api/accounts/{mateAccC}/companions", new { type = types[0].GetProperty("index").GetInt32().ToString(), name = "MatePet" });
            var cEdit = await ItemCall(HttpMethod.Put, $"api/companions/{mateC.Body.GetProperty("index").GetInt32()}", new { level = Math.Min(3, maxLv), hunger = 5, name = "WebPet2" });
            Check(mateC.Status == HttpStatusCode.OK && cEdit.Status == HttpStatusCode.OK && cEdit.Body.GetProperty("level").GetInt32() == Math.Min(3, maxLv) && cEdit.Body.GetProperty("hunger").GetInt32() == 5 && cEdit.Body.GetProperty("name").GetString() == "WebPet2",
                "edit a stored companion: level, hunger and name");
            Check((await ItemCall(HttpMethod.Put, $"api/companions/{cmpIdx}", new { level = 999 })).Status == HttpStatusCode.BadRequest
                  && (await ItemCall(HttpMethod.Put, $"api/companions/{cmpIdx}", new { hunger = -1 })).Status == HttpStatusCode.BadRequest
                  && (await ItemCall(HttpMethod.Put, $"api/companions/{cmpIdx}", new { name = "bad name!" })).Status == HttpStatusCode.BadRequest
                  && (await ItemCall(HttpMethod.Put, "api/companions/99999999", new { level = 1 })).Status == HttpStatusCode.NotFound
                  && (await ItemCall(HttpMethod.Post, $"api/accounts/{botAccount}/companions", new { type = "no such pet", name = "X1" })).Status == HttpStatusCode.NotFound,
                "companion edits refuse unknown levels, bad hunger and names; unknown companions and types are 404");
        }
    }

    // GM commands from the web (P5-13 item 7): run as an online character, replies come back, not to the chat.
    if (Part("D"))
    {
        int meIdx = (await Me()).GetProperty("index").GetInt32();
        var gl = await ItemCall(HttpMethod.Get, "api/gm/commands");
        var gcmds = gl.Body.GetProperty("commands").EnumerateArray().ToList();
        var makeCmd = gcmds.FirstOrDefault(c => c.GetProperty("name").GetString() == "MAKE");
        Check(gl.Status == HttpStatusCode.OK && gl.Body.GetProperty("level").GetString() == "SuperAdmin" && gcmds.Count > 20
              && makeCmd.ValueKind == JsonValueKind.Object && makeCmd.GetProperty("aliases").EnumerateArray().Any(a => a.GetString() == "制造") && makeCmd.GetProperty("allowed").GetBoolean()
              && gcmds.Any(c => c.GetProperty("kind").GetString() == "player")
              && gl.Body.GetProperty("online").EnumerateArray().Any(o => o.GetProperty("index").GetInt32() == meIdx),
            $"GM command list: {gcmds.Count} commands with levels and other names, the master is 超级管理员, online characters listed");

        // An item to make: one that stacks and is no currency, by its name without spaces (as the command takes it).
        var gmItem = (await ItemCall(HttpMethod.Get, "api/db/ItemInfo?pageSize=500")).Body.GetProperty("items").EnumerateArray()
            .First(i => i.GetProperty("StackSize").GetInt32() > 1 && i.GetProperty("ItemType").GetString() == "Consumable" && !string.IsNullOrEmpty(i.GetProperty("ItemName").GetString()));
        int gmItemIdx = gmItem.GetProperty("index").GetInt32();
        string gmItemName = gmItem.GetProperty("ItemName").GetString()!.Replace(" ", "");
        bot.Drain<S.ItemsGained>();
        var made = await ItemCall(HttpMethod.Post, "api/gm/run", new { character = meIdx.ToString(), command = $"@make {gmItemName} 2" });
        var gainedGm = await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == gmItemIdx), TimeSpan.FromSeconds(5));
        Check(made.Status == HttpStatusCode.OK && made.Body.GetProperty("character").GetString() == GameCharacter && gainedGm.Items.Any(i => i.InfoIndex == gmItemIdx && i.Count == 2),
            $"@make run from the web puts the item in the character's bag ({gmItemName} x2, the client is told)");
        bot.Drain<S.ItemsGained>();
        var madeZh = await ItemCall(HttpMethod.Post, "api/gm/run", new { character = GameCharacter, command = $"制造 {gmItemName}" });
        Check(madeZh.Status == HttpStatusCode.OK && (await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == gmItemIdx), TimeSpan.FromSeconds(5))) != null,
            "a Chinese command name works too, without the @, by character name");

        bot.Drain<S.Chat>();
        var unknownCmd = await ItemCall(HttpMethod.Post, "api/gm/run", new { character = meIdx.ToString(), command = "@nosuchcommand" });
        var badItem = await ItemCall(HttpMethod.Post, "api/gm/run", new { character = meIdx.ToString(), command = "@make NoSuchItemAtAll" });
        bool chatLeaked = false;
        try { await bot.WaitAsync<S.Chat>(c => c.Text.Contains("NOSUCHCOMMAND") || c.Text.Contains("NoSuchItemAtAll"), TimeSpan.FromSeconds(1)); chatLeaked = true; } catch (TimeoutException) { }
        Check(unknownCmd.Status == HttpStatusCode.OK && unknownCmd.Body.GetProperty("messages").EnumerateArray().Any(m => m.GetString()!.Contains("does not exist"))
              && badItem.Body.GetProperty("messages").EnumerateArray().Any(m => m.GetString()!.Contains("NoSuchItemAtAll")) && !chatLeaked,
            "replies (unknown command, unknown item) come back to the page and are not sent to the character's chat");
        Check((await ItemCall(HttpMethod.Post, "api/gm/run", new { character = "NoSuchCharacterX", command = "@make x" })).Status == HttpStatusCode.NotFound
              && (await ItemCall(HttpMethod.Post, "api/gm/run", new { character = meIdx.ToString(), command = " @ " })).Status == HttpStatusCode.BadRequest
              && (await ItemCall(HttpMethod.Post, "api/gm/run", new { character = "", command = "@make x" })).Status == HttpStatusCode.BadRequest,
            "a command needs an online character and a command (404 / 400)");
        // The character keeps their own level afterwards (the bot is no GM): a command typed in the game is refused.
        bot.Drain<S.Chat>();
        bot.Send(new C.Chat { Text = $"@make {gmItemName}" });
        var own = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("does not exist") || c.Text.Contains("MAKE"), TimeSpan.FromSeconds(5));
        Check(own != null, $"after a web command the character has their own level again (typed @make: \"{own?.Text}\")");
        var logsGm = await ReadJson(await Get(http, "api/logs/system?limit=1000", token));
        Check(logsGm.ToString().Contains("[Web Admin] Command @make"), "web commands are written to the server log");
        Check((await http.GetStringAsync("app.html")).Contains("js/pages/gm.js") && (await http.GetStringAsync("js/pages/gm.js")).Contains("api/gm/run"), "the GM command page is loaded by app.html");

        // Operation log (P5-13 item 8): the commands above are recorded with who, result and what they wrote.
        string secretTry = "Wrong-" + Guid.NewGuid().ToString("N");
        var failedLogin = await http.PostAsJsonAsync("api/auth/login", new { email = "nobody-audit@example.test", password = secretTry });
        var au = await ItemCall(HttpMethod.Get, "api/audit?q=api/gm/run&limit=50");
        var auItems = au.Body.GetProperty("items").EnumerateArray().ToList();
        var makeEntry = auItems.FirstOrDefault(e => e.GetProperty("details").EnumerateArray().Any(d => d.GetString()!.Contains("Command @make")));
        Check(au.Status == HttpStatusCode.OK && makeEntry.ValueKind == JsonValueKind.Object && makeEntry.GetProperty("method").GetString() == "POST"
              && makeEntry.GetProperty("status").GetInt32() == 200 && makeEntry.GetProperty("role").GetString() == "Master" && makeEntry.GetProperty("ip").GetString()!.Length > 0,
            $"operation log: the web GM commands are recorded with who, IP, result and what they did ({auItems.Count} entries for api/gm/run)");
        Check(auItems.Any(e => e.GetProperty("status").GetInt32() == 404) && auItems.Any(e => e.GetProperty("status").GetInt32() == 400), "operation log keeps refused requests too (404 / 400)");
        var auFailed = (await ItemCall(HttpMethod.Get, "api/audit?failed=true&q=api/auth/login")).Body.GetProperty("items").EnumerateArray().ToList();
        Check(failedLogin.StatusCode == HttpStatusCode.Unauthorized && auFailed.Any(e => e.GetProperty("status").GetInt32() == 401) && auFailed.All(e => e.GetProperty("status").GetInt32() >= 400),
            "a failed sign-in is recorded; failed=true shows only failures");
        var auAll = (await ItemCall(HttpMethod.Get, "api/audit?limit=2000")).Body.GetProperty("items").EnumerateArray().ToList();
        Check(auAll.Count > 0 && auAll.All(e => e.GetProperty("method").GetString() != "GET") && auAll.All(e => !e.GetProperty("path").GetString()!.StartsWith("/api/auth/refresh")),
            $"only changes are recorded, no reads or token renewals ({auAll.Count} entries)");
        string auditDir = Path.Combine(server.Folder, "Logs");
        string auditText = string.Join("\n", Directory.GetFiles(auditDir, "WebAdminAudit-*.jsonl").Select(File.ReadAllText));
        Check(!auditText.Contains(secretTry), "request bodies (passwords) are never stored in the operation log");
        var auFuture = (await ItemCall(HttpMethod.Get, $"api/audit?from={Uri.EscapeDataString(DateTime.UtcNow.AddDays(1).ToString("o"))}")).Body.GetProperty("items").GetArrayLength();
        Check(auFuture == 0 && (await http.GetAsync("api/audit")).StatusCode == HttpStatusCode.Unauthorized, "date filter works; the operation log needs sign-in");
        Check((await http.GetStringAsync("app.html")).Contains("js/pages/audit.js"), "the operation log page is loaded by app.html");
    }

    // Character progress (2026-12-24 gap list 1-6): quests, discipline, friends, blocks, milestones, refines.
    if (Part("D"))
    {
        int meIdx = (await Me()).GetProperty("index").GetInt32();
        int mate = (await ReadJson(await Get(http, "api/characters?q=" + MateCharacter, token))).GetProperty("items")[0].GetProperty("index").GetInt32();
        var pg = await ItemCall(HttpMethod.Get, $"api/characters/{meIdx}/progress");
        Check(pg.Status == HttpStatusCode.OK && pg.Body.GetProperty("online").GetBoolean() && pg.Body.TryGetProperty("quests", out _) && pg.Body.TryGetProperty("discipline", out _)
              && pg.Body.TryGetProperty("milestones", out _) && pg.Body.TryGetProperty("friends", out _) && pg.Body.TryGetProperty("blocks", out _) && pg.Body.TryGetProperty("refines", out _)
              && pg.Body.TryGetProperty("drops", out _) && pg.Body.TryGetProperty("purchases", out _),
            "progress: quests, discipline, milestones, friends, blocks, refines, drops and purchases");
        Check((await ItemCall(HttpMethod.Get, "api/characters/99999999/progress")).Status == HttpStatusCode.NotFound, "progress of an unknown character is 404");

        // P5-17 ③ event editor: a new player event (made the way the page makes it) works in the running game at once:
        // the bot types its command, gets the message, then the buff with its stat; a stat changed after that applies too.
        {
            var pe = await ItemCall(HttpMethod.Post, "api/db/PlayerEventInfo", new { values = new Dictionary<string, object?> { ["Description"] = "Web Event", ["TrackingType"] = "Player", ["MaxValue"] = 10 } });
            int pei = pe.Body.GetProperty("row").GetProperty("index").GetInt32();
            await ItemCall(HttpMethod.Post, "api/db/PlayerEventTrigger", new { values = new Dictionary<string, object?> { ["Event"] = pei, ["Type"] = "PlayerCommand", ["StringParameter1"] = "webevt", ["Value"] = 1 } });
            await ItemCall(HttpMethod.Post, "api/db/PlayerEventAction", new { values = new Dictionary<string, object?> { ["Event"] = pei, ["Type"] = "PlayerMessage", ["TriggerValue"] = 1, ["Restrict"] = true, ["StringParameter1"] = "网页事件第一步" } });
            var buffAct = await ItemCall(HttpMethod.Post, "api/db/PlayerEventAction", new { values = new Dictionary<string, object?> { ["Event"] = pei, ["Type"] = "PlayerBuffAdd", ["TriggerValue"] = 2, ["Restrict"] = true, ["StringParameter1"] = "Veteran" } });
            int bai = buffAct.Body.GetProperty("row").GetProperty("index").GetInt32();
            var st = await ItemCall(HttpMethod.Post, "api/db/PlayerEventInfoTriggerStat", new { values = new Dictionary<string, object?> { ["Action"] = bai, ["Stat"] = "MaxDC", ["Amount"] = 7 } });
            var eSave = await ItemCall(HttpMethod.Post, "api/db/save", new { });
            var eHot = eSave.Body.GetProperty("hot");
            Check(eSave.Status == HttpStatusCode.OK && eHot.GetProperty("inserted").GetInt32() >= 5 && eHot.GetProperty("restart").GetArrayLength() == 0,
                $"a new player event with a trigger, two actions and a buff stat is added to the running game ({eHot.GetProperty("inserted")} new rows, nothing waits for a restart)");
            bot.Drain<S.Chat>();
            bot.Send(new C.Chat { Text = "@event webevt" });
            S.Chat? step1 = null;
            try { step1 = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("网页事件第一步"), TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
            Check(step1 != null, "the bot types the event's command and gets the event's message (progress 1)");
            // The stat changed before the buff is given: the action's totals are worked out again on save.
            await ItemCall(HttpMethod.Put, $"api/db/PlayerEventInfoTriggerStat/{st.Body.GetProperty("row").GetProperty("index").GetInt32()}", new { values = new { Amount = 9 } });
            await ItemCall(HttpMethod.Post, "api/db/save", new { });
            bot.Drain<S.BuffAdd>();
            bot.Send(new C.Chat { Text = "@event webevt" });
            S.BuffAdd? gotBuff = null;
            try { gotBuff = await bot.WaitAsync<S.BuffAdd>(b => b.Buff.Type == BuffType.Veteran, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
            Check(gotBuff != null && gotBuff.Buff.Stats != null && gotBuff.Buff.Stats[Stat.MaxDC] == 9,
                $"progress 2 gives the event's buff with its changed stat (MaxDC {gotBuff?.Buff.Stats?[Stat.MaxDC]})");
            // A trigger removed while the world runs: typing the command no longer moves the progress.
            var trig = (await ItemCall(HttpMethod.Get, $"api/db/PlayerEventTrigger?where=Event:{pei}")).Body.GetProperty("items")[0].GetProperty("index").GetInt32();
            var delTrig = await ItemCall(HttpMethod.Delete, $"api/db/PlayerEventTrigger/{trig}");
            var eSave3 = (await ItemCall(HttpMethod.Post, "api/db/save", new { })).Body.GetProperty("hot");
            Check(delTrig.Status == HttpStatusCode.OK && eSave3.GetProperty("removed").GetInt32() == 1 && eSave3.GetProperty("restart").GetArrayLength() == 0,
                "an event's trigger can be removed while the world runs, at once");
            var eSave4 = (await ItemCall(HttpMethod.Put, "api/db/PlayerEventInfo/" + pei, new { values = new { MaxValue = 11 } }), (await ItemCall(HttpMethod.Post, "api/db/save", new { })).Body.GetProperty("hot")).Item2;
            Check(eSave4.GetProperty("removed").GetInt32() == 0, "and it is really gone from the running game (the next save has nothing left to remove)");
            var delEvent = await ItemCall(HttpMethod.Delete, $"api/db/PlayerEventInfo/{pei}?cascade=true");
            Check(delEvent.Status == HttpStatusCode.Conflict, "a whole event is only deleted with the world stopped (progress points at it)");
            var buffs = (await ItemCall(HttpMethod.Get, "api/lookup/buffs")).Body;
            Check(buffs.GetProperty("all").EnumerateArray().Any(b => b.GetString() == "Veteran"), "the buff list for event actions has every buff type");
            if (gotBuff != null)
                Check((await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/buffs/remove", new { type = "Veteran" })).Status == HttpStatusCode.OK,
                    "a buff an event gave (any type the game does not manage) can be removed from the player");
        }

        // P5-17 ② quest page: a new quest (made the way the page makes it) is in the running game at once: the bot takes it
        // from its NPC without a restart; a reward changed or removed applies at once too.
        {
            static int? RefQ(JsonElement row, string name) => row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v.GetProperty("index").GetInt32() : null;
            S.ObjectNPC? giver = null; int giverIdx = -1;
            foreach (var n in (await ItemCall(HttpMethod.Get, "api/db/NPCInfo?pageSize=200")).Body.GetProperty("items").EnumerateArray().Take(60))
            {
                if (RefQ(n, "Region") is not int nRegion || RefQ(n, "EntryPage") == null) continue;
                var nFull = (await ItemCall(HttpMethod.Get, $"api/db/NPCInfo/{n.GetProperty("index").GetInt32()}")).Body;
                if (nFull.GetProperty("children").EnumerateArray().Any(c => c.GetProperty("name").GetString() == "Requirements" && c.GetProperty("count").GetInt32() > 0)) continue;
                if (RefQ((await ItemCall(HttpMethod.Get, $"api/db/MapRegion/{nRegion}")).Body.GetProperty("row"), "Map") is not int nMap) continue;
                // Emptied before the map move: the NPC may already come into view there (no second packet when the bot steps next to it).
                bot.Drain<S.ObjectNPC>();
                await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { map = "#" + nMap });
                var nLive = (await ItemCall(HttpMethod.Get, $"api/mapview/{nMap}/live")).Body;
                var nSpot = nLive.TryGetProperty("npcs", out var nList) ? nList.EnumerateArray().FirstOrDefault(x => x.GetProperty("name").GetString() == n.GetProperty("NPCName").GetString()) : default;
                if (nSpot.ValueKind != JsonValueKind.Object) continue;
                int qx = nSpot.GetProperty("x").GetInt32(), qy = nSpot.GetProperty("y").GetInt32();
                foreach (var (dx, dy) in new[] { (0, 2), (2, 0), (0, -2), (-2, 0), (1, 1), (2, 2), (-2, -2) })
                    if ((await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { map = "#" + nMap, x = qx + dx, y = qy + dy })).Status == HttpStatusCode.OK) break;
                int want = n.GetProperty("index").GetInt32();
                S.ObjectNPC? seen = null;
                try { seen = await bot.WaitAsync<S.ObjectNPC>(o => o.NPCIndex == want, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { continue; }
                // Only an NPC whose dialog opens (some entry pages have no text or a check that closes it).
                bot.Drain<S.NPCResponse>();
                bot.Send(new C.NPCCall { ObjectID = seen.ObjectID });
                try { await bot.WaitAsync<S.NPCResponse>(r => r.ObjectID == seen.ObjectID, TimeSpan.FromSeconds(3)); giver = seen; giverIdx = want; break; } catch (TimeoutException) { }
            }
            Check(giver != null, "found an NPC the bot can stand next to, to give the new quest");
            if (giver != null)
            {
                var qMob = (await ItemCall(HttpMethod.Get, "api/db/MonsterInfo/lookup?q=鸡")).Body.EnumerateArray().FirstOrDefault();
                var qItem = (await ItemCall(HttpMethod.Get, "api/db/ItemInfo/lookup?q=Potion")).Body.EnumerateArray().First();
                var newQuest = await ItemCall(HttpMethod.Post, "api/db/QuestInfo", new { values = new Dictionary<string, object?> { ["QuestName"] = "Web Quest", ["QuestType"] = "Daily", ["StartNPC"] = giverIdx, ["FinishNPC"] = giverIdx, ["AcceptText"] = "去打鸡" } });
                int nq = newQuest.Body.GetProperty("row").GetProperty("index").GetInt32();
                await ItemCall(HttpMethod.Post, "api/db/QuestRequirement", new { values = new Dictionary<string, object?> { ["Quest"] = nq, ["Requirement"] = "MinLevel", ["IntParameter1"] = 1 } });
                var nTask = await ItemCall(HttpMethod.Post, "api/db/QuestTask", new { values = new Dictionary<string, object?> { ["Quest"] = nq, ["Task"] = "KillMonster", ["Amount"] = 3, ["MobDescription"] = "鸡" } });
                if (qMob.ValueKind == JsonValueKind.Object)
                    await ItemCall(HttpMethod.Post, "api/db/QuestTaskMonsterDetails", new { values = new Dictionary<string, object?> { ["Task"] = nTask.Body.GetProperty("row").GetProperty("index").GetInt32(), ["Monster"] = qMob.GetProperty("index").GetInt32(), ["Chance"] = 1, ["Amount"] = 1 } });
                var rew1 = await ItemCall(HttpMethod.Post, "api/db/QuestReward", new { values = new Dictionary<string, object?> { ["Quest"] = nq, ["Item"] = qItem.GetProperty("index").GetInt32(), ["Amount"] = 5, ["Class"] = "All" } });
                var rew2 = await ItemCall(HttpMethod.Post, "api/db/QuestReward", new { values = new Dictionary<string, object?> { ["Quest"] = nq, ["Item"] = qItem.GetProperty("index").GetInt32(), ["Amount"] = 1, ["Choice"] = true, ["Class"] = "All" } });
                var qSave = await ItemCall(HttpMethod.Post, "api/db/save", new { });
                var qHot = qSave.Body.GetProperty("hot");
                Check(qSave.Status == HttpStatusCode.OK && qHot.GetProperty("inserted").GetInt32() >= 5 && qHot.GetProperty("restart").GetArrayLength() == 0,
                    $"a new quest with a requirement, a task, its monster and two rewards is added to the running game ({qHot.GetProperty("inserted")} new rows, nothing waits for a restart)");
                // Decision 12: a client without the new quest in its game data is told to update instead of getting it
                // (reading the quest would fail and drop the connection).
                bot.Drain<S.Chat>();
                bot.Send(new C.NPCCall { ObjectID = giver.ObjectID });
                await Task.Delay(300);
                bot.Send(new C.QuestAccept { Index = nq });
                S.Chat? toldNew = null;
                try { toldNew = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("任务是新加的"), TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
                Check(toldNew != null, "a client whose game data lacks the new quest is told to update instead of getting it");
                // The client updates (as the real one does at the next login): its data now has the quest.
                bot.Send(new C.ZZClientDataVersion { DataVersion = qSave.Body.GetProperty("version").GetString() });
                while (Globals.QuestInfoList.Index < nq) Globals.QuestInfoList.CreateNewObject();
                await Task.Delay(300);
                bot.Drain<S.QuestChanged>();
                bot.Send(new C.NPCCall { ObjectID = giver.ObjectID });
                await Task.Delay(300);
                bot.Send(new C.QuestAccept { Index = nq });
                S.QuestChanged? tookNew = null;
                try { tookNew = await bot.WaitAsync<S.QuestChanged>(x => x.Quest.QuestIndex == nq, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
                Check(tookNew != null, "the bot takes the new quest from its NPC without a world restart");
                await ItemCall(HttpMethod.Put, $"api/db/QuestReward/{rew1.Body.GetProperty("row").GetProperty("index").GetInt32()}", new { values = new { Amount = 7 } });
                await ItemCall(HttpMethod.Delete, $"api/db/QuestReward/{rew2.Body.GetProperty("row").GetProperty("index").GetInt32()}");
                var qSave2 = (await ItemCall(HttpMethod.Post, "api/db/save", new { })).Body.GetProperty("hot");
                Check(qSave2.GetProperty("removed").GetInt32() == 1 && qSave2.GetProperty("fields").GetInt32() >= 1 && qSave2.GetProperty("restart").GetArrayLength() == 0,
                    "a reward changed and a reward removed apply to the running game at once");
                await ItemCall(HttpMethod.Put, $"api/db/QuestReward/{rew1.Body.GetProperty("row").GetProperty("index").GetInt32()}", new { values = new { Amount = 8 } });
                Check((await ItemCall(HttpMethod.Post, "api/db/save", new { })).Body.GetProperty("hot").GetProperty("removed").GetInt32() == 0,
                    "the removed reward is really gone from the running game (the next save has nothing left to remove)");
                bot.Send(new C.ZZClientDataVersion { DataVersion = "" }); // back to the start data for the checks below
                Check((await ItemCall(HttpMethod.Get, "api/db/NPCInfo/lookup?q=" + Uri.EscapeDataString("管理员"))).Body.GetArrayLength() > 0
                      || (await ItemCall(HttpMethod.Get, "api/db/ItemInfo/lookup?q=" + Uri.EscapeDataString("药"))).Body.GetArrayLength() > 0,
                    "the data lookups find rows by their Chinese names");
                await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { town = true });
            }
        }

        // P5-19 万事通 content pack: one NPC per town with that town's jobs, installed live; the bot takes a job from the
        // Bichon Town Know-It-All, finishes it and picks the gold.
        {
            var packList = (await ItemCall(HttpMethod.Get, "api/packs")).Body;
            var wst = packList.EnumerateArray().FirstOrDefault(p => p.GetProperty("key").GetString() == "wanshitong");
            Check(packList.GetArrayLength() == 3 && wst.ValueKind == JsonValueKind.Object && wst.GetProperty("towns").GetArrayLength() == 10
                  && wst.GetProperty("towns").EnumerateArray().All(x => !x.GetProperty("installed").GetBoolean())
                  && wst.GetProperty("towns").EnumerateArray().Sum(x => x.GetProperty("quests").GetInt32()) == 31,
                "the 万事通 pack is listed (with the daily one and the skill tutor): 10 towns, 31 quests, none installed yet");
            Check((await ItemCall(HttpMethod.Post, "api/packs/nope/install", new { })).Status == HttpStatusCode.NotFound, "an unknown pack is 404");
            var inst = await ItemCall(HttpMethod.Post, "api/packs/wanshitong/install", new { });
            var instHot = inst.Status == HttpStatusCode.OK ? inst.Body.GetProperty("save").GetProperty("hot") : default;
            Check(inst.Status == HttpStatusCode.OK && inst.Body.GetProperty("installed").GetInt32() == 10 && inst.Body.GetProperty("quests").GetInt32() == 31
                  && instHot.GetProperty("inserted").GetInt32() >= 10 * 3 + 31 && instHot.GetProperty("restart").GetArrayLength() == 0 && instHot.GetProperty("errors").GetArrayLength() == 0,
                $"installing puts a Know-It-All in 10 towns with 31 quests into the running game ({(inst.Status == HttpStatusCode.OK ? instHot.GetProperty("inserted").ToString() : inst.Body.ToString())} new rows, nothing waits for a restart)");
            var again = await ItemCall(HttpMethod.Post, "api/packs/wanshitong/install", new { });
            Check(again.Status == HttpStatusCode.OK && again.Body.GetProperty("installed").GetInt32() == 0 && again.Body.GetProperty("skipped").GetInt32() == 10,
                "installing again adds nothing (every town has its Know-It-All)");
            Check((await ItemCall(HttpMethod.Get, "api/packs")).Body.EnumerateArray().First(p => p.GetProperty("key").GetString() == "wanshitong")
                  .GetProperty("towns").EnumerateArray().All(x => x.GetProperty("installed").GetBoolean()), "the pack shows every town installed");
            // Every name and text of the pack has its Chinese in the game's table (the client shows it in Chinese).
            var repoDir = new DirectoryInfo(AppContext.BaseDirectory);
            while (repoDir != null && !File.Exists(Path.Combine(repoDir.FullName, "Zircon Server.sln"))) repoDir = repoDir.Parent;
            foreach (string packFile in new[] { "wanshitong.json", "daily-wanshitong.json" })
            using (var packDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(repoDir!.FullName, "ServerCore", "Content", packFile))))
            {
                var packRoot = packDoc.RootElement;
                bool Zh(string table, JsonElement o, string en, string zh) => GameText.ChineseName(table, o.GetProperty(en).GetString()) == o.GetProperty(zh).GetString();
                var quests = packRoot.GetProperty("towns").EnumerateArray().SelectMany(x => x.GetProperty("quests").EnumerateArray()).ToList();
                Check(Zh(GameText.NPCs, packRoot.GetProperty("npc"), "name", "nameZh") && Zh(GameText.NPCPages, packRoot, "page", "pageZh")
                      && Zh(GameText.QuestTexts, packRoot, "progress", "progressZh") && Zh(GameText.QuestTexts, packRoot, "completed", "completedZh") && Zh(GameText.QuestTexts, packRoot, "archive", "archiveZh")
                      && quests.All(q => Zh(GameText.Quests, q, "name", "nameZh") && Zh(GameText.QuestTexts, q, "accept", "acceptZh")),
                    $"every name and text of {packFile} is in the Chinese table");
            }
            using (var tutorDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(repoDir!.FullName, "ServerCore", "Content", "skill-tutor.json"))))
            {
                var tutor = tutorDoc.RootElement;
                Check(GameText.ChineseName(GameText.NPCs, tutor.GetProperty("npc").GetProperty("name").GetString()) == tutor.GetProperty("npc").GetProperty("nameZh").GetString()
                      && GameText.ChineseName(GameText.NPCPages, tutor.GetProperty("page").GetString()) == tutor.GetProperty("pageZh").GetString()
                      && tutor.GetProperty("dialog").GetString() == "SkillUpgrade" && tutor.GetProperty("towns").GetArrayLength() == 10,
                    "the skill tutor pack: its name and page are in the Chinese table, its page opens the tutor, one per town");
            }
            var bichon = inst.Status == HttpStatusCode.OK ? inst.Body.GetProperty("towns").EnumerateArray().FirstOrDefault(x => x.GetProperty("map").GetString() == "Bichon Town") : default;
            if (bichon.ValueKind == JsonValueKind.Object)
            {
                int kNpc = bichon.GetProperty("npc").GetInt32(), kx = bichon.GetProperty("x").GetInt32(), ky = bichon.GetProperty("y").GetInt32();
                int kRegion = (await ItemCall(HttpMethod.Get, $"api/db/NPCInfo/{kNpc}")).Body.GetProperty("row").GetProperty("Region").GetProperty("index").GetInt32();
                int kMap = (await ItemCall(HttpMethod.Get, $"api/db/MapRegion/{kRegion}")).Body.GetProperty("row").GetProperty("Map").GetProperty("index").GetInt32();
                var kLive = (await ItemCall(HttpMethod.Get, $"api/mapview/{kMap}/live")).Body;
                Check(kLive.TryGetProperty("npcs", out var kNpcs) && kNpcs.EnumerateArray().Any(n => n.GetProperty("name").GetString() == "Know-It-All" && n.GetProperty("x").GetInt32() == kx && n.GetProperty("y").GetInt32() == ky),
                    $"the Bichon Town Know-It-All stands on the live map at {kx},{ky}");
                var kQuests = (await ItemCall(HttpMethod.Get, $"api/db/QuestInfo?where=StartNPC:{kNpc}&pageSize=50")).Body.GetProperty("items").EnumerateArray().ToList();
                var meat = kQuests.FirstOrDefault(q => q.GetProperty("QuestType").GetString() == "Repeatable");
                Check(kQuests.Count == 4 && meat.ValueKind == JsonValueKind.Object, "the Bichon Town Know-It-All gives 4 quests, one of them repeatable");
                if (meat.ValueKind == JsonValueKind.Object)
                {
                    int mq = meat.GetProperty("index").GetInt32();
                    var golds = (await ItemCall(HttpMethod.Get, $"api/db/QuestReward?where=Quest:{mq}&pageSize=50")).Body.GetProperty("items").EnumerateArray()
                        .Where(r => r.GetProperty("Choice").GetBoolean() && r.GetProperty("Item").GetProperty("label").GetString()!.Contains("Gold")).ToList();
                    // The client updates its game data (the real one does at login): now it knows the new NPC and quests.
                    bot.Send(new C.ZZClientDataVersion { DataVersion = inst.Body.GetProperty("save").GetProperty("version").GetString() });
                    int maxQuest = kQuests.Max(q => q.GetProperty("index").GetInt32());
                    while (Globals.QuestInfoList.Index < maxQuest) Globals.QuestInfoList.CreateNewObject();
                    while (Globals.NPCInfoList.Index < kNpc) Globals.NPCInfoList.CreateNewObject();
                    // Its tasks too (progress packets name them), with their amounts.
                    var mTasks = (await ItemCall(HttpMethod.Get, $"api/db/QuestTask?where=Quest:{mq}&pageSize=50")).Body.GetProperty("items").EnumerateArray().ToList();
                    while (mTasks.Count > 0 && Globals.QuestTaskList.Index < mTasks.Max(x => x.GetProperty("index").GetInt32())) Globals.QuestTaskList.CreateNewObject();
                    foreach (var mt in mTasks)
                        Globals.QuestTaskList.Binding.First(x => x.Index == mt.GetProperty("index").GetInt32()).Amount = mt.GetProperty("Amount").GetInt32();
                    await Task.Delay(300);
                    bot.Drain<S.ObjectNPC>();
                    foreach (var (dx, dy) in new[] { (0, 2), (2, 0), (0, -2), (-2, 0), (1, 1), (-1, -1), (2, 2) })
                        if ((await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { map = "#" + kMap, x = kx + dx, y = ky + dy })).Status == HttpStatusCode.OK) break;
                    S.ObjectNPC? kSeen = null;
                    try { kSeen = await bot.WaitAsync<S.ObjectNPC>(o => o.NPCIndex == kNpc, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
                    Check(kSeen != null, "a client with the new data sees the Know-It-All");
                    if (kSeen != null)
                    {
                        bot.Drain<S.NPCResponse>();
                        bot.Send(new C.NPCCall { ObjectID = kSeen.ObjectID });
                        S.NPCResponse? kTalk = null;
                        try { kTalk = await bot.WaitAsync<S.NPCResponse>(r => r.ObjectID == kSeen.ObjectID, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
                        Check(kTalk != null, "talking to the Know-It-All opens its page");
                        bot.Drain<S.QuestChanged>();
                        bot.Send(new C.QuestAccept { Index = mq });
                        S.QuestChanged? kTook = null;
                        try { kTook = await bot.WaitAsync<S.QuestChanged>(x => x.Quest.QuestIndex == mq, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
                        Check(kTook != null, "the bot takes the Know-It-All's repeatable job");
                        if (kTook != null && golds.Count == 1)
                        {
                            await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/quests/{kTook.Quest.Index}/finish-tasks");
                            bot.Send(new C.NPCCall { ObjectID = kSeen.ObjectID });
                            await Task.Delay(300);
                            bot.Drain<S.CurrencyChanged>(); bot.Drain<S.QuestChanged>();
                            bot.Send(new C.QuestComplete { Index = mq, ChoiceIndex = golds[0].GetProperty("index").GetInt32() });
                            S.QuestChanged? kDone = null;
                            try { kDone = await bot.WaitAsync<S.QuestChanged>(x => x.Quest.QuestIndex == mq && x.Quest.Completed, TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
                            S.CurrencyChanged? kGold = null;
                            try { kGold = await bot.WaitAsync<S.CurrencyChanged>(_ => true, TimeSpan.FromSeconds(2)); } catch (TimeoutException) { }
                            Check(kDone != null && kGold != null, "handing the job in with the gold picked completes it and pays the gold");
                        }
                        else Check(golds.Count == 1, "the job has one gold choice");
                    }
                    bot.Send(new C.ZZClientDataVersion { DataVersion = "" }); // back to the start data for the checks below
                }
                await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { town = true });
            }
        }

        // P5-19 ② daily Know-It-All: off by default; installed with its pool; the bot claims jobs for its level, one at a
        // time, up to the day's number; the pool quests are never taken the usual way.
        {
            var d0 = (await ItemCall(HttpMethod.Get, "api/daily-quests")).Body;
            Check(!d0.GetProperty("enabled").GetBoolean() && d0.GetProperty("npc").ValueKind == JsonValueKind.Null && d0.GetProperty("pool").GetArrayLength() == 0
                  && d0.GetProperty("perDay").GetInt32() == 5, "the daily Know-It-All is off by default, with no NPC or pool, 5 jobs a day");
            var dInst = await ItemCall(HttpMethod.Post, "api/packs/daily-wanshitong/install", new { });
            Check(dInst.Status == HttpStatusCode.OK && dInst.Body.GetProperty("installed").GetInt32() == 1 && dInst.Body.GetProperty("quests").GetInt32() == 20
                  && dInst.Body.GetProperty("save").GetProperty("hot").GetProperty("restart").GetArrayLength() == 0,
                $"installing the daily pack places its NPC with 20 jobs, live ({(dInst.Status == HttpStatusCode.OK ? "" : dInst.Body.ToString())})");
            var d1 = (await ItemCall(HttpMethod.Get, "api/daily-quests")).Body;
            var dPool = d1.GetProperty("pool").EnumerateArray().ToList();
            Check(d1.GetProperty("npc").ValueKind == JsonValueKind.Object && dPool.Count == 20 && dPool.All(e => e.GetProperty("finishHere").GetBoolean() && e.GetProperty("locked").GetBoolean())
                  && !d1.GetProperty("enabled").GetBoolean(),
                "the pool holds the 20 jobs, handed in at the Daily Know-It-All and never offered the usual way; still off");
            var dPut = (object body) => ItemCall(HttpMethod.Put, "api/daily-quests", body);
            var poolBody = dPool.Select(e => new { quest = e.GetProperty("quest").GetInt32(), minLevel = e.GetProperty("minLevel").GetInt32(), maxLevel = e.GetProperty("maxLevel").GetInt32(), stars = e.GetProperty("stars").GetInt32() }).ToList();
            Check((await dPut(new { enabled = true, perDay = 0, starWeights = new[] { 1, 1, 1, 1, 1 }, pool = poolBody })).Status == HttpStatusCode.BadRequest
                  && (await dPut(new { enabled = true, perDay = 2, starWeights = new[] { 0, 0, 0, 0, 0 }, pool = poolBody })).Status == HttpStatusCode.BadRequest
                  && (await dPut(new { enabled = true, perDay = 2, starWeights = new[] { 1, 1, 1, 1, 1 }, pool = new[] { new { quest = 999999, minLevel = 1, maxLevel = 0, stars = 1 } } })).Status == HttpStatusCode.BadRequest
                  && (await dPut(new { enabled = true, perDay = 2, starWeights = new[] { 1, 1, 1, 1, 1 }, pool = poolBody.Take(1).Concat(poolBody.Take(1)).ToList() })).Status == HttpStatusCode.BadRequest,
                "settings are checked: 0 jobs a day, all weights 0, an unknown quest and a quest twice are refused");

            int dNpc = d1.GetProperty("npc").GetProperty("index").GetInt32();
            var dTown = dInst.Body.GetProperty("towns")[0];
            int dx0 = dTown.GetProperty("x").GetInt32(), dy0 = dTown.GetProperty("y").GetInt32();
            int dRegion = (await ItemCall(HttpMethod.Get, $"api/db/NPCInfo/{dNpc}")).Body.GetProperty("row").GetProperty("Region").GetProperty("index").GetInt32();
            int dMap = (await ItemCall(HttpMethod.Get, $"api/db/MapRegion/{dRegion}")).Body.GetProperty("row").GetProperty("Map").GetProperty("index").GetInt32();
            // The bot's client updates its game data (quests, their tasks, the NPC) as the real one does at login.
            bot.Send(new C.ZZClientDataVersion { DataVersion = dInst.Body.GetProperty("save").GetProperty("version").GetString() });
            var dQuestRows = (await ItemCall(HttpMethod.Get, $"api/db/QuestInfo?where=StartNPC:{dNpc}&pageSize=50")).Body.GetProperty("items").EnumerateArray().ToList();
            while (Globals.QuestInfoList.Index < dQuestRows.Max(q => q.GetProperty("index").GetInt32())) Globals.QuestInfoList.CreateNewObject();
            while (Globals.NPCInfoList.Index < dNpc) Globals.NPCInfoList.CreateNewObject();
            foreach (var dq in dQuestRows)
                foreach (var dt in (await ItemCall(HttpMethod.Get, $"api/db/QuestTask?where=Quest:{dq.GetProperty("index").GetInt32()}&pageSize=20")).Body.GetProperty("items").EnumerateArray())
                {
                    while (Globals.QuestTaskList.Index < dt.GetProperty("index").GetInt32()) Globals.QuestTaskList.CreateNewObject();
                    Globals.QuestTaskList.Binding.First(x => x.Index == dt.GetProperty("index").GetInt32()).Amount = dt.GetProperty("Amount").GetInt32();
                }
            int oldLevel = (await ItemCall(HttpMethod.Get, $"api/characters/{meIdx}")).Body.GetProperty("character").GetProperty("level").GetInt32();
            await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/level", new { level = 20 });
            await Task.Delay(300);
            bot.Drain<S.ObjectNPC>();
            foreach (var (ddx, ddy) in new[] { (0, 2), (2, 0), (0, -2), (-2, 0), (1, 1), (-1, -1), (2, 2) })
                if ((await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { map = "#" + dMap, x = dx0 + ddx, y = dy0 + ddy })).Status == HttpStatusCode.OK) break;
            S.ObjectNPC? dSeen = null;
            try { dSeen = await bot.WaitAsync<S.ObjectNPC>(o => o.NPCIndex == dNpc, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
            Check(dSeen != null, "the bot sees the Daily Know-It-All");
            if (dSeen != null)
            {
                async Task<(S.Chat? Said, S.QuestChanged? Got)> Claim()
                {
                    bot.Drain<S.Chat>(); bot.Drain<S.QuestChanged>(); bot.Drain<S.NPCResponse>();
                    bot.Send(new C.NPCCall { ObjectID = dSeen.ObjectID });
                    try { await bot.WaitAsync<S.NPCResponse>(r => r.ObjectID == dSeen.ObjectID, TimeSpan.FromSeconds(3)); } catch (TimeoutException) { return (null, null); }
                    bot.Send(new C.NPCButton { ButtonID = 1 });
                    S.Chat? said = null; S.QuestChanged? got = null;
                    try { said = await bot.WaitAsync<S.Chat>(c => c.Text.StartsWith("万事通"), TimeSpan.FromSeconds(3)); } catch (TimeoutException) { }
                    try { got = await bot.WaitAsync<S.QuestChanged>(_ => true, TimeSpan.FromMilliseconds(600)); } catch (TimeoutException) { }
                    return (said, got);
                }
                async Task<bool> HandIn(S.QuestChanged job)
                {
                    int qi = job.Quest.QuestIndex;
                    var gold = (await ItemCall(HttpMethod.Get, $"api/db/QuestReward?where=Quest:{qi}&pageSize=20")).Body.GetProperty("items").EnumerateArray()
                        .First(r => r.GetProperty("Choice").GetBoolean() && r.GetProperty("Item").GetProperty("label").GetString()!.Contains("Gold"));
                    await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/quests/{job.Quest.Index}/finish-tasks");
                    bot.Send(new C.NPCCall { ObjectID = dSeen.ObjectID });
                    await Task.Delay(300);
                    bot.Drain<S.QuestChanged>();
                    bot.Send(new C.QuestComplete { Index = qi, ChoiceIndex = gold.GetProperty("index").GetInt32() });
                    try { await bot.WaitAsync<S.QuestChanged>(x => x.Quest.QuestIndex == qi && x.Quest.Completed, TimeSpan.FromSeconds(4)); return true; } catch (TimeoutException) { return false; }
                }
                var off = await Claim();
                Check(off.Said != null && off.Said.Text.Contains("还没开放") && off.Got == null, "while it is off the claim gives nothing and says so");
                Check((await dPut(new { enabled = true, perDay = 5, starWeights = new[] { 40, 30, 15, 10, 5 }, pool = poolBody })).Status == HttpStatusCode.OK, "switched on with 5 jobs a day");
                var band = poolBody.Where(e => e.minLevel <= 20 && (e.maxLevel == 0 || e.maxLevel >= 20)).Select(e => e.quest).ToHashSet();
                var first = await Claim();
                Check(first.Got != null && band.Contains(first.Got.Quest.QuestIndex) && first.Said != null && first.Said.Text.Contains("今天第 1/5") && first.Said.Text.Contains("★") && first.Said.Text.Contains("「"),
                    $"the claim gives a job for level 20 from the pool, with its stars ({first.Said?.Text})");
                var busy = await Claim();
                Check(busy.Got == null && busy.Said != null && busy.Said.Text.Contains("没办完"), "one at a time: a second claim is refused until the first is handed in");
                int other = band.First(q => q != first.Got?.Quest.QuestIndex);
                bot.Drain<S.QuestChanged>();
                bot.Send(new C.NPCCall { ObjectID = dSeen.ObjectID });
                await Task.Delay(300);
                bot.Send(new C.QuestAccept { Index = other });
                S.QuestChanged? sneaked = null;
                try { sneaked = await bot.WaitAsync<S.QuestChanged>(x => x.Quest.QuestIndex == other, TimeSpan.FromSeconds(2)); } catch (TimeoutException) { }
                Check(sneaked == null, "a pool job cannot be taken the usual way from the NPC");
                Check(first.Got != null && await HandIn(first.Got), "the job is handed in at the Daily Know-It-All with the gold picked");
                // Level 20 has 4 jobs: the next 3 are the others, the 5th comes round again.
                var got = new List<int> { first.Got?.Quest.QuestIndex ?? 0 };
                bool inOrder = true;
                for (int n = 2; n <= 5; n++)
                {
                    var next = await Claim();
                    if (next.Got == null || next.Said == null || !next.Said.Text.Contains($"今天第 {n}/5") || !await HandIn(next.Got)) { inOrder = false; break; }
                    got.Add(next.Got.Quest.QuestIndex);
                }
                Check(inOrder && got.Take(4).Distinct().Count() == 4 && got.Take(4).All(band.Contains) && got.Count == 5 && got.Take(4).Contains(got[4]),
                    $"five jobs in a day for a level with four: each once, then one again ({string.Join(",", got)})");
                var sixth = await Claim();
                Check(sixth.Got == null && sixth.Said != null && sixth.Said.Text.Contains("都给你了"), "the day's jobs are used up: the sixth claim is refused");
            }
            Check((await dPut(new { enabled = false, perDay = 5, starWeights = new[] { 1, 1, 1, 1, 1 }, pool = new object?[] { null } })).Status == HttpStatusCode.BadRequest, "an empty job in the pool is refused, not an error");
            await dPut(new { enabled = false, perDay = 5, starWeights = new[] { 40, 30, 15, 10, 5 }, pool = poolBody });
            await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/level", new { level = oldLevel });
            bot.Send(new C.ZZClientDataVersion { DataVersion = "" });
            await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { town = true });
        }

        // 技能导师 (2026-12-28): off by default; the pack puts a tutor in each town; at the tutor a learnt skill goes up a
        // level for gold and the two materials, or for game gold; advanced skills take game gold only; nowhere else.
        {
            var su0 = (await ItemCall(HttpMethod.Get, "api/skill-upgrade")).Body;
            var suLevels = su0.GetProperty("levels").EnumerateArray().ToList();
            Check(!su0.GetProperty("enabled").GetBoolean() && suLevels.Count == 10 && su0.GetProperty("advanced").GetArrayLength() == 0
                  && su0.GetProperty("item1Found").GetString() == "Dark Banya Gem Stone" && su0.GetProperty("item2Found").GetString() == "Runed Emblem"
                  && su0.GetProperty("skills").GetArrayLength() > 20,
                "the skill tutor is off by default, with 10 level prices and its two materials (夜明珠 Dark Banya Gem Stone, 震天魔印 Runed Emblem) found in the game data");
            var suBody = (bool enabled, List<string> advanced) => new
            {
                enabled, item1 = "夜明珠", item2 = "Runed Emblem", advanced,
                levels = suLevels.Select(l => new { gold = l.GetProperty("gold").GetInt64(), item1 = l.GetProperty("item1").GetInt32(), item2 = l.GetProperty("item2").GetInt32(), gameGold = l.GetProperty("gameGold").GetInt32() }).ToList(),
            };
            var suPut = (object body) => ItemCall(HttpMethod.Put, "api/skill-upgrade", body);
            Check((await suPut(new { enabled = true, item1 = "", item2 = "", advanced = new List<string>(), levels = new[] { new { gold = -1L, item1 = 0, item2 = 0, gameGold = 0 } } })).Status == HttpStatusCode.BadRequest
                  && (await suPut(new { enabled = true, item1 = "", item2 = "", advanced = new List<string> { "NoSuchSkill" }, levels = new[] { new { gold = 1L, item1 = 0, item2 = 0, gameGold = 0 } } })).Status == HttpStatusCode.BadRequest
                  && (await suPut(new { enabled = true, item1 = "", item2 = "", advanced = new List<string>(), levels = new object[0] })).Status == HttpStatusCode.BadRequest,
                "skill tutor settings are checked: a negative price, an unknown skill and no prices are refused");
            var suSame = await suPut(new { enabled = false, item1 = "夜明珠", item2 = "Dark Banya Gem Stone", advanced = new List<string>(), levels = new[] { new { gold = 1L, item1 = 1, item2 = 1, gameGold = 0 } } });
            var suNumber = await suPut(new { enabled = false, item1 = "", item2 = "", advanced = new List<string> { ((int)MagicType.FireBall).ToString(), " FireBall " }, levels = new[] { new { gold = 1L, item1 = 0, item2 = 0, gameGold = 0 } } });
            Check(suSame.Status == HttpStatusCode.BadRequest && suNumber.Status == HttpStatusCode.OK
                  && suNumber.Body.GetProperty("advanced").EnumerateArray().Select(x => x.GetString()).SequenceEqual(new[] { "FireBall" }),
                $"the two materials cannot be one item; an advanced skill given by number or with spaces is kept by its name, once ({suSame.Status}, {(suNumber.Status == HttpStatusCode.OK ? suNumber.Body.GetProperty("advanced").ToString() : suNumber.Status.ToString())})");
            var suChinese = await suPut(suBody(false, new List<string>()));
            Check(suChinese.Status == HttpStatusCode.OK && suChinese.Body.GetProperty("item1Found").GetString() == "Dark Banya Gem Stone",
                "a material can be named in Chinese (夜明珠 finds Dark Banya Gem Stone)");

            var suInst = await ItemCall(HttpMethod.Post, "api/packs/skill-tutor/install", new { });
            int suTowns = suInst.Status == HttpStatusCode.OK ? suInst.Body.GetProperty("installed").GetInt32() : 0;
            Check(suInst.Status == HttpStatusCode.OK && suTowns == 10 && suInst.Body.GetProperty("save").GetProperty("hot").GetProperty("restart").GetArrayLength() == 0,
                $"installing the skill tutor pack places a tutor in 10 towns, live ({(suInst.Status == HttpStatusCode.OK ? "" : suInst.Body.ToString())})");
            if (suTowns > 0)
            {
                var suTown = suInst.Body.GetProperty("towns").EnumerateArray().First(x => x.GetProperty("map").GetString() == "Bichon Town");
                int suNpc = suTown.GetProperty("npc").GetInt32(), sx = suTown.GetProperty("x").GetInt32(), sy = suTown.GetProperty("y").GetInt32();
                var suNpcRow = (await ItemCall(HttpMethod.Get, $"api/db/NPCInfo/{suNpc}")).Body.GetProperty("row");
                int suPage = suNpcRow.GetProperty("EntryPage").GetProperty("index").GetInt32();
                int suRegion = suNpcRow.GetProperty("Region").GetProperty("index").GetInt32();
                int suMap = (await ItemCall(HttpMethod.Get, $"api/db/MapRegion/{suRegion}")).Body.GetProperty("row").GetProperty("Map").GetProperty("index").GetInt32();
                Check((await ItemCall(HttpMethod.Get, $"api/db/NPCPage/{suPage}")).Body.GetProperty("row").GetProperty("DialogType").GetString() == "SkillUpgrade",
                    "the tutor's page opens the skill tutor window");
                bot.Send(new C.ZZClientDataVersion { DataVersion = suInst.Body.GetProperty("save").GetProperty("version").GetString() });
                while (Globals.NPCInfoList.Index < suNpc) Globals.NPCInfoList.CreateNewObject();

                // A skill of the bot's class; level 3 → 4 needs no character level (only 1 to 3 do).
                var suClass = Enum.Parse<MirClass>((await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0].GetProperty("class").GetString()!);
                var suMagic = Globals.MagicInfoList.Binding.Where(m => m.Magic != MagicType.None && m.RequiredClass != RequiredClass.None && ((int)m.RequiredClass & (1 << (int)suClass)) != 0)
                    .OrderBy(m => m.Index).First();
                async Task SetSkill(int level) { await Post($"api/players/{meIdx}/skill", new { magic = suMagic.Name, level }); await Task.Delay(200); }
                await SetSkill(3);
                int goldCur = Globals.CurrencyInfoList.Binding.First(c => c.Type == CurrencyType.Gold).Index, gameGoldCur = Globals.CurrencyInfoList.Binding.First(c => c.Type == CurrencyType.GameGold).Index;
                async Task<long> Wallet(int currency) => (await ItemCall(HttpMethod.Get, $"api/characters/{meIdx}")).Body.GetProperty("wallet").EnumerateArray().First(w => w.GetProperty("index").GetInt32() == currency).GetProperty("amount").GetInt64();
                async Task SetWallet(int currency, long amount) => await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/currency", new { currency = currency.ToString(), set = amount });
                long goldHad = await Wallet(goldCur), gameGoldHad = await Wallet(gameGoldCur);

                bot.Drain<S.ObjectNPC>();
                foreach (var (ddx, ddy) in new[] { (0, 2), (2, 0), (0, -2), (-2, 0), (1, 1), (-1, -1), (2, 2) })
                    if ((await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { map = "#" + suMap, x = sx + ddx, y = sy + ddy })).Status == HttpStatusCode.OK) break;
                S.ObjectNPC? suSeen = null;
                try { suSeen = await bot.WaitAsync<S.ObjectNPC>(o => o.NPCIndex == suNpc, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
                Check(suSeen != null, "the bot sees the Skill Tutor");
                if (suSeen != null)
                {
                    async Task<S.ZZZZZZZSkillUpgradeInfo?> Talk()
                    {
                        bot.Drain<S.ZZZZZZZSkillUpgradeInfo>(); bot.Drain<S.NPCResponse>();
                        bot.Send(new C.NPCCall { ObjectID = suSeen.ObjectID });
                        S.ZZZZZZZSkillUpgradeInfo? info = null;
                        try { info = await bot.WaitAsync<S.ZZZZZZZSkillUpgradeInfo>(null, TimeSpan.FromSeconds(3)); await bot.WaitAsync<S.NPCResponse>(r => r.ObjectID == suSeen.ObjectID, TimeSpan.FromSeconds(3)); } catch (TimeoutException) { }
                        return info;
                    }
                    async Task<(S.MagicLeveled? Up, string Said)> Upgrade(bool gameGold)
                    {
                        bot.Drain<S.MagicLeveled>(); bot.Drain<S.Chat>();
                        bot.Send(new C.ZZZZZZZSkillUpgrade { MagicIndex = suMagic.Index, GameGold = gameGold });
                        S.MagicLeveled? up = null; S.Chat? said = null;
                        try { said = await bot.WaitAsync<S.Chat>(c => c.Type == MessageType.System || c.Type == MessageType.Hint, TimeSpan.FromSeconds(3)); } catch (TimeoutException) { }
                        try { up = await bot.WaitAsync<S.MagicLeveled>(m => m.InfoIndex == suMagic.Index, TimeSpan.FromMilliseconds(500)); } catch (TimeoutException) { }
                        return (up, said?.Text ?? "");
                    }
                    var offInfo = await Talk();
                    var offTry = await Upgrade(false);
                    Check(offInfo != null && !offInfo.Enabled && offInfo.Gold.Count == 4 && offInfo.Item1 == "Dark Banya Gem Stone" && offTry.Up == null && offTry.Said.Contains("不开放"),
                        $"talking to the tutor sends the prices (up to the top skill level, 4) with the window; while it is off nothing goes up ({offTry.Said})");

                    await suPut(suBody(true, new List<string>()));
                    var price = suLevels[3];
                    long goldPrice = price.GetProperty("gold").GetInt64();
                    int m1 = price.GetProperty("item1").GetInt32(), m2 = price.GetProperty("item2").GetInt32(), ggPrice = price.GetProperty("gameGold").GetInt32();
                    await SetWallet(goldCur, goldPrice - 1);
                    await Talk();
                    var poor = await Upgrade(false);
                    await SetWallet(goldCur, goldPrice + 100);
                    var noStones = await Upgrade(false);
                    await Post($"api/players/{meIdx}/give", new { item = "Dark Banya Gem Stone", count = m1 });
                    await Post($"api/players/{meIdx}/give", new { item = "Runed Emblem", count = m2 });
                    await Task.Delay(300);
                    var paid = await Upgrade(false);
                    long goldLeft = await Wallet(goldCur);
                    var bagAfter = (await ItemCall(HttpMethod.Get, $"api/characters/{meIdx}")).Body.GetProperty("inventory").EnumerateArray().ToList();
                    bool stonesGone = !bagAfter.Any(i => i.GetProperty("name").GetString() is "Dark Banya Gem Stone" or "Runed Emblem");
                    Check(poor.Up == null && poor.Said.Contains("金币不够") && noStones.Up == null && noStones.Said.Contains("不够")
                          && paid.Up != null && paid.Up.Level == 4 && goldLeft == 100 && stonesGone,
                        $"gold way: short of gold or materials is refused; with {goldPrice:#,##0} gold, {m1} 夜明珠 and {m2} 震天魔印 the skill goes 3 → 4 and they are taken ({poor.Said} / {noStones.Said} / {paid.Said}, gold left {goldLeft})");
                    var top = await Upgrade(true);
                    Check(top.Up == null && top.Said.Contains("最高等级"), $"at the top skill level nothing more ({top.Said})");

                    await SetSkill(3);
                    await suPut(suBody(true, new List<string> { suMagic.Magic.ToString() }));
                    var advInfo = await Talk();
                    await SetWallet(goldCur, goldPrice * 2);
                    var advGold = await Upgrade(false);
                    await SetWallet(gameGoldCur, ggPrice - 1);
                    var advPoor = await Upgrade(true);
                    await SetWallet(gameGoldCur, ggPrice);
                    var advPaid = await Upgrade(true);
                    long ggLeft = await Wallet(gameGoldCur);
                    Check(advInfo != null && advInfo.Advanced.Contains(suMagic.Magic) && advGold.Up == null && advGold.Said.Contains("只能用元宝")
                          && advPoor.Up == null && advPoor.Said.Contains("元宝不够") && advPaid.Up != null && advPaid.Up.Level == 4 && ggLeft == 0,
                        $"an advanced skill: gold is refused, {ggPrice} game gold raises it ({advGold.Said} / {advPoor.Said} / {advPaid.Said})");

                    // Away from the tutor nothing happens.
                    await SetSkill(3);
                    await SetWallet(gameGoldCur, ggPrice);
                    await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { town = true });
                    await Task.Delay(300);
                    bot.Send(new C.NPCClose());
                    await Task.Delay(200);
                    var away = await Upgrade(true);
                    Check(away.Up == null && await Wallet(gameGoldCur) == ggPrice, "away from the tutor the request does nothing");
                }
                await SetSkill(0);
                await SetWallet(goldCur, goldHad);
                await SetWallet(gameGoldCur, gameGoldHad);
                bot.Send(new C.ZZClientDataVersion { DataVersion = "" });
            }
            await suPut(suBody(false, new List<string>()));
            var again = await ItemCall(HttpMethod.Post, "api/packs/skill-tutor/install", new { });
            Check(again.Status == HttpStatusCode.OK && again.Body.GetProperty("installed").GetInt32() == 0, "installing the skill tutor pack again adds nothing");
            Check((await http.GetStringAsync("app.html")).Contains("js/pages/skillupgrade.js"), "the skill tutor page is loaded by app.html");

            // 商城 (user 2026-12-29): a shop row added in the editor and saved is sold at once, without a world restart.
            {
                var shopItem = Globals.ItemInfoList.Binding.First(i => i.ItemName == "Dark Banya Gem Stone");
                var shopNew = await ItemCall(HttpMethod.Post, "api/db/StoreInfo", new { values = new Dictionary<string, object> { ["Item"] = shopItem.Index, ["Price"] = 3, ["Available"] = true, ["Filter"] = "Test" } });
                int shopRow = shopNew.Status == HttpStatusCode.OK ? shopNew.Body.GetProperty("row").GetProperty("index").GetInt32() : -1;
                var shopSave = await ItemCall(HttpMethod.Post, "api/db/save");
                string shopRestart = shopSave.Status == HttpStatusCode.OK ? shopSave.Body.GetProperty("hot").GetProperty("restart").ToString() : shopSave.Body.ToString();
                int ggCur = Globals.CurrencyInfoList.Binding.First(c => c.Type == CurrencyType.GameGold).Index;
                await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/currency", new { currency = ggCur.ToString(), set = 10 });
                await Task.Delay(300);
                bot.Drain<S.ItemsGained>();
                bot.Send(new C.MarketPlaceStoreBuy { Index = shopRow, Count = 1 });
                S.ItemsGained? shopGot = null;
                try { shopGot = await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == shopItem.Index), TimeSpan.FromSeconds(4)); } catch (TimeoutException) { }
                Check(shopNew.Status == HttpStatusCode.OK && shopSave.Status == HttpStatusCode.OK && !shopRestart.Contains("StoreInfo") && shopGot != null,
                    $"a shop row added in the editor is sold as soon as it is saved, no restart ({shopRestart})");
                await ItemCall(HttpMethod.Put, $"api/db/StoreInfo/{shopRow}", new { values = new Dictionary<string, object> { ["Available"] = false } });
                await ItemCall(HttpMethod.Post, "api/db/save");
            }
            await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { town = true });
        }

        // A quest the bot takes in the game: find a quest without requirements, stand next to its NPC, talk, accept.
        static int? Ref(JsonElement row, string name) => row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v.GetProperty("index").GetInt32() : null;
        int questTaken = -1, questInfo = -1;
        var why = new Dictionary<string, int>();
        void Why(string k) => why[k] = why.GetValueOrDefault(k) + 1;
        foreach (var q in (await ItemCall(HttpMethod.Get, "api/db/QuestInfo?pageSize=500")).Body.GetProperty("items").EnumerateArray().Take(80))
        {
            if (Ref(q, "StartNPC") is not int npc || q.GetProperty("QuestType").GetString() == "Account") { Why("no start NPC / account"); continue; }
            var qd = (await ItemCall(HttpMethod.Get, $"api/db/QuestInfo/{q.GetProperty("index").GetInt32()}")).Body;
            // Every quest of the official data has requirements (level, an earlier quest...): try them, the game decides.
            if (why.GetValueOrDefault("accept not answered") >= 12) break;
            if (!qd.GetProperty("children").EnumerateArray().Any(c => c.GetProperty("name").GetString() == "Tasks" && c.GetProperty("count").GetInt32() > 0)) { Why("no tasks"); continue; }
            var npcRowQ = (await ItemCall(HttpMethod.Get, $"api/db/NPCInfo/{npc}")).Body;
            if (npcRowQ.GetProperty("children").EnumerateArray().Any(c => c.GetProperty("name").GetString() == "Requirements" && c.GetProperty("count").GetInt32() > 0)) { Why("NPC requirements"); continue; }
            var npcValues = npcRowQ.GetProperty("row");
            if (Ref(npcValues, "Region") is not int region) { Why("NPC without region"); continue; }
            var regionRow = (await ItemCall(HttpMethod.Get, $"api/db/MapRegion/{region}")).Body;
            if (Ref(regionRow.GetProperty("row"), "Map") is not int map) { Why("region without map"); continue; }
            string npcName = npcValues.GetProperty("NPCName").GetString() ?? "";
            await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { map = "#" + map });
            var live = (await ItemCall(HttpMethod.Get, $"api/mapview/{map}/live")).Body;
            var spot = live.TryGetProperty("npcs", out var npcs) ? npcs.EnumerateArray().FirstOrDefault(n => n.GetProperty("name").GetString() == npcName) : default;
            if (spot.ValueKind != JsonValueKind.Object) { Why("NPC not on the live map"); continue; }
            bot.Drain<S.ObjectNPC>();
            int nx = spot.GetProperty("x").GetInt32(), ny = spot.GetProperty("y").GetInt32();
            foreach (var (dx, dy) in new[] { (0, 2), (2, 0), (0, -2), (-2, 0), (1, 1), (2, 2), (-2, -2) })
                if ((await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { map = "#" + map, x = nx + dx, y = ny + dy })).Status == HttpStatusCode.OK) break;
            S.ObjectNPC? seenNpc = null;
            try { seenNpc = await bot.WaitAsync<S.ObjectNPC>(o => o.NPCIndex == npc, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
            if (seenNpc == null) { Why("bot did not see the NPC"); continue; }
            bot.Drain<S.QuestChanged>();
            bot.Send(new C.NPCCall { ObjectID = seenNpc.ObjectID });
            await Task.Delay(300);
            bot.Send(new C.QuestAccept { Index = q.GetProperty("index").GetInt32() });
            try
            {
                var got = await bot.WaitAsync<S.QuestChanged>(x => x.Quest.QuestIndex == q.GetProperty("index").GetInt32(), TimeSpan.FromSeconds(4));
                questTaken = got.Quest.Index; questInfo = got.Quest.QuestIndex;
                break;
            }
            catch (TimeoutException) { Why("accept not answered"); }
        }
        if (questTaken < 0) Console.WriteLine("  quest search: " + string.Join(", ", why.Select(w => $"{w.Key} {w.Value}")));
        await ItemCall(HttpMethod.Post, $"api/players/{meIdx}/teleport", new { town = true });
        Check(questTaken > 0, $"the bot takes a quest in the game (#{questInfo}) to test the quest actions");
        if (questTaken > 0)
        {
            var listedQ = (await ItemCall(HttpMethod.Get, $"api/characters/{meIdx}/progress")).Body.GetProperty("quests").EnumerateArray().FirstOrDefault(q => q.GetProperty("index").GetInt32() == questTaken);
            Check(listedQ.ValueKind == JsonValueKind.Object && !listedQ.GetProperty("completed").GetBoolean() && listedQ.GetProperty("tasks").GetArrayLength() > 0, "progress lists the quest with its objectives");
            bot.Drain<S.QuestChanged>();
            var fin = await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/quests/{questTaken}/finish-tasks");
            var finPacket = await bot.WaitAsync<S.QuestChanged>(x => x.Quest.Index == questTaken, TimeSpan.FromSeconds(5));
            Check(fin.Status == HttpStatusCode.OK && fin.Body.GetProperty("ready").GetBoolean() && finPacket.Quest.Tasks.Count > 0 && !finPacket.Quest.Completed,
                "finish objectives: ready to hand in, the client gets the progress");
            var comp = await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/quests/{questTaken}/complete");
            var compPacket = await bot.WaitAsync<S.QuestChanged>(x => x.Quest.Index == questTaken, TimeSpan.FromSeconds(5));
            Check(comp.Status == HttpStatusCode.OK && comp.Body.GetProperty("completed").GetBoolean() && compPacket.Quest.Completed, "mark completed: the client shows it completed");
            Check((await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/quests/{questTaken}/complete")).Status == HttpStatusCode.Conflict, "completing it again is refused");
            bot.Drain<S.QuestCancelled>();
            var rmQ = await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/quests/{questTaken}/remove");
            var cancelled = await bot.WaitAsync<S.QuestCancelled>(x => x.Index == questTaken, TimeSpan.FromSeconds(5));
            var afterQ = (await ItemCall(HttpMethod.Get, $"api/characters/{meIdx}/progress")).Body.GetProperty("quests").EnumerateArray();
            Check(rmQ.Status == HttpStatusCode.NoContent && cancelled != null && !afterQ.Any(q => q.GetProperty("index").GetInt32() == questTaken), "remove: gone, the client drops it");
        }
        Check((await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/quests/99999999/remove")).Status == HttpStatusCode.NotFound, "an unknown quest is 404");

        // Discipline on the online bot: level and experience, the client is told.
        var levels = pg.Body.GetProperty("discipline").GetProperty("levels").EnumerateArray().Select(x => x.GetInt32()).ToList();
        if (levels.Count > 0)
        {
            bot.Drain<S.DisciplineUpdate>();
            var ds = await ItemCall(HttpMethod.Put, $"api/characters/{meIdx}/discipline", new { level = levels[0], experience = 123 });
            var dsPacket = await bot.WaitAsync<S.DisciplineUpdate>(x => x.Discipline != null, TimeSpan.FromSeconds(5));
            Check(ds.Status == HttpStatusCode.OK && ds.Body.GetProperty("level").GetInt32() == levels[0] && dsPacket.Discipline.Level == levels[0] && dsPacket.Discipline.Experience == 123,
                $"discipline set to level {levels[0]}, experience 123: the client gets it");
            Check((await ItemCall(HttpMethod.Put, $"api/characters/{meIdx}/discipline", new { level = 9999 })).Status == HttpStatusCode.BadRequest
                  && (await ItemCall(HttpMethod.Put, $"api/characters/{meIdx}/discipline", new { experience = -1 })).Status == HttpStatusCode.BadRequest
                  && (await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/discipline/remove")).Status == HttpStatusCode.Conflict,
                "discipline: unknown level and negative experience are refused; removing it from a logged-in character too (its skills)");
            var dsMate = await ItemCall(HttpMethod.Put, $"api/characters/{mate}/discipline", new { level = levels[0] });
            Check(dsMate.Status == HttpStatusCode.OK && (await ItemCall(HttpMethod.Post, $"api/characters/{mate}/discipline/remove")).Status == HttpStatusCode.NoContent
                  && (await ItemCall(HttpMethod.Get, $"api/characters/{mate}/progress")).Body.GetProperty("discipline").GetProperty("level").GetInt32() == 0,
                "an offline character's discipline is set and removed");
        }
        else Console.WriteLine("  skip discipline checks: no discipline levels in this data");

        // Friends and blocks the bot adds in the game; the web removes them and the client is told.
        bot.Drain<S.FriendAdd>(); bot.Drain<S.BlockAdd>();
        bot.Send(new C.FriendAdd { Name = MateCharacter });
        bot.Send(new C.BlockAdd { Name = MateCharacter });
        S.FriendAdd? fa = null; S.BlockAdd? ba = null;
        try { fa = await bot.WaitAsync<S.FriendAdd>(timeout: TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
        try { ba = await bot.WaitAsync<S.BlockAdd>(timeout: TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
        Check(fa != null && ba != null, "the bot adds the mate as a friend and blocks him in the game");
        var pg2 = (await ItemCall(HttpMethod.Get, $"api/characters/{meIdx}/progress")).Body;
        var fRow = pg2.GetProperty("friends").EnumerateArray().FirstOrDefault(f => f.GetProperty("name").GetString() == MateCharacter);
        var bRow = pg2.GetProperty("blocks").EnumerateArray().FirstOrDefault(b => b.GetProperty("name").GetString() == MateCharacter);
        var matePg = (await ItemCall(HttpMethod.Get, $"api/characters/{mate}/progress")).Body;
        Check(fRow.ValueKind == JsonValueKind.Object && bRow.ValueKind == JsonValueKind.Object
              && matePg.GetProperty("friendedBy").EnumerateArray().Any(f => f.GetProperty("name").GetString() == GameCharacter) && matePg.GetProperty("blockedBy").GetInt32() >= 1,
            "progress lists the friend and the block; the mate's page shows who friended and blocked him");
        if (fRow.ValueKind == JsonValueKind.Object && bRow.ValueKind == JsonValueKind.Object)
        {
            bot.Drain<S.FriendRemove>(); bot.Drain<S.BlockRemove>();
            var rf = await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/friends/{fRow.GetProperty("index").GetInt32()}/remove");
            var rb = await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/blocks/{bRow.GetProperty("index").GetInt32()}/remove");
            var frp = await bot.WaitAsync<S.FriendRemove>(timeout: TimeSpan.FromSeconds(5));
            var brp = await bot.WaitAsync<S.BlockRemove>(timeout: TimeSpan.FromSeconds(5));
            var pg3 = (await ItemCall(HttpMethod.Get, $"api/characters/{meIdx}/progress")).Body;
            Check(rf.Status == HttpStatusCode.NoContent && rb.Status == HttpStatusCode.NoContent && frp.Index == fRow.GetProperty("index").GetInt32() && brp.Index == bRow.GetProperty("index").GetInt32()
                  && pg3.GetProperty("friends").GetArrayLength() == 0 && pg3.GetProperty("blocks").GetArrayLength() == 0,
                "remove the friend and the block: gone, the client is told");
        }
        Check((await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/friends/99999999/remove")).Status == HttpStatusCode.NotFound
              && (await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/blocks/99999999/remove")).Status == HttpStatusCode.NotFound
              && (await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/milestones/99999999/remove")).Status == HttpStatusCode.NotFound
              && (await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/refines/99999999/finish")).Status == HttpStatusCode.NotFound
              && (await ItemCall(HttpMethod.Post, $"api/characters/{meIdx}/refines/99999999/return")).Status == HttpStatusCode.NotFound,
            "unknown friends, blocks, milestones and refines are 404");
    }

    // P5-10 instances: every instance type is listed; closing a copy that is not running is 404.
    if (Part("D"))
    {
        var ins = await ItemCall(HttpMethod.Get, "api/instances");
        var insItems = ins.Body.GetProperty("items").EnumerateArray().ToList();
        Check(ins.Status == HttpStatusCode.OK && insItems.All(i => i.TryGetProperty("running", out _) && i.TryGetProperty("userCooldowns", out _)), $"instances: {insItems.Count} instance types listed with running copies and cooldowns");
        if (insItems.Count > 0)
        {
            int ii = insItems[0].GetProperty("index").GetInt32();
            Check((await ItemCall(HttpMethod.Post, $"api/instances/{ii}/200/close")).Status == HttpStatusCode.NotFound
                  && (await ItemCall(HttpMethod.Post, "api/instances/99999999/0/close")).Status == HttpStatusCode.NotFound
                  && (await ItemCall(HttpMethod.Post, $"api/instances/{ii}/cooldowns/clear")).Status == HttpStatusCode.OK,
                "closing a copy that is not running (or an unknown instance) is 404; cooldowns can be cleared");
        }
    }

    // P5-11 events: definitions and progress; advance a world event, reset.
    if (Part("D"))
    {
        var ev = await ItemCall(HttpMethod.Get, "api/events");
        var worldEv = ev.Body.GetProperty("world").EnumerateArray().ToList();
        Check(ev.Status == HttpStatusCode.OK && ev.Body.TryGetProperty("player", out _) && ev.Body.TryGetProperty("monster", out _),
            $"events: {worldEv.Count} world, {ev.Body.GetProperty("player").GetArrayLength()} player, {ev.Body.GetProperty("monster").GetArrayLength()} monster events listed");
        var we = worldEv.FirstOrDefault(e => e.GetProperty("maxValue").GetInt32() >= 2);
        if (we.ValueKind == JsonValueKind.Object)
        {
            int wi = we.GetProperty("index").GetInt32();
            await ItemCall(HttpMethod.Post, "api/events/reset", new { kind = "world", @event = wi });
            var adv = await ItemCall(HttpMethod.Post, $"api/events/world/{wi}/advance", new { amount = 1 });
            Check(adv.Status == HttpStatusCode.OK && adv.Body.GetProperty("value").GetInt32() == 1, "advance a world event by 1");
            var rs = await ItemCall(HttpMethod.Post, "api/events/reset", new { kind = "world", @event = wi });
            var after = (await ItemCall(HttpMethod.Get, "api/events")).Body.GetProperty("world").EnumerateArray().First(e => e.GetProperty("index").GetInt32() == wi);
            Check(rs.Status == HttpStatusCode.OK && after.GetProperty("value").GetInt32() == 0, "reset its progress to 0");
        }
        else Console.WriteLine("  skip world event advance: no world event with a max of 2 or more in this data");
        Check((await ItemCall(HttpMethod.Post, "api/events/world/99999999/advance", new { amount = 1 })).Status == HttpStatusCode.NotFound
              && (await ItemCall(HttpMethod.Post, "api/events/monster/99999999/advance", new { amount = 1, player = "x" })).Status == HttpStatusCode.NotFound
              && (await ItemCall(HttpMethod.Post, "api/events/nope/1/advance", new { amount = 1 })).Status == HttpStatusCode.BadRequest
              && (worldEv.Count == 0 || (await ItemCall(HttpMethod.Post, $"api/events/world/{worldEv[0].GetProperty("index").GetInt32()}/advance", new { amount = -1 })).Status == HttpStatusCode.BadRequest)
              && (await ItemCall(HttpMethod.Post, "api/events/reset", new { kind = "nope", @event = 1 })).Status == HttpStatusCode.BadRequest,
            "unknown events are 404; unknown kinds 400");
    }

    // P5-8 rankings: the game's order, class and online filters.
    if (Part("D"))
    {
        var rkAll = await ReadJson(await Get(http, "api/rankings", token));
        var rkRows = rkAll.GetProperty("items").EnumerateArray().ToList();
        var rkMe = rkRows.FirstOrDefault(r => r.GetProperty("name").GetString() == GameCharacter);
        bool rkOrdered = rkRows.Zip(rkRows.Skip(1)).All(p => p.First.GetProperty("level").GetInt32() >= p.Second.GetProperty("level").GetInt32() && p.First.GetProperty("rank").GetInt32() < p.Second.GetProperty("rank").GetInt32());
        Check(rkMe.ValueKind == JsonValueKind.Object && rkMe.GetProperty("online").GetBoolean() && rkOrdered && rkAll.GetProperty("total").GetInt32() >= 2,
            $"rankings list every character by level ({rkAll.GetProperty("total").GetInt32()}), the bot online");
        string rkMy = rkMe.ValueKind == JsonValueKind.Object ? rkMe.GetProperty("class").GetString()! : "Warrior";
        var rkClass = await ReadJson(await Get(http, "api/rankings?class=" + rkMy, token));
        var rkOnline = await ReadJson(await Get(http, "api/rankings?online=true", token));
        Check(rkClass.GetProperty("items").EnumerateArray().All(r => r.GetProperty("class").GetString() == rkMy)
              && rkOnline.GetProperty("items").EnumerateArray().All(r => r.GetProperty("online").GetBoolean()) && rkOnline.GetProperty("total").GetInt32() >= 1
              && (await Get(http, "api/rankings?class=Dragon", token)).StatusCode == HttpStatusCode.BadRequest,
            "rankings by class and online only; an unknown class is refused");
    }

    // The old manager's editable character / account fields (audit gap in P1-21).
    if (Part("D"))
    {
        var mateRow = (await ReadJson(await Get(http, "api/characters?q=" + MateCharacter, token))).GetProperty("items")[0];
        int mc = mateRow.GetProperty("index").GetInt32();
        async Task<(HttpStatusCode Status, JsonElement Body)> PutJ(string path, object body)
        {
            var r = await ItemCall(HttpMethod.Put, path, body);
            return (r.Status, r.Body);
        }
        var prof = await PutJ($"api/characters/{mc}/profile", new { gender = "Female", hairType = 3, hairColour = "#AA3300", caption = "Tester", experience = 1234 });
        Check(prof.Status == HttpStatusCode.OK && prof.Body.GetProperty("gender").GetString() == "Female" && prof.Body.GetProperty("hairType").GetInt32() == 3
              && prof.Body.GetProperty("caption").GetString() == "Tester" && prof.Body.GetProperty("experience").GetDecimal() == 1234, "offline character: gender, hair, caption and experience edited");
        int botChar = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0].GetProperty("index").GetInt32();
        // A class change keeps the character playable: the old class's skills go (gear that does not fit is refused).
        string mateClass = (await ItemCall(HttpMethod.Get, $"api/characters/{mc}")).Body.GetProperty("character").GetProperty("class").GetString();
        string otherClass = mateClass == "Wizard" ? "Taoist" : "Wizard";
        var clsChange = await PutJ($"api/characters/{mc}/profile", new { @class = otherClass });
        var mateMagics = (await ItemCall(HttpMethod.Get, $"api/characters/{mc}")).Body.GetProperty("magics").EnumerateArray().Select(m => m.GetProperty("magic").GetString()).ToList();
        var magicLookup = (await ItemCall(HttpMethod.Get, "api/lookup/magics?q=")).Body.EnumerateArray().ToList();
        bool allFit = mateMagics.All(mm => magicLookup.Where(x => x.GetProperty("magic").GetString() == mm).All(x => x.GetProperty("class").GetString() == "None" || x.GetProperty("class").GetString().Contains(otherClass) || x.GetProperty("class").GetString() == "All"));
        var clsBack = await PutJ($"api/characters/{mc}/profile", new { @class = mateClass });
        Check((clsChange.Status == HttpStatusCode.OK && allFit && clsBack.Status == HttpStatusCode.OK) || (clsChange.Status == HttpStatusCode.Conflict && clsChange.Body.GetProperty("error").GetString() == "gear_misfit"),
            $"class change {mateClass} -> {otherClass} -> back: no skill of another class stays ({mateMagics.Count} skills) or worn gear blocks it ({clsChange.Status})");
        Check((await PutJ($"api/characters/{mc}/profile", new { hairType = 40 })).Status == HttpStatusCode.BadRequest
              && (await PutJ($"api/characters/{mc}/profile", new { @class = "Dragon" })).Status == HttpStatusCode.BadRequest
              && (await PutJ($"api/characters/{mc}/profile", new { caption = "bad caption!" })).Status == HttpStatusCode.BadRequest
              && (await PutJ($"api/characters/{mc}/profile", new { })).Status == HttpStatusCode.BadRequest
              && (await PutJ($"api/characters/{botChar}/profile", new { caption = "Online" })).Status == HttpStatusCode.Conflict,
            "character profile refuses a hair type the class lacks, unknown classes, bad captions, empty edits and online characters");
        var mateAcc = (await ReadJson(await Get(http, "api/accounts?q=" + MateEmail, token))).GetProperty("items")[0].GetProperty("index").GetInt32();
        var offlineWatch = System.Diagnostics.Stopwatch.StartNew();
        bool mateOffline = await WaitUntil(async () => !(await ReadJson(await Get(http, $"api/accounts/{mateAcc}", token))).GetProperty("account").GetProperty("online").GetBoolean(), TimeSpan.FromSeconds(10));
        Check(mateOffline, $"the mate account (its bot disconnected long ago) shows offline (after {offlineWatch.ElapsedMilliseconds} ms)");
        var ap = await PutJ($"api/accounts/{mateAcc}/profile", new { realName = "Mate Tester", birthDate = "1990-05-06T00:00:00", referral = GameEmail, email = "mate2@test.local" });
        Check(ap.Status == HttpStatusCode.OK && ap.Body.GetProperty("email").GetString() == "mate2@test.local" && ap.Body.GetProperty("referral").GetString()!.Equals(GameEmail, StringComparison.OrdinalIgnoreCase)
              && ap.Body.GetProperty("realName").GetString() == "Mate Tester", $"offline account: e-mail, real name, birth date and referral edited ({ap.Status} {ap.Body})");
        int botAcc = (await ReadJson(await Get(http, "api/accounts?q=" + GameEmail, token))).GetProperty("items")[0].GetProperty("index").GetInt32();
        Check((await PutJ($"api/accounts/{mateAcc}/profile", new { email = GameEmail })).Status == HttpStatusCode.Conflict
              && (await PutJ($"api/accounts/{botAcc}/profile", new { email = "botnew@test.local" })).Status == HttpStatusCode.Conflict
              && (await PutJ($"api/accounts/{mateAcc}/profile", new { email = "not an email" })).Status == HttpStatusCode.BadRequest
              && (await PutJ($"api/accounts/{mateAcc}/profile", new { referral = "mate2@test.local" })).Status == HttpStatusCode.BadRequest,
            "account profile refuses a taken e-mail, changing a logged-in account's e-mail, bad e-mails and self-referral");
        await PutJ($"api/accounts/{mateAcc}/profile", new { email = MateEmail, referral = "" });
    }

    // P5-2 castles: owner, siege start / end, release (official data has castles).
    if (Part("D"))
    {
        var castles = (await ReadJson(await Get(http, "api/castles", token))).EnumerateArray().ToList();
        if (castles.Count == 0) Console.WriteLine("  skip castle checks: no castles in this data");
        else
        {
            int ci = castles[0].GetProperty("index").GetInt32();
            string cname = castles[0].GetProperty("name").GetString()!;
            var cg = await Post("api/guilds", new { name = "CastleGuild", leader = MateCharacter });
            int cgi = cg.Body.GetProperty("index").GetInt32();
            bot.Drain<S.GuildCastleInfo>();
            var own = await Post($"api/castles/{ci}/owner", new { guild = cgi });
            var ownPkt = await bot.WaitAsync<S.GuildCastleInfo>(p => p.Index == ci, TimeSpan.FromSeconds(5));
            var row = (await ReadJson(await Get(http, "api/castles", token))).EnumerateArray().First(c => c.GetProperty("index").GetInt32() == ci);
            Check(own.Status == HttpStatusCode.OK && ownPkt.Owner == "CastleGuild" && row.GetProperty("owner").GetProperty("name").GetString() == "CastleGuild",
                $"castle owner: {cname} goes to CastleGuild and online players are told");
            var other = await Post("api/guilds", new { name = "OtherGuild", leader = GameCharacter });
            var own2 = await Post($"api/castles/{ci}/owner", new { guild = other.Body.GetProperty("index").GetInt32() });
            var list2 = (await ReadJson(await Get(http, "api/guilds?q=Guild", token))).GetProperty("items").EnumerateArray().ToList();
            Check(own2.Status == HttpStatusCode.OK && list2.Count(g => g.GetProperty("castle").ValueKind == JsonValueKind.String && g.GetProperty("castle").GetString() == cname) == 1,
                "a new owner replaces the old one (never two owners)");
            bot.Drain<S.GuildConquestStarted>();
            var siege = await Post($"api/castles/{ci}/start", new { });
            var started = await bot.WaitAsync<S.GuildConquestStarted>(p => p.Index == ci, TimeSpan.FromSeconds(10));
            Check(siege.Status == HttpStatusCode.OK && siege.Body.GetProperty("atWar").GetBoolean() && started != null, "start a siege now: it runs and players are told");
            Check((await Post($"api/castles/{ci}/start", new { })).Status == HttpStatusCode.Conflict
                  && (await Post($"api/castles/{ci}/owner", new { guild = cgi })).Status == HttpStatusCode.Conflict
                  && (await Post($"api/guilds/{other.Body.GetProperty("index").GetInt32()}/disband", new { })).Status == HttpStatusCode.Conflict,
                "during a siege: no second start, no owner change, no disbanding a guild in it");
            bot.Drain<S.GuildConquestFinished>();
            var end = await Post($"api/castles/{ci}/end", new { });
            var ended = await bot.WaitAsync<S.GuildConquestFinished>(p => p.Index == ci, TimeSpan.FromSeconds(10));
            Check(end.Status == HttpStatusCode.OK && !end.Body.GetProperty("atWar").GetBoolean() && ended != null
                  && (await Post($"api/castles/{ci}/end", new { })).Status == HttpStatusCode.Conflict, "end the siege now; ending again is refused");
            var release = await Post($"api/castles/{ci}/owner", new { guild = (int?)null });
            Check(release.Status == HttpStatusCode.OK && release.Body.GetProperty("owner").ValueKind == JsonValueKind.Null, "release the castle: no owner");
            // How guilds sign up (Server.ini [Conquest], set on the castles page): fixed siege days, days the item can be
            // handed in. The bot leads OtherGuild, which now holds no castle and has not signed up.
            {
                int Day(DayOfWeek d) => d == DayOfWeek.Sunday ? 7 : (int)d;
                async Task<(HttpStatusCode Status, JsonElement Body)> PutJ(string path, object body) { var r = await ItemCall(HttpMethod.Put, path, body); return (r.Status, r.Body); }
                int closed = Day(DateTime.Now.AddDays(3).DayOfWeek); // far from today in any time zone
                var bad = await PutJ("api/config", new { values = new Dictionary<string, object> { ["ConquestWarDays"] = "8" } });
                var bad2 = await PutJ("api/config", new { values = new Dictionary<string, object> { ["ConquestLeadDays"] = -1 } });
                var set = await PutJ("api/config", new { values = new Dictionary<string, object> { ["ConquestRegisterDays"] = closed.ToString(), ["ConquestWarDays"] = "6,7" } });
                Check(bad.Status == HttpStatusCode.BadRequest && bad2.Status == HttpStatusCode.BadRequest && set.Status == HttpStatusCode.OK,
                    $"siege sign-up settings: bad days and negative lead refused, days saved ({bad.Status} {bad2.Status} {set.Status})");
                bot.Drain<S.Chat>();
                bot.Send(new C.GuildRequestConquest { Index = ci });
                var refused = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("今天不能") || c.Text.Contains("cannot be submitted today"), TimeSpan.FromSeconds(5));
                var rowAfter = (await ReadJson(await Get(http, "api/castles", token))).EnumerateArray().First(c => c.GetProperty("index").GetInt32() == ci);
                Check(refused != null && rowAfter.GetProperty("registrations").GetArrayLength() == 0,
                    $"on a day sign-ups are closed the NPC refuses and says which days are open; nothing is registered ({refused?.Text})");
                await PutJ("api/config", new { values = new Dictionary<string, object> { ["ConquestRegisterDays"] = "", ["ConquestWarDays"] = "", ["ConquestLeadDays"] = 2 } });
            }
            await Post($"api/guilds/{cgi}/disband", new { });
            await Post($"api/guilds/{other.Body.GetProperty("index").GetInt32()}/disband", new { });
        }
    }
    // The monsters of a map (map page, 地图刷怪): its spawn rate, its spawn rows with a count range, spawning some once.
    if (Part("D"))
    {
        int spawnMap = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0].GetProperty("mapIndex").GetInt32();
        var ms = await ItemCall(HttpMethod.Get, $"api/mapspawns/{spawnMap}");
        Check(ms.Status == HttpStatusCode.OK && ms.Body.GetProperty("percent").GetInt32() == 100 && ms.Body.GetProperty("rows").ValueKind == JsonValueKind.Array,
            $"map monsters: the bot's map lists its spawn rows and areas, rate 100% ({ms.Status})");
        var pct = await ItemCall(HttpMethod.Put, $"api/mapspawns/{spawnMap}", new { percent = 300 });
        var badPct = await ItemCall(HttpMethod.Put, $"api/mapspawns/{spawnMap}", new { percent = 5000 });
        Check(pct.Status == HttpStatusCode.OK && pct.Body.GetProperty("percent").GetInt32() == 300 && badPct.Status == HttpStatusCode.BadRequest
              && (await ItemCall(HttpMethod.Get, $"api/mapspawns/{spawnMap}")).Body.GetProperty("percent").GetInt32() == 300,
            "map monsters: the map's spawn rate is saved (300%); 5000% refused");
        await ItemCall(HttpMethod.Put, $"api/mapspawns/{spawnMap}", new { percent = 100 });

        var chicken = (await ReadJson(await Get(http, "api/db/MonsterInfo/lookup?q=Chicken", token))).EnumerateArray().FirstOrDefault();
        if (chicken.ValueKind != JsonValueKind.Object) Console.WriteLine("  skip map monster spawning: no Chicken in this data");
        else
        {
            int chickenIdx = chicken.GetProperty("index").GetInt32();
            async Task<int> Chickens(int? spawn = null) => (await ItemCall(HttpMethod.Get, $"api/mapview/{spawnMap}/live")).Body.GetProperty("monsters").EnumerateArray()
                .Count(x => x.GetProperty("name").GetString() == "Chicken" && (spawn == null || (x.GetProperty("spawn").ValueKind == JsonValueKind.Number && x.GetProperty("spawn").GetInt32() == spawn)));
            int before = await Chickens();
            var once = await ItemCall(HttpMethod.Post, $"api/mapspawns/{spawnMap}/spawn", new { monster = chickenIdx, count = 3 });
            Check(once.Status == HttpStatusCode.OK && once.Body.GetProperty("made").GetInt32() == 3 && await Chickens() == before + 3,
                $"map monsters: three chickens spawned once anywhere on the map ({before} → {await Chickens()})");
            Check((await ItemCall(HttpMethod.Post, $"api/mapspawns/{spawnMap}/spawn", new { monster = chickenIdx, count = 0 })).Status == HttpStatusCode.BadRequest
                  && (await ItemCall(HttpMethod.Post, $"api/mapspawns/{spawnMap}/spawn", new { monster = 999999, count = 1 })).Status == HttpStatusCode.NotFound,
                "map monsters: no count or an unknown monster refused");

            var regions = ms.Body.GetProperty("regions").EnumerateArray().Where(r => r.GetProperty("size").GetInt32() >= 20).ToList();
            if (regions.Count == 0) Console.WriteLine("  skip map spawn rows: the bot's map has no area");
            else
            {
                int region = regions[0].GetProperty("index").GetInt32();
                var added = await ItemCall(HttpMethod.Post, $"api/mapspawns/{spawnMap}/rows", new { monster = chickenIdx, region, count = 2, countMax = 4, delay = 1 });
                int row = added.Status == HttpStatusCode.OK ? added.Body.GetProperty("row").GetInt32() : -1;
                int alive = 0;
                bool spawned = row > 0 && await WaitUntil(async () => (alive = await Chickens(row)) >= 2, TimeSpan.FromSeconds(10));
                var listed = (await ItemCall(HttpMethod.Get, $"api/mapspawns/{spawnMap}")).Body.GetProperty("rows").EnumerateArray().FirstOrDefault(r => r.GetProperty("index").GetInt32() == row);
                Check(spawned && alive <= 4 && listed.ValueKind == JsonValueKind.Object && listed.GetProperty("count").GetInt32() == 2 && listed.GetProperty("countMax").GetInt32() == 4,
                    $"map monsters: a new spawn row (chickens, 2 to 4) is saved and spawns at once in the game ({added.Status}, {alive} alive)");
                Check((await ItemCall(HttpMethod.Post, $"api/mapspawns/{spawnMap}/rows", new { monster = chickenIdx, region, count = 5, countMax = 3 })).Status == HttpStatusCode.BadRequest
                      && (await ItemCall(HttpMethod.Post, $"api/mapspawns/{spawnMap}/rows", new { monster = chickenIdx, count = 1 })).Status == HttpStatusCode.BadRequest,
                    "map monsters: most below least, or a new row without an area, refused");
                var stop = await ItemCall(HttpMethod.Put, $"api/mapspawns/{spawnMap}/rows/{row}", new { count = 0, countMax = 0 });
                var stopped = (await ItemCall(HttpMethod.Get, $"api/mapspawns/{spawnMap}")).Body.GetProperty("rows").EnumerateArray().First(r => r.GetProperty("index").GetInt32() == row);
                Check(stop.Status == HttpStatusCode.OK && stopped.GetProperty("count").GetInt32() == 0 && stopped.GetProperty("countMax").GetInt32() == 0,
                    "map monsters: stopping a spawn row sets it to none");
            }
        }
    }
    {
        // The spawn numbers (MapSpawns), as the spawns use them.
        string file = Path.Combine(Path.GetTempPath(), "MapSpawns-" + Guid.NewGuid().ToString("N") + ".json");
        Server.Envir.MapSpawns.FilePath = file; Server.Envir.MapSpawns.Reload();
        int savedPct = Server.Envir.Config.MonsterSpawnPercent; bool savedBoss = Server.Envir.Config.MonsterSpawnPercentBosses;
        Server.Envir.Config.MonsterSpawnPercent = 100; Server.Envir.Config.MonsterSpawnPercentBosses = false;
        bool asSet = Server.Envir.MapSpawns.Target(10, false, 1M, 7) == 10 && Server.Envir.MapSpawns.Target(10, false, 1.5M, 7) == 15;
        Server.Envir.Config.MonsterSpawnPercent = 200;
        Server.Envir.MapSpawns.SetMapPercent(7, 150);
        bool rated = Server.Envir.MapSpawns.Target(10, false, 1M, 7) == 30 && Server.Envir.MapSpawns.Target(10, false, 1M, 8) == 20 && Server.Envir.MapSpawns.Target(10, true, 1M, 7) == 10;
        Server.Envir.Config.MonsterSpawnPercentBosses = true;
        bool bosses = Server.Envir.MapSpawns.Target(1, true, 1M, 7) == 3;
        Server.Envir.MapSpawns.SetMapPercent(7, 0);
        bool none = Server.Envir.MapSpawns.Target(10, false, 1M, 7) == 0;
        var seen = new HashSet<int>();
        bool plain = Server.Envir.MapSpawns.Roll(41, 2) == 2;
        Server.Envir.MapSpawns.SetCountMax(41, 4);
        for (int i = 0; i < 300; i++) seen.Add(Server.Envir.MapSpawns.Roll(41, 2));
        Server.Envir.MapSpawns.Reload();
        bool kept = Server.Envir.MapSpawns.MapPercent(7) == 0 && Server.Envir.MapSpawns.CountMax(41, 2) == 4; // read back from the file
        Server.Envir.Config.MonsterSpawnPercent = savedPct; Server.Envir.Config.MonsterSpawnPercentBosses = savedBoss;
        File.Delete(file);
        Check(asSet && rated && bosses && none && plain && seen.SetEquals(new[] { 2, 3, 4 }) && kept,
            $"spawn numbers: as set at 100%; server × map rate (200% × 150% = 3×), bosses only when allowed; 0% = none; a range gives every count from least to most; kept in the file ({asSet} {rated} {bosses} {none} {plain} [{string.Join(",", seen.OrderBy(x => x))}] {kept})");
    }
    Check((await Post($"api/players/{idx}/message", new { text = new string('x', 201) })).Status == HttpStatusCode.BadRequest && (await Post("api/players/announce", new { text = "  " })).Status == HttpStatusCode.BadRequest, "empty or over-long text is rejected");
    Check((await Post("api/players/999999/message", new { text = "x" })).Status == HttpStatusCode.NotFound, "message to an offline character returns 404");

    // P9-7 find an item on the whole server, P9-9 bosses
    if (Part("D"))
    {
        var sword = (await ReadJson(await Get(http, "api/lookup/items?q=sword", token))).EnumerateArray().First(i => !i.GetProperty("currency").GetBoolean() && i.GetProperty("stack").GetInt32() == 1).GetProperty("name").GetString()!;
        List<JsonElement> plainSwords = new();
        // Given swords get random stats now and then: until there are two without.
        for (int i = 0; i < 40 && (i < 12 || plainSwords.Count(x => x.GetProperty("added").GetArrayLength() == 0) < 2); i++)
        {
            await Post($"api/players/{idx}/give", new { item = sword, count = 1 });
            if (i >= 11) plainSwords = await Swords();
        }
        async Task<JsonElement> Find(string query) => await ReadJson(await Get(http, "api/investigate/items?" + query, token));
        async Task<List<JsonElement>> Swords() => (await Find("q=" + Uri.EscapeDataString(sword))).GetProperty("items").EnumerateArray().Where(i => i.GetProperty("holder").GetProperty("characterIndex").ValueKind == JsonValueKind.Number && i.GetProperty("holder").GetProperty("characterIndex").GetInt32() == idx).ToList();
        Check(plainSwords.Count >= 2 && plainSwords.All(i => i.GetProperty("name").GetString() == sword && i.GetProperty("holder").GetProperty("place").GetString() is "bag" or "equipment"), $"finding an item shows who has it and where ({plainSwords.Count}× {sword})");
        var pair = plainSwords.Where(i => i.GetProperty("added").GetArrayLength() == 0).Take(2) // some get random stats
            .Select(i => i.GetProperty("index").GetInt32()).ToArray();
        foreach (int one in pair) await Post($"api/items/{one}/stats", new { stat = "Luck", amount = 7, source = "Added" });
        var same = await Find("twins=true&q=" + Uri.EscapeDataString(sword));
        Check(same.GetProperty("items").EnumerateArray().Count(i => pair.Contains(i.GetProperty("index").GetInt32()) && i.GetProperty("twins").GetInt32() == 2) == 2, $"two pieces with the same added stats are shown as identical ({same.GetProperty("total")})");
        await Post($"api/items/{pair[0]}/stats", new { stat = "Health", amount = 3, source = "Added" });
        Check(!(await Find("twins=true&q=" + Uri.EscapeDataString(sword))).GetProperty("items").EnumerateArray().Any(i => pair.Contains(i.GetProperty("index").GetInt32())) && (await Get(http, "api/investigate/items?q=", token)).StatusCode == HttpStatusCode.BadRequest, "pieces that differ are not identical; a search for nothing is 400");
        foreach (var s in plainSwords)
        {
            var del = new HttpRequestMessage(HttpMethod.Delete, $"api/items/{s.GetProperty("index").GetInt32()}");
            del.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            await http.SendAsync(del);
        }
        await Task.Delay(500);
        bot.Drain<S.ItemStatsRefreshed>(); bot.Drain<S.ItemsGained>(); bot.Drain<S.ItemChanged>(); // nothing left over for the checks that follow
        var boss = await ReadJson(await Get(http, "api/investigate/bosses?all=true", token));
        var rows = boss.GetProperty("bosses").EnumerateArray().ToList(); var asleep = boss.GetProperty("asleep").EnumerateArray().ToList();
        Check(rows.Count + asleep.Count > 0 && asleep.Count == boss.GetProperty("notLoaded").GetInt32()
              && rows.All(r => r.GetProperty("state").GetString() != "alive" || r.GetProperty("alive").GetInt32() > 0) && rows.All(r => r.GetProperty("state").GetString() != "waiting" || r.GetProperty("next").ValueKind == JsonValueKind.String),
            $"boss list: {rows.Count} on loaded maps, {asleep.Count} on maps not loaded; waiting ones have a time");
    }

    if (!Part("C")) return; // the rest is part C

    // Give items: an ordinary stackable item into the bag, and gold into the wallet.
    var lookups = await ReadJson(await Get(http, "api/lookup/items?q=a", token));
    var stackable = lookups.EnumerateArray().FirstOrDefault(i => !i.GetProperty("currency").GetBoolean() && i.GetProperty("stack").GetInt32() >= 10);
    Check(stackable.ValueKind == JsonValueKind.Object, "item lookup finds a stackable item");
    if (stackable.ValueKind == JsonValueKind.Object)
    {
        string itemName = stackable.GetProperty("name").GetString()!;
        var give = await Post($"api/players/{idx}/give", new { item = itemName, count = 3 });
        Check(give.Status == HttpStatusCode.OK && give.Body.GetProperty("given").GetInt64() == 3, $"give 3x {itemName}");
        int itemIndex = stackable.GetProperty("index").GetInt32();
        // New characters also receive starter items, so wait for the packet carrying this item.
        var gained = await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == itemIndex));
        Check(gained.Items.Where(i => i.InfoIndex == itemIndex).Sum(i => i.Count) == 3, "client receives ItemsGained for 3 items");
        var bag = await ReadJson(await Get(http, $"api/characters/{idx}", token));
        Check(bag.GetProperty("inventory").EnumerateArray().Any(i => i.GetProperty("name").GetString() == itemName && i.GetProperty("count").GetInt64() == 3), "character page shows the given items in the bag");
    }
    var goldBefore = (await ReadJson(await Get(http, $"api/accounts/{accountIdx}", token))).GetProperty("gold").GetInt64();
    var giveGold = await Post($"api/players/{idx}/give", new { item = "Gold", count = 1234 });
    Check(giveGold.Status == HttpStatusCode.OK && giveGold.Body.GetProperty("currency").GetBoolean(), "giving Gold goes to the wallet");
    await bot.WaitAsync<S.CurrencyChanged>(c => c.Amount == goldBefore + 1234);
    Check((await ReadJson(await Get(http, $"api/accounts/{accountIdx}", token))).GetProperty("gold").GetInt64() == goldBefore + 1234, "account gold increased by 1234 and the client was told");
    Check((await Post($"api/players/{idx}/give", new { item = "No Such Item 123", count = 1 })).Status == HttpStatusCode.NotFound, "unknown item returns 404");
    Check((await Post($"api/players/{idx}/give", new { item = "Gold", count = 0 })).Status == HttpStatusCode.BadRequest, "count 0 is rejected");

    // Decision 18 ①: the pickup filter is kept on the server and applied there.
    {
        var first = await bot.WaitAsync<S.ZPickupFilter>(null, TimeSpan.FromSeconds(5));
        Check(!first.AutoPickup && !first.AutoPickupAllowed && first.SkipTypes.Count == 0 && first.SkipRarities.Count == 0 && first.SkipItems.Count == 0,
              "entering the game sends the pickup filter: empty, auto pickup off and not allowed (upstream)");
        // A droppable item: give candidates until one lands on the ground.
        var candidates = (await ReadJson(await Get(http, "api/lookup/items?q=e", token))).EnumerateArray()
            .Where(i => !i.GetProperty("currency").GetBoolean() && i.GetProperty("stack").GetInt32() >= 10).Take(8).ToList();
        int dropIndex = 0; string dropName = ""; ItemType dropType = ItemType.Nothing;
        async Task<S.ObjectItem?> DropOne()
        {
            bot.Drain<S.ItemSort>();
            bot.Send(new C.ItemSort { Grid = GridType.Inventory });
            var bag = (await bot.WaitAsync<S.ItemSort>(null, TimeSpan.FromSeconds(5))).Items;
            var it = bag.FirstOrDefault(i => i.InfoIndex == dropIndex);
            if (it == null) return null;
            bot.Drain<S.ObjectItem>();
            bot.Send(new C.ItemDrop { Link = new CellLinkInfo { GridType = GridType.Inventory, Slot = it.Slot, Count = it.Count } });
            try { return await bot.WaitAsync<S.ObjectItem>(o => o.Item.InfoIndex == dropIndex, TimeSpan.FromSeconds(3)); } catch (TimeoutException) { return null; }
        }
        async Task<bool> PickedWithin(TimeSpan wait)
        {
            try { await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == dropIndex), wait); return true; } catch (TimeoutException) { return false; }
        }
        S.ObjectItem? onGround = null;
        foreach (var c in candidates)
        {
            dropIndex = c.GetProperty("index").GetInt32(); dropName = c.GetProperty("name").GetString()!;
            bot.Drain<S.ItemsGained>();
            if ((await Post($"api/players/{idx}/give", new { item = dropName, count = 2 })).Status != HttpStatusCode.OK) continue;
            await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == dropIndex), TimeSpan.FromSeconds(5));
            onGround = await DropOne();
            if (onGround != null) break;
        }
        Check(onGround != null, $"a test item is dropped on the ground ({dropName})");
        if (onGround != null)
        {
            var typeField = (await ItemCall(HttpMethod.Get, $"api/db/ItemInfo/{dropIndex}")).Body.GetProperty("row").GetProperty("ItemType");
            dropType = typeField.ValueKind == JsonValueKind.Number ? (ItemType)typeField.GetInt32() : Enum.Parse<ItemType>(typeField.GetString()!);
            bot.Send(new C.ZPickupFilterSet { SkipTypes = new List<ItemType> { dropType }, SkipRarities = new List<Rarity> { Rarity.Elite }, SkipItems = new List<int> { dropIndex, 987654 } });
            var saved = await bot.WaitAsync<S.ZPickupFilter>(null, TimeSpan.FromSeconds(5));
            Check(saved.SkipTypes.SequenceEqual(new[] { dropType }) && saved.SkipRarities.SequenceEqual(new[] { Rarity.Elite }) && saved.SkipItems.SequenceEqual(new[] { dropIndex }),
                  "the server saves the pickup filter and answers with what it kept (an unknown item is dropped)");
            bot.Drain<S.ItemsGained>();
            bot.Send(new C.PickUp());
            Check(!await PickedWithin(TimeSpan.FromSeconds(1.5)), "the pickup key leaves a filtered item on the ground");
            bot.Send(new C.PickUp { ObjectID = onGround.ObjectID });
            Check(await PickedWithin(TimeSpan.FromSeconds(3)), "clicking that one item picks it up anyway");

            // Auto pickup: only while the server allows it, and still filtered.
            onGround = await DropOne();
            bot.Send(new C.ZPickupFilterSet { AutoPickup = true, SkipTypes = new List<ItemType> { dropType }, SkipRarities = new(), SkipItems = new() });
            var autoOff = await bot.WaitAsync<S.ZPickupFilter>(null, TimeSpan.FromSeconds(5));
            Check(onGround != null && autoOff.AutoPickup && !autoOff.AutoPickupAllowed && !await PickedWithin(TimeSpan.FromSeconds(1.5)), "auto pickup does nothing while the server does not allow it");
            var allow = await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AllowAutoPickup"] = true } });
            var allowed = await bot.WaitAsync<S.ZPickupFilter>(f => f.AutoPickupAllowed, TimeSpan.FromSeconds(5));
            Check(allow.Status == HttpStatusCode.OK && allowed.AutoPickup, "allowing auto pickup tells the players in the game at once");
            Check(!await PickedWithin(TimeSpan.FromSeconds(1.5)), "auto pickup skips a filtered item type");
            bot.Send(new C.ZPickupFilterSet { AutoPickup = true, SkipTypes = new(), SkipRarities = new(), SkipItems = new() });
            Check(await PickedWithin(TimeSpan.FromSeconds(3)), "with the filter cleared, auto pickup picks the item up by itself");
            bot.Send(new C.ZPickupFilterSet { AutoPickup = false, SkipTypes = new(), SkipRarities = new(), SkipItems = new() });
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AllowAutoPickup"] = false } });
            await bot.WaitAsync<S.ZPickupFilter>(f => !f.AutoPickupAllowed && !f.AutoPickup, TimeSpan.FromSeconds(5));

            // 大补帖 拾取 page: the companion's list is kept (unknown items dropped), a quiet save writes no chat line,
            // and a save from an older client (no companion list) keeps it.
            bot.Drain<S.Chat>();
            bot.Drain<S.ZPickupFilter>();
            bot.Send(new C.ZPickupFilterSet { SkipTypes = new(), SkipRarities = new(), SkipItems = new(), CompanionSkipItems = new List<int> { dropIndex, 987654 }, Quiet = true });
            var companion = await bot.WaitAsync<S.ZPickupFilter>(null, TimeSpan.FromSeconds(5));
            await Task.Delay(300);
            bool quiet = !bot.Drain<S.Chat>().Any(c => c.Text.Contains("拾取过滤"));
            bot.Send(new C.ZPickupFilterSet { SkipTypes = new(), SkipRarities = new(), SkipItems = new() });
            var kept = await bot.WaitAsync<S.ZPickupFilter>(null, TimeSpan.FromSeconds(5));
            Check(companion.CompanionSkipItems.SequenceEqual(new[] { dropIndex }) && quiet && kept.CompanionSkipItems.SequenceEqual(new[] { dropIndex }),
                  $"companion pickup list: kept without the unknown item, a quiet save writes no chat line, an older client's save keeps it ({string.Join(",", companion.CompanionSkipItems)} / quiet {quiet} / {string.Join(",", kept.CompanionSkipItems ?? new())})");
            bot.Send(new C.ZPickupFilterSet { SkipTypes = new(), SkipRarities = new(), SkipItems = new(), CompanionSkipItems = new(), Quiet = true });
            await bot.WaitAsync<S.ZPickupFilter>(f => f.CompanionSkipItems.Count == 0, TimeSpan.FromSeconds(5));
        }

        // P6-1 大补帖: the rules come with entering the game (common options on, automatic ones off) and follow the settings page.
        {
            var assistStart = await bot.WaitAsync<S.ZZZZAssistRules>(null, TimeSpan.FromSeconds(3));
            Check(assistStart != null && assistStart.Display && !assistStart.Protect && !assistStart.ClassSkills && !assistStart.AutoReply && !assistStart.Items,
                "entering the game sends the assist rules: common options on, protection, class skills, auto replies and items off");
            var cfg = await ItemCall(HttpMethod.Get, "api/config");
            var assistSection = cfg.Body.GetProperty("sections").EnumerateArray().FirstOrDefault(s => s.GetProperty("name").GetString() == "Assist");
            Check(assistSection.ValueKind == JsonValueKind.Object && assistSection.GetProperty("fields").GetArrayLength() == 5,
                "the settings page has the Assist section with its five switches");
            var on = await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AssistProtect"] = true, ["AssistDisplay"] = false } });
            var changed = await bot.WaitAsync<S.ZZZZAssistRules>(r => r.Protect, TimeSpan.FromSeconds(5));
            Check(on.Status == HttpStatusCode.OK && changed != null && !changed.Display && changed.Protect && !changed.ClassSkills,
                "changing the assist switches tells the players in the game at once");
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AssistProtect"] = false, ["AssistDisplay"] = true } });
            var back = await bot.WaitAsync<S.ZZZZAssistRules>(r => r.Display && !r.Protect, TimeSpan.FromSeconds(5));
            Check(back != null, "and putting them back too");

            // 大补帖 fourth round 智能喝红: below the line the server drinks a potion it picks from the bag, only while the
            // server allows protection. A +5000 health buff leaves 5000 missing; the line is the maximum (drink when one fits).
            var hpPotion = Globals.ItemInfoList.Binding.Where(i => i.ItemType == ItemType.Consumable && i.Shape == 0 && i.CanAutoPot && i.Stats[Stat.Health] > 0
                    && i.Stats[Stat.Health] < 5000 && i.Stats[Stat.Mana] == 0 && i.Stats[Stat.Experience] == 0
                    && (i.RequiredClass & RequiredClass.Warrior) == RequiredClass.Warrior && (i.RequiredGender & RequiredGender.Male) == RequiredGender.Male
                    && (i.RequiredType != RequiredType.Level || i.RequiredAmount <= 1))
                .OrderBy(i => i.Index).FirstOrDefault();
            Check(hpPotion != null, "the game data has a plain health potion for the smart potion check");
            if (hpPotion != null)
            {
                var gave = await Post($"api/players/{idx}/give", new { item = hpPotion.ItemName, count = 5 });
                await Post($"api/players/{idx}/revive", new { });
                await Post($"api/players/{idx}/buffs", new { type = "Resilience", minutes = 5, stats = new Dictionary<string, int> { ["Health"] = 5000 } });
                await Task.Delay(300);
                bot.Drain<S.ItemChanged>();
                bot.Send(new C.ZZZZZZSmartPotion { Health = 1_000_000 });
                S.ItemChanged? drankOff = null;
                try { drankOff = await bot.WaitAsync<S.ItemChanged>(c => c.Success && c.Link.GridType == GridType.Inventory, TimeSpan.FromSeconds(2)); } catch (TimeoutException) { }
                var low = (await ReadJson(await Get(http, $"api/players/{idx}/state", token)));
                await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AssistProtect"] = true } });
                S.ItemChanged? drankOn = null;
                try { drankOn = await bot.WaitAsync<S.ItemChanged>(c => c.Success && c.Link.GridType == GridType.Inventory, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
                await Task.Delay(300);
                var after = (await ReadJson(await Get(http, $"api/players/{idx}/state", token)));
                bot.Send(new C.ZZZZZZSmartPotion { Health = 0 });
                await Task.Delay(500);
                bot.Drain<S.ItemChanged>();
                S.ItemChanged? drankStopped = null;
                try { drankStopped = await bot.WaitAsync<S.ItemChanged>(c => c.Success && c.Link.GridType == GridType.Inventory, TimeSpan.FromSeconds(2)); } catch (TimeoutException) { }
                int lowHp = low.GetProperty("hp").GetInt32(), lowMax = low.GetProperty("maxHp").GetInt32(), afterHp = after.GetProperty("hp").GetInt32();
                Check(gave.Status == HttpStatusCode.OK && lowHp < lowMax && drankOff == null && drankOn != null && afterHp > lowHp && drankStopped == null,
                    $"smart health potion: nothing while protection is off, a {hpPotion.ItemName} once it is on (health {lowHp}/{lowMax} → {afterHp}), nothing after the line is 0 ({gave.Status})");
                await Post($"api/players/{idx}/buffs/remove", new { type = "Resilience" });
                await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AssistProtect"] = false } });
                await bot.WaitAsync<S.ZZZZAssistRules>(r => !r.Protect, TimeSpan.FromSeconds(5));
            }

            // The assist's 属性提取 button: the fork's Chinese name for @ExtractorLock, answered in the player's language.
            bot.Drain<S.Chat>();
            bot.Send(new C.Chat { Text = "@属性提取", LinkedItemIndexes = new List<int>() });
            S.Chat? unlocked = null, locked = null;
            try { unlocked = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("属性提取：已打开") || c.Text == "Extraction Enabled", TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
            bot.Send(new C.Chat { Text = "@属性提取", LinkedItemIndexes = new List<int>() });
            try { locked = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("属性提取：已锁定") || c.Text == "Extraction Locked", TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
            Check(unlocked != null && locked != null, "@属性提取 switches the weapon extraction lock on and off again");
        }
    }

    // Decision 12 ①: rows added while the bot is online are used by the server, but the bot's client only gets them
    // once it reports game data that has them (C.ZZClientDataVersion). The bot reported nothing: it has the start data.
    {
        string townFile = (await Me()).GetProperty("mapFile").GetString()!;
        var newItem = await ItemCall(HttpMethod.Post, "api/db/ItemInfo", new { values = new Dictionary<string, object> { ["ItemName"] = "D12 Gem", ["ItemType"] = "Consumable", ["StackSize"] = 10 } });
        var newMap = await ItemCall(HttpMethod.Post, "api/db/MapInfo", new { values = new Dictionary<string, object> { ["FileName"] = townFile, ["Description"] = "D12 Test Map" } });
        var saved = await ItemCall(HttpMethod.Post, "api/db/save");
        int gemIndex = newItem.Body.GetProperty("row").GetProperty("index").GetInt32(), mapIndex = newMap.Body.GetProperty("row").GetProperty("index").GetInt32();
        string newVersion = saved.Body.GetProperty("version").GetString()!;
        Check(saved.Status == HttpStatusCode.OK && saved.Body.GetProperty("hot").GetProperty("heldBack").GetInt32() == 2,
              $"saving with players online adds the new item and map to the game, held back from clients without them ({saved.Body.GetProperty("hot").GetProperty("heldBack")})");
        var giveOld = await Post($"api/players/{idx}/give", new { item = gemIndex.ToString(), count = 1 });
        Check(giveOld.Status == HttpStatusCode.Conflict && giveOld.Body.GetProperty("error").GetString() == "client_lacks_data", "a new item cannot be given to a player whose client does not have it");
        var tpOld = await Post($"api/players/{idx}/teleport", new { map = "#" + mapIndex });
        Check(tpOld.Status == HttpStatusCode.Conflict && (await bot.WaitAsync<S.Chat>(c => c.Text.Contains("新加的"), TimeSpan.FromSeconds(5))) != null,
              "a new map cannot be entered by a player whose client does not have it (they are told why)");

        bot.Send(new C.ZZClientDataVersion { DataVersion = newVersion });
        await Task.Delay(500);
        bot.Drain<S.ItemsGained>();
        var giveNew = await Post($"api/players/{idx}/give", new { item = gemIndex.ToString(), count = 1 });
        var gotGem = await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == gemIndex), TimeSpan.FromSeconds(5));
        Check(giveNew.Status == HttpStatusCode.OK && gotGem != null, "once the client reports the new data version, the new item can be given");
        var tpNew = await Post($"api/players/{idx}/teleport", new { map = "#" + mapIndex });
        Check(tpNew.Status == HttpStatusCode.OK && (await Me()).GetProperty("map").GetString() == "D12 Test Map", "and the new map can be entered (it loads on first use)");
        await Post($"api/players/{idx}/teleport", new { town = true });
        bot.Send(new C.ZZClientDataVersion { DataVersion = "" }); // back to the start data for the checks below
        await Task.Delay(300);
    }

    // Teleport: another map, bad coordinates, then back to town.
    var maps = await ReadJson(await Get(http, "api/lookup/maps?q=", token));
    Check(maps.GetArrayLength() > 1, "map lookup lists maps");
    bot.Drain<S.MapChanged>();
    JsonElement? moved = null;
    foreach (var m in maps.EnumerateArray().Where(m => !string.Equals(m.GetProperty("fileName").GetString(), startMap, StringComparison.OrdinalIgnoreCase)))
    {
        var tp = await Post($"api/players/{idx}/teleport", new { map = m.GetProperty("fileName").GetString() });
        if (tp.Status == HttpStatusCode.OK) { moved = tp.Body; break; }
    }
    Check(moved != null && !string.Equals(moved.Value.GetProperty("mapFile").GetString(), startMap, StringComparison.OrdinalIgnoreCase), $"teleport to another map ({moved?.GetProperty("mapFile").GetString()})");
    Check((await bot.WaitAsync<S.MapChanged>()).MapIndex > 0, "client receives MapChanged");
    Check((await Post($"api/players/{idx}/teleport", new { map = startMap, x = 99999, y = 5 })).Status == HttpStatusCode.BadRequest, "coordinates outside the map are rejected");
    Check((await Post($"api/players/{idx}/teleport", new { map = "nope-map" })).Status == HttpStatusCode.NotFound, "unknown map returns 404");
    var byIndex = maps.EnumerateArray().First();
    var tpIndex = await Post($"api/players/{idx}/teleport", new { map = "#" + byIndex.GetProperty("index").GetInt32() });
    Check(tpIndex.Status == HttpStatusCode.OK || tpIndex.Status == HttpStatusCode.Conflict, $"map can be chosen by #index (got {(int)tpIndex.Status})");
    var town = await Post($"api/players/{idx}/teleport", new { town = true });
    Check(town.Status == HttpStatusCode.OK, $"teleport to town (got {(int)town.Status})");

    // Decision 10 ③: the map the bot just left can be unloaded (nothing is lost) and loads again the same; the town map cannot.
    {
        async Task<JsonElement> MapItem(string file)
        {
            var root = await ReadJson(await Get(http, "api/diagnostics/maps", token));
            return root.GetProperty("items").EnumerateArray().First(i => string.Equals(i.GetProperty("fileName").GetString(), file, StringComparison.OrdinalIgnoreCase));
        }
        async Task<JsonElement?> Copy(string file) =>
            (await MapItem(file)).GetProperty("copies").EnumerateArray().Where(c => c.GetProperty("instance").ValueKind == JsonValueKind.Null).Cast<JsonElement?>().FirstOrDefault();
        // Find a map with monsters: visit maps that are not loaded yet until one has some, then leave it.
        string left = moved?.GetProperty("mapFile").GetString() ?? "";
        var notLoaded = (await ReadJson(await Get(http, "api/diagnostics/maps", token))).GetProperty("items").EnumerateArray()
            .Where(i => !i.GetProperty("loaded").GetBoolean()).Select(i => i.GetProperty("fileName").GetString()!).Take(30).ToList();
        // Up to three such maps: one whose monsters summoned others (kept loaded, blocker "monster") is skipped below.
        var visited = new List<string>();
        foreach (string file in notLoaded)
        {
            if ((await Post($"api/players/{idx}/teleport", new { map = file })).Status != HttpStatusCode.OK) continue;
            await Task.Delay(1500);
            if ((await Copy(file))?.GetProperty("monsters").GetInt32() > 0) { visited.Add(file); if (visited.Count == 3) break; }
        }
        if (visited.Count > 0) left = visited[0];
        await Post($"api/players/{idx}/teleport", new { town = true });
        int leftIndex = (await MapItem(left)).GetProperty("index").GetInt32();
        string townFile = (await Me()).GetProperty("mapFile").GetString()!;
        int townIndex = (await MapItem(townFile)).GetProperty("index").GetInt32();
        var townCopy = await Copy(townFile);
        var keepTown = await Post($"api/diagnostics/maps/{townIndex}/unload", new { });
        Check(townCopy?.GetProperty("unloadBlocker").GetString() == "players" && keepTown.Status == HttpStatusCode.Conflict && keepTown.Body.GetProperty("reason").GetString() == "players",
              $"the map with the bot on it cannot be unloaded (got {(int)keepTown.Status})");
        await Task.Delay(1500); // spawns fill once a second after a map loads
        foreach (string file in visited)
            if ((await Copy(file))?.GetProperty("unloadBlocker").ValueKind == JsonValueKind.Null) { left = file; break; }
        leftIndex = (await MapItem(left)).GetProperty("index").GetInt32();
        var before = await Copy(left);
        string blocker = before?.GetProperty("unloadBlocker").GetString() ?? "(none)";
        var unload = await Post($"api/diagnostics/maps/{leftIndex}/unload", new { });
        Check(before != null && unload.Status == HttpStatusCode.OK && await Copy(left) == null, $"the map the bot left ({left}) is unloaded on request (blocker {blocker}, got {(int)unload.Status})");
        Check((await Post($"api/diagnostics/maps/{leftIndex}/unload", new { })).Status == HttpStatusCode.Conflict, "unloading a map that is not loaded is refused");
        var back = await Post($"api/players/{idx}/teleport", new { map = left });
        await Task.Delay(1500);
        var after = await Copy(left);
        Check(back.Status == HttpStatusCode.OK && after != null && before != null && before.Value.GetProperty("monsters").GetInt32() > 0 && after.Value.GetProperty("npcs").GetInt32() == before.Value.GetProperty("npcs").GetInt32()
              && after.Value.GetProperty("monsters").GetInt32() == before.Value.GetProperty("monsters").GetInt32() && after.Value.GetProperty("cells").GetInt32() == before.Value.GetProperty("cells").GetInt32(),
              $"the map loads again when the bot returns, with the same NPCs ({after?.GetProperty("npcs")}) and monsters ({after?.GetProperty("monsters")} / {before?.GetProperty("monsters")})");
        // Decision 18: auto-hunt run by the server, on this map with monsters.
        {
            uint self = start.StartInformation.ObjectID;
            var hunt0 = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5)); // sent on entering the game
            Check(!hunt0.Allowed && !hunt0.Active && hunt0.StopHpPercent == 30, "entering the game sends the auto-hunt state: not allowed (upstream), stop at 30% HP by default");
            bot.Send(new C.ZZAutoHuntSet { Active = true, StopHpPercent = 50 });
            var refused = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5));
            Check(!refused.Active && refused.Message.Contains("没有开放"), $"auto-hunt is refused while the server does not allow it ({refused.Message})");
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AllowAutoHunt"] = true } });
            Check((await bot.WaitAsync<S.ZZAutoHunt>(h => h.Allowed, TimeSpan.FromSeconds(5))).Allowed, "allowing auto-hunt tells the players in the game at once");

            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AutoHuntBlockedMaps"] = "x," + left } });
            bot.Send(new C.ZZAutoHuntSet { Active = true, StopHpPercent = 50 });
            var blockedMap = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5));
            Check(!blockedMap.Active && blockedMap.Message.Contains("不允许"), $"auto-hunt is refused on a blocked map ({blockedMap.Message})");
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AutoHuntBlockedMaps"] = "" } });

            // View range 40 wakes about 5x as many monsters around the level-1 bot, and the pack can take it below the 50% stop
            // before it walks anywhere; this check is about auto-hunt itself, so run it with the old 18 cells.
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["MaxViewRange"] = 18 } });
            // Even so a pack sometimes takes the level-1 bot below 50% first: a sturdy buff and a heal (both web admin
            // actions, P5-5) keep the check about walking and attacking.
            await Post($"api/players/{idx}/buffs", new { type = "Resilience", minutes = 10, stats = new Dictionary<string, int> { ["Health"] = 5000, ["MinAC"] = 200, ["MaxAC"] = 200, ["MinMR"] = 200, ["MaxMR"] = 200, ["MinDC"] = 2000, ["MaxDC"] = 2000 } });
            // DC too: a level-1 bot next to a monster at the start hit it for 1-2 a swing and never walked off (failed twice in a row).
            await Post($"api/players/{idx}/revive", new { });
            // 大补帖 hunt+ 定时随机 / 定时特修: kept with the shortest intervals, off until the server allows them.
            bot.Drain<S.ZZAutoHunt>();
            bot.Send(new C.ZZAutoHuntSet { Active = false, StopHpPercent = 50, RandomSeconds = 5, RepairMinutes = 1 });
            var timedSet = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5));
            var badRepairCost = await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AutoHuntRepairCostPercent"] = 50 } });
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AutoHuntRepair"] = true } });
            var repairOn = await bot.WaitAsync<S.ZZAutoHunt>(h => h.RepairAllowed, TimeSpan.FromSeconds(5));
            Check(timedSet.RandomSeconds == 30 && timedSet.RepairMinutes == 5 && !timedSet.TimedRandomAllowed && !timedSet.RepairAllowed
                  && badRepairCost.Status == HttpStatusCode.BadRequest && repairOn.RepairAllowed && repairOn.RepairCostPercent == 200,
                  $"timed random / field repair: at least 30 s / 5 min ({timedSet.RandomSeconds}/{timedSet.RepairMinutes}), off by default, the price is checked, allowing it tells the player");
            // A worn item at half durability: starting the hunt repairs it at once and charges gold.
            // The bot wears nothing yet: give it a basic weapon and let it put it on (as the stats check further down does).
            foreach (var weapon in (await ReadJson(await Get(http, "api/lookup/items?q=Sword", token))).EnumerateArray().Where(i => i.GetProperty("type").GetString() == "Weapon").Take(6).ToList())
            {
                int weaponInfo = weapon.GetProperty("index").GetInt32();
                if ((await Post($"api/players/{idx}/give", new { item = weaponInfo.ToString(), count = 1 })).Status != HttpStatusCode.OK) continue;
                await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == weaponInfo), TimeSpan.FromSeconds(5));
                var inBag = (await ReadJson(await Get(http, $"api/characters/{idx}", token))).GetProperty("inventory").EnumerateArray()
                    .First(i => i.GetProperty("name").GetString() == weapon.GetProperty("name").GetString());
                bot.Send(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = int.Parse(inBag.GetProperty("slot").GetString()!) - 1, ToGrid = GridType.Equipment, ToSlot = (int)EquipmentSlot.Weapon });
                if ((await bot.WaitAsync<S.ItemMove>(m => m.ToGrid == GridType.Equipment, TimeSpan.FromSeconds(5))).Success) break;
            }
            var wornList = (await ReadJson(await Get(http, $"api/characters/{idx}", token))).GetProperty("equipment").EnumerateArray().Select(i => i.GetProperty("index").GetInt32()).ToList();
            int wornIdx = -1, wornMax = 0;
            foreach (int index in wornList)
            {
                var info = (await ItemCall(HttpMethod.Get, $"api/items/{index}")).Body;
                int max = info.GetProperty("maxDurability").GetInt32();
                if (max >= 2 && info.GetProperty("info").GetProperty("durability").GetInt32() > 0) { wornIdx = index; wornMax = max; break; }
            }
            await Post($"api/players/{idx}/give", new { item = "Gold", count = 100000 });
            if (wornIdx >= 0) await ItemCall(HttpMethod.Put, $"api/items/{wornIdx}", new { currentDurability = wornMax / 2 });
            bot.Drain<S.ItemDurability>(); bot.Drain<S.CurrencyChanged>();
            bot.Drain<S.ObjectMove>(); bot.Drain<S.ObjectAttack>();
            bot.Send(new C.ZZAutoHuntSet { Active = true, Skill = MagicType.HalfMoon, Range = 0, StopHpPercent = 50, RepairMinutes = 5 });
            var on = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5));
            // The teleport puts the bot on a random cell, which may be in a safe zone: move it until it is not.
            for (int tries = 0; tries < 6 && !on.Active && on.Message.Contains("安全区"); tries++)
            {
                await Post($"api/players/{idx}/teleport", new { map = left });
                await Task.Delay(500);
                bot.Drain<S.ObjectMove>(); bot.Drain<S.ObjectAttack>(); bot.Drain<S.ZZAutoHunt>();
                bot.Send(new C.ZZAutoHuntSet { Active = true, Skill = MagicType.HalfMoon, Range = 0, StopHpPercent = 50, RepairMinutes = 5 });
                on = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5));
            }
            Check(on.Active && on.Skill == MagicType.None && on.StopHpPercent == 50, $"auto-hunt starts (a skill that only switches a state is not kept; {on.Message})");
            S.ItemDurability? repaired = null;
            try { repaired = await bot.WaitAsync<S.ItemDurability>(d => d.GridType == GridType.Equipment && d.CurrentDurability == wornMax, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
            var afterRepair = wornIdx < 0 ? default : (await ItemCall(HttpMethod.Get, $"api/items/{wornIdx}")).Body;
            S.CurrencyChanged? paid = null;
            try { paid = await bot.WaitAsync<S.CurrencyChanged>(null, TimeSpan.FromSeconds(2)); } catch (TimeoutException) { }
            Check(wornIdx >= 0 && repaired != null && afterRepair.GetProperty("currentDurability").GetInt32() == wornMax && paid != null,
                  $"field repair: starting the hunt special-repairs a worn item at half durability and charges gold (item {wornIdx}, {(repaired != null ? "repaired" : "not repaired")}, {(paid != null ? "paid" : "no gold change")})");
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AutoHuntRepair"] = false } });
            S.ObjectAttack? swing = null; S.ObjectMove? step = null;
            try { swing = await bot.WaitAsync<S.ObjectAttack>(a => a.ObjectID == self, TimeSpan.FromSeconds(45)); } catch (TimeoutException) { }
            // A monster may walk up to the bot first; walking shows at the latest when it goes for the next one. With a pack
            // around it the bot can fight in place for a while (one run in ~20 waited past 15 s), so give it as long as the swing.
            try { step = await bot.WaitAsync<S.ObjectMove>(m => m.ObjectID == self, TimeSpan.FromSeconds(45)); } catch (TimeoutException) { }
            S.ZZAutoHunt? stoppedEarly = null;
            try { stoppedEarly = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromMilliseconds(10)); } catch (TimeoutException) { }
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["MaxViewRange"] = 40 } });
            S.ZZZZZMonsterKilled? kill = null;
            try { kill = await bot.WaitAsync<S.ZZZZZMonsterKilled>(null, TimeSpan.FromSeconds(30)); } catch (TimeoutException) { }
            Check(kill != null && kill.MonsterIndex > 0, $"a monster the bot kills is reported to it for the assist's kill counter (monster {kill?.MonsterIndex})");
            Check(swing != null && step != null, $"the server walks the character to a monster and attacks it ({(swing != null ? "attacked" : "no attack")}, {(step != null ? "moved" : "did not move")}{(stoppedEarly != null ? ", stopped: " + stoppedEarly.Message : "")})");
            if (stoppedEarly == null)
            {
                bot.Send(new C.Move { Direction = MirDirection.Up, Distance = 1 });
                var byHand = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5));
                Check(!byHand.Active && byHand.Message.Contains("自己移动"), $"moving by hand stops auto-hunt ({byHand.Message})");

                // Limited hunting time (audit 2026-12-29): a client sending "start" again and again while hunting still uses its time
                // (the charge counts whole seconds; a restart used to begin it again each time).
                {
                    await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AutoHuntTimeLimited"] = true } });
                    await ItemCall(HttpMethod.Put, $"api/accounts/{accountIdx}/advanced", new { autoTimeSeconds = 100 });
                    bot.Drain<S.ZZAutoHunt>();
                    bot.Send(new C.ZZAutoHuntSet { Active = true, StopHpPercent = 50 });
                    var timed = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5));
                    for (int k = 0; k < 8 && timed.Active; k++)
                    {
                        await Task.Delay(600);
                        bot.Send(new C.ZZAutoHuntSet { Active = true, StopHpPercent = 50 });
                    }
                    await Task.Delay(600);
                    long timeLeft = (await ItemCall(HttpMethod.Get, $"api/accounts/{accountIdx}/advanced")).Body.GetProperty("autoTimeSeconds").GetInt64();
                    bot.Send(new C.ZZAutoHuntSet { Active = false, StopHpPercent = 50 });
                    try { await bot.WaitAsync<S.ZZAutoHunt>(h => !h.Active, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
                    await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AutoHuntTimeLimited"] = false } });
                    Check(timed.Active && timeLeft <= 96, $"limited hunting time goes down while the client keeps sending start (100 s -> {timeLeft} s after ~5 s; {timed.Message})");
                }

                // P6-10: the new settings come back; a spot that cannot be reached falls back to where the bot is;
                // no experience for a second moves the hunter on (no random scroll in the bag: another place in reach).
                bot.Drain<S.ZZAutoHunt>();
                bot.Send(new C.ZZAutoHuntSet { Active = true, StopHpPercent = 50, CenterX = 1999, CenterY = 1999, NoExpSeconds = 1 });
                var anywhere = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5));
                Check(anywhere.Active && anywhere.Message.Contains("不起作用"), $"a hunting spot with no area is not used, and the player is told ({anywhere.Message})");
                bot.Send(new C.ZZAutoHuntSet { Active = false, StopHpPercent = 50 });
                await bot.WaitAsync<S.ZZAutoHunt>(h => !h.Active, TimeSpan.FromSeconds(5));
                bot.Send(new C.ZZAutoHuntSet { Active = true, StopHpPercent = 50, Range = 30, CenterX = 1999, CenterY = 1999, NoExpSeconds = 1, KeepDistance = true, Pickup = true });
                var spot = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5));
                Check(spot.Active && spot.CenterX == 1999 && spot.CenterY == 1999 && spot.NoExpSeconds == 1 && spot.KeepDistance && spot.Pickup && !spot.TimeLimited
                      && spot.Message.Contains("走不到") && spot.Center.X < 1999,
                      $"auto-hunt keeps the spot, no-experience seconds, ranged and pickup settings; an unreachable spot falls back to the bot's place ({spot.Message})");
                S.Chat? moveOn = null;
                try { moveOn = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("没有经验"), TimeSpan.FromSeconds(20)); } catch (TimeoutException) { }
                Check(moveOn != null, $"no experience for the set seconds: auto-hunt moves on ({moveOn?.Text ?? "no message in 20 s"})");
                // P6-14: patrol between two points by the bot; spells the bot cannot use in a box are refused.
                bot.Send(new C.ZZAutoHuntSet { Active = false, StopHpPercent = 50 });
                await bot.WaitAsync<S.ZZAutoHunt>(h => !h.Active, TimeSpan.FromSeconds(5));
                var here = spot.Center;
                bot.Send(new C.ZZAutoHuntSet { Active = true, StopHpPercent = 50, Range = 20, NoExpSeconds = 1, Patrol = $"{here.X},{here.Y};{here.X + 1},{here.Y + 1}",
                    AoeSkill = MagicType.FireBall, AoeCount = 99, Support1 = MagicType.HalfMoon, Support2 = MagicType.ShoulderDash });
                var patrol = await bot.WaitAsync<S.ZZAutoHunt>(null, TimeSpan.FromSeconds(5));
                Check(patrol.Active && patrol.Message.Contains("巡逻") && patrol.Patrol == $"{here.X},{here.Y};{here.X + 1},{here.Y + 1}" && patrol.AoeCount == 10
                      && patrol.AoeSkill == MagicType.None && patrol.Support1 == MagicType.None && patrol.Support2 == MagicType.None,
                      $"auto-hunt patrols the saved points; a group spell not learned and passive or moving support spells are refused ({patrol.Message} | {patrol.Patrol} | {patrol.AoeSkill} {patrol.AoeCount} {patrol.Support1} {patrol.Support2})");
                S.Chat? nextPoint = null;
                try { nextPoint = await bot.WaitAsync<S.Chat>(c => c.Text.Contains("下一个巡逻点"), TimeSpan.FromSeconds(20)); } catch (TimeoutException) { }
                Check(nextPoint != null, $"no experience while patrolling: on to the next patrol point ({nextPoint?.Text ?? "no message in 20 s"})");
                // A client from before P6-14 sends no patrol: the patrol and spell settings are kept.
                // The bytes of a pre-P6-14 packet: the full one cut before its first new field (found by reading it back).
                var full = new C.ZZAutoHuntSet { Active = false, StopHpPercent = 50, Pickup = true, AoeSkill = MagicType.FireBall, AoeCount = 5, Patrol = "1,1" }.GetPacketBytes();
                byte[]? old = null;
                for (int cut = 1; cut < full.Length - 6 && old == null; cut++)
                {
                    byte[] b = full.Take(full.Length - cut).ToArray();
                    BitConverter.GetBytes(b.Length).CopyTo(b, 0);
                    try { if (Library.Network.Packet.ReceivePacket(b, out _) is C.ZZAutoHuntSet r && r.Pickup && r.AoeSkill == MagicType.None && r.Patrol == null) old = b; }
                    catch (Exception) { } // cut inside a field
                }
                Check(old != null, "an auto-hunt packet from an older client reads with the new fields missing");
                if (old != null) bot.SendRaw(old);
                var oldClient = await bot.WaitAsync<S.ZZAutoHunt>(h => !h.Active, TimeSpan.FromSeconds(5));
                Check(oldClient.Patrol == $"{here.X},{here.Y};{here.X + 1},{here.Y + 1}" && oldClient.AoeCount == 10,
                      $"an older client saving auto-hunt keeps the patrol and spell settings ({oldClient.Patrol} {oldClient.AoeCount})");
                bot.Send(new C.ZZAutoHuntSet { Active = false, StopHpPercent = 50, Patrol = "" });
                await bot.WaitAsync<S.ZZAutoHunt>(h => !h.Active && string.IsNullOrEmpty(h.Patrol), TimeSpan.FromSeconds(5));
                bot.Send(new C.ZZAutoHuntSet { Active = false, StopHpPercent = 50 });
                await bot.WaitAsync<S.ZZAutoHunt>(h => !h.Active, TimeSpan.FromSeconds(5));
                bot.Send(new C.ZZAutoHuntSet { Active = true, StopHpPercent = 50 });
                await bot.WaitAsync<S.ZZAutoHunt>(h => h.Active, TimeSpan.FromSeconds(5));
                await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AllowAutoHunt"] = false } });
                var off = await bot.WaitAsync<S.ZZAutoHunt>(h => !h.Active, TimeSpan.FromSeconds(5));
                Check(!off.Allowed && off.Message.Contains("服务器关闭"), $"switching auto-hunt off on the server stops a running hunt ({off.Message})");
            }
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["AllowAutoHunt"] = false } });
            bot.Send(new C.ZZAutoHuntSet { Active = false, StopHpPercent = 30 });
            await Task.Delay(500);
            bot.Drain<S.ZZAutoHunt>();
            await Post($"api/players/{idx}/buffs/remove", new { type = "Resilience" });
        }

        bot.Drain<S.MapChanged>();
        Check((await Post($"api/players/{idx}/teleport", new { town = true })).Status == HttpStatusCode.OK, "the bot goes back to town");
    }

    // Level change while online goes through LevelUp and reaches the client.
    var lv = await Post($"api/characters/{idx}/level", new { level = 22 });
    Check(lv.Status == HttpStatusCode.OK && (await bot.WaitAsync<S.LevelChanged>(l => l.Level == 22)).Level == 22, "online level change: client receives LevelChanged 22");
    Check((await Me()).GetProperty("level").GetInt32() == 22, "online list shows the new level");
    Check((await Post($"api/characters/{idx}/delete", new { })).Status == HttpStatusCode.Conflict, "cannot delete an online character");

    bot.Send(new C.Chat { Text = "diagnostics check" });
    await Task.Delay(500);
    var pk = await ReadJson(await Get(http, "api/diagnostics/packets", token));
    Check(pk.GetProperty("items").EnumerateArray().Any(i => i.GetProperty("name").GetString()!.StartsWith("ClientPackets.") && i.GetProperty("count").GetInt32() > 0)
          && pk.GetProperty("items").EnumerateArray().Any(i => i.GetProperty("name").GetString()!.StartsWith("ServerPackets.") && i.GetProperty("totalSize").GetInt64() > 0),
        "packet statistics count the bot's traffic both ways");
    await PostJson(http, "api/diagnostics/packets/monitor", token, new { enabled = false });

    // P1-25: edit items of an online player; the client is told with the game's own packets.
    async Task<(HttpStatusCode Status, JsonElement Body)> ItemCall(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body != null) request.Content = JsonContent.Create(body);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await http.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }
    var detailsNow = await ReadJson(await Get(http, $"api/characters/{idx}", token));
    var bagItems = detailsNow.GetProperty("inventory").EnumerateArray().ToList();
    var stackItem = bagItems.FirstOrDefault(i => i.GetProperty("count").GetInt64() == 3);
    Check(stackItem.ValueKind == JsonValueKind.Object, "character page lists item indexes (the given stack)");
    int itemIdx = stackItem.ValueKind == JsonValueKind.Object ? stackItem.GetProperty("index").GetInt32() : -1;
    var itemNow = await ItemCall(HttpMethod.Get, $"api/items/{itemIdx}");
    Check(itemNow.Status == HttpStatusCode.OK && itemNow.Body.GetProperty("online").GetBoolean() && itemNow.Body.GetProperty("liveGrid").GetString() == "Inventory",
        "item details: owner online, shown in the bag");
    var meta = await ItemCall(HttpMethod.Get, "api/items/meta");
    Check(meta.Body.GetProperty("stats").EnumerateArray().Any(x => x.GetString() == "MaxDC") && meta.Body.GetProperty("flags").EnumerateArray().Any(x => x.GetString() == "Bound"), "item meta lists stats and flags");

    bot.Drain<S.ItemChanged>();
    var setCount = await ItemCall(HttpMethod.Put, $"api/items/{itemIdx}", new { count = 5 });
    var countPacket = await bot.WaitAsync<S.ItemChanged>(p => p.Link.GridType == GridType.Inventory, TimeSpan.FromSeconds(5));
    Check(setCount.Status == HttpStatusCode.OK && setCount.Body.GetProperty("count").GetInt64() == 5 && countPacket.Success && countPacket.Link.Count == 5, "online: count changed and the client told (ItemChanged)");
    var setLevel = await ItemCall(HttpMethod.Put, $"api/items/{itemIdx}", new { level = 2, flags = new[] { "Bound" } });
    var expPacket = await bot.WaitAsync<S.ItemExperience>(null, TimeSpan.FromSeconds(5));
    Check(setLevel.Status == HttpStatusCode.OK && expPacket.Level == 2 && (expPacket.Flags & UserItemFlags.Bound) == UserItemFlags.Bound, "online: level and flags changed and the client told (ItemExperience)");
    var maxDur = await ItemCall(HttpMethod.Put, $"api/items/{itemIdx}", new { maxDurability = 5000 });
    Check(maxDur.Status == HttpStatusCode.Conflict && maxDur.Body.GetProperty("error").GetString() == "owner_online", "online: max durability (no client packet) is refused with 409 owner_online");
    var badCount = await ItemCall(HttpMethod.Put, $"api/items/{itemIdx}", new { count = 0, flags = new[] { "Nope" } });
    Check(badCount.Status == HttpStatusCode.BadRequest && badCount.Body.GetProperty("fields").TryGetProperty("count", out _) && badCount.Body.GetProperty("fields").TryGetProperty("flags", out _)
          && (await ItemCall(HttpMethod.Get, $"api/items/{itemIdx}")).Body.GetProperty("count").GetInt64() == 5, "bad count or flag is refused and changes nothing");

    var addStat = await ItemCall(HttpMethod.Post, $"api/items/{itemIdx}/stats", new { stat = "MaxDC", amount = 7 });
    var statPacket = await bot.WaitAsync<S.ItemStatsRefreshed>(p => p.GridType == GridType.Inventory, TimeSpan.FromSeconds(5));
    int statIdx = addStat.Status == HttpStatusCode.OK ? addStat.Body.GetProperty("stats").EnumerateArray().First(x => x.GetProperty("stat").GetString() == "MaxDC").GetProperty("index").GetInt32() : -1;
    Check(addStat.Status == HttpStatusCode.OK && statPacket.NewStats[Stat.MaxDC] == 7, "online: stat added and the client told (ItemStatsRefreshed)");
    var changeStat = await ItemCall(HttpMethod.Put, $"api/items/{itemIdx}/stats/{statIdx}", new { amount = 9, stat = "MaxMC" });
    statPacket = await bot.WaitAsync<S.ItemStatsRefreshed>(p => p.GridType == GridType.Inventory, TimeSpan.FromSeconds(5));
    Check(changeStat.Status == HttpStatusCode.OK && statPacket.NewStats[Stat.MaxMC] == 9 && statPacket.NewStats[Stat.MaxDC] == 0, "online: stat changed (kind and amount)");
    var delStat = await ItemCall(HttpMethod.Delete, $"api/items/{itemIdx}/stats/{statIdx}");
    statPacket = await bot.WaitAsync<S.ItemStatsRefreshed>(p => p.GridType == GridType.Inventory, TimeSpan.FromSeconds(5));
    Check(delStat.Status == HttpStatusCode.OK && delStat.Body.GetProperty("stats").GetArrayLength() == 0 && statPacket.NewStats[Stat.MaxMC] == 0, "online: stat removed");
    Check((await ItemCall(HttpMethod.Post, $"api/items/{itemIdx}/stats", new { stat = "NoSuchStat", amount = 1 })).Status == HttpStatusCode.BadRequest
          && (await ItemCall(HttpMethod.Post, $"api/items/{itemIdx}/stats", new { stat = "MaxDC", amount = 0 })).Status == HttpStatusCode.BadRequest, "unknown stat or zero amount is refused");
    // One attack element on a weapon (user 2026-12-29: the others were only added to the first); a ring may have several.
    {
        async Task<int> Given(ItemType type)
        {
            var kind = Globals.ItemInfoList.Binding.First(i => i.ItemType == type && i.Rarity == Rarity.Common && !i.Stats.Values.Keys.Any(Stats.IsElementAttack) && i.Stats[Stat.WeaponElement] == 0);
            await ItemCall(HttpMethod.Post, $"api/players/{idx}/give", new { item = kind.ItemName, count = 1 });
            return (await ItemCall(HttpMethod.Get, $"api/characters/{idx}")).Body.GetProperty("inventory").EnumerateArray().Where(i => i.GetProperty("name").GetString() == kind.ItemName).Select(i => i.GetProperty("index").GetInt32()).DefaultIfEmpty(-1).Max();
        }
        async Task<(HttpStatusCode Status, JsonElement Body)> Plus(int item, string stat, int amount) => await ItemCall(HttpMethod.Post, $"api/items/{item}/stats", new { stat, amount });
        int weapon = await Given(ItemType.Weapon), ring = await Given(ItemType.Ring);
        // Given items can carry random stats: they go first.
        foreach (int one in new[] { weapon, ring })
            foreach (var s in (await ItemCall(HttpMethod.Get, $"api/items/{one}")).Body.GetProperty("stats").EnumerateArray())
                await ItemCall(HttpMethod.Delete, $"api/items/{one}/stats/{s.GetProperty("index").GetInt32()}");
        var fire = await Plus(weapon, "FireAttack", 3); var more = await Plus(weapon, "FireAttack", 2); var ice = await Plus(weapon, "IceAttack", 4); var dc = await Plus(weapon, "MaxDC", 1);
        var row = dc.Body.GetProperty("stats").EnumerateArray().First(s => s.GetProperty("stat").GetString() == "FireAttack");
        int dcRow = dc.Body.GetProperty("stats").EnumerateArray().First(s => s.GetProperty("stat").GetString() == "MaxDC").GetProperty("index").GetInt32();
        var second = await ItemCall(HttpMethod.Put, $"api/items/{weapon}/stats/{dcRow}", new { stat = "WindAttack" });
        var switched = await ItemCall(HttpMethod.Put, $"api/items/{weapon}/stats/{row.GetProperty("index").GetInt32()}", new { stat = "IceAttack" });
        Check(fire.Status == HttpStatusCode.OK && more.Status == HttpStatusCode.OK && row.GetProperty("amount").GetInt32() == 5 && ice.Status == HttpStatusCode.Conflict && ice.Body.GetProperty("error").GetString() == "weapon_element"
              && ice.Body.GetProperty("message").GetString()!.Contains("FireAttack") && second.Status == HttpStatusCode.Conflict && switched.Status == HttpStatusCode.OK
              && !switched.Body.GetProperty("stats").EnumerateArray().Any(s => s.GetProperty("stat").GetString() is "FireAttack" or "WindAttack"),
            $"a weapon takes one attack element: more of it is added, a second is refused, it can be switched ({fire.Status}, {more.Status}, {ice.Status}, {second.Status}, {switched.Status})");
        var ringFire = await Plus(ring, "FireAttack", 1); var ringIce = await Plus(ring, "IceAttack", 1);
        Check(ringFire.Status == HttpStatusCode.OK && ringIce.Status == HttpStatusCode.OK, "other items keep several attack elements, as the game counts each");
        foreach (int one in new[] { weapon, ring }) await ItemCall(HttpMethod.Delete, $"api/items/{one}");
        await Task.Delay(500);
        bot.Drain<S.ItemStatsRefreshed>(); bot.Drain<S.ItemChanged>();
    }
    Check((await ItemCall(HttpMethod.Get, "api/items/99999999")).Status == HttpStatusCode.NotFound && (await ItemCall(HttpMethod.Delete, $"api/items/{itemIdx}/stats/99999999")).Status == HttpStatusCode.NotFound, "missing item or stat is 404");
    // P5-6: delete an item an online player carries: their bag loses it at once.
    {
        var lk = (await ReadJson(await Get(http, "api/lookup/items?q=potion", token))).EnumerateArray().FirstOrDefault(i => !i.GetProperty("currency").GetBoolean());
        if (lk.ValueKind == JsonValueKind.Object)
        {
            int infoIdx = lk.GetProperty("index").GetInt32();
            bot.Drain<S.ItemsGained>();
            await Post($"api/players/{idx}/give", new { item = infoIdx.ToString(), count = 1 });
            await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == infoIdx), TimeSpan.FromSeconds(5));
            var bagNow = (await ReadJson(await Get(http, $"api/characters/{idx}", token))).GetProperty("inventory").EnumerateArray().ToList();
            var victim = bagNow.Last(i => i.GetProperty("name").GetString() == lk.GetProperty("name").GetString());
            int victimIdx = victim.GetProperty("index").GetInt32();
            int victimSlot = int.Parse(victim.GetProperty("slot").GetString()!) - 1;
            bot.Drain<S.ItemChanged>();
            var del = await ItemCall(HttpMethod.Delete, $"api/items/{victimIdx}");
            var gone = await bot.WaitAsync<S.ItemChanged>(p => p.Link.GridType == GridType.Inventory && p.Link.Slot == victimSlot, TimeSpan.FromSeconds(5));
            Check(del.Status == HttpStatusCode.OK && del.Body.GetProperty("online").GetBoolean() && gone.Success && gone.Link.Count == 0
                  && !(await ReadJson(await Get(http, $"api/characters/{idx}", token))).GetProperty("inventory").EnumerateArray().Any(i => i.GetProperty("index").GetInt32() == victimIdx),
                "P5-6 online: delete an item from the bag; the client removes it (ItemChanged count 0)");
            Check((await ItemCall(HttpMethod.Delete, $"api/items/{victimIdx}")).Status == HttpStatusCode.NotFound, "deleting it again is 404");
        }
    }

    // An equipped item: the character's stats are recalculated and sent (StatsUpdate). Give a starter weapon and let the
    // bot put it on with the client's own move packet.
    // Try short-named weapons (the basic ones) until one can be worn at level 1.
    var weapons = (await ReadJson(await Get(http, "api/lookup/items?q=Sword", token))).EnumerateArray().Where(i => i.GetProperty("type").GetString() == "Weapon").Take(6).ToList();
    foreach (var weapon in weapons)
    {
        int weaponInfo = weapon.GetProperty("index").GetInt32();
        if ((await Post($"api/players/{idx}/give", new { item = weaponInfo.ToString(), count = 1 })).Status != HttpStatusCode.OK) continue;
        await bot.WaitAsync<S.ItemsGained>(g => g.Items.Any(i => i.InfoIndex == weaponInfo), TimeSpan.FromSeconds(5));
        // ItemsGained carries no slot (the client places items the same way the server did): read it from the character page.
        var inBag = (await ReadJson(await Get(http, $"api/characters/{idx}", token))).GetProperty("inventory").EnumerateArray()
            .First(i => i.GetProperty("name").GetString() == weapon.GetProperty("name").GetString());
        bot.Send(new C.ItemMove { FromGrid = GridType.Inventory, FromSlot = int.Parse(inBag.GetProperty("slot").GetString()!) - 1, ToGrid = GridType.Equipment, ToSlot = (int)EquipmentSlot.Weapon });
        var equipped = await bot.WaitAsync<S.ItemMove>(m => m.ToGrid == GridType.Equipment, TimeSpan.FromSeconds(5));
        if (equipped.Success) break;
    }
    var worn = (await ReadJson(await Get(http, $"api/characters/{idx}", token))).GetProperty("equipment").EnumerateArray().FirstOrDefault();
    Check(worn.ValueKind == JsonValueKind.Object, "the bot wears a weapon (given, then equipped by the client)");
    if (worn.ValueKind == JsonValueKind.Object)
    {
        int wornIdx = worn.GetProperty("index").GetInt32();
        bot.Drain<S.StatsUpdate>();
        var wornStat = await ItemCall(HttpMethod.Post, $"api/items/{wornIdx}/stats", new { stat = "MaxAC", amount = 50 });
        var wornPacket = await bot.WaitAsync<S.ItemStatsRefreshed>(p => p.GridType == GridType.Equipment, TimeSpan.FromSeconds(5));
        var statsUpdate = await bot.WaitAsync<S.StatsUpdate>(null, TimeSpan.FromSeconds(5));
        Check(wornStat.Status == HttpStatusCode.OK && wornPacket.NewStats[Stat.MaxAC] >= 50 && statsUpdate.Stats[Stat.MaxAC] >= 50,
            $"online, equipped: stat added, item and character stats sent (character MaxAC {statsUpdate.Stats[Stat.MaxAC]})");
        int wornStatIdx = wornStat.Body.GetProperty("stats").EnumerateArray().First(x => x.GetProperty("stat").GetString() == "MaxAC" && x.GetProperty("source").GetString() == "Added").GetProperty("index").GetInt32();
        int acWith = statsUpdate.Stats[Stat.MaxAC];
        bot.Drain<S.StatsUpdate>();
        await ItemCall(HttpMethod.Delete, $"api/items/{wornIdx}/stats/{wornStatIdx}");
        statsUpdate = await bot.WaitAsync<S.StatsUpdate>(null, TimeSpan.FromSeconds(5));
        Check(statsUpdate.Stats[Stat.MaxAC] == acWith - 50, "online, equipped: removing the stat lowers the character stats again");

        // Hidden stats (StatSource.Hidden): they count, but the player sees them neither on the item nor in the character's stats.
        {
            int acBefore = statsUpdate.Stats[Stat.MaxAC];
            bot.Drain<S.StatsUpdate>(); bot.Drain<S.ItemStatsRefreshed>();
            var hidden = await ItemCall(HttpMethod.Post, $"api/items/{wornIdx}/stats", new { stat = "MaxAC", amount = 33, source = "Hidden" });
            var hiddenItem = await bot.WaitAsync<S.ItemStatsRefreshed>(p => p.GridType == GridType.Equipment, TimeSpan.FromSeconds(5));
            var hiddenStats = await bot.WaitAsync<S.StatsUpdate>(null, TimeSpan.FromSeconds(5));
            var listed = hidden.Status == HttpStatusCode.OK ? hidden.Body.GetProperty("stats").EnumerateArray().FirstOrDefault(x => x.GetProperty("source").GetString() == "Hidden") : default;
            bool itemHides = hiddenItem.NewStats[Stat.MaxAC] == wornPacket.NewStats[Stat.MaxAC] - 50; // as before the hidden 33: the 50 was removed
            bool counts = hiddenStats.Stats[Stat.MaxAC] == acBefore + 33 && hiddenStats.HiddenStats != null && hiddenStats.HiddenStats[Stat.MaxAC] == 33;
            bool shown = hiddenStats.Stats.Without(hiddenStats.HiddenStats)[Stat.MaxAC] == acBefore;
            Check(listed.ValueKind == JsonValueKind.Object && listed.GetProperty("amount").GetInt32() == 33 && itemHides && counts && shown,
                $"hidden stat: the admin lists it; the item the client gets does not have it; the character's stats count it (MaxAC {acBefore} → {hiddenStats.Stats[Stat.MaxAC]}) and the client is told the hidden 33 to leave out of what it shows ({itemHides} {counts} {shown})");
            // A fresh copy of the item (as on login, trade, inspect) leaves it out too.
            var meta2 = await ItemCall(HttpMethod.Get, "api/items/meta");
            Check(meta2.Body.GetProperty("sources").EnumerateArray().Any(x => x.GetString() == "Hidden"), "the item editor offers the source Hidden");
            if (listed.ValueKind == JsonValueKind.Object)
            {
                bot.Drain<S.StatsUpdate>();
                await ItemCall(HttpMethod.Delete, $"api/items/{wornIdx}/stats/{listed.GetProperty("index").GetInt32()}");
                statsUpdate = await bot.WaitAsync<S.StatsUpdate>(null, TimeSpan.FromSeconds(5));
                Check(statsUpdate.Stats[Stat.MaxAC] == acBefore && statsUpdate.HiddenStats[Stat.MaxAC] == 0, "hidden stat removed: the character's stats are as before");
            }
        }

        // P1-24: a stat added to the worn weapon's item type in the content editor reaches the online player without a restart.
        int acBase = statsUpdate.Stats[Stat.MaxAC];
        int weaponInfoIdx = (await ItemCall(HttpMethod.Get, $"api/items/{wornIdx}")).Body.GetProperty("info").GetProperty("index").GetInt32();
        var newInfoStat = await ItemCall(HttpMethod.Post, "api/db/ItemInfoStat", new { values = new Dictionary<string, object> { ["Item"] = weaponInfoIdx, ["Stat"] = "MaxAC", ["Amount"] = 7 } });
        int infoStatIdx = newInfoStat.Body.GetProperty("row").GetProperty("index").GetInt32();
        bot.Drain<S.StatsUpdate>();
        var hotSave = await ItemCall(HttpMethod.Post, "api/db/save");
        var hot = hotSave.Body.GetProperty("hot");
        statsUpdate = await bot.WaitAsync<S.StatsUpdate>(null, TimeSpan.FromSeconds(5));
        Check(hotSave.Status == HttpStatusCode.OK && hot.GetProperty("inserted").GetInt32() == 1 && hot.GetProperty("playersRefreshed").GetInt32() >= 1
              && hot.GetProperty("errors").GetArrayLength() == 0 && statsUpdate.Stats[Stat.MaxAC] == acBase + 7,
            $"hot apply: a new item stat row is added to the running game and the online player's stats are resent (MaxAC {acBase} → {statsUpdate.Stats[Stat.MaxAC]})");
        await ItemCall(HttpMethod.Put, $"api/db/ItemInfoStat/{infoStatIdx}", new { values = new Dictionary<string, object> { ["Amount"] = 12 } });
        bot.Drain<S.StatsUpdate>();
        hot = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("hot");
        statsUpdate = await bot.WaitAsync<S.StatsUpdate>(null, TimeSpan.FromSeconds(5));
        Check(hot.GetProperty("fields").GetInt32() == 1 && statsUpdate.Stats[Stat.MaxAC] == acBase + 12, $"hot apply: changing the stat amount updates the online player again (MaxAC {statsUpdate.Stats[Stat.MaxAC]})");
        // Put the system data back: delete needs a stopped world, so set the amount to zero instead.
        await ItemCall(HttpMethod.Put, $"api/db/ItemInfoStat/{infoStatIdx}", new { values = new Dictionary<string, object> { ["Amount"] = 0 } });
        bot.Drain<S.StatsUpdate>();
        await ItemCall(HttpMethod.Post, "api/db/save");
        statsUpdate = await bot.WaitAsync<S.StatsUpdate>(null, TimeSpan.FromSeconds(5));
        Check(statsUpdate.Stats[Stat.MaxAC] == acBase, "hot apply: the stat back at zero restores the player's stats");

        // P1-24 step 2: regions and spawns. A region's text applies at once.
        var region = (await ItemCall(HttpMethod.Get, "api/db/MapRegion?pageSize=1")).Body.GetProperty("items")[0];
        int regionIdx = region.GetProperty("index").GetInt32();
        string regionDesc = (await ItemCall(HttpMethod.Get, $"api/db/MapRegion/{regionIdx}")).Body.GetProperty("row").GetProperty("Description").GetString() ?? "";
        await ItemCall(HttpMethod.Put, $"api/db/MapRegion/{regionIdx}", new { values = new Dictionary<string, object> { ["Description"] = "Hot Region" } });
        var hotRegion = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("hot");
        Check(hotRegion.GetProperty("fields").GetInt32() == 1 && hotRegion.GetProperty("restart").GetArrayLength() == 0, "hot apply: a region's description is applied while running");
        await ItemCall(HttpMethod.Put, $"api/db/MapRegion/{regionIdx}", new { values = new Dictionary<string, object> { ["Description"] = regionDesc } });
        await ItemCall(HttpMethod.Post, "api/db/save");

        // Regions on the bot's map (loaded): one used only by spawns (or by nothing), and one a safe zone or NPC uses.
        int botMap = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0].GetProperty("mapIndex").GetInt32();
        var mapRegions = (await ItemCall(HttpMethod.Get, $"api/db/MapRegion?pageSize=500&where=Map:{botMap}")).Body.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("index").GetInt32()).ToList();
        int freeRegion = -1, usedRegion = -1, arrivalRegion = -1;
        string[] setupUsers = { "SourceMovements", "NPCs", "SafeZones", "BindSafeZones", "QuestTasks" };
        foreach (int r in mapRegions.Take(120))
        {
            var d = (await ItemCall(HttpMethod.Get, $"api/db/MapRegion/{r}")).Body;
            if (d.GetProperty("row").GetProperty("RegionType").GetString() == "Area") continue;
            var children = d.GetProperty("children").EnumerateArray().Where(c => c.GetProperty("count").GetInt32() > 0).Select(c => c.GetProperty("name").GetString()).ToList();
            bool used = children.Any(setupUsers.Contains);
            bool safe = children.Contains("SafeZones") || children.Contains("BindSafeZones");
            if (safe && usedRegion < 0) usedRegion = r;
            var drawnRes = await ItemCall(HttpMethod.Get, $"api/mapview/region/{r}");
            bool drawn = drawnRes.Status == HttpStatusCode.OK;
            if (!used && freeRegion < 0 && drawn) freeRegion = r;
            else if (!used && arrivalRegion < 0 && drawn && Convert.FromBase64String(drawnRes.Body.GetProperty("cells").GetString() ?? "").Any(b => b != 0)) arrivalRegion = r;
            if (usedRegion >= 0 && freeRegion >= 0 && arrivalRegion >= 0) break;
        }
        // Area regions and castle regions are marked into the map when it is set up: still a restart. Any map will do.
        int areaRegion = -1;
        for (int pg = 1; pg <= 20 && areaRegion < 0; pg++)
        {
            var items = (await ItemCall(HttpMethod.Get, $"api/db/MapRegion?pageSize=500&page={pg}")).Body.GetProperty("items");
            if (items.GetArrayLength() == 0) break;
            areaRegion = items.EnumerateArray().Where(r => r.GetProperty("RegionType").GetString() == "Area").Select(r => r.GetProperty("index").GetInt32()).DefaultIfEmpty(-1).First();
        }
        if (areaRegion < 0)
            areaRegion = (await ItemCall(HttpMethod.Get, "api/db/CastleInfo?pageSize=50")).Body.GetProperty("items").EnumerateArray()
                .Select(c => c.GetProperty("CastleRegion")).Where(r => r.ValueKind == JsonValueKind.Object).Select(r => r.GetProperty("index").GetInt32()).DefaultIfEmpty(-1).First();
        Check(freeRegion >= 0 && usedRegion >= 0 && arrivalRegion >= 0, $"the bot's map has spawn-only regions (#{freeRegion}, #{arrivalRegion}) and a safe zone region (#{usedRegion})");
        if (freeRegion >= 0 && usedRegion >= 0 && arrivalRegion >= 0)
        {
            // Redraw the free region as a small square of walkable cells near the bot, then add a spawn there.
            var grid = (await ItemCall(HttpMethod.Get, $"api/mapview/{botMap}")).Body;
            int gw = grid.GetProperty("width").GetInt32(), gh = grid.GetProperty("height").GetInt32();
            byte[] walk = Convert.FromBase64String(grid.GetProperty("walkable").GetString()!);
            var botRow = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0];
            int bx = botRow.GetProperty("x").GetInt32(), by = botRow.GetProperty("y").GetInt32();
            byte[] cells = new byte[(gw * gh + 7) / 8];
            var chosen = new HashSet<(int, int)>();
            for (int y = Math.Max(0, by - 6); y < Math.Min(gh, by + 7); y++)
                for (int x = Math.Max(0, bx - 6); x < Math.Min(gw, bx + 7); x++)
                {
                    int bit = y * gw + x;
                    if ((walk[bit >> 3] & (1 << (bit & 7))) == 0) continue;
                    cells[bit >> 3] |= (byte)(1 << (bit & 7));
                    chosen.Add((x, y));
                }
            var put = await ItemCall(HttpMethod.Put, $"api/mapview/region/{freeRegion}", new { cells = Convert.ToBase64String(cells) });
            var monsterRow = (await ItemCall(HttpMethod.Get, "api/db/MonsterInfo?pageSize=50&q=Hen")).Body.GetProperty("items").EnumerateArray().FirstOrDefault();
            int monsterInfoIdx = monsterRow.ValueKind == JsonValueKind.Object ? monsterRow.GetProperty("index").GetInt32()
                : (await ItemCall(HttpMethod.Get, "api/db/MonsterInfo?pageSize=1")).Body.GetProperty("items")[0].GetProperty("index").GetInt32();
            var spawnRow = await ItemCall(HttpMethod.Post, "api/db/RespawnInfo", new { values = new Dictionary<string, object> { ["Monster"] = monsterInfoIdx, ["Region"] = freeRegion, ["Count"] = 4, ["Delay"] = 0 } });
            var hotSpawn = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("hot");
            Check(put.Status == HttpStatusCode.OK && spawnRow.Status == HttpStatusCode.OK && hotSpawn.GetProperty("regions").GetInt32() == 1 && hotSpawn.GetProperty("spawnsAdded").GetInt32() == 1
                  && hotSpawn.GetProperty("inserted").GetInt32() == 1 && hotSpawn.GetProperty("errors").GetArrayLength() == 0,
                $"hot apply: redrawn spawn-only region and a new spawn row are applied to the loaded map ({chosen.Count} cells)");
            int spawnIdx = spawnRow.Body.GetProperty("row").GetProperty("index").GetInt32();
            List<JsonElement> spawned = new();
            await WaitUntil(async () =>
            {
                var live = (await ItemCall(HttpMethod.Get, $"api/mapview/{botMap}/live")).Body;
                spawned = live.GetProperty("monsters").EnumerateArray().Where(m => m.TryGetProperty("spawn", out var sp) && sp.ValueKind == JsonValueKind.Number && sp.GetInt32() == spawnIdx).ToList();
                return spawned.Count >= 4;
            }, TimeSpan.FromSeconds(20));
            Check(spawned.Count == 4,
                $"hot apply: the new spawn fills its count on the running map without a restart ({spawned.Count} monsters)");
            Check(spawned.Count > 0 && spawned.All(m => chosen.Contains((m.GetProperty("x").GetInt32(), m.GetProperty("y").GetInt32()))),
                "hot apply: spawned monsters stand inside the redrawn region");

            // P1-24 step 3: NPCs move, quest areas and teleport sources are marked again, while the world runs.
            async Task<JsonElement> CellAt(int map, int x, int y) => (await ItemCall(HttpMethod.Get, $"api/mapview/{map}/cell/{x}/{y}")).Body;
            static int? RefIndex(JsonElement row, string name) => row.GetProperty(name).ValueKind == JsonValueKind.Object ? row.GetProperty(name).GetProperty("index").GetInt32() : null;
            var regionSet = mapRegions.ToHashSet();

            // An NPC of this map moves into the redrawn region next to the bot: despawned and spawned there.
            // One every player can see (NPC requirements can hide it, e.g. by level or quest).
            JsonElement npcRow = default;
            foreach (var n in (await ItemCall(HttpMethod.Get, "api/db/NPCInfo?pageSize=500")).Body.GetProperty("items").EnumerateArray()
                         .Where(n => RefIndex(n, "Region") is int rr && regionSet.Contains(rr) && rr != freeRegion).ToList())
            {
                var nd = (await ItemCall(HttpMethod.Get, $"api/db/NPCInfo/{n.GetProperty("index").GetInt32()}")).Body;
                if (nd.GetProperty("children").EnumerateArray().Any(c => c.GetProperty("name").GetString() == "Requirements" && c.GetProperty("count").GetInt32() > 0)) continue;
                npcRow = n;
                break;
            }
            Check(npcRow.ValueKind == JsonValueKind.Object, "the bot's map has an NPC");
            if (npcRow.ValueKind == JsonValueKind.Object)
            {
                int npcIdx = npcRow.GetProperty("index").GetInt32(), npcHome = RefIndex(npcRow, "Region")!.Value;
                string npcName = npcRow.GetProperty("NPCName").GetString() ?? "";
                bot.Drain<S.ObjectNPC>();
                await ItemCall(HttpMethod.Put, $"api/db/NPCInfo/{npcIdx}", new { values = new Dictionary<string, object> { ["Region"] = freeRegion } });
                var hotNpc = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("hot");
                Check(hotNpc.GetProperty("npcsRespawned").GetInt32() == 1 && hotNpc.GetProperty("restart").GetArrayLength() == 0 && hotNpc.GetProperty("errors").GetArrayLength() == 0,
                    $"hot apply: moving an NPC to another region respawns it there, no restart ({hotNpc.GetProperty("npcsRespawned").GetInt32()} respawned, {hotNpc.GetProperty("restart").GetArrayLength()} restart)");
                var npcsLive = (await ItemCall(HttpMethod.Get, $"api/mapview/{botMap}/live")).Body.GetProperty("npcs").EnumerateArray().Where(n => n.GetProperty("name").GetString() == npcName).ToList();
                Check(npcsLive.Count == 1 && chosen.Contains((npcsLive[0].GetProperty("x").GetInt32(), npcsLive[0].GetProperty("y").GetInt32())),
                    $"hot apply: the NPC stands in its new region, once ({npcsLive.Count} on the map)");
                S.ObjectNPC? seen = null;
                try { seen = await bot.WaitAsync<S.ObjectNPC>(p => p.NPCIndex == npcIdx, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
                Check(seen != null && chosen.Contains((seen.CurrentLocation.X, seen.CurrentLocation.Y)), "hot apply: the online player sees the NPC appear next to them");
                await ItemCall(HttpMethod.Put, $"api/db/NPCInfo/{npcIdx}", new { values = new Dictionary<string, object> { ["Region"] = npcHome } });
                var hotBack = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("hot");
                npcsLive = (await ItemCall(HttpMethod.Get, $"api/mapview/{botMap}/live")).Body.GetProperty("npcs").EnumerateArray().Where(n => n.GetProperty("name").GetString() == npcName).ToList();
                Check(hotBack.GetProperty("npcsRespawned").GetInt32() == 1 && npcsLive.Count == 1 && !chosen.Contains((npcsLive[0].GetProperty("x").GetInt32(), npcsLive[0].GetProperty("y").GetInt32())),
                    "hot apply: moved back, the NPC is at home again");
            }

            // A quest area set to the redrawn region is marked on its cells; set back, the marks go.
            var taskRow = (await ItemCall(HttpMethod.Get, "api/db/QuestTask?pageSize=1")).Body.GetProperty("items").EnumerateArray().FirstOrDefault();
            if (taskRow.ValueKind == JsonValueKind.Object)
            {
                int taskIdx = taskRow.GetProperty("index").GetInt32();
                object taskHome = RefIndex(taskRow, "RegionParameter") is int th ? th : null!;
                await ItemCall(HttpMethod.Put, $"api/db/QuestTask/{taskIdx}", new { values = new Dictionary<string, object> { ["RegionParameter"] = freeRegion } });
                var hotTask = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("hot");
                var marked = await CellAt(botMap, bx, by);
                Check(hotTask.GetProperty("mapsRemarked").GetInt32() >= 1 && hotTask.GetProperty("restart").GetArrayLength() == 0 && marked.GetProperty("questTasks").EnumerateArray().Any(t => t.GetInt32() == taskIdx),
                    $"hot apply: a quest area moved to another region is marked on the running map ({hotTask.GetProperty("mapsRemarked").GetInt32()} map(s) re-marked)");
                await ItemCall(HttpMethod.Put, $"api/db/QuestTask/{taskIdx}", new { values = new Dictionary<string, object> { ["RegionParameter"] = taskHome } });
                await ItemCall(HttpMethod.Post, "api/db/save");
                Check(!(await CellAt(botMap, bx, by)).GetProperty("questTasks").EnumerateArray().Any(t => t.GetInt32() == taskIdx), "hot apply: set back, the quest area marks are gone");
            }
            else Console.WriteLine("  (no quest tasks in this data: quest area check skipped)");

            // A teleport with no conditions gets the redrawn region as its source and another region of this map as
            // its destination; the bot steps onto a neighbouring cell and lands in the destination.
            var moveRow = (await ItemCall(HttpMethod.Get, "api/db/MovementInfo?pageSize=500")).Body.GetProperty("items").EnumerateArray()
                .FirstOrDefault(m => RefIndex(m, "SourceRegion") != null && RefIndex(m, "DestinationRegion") != null && RefIndex(m, "NeedItem") == null && RefIndex(m, "NeedSpawn") == null
                                     && RefIndex(m, "NeedInstance") == null && !m.GetProperty("NeedHole").GetBoolean());
            Check(moveRow.ValueKind == JsonValueKind.Object, "the data has a teleport without conditions");
            if (moveRow.ValueKind == JsonValueKind.Object)
            {
                int moveIdx = moveRow.GetProperty("index").GetInt32();
                int moveSrc = RefIndex(moveRow, "SourceRegion")!.Value, moveDst = RefIndex(moveRow, "DestinationRegion")!.Value;
                var srcMap = (await ItemCall(HttpMethod.Get, $"api/db/MapRegion/{moveSrc}")).Body.GetProperty("row");
                byte[] srcCells = Convert.FromBase64String((await ItemCall(HttpMethod.Get, $"api/mapview/region/{moveSrc}")).Body.GetProperty("cells").GetString() ?? "");
                int srcMapIdx = RefIndex(srcMap, "Map")!.Value;
                int srcW = (await ItemCall(HttpMethod.Get, $"api/mapview/{srcMapIdx}")).Body.GetProperty("width").GetInt32();
                int srcBit = Enumerable.Range(0, srcCells.Length * 8).FirstOrDefault(b => (srcCells[b >> 3] & (1 << (b & 7))) != 0, -1);
                bool srcLoaded = (await CellAt(srcMapIdx, 0, 0)).GetProperty("loaded").GetBoolean();
                byte[] arrival = Convert.FromBase64String((await ItemCall(HttpMethod.Get, $"api/mapview/region/{arrivalRegion}")).Body.GetProperty("cells").GetString()!);

                await ItemCall(HttpMethod.Put, $"api/db/MovementInfo/{moveIdx}", new { values = new Dictionary<string, object> { ["SourceRegion"] = freeRegion, ["DestinationRegion"] = arrivalRegion } });
                var hotMove = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("hot");
                Check(hotMove.GetProperty("mapsRemarked").GetInt32() >= 1 && hotMove.GetProperty("restart").GetArrayLength() == 0 && hotMove.GetProperty("errors").GetArrayLength() == 0
                      && (await CellAt(botMap, bx, by)).GetProperty("movements").EnumerateArray().Any(m => m.GetInt32() == moveIdx),
                    "hot apply: a teleport's new source region is marked on the running map, no restart");
                if (srcLoaded && srcBit >= 0)
                    Check(!(await CellAt(srcMapIdx, srcBit % srcW, srcBit / srcW)).GetProperty("movements").EnumerateArray().Any(m => m.GetInt32() == moveIdx),
                        "hot apply: the teleport's old source cells are cleared");

                // Step onto a free neighbouring cell of the source region.
                var players0 = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0];
                int px = players0.GetProperty("x").GetInt32(), py = players0.GetProperty("y").GetInt32();
                MirDirection? step = null;
                for (int dir = 0; dir < 8 && step == null; dir++)
                {
                    var to = Functions.Move(new System.Drawing.Point(px, py), (MirDirection)dir);
                    if (!chosen.Contains((to.X, to.Y))) continue;
                    var c = await CellAt(botMap, to.X, to.Y);
                    if (c.GetProperty("walkable").GetBoolean() && c.TryGetProperty("objects", out var objs) && (objs.ValueKind == JsonValueKind.Null || objs.GetArrayLength() == 0)) step = (MirDirection)dir;
                }
                Check(step != null, "a free cell of the teleport source is next to the bot");
                if (step != null)
                {
                    bot.Send(new C.Move { Direction = step.Value, Distance = 1 });
                    JsonElement landed = default;
                    bool inArrival = await WaitUntil(async () =>
                    {
                        landed = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0];
                        int bit = landed.GetProperty("y").GetInt32() * gw + landed.GetProperty("x").GetInt32();
                        return landed.GetProperty("mapIndex").GetInt32() == botMap && (arrival[bit >> 3] & (1 << (bit & 7))) != 0
                               && !chosen.Contains((landed.GetProperty("x").GetInt32(), landed.GetProperty("y").GetInt32()));
                    }, TimeSpan.FromSeconds(10));
                    Check(inArrival, $"hot apply: the player steps on the moved teleport and lands in its new destination ({landed.GetProperty("x")}, {landed.GetProperty("y")})");
                }

                await ItemCall(HttpMethod.Put, $"api/db/MovementInfo/{moveIdx}", new { values = new Dictionary<string, object> { ["SourceRegion"] = moveSrc, ["DestinationRegion"] = moveDst } });
                await ItemCall(HttpMethod.Post, "api/db/save");
                Check(!(await CellAt(botMap, bx, by)).GetProperty("movements").EnumerateArray().Any(m => m.GetInt32() == moveIdx)
                      && (!srcLoaded || srcBit < 0 || (await CellAt(srcMapIdx, srcBit % srcW, srcBit / srcW)).GetProperty("movements").EnumerateArray().Any(m => m.GetInt32() == moveIdx)),
                    "hot apply: set back, the teleport is marked on its old cells again");
            }

            // A safe zone of this map moves to the region the bot now stands in: the bot is told it is in a safe zone,
            // the cells are marked; moved back, it is told it left.
            var zoneRow = (await ItemCall(HttpMethod.Get, "api/db/SafeZoneInfo?pageSize=500")).Body.GetProperty("items").EnumerateArray()
                .FirstOrDefault(z => RefIndex(z, "Region") is int zr && regionSet.Contains(zr) && zr != arrivalRegion);
            var botNow = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items")[0];
            int sx = botNow.GetProperty("x").GetInt32(), sy = botNow.GetProperty("y").GetInt32();
            var cellNow = await CellAt(botMap, sx, sy);
            byte[] arrivalBits = Convert.FromBase64String((await ItemCall(HttpMethod.Get, $"api/mapview/region/{arrivalRegion}")).Body.GetProperty("cells").GetString()!);
            int sbit = sy * gw + sx;
            bool botInArrival = (arrivalBits[sbit >> 3] & (1 << (sbit & 7))) != 0;
            Check(zoneRow.ValueKind == JsonValueKind.Object && botInArrival && cellNow.GetProperty("safeZone").ValueKind == JsonValueKind.Null,
                "the bot's map has a safe zone, and the bot stands outside it in another region");
            if (zoneRow.ValueKind == JsonValueKind.Object && botInArrival && cellNow.GetProperty("safeZone").ValueKind == JsonValueKind.Null)
            {
                int zoneIdx = zoneRow.GetProperty("index").GetInt32(), zoneHome = RefIndex(zoneRow, "Region")!.Value;
                byte[] homeBits = Convert.FromBase64String((await ItemCall(HttpMethod.Get, $"api/mapview/region/{zoneHome}")).Body.GetProperty("cells").GetString() ?? "");
                int homeBit = Enumerable.Range(0, homeBits.Length * 8).FirstOrDefault(b => (homeBits[b >> 3] & (1 << (b & 7))) != 0 && (arrivalBits[b >> 3] & (1 << (b & 7))) == 0, -1);
                bot.Drain<S.SafeZoneChanged>();
                await ItemCall(HttpMethod.Put, $"api/db/SafeZoneInfo/{zoneIdx}", new { values = new Dictionary<string, object> { ["Region"] = arrivalRegion } });
                var hotZone = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("hot");
                Check(hotZone.GetProperty("safeZoneMaps").GetInt32() >= 1 && hotZone.GetProperty("playersSafeZoneChanged").GetInt32() == 1 && hotZone.GetProperty("restart").GetArrayLength() == 0
                      && hotZone.GetProperty("errors").GetArrayLength() == 0,
                    $"hot apply: a safe zone moved to another region is marked again on the running map, no restart ({hotZone.GetProperty("playersSafeZoneChanged").GetInt32()} player(s) affected)");
                S.SafeZoneChanged? entered = null;
                try { entered = await bot.WaitAsync<S.SafeZoneChanged>(null, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
                Check(entered?.InSafeZone == true && (await CellAt(botMap, sx, sy)).GetProperty("safeZone").GetInt32() == zoneIdx,
                    "hot apply: the player standing in the new safe zone is told they are in a safe zone");
                if (homeBit >= 0)
                    Check((await CellAt(botMap, homeBit % gw, homeBit / gw)).GetProperty("safeZone").ValueKind == JsonValueKind.Null, "hot apply: the safe zone's old cells are no longer safe");
                await ItemCall(HttpMethod.Put, $"api/db/SafeZoneInfo/{zoneIdx}", new { values = new Dictionary<string, object> { ["Region"] = zoneHome } });
                await ItemCall(HttpMethod.Post, "api/db/save");
                S.SafeZoneChanged? left = null;
                try { left = await bot.WaitAsync<S.SafeZoneChanged>(null, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
                Check(left?.InSafeZone == false && (await CellAt(botMap, sx, sy)).GetProperty("safeZone").ValueKind == JsonValueKind.Null
                      && (homeBit < 0 || (await CellAt(botMap, homeBit % gw, homeBit / gw)).GetProperty("safeZone").GetInt32() == zoneIdx),
                    "hot apply: moved back, the player is told they left and the old cells are safe again");
            }

            // An Area region is marked into the cells when the map is set up: redrawing it is listed as needing a restart.
            Check(areaRegion >= 0, $"the data has an Area or castle region (#{areaRegion})");
            if (areaRegion >= 0)
            {
            usedRegion = areaRegion;
            var usedCells = (await ItemCall(HttpMethod.Get, $"api/mapview/region/{usedRegion}")).Body.GetProperty("cells").GetString()!;
            byte[] usedBytes = Convert.FromBase64String(usedCells);
            int firstSet = Enumerable.Range(0, usedBytes.Length * 8).First(b => (usedBytes[b >> 3] & (1 << (b & 7))) != 0);
            usedBytes[firstSet >> 3] &= (byte)~(1 << (firstSet & 7));
            await ItemCall(HttpMethod.Put, $"api/mapview/region/{usedRegion}", new { cells = Convert.ToBase64String(usedBytes) });
            var hotUsed = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("hot");
            Check(hotUsed.GetProperty("regions").GetInt32() == 0 && hotUsed.GetProperty("restart").EnumerateArray().Any(r => r.GetProperty("type").GetString() == "MapRegion" && r.GetProperty("reason").GetString() == "region_in_use"),
                "hot apply: redrawing an Area or castle region is listed as needing a restart");
            usedBytes[firstSet >> 3] |= (byte)(1 << (firstSet & 7));
            await ItemCall(HttpMethod.Put, $"api/mapview/region/{usedRegion}", new { cells = Convert.ToBase64String(usedBytes) });
            await ItemCall(HttpMethod.Post, "api/db/save");
            }
            // Turn the test spawn off again (deleting needs a stopped world).
            await ItemCall(HttpMethod.Put, $"api/db/RespawnInfo/{spawnIdx}", new { values = new Dictionary<string, object> { ["Count"] = 0 } });
            await ItemCall(HttpMethod.Post, "api/db/save");
        }
    }

    // P2-11/12: the fork's monsters fight the player. A monster row (one-word name, for @monster) is given the fork's AI
    // for a moment, spawned in front of the bot with @monster, and the bot sees its attacks. Last before the kick: the hits
    // may kill the bot.
    {
        var meNow = await Me();
        int fmap = meNow.GetProperty("mapIndex").GetInt32(), fx = meNow.GetProperty("x").GetInt32(), fy = meNow.GetProperty("y").GetInt32();
        bool safe = (await ItemCall(HttpMethod.Get, $"api/mapview/{fmap}/cell/{fx}/{fy}")).Body.GetProperty("safeZone").ValueKind != JsonValueKind.Null;
        // The weakest one: a strong row (the first one-word name is Guard) kills the bot before the second fight.
        var forkRow = (await ItemCall(HttpMethod.Get, "api/db/MonsterInfo?pageSize=500&sort=Level")).Body.GetProperty("items").EnumerateArray()
            .FirstOrDefault(m => m.GetProperty("MonsterName").GetString() is string n && n.Length > 0 && !n.Contains(' ') && m.GetProperty("Level").GetInt32() >= 1
                                 && !m.GetProperty("IsBoss").GetBoolean());
        if (safe || forkRow.ValueKind != JsonValueKind.Object)
            Console.WriteLine($"  (fork monsters: the bot is in a safe zone or no one-word monster: skipped, safe={safe})");
        else
        {
            int forkIdx = forkRow.GetProperty("index").GetInt32();
            string forkName = forkRow.GetProperty("MonsterName").GetString()!;
            int forkAi = forkRow.GetProperty("AI").GetInt32();
            async Task<List<Library.Network.Packet>> Fight(int ai, TimeSpan watch, Func<List<Library.Network.Packet>, bool>? enough = null)
            {
                // The level-1 bot must live through both fights (it died in the 50 s Qitiandasheng watch once, and the
                // FireBird then had no one to attack): revive it and give it a sturdy buff first.
                await Post($"api/players/{idx}/revive", new { });
                await Post($"api/players/{idx}/buffs", new { type = "Resilience", minutes = 5, stats = new Dictionary<string, int> { ["Health"] = 5000, ["MinAC"] = 200, ["MaxAC"] = 200, ["MinMR"] = 200, ["MaxMR"] = 200 } });
                await ItemCall(HttpMethod.Put, $"api/db/MonsterInfo/{forkIdx}", new { values = new Dictionary<string, object> { ["AI"] = ai } });
                await ItemCall(HttpMethod.Post, "api/db/save");
                // @monster spawns on the cell in front of the character and does nothing when that cell is a wall (the bot
                // faced one once): turn the bot to an open, empty cell outside a safe zone first.
                var at = await Me();
                int bm = at.GetProperty("mapIndex").GetInt32();
                var here = new System.Drawing.Point(at.GetProperty("x").GetInt32(), at.GetProperty("y").GetInt32());
                foreach (MirDirection d in Enum.GetValues<MirDirection>())
                {
                    var front = Functions.Move(here, d);
                    var cell = (await ItemCall(HttpMethod.Get, $"api/mapview/{bm}/cell/{front.X}/{front.Y}")).Body;
                    if (!cell.TryGetProperty("walkable", out var w) || !w.GetBoolean()) continue;
                    if (cell.TryGetProperty("safeZone", out var sz) && sz.ValueKind != JsonValueKind.Null) continue;
                    if (cell.TryGetProperty("objects", out var objs) && objs.ValueKind == JsonValueKind.Array && objs.GetArrayLength() > 0) continue;
                    bot.Send(new C.Turn { Direction = d });
                    await Task.Delay(400);
                    break;
                }
                bot.Drain<S.ObjectMonster>(); bot.Drain<S.ObjectMagic>(); bot.Drain<S.ObjectSpell>(); bot.Drain<S.ObjectAttack>(); bot.Drain<S.ObjectRangeAttack>();
                var made = await ItemCall(HttpMethod.Post, "api/gm/run", new { character = GameCharacter, command = $"@monster {forkName} 1" });
                var seen = new List<Library.Network.Packet>();
                S.ObjectMonster? mob = null;
                try { mob = await bot.WaitAsync<S.ObjectMonster>(m => m.MonsterIndex == forkIdx, TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
                if (made.Status != HttpStatusCode.OK || mob == null)
                {
                    Console.WriteLine($"  (fork fight AI {ai}: {forkName} #{forkIdx}, @monster {(int)made.Status} {made.Body}, seen by the bot: {mob != null})");
                    return seen;
                }
                DateTime until = DateTime.UtcNow + watch;
                while (DateTime.UtcNow < until)
                {
                    try { seen.Add(await bot.WaitAsync<Library.Network.Packet>(p => p is S.ObjectMagic m && m.ObjectID == mob.ObjectID || p is S.ObjectSpell || p is S.ObjectAttack a && a.ObjectID == mob.ObjectID || p is S.ObjectRangeAttack r && r.ObjectID == mob.ObjectID, until - DateTime.UtcNow)); }
                    catch (TimeoutException) { break; }
                    if (enough != null && enough(seen)) break;
                }
                return seen;
            }
            // Qitiandasheng first: it casts every 8 s and strikes each target 1 time in 2 (always below half health), so it
            // is watched until a strike comes (10 casts: about 1 in 1000 to see none; 6 casts missed once in tweb54).
            var qitian = await Fight(164, TimeSpan.FromSeconds(80), seen => seen.OfType<S.ObjectSpell>().Any(s => s.Effect == SpellEffect.QierBian));
            Check(qitian.OfType<S.ObjectMagic>().Any(m => m.Type == MagicType.None && m.Cast) && qitian.OfType<S.ObjectSpell>().Any(s => s.Effect == SpellEffect.QierBian),
                  $"Qitiandasheng (AI 164) casts and drops a Qierbian strike on the bot ({string.Join(", ", qitian.Select(p => p is S.ObjectSpell s ? "spell " + s.Effect : p is S.ObjectMagic m ? "magic " + m.Type : p.GetType().Name))})");
            await ItemCall(HttpMethod.Post, "api/gm/run", new { character = GameCharacter, command = "@clearmap" });
            var bird = await Fight(153, TimeSpan.FromSeconds(10), seen => seen.Count > 0);
            Check(bird.OfType<S.ObjectMagic>().Any(m => m.Type is MagicType.IgyuCyclone or MagicType.IgyuScorchedEarth) || bird.OfType<S.ObjectAttack>().Any(),
                  $"FireBird (AI 153) attacks: IgyuCyclone, scorched earth or its claw ({string.Join(", ", bird.Select(p => p is S.ObjectMagic m ? "magic " + m.Type : p.GetType().Name))})");
            await ItemCall(HttpMethod.Post, "api/gm/run", new { character = GameCharacter, command = "@clearmap" });
            await ItemCall(HttpMethod.Put, $"api/db/MonsterInfo/{forkIdx}", new { values = new Dictionary<string, object> { ["AI"] = forkAi } });
            await ItemCall(HttpMethod.Post, "api/db/save");
        }
    }

    // P5-16: skills from the character page while online (learnt at once; forgetting waits for the account to be offline).
    string p516Class = (await ReadJson(await Get(http, $"api/characters/{idx}", token))).GetProperty("character").GetProperty("class").GetString()!;
    var known = (await ItemCall(HttpMethod.Get, $"api/characters/{idx}/advanced")).Body.GetProperty("skills").EnumerateArray().Select(s => s.GetProperty("index").GetInt32()).ToHashSet();
    var learnable = new List<(int Index, string Name)>();
    foreach (string q in new[] { "a", "e", "i", "o" })
        foreach (var m in (await ItemCall(HttpMethod.Get, "api/lookup/magics?q=" + q)).Body.EnumerateArray())
            if (m.GetProperty("class").GetString() == p516Class && !known.Contains(m.GetProperty("index").GetInt32()) && !learnable.Any(l => l.Index == m.GetProperty("index").GetInt32()))
                learnable.Add((m.GetProperty("index").GetInt32(), m.GetProperty("name").GetString()!));
    Check(learnable.Count >= 2, $"{learnable.Count} skills of the bot's class ({p516Class}) it does not know yet");
    // The search boxes find Chinese names too (the names the pages show, from wwwroot/data/names-zh.json).
    var zhMagic = (await ItemCall(HttpMethod.Get, "api/lookup/magics?q=" + Uri.EscapeDataString("火球"))).Body;
    var zhItem = (await ItemCall(HttpMethod.Get, "api/lookup/items?q=" + Uri.EscapeDataString("金币"))).Body;
    var zhMap = (await ItemCall(HttpMethod.Get, "api/lookup/maps?q=" + Uri.EscapeDataString("比奇"))).Body;
    Check(zhMagic.EnumerateArray().Any(m => m.GetProperty("name").GetString() == "Fire Ball") && zhItem.EnumerateArray().Any(i => i.GetProperty("name").GetString() == "Gold")
          && zhMap.GetArrayLength() > 0,
        $"searching 火球 finds Fire Ball, 金币 finds Gold, 比奇 finds {zhMap.GetArrayLength()} maps");
    bot.Drain<S.NewMagic>();
    var learnOn = await Post($"api/characters/{idx}/skills", new { magic = learnable[0].Name, level = 2 });
    var caNewMagic = await bot.WaitAsync<S.NewMagic>(m => m.Magic.InfoIndex == learnable[0].Index, TimeSpan.FromSeconds(5));
    Check(learnOn.Status == HttpStatusCode.OK && caNewMagic != null && caNewMagic.Magic.Level == 2
          && learnOn.Body.GetProperty("skills").EnumerateArray().Any(s => s.GetProperty("index").GetInt32() == learnable[0].Index && s.GetProperty("level").GetInt32() == 2),
        $"online: learn {learnable[0].Name} at level 2 from the character page; the client gets the skill at once");
    var forgetOn = await Post($"api/characters/{idx}/skills/{learnable[0].Index}/remove", new { });
    Check(forgetOn.Status == HttpStatusCode.Conflict && forgetOn.Body.GetProperty("error").GetString() == "online", "online: forgetting a skill is refused (kick first)");
    var advOn = (await ItemCall(HttpMethod.Get, $"api/characters/{idx}/advanced")).Body;
    Check(advOn.GetProperty("online").GetBoolean() && (await ItemCall(HttpMethod.Put, $"api/characters/{idx}/advanced", new { fame = 5 })).Status == HttpStatusCode.Conflict,
        "online: rebirth / fame / crafting wait for the account to be offline");

    // P5-16 ③ online: storage size, horse, companion unlock (the client is told), auto-hunt time.
    var aa = (await ItemCall(HttpMethod.Get, $"api/accounts/{accountIdx}/advanced")).Body;
    int aaStorage = aa.GetProperty("storageSize").GetInt32();
    bot.Drain<S.StorageSize>();
    var aaPut = await ItemCall(HttpMethod.Put, $"api/accounts/{accountIdx}/advanced", new { storageSize = aaStorage + 10, autoTimeSeconds = 3600, horse = "Brown" });
    var sizePkt = await bot.WaitAsync<S.StorageSize>(s => s.Size == aaStorage + 10, TimeSpan.FromSeconds(5));
    Check(aaPut.Status == HttpStatusCode.OK && sizePkt != null && aaPut.Body.GetProperty("horse").GetString() == "Brown" && aaPut.Body.GetProperty("autoTimeSeconds").GetInt64() == 3600,
        $"online: storage {aaStorage} -> {aaStorage + 10} (the client is told), brown horse, 1 hour of auto-hunt");
    Check((await ItemCall(HttpMethod.Put, $"api/accounts/{accountIdx}/advanced", new { storageSize = aa.GetProperty("minStorageSize").GetInt32() - 1 })).Status == HttpStatusCode.BadRequest
          && (await ItemCall(HttpMethod.Put, $"api/accounts/{accountIdx}/advanced", new { horse = "Dragon" })).Status == HttpStatusCode.BadRequest,
        "storage smaller than the minimum and an unknown horse are refused");
    {
        // Hunting time: the account's own allowance, adding time, a reset now (the panel is told), and every account at once.
        bot.Drain<S.ZZAutoHunt>();
        var add = await ItemCall(HttpMethod.Put, $"api/accounts/{accountIdx}/advanced", new { autoTimeAllowanceSeconds = 7200, addAutoTimeSeconds = 1800 });
        var told = await bot.WaitAsync<S.ZZAutoHunt>(p => p.TimeLeft == 5400, TimeSpan.FromSeconds(5));
        var reset = await ItemCall(HttpMethod.Put, $"api/accounts/{accountIdx}/advanced", new { resetAutoTime = true });
        var less = await ItemCall(HttpMethod.Put, $"api/accounts/{accountIdx}/advanced", new { addAutoTimeSeconds = -99999 });
        var bad = await ItemCall(HttpMethod.Put, $"api/accounts/{accountIdx}/advanced", new { autoTimeAllowanceSeconds = -2 });
        Check(add.Status == HttpStatusCode.OK && add.Body.GetProperty("autoTimeSeconds").GetInt64() == 5400 && add.Body.GetProperty("autoTimeAllowanceSeconds").GetInt64() == 7200 && told != null
              && reset.Body.GetProperty("autoTimeSeconds").GetInt64() == 7200 && reset.Body.GetProperty("autoTimeEffectiveAllowance").GetInt64() == 7200
              && less.Body.GetProperty("autoTimeSeconds").GetInt64() == 0 && bad.Status == HttpStatusCode.BadRequest,
            $"hunting time: an account's own allowance, +30 min (the panel is told), reset now gives the allowance, taking away stops at 0, a bad allowance is refused");
        var all = await ItemCall(HttpMethod.Post, "api/auto-hunt-time/all", new { addSeconds = 600 });
        var after = (await ItemCall(HttpMethod.Get, $"api/accounts/{accountIdx}/advanced")).Body;
        var summary = (await ItemCall(HttpMethod.Get, "api/auto-hunt-time")).Body;
        var none = await ItemCall(HttpMethod.Post, "api/auto-hunt-time/all", new { addSeconds = 0 });
        Check(all.Status == HttpStatusCode.OK && all.Body.GetProperty("accounts").GetInt32() >= 1 && after.GetProperty("autoTimeSeconds").GetInt64() == 600
              && summary.GetProperty("schedule").GetString() == "Monthly" && none.Status == HttpStatusCode.BadRequest,
            $"hunting time: 10 minutes given to every account; the schedule is monthly by default; nothing to do is refused ({summary})");
        await ItemCall(HttpMethod.Put, $"api/accounts/{accountIdx}/advanced", new { autoTimeAllowanceSeconds = 0, autoTimeSeconds = 3600 });
    }
    var lockedType = aa.GetProperty("companions").EnumerateArray().FirstOrDefault(c => !c.GetProperty("available").GetBoolean() && !c.GetProperty("unlocked").GetBoolean());
    int lockedIdx = lockedType.ValueKind == JsonValueKind.Object ? lockedType.GetProperty("index").GetInt32() : -1;
    if (lockedIdx >= 0)
    {
        bot.Drain<S.CompanionUnlock>();
        var unl = await ItemCall(HttpMethod.Post, $"api/accounts/{accountIdx}/companion-unlocks", new { companion = lockedIdx, unlocked = true });
        Check(unl.Status == HttpStatusCode.OK && (await bot.WaitAsync<S.CompanionUnlock>(u => u.Index == lockedIdx, TimeSpan.FromSeconds(5))) != null
              && unl.Body.GetProperty("companions").EnumerateArray().First(c => c.GetProperty("index").GetInt32() == lockedIdx).GetProperty("unlocked").GetBoolean(),
            $"online: unlock companion {lockedType.GetProperty("name").GetString()}; the adopt window is told");
        Check((await ItemCall(HttpMethod.Post, $"api/accounts/{accountIdx}/companion-unlocks", new { companion = lockedIdx, unlocked = false })).Status == HttpStatusCode.Conflict,
            "online: taking an unlock away is refused (kick first)");
    }
    var always = aa.GetProperty("companions").EnumerateArray().FirstOrDefault(c => c.GetProperty("available").GetBoolean());
    if (always.ValueKind == JsonValueKind.Object)
        Check((await ItemCall(HttpMethod.Post, $"api/accounts/{accountIdx}/companion-unlocks", new { companion = always.GetProperty("index").GetInt32(), unlocked = true })).Body.GetProperty("error").GetString() == "always_available",
            "a companion everyone may adopt cannot be unlocked");
    Check((await ItemCall(HttpMethod.Post, $"api/accounts/{accountIdx}/guild-cooldown/clear", new { })).Body.ValueKind == JsonValueKind.Object
          && (await ItemCall(HttpMethod.Get, $"api/accounts/{accountIdx}/advanced")).Body.GetProperty("guildCooldownUntil").ValueKind == JsonValueKind.Null,
        "the guild join cooldown can be cleared");

    // Chat ban while online, then kick.
    Check((await Post($"api/accounts/{accountIdx}/chat-ban", new { minutes = 5 })).Status == HttpStatusCode.OK, "chat ban an online account");
    Check((await Post($"api/characters/{idx}/kick", new { })).Status == HttpStatusCode.NoContent, "kick returns 204");
    Check(await bot.WaitClosedAsync(TimeSpan.FromSeconds(10)) && bot.DisconnectReason == DisconnectReason.Kicked, $"client is disconnected with reason Kicked (got {bot.DisconnectReason})");
    Check(await WaitUntil(async () => (await ReadJson(await Get(http, "api/players", token))).GetProperty("count").GetInt32() == 0, TimeSpan.FromSeconds(15)), "online list empties after the kick");
    // P1-25: offline, every field can be changed.
    var offline = await ItemCall(HttpMethod.Put, $"api/items/{itemIdx}", new { maxDurability = 5000, currentDurability = 4000, colour = "#123456", expireTime = "1.02:03:04" });
    Check(offline.Status == HttpStatusCode.OK && !offline.Body.GetProperty("online").GetBoolean() && offline.Body.GetProperty("maxDurability").GetInt32() == 5000
          && offline.Body.GetProperty("colour").GetString() == "#123456" && offline.Body.GetProperty("expireTime").GetString() == "1.02:03:04", "offline: max durability, colour and expiry edited");
    Check((await ItemCall(HttpMethod.Put, $"api/items/{itemIdx}", new { currentDurability = 6000 })).Status == HttpStatusCode.BadRequest, "durability above the max is refused");
    var offDel = await ItemCall(HttpMethod.Delete, $"api/items/{itemIdx}");
    Check(offDel.Status == HttpStatusCode.OK && !offDel.Body.GetProperty("online").GetBoolean() && (await ItemCall(HttpMethod.Get, $"api/items/{itemIdx}")).Status == HttpStatusCode.NotFound,
        "P5-6 offline: delete an item; it is gone");

    if (lockedIdx >= 0)
        Check((await ItemCall(HttpMethod.Post, $"api/accounts/{accountIdx}/companion-unlocks", new { companion = lockedIdx, unlocked = false })).Body
                  .GetProperty("companions").EnumerateArray().First(c => c.GetProperty("index").GetInt32() == lockedIdx).GetProperty("unlocked").GetBoolean() == false,
            "offline: the companion unlock is taken away");
    var horseOff = await ItemCall(HttpMethod.Put, $"api/accounts/{accountIdx}/advanced", new { horse = "None" });
    Check(horseOff.Status == HttpStatusCode.OK && horseOff.Body.GetProperty("horse").GetString() == "None", "offline: the horse is taken away");

    // P5-16 offline: skills, rebirth / fame / crafting, bind point and town, hermit points, cooldowns, divorce.
    var forgetOff = await ItemCall(HttpMethod.Post, $"api/characters/{idx}/skills/{learnable[0].Index}/remove", new { });
    var learnOff = await ItemCall(HttpMethod.Post, $"api/characters/{idx}/skills", new { magic = learnable[1].Index.ToString(), level = 3 });
    Check(forgetOff.Status == HttpStatusCode.OK && !forgetOff.Body.GetProperty("skills").EnumerateArray().Any(s => s.GetProperty("index").GetInt32() == learnable[0].Index)
          && learnOff.Status == HttpStatusCode.OK && learnOff.Body.GetProperty("skills").EnumerateArray().Any(s => s.GetProperty("index").GetInt32() == learnable[1].Index && s.GetProperty("level").GetInt32() == 3),
        $"offline: forget {learnable[0].Name}, learn {learnable[1].Name} at level 3");
    string caOther = p516Class == "Warrior" ? "Wizard" : "Warrior";
    var wrongClass = (await ItemCall(HttpMethod.Get, "api/lookup/magics?q=e")).Body.EnumerateArray().FirstOrDefault(m => m.GetProperty("class").GetString() == caOther);
    Check(wrongClass.ValueKind == JsonValueKind.Object && (await ItemCall(HttpMethod.Post, $"api/characters/{idx}/skills", new { magic = wrongClass.GetProperty("index").GetInt32().ToString(), level = 1 })).Body.GetProperty("error").GetString() == "wrong_class",
        "a skill of another class is refused");
    var advOff = await ItemCall(HttpMethod.Put, $"api/characters/{idx}/advanced", new { rebirth = 1, fame = 77, craftingLevel = 2, craftingExperience = 50 });
    Check(advOff.Status == HttpStatusCode.OK && advOff.Body.GetProperty("rebirth").GetInt32() == 1 && advOff.Body.GetProperty("fame").GetInt32() == 77 && advOff.Body.GetProperty("craftingLevel").GetInt32() == 2
          && (await ItemCall(HttpMethod.Put, $"api/characters/{idx}/advanced", new { rebirth = -1 })).Status == HttpStatusCode.BadRequest,
        "offline: rebirth 1, fame 77, crafting level 2 saved; a negative rebirth is refused");
    var zones = (await ItemCall(HttpMethod.Get, "api/lookup/safezones")).Body;
    // A safe zone whose map the bot may enter (no level / class limit it fails), and one it may not, if the data has one.
    int caLevel = (await ReadJson(await Get(http, $"api/characters/{idx}", token))).GetProperty("character").GetProperty("level").GetInt32();
    bool Enterable(JsonElement z) => z.GetProperty("minLevel").GetInt32() <= caLevel && (z.GetProperty("maxLevel").GetInt32() == 0 || z.GetProperty("maxLevel").GetInt32() >= caLevel)
                                     && (z.GetProperty("requiredClass").GetString() is "None" or "All" || z.GetProperty("requiredClass").GetString()!.Contains(p516Class));
    var zone = zones.EnumerateArray().Last(Enterable);
    var shut = zones.EnumerateArray().FirstOrDefault(z => !Enterable(z));
    if (shut.ValueKind == JsonValueKind.Object)
        Check((await ItemCall(HttpMethod.Post, $"api/characters/{idx}/bind", new { safeZone = shut.GetProperty("index").GetInt32() })).Body.GetProperty("error").GetString() == "map_refused",
            $"a bind point in a map the character may not enter ({shut.GetProperty("map").GetString()}, level {shut.GetProperty("minLevel").GetInt32()}+) is refused: the game could not spawn it there at login");
    var bound = await ItemCall(HttpMethod.Post, $"api/characters/{idx}/bind", new { safeZone = zone.GetProperty("index").GetInt32() });
    var toTown = await ItemCall(HttpMethod.Post, $"api/characters/{idx}/move", new { town = true });
    int townMap = toTown.Body.GetProperty("mapIndex").GetInt32();
    Check(zones.GetArrayLength() > 0 && bound.Status == HttpStatusCode.OK && bound.Body.GetProperty("bindPoint").GetProperty("index").GetInt32() == zone.GetProperty("index").GetInt32()
          && toTown.Status == HttpStatusCode.OK && toTown.Body.GetProperty("map").GetString() == zone.GetProperty("map").GetString(),
        $"offline: bind point set to {zone.GetProperty("map").GetString()} ({zones.GetArrayLength()} safe zones), then sent to town there");
    Check((await ItemCall(HttpMethod.Post, $"api/characters/{idx}/move", new { map = "no such map" })).Status == HttpStatusCode.NotFound
          && (await ItemCall(HttpMethod.Post, $"api/characters/{idx}/move", new { map = "#" + townMap, x = -1, y = 0 })).Status == HttpStatusCode.BadRequest,
        "moving to an unknown map or outside the map is refused");
    Check((await ItemCall(HttpMethod.Post, $"api/characters/{idx}/reset-points", new { })).Status == HttpStatusCode.OK
          && (await ItemCall(HttpMethod.Post, $"api/characters/{idx}/cooldowns/clear", new { })).Body.GetProperty("cooldowns").EnumerateObject().All(c => c.Value.ValueKind == JsonValueKind.Null)
          && (await ItemCall(HttpMethod.Post, $"api/characters/{idx}/divorce", new { })).Body.GetProperty("error").GetString() == "not_married",
        "offline: hermit points reset, cooldowns cleared; divorcing an unmarried character is refused");

    // The same account from a second computer (another device) while online: the first is pushed off, the password is
    // NOT changed (AccountInUseResetsPassword is off by default), and logging in again works with the same password.
    {
        await using var first = await GameBot.ConnectAsync(server.GamePort);
        var firstLogin = await first.LoginAsync(GameEmail, GamePassword, "windows-pc");
        await using var second = await GameBot.ConnectAsync(server.GamePort);
        var secondLogin = await second.LoginAsync(GameEmail, GamePassword, "mac");
        string pushed;
        try { pushed = (await first.WaitAsync<G.Disconnect>(null, TimeSpan.FromSeconds(5))).Reason.ToString(); } catch (Exception) { pushed = "no answer"; }
        S.Login retry = null;
        for (int i = 0; i < 20 && retry?.Result != LoginResult.Success; i++)
        {
            if (i > 0) await Task.Delay(250);
            retry = await second.LoginAsync(GameEmail, GamePassword, "mac");
        }
        Check(firstLogin.Result == LoginResult.Success && secondLogin.Result == LoginResult.AlreadyLoggedIn && pushed == nameof(DisconnectReason.AnotherUser) && retry.Result == LoginResult.Success,
            $"a second computer logging in to an online account pushes the first off and gets in on the next try with the same password ({secondLogin.Result}, {pushed}, {retry.Result})");
    }
    for (int i = 0; i < 20 && (await ReadJson(await Get(http, "api/accounts?filter=online&q=" + Uri.EscapeDataString(GameEmail), token))).GetProperty("items").GetArrayLength() > 0; i++) await Task.Delay(250);

    // Ban while online: disconnected as Banned, and the next login is refused.
    await using (var bot2 = await GameBot.ConnectAsync(server.GamePort))
    {
        Check((await bot2.LoginAsync(GameEmail, GamePassword)).Result == LoginResult.Success, "bot logs in again after the kick");
        var again = await bot2.StartGameAsync(idx);
        Check(again.Result == StartGameResult.Success, "bot re-enters the game");
        Check(again.StartInformation.MapIndex == townMap && again.StartInformation.Magics.Any(m => m.InfoIndex == learnable[1].Index && m.Level == 3) && !again.StartInformation.Magics.Any(m => m.InfoIndex == learnable[0].Index),
            "after the offline changes the bot starts in the town it was sent to, with the skill learnt offline and without the one forgotten");
        var ban = await Post($"api/accounts/{accountIdx}/ban", new { minutes = 30, reason = "bot test" });
        Check(ban.Status == HttpStatusCode.OK, "ban the online account");
        Check(await bot2.WaitClosedAsync(TimeSpan.FromSeconds(10)) && bot2.DisconnectReason == DisconnectReason.Banned, $"client is disconnected with reason Banned (got {bot2.DisconnectReason})");
    }
    await using (var bot3 = await GameBot.ConnectAsync(server.GamePort))
    {
        var refused = await bot3.LoginAsync(GameEmail, GamePassword);
        Check(refused.Result == LoginResult.Banned && refused.Message == "bot test", $"login while banned is refused with the reason (got {refused.Result} '{refused.Message}')");
        Check((await Post($"api/accounts/{accountIdx}/unban", new { })).Status == HttpStatusCode.OK, "unban");
        Check((await bot3.LoginAsync(GameEmail, GamePassword)).Result == LoginResult.Success, "login works again after unban");
        Check((await bot3.StartGameAsync(idx)).Result == StartGameResult.Success, "bot re-enters the game after unban");
        // Password reset while online: the session ends and only the new password works.
        Check((await Post($"api/accounts/{accountIdx}/password", new { password = "BotPass2" })).Status == HttpStatusCode.NoContent, "reset the online account's password");
        Check(await bot3.WaitClosedAsync(TimeSpan.FromSeconds(10)) && bot3.DisconnectReason == DisconnectReason.AnotherUserPassword, $"client is disconnected after the password reset (got {bot3.DisconnectReason})");
    }
    await using (var bot4 = await GameBot.ConnectAsync(server.GamePort))
    {
        Check((await bot4.LoginAsync(GameEmail, GamePassword)).Result != LoginResult.Success && (await bot4.LoginAsync(GameEmail, "BotPass2")).Result == LoginResult.Success, "game login: old password refused, new one accepted");
    }

    // P1-23: game data over the game connection, as the client does it before loading its data (Library.ClientDataReceiver).
    string botData = Path.Combine(server.Folder, "BotClientData");
    Directory.CreateDirectory(botData);
    string botDb = Path.Combine(botData, "System.db");
    File.Copy(officialDb, botDb); // a client with the full official System.db
    await using (var bot5 = await GameBot.ConnectAsync(server.GamePort))
    {
        var good = await bot5.WaitAsync<G.GoodVersion>();
        var manifest = (await ItemCall(HttpMethod.Get, "client-data/manifest.json")).Body;
        Check(good.SystemDatabaseVersion == manifest.GetProperty("dataVersion").GetString() && ClientDataReceiver.LocalVersion(botDb) != good.SystemDatabaseVersion,
            "the client learns the data version at connect and has no matching local version");
        async Task<(ClientDataReceiver Receiver, int Parts)> Fetch(GameBot b)
        {
            b.Send(ClientDataReceiver.Request(botDb));
            var receiver = new ClientDataReceiver();
            int parts = 0;
            while (true) { parts++; if (receiver.Add(await b.WaitAsync<S.ZClientDataPart>(null, TimeSpan.FromSeconds(20)))) return (receiver, parts); }
        }
        var (first, firstParts) = await Fetch(bot5);
        int firstKb = first.Total / 1024; bool firstDelta = first.Delta;
        int replaced = first.ApplyTo(botDb);
        // The official file was written with an older table layout (field lists), so the whole file is sent.
        Check(SystemDbFile.Hash(SystemDbFile.ReadPlain(botDb)) == manifest.GetProperty("contentSha256").GetString() && ClientDataReceiver.LocalVersion(botDb) == good.SystemDatabaseVersion,
            $"official System.db → {(firstDelta ? $"{replaced} changed tables" : "the whole file (different table layout)")} sent ({firstKb} KB in {firstParts} parts); the result equals the server's package");
        string olderPackage = Path.Combine(botData, "older.db");
        File.Copy(botDb, olderPackage);
        var cliSession = new Session(SessionMode.Users, botData + Path.DirectorySeparatorChar, Path.Combine(botData, "bk") + Path.DirectorySeparatorChar) { BackUp = false };
        cliSession.Initialize(typeof(ItemInfo).Assembly);
        Check(cliSession.SystemDatabaseVersion == good.SystemDatabaseVersion && cliSession.GetCollection<ItemInfo>().Count > 1000 && cliSession.GetCollection<SafeZoneInfo>().Count == 0,
            "the updated System.db loads like the client loads it, with the server's version");

        // The server announces a save; the client fetches just the changed tables.
        var anyItem = (await ItemCall(HttpMethod.Get, "api/db/ItemInfo?pageSize=1")).Body.GetProperty("items")[0];
        int anyItemIdx = anyItem.GetProperty("index").GetInt32();
        int oldPrice = (await ItemCall(HttpMethod.Get, $"api/db/ItemInfo/{anyItemIdx}")).Body.GetProperty("row").GetProperty("Price").GetInt32();
        await ItemCall(HttpMethod.Put, $"api/db/ItemInfo/{anyItemIdx}", new { values = new Dictionary<string, object> { ["Price"] = oldPrice + 1 } });
        string newVersion = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("version").GetString()!;
        var announced = await bot5.WaitAsync<S.ZClientDataAvailable>(null, TimeSpan.FromSeconds(10));
        Check(announced.DataVersion == newVersion, $"after a save, connected clients are told the new data version ({newVersion})");
        Check(!announced.HotReload, "by default clients load the new data at the next login (decision 12 ③ switch off)");
        await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["ClientDataHotReload"] = true } });
        await ItemCall(HttpMethod.Put, $"api/db/ItemInfo/{anyItemIdx}", new { values = new Dictionary<string, object> { ["Price"] = oldPrice + 2 } });
        string hotVersion = (await ItemCall(HttpMethod.Post, "api/db/save")).Body.GetProperty("version").GetString()!;
        var hotAnnounced = await bot5.WaitAsync<S.ZClientDataAvailable>(a => a.DataVersion == hotVersion, TimeSpan.FromSeconds(10));
        Check(hotAnnounced.HotReload, "with ClientDataHotReload on, clients are told to load the new rows in game");
        await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["ClientDataHotReload"] = false } });
        await Task.Delay(TimeSpan.FromSeconds(5.5)); // one request per 5 seconds per connection
        var (second, secondParts) = await Fetch(bot5);
        int secondKb = second.Total / 1024; bool secondDelta = second.Delta;
        int replaced2 = second.ApplyTo(botDb);
        var manifest2 = (await ItemCall(HttpMethod.Get, "client-data/manifest.json")).Body;
        Check(secondDelta && replaced2 == 2 && SystemDbFile.Hash(SystemDbFile.ReadPlain(botDb)) == manifest2.GetProperty("contentSha256").GetString(),
            $"the update after a save carries only the changed tables ({replaced2}: item table and version stamp; {secondKb} KB in {secondParts} part(s), delta={secondDelta})");

        // The same over HTTP: the delta for an older copy.
        File.Copy(olderPackage, botDb, true);
        var deltaRequest = new HttpRequestMessage(HttpMethod.Post, "client-data/delta") { Content = new StringContent(SystemDbFile.Parse(SystemDbFile.ReadPlain(botDb)).Fingerprint()) };
        var deltaResponse = await http.SendAsync(deltaRequest);
        byte[] delta = await deltaResponse.Content.ReadAsByteArrayAsync();
        byte[] applied = SystemDbFile.Parse(SystemDbFile.ReadPlain(botDb)).Apply(delta);
        Check(deltaResponse.StatusCode == HttpStatusCode.OK && SystemDbFile.Hash(applied) == manifest2.GetProperty("contentSha256").GetString(),
            $"HTTP: POST /client-data/delta with the client's hashes gives the changed tables ({deltaResponse.Headers.GetValues("X-Changed-Tables").First()}), and applying them gives the package");
        var badLayout = new HttpRequestMessage(HttpMethod.Post, "client-data/delta") { Content = new StringContent("Header=0000\nItemInfo=1") };
        Check((await http.SendAsync(badLayout)).StatusCode == HttpStatusCode.Conflict, "HTTP: a different table layout gets 409 full_required");
        await ItemCall(HttpMethod.Put, $"api/db/ItemInfo/{anyItemIdx}", new { values = new Dictionary<string, object> { ["Price"] = oldPrice } });
        await ItemCall(HttpMethod.Post, "api/db/save");
    }

    // P2-8: GM commands in game (fork names and Chinese names). An in-game admin logs in with a character name and the
    // master password. Its account has a second character that is deleted, for @恢复误删.
    const string GmEmail = "gm@test.local", GmPassword = "GmPass1", GmCharacter = "WebGM", OldCharacter = "WebOld";
    await using (var reg = await GameBot.ConnectAsync(server.GamePort))
    {
        Check(await reg.RegisterAsync(GmEmail, GmPassword) == NewAccountResult.Success && (await reg.LoginAsync(GmEmail, GmPassword)).Result == LoginResult.Success,
            "GM test account registered");
        await reg.CreateCharacterAsync(GmCharacter, MirClass.Wizard);
        var old = await reg.CreateCharacterAsync(OldCharacter, MirClass.Taoist);
        reg.Send(new C.DeleteCharacter { CharacterIndex = old.Character.CharacterIndex, CheckSum = "" });
        Check((await reg.WaitAsync<S.DeleteCharacter>()).Result == DeleteCharacterResult.Success, "a second character is deleted");
    }
    await using (var gm = await GameBot.ConnectAsync(server.GamePort))
    {
        // The registering connection may still be open on the server for a moment: an admin login then gets
        // AlreadyLoggedIn and the old connection is closed, so try again.
        var gmLogin = await gm.LoginAsync(GmCharacter, MasterPassword);
        for (int attempt = 0; attempt < 5 && gmLogin.Result == LoginResult.AlreadyLoggedIn; attempt++)
        {
            await Task.Delay(1000);
            gmLogin = await gm.LoginAsync(GmCharacter, MasterPassword);
        }
        int gmIdx = gmLogin.Characters?.FirstOrDefault(c => c.CharacterName == GmCharacter)?.CharacterIndex ?? -1;
        Check(gmLogin.Result == LoginResult.Success && gmIdx > 0 && (await gm.StartGameAsync(gmIdx)).Result == StartGameResult.Success,
            $"in-game admin logs in with the character name and the master password ({gmLogin.Result})");
        async Task<string> Gm(GameBot b, string text)
        {
            b.Drain<S.Chat>();
            b.Send(new C.Chat { Text = text, LinkedItemIndexes = new List<int>() });
            var lines = new List<string>();
            try { lines.Add((await b.WaitAsync<S.Chat>(null, TimeSpan.FromSeconds(5))).Text); } catch (TimeoutException) { }
            await Task.Delay(300);
            lines.AddRange(b.Drain<S.Chat>().Select(c => c.Text));
            return string.Join("\n", lines);
        }

        string stats = await Gm(gm, "@在线统计");
        Check(stats.Contains("在线角色 1") && stats.Contains("连接"), $"@在线统计: {stats}");
        string list = await Gm(gm, "@在线角色");
        Check(list.Contains(GmCharacter), $"@在线角色 lists the online characters: {list}");
        string info = await Gm(gm, $"@角色信息 {GameCharacter}");
        Check(info.Contains(GameCharacter) && info.Contains("离线") && info.Contains("账号 " + GameEmail), $"@角色信息 summarises an offline character: {info}");
        await Gm(gm, "@等级 30");
        Check(await WaitUntil(async () => (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items").EnumerateArray().Any(p => p.GetProperty("name").GetString() == GmCharacter && p.GetProperty("level").GetInt32() == 30), TimeSpan.FromSeconds(5)),
            "the Chinese name @等级 runs @LEVEL");
        string gmToggle = await Gm(gm, "@GM");
        Check(!gmToggle.Contains("does not exist"), $"the fork's name @GM runs @GAMEMASTER ({gmToggle})");
        string rebirth = await Gm(gm, "@转生等级 2");
        Check(rebirth.Contains("转生等级已设为 2"), $"@转生等级: {rebirth}");
        string accInfo = await Gm(gm, $"@账号信息 {GameEmail}");
        Check(accInfo.Contains("注册日期") && accInfo.Contains("在线状态"), $"@账号信息 summarises an account (fork command): {accInfo}");
        string online2 = await Gm(gm, "@PLAYERONLINE");
        Check(online2.Contains(GmCharacter), $"the fork's name @PLAYERONLINE runs @在线角色: {online2}");
        string rebirth2 = await Gm(gm, "@重生等级 2");
        Check(rebirth2.Contains("转生等级已设为 2"), $"the fork's name @重生等级 runs @转生等级: {rebirth2}");
        string help = await Gm(gm, "@命令列表");
        Check(help.Contains("在线统计") && help.Contains("MOVE(") && help.Contains("地图") && help.Contains("LEVEL("), "@命令列表 lists the commands with their other names");

        // P2-5: the fork's refund commands (upstream already has give/take).
        async Task<List<S.CurrencyChanged>> Currency(string text)
        {
            gm.Drain<S.CurrencyChanged>();
            await Gm(gm, text);
            return gm.Drain<S.CurrencyChanged>().ToList();
        }
        var refund1 = await Currency($"@退还元宝 {GmCharacter} 50");
        var removed20 = await Currency($"@撤销充值 {GmCharacter} 20");
        Check(refund1.Count == 1 && removed20.Count == 1 && removed20[0].CurrencyIndex == refund1[0].CurrencyIndex && removed20[0].Amount == refund1[0].Amount - 20,
            $"@退还元宝 50 then @撤销充值 20 change the game gold ({(refund1.Count > 0 ? refund1[0].Amount : -1)} -> {(removed20.Count > 0 ? removed20[0].Amount : -1)})");
        var hunt1 = await Currency($"@退还赏金 {GmCharacter} 7");
        var hunt2 = await Currency($"@REFUNDHUNTGOLD {GmCharacter} 7");
        Check(hunt1.Count == 1 && hunt2.Count == 1 && hunt1[0].CurrencyIndex != refund1.FirstOrDefault()?.CurrencyIndex && hunt2[0].Amount == hunt1[0].Amount + 7,
            "@退还赏金 / @REFUNDHUNTGOLD add hunt gold");
        // P2-10 ItemSummonedMonsterLifetime: a boss summoned by a whistle (MapSummoning) despawns after the lifetime.
        {
            static int? StatItem(JsonElement row) => row.GetProperty("Item").ValueKind == JsonValueKind.Object ? row.GetProperty("Item").GetProperty("index").GetInt32() : null;
            var statRows = new List<JsonElement>();
            for (int page = 1; ; page++)
            {
                var body = (await ItemCall(HttpMethod.Get, $"api/db/ItemInfoStat?pageSize=500&page={page}")).Body;
                statRows.AddRange(body.GetProperty("items").EnumerateArray());
                if (page * 500 >= body.GetProperty("total").GetInt32()) break;
            }
            string? whistle = null, whistleInfo = ""; int whistleIdx = 0;
            foreach (var r in statRows.Where(r => r.GetProperty("Stat").ToString() == "MapSummoning" && r.GetProperty("Amount").GetInt32() > 0 && StatItem(r) != null))
            {
                var row = (await ItemCall(HttpMethod.Get, $"api/db/ItemInfo/{StatItem(r)}")).Body.GetProperty("row");
                if (row.GetProperty("ItemType").ToString() is not ("Consumable" or "1") || row.GetProperty("Shape").GetInt32() != 18) continue;
                whistle = row.GetProperty("ItemName").GetString()?.Replace(" ", "");
                whistleIdx = StatItem(r)!.Value;
                whistleInfo = $"needs {row.GetProperty("RequiredType")} {row.GetProperty("RequiredAmount")}, class {row.GetProperty("RequiredClass")}";
                break;
            }
            await Gm(gm, $"@LEVEL {GmCharacter} 100"); // the whistle may need a high level
            if (whistle == null) Check(false, "an item that summons a boss (MapSummoning) in the official data");
            else
            {
                // Boss monster indexes: the whistle summons one of them next to the user (whether it is announced is random).
                var bossIdx = new HashSet<int>();
                for (int page = 1; ; page++)
                {
                    var body = (await ItemCall(HttpMethod.Get, $"api/db/MonsterInfo?pageSize=500&page={page}")).Body;
                    foreach (var m in body.GetProperty("items").EnumerateArray())
                        if (m.GetProperty("IsBoss").GetBoolean()) bossIdx.Add(m.GetProperty("index").GetInt32());
                    if (page * 500 >= body.GetProperty("total").GetInt32()) break;
                }
                await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["ItemSummonedMonsterLifetime"] = "00:00:03" } });
                var mapNames = (await ItemCall(HttpMethod.Get, "api/db/MapInfo?pageSize=30")).Body.GetProperty("items").EnumerateArray()
                    .Select(m => m.GetProperty("FileName").GetString()).Where(n => !string.IsNullOrEmpty(n)).ToList();
                // Remember where the GM is, to move back afterwards (later checks need a map with monsters).
                int homeMap = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items").EnumerateArray().First(p => p.GetProperty("name").GetString() == GmCharacter).GetProperty("mapIndex").GetInt32();
                string? homeFile = (await ItemCall(HttpMethod.Get, $"api/db/MapInfo/{homeMap}")).Body.GetProperty("row").GetProperty("FileName").GetString();
                uint summoned = 0; string usedOn = "", lastUse = "";
                foreach (string mapName in mapNames)
                {
                    gm.Drain<S.Chat>();
                    gm.Send(new C.Chat { Text = $"@MOVE {mapName}", LinkedItemIndexes = new List<int>() });
                    await Task.Delay(800);
                    gm.Drain<S.ItemsGained>();
                    gm.Send(new C.Chat { Text = $"@MAKE {whistle} 1", LinkedItemIndexes = new List<int>() });
                    await gm.WaitAsync<S.ItemsGained>(null, TimeSpan.FromSeconds(5));
                    gm.Drain<S.ItemSort>();
                    gm.Send(new C.ItemSort { Grid = GridType.Inventory });
                    var bag = (await gm.WaitAsync<S.ItemSort>(null, TimeSpan.FromSeconds(5))).Items;
                    var whistleItem = bag.FirstOrDefault(i => i.InfoIndex == whistleIdx);
                    if (whistleItem == null) { lastUse = $"whistle not in the bag ({bag.Count} items)"; continue; }
                    await Task.Delay(500);
                    gm.Drain<S.ObjectMonster>(); gm.Drain<S.ObjectRemove>(); gm.Drain<S.Chat>(); gm.Drain<S.ItemChanged>();
                    gm.Send(new C.ItemUse { Link = new CellLinkInfo { GridType = GridType.Inventory, Slot = whistleItem.Slot, Count = 1 } });
                    await Task.Delay(700);
                    lastUse = $"slot {whistleItem.Slot}: " + string.Join(",", gm.Drain<S.ItemChanged>().Select(c => c.Success)) + " " + string.Join(" / ", gm.Drain<S.Chat>().Select(c => c.Text));
                    var boss = gm.Drain<S.ObjectMonster>().FirstOrDefault(m => bossIdx.Contains(m.MonsterIndex));
                    if (boss != null) { summoned = boss.ObjectID; usedOn = mapName; break; }
                }
                bool despawned = false;
                if (summoned != 0)
                {
                    var until = DateTime.UtcNow.AddSeconds(8);
                    while (!despawned && DateTime.UtcNow < until)
                    {
                        despawned = gm.Drain<S.ObjectRemove>().Any(r => r.ObjectID == summoned);
                        if (!despawned) await Task.Delay(250);
                    }
                }
                await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["ItemSummonedMonsterLifetime"] = "00:00:00" } });
                if (homeFile != null)
                {
                    gm.Drain<S.ObjectMonster>();
                    await Gm(gm, $"@MOVE {homeFile}"); await Task.Delay(1500);
                    // MaxViewRange 40 (4K screens): monsters beyond the old 18 cells are sent too, and none beyond 40.
                    var seen = gm.Drain<S.ObjectMonster>();
                    var live = (await ItemCall(HttpMethod.Get, $"api/mapview/{homeMap}/live")).Body;
                    var gmAt = live.GetProperty("players").EnumerateArray().First(p => p.GetProperty("name").GetString() == GmCharacter);
                    int mx = gmAt.GetProperty("x").GetInt32(), my = gmAt.GetProperty("y").GetInt32();
                    int Dist(int x, int y) => Math.Max(Math.Abs(x - mx), Math.Abs(y - my));
                    int liveFar = live.GetProperty("monsters").EnumerateArray().Count(m => Dist(m.GetProperty("x").GetInt32(), m.GetProperty("y").GetInt32()) is > 20 and <= 38);
                    int seenFar = seen.Count(m => Dist(m.Location.X, m.Location.Y) > 18);
                    int seenMax = seen.Count == 0 ? 0 : seen.Max(m => Dist(m.Location.X, m.Location.Y));
                    Check(liveFar == 0 ? seen.Count > 0 : seenFar > 0 && seenMax <= 40,
                        $"view range 40: monsters 19-40 cells away reach the client ({seen.Count} sent, {seenFar} beyond 18, farthest {seenMax}; {liveFar} on the map 21-38 away)");
                }
                Check(summoned != 0 && despawned,
                    $"ItemSummonedMonsterLifetime 3s: the boss summoned by {whistle} on {usedOn} despawns (summoned {summoned != 0}, despawned {despawned}; item {whistleInfo}; last use: {lastUse})");
            }
        }

        string zeroRefund = await Gm(gm, $"@退还元宝 {GmCharacter} 0");
        Check(zeroRefund.Contains("Invalid Parameters"), $"a refund of 0 is refused ({zeroRefund})");

        // P2-3: bag sort order. Two stackable potions whose name order is the reverse of their database order.
        var allItems = new List<JsonElement>();
        for (int page = 1; ; page++)
        {
            var pageBody = (await ItemCall(HttpMethod.Get, $"api/db/ItemInfo?pageSize=500&page={page}")).Body;
            allItems.AddRange(pageBody.GetProperty("items").EnumerateArray());
            if (page * 500 >= pageBody.GetProperty("total").GetInt32()) break;
        }
        string Stripped(JsonElement r) => (r.GetProperty("ItemName").GetString() ?? "").Replace(" ", "");
        var potions = allItems.Where(r => (r.GetProperty("ItemType").ToString() is "Consumable" or "1") && r.GetProperty("StackSize").GetInt32() > 2
                                          && Stripped(r).Length > 0 && Stripped(r).All(char.IsAsciiLetterOrDigit)
                                          && allItems.First(o => string.Equals(Stripped(o), Stripped(r), StringComparison.OrdinalIgnoreCase)).GetProperty("index").GetInt32() == r.GetProperty("index").GetInt32())
                              .OrderBy(r => r.GetProperty("index").GetInt32()).ToList();
        (JsonElement A, JsonElement B)? pair = null;
        for (int i = 0; i < potions.Count && pair == null; i++)
            for (int j = i + 1; j < potions.Count && pair == null; j++)
                if (string.CompareOrdinal(Stripped(potions[i]), Stripped(potions[j])) > 0 && string.Compare(potions[i].GetProperty("ItemName").GetString(), potions[j].GetProperty("ItemName").GetString(), StringComparison.CurrentCulture) > 0)
                    pair = (potions[i], potions[j]);
        if (pair == null) Check(false, "two potions to test the sort order with");
        else
        {
            int lowIdx = pair.Value.A.GetProperty("index").GetInt32(), highIdx = pair.Value.B.GetProperty("index").GetInt32();
            await Gm(gm, $"@MAKE {Stripped(pair.Value.A)} 1");
            await Gm(gm, $"@MAKE {Stripped(pair.Value.B)} 1");
            await Gm(gm, $"@MAKE {Stripped(pair.Value.A)} 1"); // a second partial stack: the sort merges it
            async Task<List<ClientUserItem>> Sorted()
            {
                gm.Drain<S.ItemSort>();
                gm.Send(new C.ItemSort { Grid = GridType.Inventory });
                return (await gm.WaitAsync<S.ItemSort>(null, TimeSpan.FromSeconds(5))).Items.OrderBy(i => i.Slot).ToList();
            }
            List<int> Order(List<ClientUserItem> items) => items.Where(i => i.InfoIndex == lowIdx || i.InfoIndex == highIdx).Select(i => i.InfoIndex).ToList();
            var sortedByName = await Sorted();
            Check(Order(sortedByName).SequenceEqual(new[] { highIdx, lowIdx }) && sortedByName.First(i => i.InfoIndex == lowIdx).Count == 2,
                $"bag sort by default (upstream): by name, partial stacks merged ({string.Join(",", Order(sortedByName))})");
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["ItemSortByDatabaseOrder"] = true } });
            var sortedByIndex = await Sorted();
            Check(Order(sortedByIndex).SequenceEqual(new[] { lowIdx, highIdx }) && sortedByIndex.First(i => i.InfoIndex == lowIdx).Count == 2,
                $"ItemSortByDatabaseOrder: by database order, partial stacks merged ({string.Join(",", Order(sortedByIndex))})");
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["ItemSortByDatabaseOrder"] = false } });
        }

        // @找怪物: a monster out of view on the GM's map.
        var gmRow = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items").EnumerateArray().First(p => p.GetProperty("name").GetString() == GmCharacter);
        int gmMap = gmRow.GetProperty("mapIndex").GetInt32(), gx = gmRow.GetProperty("x").GetInt32(), gy = gmRow.GetProperty("y").GetInt32();
        var far = (await ItemCall(HttpMethod.Get, $"api/mapview/{gmMap}/live")).Body.GetProperty("monsters").EnumerateArray()
            .Where(m => Math.Max(Math.Abs(m.GetProperty("x").GetInt32() - gx), Math.Abs(m.GetProperty("y").GetInt32() - gy)) > 18)
            .Select(m => m.GetProperty("name").GetString()).FirstOrDefault(n => !string.IsNullOrEmpty(n) && !n.Contains(' '));
        Check(far != null, "a monster is out of the GM's view");
        if (far != null)
        {
            string found = await Gm(gm, $"@找怪物 {far}");
            var gmMoved = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items").EnumerateArray().First(p => p.GetProperty("name").GetString() == GmCharacter);
            Check(found.Contains("已传送到") && (gmMoved.GetProperty("x").GetInt32() != gx || gmMoved.GetProperty("y").GetInt32() != gy), $"@找怪物 teleports next to it: {found}");
        }
        // Spawns refill the map straight away, so count what the command removed.
        // @找怪物 may have moved the GM to another map: count on the map the GM is on now.
        int gmMapNow = (await ItemCall(HttpMethod.Get, "api/players")).Body.GetProperty("items").EnumerateArray().First(p => p.GetProperty("name").GetString() == GmCharacter).GetProperty("mapIndex").GetInt32();
        int monstersBefore = (await ItemCall(HttpMethod.Get, $"api/mapview/{gmMapNow}/live")).Body.GetProperty("monsters").GetArrayLength();
        // The map may hold only guards, which the command keeps: put ten ordinary monsters there first (the guards may kill some at once).
        string made = await Gm(gm, "@monster Chicken 10");
        string cleared = await Gm(gm, "@清理怪物");
        var removed = System.Text.RegularExpressions.Regex.Match(cleared, @"已清理当前地图 (\d+) 只");
        Check(removed.Success && int.Parse(removed.Groups[1].Value) > 0 && int.Parse(removed.Groups[1].Value) <= monstersBefore + 100, // a few may spawn between the two calls
            $"@清理怪物 removes the map's monsters ({cleared}; {monstersBefore} on the map before, map {gmMapNow}, @monster: {made})");
        {
            // Web admin: clear a map (after @清理怪物, which empties the bot's map anyway).
            var mob = (await ReadJson(await Get(http, "api/lookup/monsters?q=a", token))).EnumerateArray().FirstOrDefault(m => !m.GetProperty("boss").GetBoolean());
            var online = (await ReadJson(await Get(http, "api/players", token))).GetProperty("items").EnumerateArray().FirstOrDefault();
            if (mob.ValueKind == JsonValueKind.Object && online.ValueKind == JsonValueKind.Object)
            {
                var spawnedHere = await Post($"api/players/{online.GetProperty("index").GetInt32()}/spawn", new { monster = mob.GetProperty("index").GetInt32().ToString(), count = 2 });
                var clearMap = await Post("api/world/clear-monsters", new { map = online.GetProperty("mapIndex").GetInt32() });
                Check(spawnedHere.Status == HttpStatusCode.OK && clearMap.Status == HttpStatusCode.OK && clearMap.Body.GetProperty("cleared").GetInt32() >= 2,
                    $"clear a map: the monsters on the player's map are removed ({clearMap.Body.GetProperty("cleared").GetInt32()} cleared)");
            }
        }
        Check((await Gm(gm, "@保存数据库")).Contains("已开始保存"), "@保存数据库 starts a save");

        // Logins: an account ban by seconds, and admin-only login.
        Check((await Gm(gm, $"@禁止登录 {GmEmail} 60")).Contains("不能封禁自己"), "@禁止登录 refuses the admin's own account");
        string banned = await Gm(gm, $"@禁止登录 {GameEmail} 60");
        await using (var p1 = await GameBot.ConnectAsync(server.GamePort))
            Check(banned.Contains("已禁止") && (await p1.LoginAsync(GameEmail, "BotPass2")).Result == LoginResult.Banned, $"@禁止登录 account 60: the account cannot log in ({banned})");
        await Gm(gm, $"@禁止登录 {GameEmail} 0");
        await Gm(gm, "@仅限管理员登录 true");
        await using (var p2 = await GameBot.ConnectAsync(server.GamePort))
            Check((await p2.LoginAsync(GameEmail, "BotPass2")).Result != LoginResult.Success, "@仅限管理员登录 true: players cannot log in");
        await Gm(gm, "@仅限管理员登录 false");
        // P2-10 ConnectionLimit: with more connections open than the limit, players are refused, admins are not.
        await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["ConnectionLimit"] = 1 } });
        await using (var pl = await GameBot.ConnectAsync(server.GamePort))
            Check((await pl.LoginAsync(GameEmail, "BotPass2")).Result == LoginResult.Disabled, "ConnectionLimit 1 with 2 connections open: a player login is refused");
        await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["ConnectionLimit"] = 0 } });
        await using (var p3 = await GameBot.ConnectAsync(server.GamePort))
        {
            Check((await p3.LoginAsync(GameEmail, "BotPass2")).Result == LoginResult.Success, "after @禁止登录 0 and @仅限管理员登录 false the player logs in again");
        }

        string restored = await Gm(gm, $"@恢复误删 {OldCharacter}");
        Check(restored.Contains("已恢复角色 " + OldCharacter), $"@恢复误删 restores a deleted character: {restored}");
        Check((await Gm(gm, $"@恢复误删 {OldCharacter}")).Contains("没有已删除的角色"), "restoring it twice is refused");

        // @身份 / @修改密码 / @修改配置 (decision 13, added 2026-12-23). The GM signed in with the master password (超级管理员).
        int AccountLevel(JsonElement a) => a.GetProperty("account").GetProperty("gmLevel").GetInt32();
        string gmSetLevel = await Gm(gm, $"@身份 {GameEmail} 运营者");
        Check(gmSetLevel.Contains("已设为 运营者") && AccountLevel((await ItemCall(HttpMethod.Get, $"api/accounts/{accountIdx}")).Body) == 2, $"@身份 sets an account's GM level ({gmSetLevel})");
        Check((await Gm(gm, $"@身份 {GameEmail} 2")).Contains("已设为 运营者") && (await Gm(gm, $"@身份 {GameEmail} true")).Contains("已设为 管理员"), "@身份 takes a number or true/false too");
        Check((await Gm(gm, $"@身份 {GameEmail} 超级管理员")).Contains("只能设置比自己低"), "@身份 cannot give the GM's own level");
        Check((await Gm(gm, $"@身份 {GmEmail} 0")).Contains("不能修改自己"), "@身份 cannot change the GM's own account");
        Check((await Gm(gm, $"@身份 {GameEmail} 国王")).Contains("级别不正确"), "@身份 rejects an unknown level");
        await Gm(gm, $"@管理 {GameEmail} 普通玩家");
        Check(AccountLevel((await ItemCall(HttpMethod.Get, $"api/accounts/{accountIdx}")).Body) == 0, "@管理 is the fork's other name for @身份");

        // P2-17 ②: monster siege on the GM's map.
        var siegeMob = (await ItemCall(HttpMethod.Get, "api/db/MonsterInfo?pageSize=500&sort=Level")).Body.GetProperty("items").EnumerateArray()
            .FirstOrDefault(m => m.GetProperty("MonsterName").GetString() is string n && n.Length > 0 && !n.Contains(' ') && m.GetProperty("Level").GetInt32() >= 1 && !m.GetProperty("IsBoss").GetBoolean());
        if (siegeMob.ValueKind == JsonValueKind.Object)
        {
            string siegeName = siegeMob.GetProperty("MonsterName").GetString()!;
            string notStarted = await Gm(gm, "@结束怪物攻城");
            string begin = await Gm(gm, "@开启怪物攻城");
            string twice = await Gm(gm, "@开始怪物攻城");
            string spawn = await Gm(gm, $"@怪物攻城 {siegeName} 3 4");
            string siegeBadCount = await Gm(gm, $"@怪物攻城 {siegeName} 0");
            string end = await Gm(gm, "@结束怪物攻城");
            Check(notStarted.Contains("还没有开始") && begin.Contains("怪物攻城开始") && begin.Contains("魔物大军") && twice.Contains("已经在")
                  && spawn.Contains("× 3") && siegeBadCount.Contains("1-500") && end.Contains("清理攻城怪 3 只") && end.Contains("击退了魔物大军"),
                  $"P2-17 ②: @开启怪物攻城 / @怪物攻城 / @结束怪物攻城 start a siege (guards leave, everyone told), spawn 3 and clear them ({begin.Replace('\n', ' ')} / {spawn} / {end.Replace('\n', ' ')})");
        }
        else Console.WriteLine("  (P2-17 ②: no plain monster: skipped)");

        // P2-17 ① ③: @大BOSS暴击 and @屏蔽掉落 / @批量屏蔽掉落 (fork).
        string critShown = await Gm(gm, "@大BOSS暴击");
        string critSet = await Gm(gm, "@大BOSS暴击 5");
        string critBad = await Gm(gm, "@大BOSS暴击 500");
        string critShownAfter = await Gm(gm, "@大BOSS暴击");
        await Gm(gm, "@大BOSS暴击 1");
        Check(critShown.Contains("1%") && critSet.Contains("改为 5%") && critBad.Contains("用法") && critShownAfter.Contains("5%"),
              $"P2-17 ①: @大BOSS暴击 shows and sets the big-boss crit chance, 0-100 ({critShown} / {critSet})");
        var dropItems = (await ItemCall(HttpMethod.Get, "api/db/ItemInfo?pageSize=20&desc=true")).Body.GetProperty("items").EnumerateArray().Reverse().ToList();
        // Names used by one item only: the commands take a name, and several items share some (Containment).
        var lastTwo = new List<JsonElement>();
        foreach (var cand in Enumerable.Reverse(dropItems))
        {
            if (cand.GetProperty("ItemName").GetString() is not string cn || cn.Length == 0 || cn.Contains(' ')) continue;
            int same = (await ItemCall(HttpMethod.Get, $"api/db/ItemInfo?q={Uri.EscapeDataString(cn)}&pageSize=500")).Body.GetProperty("items").EnumerateArray()
                .Count(i => string.Equals(i.GetProperty("ItemName").GetString(), cn, StringComparison.OrdinalIgnoreCase));
            if (same != 1) continue;
            lastTwo.Insert(0, cand);
            if (lastTwo.Count == 2) break;
        }
        if (lastTwo.Count == 2)
        {
            string firstName = lastTwo[0].GetProperty("ItemName").GetString()!;
            int firstIdx = lastTwo[0].GetProperty("index").GetInt32(), lastIdx = lastTwo[1].GetProperty("index").GetInt32();
            async Task<bool> Blocked(int idx) => (await ItemCall(HttpMethod.Get, $"api/db/ItemInfo/{idx}")).Body.GetProperty("row").GetProperty("BlockMonsterDrop").GetBoolean();
            string blockOne = await Gm(gm, $"@屏蔽掉落 {firstName} true");
            bool oneBlocked = await Blocked(firstIdx), otherFree = !await Blocked(lastIdx);
            await Gm(gm, $"@屏蔽掉落 {firstName} false");
            bool unblocked = !await Blocked(firstIdx);
            string unknown = await Gm(gm, "@屏蔽掉落 没有这个物品 true");
            Check(blockOne.Contains("不再掉落") && oneBlocked && otherFree && unblocked && unknown.Contains("找不到"),
                  $"P2-17 ③: @屏蔽掉落 blocks one item's drop and lifts it again ({blockOne}; blocked {oneBlocked}, other free {otherFree}, lifted {unblocked}; {unknown})");
            // @批量屏蔽掉落: that item and every item after it in the list (the fork's behaviour).
            string batch = await Gm(gm, $"@批量屏蔽掉落 {firstName}");
            bool bothBlocked = await Blocked(firstIdx) && await Blocked(lastIdx);
            bool earlierFree = !await Blocked(dropItems[0].GetProperty("index").GetInt32()) || dropItems[0].GetProperty("index").GetInt32() >= firstIdx;
            foreach (var it in dropItems.Where(i => i.GetProperty("index").GetInt32() >= firstIdx))
                await ItemCall(HttpMethod.Put, $"api/db/ItemInfo/{it.GetProperty("index").GetInt32()}", new { values = new Dictionary<string, object> { ["BlockMonsterDrop"] = false } });
            await ItemCall(HttpMethod.Post, "api/db/save"); // the running game gets the editor's values
            string afterSave = await Gm(gm, $"@屏蔽掉落 {firstName} false"); // already lifted in the game: says so, changes nothing
            bool dropsCleared = !await Blocked(firstIdx) && !await Blocked(lastIdx);
            Check(batch.Contains("共屏蔽") && bothBlocked && earlierFree && dropsCleared && afterSave.Contains("已经是正常掉落"),
                  $"P2-17 ③: @批量屏蔽掉落 blocks that item and the ones after it, not the ones before; the editor sees GM changes, and its save lifts them in the game ({batch}; {bothBlocked} {earlierFree} {dropsCleared}; {afterSave})");
        }
        else Console.WriteLine("  (P2-17 ③: fewer than two one-word items: skipped)");

        Check((await Gm(gm, $"@修改密码 {GameEmail} ab")).Contains("密码要"), "@修改密码 checks the password rules");
        string pw = await Gm(gm, $"@修改密码 {GameEmail} BotPass7");
        await using (var pw1 = await GameBot.ConnectAsync(server.GamePort))
            Check(pw.Contains("密码已修改") && (await pw1.LoginAsync(GameEmail, "BotPass7")).Result == LoginResult.Success, $"@修改密码 sets another account's password ({pw})");
        await Task.Delay(500);
        await Gm(gm, $"@修改密码 {GameEmail} BotPass2");
        var chatLog = (await ItemCall(HttpMethod.Get, "api/logs/chat?limit=200")).Body.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("text").GetString() ?? "").ToList();
        Check(chatLog.Any(t => t.Contains($"@修改密码 {GameEmail} ******")) && !chatLog.Any(t => t.Contains("BotPass7")), "the chat log keeps @修改密码 without the password");

        string cfgSet = await Gm(gm, "@修改配置 rankingtoplimit 7");
        var cfgNow = (await ItemCall(HttpMethod.Get, "api/config")).Body.GetRawText();
        Check(cfgSet.Contains("RankingTopLimit 已设为 7") && cfgNow.Contains("\"RankingTopLimit\"") && File.ReadAllText(Path.Combine(server.Folder, "Server.ini")).Contains("RankingTopLimit=7"),
              $"@修改配置 changes a setting and saves Server.ini ({cfgSet})");
        Check((await Gm(gm, "@修改配置 RankingTopLimit -3")).Contains("没有修改"), "@修改配置 uses the settings page checks (no negative value)");
        Check((await Gm(gm, "@修改配置 AllowLogin maybe")).Contains("没有修改"), "@修改配置 rejects a value of the wrong type");
        Check((await Gm(gm, "@修改配置 MasterPassword Abcdefgh9")).Contains("只能在网页后台") && (await Gm(gm, "@修改配置 WebAdminPort 1")).Contains("只能在网页后台"),
              "@修改配置 leaves secrets and web admin settings to the web admin");
        Check((await Gm(gm, "@修改配置 NoSuchSetting 1")).Contains("没有这个配置"), "@修改配置 names an unknown setting");
        await Gm(gm, "@修改配置 RankingTopLimit 0");
    }
    // P2-10 WelcomeMessagesFile: each line is announced when the player enters the game.
    string welcomeFile = Path.Combine(Path.GetTempPath(), $"zircon-welcome-{Guid.NewGuid():N}.txt");
    File.WriteAllLines(welcomeFile, new[] { "欢迎来到测试服务器", "", "  第二行公告  " });
    await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["WelcomeMessagesFile"] = welcomeFile } });
    await using (var plain = await GameBot.ConnectAsync(server.GamePort))
    {
        var pl = await plain.LoginAsync(GameEmail, "BotPass2");
        for (int attempt = 0; attempt < 5 && pl.Result == LoginResult.AlreadyLoggedIn; attempt++) // the previous connection may still be open
        {
            await Task.Delay(1000);
            pl = await plain.LoginAsync(GameEmail, "BotPass2");
        }
        int pIdx = pl.Characters?.FirstOrDefault(c => c.CharacterName == GameCharacter)?.CharacterIndex ?? -1;
        if (pl.Result == LoginResult.Success && pIdx > 0 && (await plain.StartGameAsync(pIdx)).Result == StartGameResult.Success)
        {
            await Task.Delay(1000);
            var welcome = plain.Drain<S.Chat>().Where(c => c.Type == MessageType.Announcement).Select(c => c.Text).ToList();
            Check(welcome.Contains("欢迎来到测试服务器") && welcome.Contains("第二行公告") && !welcome.Contains(""),
                $"WelcomeMessagesFile: the player is greeted with each non-empty line ({string.Join(" | ", welcome)})");
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["WelcomeMessagesFile"] = "" } });
            File.Delete(welcomeFile);
            plain.Drain<S.Chat>();
            plain.Send(new C.Chat { Text = "@在线统计", LinkedItemIndexes = new List<int>() });
            string reply = (await plain.WaitAsync<S.Chat>(null, TimeSpan.FromSeconds(5))).Text;
            Check(reply.Contains("does not exist"), $"a player who is not an admin cannot use the admin commands ({reply})");

            // Decision 13: GM levels on the account, set in the web admin, apply at once.
            async Task<string> Say(string text)
            {
                plain.Drain<S.Chat>();
                plain.Send(new C.Chat { Text = text, LinkedItemIndexes = new List<int>() });
                await Task.Delay(700);
                return string.Join(" | ", plain.Drain<S.Chat>().Select(c => c.Text));
            }
            var setGm = await ItemCall(HttpMethod.Post, $"api/accounts/{accountIdx}/flags", new { gmLevel = 1 });
            Check(setGm.Status == HttpStatusCode.OK && setGm.Body.GetProperty("gmLevel").GetInt32() == 1, "the web admin sets an account's GM level (监督者)");
            Check((await ItemCall(HttpMethod.Post, $"api/accounts/{accountIdx}/flags", new { gmLevel = 5 })).Status == HttpStatusCode.BadRequest, "an unknown GM level is rejected");
            string stats = await Say("@在线统计"), make = await Say("@MAKE Gold 1"), clear = await Say("@清理怪物"), list = await Say("@命令列表");
            Check(!stats.Contains("does not exist") && !stats.Contains("需要") && stats.Length > 0, $"监督者 may use @在线统计 ({stats})");
            Check(make.Contains("需要管理员级别") && clear.Contains("需要运营者级别"), $"监督者 may not use @MAKE or @清理怪物 ({make} / {clear})");
            Check(list.Contains("在线统计") && !list.Contains("MAKE"), $"@命令列表 shows only the commands of the GM level ({list.Length} chars)");
            await ItemCall(HttpMethod.Post, $"api/accounts/{accountIdx}/flags", new { gmLevel = 2 });
            clear = await Say("@清理怪物");
            Check(!clear.Contains("需要") && !clear.Contains("does not exist"), $"运营者 may use @清理怪物 ({clear})");
            // 运营者: may change passwords of lower accounts and their own, not of a 运营者 or higher; may not use @身份.
            var gmAccount = (await ItemCall(HttpMethod.Get, $"api/accounts?q={GmEmail}")).Body.GetProperty("items")[0];
            int gmAccountIdx = gmAccount.GetProperty("index").GetInt32();
            await ItemCall(HttpMethod.Post, $"api/accounts/{gmAccountIdx}/flags", new { gmLevel = 2 });
            Check((await Say($"@修改密码 {GmEmail} Other123")).Contains("只能修改自己或级别比自己低"), "a 运营者 cannot change the password of another 运营者");
            await ItemCall(HttpMethod.Post, $"api/accounts/{gmAccountIdx}/flags", new { gmLevel = 0 });
            Check((await Say($"@身份 {GmEmail} 1")).Contains("需要管理员级别"), "@身份 needs 管理员");
            Check((await Say($"@修改密码 {GameEmail} BotPass2")).Contains("密码已修改") && (await Say("@在线统计")).Length > 0, "a GM may change their own password and stays online");
            await ItemCall(HttpMethod.Post, $"api/accounts/{accountIdx}/flags", new { gmLevel = 0 });
            Check((await Say("@在线统计")).Contains("does not exist"), "back to 普通玩家: no admin commands");

            // P2-10 RankingTopLimit: players see only the top N.
            async Task<S.Rankings> Ranks()
            {
                plain.Drain<S.Rankings>();
                plain.Send(new C.RankRequest { Class = RequiredClass.All, OnlineOnly = false, StartIndex = 0 });
                return await plain.WaitAsync<S.Rankings>(null, TimeSpan.FromSeconds(5));
            }
            var allRanks = await Ranks();
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["RankingTopLimit"] = 1 } });
            var topRanks = await Ranks();
            await ItemCall(HttpMethod.Put, "api/config", new { values = new Dictionary<string, object> { ["RankingTopLimit"] = 0 } });
            Check(allRanks.Total >= 2 && topRanks.Total == 1 && topRanks.Ranks.Count == 1 && topRanks.Ranks[0].Rank == 1,
                $"RankingTopLimit 1: a player sees only the first place (all {allRanks.Total}, limited {topRanks.Total})");
        }
        else Check(false, $"the player enters the game for the permission check ({pl.Result})");
    }
}

if (failures > 0)
{
    Console.WriteLine($"{failures} of {checks} web admin checks failed. Work folders kept: {string.Join(", ", keptFolders)}");
    return 1;
}

Console.WriteLine($"Passed {checks} web admin checks{(gameChecks > 0 ? $" ({gameChecks} with the game bot on official data)" : "; game-bot checks skipped")}.");
return 0;

// ---------- helpers ----------
static async Task<(HttpStatusCode Status, string? Token, string? Role, string? Account, string? Error, int? RetryAfter)> Login(HttpClient http, string email, string password)
    => await AuthCall(http, "api/auth/login", new { email, password });

static async Task<(HttpStatusCode Status, string? Token, string? Role, string? Account, string? Error, int? RetryAfter)> Master(HttpClient http, string password)
    => await AuthCall(http, "api/auth/master", new { password });

static async Task<(HttpStatusCode Status, string? Token, string? Role, string? Account, string? Error, int? RetryAfter)> AuthCall(HttpClient http, string path, object body)
{
    var response = await http.PostAsJsonAsync(path, body);
    JsonElement json = await ReadJson(response);
    string? Str(string name) => json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    int? retry = response.Headers.RetryAfter?.Delta is TimeSpan d ? (int)d.TotalSeconds : null;
    return (response.StatusCode, Str("token"), Str("role"), Str("account"), Str("error"), retry);
}

static async Task<JsonElement> ReadJson(HttpResponseMessage response)
{
    string text = await response.Content.ReadAsStringAsync();
    if (string.IsNullOrWhiteSpace(text)) return default;
    try { return JsonDocument.Parse(text).RootElement.Clone(); } catch { return default; }
}

// P9-17 the right answer: only the server knows it (that is the point), so this part runs the server's code here.
async Task HumanCheckAnswers()
{
    foreach (Type language in new[] { typeof(Server.Envir.Translations.EnglishMessages), typeof(Server.Envir.Translations.ChineseMessages) })
        Library.ConfigReader.ConfigObjects.TryAdd(language, Activator.CreateInstance(language)!);
    var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    using var client = new System.Net.Sockets.TcpClient();
    var accept = listener.AcceptTcpClientAsync();
    await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
    var con = new Server.Envir.SConnection(await accept);
    bool allowed = Server.Envir.Config.AllowNewAccount, on = Server.Envir.Config.HumanCheckRegister;
    try
    {
        Server.Envir.Config.HumanCheckRegister = true; Server.Envir.Config.AllowNewAccount = false; // the registration itself stops at once: there is no world here
        var account = new C.NewAccount { EMailAddress = "x@test.local" };
        bool held = Server.Envir.HumanCheck.Holds(con, account);
        string code = con.Human.Code;
        Server.Envir.HumanCheck.Answer(con, new C.ZZZZZZZZHumanAnswer { Number = con.HumanNumber, Answer = " " + string.Concat(code.Select(c => (char)(c - '0' + '０'))) + " " }); // typed with full-width digits
        bool passed = con.Human == null && con.HumanPassed, once = !Server.Envir.HumanCheck.Holds(con, account) && Server.Envir.HumanCheck.Holds(con, account);
        string second = con.Human.Code;
        Server.Envir.HumanCheck.Answer(con, new C.ZZZZZZZZHumanAnswer { Number = con.HumanNumber, Answer = second == "00000" ? "11111" : "00000" });
        Check(held && code.Length == 5 && passed && once && con.Human is { TriesLeft: 2 } && !con.HumanPassed, $"the right digits let the registration go on, for one account ({held} {passed} {once})");

        // The picture is not the same twice, dark enough to read, and no digit stands where a program could expect it.
        var twice = new[] { Server.Envir.HumanCheck.Draw("80315"), Server.Envir.HumanCheck.Draw("80315") };
        double dark = twice[0].Count(b => b < 110) / (double)twice[0].Length;
        Check(!twice[0].SequenceEqual(twice[1]) && dark is > .05 and < .5, $"the same digits are drawn differently each time ({dark:P0} dark)");
        if (Environment.GetEnvironmentVariable("HUMANCHECK_SHOTS") is string dir)
            foreach (string digits in new[] { "01234", "56789", "80315", "47126", "93508", "66891" })
                File.WriteAllBytes(Path.Combine(dir, $"human-{digits}.pgm"), Encoding.ASCII.GetBytes($"P5 {Server.Envir.HumanCheck.Width} {Server.Envir.HumanCheck.Height} 255\n").Concat(Server.Envir.HumanCheck.Draw(digits)).ToArray());
    }
    finally { Server.Envir.Config.AllowNewAccount = allowed; Server.Envir.Config.HumanCheckRegister = on; listener.Stop(); }
}

static async Task<bool> WaitUntil(Func<Task<bool>> condition, TimeSpan timeout)
{
    var deadline = DateTime.UtcNow + timeout;
    while (DateTime.UtcNow < deadline)
    {
        try { if (await condition()) return true; } catch { }
        await Task.Delay(250);
    }
    return false;
}

static Task<HttpResponseMessage> Get(HttpClient http, string path, string token) => Send(http, HttpMethod.Get, path, token);

static Task<HttpResponseMessage> PostJson(HttpClient http, string path, string token, object body)
{
    var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    return http.SendAsync(request);
}

static Task<HttpResponseMessage> Send(HttpClient http, HttpMethod method, string path, string token)
{
    var request = new HttpRequestMessage(method, path);
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    return http.SendAsync(request);
}

static string FindDefaultServerCoreDir()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Zircon Server.sln"))) dir = dir.Parent;
    if (dir?.Parent == null) throw new DirectoryNotFoundException("Repository root not found; pass the ServerCore folder as an argument.");
    // ServerCore.csproj writes Debug output to ..\..\Debug\ServerCore relative to the project, i.e. <repo>\..\Debug\ServerCore.
    return Path.Combine(dir.Parent.FullName, "Debug", "ServerCore");
}

/// <summary>A ServerCore process in its own disposable folder with free ports.</summary>
