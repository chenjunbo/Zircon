using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Library;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;
using Server.Models;

namespace Server.WebAdmin
{
    /// <summary>
    /// P5-16 ①②: the rest of a character's stored data, online or offline. Skills (learn, level, forget), rebirth, fame,
    /// crafting, HP/MP; where it stands (move to a map or to town, the bind point); divorce; reset the hermit points; clear
    /// the item cooldowns. Online changes go through the game's own code so the client sees them; what the client keeps
    /// to itself (rebirth, fame, crafting, a forgotten skill) changes only while the account is offline.
    /// </summary>
    public static class CharacterAdvancedEndpoints
    {
        public record AdvancedRequest(int? Rebirth, int? Fame, int? CraftingLevel, long? CraftingExperience, int? Hp, int? Mp);
        public record MoveRequest(string Map, int? X, int? Y, bool Town = false);
        public record BindRequest(int SafeZone);
        public record SkillRequest(string Magic, int Level);

        public const int MaxRebirth = 1000, MaxCraftingLevel = 100;

        public static void Map(IEndpointRouteBuilder app)
        {
            var c = app.MapGroup("/api/characters/{index:int}").RequireAuthorization();
            c.MapGet("/advanced", (int index) => GameThread.Run(() => Find(index) is CharacterInfo ch ? Results.Ok(Advanced(ch)) : GameThread.NotFound("Character")));
            c.MapPut("/advanced", (int index, AdvancedRequest body, HttpContext ctx) => GameThread.Run(() => Edit(index, body, ctx)));
            c.MapPost("/move", (int index, MoveRequest body, HttpContext ctx) => GameThread.Run(() => Move(index, body, ctx)));
            c.MapPost("/bind", (int index, BindRequest body, HttpContext ctx) => GameThread.Run(() => Bind(index, body, ctx)));
            c.MapPost("/divorce", (int index, HttpContext ctx) => GameThread.Run(() => Divorce(index, ctx)));
            c.MapPost("/reset-points", (int index, HttpContext ctx) => GameThread.Run(() => ResetPoints(index, ctx)));
            c.MapPost("/cooldowns/clear", (int index, HttpContext ctx) => GameThread.Run(() => ClearCooldowns(index, ctx)));
            c.MapPost("/skills", (int index, SkillRequest body, HttpContext ctx) => GameThread.Run(() => SetSkill(index, body, ctx)));
            c.MapPost("/buffs", (int index, PlayerOpsEndpoints.BuffRequest body, HttpContext ctx) => GameThread.Run(() => AddBuff(index, body, ctx)));
            c.MapPost("/buffs/{buff:int}/remove", (int index, int buff, HttpContext ctx) => GameThread.Run(() => RemoveBuff(index, buff, ctx)));
            c.MapPost("/skills/{magic:int}/remove", (int index, int magic, HttpContext ctx) => GameThread.Run(() => RemoveSkill(index, magic, ctx)));

            app.MapGet("/api/lookup/safezones", () => GameThread.Run(() => Results.Ok(
                SEnvir.SafeZoneInfoList.Binding.Where(s => s.BindRegion?.Map != null)
                    .Select(s => new { index = s.Index, map = s.BindRegion.Map.Description, region = s.BindRegion.Description, startClass = s.StartClass.ToString(),
                                       minLevel = s.BindRegion.Map.MinimumLevel, maxLevel = s.BindRegion.Map.MaximumLevel, requiredClass = s.BindRegion.Map.RequiredClass.ToString() })
                    .ToList()))).RequireAuthorization();
        }

        private static CharacterInfo Find(int index) => SEnvir.CharacterInfoList?.Binding.FirstOrDefault(c => c.Index == index);

        private static bool AccountOnline(CharacterInfo ch) => ch.Player != null || ch.Account?.Connection != null;

        private static IResult KickFirst() => GameThread.Error(StatusCodes.Status409Conflict, "online", "The account is logged in; kick it first.");

