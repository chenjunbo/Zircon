using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Scheduled announcements (P5-9): sent to everyone in the game every N minutes, or every day at set times
    /// (server local time). Kept in Announcements.json beside Server.ini, so they survive a restart. A timer checks
    /// every few seconds and sends on the game thread; nothing is sent while the world is stopped, and a daily time
    /// missed while the server was down is not sent late.
    /// </summary>
    public static class ScheduledAnnouncements
    {
        public sealed class Item
        {
            public int Id { get; set; }
            public string Text { get; set; }
            public bool Enabled { get; set; } = true;
            /// <summary>Every N minutes (0 = not by interval).</summary>
            public int IntervalMinutes { get; set; }
            /// <summary>"HH:mm" local times, every day.</summary>
            public List<string> Times { get; set; } = new();
            public DateTime Created { get; set; }
            public DateTime? LastSent { get; set; }
            public int SentCount { get; set; }
        }

        public record Request(string Text, bool? Enabled, int? IntervalMinutes, string[] Times);

        public const int MaxItems = 100, MaxText = 200, MaxInterval = 60 * 24 * 7;
        /// <summary>A daily time is sent if the check runs within this long after it (not later: no late sends after downtime).</summary>
        public static readonly TimeSpan DailyWindow = TimeSpan.FromMinutes(2);
        public static TimeSpan CheckEvery { get; set; } = TimeSpan.FromSeconds(5);

        private static readonly object Gate = new();
        private static List<Item> _items;
        private static Timer _timer;
        public static string FilePath { get; set; } = Path.Combine(Directory.GetCurrentDirectory(), "Announcements.json");

        public static void Map(IEndpointRouteBuilder app)
        {
            Load();
            _timer ??= new Timer(_ => Tick(DateTime.Now), null, CheckEvery, CheckEvery);
            var g = app.MapGroup("/api/announcements").RequireAuthorization();
            g.MapGet("", () => { lock (Gate) return Results.Ok(new { items = _items.Select(View).ToList(), now = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture) }); });
            g.MapPost("", (Request body, HttpContext c) => Save(null, body, c));
            g.MapPut("/{id:int}", (int id, Request body, HttpContext c) => Save(id, body, c));
            g.MapDelete("/{id:int}", (int id, HttpContext c) =>
            {
                lock (Gate)
                {
                    Item it = _items.FirstOrDefault(x => x.Id == id);
                    if (it == null) return GameThread.NotFound("Announcement");
                    int at = _items.IndexOf(it);
                    _items.Remove(it);
                    if (TryWrite() is string err) { _items.Insert(at, it); return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", err); }
                    SEnvir.Log($"[Web Admin] Scheduled announcement #{id} deleted; by {GameThread.Who(c)}");
                    return Results.NoContent();
                }
            });
            g.MapPost("/{id:int}/send", async (int id, HttpContext c) =>
            {
                Item it;
                lock (Gate) it = _items.FirstOrDefault(x => x.Id == id);
                if (it == null) return GameThread.NotFound("Announcement");
                return await GameThread.Run(() =>
                {
                    int sent = Broadcast(it.Text);
                    lock (Gate) { it.LastSent = DateTime.Now; it.SentCount++; TryWrite(); }
                    SEnvir.Log($"[Web Admin] Scheduled announcement #{id} sent now to {sent}; by {GameThread.Who(c)}");
                    return Results.Ok(new { sent });
                });
            });
        }

        private static object View(Item i) => new
        {
            id = i.Id, text = i.Text, enabled = i.Enabled, intervalMinutes = i.IntervalMinutes, times = i.Times,
            lastSent = i.LastSent, sentCount = i.SentCount, next = Next(i, DateTime.Now),
        };

        private static IResult Save(int? id, Request body, HttpContext context)
        {
            if (body == null) return GameThread.Invalid("No request body.");
            lock (Gate)
            {
                Item it = id == null ? new Item { Created = DateTime.Now } : _items.FirstOrDefault(x => x.Id == id);
                if (it == null) return GameThread.NotFound("Announcement");
                string text = body.Text ?? it.Text;
                text = text?.Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (string.IsNullOrEmpty(text) || text.Length > MaxText) return GameThread.Invalid($"Text of 1–{MaxText} characters is required.");
                int interval = body.IntervalMinutes ?? it.IntervalMinutes;
                if (interval < 0 || interval > MaxInterval) return GameThread.Invalid($"The interval must be 0–{MaxInterval} minutes.");
                var times = body.Times?.Select(t => t?.Trim()).Where(t => !string.IsNullOrEmpty(t)).ToList() ?? it.Times;
                foreach (string t in times)
                    if (!TimeSpan.TryParseExact(t, @"hh\:mm", CultureInfo.InvariantCulture, out TimeSpan ts) || ts >= TimeSpan.FromDays(1))
                        return GameThread.Invalid($"'{t}' is not a time such as 08:30.");
                if (interval == 0 && times.Count == 0) return GameThread.Invalid("Give an interval in minutes or at least one daily time.");
                if (id == null && _items.Count >= MaxItems) return GameThread.Error(StatusCodes.Status409Conflict, "too_many", $"At most {MaxItems} scheduled announcements.");
                // Kept to undo exactly this change if the file cannot be written (send times and counts stay as they are).
                var (oldText, oldInterval, oldTimes, oldEnabled) = (it.Text, it.IntervalMinutes, it.Times, it.Enabled);
                it.Text = text;
                it.IntervalMinutes = interval;
                it.Times = times.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (body.Enabled != null) it.Enabled = body.Enabled.Value;
                if (id == null) { it.Id = _items.Count == 0 ? 1 : _items.Max(x => x.Id) + 1; _items.Add(it); }
                if (TryWrite() is string err)
                {
                    if (id == null) _items.Remove(it);
                    else (it.Text, it.IntervalMinutes, it.Times, it.Enabled) = (oldText, oldInterval, oldTimes, oldEnabled);
                    return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", err);
                }
                SEnvir.Log($"[Web Admin] Scheduled announcement #{it.Id} {(id == null ? "added" : "changed")} ({(it.Enabled ? "on" : "off")}, every {it.IntervalMinutes} min, at {string.Join(" ", it.Times)}): {GameThread.OneLine(it.Text)}; by {GameThread.Who(context)}");
                return Results.Ok(View(it));
            }
        }

        /// <summary>When it is next due (local time), or null if off.</summary>
        public static DateTime? Next(Item i, DateTime now)
        {
            if (!i.Enabled) return null;
            DateTime? best = null;
            if (i.IntervalMinutes > 0)
            {
                DateTime n = (i.LastSent ?? i.Created).AddMinutes(i.IntervalMinutes);
                best = n < now ? now : n;
            }
            foreach (string t in i.Times)
            {
                if (!TimeSpan.TryParseExact(t, @"hh\:mm", CultureInfo.InvariantCulture, out TimeSpan ts)) continue;
                DateTime d = now.Date + ts;
                if (d <= now && (i.LastSent ?? DateTime.MinValue) >= d) d = d.AddDays(1);
                else if (d <= now - DailyWindow) d = d.AddDays(1);
                if (best == null || d < best) best = d;
            }
            return best;
        }

        /// <summary>True when it should be sent at <paramref name="now"/>.</summary>
        public static bool Due(Item i, DateTime now)
        {
            if (!i.Enabled) return false;
            if (i.IntervalMinutes > 0 && now >= (i.LastSent ?? i.Created).AddMinutes(i.IntervalMinutes)) return true;
            foreach (string t in i.Times)
            {
                if (!TimeSpan.TryParseExact(t, @"hh\:mm", CultureInfo.InvariantCulture, out TimeSpan ts)) continue;
                DateTime d = now.Date + ts;
                if (now >= d && now - d < DailyWindow && (i.LastSent ?? DateTime.MinValue) < d) return true;
            }
            return false;
        }

        private static int Broadcast(string text)
        {
            int sent = 0;
            foreach (SConnection con in SEnvir.Connections)
            {
                if (con.Stage != GameStage.Game && con.Stage != GameStage.Observer) continue;
                con.ReceiveChat(text, MessageType.Announcement);
                sent++;
            }
            return sent;
        }

        private static int _ticking;

        private static void Tick(DateTime now)
        {
            if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
            try
            {
                if (ServerControl.State != EnvironmentState.Running || !MainThreadDispatcher.IsRunning) return;
                List<Item> due;
                lock (Gate)
                {
                    due = _items.Where(i => Due(i, now)).ToList();
                    // Marked sent before queuing, so a slow game loop cannot make the next tick queue it again.
                    foreach (Item i in due) i.LastSent = now;
                }
                if (due.Count == 0) return;
                MainThreadDispatcher.InvokeAsync(() =>
                {
                    foreach (Item i in due)
                    {
                        int sent = Broadcast(i.Text);
                        lock (Gate) i.SentCount++;
                        SEnvir.Log($"[Web Admin] Scheduled announcement #{i.Id} to {sent}: {GameThread.OneLine(i.Text)}");
                    }
                    lock (Gate) TryWrite();
                    return 0;
                }).Wait(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex) { SEnvir.Log("[Web Admin] Scheduled announcements: " + ex.Message); }
            finally { Interlocked.Exchange(ref _ticking, 0); }
        }

        private static void Load()
        {
            lock (Gate)
            {
                _items = new List<Item>();
                try
                {
                    if (File.Exists(FilePath))
                        _items = JsonSerializer.Deserialize<List<Item>>(File.ReadAllText(FilePath)) ?? new List<Item>();
                }
                catch (Exception ex) { SEnvir.Log($"[Web Admin] {FilePath} could not be read ({ex.Message}); starting with no scheduled announcements."); }
            }
        }

        /// <summary>Writes the file; returns the error text if it could not (the caller undoes its change).</summary>
        private static string TryWrite()
        {
            try { Write(); return null; }
            catch (Exception ex) { SEnvir.Log("[Web Admin] Announcements.json could not be written: " + ex.Message); return "Announcements.json could not be written: " + ex.Message; }
        }

        private static void Write()
        {
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_items, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, true);
        }
    }
}
