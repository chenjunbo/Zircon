using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Server settings (replaces ConfigView): every [ConfigSection] property of <see cref="Config"/>, edited by section
    /// and written back to Server.ini. Secrets are never returned, only whether they are set.
    /// </summary>
    public static class ConfigEndpoints
    {
        public const int MaxStringLength = 500;

        /// <summary>Never sent to the browser; a new value may be written.</summary>
        public static readonly HashSet<string> Secrets = new(StringComparer.Ordinal)
            { nameof(Config.MasterPassword), nameof(Config.SyncKey), nameof(Config.MailPassword), nameof(Config.EncryptionKey), nameof(Config.UsersEncryptionKey), nameof(Config.WebHookUrl), nameof(Config.ServerUpdateKey) };

        /// <summary>Database encryption is changed through its own flow (P1-13), never as a plain setting.</summary>
        public static readonly HashSet<string> ReadOnly = new(StringComparer.Ordinal)
            { nameof(Config.EncryptionEnabled), nameof(Config.EncryptionKey), nameof(Config.UsersEncryptionKey) };

        /// <summary>Read once when the process starts (the web admin listener itself).</summary>
        public static readonly HashSet<string> NeedsProcessRestart = new(StringComparer.Ordinal)
            { nameof(Config.EnableWebAdmin), nameof(Config.WebAdminBindAddress), nameof(Config.WebAdminPort), nameof(Config.PatchHttpPort), nameof(Config.PatchHttpBindAddress), nameof(Config.StatsSampleSeconds) };

        /// <summary>Read when the game world starts (stop and start it from the dashboard).</summary>
        public static readonly HashSet<string> NeedsWorldRestart = new(StringComparer.Ordinal)
        {
            nameof(Config.IPAddress), nameof(Config.Port), nameof(Config.UserCountPort),
            nameof(Config.MapPath), nameof(Config.LazyLoadMaps), nameof(Config.StarterGuildName),
            nameof(Config.EnableWebServer), nameof(Config.WebPrefix), nameof(Config.BuyPrefix), nameof(Config.IPNPrefix),
        };

        private static readonly HashSet<string> Rates = new(StringComparer.Ordinal)
            { nameof(Config.ExperienceRate), nameof(Config.DropRate), nameof(Config.GoldRate), nameof(Config.SkillRate), nameof(Config.CompanionRate) };

        /// <summary>Integers that must be at least 1 (0 would divide by zero or disable the game).</summary>
        private static readonly HashSet<string> AtLeastOne = new(StringComparer.Ordinal)
        {
            nameof(Config.MaxLevel), nameof(Config.MaxViewRange), nameof(Config.MaxActionRange), nameof(Config.MaxPacket), nameof(Config.DayCycleCount),
            nameof(Config.WebAdminMaxFailedLogins), nameof(Config.FishPointsRequired), nameof(Config.MailPort), nameof(Config.UserBackupIntervalMinutes),
        };

        /// <summary>Durations that must be positive.</summary>
        private static readonly Dictionary<string, TimeSpan> MinDuration = new(StringComparer.Ordinal)
        {
            [nameof(Config.TimeOut)] = TimeSpan.FromSeconds(1),
            [nameof(Config.PingDelay)] = TimeSpan.FromMilliseconds(100),
            [nameof(Config.DBSaveDelay)] = TimeSpan.FromSeconds(30),
            [nameof(Config.WebAdminTokenLifetime)] = TimeSpan.FromMinutes(1),
            [nameof(Config.WebHookInterval)] = TimeSpan.FromSeconds(10),
        };

        private const int MinMasterPasswordLength = 8;

        private static readonly object SaveLock = new object();

        public sealed class Field
        {
            public string Section;
            public PropertyInfo Property;
            public string Name => Property.Name;
        }

        /// <summary>Config properties in file order, with the section each belongs to (as ConfigReader reads them).</summary>
        public static readonly IReadOnlyList<Field> Fields = BuildFields();

        private static List<Field> BuildFields()
        {
            var list = new List<Field>();
            string section = null;
            foreach (PropertyInfo property in typeof(Config).GetProperties(BindingFlags.Public | BindingFlags.Static))
            {
                ConfigSection attr = property.GetCustomAttribute<ConfigSection>();
                if (attr != null) section = attr.Section;
                if (section == null || property.GetCustomAttribute<ConfigPropertyIgnore>() != null) continue;
                if (!property.CanWrite) continue;
                list.Add(new Field { Section = section, Property = property });
            }
            return list;
        }

        public record ConfigChange(Dictionary<string, JsonElement> Values);

        public static void Map(IEndpointRouteBuilder app)
        {
            var group = app.MapGroup("/api/config").RequireAuthorization();
            group.MapGet("", () => Results.Ok(Describe()));
            group.MapPut("", (ConfigChange body, HttpContext context) => Update(body, context));
        }

        public static string TypeName(Type type) =>
            type == typeof(bool) ? "bool" :
            type == typeof(int) ? "int" :
            type == typeof(ushort) ? "ushort" :
            type == typeof(string) ? "string" :
            type == typeof(TimeSpan) ? "timespan" :
            type == typeof(DateTime) ? "datetime" : type.Name;

        public static object ToJson(object value) => value switch
        {
            TimeSpan t => t.ToString("c", CultureInfo.InvariantCulture),
            DateTime d => d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            _ => value,
        };

        private static object Describe()
        {
            string path = ConfigReader.AdjustPath(typeof(Config).GetCustomAttribute<ConfigPath>().Path, typeof(Config).Assembly);
            var sections = Fields.GroupBy(f => f.Section).Select(g => new
            {
                name = g.Key,
                fields = g.Select(f =>
                {
                    object value = f.Property.GetValue(null);
                    bool secret = Secrets.Contains(f.Name);
                    return new
                    {
                        name = f.Name,
                        type = TypeName(f.Property.PropertyType),
                        value = secret ? null : ToJson(value),
                        secret,
                        set = secret ? !string.IsNullOrEmpty(value as string) : (bool?)null,
                        readOnly = ReadOnly.Contains(f.Name),
                        restart = NeedsProcessRestart.Contains(f.Name) ? "process" : NeedsWorldRestart.Contains(f.Name) ? "world" : null,
                        min = MinFor(f),
                    };
                }).ToList(),
            }).ToList();

            return new { file = path, sections };
        }

        private static object MinFor(Field f)
        {
            Type t = f.Property.PropertyType;
            if (t == typeof(int))
            {
                if (f.Name == nameof(Config.MaxCurse)) return null;
                return AtLeastOne.Contains(f.Name) ? 1 : 0;
            }
            if (t == typeof(ushort)) return f.Name.EndsWith("Port", StringComparison.Ordinal) ? 1 : 0;
            if (t == typeof(TimeSpan)) return ToJson(MinDuration.TryGetValue(f.Name, out var min) ? min : TimeSpan.Zero);
            return null;
        }

        /// <summary>Parses and checks one value. Returns an error message, or null with the parsed value.</summary>
        public static string Parse(Field f, JsonElement json, out object value)
        {
            value = null;
            Type t = f.Property.PropertyType;
            try
            {
                if (t == typeof(bool))
                {
                    if (json.ValueKind != JsonValueKind.True && json.ValueKind != JsonValueKind.False) return "must be true or false";
                    value = json.GetBoolean();
                }
                else if (t == typeof(int))
                {
                    if (json.ValueKind != JsonValueKind.Number || !json.TryGetInt32(out int i)) return "must be a whole number";
                    if (f.Name == nameof(Config.MaxCurse)) { if (i > 0) return "must be 0 or less"; }
                    else if (i < (AtLeastOne.Contains(f.Name) ? 1 : 0)) return $"must be at least {(AtLeastOne.Contains(f.Name) ? 1 : 0)}";
                    value = i;
                }
                else if (t == typeof(ushort))
                {
                    if (json.ValueKind != JsonValueKind.Number || !json.TryGetInt32(out int i) || i < 0 || i > ushort.MaxValue) return "must be 0 to 65535";
                    if (i == 0 && f.Name.EndsWith("Port", StringComparison.Ordinal)) return "must be 1 to 65535";
                    value = (ushort)i;
                }
                else if (t == typeof(string))
                {
                    if (json.ValueKind != JsonValueKind.String) return "must be text";
                    string s = json.GetString();
                    if (s.Length > MaxStringLength) return $"must be at most {MaxStringLength} characters";
                    if (s.Any(char.IsControl)) return "must not contain line breaks or control characters";
                    if ((f.Name == nameof(Config.IPAddress) || f.Name == nameof(Config.WebAdminBindAddress) || f.Name == nameof(Config.PatchHttpBindAddress)) && !IPAddress.TryParse(s, out _))
                        return "must be an IP address";
                    if (f.Name == nameof(Config.MasterPassword) && s.Length < MinMasterPasswordLength)
                        return $"must be at least {MinMasterPasswordLength} characters";
                    if (f.Name == nameof(Config.MasterPassword) && s == AdminAuth.DefaultMasterPassword)
                        return "must not be the built-in default";
                    value = s;
                }
                else if (t == typeof(TimeSpan))
                {
                    if (json.ValueKind != JsonValueKind.String || !TimeSpan.TryParse(json.GetString(), CultureInfo.InvariantCulture, out TimeSpan ts))
                        return "must be a duration such as 00:05:00 or 1.00:00:00";
                    TimeSpan min = MinDuration.TryGetValue(f.Name, out var m) ? m : TimeSpan.Zero;
                    if (ts < min) return $"must be at least {min.ToString("c", CultureInfo.InvariantCulture)}";
                    value = ts;
                }
                else if (t == typeof(DateTime))
                {
                    if (json.ValueKind != JsonValueKind.String ||
                        !DateTime.TryParse(json.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime d))
                        return "must be a date such as 2026-12-31T00:00:00 (UTC)";
                    value = DateTime.SpecifyKind(d, DateTimeKind.Utc);
                }
                else return "cannot be edited here";
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException)
            {
                return "has the wrong type";
            }
            return null;
        }

        private static async Task<IResult> Update(ConfigChange body, HttpContext context)
        {
            if (body?.Values == null || body.Values.Count == 0) return GameThread.Invalid("No values given.");

            var state = ServerControl.State;
            if (state != EnvironmentState.Running && state != EnvironmentState.Stopped)
                return GameThread.Error(StatusCodes.Status409Conflict, "busy_state", "The game world is starting or stopping; try again in a moment.");

            var byName = Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
            var parsed = new Dictionary<Field, object>();
            var errors = new Dictionary<string, string>();
            foreach (var pair in body.Values)
            {
                if (!byName.TryGetValue(pair.Key, out Field f)) { errors[pair.Key] = "is not a setting"; continue; }
                if (ReadOnly.Contains(f.Name)) { errors[pair.Key] = "is read-only here"; continue; }
                string error = Parse(f, pair.Value, out object value);
                if (error != null) errors[pair.Key] = error;
                else parsed[f] = value;
            }

            CheckRules(parsed, errors);

            var current = (AdminSession)context.Items[AdminTokenHandler.TokenItem];
            if (current?.Role == AdminRole.Master && parsed.Any(p => p.Key.Name == nameof(Config.WebAdminAllowMasterPassword) && (bool)p.Value == false))
                errors[nameof(Config.WebAdminAllowMasterPassword)] = "cannot be turned off while signed in with the master password (sign in with an admin account first)";

            if (errors.Count > 0)
                return Results.Json(new { error = "invalid", message = string.Join("; ", errors.Select(e => $"{e.Key} {e.Value}")), fields = errors },
                    statusCode: StatusCodes.Status400BadRequest);

            // Only real changes are applied and logged.
            var changes = parsed.Where(p => !Equals(p.Key.Property.GetValue(null), p.Value)).ToList();
            if (changes.Count == 0)
                return Results.Ok(new { changed = Array.Empty<string>(), restart = (string)null });

            if (state == EnvironmentState.Running)
            {
                IResult result = await GameThread.Run(() => { ApplyChanges(changes); return Results.Ok(); });
                if (result is not Microsoft.AspNetCore.Http.HttpResults.Ok) return result;
            }
            else ApplyChanges(changes);
            SaveAfter(changes);

            if (changes.Any(c => c.Key.Name == nameof(Config.MasterPassword) || c.Key.Name == nameof(Config.WebAdminAllowMasterPassword)))
                AdminAuth.Sessions.RevokeRole(AdminRole.Master, current?.Token);

            var names = changes.Select(c => c.Key.Name).ToList();
            string restart = RestartFor(names);
            SEnvir.Log($"[Web Admin] Settings changed: {Described(changes)}; by {GameThread.Who(context)}");

            return Results.Ok(new { changed = names, restart });
        }

        private static string RestartFor(List<string> names) =>
            names.Any(NeedsProcessRestart.Contains) ? "process" : names.Any(NeedsWorldRestart.Contains) ? "world" : null;

        private static string Described(List<KeyValuePair<Field, object>> changes) => string.Join(", ", changes.Select(c => Secrets.Contains(c.Key.Name)
            ? $"{c.Key.Section}.{c.Key.Name}=(secret)"
            : $"{c.Key.Section}.{c.Key.Name}={ToJson(c.Value)}"));

        /// <summary>Sets the values on the game thread (or with the world stopped) and tells online clients what they show.</summary>
        private static void ApplyChanges(List<KeyValuePair<Field, object>> changes)
        {
            foreach (var (f, value) in changes) f.Property.SetValue(null, value);
            if (changes.Any(c => Rates.Contains(c.Key.Name)) && SEnvir.Started) SEnvir.ServerBuffChanged = true;
            if (changes.Any(c => c.Key.Name is nameof(Config.WeaponRefineCap) or nameof(Config.WeaponRefineCapRarityStep)) && SEnvir.Started)
                SEnvir.BroadcastWeaponRefineLimit(); // decision 15
            if (changes.Any(c => c.Key.Name is nameof(Config.FastFireMagic) or nameof(Config.MagicMaxLevel)) && SEnvir.Started)
                SEnvir.BroadcastCastSettings(); // P2-18
            if (changes.Any(c => c.Key.Name == nameof(Config.AllowAutoPickup)) && SEnvir.Started)
                SEnvir.BroadcastPickupFilters(); // decision 18
            if (changes.Any(c => c.Key.Name is nameof(Config.AllowAutoHunt) or nameof(Config.AutoHuntTimedRandom) or nameof(Config.AutoHuntRepair) or nameof(Config.AutoHuntRepairCostPercent)) && SEnvir.Started)
                SEnvir.BroadcastAutoHunt(); // decision 18
            if (changes.Any(c => c.Key.Name.StartsWith("Assist", StringComparison.Ordinal)) && SEnvir.Started)
                SEnvir.BroadcastAssistRules(); // P6-1
            if (changes.Any(c => c.Key.Name == nameof(Config.WebAdminClientPath)))
                MapArt.Reset();
        }

        private static void SaveAfter(List<KeyValuePair<Field, object>> changes)
        {
            if (changes.Any(c => c.Key.Name is nameof(Config.VersionPath) or nameof(Config.CheckVersion) or nameof(Config.PatchAllowsClientVersion)
                    or nameof(Config.PatchClientFolder) or nameof(Config.PatchPlatformFolders)))
            {
                Config.LoadVersion();
                if (Config.PatchNotifyPlayers && MainThreadDispatcher.IsRunning) // P9-13: only those whose client is now refused
                    _ = MainThreadDispatcher.InvokeAsync(() => ClientUpdateNotice.Send(everyone: false).Outdated);
            }
            lock (SaveLock)
                ConfigReader.Save(typeof(Config).Assembly);
        }

        /// <summary>
        /// @修改配置 (P2-8, decision 13): one setting changed from the game, on the game thread, with the same checks as the
        /// settings page and saved to Server.ini. Secrets, encryption, network and web admin settings are left to the web admin.
        /// Returns the message for the game master.
        /// </summary>
        public static string ChangeFromGame(string name, string text, string who)
        {
            Field f = Fields.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (f == null) return $"没有这个配置：{name}";
            if (Secrets.Contains(f.Name) || ReadOnly.Contains(f.Name) || NeedsProcessRestart.Contains(f.Name) || NeedsWorldRestart.Contains(f.Name)
                || f.Name.StartsWith("WebAdmin", StringComparison.Ordinal) || f.Name.StartsWith("Sync", StringComparison.Ordinal))
                return $"{f.Name} 只能在网页后台的服务器设置里修改";

            Type t = f.Property.PropertyType;
            JsonElement json;
            if (t == typeof(bool)) json = bool.TryParse(text, out bool b) ? JsonSerializer.SerializeToElement(b) : JsonSerializer.SerializeToElement(text);
            else if (t == typeof(int) || t == typeof(ushort)) json = long.TryParse(text, out long n) ? JsonSerializer.SerializeToElement(n) : JsonSerializer.SerializeToElement(text);
            else json = JsonSerializer.SerializeToElement(text);

            string error = Parse(f, json, out object value);
            var parsed = new Dictionary<Field, object>();
            var errors = new Dictionary<string, string>();
            if (error == null) { parsed[f] = value; CheckRules(parsed, errors); }
            else errors[f.Name] = error;
            if (errors.Count > 0) return $"{f.Name} 没有修改：" + string.Join("; ", errors.Select(e => $"{e.Key} {e.Value}"));

            if (Equals(f.Property.GetValue(null), value)) return $"{f.Name} 已经是 {ToJson(value)}";
            var changes = parsed.ToList();
            ApplyChanges(changes);
            SaveAfter(changes);
            SEnvir.Log($"[GM] Settings changed: {Described(changes)}; by {who}");
            return $"{f.Name} 已设为 {ToJson(value)}，已保存到 Server.ini";
        }

        /// <summary>Pairs that must stay ordered and values that must not be negative, checked against the values after the change.</summary>
        private static void CheckRules(Dictionary<Field, object> parsed, Dictionary<string, string> errors)
        {
            var byName = Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
            object After(string name) => parsed.FirstOrDefault(p => p.Key.Name == name).Value ?? byName[name].Property.GetValue(null);
            if ((int)After(nameof(Config.FishPointSuccessRewardMin)) > (int)After(nameof(Config.FishPointSuccessRewardMax)))
                errors[nameof(Config.FishPointSuccessRewardMin)] = "must not be above FishPointSuccessRewardMax";
            if ((int)After(nameof(Config.FishPointFailureRewardMin)) > (int)After(nameof(Config.FishPointFailureRewardMax)))
                errors[nameof(Config.FishPointFailureRewardMin)] = "must not be above FishPointFailureRewardMax";
            if ((int)After(nameof(Config.MineOrePurityMin)) > (int)After(nameof(Config.MineOrePurityMax)) && (int)After(nameof(Config.MineOrePurityMax)) > 0)
                errors[nameof(Config.MineOrePurityMin)] = "must not be above MineOrePurityMax";
            foreach (string name in new[] { nameof(Config.UnloadIdleMapsMinutes), nameof(Config.AutoHuntSearchRange), nameof(Config.DropMinArmourLevel), nameof(Config.DropMinWeaponLevel), nameof(Config.RankingTopLimit), nameof(Config.WeaponRefineMaxChanceBase), nameof(Config.WeaponRefineChanceBase), nameof(Config.WeaponRefineChancePerLevel), nameof(Config.WeaponRefineCap), nameof(Config.WeaponRefineCapRarityStep), nameof(Config.ConnectionLimit), nameof(Config.PetChaseRange), nameof(Config.MinCommonPotionDropPrice), nameof(Config.MineOrePurityMin), nameof(Config.MineOrePurityMax), nameof(Config.BossDropRateLevel) })
                if ((int)After(name) < 0) errors[name] = "must not be negative (0 turns it off)";
            foreach (string name in new[] { nameof(Config.MaxViewRange), nameof(Config.MaxActionRange) })
                if ((int)After(name) < 1) errors[name] = "must be at least 1 cell";
            foreach (string name in new[] { nameof(Config.ConquestWarDays), nameof(Config.ConquestRegisterDays) })
                if (ConquestRules.ParseDays((string)After(name)) == null) errors[name] = "must be days 1 (Monday) to 7 (Sunday) separated by commas, or empty";
            if ((int)After(nameof(Config.ConquestLeadDays)) < 0 || (int)After(nameof(Config.ConquestLeadDays)) > 14) errors[nameof(Config.ConquestLeadDays)] = "must be 0 to 14 days";
            if ((int)After(nameof(Config.AutoHuntRepairCostPercent)) < 100 || (int)After(nameof(Config.AutoHuntRepairCostPercent)) > 1000)
                errors[nameof(Config.AutoHuntRepairCostPercent)] = "must be 100 to 1000";
            if ((int)After(nameof(Config.MagicMaxLevel)) < Globals.MagicMaxLevel || (int)After(nameof(Config.MagicMaxLevel)) > 10)
                errors[nameof(Config.MagicMaxLevel)] = $"must be {Globals.MagicMaxLevel} to 10";
            if ((int)After(nameof(Config.BossDropRate)) < -100) errors[nameof(Config.BossDropRate)] = "must not be below -100 (no drops)";
        }
    }
}