        /// <summary>Why the character could not enter the map (its level / class limits, as MapObject.Spawn checks), or null.</summary>
        public static string CannotEnter(CharacterInfo ch, MapInfo map)
        {
            if (map == null || ch.Account?.TempAdmin == true) return null;
            if (map.MinimumLevel > ch.Level) return $"{map.Description} needs level {map.MinimumLevel} (the character is {ch.Level}).";
            if (map.MaximumLevel > 0 && map.MaximumLevel < ch.Level) return $"{map.Description} is for level {map.MaximumLevel} or lower (the character is {ch.Level}).";
            if (map.RequiredClass != RequiredClass.None && map.RequiredClass != RequiredClass.All && ((int)map.RequiredClass & (1 << (int)ch.Class)) == 0)
                return $"{map.Description} is only for {map.RequiredClass} (the character is a {ch.Class}).";
            return null;
        }

        private static IResult CannotEnterError(string why) => GameThread.Error(StatusCodes.Status409Conflict, "map_refused", why);

        private static DateTime? Until(DateTime when) => when > SEnvir.Now ? DateTime.SpecifyKind(when.ToUniversalTime(), DateTimeKind.Utc) : null;

        public static object Advanced(CharacterInfo ch)
        {
            PlayerObject p = ch.Player;
            return new
            {
                rebirth = ch.Rebirth,
                fame = ch.Fame,
                craftingLevel = ch.CraftingLevel,
                craftingExperience = ch.CraftingExperience,
                hp = p?.CurrentHP ?? ch.CurrentHP,
                mp = p?.CurrentMP ?? ch.CurrentMP,
                map = ch.CurrentMap?.Description,
                mapFile = ch.CurrentMap?.FileName,
                mapIndex = ch.CurrentMap?.Index,
                x = ch.CurrentLocation.X,
                y = ch.CurrentLocation.Y,
                instance = ch.CurrentInstance?.Name,
                bindPoint = ch.BindPoint == null ? null : new { index = ch.BindPoint.Index, map = ch.BindPoint.BindRegion?.Map?.Description, region = ch.BindPoint.BindRegion?.Description },
                partner = ch.Partner == null ? null : new { index = ch.Partner.Index, name = ch.Partner.CharacterName },
                spentPoints = ch.SpentPoints,
                hermitPoints = Math.Max(0, ch.Level - 39 - ch.SpentPoints),
                hermitStats = ch.HermitStats?.Values.Where(v => v.Value != 0).ToDictionary(v => v.Key.ToString(), v => v.Value) ?? new Dictionary<string, int>(),
                cooldowns = new
                {
                    itemRevive = Until(p?.ItemReviveTime ?? ch.ItemReviveTime),
                    reincarnationPill = Until(ch.ReincarnationPillTime),
                    marriageTeleport = Until(ch.MarriageTeleportTime),
                    groupRecall = Until(ch.GroupRecallTime),
                },
                skills = ch.Magics.Where(m => m?.Info != null).OrderBy(m => m.Info.Name)
                    .Select(m => new { index = m.Info.Index, name = m.Info.Name, magic = m.Info.Magic.ToString(), school = m.Info.School.ToString(), level = m.Level, experience = m.Experience }).ToList(),
                maxSkillLevel = Globals.MagicMaxLevel,
                buffs = Buffs(ch).Where(b => !b.Hidden).Select(b => new
                {
                    index = b.Index,
                    type = b.Type.ToString(),
                    remaining = b.RemainingTime == TimeSpan.MaxValue ? (double?)null : b.RemainingTime.TotalSeconds,
                    account = b.Account != null,
                    paused = b.Pause,
                    removable = PlayerOpsEndpoints.CanRemoveBuff(b.Type),
                    stats = b.Stats?.Values.Where(kv => kv.Value != 0).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value) ?? new Dictionary<string, int>(),
                }).ToList(),
                online = p != null,
                accountOnline = AccountOnline(ch),
            };
        }

        /// <summary>The character's buffs: the live ones when it is in the game, otherwise the saved ones (its own and its account's).</summary>
        private static IEnumerable<BuffInfo> Buffs(CharacterInfo ch) =>
            ch.Player != null ? ch.Player.Buffs : ch.Buffs.Concat(ch.Account?.Buffs ?? Enumerable.Empty<BuffInfo>());

