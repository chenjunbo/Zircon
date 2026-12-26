using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Library;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;
using Server.Models;
using S = Library.Network.ServerPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// Activities (活动, P5-17 ①): the admin defines an activity with a time it is on and any mix of contents:
    /// rate bonuses (experience, drop, gold, skill, companion; through the players' server buff), extra drops, online
    /// rewards every N minutes (items by mail, currencies into the wallet), monsters spawned when it starts (removed when it
    /// ends if wanted) and reminder announcements. On: always, between two dates, every day or on chosen weekdays between
    /// two times (server local time; an end before the start runs past midnight). Start and end are announced to everyone.
    /// Kept in Activities.json beside Server.ini. A timer checks every few seconds and does the work on the game thread;
    /// nothing runs while the world is stopped.
    /// </summary>
    public static class Activities
    {
        public sealed class Rates
        {
            public int Experience { get; set; }
            public int Drop { get; set; }
            public int Gold { get; set; }
            public int Skill { get; set; }
            public int Companion { get; set; }
        }
        public sealed class Drop
        {
            public string Item { get; set; }
            /// <summary>1 in this many kills (before the killer's drop rate).</summary>
            public int Chance { get; set; }
            public int Amount { get; set; } = 1;
            public string Monster { get; set; }
            public string Map { get; set; }
            public bool BossOnly { get; set; }
        }
        public sealed class RewardItem { public string Item { get; set; } public int Count { get; set; } = 1; }
        public sealed class RewardCurrency { public string Currency { get; set; } public long Amount { get; set; } }
        public sealed class Reward
        {
            public int IntervalMinutes { get; set; }
            /// <summary>Also once when the activity starts (to everyone online then).</summary>
            public bool AtStart { get; set; }
            public List<RewardItem> Items { get; set; } = new();
            public List<RewardCurrency> Currencies { get; set; } = new();
        }
        public sealed class Spawn
        {
            public string Monster { get; set; }
            public string Map { get; set; }
            public int Count { get; set; } = 1;
            /// <summary>Around this point; anywhere on the map when not given.</summary>
            public int? X { get; set; }
            public int? Y { get; set; }
            public bool RemoveAtEnd { get; set; } = true;
        }
        public sealed class Reminder { public int IntervalMinutes { get; set; } public string Text { get; set; } }

        public sealed class Activity
        {
            public int Id { get; set; }
            public string Name { get; set; }
            public bool Enabled { get; set; }
            /// <summary>always, window, daily, weekly.</summary>
            public string Schedule { get; set; } = "always";
            public DateTime? From { get; set; }
            public DateTime? To { get; set; }
            /// <summary>"HH:mm" (daily, weekly).</summary>
            public string Start { get; set; }
            public string End { get; set; }
            /// <summary>0 Sunday … 6 Saturday (weekly).</summary>
            public List<int> Days { get; set; } = new();
            public string StartMessage { get; set; }
            public string EndMessage { get; set; }
            // Contents: any of these (null: not part of the activity).
            public Rates Rates { get; set; }
            public List<Drop> Drops { get; set; }
            public Reward Reward { get; set; }
            public List<Spawn> Spawns { get; set; }
            public Reminder Reminder { get; set; }
            public DateTime Created { get; set; }
        }

        private sealed class Runtime
        {
            public bool Running;
            public DateTime StartedAt, LastReward, LastReminder;
            public int Rewards, Spawned;
            public List<MonsterObject> Monsters = new();
        }

        public const int MaxActivities = 100, MaxRate = 1000, MaxDrops = 20, MaxChance = 1_000_000, MaxAmount = 10_000, MaxRewardLines = 5,
            MaxSpawns = 10, MaxSpawnCount = 100, MaxMinutes = 1440, MaxName = 50, MaxText = 200;
        public static TimeSpan CheckEvery { get; set; } = TimeSpan.FromSeconds(5);
        public static string FilePath { get; set; } = Path.Combine(Directory.GetCurrentDirectory(), "Activities.json");

        private static readonly object Gate = new();
        private static List<Activity> _items;
        private static readonly Dictionary<int, Runtime> Runtimes = new();
        private static Timer _timer;
        private static int _ticking;

        public static void Map(IEndpointRouteBuilder app)
        {
            Load();
            _timer ??= new Timer(_ => Tick(), null, CheckEvery, CheckEvery);
            var g = app.MapGroup("/api/activities").RequireAuthorization();
            g.MapGet("", () =>
            {
                DateTime now = DateTime.Now;
                lock (Gate)
                    return Results.Ok(new
                    {
                        items = _items.Select(a => View(a, now)).ToList(),
                        now = Stamp(now),
                        bonus = Totals(),
                        worldRunning = ServerControl.State == EnvironmentState.Running,
                    });
            });
            g.MapPost("", (Activity body, HttpContext c) => Save(null, body, c));
            g.MapPut("/{id:int}", (int id, Activity body, HttpContext c) => Save(id, body, c));
            g.MapPost("/{id:int}/enabled", (int id, EnabledRequest body, HttpContext c) => SetEnabled(id, body?.Enabled ?? false, c));
            g.MapDelete("/{id:int}", async (int id, HttpContext c) =>
            {
                lock (Gate)
                {
                    Activity a = _items.FirstOrDefault(x => x.Id == id);
                    if (a == null) return GameThread.NotFound("Activity");
                    int at = _items.IndexOf(a);
                    _items.Remove(a);
                    if (TryWrite() is string err) { _items.Insert(at, a); return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", err); }
                    SEnvir.Log($"[Web Admin] Activity #{id} {a.Name} deleted; by {GameThread.Who(c)}");
                }
                await StepNow();
                return Results.NoContent();
            });
        }

        public record EnabledRequest(bool Enabled);

        // ---------- views ----------

        private static object View(Activity a, DateTime now)
        {
            Runtimes.TryGetValue(a.Id, out Runtime rt);
            bool running = rt?.Running == true;
            return new
            {
                id = a.Id, name = a.Name, enabled = a.Enabled, schedule = a.Schedule, from = Stamp(a.From), to = Stamp(a.To),
                start = a.Start, end = a.End, days = a.Days, startMessage = a.StartMessage, endMessage = a.EndMessage,
                rates = a.Rates, drops = a.Drops, reward = a.Reward, spawns = a.Spawns, reminder = a.Reminder,
                running,
                startedAt = running ? Stamp(rt.StartedAt) : null,
                // When it next starts (not running) or ends (running); null: never, or not within a week.
                next = a.Enabled ? Stamp(NextChange(a, now, running)) : null,
                rewards = rt?.Rewards ?? 0,
                spawned = rt?.Spawned ?? 0,
                alive = rt?.Monsters.Count(m => !m.Dead && m.Node != null) ?? 0,
                // The maps named by file (drops, spawns) with their names, for the page.
                mapNames = (a.Drops ?? new()).Select(d => d.Map).Concat((a.Spawns ?? new()).Select(s => s.Map)).Where(m => m != null).Distinct()
                    .ToDictionary(m => m, m => PlayerEndpoints.FindMap(m)?.Description ?? m),
            };
        }

        private static string Stamp(DateTime? d) => d?.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

        /// <summary>The rate bonuses of the activities running now, added up.</summary>
        private static object Totals()
        {
            var on = _items.Where(a => a.Rates != null && Runtimes.TryGetValue(a.Id, out var r) && r.Running).Select(a => a.Rates).ToList();
            return new { experience = on.Sum(r => r.Experience), drop = on.Sum(r => r.Drop), gold = on.Sum(r => r.Gold), skill = on.Sum(r => r.Skill), companion = on.Sum(r => r.Companion) };
        }

        // ---------- schedule ----------

        private static bool TryTime(string s, out TimeSpan t) =>
            TimeSpan.TryParseExact(s ?? "", @"hh\:mm", CultureInfo.InvariantCulture, out t) && t < TimeSpan.FromDays(1);

        public static bool Active(Activity a, DateTime now)
        {
            switch (a.Schedule)
            {
                case "always": return true;
                case "window": return a.From != null && a.To != null && now >= a.From && now < a.To;
                case "daily":
                case "weekly":
                    if (!TryTime(a.Start, out TimeSpan s) || !TryTime(a.End, out TimeSpan e)) return false;
                    bool Day(DateTime d) => a.Schedule == "daily" || a.Days.Contains((int)d.DayOfWeek);
                    TimeSpan t = now.TimeOfDay;
                    if (e > s) return t >= s && t < e && Day(now);
                    // Past midnight (or the whole day when the end is the start): the part after midnight belongs to the day before.
                    if (t >= s) return Day(now);
                    return t < e && Day(now.AddDays(-1));
                default: return false;
            }
        }

        /// <summary>The next minute at which it starts (or, running, ends), looking a week ahead.</summary>
        private static DateTime? NextChange(Activity a, DateTime now, bool running)
        {
            if (a.Schedule == "always") return null;
            if (a.Schedule == "window") return running ? a.To : (a.From > now ? a.From : null);
            DateTime m = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0).AddMinutes(1);
            for (int i = 0; i < 8 * 24 * 60; i++, m = m.AddMinutes(1))
                if (Active(a, m) != running) return m;
            return null;
        }

        // ---------- saving ----------

        private static async Task<IResult> Save(int? id, Activity body, HttpContext context)
        {
            if (body == null) return GameThread.Invalid("No request body.");
            string problem = Validate(body);
            if (problem != null) return GameThread.Invalid(problem);
            if (Unknown(body) is string missing) return GameThread.Error(StatusCodes.Status404NotFound, "not_found", missing);
            Activity a;
            lock (Gate)
            {
                Activity old = id == null ? null : _items.FirstOrDefault(x => x.Id == id);
                if (id != null && old == null) return GameThread.NotFound("Activity");
                if (id == null && _items.Count >= MaxActivities) return GameThread.Error(StatusCodes.Status409Conflict, "too_many", $"At most {MaxActivities} activities.");
                body.Id = id ?? (_items.Count == 0 ? 1 : _items.Max(x => x.Id) + 1);
                body.Created = old?.Created ?? DateTime.Now;
                body.Name = body.Name.Trim();
                if (old != null) _items[_items.IndexOf(old)] = body; else _items.Add(body);
                if (TryWrite() is string err)
                {
                    if (old != null) _items[_items.IndexOf(body)] = old; else _items.Remove(body);
                    return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", err);
                }
                a = body;
                SEnvir.Log($"[Web Admin] Activity #{a.Id} {a.Name} {(old == null ? "added" : "changed")} ({(a.Enabled ? "on" : "off")}, {a.Schedule}; {Contents(a)}); by {GameThread.Who(context)}");
            }
            await StepNow();
            lock (Gate) return Results.Ok(View(a, DateTime.Now));
        }

        private static async Task<IResult> SetEnabled(int id, bool enabled, HttpContext context)
        {
            Activity a;
            lock (Gate)
            {
                a = _items.FirstOrDefault(x => x.Id == id);
                if (a == null) return GameThread.NotFound("Activity");
                bool was = a.Enabled;
                a.Enabled = enabled;
                if (TryWrite() is string err) { a.Enabled = was; return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", err); }
                SEnvir.Log($"[Web Admin] Activity #{id} {a.Name} turned {(enabled ? "on" : "off")}; by {GameThread.Who(context)}");
            }
            await StepNow();
            lock (Gate) return Results.Ok(View(a, DateTime.Now));
        }

        private static string Contents(Activity a) => string.Join(", ", new[]
        {
            a.Rates != null ? $"rates exp {a.Rates.Experience}% drop {a.Rates.Drop}% gold {a.Rates.Gold}% skill {a.Rates.Skill}% companion {a.Rates.Companion}%" : null,
            a.Drops != null ? $"{a.Drops.Count} extra drop(s)" : null,
            a.Reward != null ? $"reward every {a.Reward.IntervalMinutes} min" : null,
            a.Spawns != null ? $"{a.Spawns.Sum(s => s.Count)} monster(s)" : null,
            a.Reminder != null ? $"reminder every {a.Reminder.IntervalMinutes} min" : null,
        }.Where(s => s != null));

        private static string OneLine(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Replace('\r', ' ').Replace('\n', ' ').Trim();

        private static string Validate(Activity a)
        {
            if (string.IsNullOrWhiteSpace(a.Name) || a.Name.Trim().Length > MaxName) return $"A name of 1–{MaxName} characters is required.";
            switch (a.Schedule)
            {
                case "always": break;
                case "window":
                    if (a.From == null || a.To == null || a.To <= a.From) return "Give a start and an end after it.";
                    break;
                case "daily":
                case "weekly":
                    if (!TryTime(a.Start, out _) || !TryTime(a.End, out _)) return "Give a start and an end time such as 20:00.";
                    a.Days = (a.Days ?? new()).Distinct().OrderBy(d => d).ToList();
                    if (a.Schedule == "weekly" && (a.Days.Count == 0 || a.Days.Any(d => d < 0 || d > 6))) return "Choose at least one weekday.";
                    break;
                default: return "The schedule is always, window, daily or weekly.";
            }
            a.Days ??= new();
            if ((a.StartMessage?.Length ?? 0) > MaxText || (a.EndMessage?.Length ?? 0) > MaxText) return $"Messages are at most {MaxText} characters.";
            a.StartMessage = OneLine(a.StartMessage);
            a.EndMessage = OneLine(a.EndMessage);
            if (a.Rates == null && a.Drops == null && a.Reward == null && a.Spawns == null && a.Reminder == null) return "Choose at least one content.";
            if (a.Rates is Rates r)
            {
                int[] all = { r.Experience, r.Drop, r.Gold, r.Skill, r.Companion };
                if (all.Any(v => v < 0 || v > MaxRate)) return $"Bonuses are 0–{MaxRate}%.";
                if (all.All(v => v == 0)) return "Give at least one bonus above 0.";
            }
            if (a.Drops != null)
            {
                if (a.Drops.Count == 0 || a.Drops.Count > MaxDrops) return $"Give 1–{MaxDrops} extra drops.";
                if (a.Drops.Any(d => d == null || string.IsNullOrWhiteSpace(d.Item) || d.Chance < 1 || d.Chance > MaxChance || d.Amount < 1 || d.Amount > MaxAmount))
                    return $"Each extra drop needs an item, a chance of 1 in 1–{MaxChance:#,##0} and an amount of 1–{MaxAmount:#,##0}.";
            }
            if (a.Reward is Reward w)
            {
                w.Items ??= new(); w.Currencies ??= new();
                if (w.IntervalMinutes < 1 || w.IntervalMinutes > MaxMinutes) return $"The reward interval is 1–{MaxMinutes} minutes.";
                if (w.Items.Count + w.Currencies.Count == 0) return "The reward needs an item or a currency.";
                if (w.Items.Count > MaxRewardLines || w.Currencies.Count > MaxRewardLines) return $"At most {MaxRewardLines} items and {MaxRewardLines} currencies.";
                if (w.Items.Any(i => i == null || string.IsNullOrWhiteSpace(i.Item) || i.Count < 1 || i.Count > MaxAmount)) return $"Each reward item needs a count of 1–{MaxAmount:#,##0}.";
                if (w.Currencies.Any(c => c == null || c.Amount < 1 || c.Amount > 1_000_000_000)) return "Each reward currency needs an amount of 1–1,000,000,000.";
            }
            if (a.Spawns != null)
            {
                if (a.Spawns.Count == 0 || a.Spawns.Count > MaxSpawns) return $"Give 1–{MaxSpawns} spawns.";
                if (a.Spawns.Any(s => s == null || string.IsNullOrWhiteSpace(s.Monster) || string.IsNullOrWhiteSpace(s.Map) || s.Count < 1 || s.Count > MaxSpawnCount || (s.X == null) != (s.Y == null)))
                    return $"Each spawn needs a monster, a map and a count of 1–{MaxSpawnCount} (and both X and Y, or neither).";
            }
            if (a.Reminder is Reminder rm)
            {
                if (rm.IntervalMinutes < 1 || rm.IntervalMinutes > MaxMinutes) return $"The reminder interval is 1–{MaxMinutes} minutes.";
                if (string.IsNullOrWhiteSpace(rm.Text) || rm.Text.Length > MaxText) return $"The reminder needs a text of 1–{MaxText} characters.";
                rm.Text = OneLine(rm.Text);
            }
            return null;
        }

        /// <summary>Names the first item, monster, map or currency the database does not have; names are stored as the database has them.</summary>
        private static string Unknown(Activity a)
        {
            foreach (Drop d in a.Drops ?? new())
            {
                if (FindItem(d.Item) is not ItemInfo i) return $"Item '{d.Item}' was not found.";
                d.Item = i.ItemName;
                if (!string.IsNullOrWhiteSpace(d.Monster))
                {
                    if (PlayerEndpoints.FindMonster(d.Monster) is not MonsterInfo m) return $"Monster '{d.Monster}' was not found.";
                    d.Monster = m.MonsterName;
                }
                else d.Monster = null;
                if (!string.IsNullOrWhiteSpace(d.Map))
                {
                    if (PlayerEndpoints.FindMap(d.Map) is not MapInfo m) return $"Map '{d.Map}' was not found.";
                    d.Map = m.FileName;
                }
                else d.Map = null;
            }
            foreach (RewardItem r in a.Reward?.Items ?? new())
            {
                if (FindItem(r.Item) is not ItemInfo i) return $"Item '{r.Item}' was not found.";
                r.Item = i.ItemName;
            }
            foreach (RewardCurrency c in a.Reward?.Currencies ?? new())
            {
                if (CurrencyOps.Find(c.Currency) is not CurrencyInfo ci) return $"Currency '{c.Currency}' was not found.";
                c.Currency = ci.Index.ToString(CultureInfo.InvariantCulture);
            }
            foreach (Spawn s in a.Spawns ?? new())
            {
                if (PlayerEndpoints.FindMonster(s.Monster) is not MonsterInfo m) return $"Monster '{s.Monster}' was not found.";
                s.Monster = m.MonsterName;
                if (PlayerEndpoints.FindMap(s.Map) is not MapInfo mi) return $"Map '{s.Map}' was not found.";
                s.Map = mi.FileName;
            }
            return null;
        }

        private static ItemInfo FindItem(string key) => int.TryParse(key, out int index)
            ? SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.Index == index)
            : SEnvir.ItemInfoList.Binding.FirstOrDefault(i => string.Equals(i.ItemName?.Trim(), key?.Trim(), StringComparison.OrdinalIgnoreCase));

        // ---------- running ----------

        private static void Tick()
        {
            if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
            try
            {
                if (ServerControl.State != EnvironmentState.Running || !MainThreadDispatcher.IsRunning) 
                {
                    // The world stopped: nothing runs; it starts again (with its announcement) when the world is back.
                    lock (Gate) { Runtimes.Clear(); ActivityState.Bonus = new Stats(); ActivityState.Drops = new List<ActivityDrop>(); }
                    return;
                }
                MainThreadDispatcher.InvokeAsync(() => { Step(DateTime.Now); return 0; }).Wait(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex) { SEnvir.Log("[Web Admin] Activities: " + ex.Message); }
            finally { Interlocked.Exchange(ref _ticking, 0); }
        }

        /// <summary>After a change: apply it now rather than at the next check (when the world runs).</summary>
        private static async Task StepNow()
        {
            if (ServerControl.State != EnvironmentState.Running || !MainThreadDispatcher.IsRunning) return;
            try { await MainThreadDispatcher.InvokeAsync(() => { Step(DateTime.Now, true); return 0; }).WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (Exception ex) { SEnvir.Log("[Web Admin] Activities: " + ex.Message); }
        }

        /// <summary>On the game thread: start and end activities, give rewards and reminders that are due, and set what the running ones add.</summary>
        private static void Step(DateTime now, bool rebuild = false)
        {
            lock (Gate)
            {
                foreach (Activity a in _items)
                {
                    if (!Runtimes.TryGetValue(a.Id, out Runtime rt)) Runtimes[a.Id] = rt = new Runtime();
                    bool want = a.Enabled && Active(a, now);
                    if (want && !rt.Running) { Begin(a, rt, now); rebuild = true; continue; }
                    if (!want && rt.Running) { Finish(a, rt); rebuild = true; continue; }
                    if (!rt.Running) continue;
                    if (a.Reward != null && now >= rt.LastReward.AddMinutes(a.Reward.IntervalMinutes)) { rt.LastReward = now; GiveReward(a, rt); }
                    if (a.Reminder != null && now >= rt.LastReminder.AddMinutes(a.Reminder.IntervalMinutes)) { rt.LastReminder = now; Broadcast(_ => a.Reminder.Text); }
                }
                // Deleted while running: end it quietly (its monsters go too).
                foreach (int gone in Runtimes.Keys.Where(k => _items.All(a => a.Id != k)).ToList())
                {
                    if (Runtimes[gone].Running) { Finish(new Activity { Id = gone, Name = "#" + gone }, Runtimes[gone], quiet: true); rebuild = true; }
                    Runtimes.Remove(gone);
                }
                if (rebuild) Rebuild();
            }
        }

        private static void Begin(Activity a, Runtime rt, DateTime now)
        {
            rt.Running = true; rt.StartedAt = rt.LastReward = rt.LastReminder = now; rt.Rewards = 0; rt.Spawned = 0;
            Broadcast(con => a.StartMessage ?? string.Format(con.Language.ActivityStarted, a.Name));
            foreach (Spawn s in a.Spawns ?? new())
            {
                MonsterInfo info = PlayerEndpoints.FindMonster(s.Monster);
                MapInfo mapInfo = PlayerEndpoints.FindMap(s.Map);
                Map map = mapInfo == null ? null : SEnvir.GetMap(mapInfo);
                if (info == null || map == null) { SEnvir.Log($"[Web Admin] Activity {a.Name}: cannot spawn {s.Monster} on {s.Map} (not found or not loaded)."); continue; }
                for (int i = 0; i < s.Count; i++)
                {
                    MonsterObject monster = MonsterObject.GetMonster(info);
                    if (monster == null) break;
                    Point at = s.X != null ? map.GetRandomLocation(new Point(s.X.Value, s.Y.Value), 5) : map.GetRandomLocation();
                    if (at == Point.Empty && s.X != null) at = new Point(s.X.Value, s.Y.Value);
                    if (!monster.Spawn(map, at)) continue;
                    rt.Spawned++;
                    if (s.RemoveAtEnd) rt.Monsters.Add(monster);
                }
            }
            SEnvir.Log($"[Web Admin] Activity #{a.Id} {a.Name} started ({Contents(a)}){(rt.Spawned > 0 ? $"; {rt.Spawned} monster(s) spawned" : "")}.");
            if (a.Reward?.AtStart == true) GiveReward(a, rt);
        }

        private static void Finish(Activity a, Runtime rt, bool quiet = false)
        {
            rt.Running = false;
            if (!quiet) Broadcast(con => a.EndMessage ?? string.Format(con.Language.ActivityEnded, a.Name));
            int removed = 0;
            foreach (MonsterObject m in rt.Monsters)
                if (!m.Dead && m.Node != null) { m.Despawn(); removed++; }
            rt.Monsters.Clear();
            SEnvir.Log($"[Web Admin] Activity #{a.Id} {a.Name} ended{(removed > 0 ? $"; {removed} monster(s) removed" : "")}.");
        }

        /// <summary>Everyone online gets the reward once per account: items in one mail, currencies straight into the wallet.</summary>
        private static void GiveReward(Activity a, Runtime rt)
        {
            var items = a.Reward.Items.Select(i => (Info: FindItem(i.Item), i.Count)).Where(i => i.Info != null).ToList();
            var money = a.Reward.Currencies.Select(c => (Info: CurrencyOps.Find(c.Currency), c.Amount)).Where(c => c.Info != null).ToList();
            int given = 0;
            foreach (PlayerObject player in SEnvir.Players.GroupBy(p => p.Character.Account).Select(g => g.First()).ToList())
            {
                AccountInfo account = player.Character.Account;
                var known = items.Where(i => ClientDataVisibility.Knows(player, i.Info)).ToList();
                if (known.Count > 0)
                {
                    MailInfo mail = SEnvir.MailInfoList.CreateNewObject();
                    mail.Account = account;
                    mail.Sender = a.Name;
                    mail.Subject = a.Name;
                    mail.Message = a.Name;
                    int slot = 0;
                    foreach (var (info, count) in known)
                        for (long left = count; left > 0;)
                        {
                            UserItem item = SEnvir.CreateFreshItem(info);
                            item.Count = Math.Min(Math.Max(1, info.StackSize), left);
                            left -= item.Count;
                            item.Mail = mail;
                            item.Slot = slot++;
                        }
                    mail.HasItem = true;
                    player.Enqueue(new S.MailNew { Mail = mail.ToClientInfo(), ObserverPacket = false });
                }
                foreach (var (info, amount) in money)
                {
                    UserCurrency currency = account.Currencies.FirstOrDefault(c => c.Info == info);
                    if (currency == null) { currency = SEnvir.UserCurrencyList.CreateNewObject(); currency.Account = account; currency.Info = info; }
                    currency.Amount = currency.Amount > long.MaxValue - amount ? long.MaxValue : currency.Amount + amount;
                    player.CurrencyChanged(currency);
                }
                player.Connection?.ReceiveChat(con => string.Format(con.Language.ActivityReward, a.Name, string.Join(", ",
                    known.Select(i => $"{con.Language.Show(GameText.Items, i.Info.ItemName)} x{i.Count}")
                        .Concat(money.Select(m => $"{CurrencyOps.NameFor(con.Language, m.Info)} {m.Amount:#,##0}")))), MessageType.System);
                given++;
            }
            rt.Rewards++;
            SEnvir.Log($"[Web Admin] Activity #{a.Id} {a.Name}: online reward to {given} account(s).");
        }

        /// <summary>The bonuses and drops of the running activities, into the game.</summary>
        private static void Rebuild()
        {
            var running = _items.Where(a => Runtimes.TryGetValue(a.Id, out var r) && r.Running).ToList();
            var bonus = new Stats();
            foreach (Rates r in running.Select(a => a.Rates).Where(r => r != null))
            {
                bonus[Stat.BaseExperienceRate] += r.Experience;
                bonus[Stat.BaseDropRate] += r.Drop;
                bonus[Stat.BaseGoldRate] += r.Gold;
                bonus[Stat.SkillRate] += r.Skill;
                bonus[Stat.CompanionRate] += r.Companion;
            }
            var drops = new List<ActivityDrop>();
            foreach (Drop d in running.Where(a => a.Drops != null).SelectMany(a => a.Drops))
            {
                ItemInfo item = FindItem(d.Item);
                if (item == null) continue;
                drops.Add(new ActivityDrop
                {
                    Item = item, Chance = d.Chance, Amount = d.Amount, BossOnly = d.BossOnly,
                    Monster = d.Monster == null ? null : PlayerEndpoints.FindMonster(d.Monster),
                    Map = d.Map == null ? null : PlayerEndpoints.FindMap(d.Map),
                });
            }
            ActivityState.Bonus = bonus;
            ActivityState.Drops = drops;
            SEnvir.ServerBuffChanged = true;
        }

        private static void Broadcast(Func<SConnection, string> text)
        {
            foreach (SConnection con in SEnvir.Connections)
            {
                if (con.Stage != GameStage.Game && con.Stage != GameStage.Observer) continue;
                con.ReceiveChat(text(con), MessageType.Announcement);
            }
        }

        // ---------- file ----------

        private static void Load()
        {
            lock (Gate)
            {
                _items = new List<Activity>();
                try
                {
                    if (File.Exists(FilePath))
                        _items = JsonSerializer.Deserialize<List<Activity>>(File.ReadAllText(FilePath)) ?? new List<Activity>();
                }
                catch (Exception ex) { SEnvir.Log($"[Web Admin] {FilePath} could not be read ({ex.Message}); starting with no activities."); }
            }
        }

        private static string TryWrite()
        {
            try
            {
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_items, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                File.Move(tmp, FilePath, true);
                return null;
            }
            catch (Exception ex) { SEnvir.Log("[Web Admin] Activities.json could not be written: " + ex.Message); return "Activities.json could not be written: " + ex.Message; }
        }
    }
}
