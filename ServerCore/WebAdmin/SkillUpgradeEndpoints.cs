using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Library;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// 技能导师 settings (<see cref="SkillUpgrade"/>): on or off (off by default), the two materials, the price of each level
    /// (gold, materials, 元宝) and the skills only 元宝 raises. Kept in SkillUpgrade.json beside Server.ini. The NPC comes
    /// from the "skill-tutor" content pack.
    /// </summary>
    public static class SkillUpgradeEndpoints
    {
        public static string FilePath { get; set; } = Path.Combine(Directory.GetCurrentDirectory(), "SkillUpgrade.json");
        private static readonly object Gate = new();
        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public record SettingsRequest(bool Enabled, string Item1, string Item2, List<SkillUpgrade.Level> Levels, List<string> Advanced);

        public static void Map(IEndpointRouteBuilder app)
        {
            Load();
            var g = app.MapGroup("/api/skill-upgrade").RequireAuthorization();
            g.MapGet("", () => GameThread.Run(() => Results.Ok(View())));
            g.MapPut("", (SettingsRequest body, HttpContext c) => GameThread.Run(() => Put(body, c)));
        }

        private static object View()
        {
            var cfg = SkillUpgrade.Current;
            return new
            {
                enabled = cfg.Enabled, item1 = cfg.Item1, item2 = cfg.Item2,
                item1Found = SkillUpgrade.Material(cfg.Item1)?.ItemName, item2Found = SkillUpgrade.Material(cfg.Item2)?.ItemName,
                maxLevel = SEnvir.MagicMaxLevel,
                levels = cfg.Levels,
                advanced = cfg.Advanced,
                // Every skill of the game, for the advanced list.
                skills = SEnvir.MagicInfoList.Binding.Where(m => m.Magic != MagicType.None && !string.IsNullOrEmpty(m.Name))
                    .OrderBy(m => m.RequiredClass).ThenBy(m => m.Index)
                    .Select(m => new { magic = m.Magic.ToString(), name = m.Name, cls = m.RequiredClass.ToString() }).ToList(),
            };
        }

        private static IResult Put(SettingsRequest body, HttpContext c)
        {
            if (body == null) return GameThread.Invalid("No settings.");
            var levels = body.Levels ?? new List<SkillUpgrade.Level>();
            if (levels.Count < 1 || levels.Count > SkillUpgrade.MaxLevels) return GameThread.Invalid($"Give the price of levels 1 to {SkillUpgrade.MaxLevels}.");
            if (levels.Any(l => l == null || l.Gold < 0 || l.Gold > 2_000_000_000 || l.Item1 < 0 || l.Item1 > 10_000 || l.Item2 < 0 || l.Item2 > 10_000 || l.GameGold < 0 || l.GameGold > 10_000_000))
                return GameThread.Invalid("Prices must be 0 or more (gold up to 2,000,000,000, materials up to 10,000, 元宝 up to 10,000,000).");
            var m1 = SkillUpgrade.Material(body.Item1);
            if (m1 != null && m1 == SkillUpgrade.Material(body.Item2)) return GameThread.Invalid("The two materials are the same item.");
            if ((body.Item1?.Length ?? 0) > 50 || (body.Item2?.Length ?? 0) > 50) return GameThread.Invalid("A material name is too long.");
            var bad = new List<string>();
            var advanced = SkillUpgrade.NormaliseAdvanced(body.Advanced, bad);
            if (bad.Count > 0) return GameThread.Invalid("Unknown skills: " + string.Join(", ", bad));

            var next = new SkillUpgrade.Settings
            {
                Enabled = body.Enabled, Item1 = body.Item1?.Trim() ?? "", Item2 = body.Item2?.Trim() ?? "",
                Levels = levels.Select(l => new SkillUpgrade.Level { Gold = l.Gold, Item1 = l.Item1, Item2 = l.Item2, GameGold = l.GameGold }).ToList(),
                Advanced = advanced,
            };
            string error;
            lock (Gate)
            {
                error = TryWrite(next);
                if (error == null) SkillUpgrade.Current = next;
            }
            if (error != null) return GameThread.Error(StatusCodes.Status500InternalServerError, "save_failed", error);
            SEnvir.Log($"[Web Admin] Skill tutor: {(next.Enabled ? "on" : "off")}, {next.Levels.Count} level prices, {advanced.Count} advanced skills; by {GameThread.Who(c)}");
            return Results.Ok(View());
        }

        private static string TryWrite(SkillUpgrade.Settings settings)
        {
            try
            {
                string temp = FilePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
                File.Move(temp, FilePath, true);
                return null;
            }
            catch (Exception ex) { return $"{FilePath} could not be written: {ex.Message}"; }
        }

        private static void Load()
        {
            lock (Gate)
            {
                try
                {
                    if (!File.Exists(FilePath)) return;
                    var read = JsonSerializer.Deserialize<SkillUpgrade.Settings>(File.ReadAllText(FilePath), Json) ?? new SkillUpgrade.Settings();
                    // A hand-edited file: no missing lists or rows.
                    read.Levels = (read.Levels ?? new List<SkillUpgrade.Level>()).Where(l => l != null).Take(SkillUpgrade.MaxLevels).ToList();
                    if (read.Levels.Count == 0) read.Levels = SkillUpgrade.DefaultLevels();
                    read.Advanced = SkillUpgrade.NormaliseAdvanced(read.Advanced);
                    SkillUpgrade.Current = read;
                }
                catch (Exception ex) { SEnvir.Log($"[Web Admin] {FilePath} could not be read ({ex.Message}); the skill tutor stays off."); SkillUpgrade.Current = new SkillUpgrade.Settings(); }
            }
        }
    }
}