        // P5-18: add a buff to a character in or out of the game (out: saved, it starts when the character logs in).
        private static IResult AddBuff(int index, PlayerOpsEndpoints.BuffRequest body, HttpContext context)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            if (body == null || !Enum.TryParse(body.Type, true, out BuffType type) || !Enum.IsDefined(type)) return GameThread.Invalid("Unknown buff type.");
            if (!PlayerOpsEndpoints.AddableBuffs.Contains(type)) return GameThread.Invalid("That buff type is managed by the game (rates, GM, items, fame, guild, castle or map); it cannot be added here.");
            if (body.Minutes <= 0 || body.Minutes > PlayerOpsEndpoints.MaxBuffMinutes) return GameThread.Invalid($"Minutes must be above 0 and at most {PlayerOpsEndpoints.MaxBuffMinutes}.");
            var stats = new Stats();
            foreach (var kv in body.Stats ?? new Dictionary<string, int>())
            {
                if (!Enum.TryParse(kv.Key, true, out Stat stat) || !Enum.IsDefined(stat)) return GameThread.Invalid($"Unknown stat '{kv.Key}'.");
                if (stat == Stat.PKPoint) return GameThread.Invalid("Set PK points with the PK action.");
                stats[stat] = kv.Value;
            }
            TimeSpan time = TimeSpan.FromMinutes(body.Minutes);
            if (ch.Player != null) ch.Player.BuffAdd(type, time, stats, true, false, TimeSpan.Zero);
            else
            {
                foreach (BuffInfo old in ch.Buffs.Where(b => b.Type == type).ToList()) old.Delete();
                BuffInfo info = SEnvir.BuffInfoList.CreateNewObject();
                info.Type = type;
                info.Visible = true;
                info.RemainingTime = time;
                info.TickFrequency = TimeSpan.Zero;
                info.Stats = stats;
                info.Character = ch;
            }
            SEnvir.Log($"[Web Admin] Buff {type} ({body.Minutes} min{(stats.Values.Count > 0 ? ", " + string.Join(", ", stats.Values.Select(v => v.Key + " " + v.Value)) : "")}) on {ch.CharacterName}{(ch.Player == null ? " (offline)" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(Advanced(ch));
        }

        private static IResult RemoveBuff(int index, int buffIndex, HttpContext context)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            BuffInfo info = Buffs(ch).FirstOrDefault(b => b.Index == buffIndex && !b.Hidden);
            if (info == null) return GameThread.NotFound("Buff");
            if (!PlayerOpsEndpoints.CanRemoveBuff(info.Type)) return GameThread.Invalid("That buff type is managed by the game (rates, PK, fame, guild, castle or map); it cannot be removed here.");
            if (ch.Player == null && info.Account != null && ch.Account?.Connection?.Player != null)
                return GameThread.Error(StatusCodes.Status409Conflict, "account_online", "That buff belongs to the account, which is in the game with another character: remove it there.");
            BuffType type = info.Type;
            if (ch.Player != null) ch.Player.BuffRemove(info);
            else info.Delete();
            SEnvir.Log($"[Web Admin] Removed buff {type} from {ch.CharacterName}{(ch.Player == null ? " (offline)" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(Advanced(ch));
        }

        private static IResult Edit(int index, AdvancedRequest body, HttpContext context)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            if (body == null) return GameThread.Invalid("No request body.");
            if (body.Rebirth is < 0 or > MaxRebirth) return GameThread.Invalid($"Rebirth must be 0–{MaxRebirth}.");
            if (body.Fame < 0) return GameThread.Invalid("Fame cannot be negative.");
            if (body.CraftingLevel is < 0 or > MaxCraftingLevel) return GameThread.Invalid($"Crafting level must be 0–{MaxCraftingLevel}.");
            if (body.CraftingExperience < 0) return GameThread.Invalid("Crafting experience cannot be negative.");
            if (body.Hp < 0 || body.Mp < 0) return GameThread.Invalid("HP and MP cannot be negative.");
            // The client keeps rebirth, fame and crafting from login (stats and windows): change them with nobody logged in.
            if (AccountOnline(ch)) return KickFirst();

