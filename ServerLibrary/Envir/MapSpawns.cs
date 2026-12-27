using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Server.Envir
{
    /// <summary>
    /// Monster numbers set in the web admin (map page, 地图刷怪), kept next to Server.ini in MapSpawns.json:
    /// <list type="bullet">
    /// <item>a percent per map (100 = as the spawn rows say, 300 = three times as many, 0 = none), on top of
    /// <see cref="Config.MonsterSpawnPercent"/> for every map;</item>
    /// <item>an upper count per spawn row: the row's Count is the least, and each time the spawn refills it picks a number
    /// from Count to this one.</item>
    /// </list>
    /// Read and changed on the game thread only.
    /// </summary>
    public static class MapSpawns
    {
        public sealed class Data
        {
            public Dictionary<int, int> MapPercent { get; set; } = new();
            public Dictionary<int, int> CountMax { get; set; } = new();
        }

        public const int MaxPercent = 1000, MaxCount = 10000;

        public static string FilePath { get; set; } = Path.Combine(Directory.GetCurrentDirectory(), "MapSpawns.json");

        private static Data _data;
        public static Data Current => _data ??= Load();

        private static Data Load()
        {
            try
            {
                if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath)) ?? new Data();
            }
            catch (Exception ex) { SEnvir.Log($"[MapSpawns] {FilePath} could not be read ({ex.Message}); using none."); }
            return new Data();
        }

        /// <summary>Reads the file again (a test or a restore changed it).</summary>
        public static void Reload() => _data = null;

        private static void Save()
        {
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, true);
        }

        public static int MapPercent(int mapIndex) => Current.MapPercent.TryGetValue(mapIndex, out int p) ? p : 100;

        public static void SetMapPercent(int mapIndex, int percent)
        {
            percent = Math.Clamp(percent, 0, MaxPercent);
            if (percent == 100) Current.MapPercent.Remove(mapIndex); else Current.MapPercent[mapIndex] = percent;
            Save();
        }

        /// <summary>The most a spawn row keeps alive before the percents (its Count when no range is set).</summary>
        public static int CountMax(RespawnInfo info) => CountMax(info.Index, info.Count);

        public static int CountMax(int respawnIndex, int count) =>
            Current.CountMax.TryGetValue(respawnIndex, out int max) && max > count ? max : count;

        public static void SetCountMax(int respawnIndex, int max)
        {
            if (max <= 0) Current.CountMax.Remove(respawnIndex); else Current.CountMax[respawnIndex] = Math.Min(max, MaxCount);
            Save();
        }

        /// <summary>A count for one refill: from the row's Count to its upper count.</summary>
        public static int Roll(RespawnInfo info) => Roll(info.Index, info.Count);

        public static int Roll(int respawnIndex, int count)
        {
            int max = CountMax(respawnIndex, count);
            return max > count ? (SEnvir.Random ?? Random.Shared).Next(count, max + 1) : count;
        }

        /// <summary>How many to keep alive: the rolled count times the dungeon's multiplier (not for bosses), the server's
        /// percent and the map's (for bosses only with <see cref="Config.MonsterSpawnPercentBosses"/>).</summary>
        public static int Target(int count, bool boss, decimal dungeonMultiplier, int mapIndex)
        {
            decimal m = boss ? 1M : dungeonMultiplier;
            if (!boss || Config.MonsterSpawnPercentBosses)
                m *= Math.Clamp(Config.MonsterSpawnPercent, 0, MaxPercent) / 100M * MapPercent(mapIndex) / 100M;
            return (int)Math.Ceiling(Math.Clamp(count * m, 0M, MaxCount));
        }
    }
}
