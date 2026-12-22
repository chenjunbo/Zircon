using Library;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ZirconTestSupport;

// Black-box checks for the web admin hosted by ServerCore.
// Starts the BUILT ServerCore (build it first) in disposable folders with seeded test databases,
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

const string MasterPassword = "Test-Master-Password-42";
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
Console.WriteLine("Run A: health, auth flow, shutdown");
await using (var server = await TestServer.StartAsync(serverCoreDir, $"MasterPassword={MasterPassword}\r\n", "", admin, admin2, player, banned, inactive))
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

// ---------- Run B: default master password, short token lifetime ----------
Console.WriteLine("Run B: default master password refused, token expiry");
int failuresBefore = failures;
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

if (failures > 0)
{
    Console.WriteLine($"{failures} of {checks} web admin checks failed. Work folders kept: {string.Join(", ", keptFolders)}");
    return 1;
}

Console.WriteLine($"Passed {checks} web admin checks.");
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
sealed class TestServer : IAsyncDisposable
{
    public string Folder { get; private init; } = "";
    public int WebPort { get; private init; }
    public bool Started { get; private set; }
    public int ExitCode => _process.HasExited ? _process.ExitCode : -1;
    public bool KeepFolder { get; set; }
    public bool HasExited => _process.HasExited;
    public HttpClient Http { get; private init; } = null!;

    private Process _process = null!;
    private readonly StringBuilder _output = new();

    public static async Task<TestServer> StartAsync(string serverCoreDir, string systemSection, string webAdminSection, params TestAccount[] accounts)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ZirconWebAdminChecks-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(serverCoreDir, folder);
        TestDatabaseSeeder.Seed(folder, accounts);

        int gamePort = FreePort(), webPort = FreePort(), userCountPort = FreePort();
        // Each section appears once: ConfigReader replaces a section wholesale when its header repeats.
        File.WriteAllText(Path.Combine(folder, "Server.ini"),
            $"[Network]\r\nPort={gamePort}\r\nUserCountPort={userCountPort}\r\n" +
            $"[System]\r\n{systemSection}" +
            $"[WebAdmin]\r\nEnableWebAdmin=True\r\nWebAdminBindAddress=127.0.0.1\r\nWebAdminPort={webPort}\r\n{webAdminSection}");

        var server = new TestServer
        {
            Folder = folder,
            WebPort = webPort,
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

        var first = await Task.WhenAny(ready.Task, Task.Delay(TimeSpan.FromSeconds(60)), server._process.WaitForExitAsync());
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

    private static int FreePort()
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
