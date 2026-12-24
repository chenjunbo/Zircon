using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// P5-13 item 10: history for the trend charts. Every <see cref="Config.StatsSampleSeconds"/> one sample (players,
    /// connections, objects, loops per second, CPU, memory, network) is appended to Logs/Stats-yyyy-MM.jsonl, also while
    /// the world is stopped (then only the process figures). <c>GET /api/stats/history?hours=24</c> gives at most
    /// <see cref="MaxPoints"/> points over the range: per point the average and the peak of each figure, and no point where
    /// nothing was sampled (the server was down), so the charts show the gap.
    /// </summary>
    public static class StatsHistory
    {
        public const int MaxPoints = 240;
        private static Timer _timer;
        private static readonly object FileLock = new();
        private static TimeSpan _lastCpu;
        private static DateTime _lastCpuTime;
        private static int _sampling;

        public sealed class Sample
        {
            [JsonPropertyName("t")] public DateTime Time { get; set; }
            [JsonPropertyName("run")] public bool Running { get; set; }
            [JsonPropertyName("p")] public int? Players { get; set; }
            [JsonPropertyName("c")] public int? Connections { get; set; }
            [JsonPropertyName("o")] public int? Objects { get; set; }
            [JsonPropertyName("l")] public int? Loops { get; set; }
            [JsonPropertyName("cpu")] public double Cpu { get; set; }
            [JsonPropertyName("mem")] public double MemoryMb { get; set; }
            [JsonPropertyName("dn")] public long? Down { get; set; }
            [JsonPropertyName("up")] public long? Up { get; set; }
        }

        public static string Folder => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
        private static string FileFor(DateTime utc) => Path.Combine(Folder, $"Stats-{utc:yyyy-MM}.jsonl");

        public static void Start()
        {
            if (_timer != null || Config.StatsSampleSeconds <= 0) return;
            int seconds = Math.Max(5, Config.StatsSampleSeconds);
            using (Process p = Process.GetCurrentProcess()) { _lastCpu = p.TotalProcessorTime; _lastCpuTime = DateTime.UtcNow; }
            _timer = new Timer(_ => _ = TakeSample(), null, TimeSpan.FromSeconds(Math.Min(seconds, 10)), TimeSpan.FromSeconds(seconds));
            CleanUp();
        }

        public static void Stop()
        {
            _timer?.Dispose();
            _timer = null;
        }

        private static async Task TakeSample()
        {
            if (Interlocked.Exchange(ref _sampling, 1) == 1) return;
            try
            {
                var s = new Sample { Time = DateTime.UtcNow };
                using (Process process = Process.GetCurrentProcess())
                {
                    TimeSpan cpu = process.TotalProcessorTime;
                    double wall = (s.Time - _lastCpuTime).TotalSeconds;
                    s.Cpu = wall > 0 ? Math.Round(Math.Clamp((cpu - _lastCpu).TotalSeconds / wall / Environment.ProcessorCount * 100, 0, 100), 1) : 0;
                    _lastCpu = cpu; _lastCpuTime = s.Time;
                    s.MemoryMb = Math.Round(process.WorkingSet64 / 1048576.0, 1);
                }
                if (ServerControl.State == EnvironmentState.Running)
                {
                    try
                    {
                        Task<object> game = MainThreadDispatcher.InvokeAsync<object>(() =>
                        {
                            s.Players = SEnvir.Players.Count;
                            s.Connections = SEnvir.Connections.Count;
                            s.Objects = SEnvir.Objects.Count;
                            s.Loops = SEnvir.LoopCount;
                            s.Down = SEnvir.DownloadSpeed;
                            s.Up = SEnvir.UploadSpeed;
                            return null;
                        });
                        if (await Task.WhenAny(game, Task.Delay(TimeSpan.FromSeconds(3))) == game) { await game; s.Running = true; }
                    }
                    catch (Exception) { s.Running = false; }
                }
                Append(s);
            }
            catch (Exception ex) { SEnvir.Log("[Stats] sample failed: " + ex.Message); }
            finally { Interlocked.Exchange(ref _sampling, 0); }
        }

        public static void Append(Sample s)
        {
            lock (FileLock)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(FileFor(s.Time), JsonSerializer.Serialize(s) + "\n");
            }
        }

        private static void CleanUp()
        {
            try
            {
                if (!Directory.Exists(Folder)) return;
                DateTime oldest = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1).AddMonths(-Math.Max(1, Config.StatsKeepMonths) + 1);
                foreach (string file in Directory.GetFiles(Folder, "Stats-*.jsonl"))
                    if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file)[6..], "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime month)
                        && month < oldest)
                        File.Delete(file);
            }
            catch (Exception ex) { SEnvir.Log("[Stats] clean-up failed: " + ex.Message); }
        }

        /// <summary>The samples from <paramref name="from"/> to <paramref name="to"/> (UTC), oldest first.</summary>
        public static List<Sample> Read(DateTime from, DateTime to)
        {
            var list = new List<Sample>();
            for (DateTime month = new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Utc); month <= to; month = month.AddMonths(1))
            {
                string file = FileFor(month);
                if (!File.Exists(file)) continue;
                string[] lines;
                lock (FileLock) lines = File.ReadAllLines(file);
                foreach (string line in lines)
                {
                    if (line.Length == 0) continue;
                    try
                    {
                        Sample s = JsonSerializer.Deserialize<Sample>(line);
                        if (s != null && s.Time >= from && s.Time <= to) list.Add(s);
                    }
                    catch (JsonException) { } // a line cut short when the process stopped
                }
            }
            return list.OrderBy(s => s.Time).ToList();
        }

        public static void Map(IEndpointRouteBuilder app)
        {
            app.MapGet("/api/stats/history", (int? hours) => History(hours ?? 24)).RequireAuthorization();
        }

        private static IResult History(int hours)
        {
            hours = Math.Clamp(hours, 1, 24 * 400);
            DateTime to = DateTime.UtcNow, from = to.AddHours(-hours);
            List<Sample> samples = Read(from, to);
            double bucket = Math.Max(Math.Max(5, Config.StatsSampleSeconds), hours * 3600.0 / MaxPoints);
            static double? Avg(IEnumerable<double?> v) { var x = v.Where(d => d.HasValue).Select(d => d.Value).ToList(); return x.Count == 0 ? null : Math.Round(x.Average(), 1); }
            static double? Max(IEnumerable<double?> v) { var x = v.Where(d => d.HasValue).Select(d => d.Value).ToList(); return x.Count == 0 ? null : x.Max(); }
            var points = samples.GroupBy(s => (long)((s.Time - from).TotalSeconds / bucket)).OrderBy(g => g.Key).Select(g => new
            {
                t = from.AddSeconds((g.Key + 0.5) * bucket),
                n = g.Count(),
                running = g.Any(s => s.Running),
                players = Avg(g.Select(s => (double?)s.Players)), playersMax = Max(g.Select(s => (double?)s.Players)),
                connections = Avg(g.Select(s => (double?)s.Connections)), connectionsMax = Max(g.Select(s => (double?)s.Connections)),
                objects = Avg(g.Select(s => (double?)s.Objects)),
                loops = Avg(g.Select(s => (double?)s.Loops)),
                cpu = Avg(g.Select(s => (double?)s.Cpu)), cpuMax = Max(g.Select(s => (double?)s.Cpu)),
                memoryMb = Avg(g.Select(s => (double?)s.MemoryMb)),
                down = Avg(g.Select(s => (double?)s.Down)), up = Avg(g.Select(s => (double?)s.Up)),
            }).ToList();
            return Results.Ok(new { from, to, bucketSeconds = Math.Round(bucket), sampleSeconds = Config.StatsSampleSeconds, samples = samples.Count, points });
        }
    }
}