            var changes = new List<string>();
            if (body.Rebirth is int rb && rb != ch.Rebirth) { changes.Add($"rebirth {ch.Rebirth}->{rb}"); ch.Rebirth = rb; }
            if (body.Fame is int fame && fame != ch.Fame) { changes.Add($"fame {ch.Fame}->{fame}"); ch.Fame = fame; }
            if (body.CraftingLevel is int cl && cl != ch.CraftingLevel) { changes.Add($"crafting level {ch.CraftingLevel}->{cl}"); ch.CraftingLevel = cl; }
            if (body.CraftingExperience is long ce && ce != ch.CraftingExperience) { changes.Add($"crafting exp {ch.CraftingExperience}->{ce}"); ch.CraftingExperience = ce; }
            // HP/MP are capped by the stats at login, so a big number means "full".
            if (body.Hp is int hp && hp != ch.CurrentHP) { changes.Add($"HP {ch.CurrentHP}->{hp}"); ch.CurrentHP = hp; }
            if (body.Mp is int mp && mp != ch.CurrentMP) { changes.Add($"MP {ch.CurrentMP}->{mp}"); ch.CurrentMP = mp; }
            if (changes.Count == 0) return GameThread.Invalid("Nothing to change.");
            SEnvir.Log($"[Web Admin] Character {ch.CharacterName}: {string.Join(", ", changes)}; by {GameThread.Who(context)}");
            return Results.Ok(Advanced(ch));
        }

        private static IResult Move(int index, MoveRequest body, HttpContext context)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            if (body == null) return GameThread.Invalid("No request body.");
            if (ch.Deleted) return GameThread.Error(StatusCodes.Status409Conflict, "deleted", "Restore the character first.");
            // Online: the game's teleport (the client is moved at once).
            if (ch.Player != null)
                return PlayerEndpoints.Teleport(index, new PlayerEndpoints.TeleportRequest(body.Map, body.X, body.Y, body.Town), context);

            MapInfo info;
            Point location;
            if (body.Town)
            {
                SafeZoneInfo bind = ch.BindPoint;
                if (bind?.BindRegion?.Map == null || !SEnvir.EnsureSafeZoneBindPoints(bind))
                    return GameThread.Error(StatusCodes.Status409Conflict, "no_town", "The character has no usable bind point; choose one first.");
                info = bind.BindRegion.Map;
                location = bind.ValidBindPoints[SEnvir.Random.Next(bind.ValidBindPoints.Count)];
            }
            else
            {
                info = PlayerEndpoints.FindMap(body.Map);
                if (info == null) return GameThread.NotFound("Map");
                Map map = SEnvir.GetMap(info);
                if (map == null) return GameThread.Error(StatusCodes.Status409Conflict, "map_unavailable", "The map could not be loaded (instance-only maps cannot be targeted).");
                if (body.X is int x && body.Y is int y)
                {
                    if (x < 0 || y < 0 || x >= map.Width || y >= map.Height)
                        return GameThread.Invalid($"Coordinates must be inside 0–{map.Width - 1}, 0–{map.Height - 1}.");
                    if (!map.IsWalkable(x, y)) return GameThread.Error(StatusCodes.Status409Conflict, "blocked", "That cell is a wall or outside the walkable area.");
                    location = new Point(x, y);
                }
                else location = map.GetRandomLocation();
            }

            // The game would refuse to spawn it there at login: say so now instead.
            if (CannotEnter(ch, info) is string why) return CannotEnterError(why);
            string from = $"{ch.CurrentMap?.Description} {ch.CurrentLocation.X},{ch.CurrentLocation.Y}";
            ch.CurrentInstance = null;
            ch.CurrentMap = info;
            ch.CurrentLocation = location;
            SEnvir.Log($"[Web Admin] Move (offline) {ch.CharacterName}: {from} -> {info.Description} {location.X},{location.Y}; by {GameThread.Who(context)}");
            return Results.Ok(Advanced(ch));
        }

        private static IResult Bind(int index, BindRequest body, HttpContext context)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            SafeZoneInfo zone = SEnvir.SafeZoneInfoList.Binding.FirstOrDefault(s => s.Index == body?.SafeZone);
            if (zone?.BindRegion?.Map == null) return GameThread.NotFound("Safe zone");
            if (CannotEnter(ch, zone.BindRegion.Map) is string why) return CannotEnterError(why);
            string before = ch.BindPoint?.BindRegion?.Map?.Description;
            ch.BindPoint = zone; // the game reads it when the player dies or goes to town; nothing to tell the client
            SEnvir.Log($"[Web Admin] Bind point {ch.CharacterName}: {before} -> {zone.BindRegion.Map.Description}; by {GameThread.Who(context)}");
            return Results.Ok(Advanced(ch));
        }

        private static IResult Divorce(int index, HttpContext context)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            CharacterInfo partner = ch.Partner;
            if (partner == null) return GameThread.Error(StatusCodes.Status409Conflict, "not_married", "The character is not married.");

            // Either side online: the game's own divorce (messages, ring, milestone; the offline side's ring is cleared too).
            if (ch.Player != null) ch.Player.MarriageLeave();
            else if (partner.Player != null) partner.Player.MarriageLeave();
            else
            {
                foreach (CharacterInfo side in new[] { ch, partner })
                    foreach (UserItem item in side.Items)
                        if (item.Slot == Globals.EquipmentOffSet + (int)EquipmentSlot.RingL) item.Flags &= ~UserItemFlags.Marriage;
            }
            if (ch.Partner != null) ch.Partner = null;
            if (partner.Partner == ch) partner.Partner = null;
            SEnvir.Log($"[Web Admin] Divorce: {ch.CharacterName} and {partner.CharacterName}; by {GameThread.Who(context)}");
            return Results.Ok(Advanced(ch));
        }

        private static IResult ResetPoints(int index, HttpContext context)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            int spent = ch.SpentPoints;
            ch.SpentPoints = 0;
            ch.HermitStats.Clear();
            ch.Player?.RefreshStats(); // sends the stats and the free points to the client
            SEnvir.Log($"[Web Admin] Hermit points reset: {ch.CharacterName} ({spent} spent){(ch.Player != null ? " (online)" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(Advanced(ch));
        }

        private static IResult ClearCooldowns(int index, HttpContext context)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            DateTime now = SEnvir.Now;
            ch.ItemReviveTime = now;
            if (ch.Player != null) ch.Player.ItemReviveTime = now; // the player object keeps its own copy and saves it on logout
            ch.ReincarnationPillTime = now;
            ch.MarriageTeleportTime = now;
            ch.GroupRecallTime = now;
            SEnvir.Log($"[Web Admin] Cooldowns cleared: {ch.CharacterName}; by {GameThread.Who(context)}");
            return Results.Ok(Advanced(ch));
        }

        private static IResult SetSkill(int index, SkillRequest body, HttpContext context)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            if (body == null || body.Level < 0 || body.Level > Globals.MagicMaxLevel) return GameThread.Invalid($"Level must be 0–{Globals.MagicMaxLevel}.");
            if (ch.Deleted) return GameThread.Error(StatusCodes.Status409Conflict, "deleted", "Restore the character first.");
            if (ch.Player != null)
            {
                IResult r = PlayerEndpoints.Skill(index, new PlayerEndpoints.SkillRequest(body.Magic, body.Level), context);
                return r is IStatusCodeHttpResult s && s.StatusCode == StatusCodes.Status200OK ? Results.Ok(Advanced(ch)) : r;
            }

            MagicInfo info = PlayerEndpoints.FindMagic(body.Magic);
            if (info == null) return GameThread.NotFound("Magic");
            if (info.RequiredClass != RequiredClass.None && ((int)info.RequiredClass & (1 << (int)ch.Class)) == 0)
                return GameThread.Error(StatusCodes.Status409Conflict, "wrong_class", $"{info.Name} is a {info.RequiredClass} skill; the character is a {ch.Class}.");
            UserMagic magic = ch.Magics.FirstOrDefault(m => m.Info == info);
            bool added = magic == null;
            if (added)
            {
                magic = SEnvir.UserMagicList.CreateNewObject();
                magic.Character = ch;
                magic.Info = info;
            }
            magic.Level = body.Level;
            magic.Experience = 0;
            magic.ItemRequired = false;
            SEnvir.Log($"[Web Admin] Skill (offline): {ch.CharacterName} {info.Name} level {body.Level}{(added ? " (new)" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(Advanced(ch));
        }

        private static IResult RemoveSkill(int index, int magicIndex, HttpContext context)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            UserMagic magic = ch.Magics.FirstOrDefault(m => m.Info?.Index == magicIndex);
            if (magic == null) return GameThread.NotFound("Skill");
            // The game never takes a skill away from a playing client (no packet for it): only with the account offline.
            if (AccountOnline(ch)) return KickFirst();
            string name = magic.Info.Name;
            magic.Delete();
            SEnvir.Log($"[Web Admin] Skill removed: {ch.CharacterName} {name}; by {GameThread.Who(context)}");
            return Results.Ok(Advanced(ch));
        }
    }
}
