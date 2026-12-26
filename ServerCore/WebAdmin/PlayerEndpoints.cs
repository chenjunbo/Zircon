using System;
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
using S = Library.Network.ServerPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// Online players: list, teleport, give items, private message, server announcement, plus map and item
    /// lookups for the forms. Kick and level live on /api/characters, bans on /api/accounts.
    /// Uses the same game calls as the GM commands (@move, @make), so the client is told the usual way.
    /// </summary>
    public static class PlayerEndpoints
    {
        public const int MaxMessageLength = 200;
        public const int MaxGiveCount = 100_000;

        /// <param name="Map">File name, description, or "#index".</param>
        public record TeleportRequest(string Map, int? X, int? Y, bool Town = false);
        public record GiveRequest(string Item, long Count = 1, bool MarkGm = true);
        public record MessageRequest(string Text);
        /// <param name="Magic">Skill name or index.</param><param name="Level">0 to Globals.MagicMaxLevel.</param>
        public record SkillRequest(string Magic, int Level);
        /// <param name="Monster">Monster name or index.</param><param name="Count">1–100.</param><param name="Range">Cells around the player, 0–10.</param>
        public record SpawnRequest(string Monster, int Count = 1, int Range = 3);
        /// <param name="Map">Map index: clear that map (every loaded copy). <param name="Monster">Monster name or index: clear that kind everywhere.</param></param>
        public record ClearMonstersRequest(int? Map, string Monster);
        public const int MaxSpawnCount = 100;

        public static void Map(IEndpointRouteBuilder app)
        {
            var players = app.MapGroup("/api/players").RequireAuthorization();
            players.MapGet("", () => GameThread.Run(List));
            players.MapPost("/{index:int}/teleport", (int index, TeleportRequest body, HttpContext context) => GameThread.Run(() => Teleport(index, body, context)));
            players.MapPost("/{index:int}/give", (int index, GiveRequest body, HttpContext context) => GameThread.Run(() => Give(index, body, context)));
            players.MapPost("/{index:int}/message", (int index, MessageRequest body, HttpContext context) => GameThread.Run(() => Message(index, body, context)));
            // The fork's web admin actions (GameDataEndpoints): grant a skill, spawn near a player, clear monsters.
            players.MapPost("/{index:int}/skill", (int index, SkillRequest body, HttpContext context) => GameThread.Run(() => Skill(index, body, context)));
            players.MapPost("/{index:int}/spawn", (int index, SpawnRequest body, HttpContext context) => GameThread.Run(() => Spawn(index, body, context)));
            app.MapPost("/api/world/clear-monsters", (ClearMonstersRequest body, HttpContext context) => GameThread.Run(() => ClearMonsters(body, context))).RequireAuthorization();
            players.MapPost("/announce", (MessageRequest body, HttpContext context) => GameThread.Run(() => Announce(body, context)));

            var lookup = app.MapGroup("/api/lookup").RequireAuthorization();
            lookup.MapGet("/maps", (string q) => GameThread.Run(() => LookupMaps(q)));
            lookup.MapGet("/items", (string q, string type, bool? autopot) => GameThread.Run(() => LookupItems(q, type, autopot == true)));
            lookup.MapGet("/monsters", (string q) => GameThread.Run(() => LookupMonsters(q)));
            lookup.MapGet("/magics", (string q) => GameThread.Run(() => LookupMagics(q)));
        }

        private static PlayerObject Find(int characterIndex) =>
            SEnvir.Players.FirstOrDefault(p => p.Character.Index == characterIndex);

        private static IResult NotOnline() =>
            GameThread.Error(StatusCodes.Status404NotFound, "not_online", "No online player has this character.");

        private static object Row(PlayerObject p) => new
        {
            index = p.Character.Index,
            accountIndex = p.Character.Account.Index,
            name = p.Name,
            account = p.Character.Account.EMailAddress,
            @class = p.Class.ToString(),
            level = p.Level,
            map = p.CurrentMap?.Info.Description,
            mapIndex = p.CurrentMap?.Info.Index,
            mapFile = p.CurrentMap?.Info.FileName,
            x = p.CurrentLocation.X,
            y = p.CurrentLocation.Y,
            ip = p.Connection?.IPAddress,
            dead = p.Dead,
            gameMaster = p.GameMaster,
            observers = p.Connection?.Observers.Count ?? 0,
            since = p.Connection == null ? (DateTime?)null : DateTime.UtcNow - p.Connection.Duration,
        };

        private static IResult List()
        {
            var rows = SEnvir.Players.OrderBy(p => p.Name).Select(Row).ToList();
            var stages = SEnvir.Connections.GroupBy(c => c.Stage.ToString()).ToDictionary(g => g.Key, g => g.Count());
            return Results.Ok(new { count = rows.Count, connections = SEnvir.Connections.Count, stages, items = rows });
        }

        internal static IResult Teleport(int index, TeleportRequest body, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return NotOnline();
            if (body == null) return GameThread.Invalid("Body required.");

            // A dead character sent to town is revived there, as the in-game "revive in town" does.
            if (body.Town && player.Dead)
            {
                player.TownRevive();
                if (player.Dead) return GameThread.Error(StatusCodes.Status409Conflict, "no_town", "The character could not be revived in town.");
                SEnvir.Log($"[Web Admin] Town revive: {player.Name}; by {GameThread.Who(context)}");
                return Results.Ok(Row(player));
            }

            Map map;
            Point location;
            if (body.Town)
            {
                SafeZoneInfo bind = player.Character.BindPoint;
                map = bind?.BindRegion?.Map == null ? null : SEnvir.GetMap(bind.BindRegion.Map);
                if (map == null || bind.ValidBindPoints.Count == 0)
                    return GameThread.Error(StatusCodes.Status409Conflict, "no_town", "The character has no usable bind point.");
                location = bind.ValidBindPoints[SEnvir.Random.Next(bind.ValidBindPoints.Count)];
            }
            else
            {
                MapInfo info = FindMap(body.Map);
                if (info == null) return GameThread.NotFound("Map");
                map = SEnvir.GetMap(info);
                if (map == null) return GameThread.Error(StatusCodes.Status409Conflict, "map_unavailable", "The map could not be loaded (instance-only maps cannot be targeted).");

                if (body.X is int x && body.Y is int y)
                {
                    if (x < 0 || y < 0 || x >= map.Width || y >= map.Height)
                        return GameThread.Invalid($"Coordinates must be inside 0–{map.Width - 1}, 0–{map.Height - 1}.");
                    if (!map.IsWalkable(x, y))
                        return GameThread.Error(StatusCodes.Status409Conflict, "blocked", "That cell is a wall or outside the walkable area.");
                    location = new Point(x, y);
                }
                else
                    location = map.GetRandomLocation();
            }

            if (player.Dead)
                return GameThread.Error(StatusCodes.Status409Conflict, "dead", "The character is dead; send it to town to revive it first.");
            if (!player.Teleport(map, location))
                return GameThread.Error(StatusCodes.Status409Conflict, "teleport_failed", "The game refused the teleport (cell occupied or not allowed).");

            SEnvir.Log($"[Web Admin] Teleport: {player.Name} -> {map.Info.FileName} {player.CurrentLocation.X},{player.CurrentLocation.Y}{(body.Town ? " (town)" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(Row(player));
        }

        internal static MapInfo FindMap(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            key = key.Trim();
            var list = SEnvir.MapInfoList.Binding;
            // File names are often numbers ("0" is Bichon), so match the file name before treating it as an index.
            return list.FirstOrDefault(m => string.Equals(m.FileName, key, StringComparison.OrdinalIgnoreCase))
                ?? list.FirstOrDefault(m => string.Equals(m.Description, key, StringComparison.OrdinalIgnoreCase))
                ?? (key.StartsWith('#') && int.TryParse(key[1..], out int idx) ? list.FirstOrDefault(m => m.Index == idx) : null);
        }

        private static IResult Give(int index, GiveRequest body, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return NotOnline();
            if (body == null || body.Count < 1 || body.Count > MaxGiveCount)
                return GameThread.Invalid($"Count must be 1–{MaxGiveCount}.");

            ItemInfo item = int.TryParse(body.Item, out int itemIndex)
                ? SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.Index == itemIndex)
                // The full name as listed (with spaces); then the game's @make form (spaces removed).
                : SEnvir.ItemInfoList.Binding.FirstOrDefault(i => string.Equals(i.ItemName?.Trim(), body.Item?.Trim(), StringComparison.OrdinalIgnoreCase))
                  ?? SEnvir.GetItemInfo(body.Item?.Trim().Replace(" ", ""));
            if (item == null) return GameThread.NotFound("Item");

            // Same as @make: currency items add to the wallet, everything else goes into the bag in stacks.
            if (SEnvir.IsCurrencyItem(item))
            {
                // Wallets are made at login; a currency loaded after that has none until the player logs in again.
                CurrencyInfo cinfo = SEnvir.CurrencyInfoList.Binding.FirstOrDefault(x => x.DropItem == item);
                if (cinfo != null && !player.Character.Account.Currencies.Any(x => x.Info == cinfo))
                    return GameThread.Error(StatusCodes.Status409Conflict, "no_currency", "This account has no wallet for that currency.");
                UserCurrency currency = player.GetCurrency(item);
                long before = currency.Amount;
                currency.Amount = currency.Amount > long.MaxValue - body.Count ? long.MaxValue : currency.Amount + body.Count;
                player.CurrencyChanged(currency);
                SEnvir.Log($"[Web Admin] Give currency: {player.Name} +{currency.Amount - before} {item.ItemName}; by {GameThread.Who(context)}");
                return Results.Ok(new { given = currency.Amount - before, requested = body.Count, currency = true, item = item.ItemName });
            }

            if (!ClientDataVisibility.Knows(player, item)) // decision 12
                return GameThread.Error(StatusCodes.Status409Conflict, "client_lacks_data", "This item was added after the player's game data; they get it once their client has the new data (log in again).");

            long left = body.Count, given = 0;
            int stack = Math.Max(1, item.StackSize);
            while (left > 0)
            {
                int count = (int)Math.Min(left, stack);
                var flags = body.MarkGm ? UserItemFlags.GameMaster : UserItemFlags.None;
                if (!player.CanGainItems(false, new ItemCheck(item, count, flags, TimeSpan.Zero)))
                    break;

                UserItem userItem = SEnvir.CreateDropItem(item, 0);
                userItem.Count = count;
                userItem.Flags = flags;
                player.GainItem(userItem);

                left -= count;
                given += count;
            }

            if (given == 0)
                return GameThread.Error(StatusCodes.Status409Conflict, "bag_full", "The bag has no room for this item.");

            SEnvir.Log($"[Web Admin] Give item: {player.Name} {given}x {item.ItemName}{(given < body.Count ? $" (of {body.Count}, bag full)" : "")}{(body.MarkGm ? " [GM]" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(new { given, requested = body.Count, currency = false, item = item.ItemName });
        }

        private static string CleanText(MessageRequest body)
        {
            string text = body?.Text?.Trim();
            if (string.IsNullOrEmpty(text) || text.Length > MaxMessageLength) return null;
            // Keep it to one line of printable text.
            return new string(text.Where(ch => !char.IsControl(ch)).ToArray());
        }

        private static IResult Message(int index, MessageRequest body, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return NotOnline();
            string text = CleanText(body);
            if (text == null) return GameThread.Invalid($"Text of 1–{MaxMessageLength} characters is required.");

            player.Connection.ReceiveChat("[GM] " + text, MessageType.GMWhisperIn);
            SEnvir.Log($"[Web Admin] Message to {player.Name}: {text}; by {GameThread.Who(context)}");
            return Results.NoContent();
        }

        private static IResult Announce(MessageRequest body, HttpContext context)
        {
            string text = CleanText(body);
            if (text == null) return GameThread.Invalid($"Text of 1–{MaxMessageLength} characters is required.");

            int sent = 0;
            foreach (SConnection con in SEnvir.Connections)
            {
                if (con.Stage != GameStage.Game && con.Stage != GameStage.Observer) continue;
                con.ReceiveChat(text, MessageType.Announcement);
                sent++;
            }

            SEnvir.Log($"[Web Admin] Announcement to {sent} connections: {text}; by {GameThread.Who(context)}");
            return Results.Ok(new { sent });
        }

        private static IResult LookupMaps(string q)
        {
            string term = q?.Trim() ?? "";
            var maps = SEnvir.MapInfoList.Binding
                .Where(m => term.Length == 0 ||
                            (m.FileName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                            WebNames.Matches("map", m.Description, term))
                .OrderBy(m => m.Description).Take(30)
                .Select(m => new { index = m.Index, fileName = m.FileName, description = m.Description })
                .ToList();
            return Results.Ok(maps);
        }

        internal static MagicInfo FindMagic(string key) => int.TryParse(key, out int index)
            ? SEnvir.MagicInfoList.Binding.FirstOrDefault(m => m.Index == index)
            : SEnvir.MagicInfoList.Binding.FirstOrDefault(m => string.Equals(m.Name?.Trim(), key?.Trim(), StringComparison.OrdinalIgnoreCase));

        internal static MonsterInfo FindMonster(string key) => int.TryParse(key, out int index)
            ? SEnvir.MonsterInfoList.Binding.FirstOrDefault(m => m.Index == index)
            : SEnvir.GetMonsterInfo(key?.Trim());

        /// <summary>Gives the player a skill at a level, or sets the level of one they have (fork: 授予技能).</summary>
        internal static IResult Skill(int index, SkillRequest body, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return NotOnline();
            if (body == null || body.Level < 0 || body.Level > Globals.MagicMaxLevel)
                return GameThread.Invalid($"Level must be 0–{Globals.MagicMaxLevel}.");
            MagicInfo info = FindMagic(body.Magic);
            if (info == null) return GameThread.NotFound("Magic");
            if (info.RequiredClass != RequiredClass.None && ((int)info.RequiredClass & (1 << (int)player.Class)) == 0)
                return GameThread.Error(StatusCodes.Status409Conflict, "wrong_class", $"{info.Name} is a {info.RequiredClass} skill; the player is a {player.Class}.");
            if (!ClientDataVisibility.Knows(player, info)) // decision 12
                return GameThread.Error(StatusCodes.Status409Conflict, "client_lacks_data", "This skill was added after the player's game data; they get it once their client has the new data (log in again).");

            bool added = false;
            // The character's own list: GetMagic only returns skills that can be cast right now.
            UserMagic magic = player.Character.Magics.FirstOrDefault(m => m.Info == info);
            if (magic == null)
            {
                magic = SEnvir.UserMagicList.CreateNewObject();
                magic.Character = player.Character;
                magic.Info = info;
                player.SetupMagic(magic);
                added = true;
            }
            magic.Level = body.Level;
            magic.Experience = 0;
            magic.ItemRequired = false;
            player.Enqueue(new S.NewMagic { Magic = magic.ToClientInfo() });
            player.Enqueue(new S.MagicLeveled { InfoIndex = info.Index, Level = magic.Level, Experience = 0 });
            player.RefreshStats();
            SEnvir.Log($"[Web Admin] Skill: {player.Name} {info.Name} level {body.Level}{(added ? " (new)" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(new { magic = info.Name, level = magic.Level, added });
        }

        /// <summary>Spawns monsters on free cells around the player (fork: 刷怪).</summary>
        private static IResult Spawn(int index, SpawnRequest body, HttpContext context)
        {
            PlayerObject player = Find(index);
            if (player == null) return NotOnline();
            if (body == null || body.Count < 1 || body.Count > MaxSpawnCount) return GameThread.Invalid($"Count must be 1–{MaxSpawnCount}.");
            if (body.Range < 0 || body.Range > 10) return GameThread.Invalid("Range must be 0–10 cells.");
            MonsterInfo info = FindMonster(body.Monster);
            if (info == null) return GameThread.NotFound("Monster");
            if (!ClientDataVisibility.Knows(player, info))
                return GameThread.Error(StatusCodes.Status409Conflict, "client_lacks_data", "This monster was added after the player's game data; they see it once their client has the new data (log in again).");

            Map map = player.CurrentMap;
            int spawned = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MonsterObject monster = MonsterObject.GetMonster(info);
                if (monster == null) break;
                // A free cell within range (the player's own cell when none is found); Spawn finds a nearby free one as well.
                Point at = player.CurrentLocation;
                for (int tries = 0; tries < 20; tries++)
                {
                    Point p = new Point(player.CurrentLocation.X + SEnvir.Random.Next(-body.Range, body.Range + 1), player.CurrentLocation.Y + SEnvir.Random.Next(-body.Range, body.Range + 1));
                    Cell cell = map.GetCell(p);
                    if (cell != null && cell.Movements == null && !cell.IsBlocking(monster, false)) { at = p; break; }
                }
                if (monster.Spawn(map, at)) spawned++;
            }
            if (spawned == 0) return GameThread.Error(StatusCodes.Status409Conflict, "no_room", "There is no free cell to spawn on.");
            SEnvir.Log($"[Web Admin] Spawn: {spawned} x {info.MonsterName} near {player.Name} on {map.Info.FileName}; by {GameThread.Who(context)}");
            return Results.Ok(new { spawned, requested = body.Count, monster = info.MonsterName, map = map.Info.Description });
        }

        /// <summary>Removes monsters from a map or of one kind everywhere (fork: 清空地图怪物 / 清空怪物类型). Pets and guards stay.</summary>
        private static IResult ClearMonsters(ClearMonstersRequest body, HttpContext context)
        {
            if (body == null || (body.Map == null) == string.IsNullOrWhiteSpace(body.Monster))
                return GameThread.Invalid("Give either a map or a monster.");

            MapInfo mapInfo = null; MonsterInfo info = null;
            if (body.Map != null)
            {
                mapInfo = SEnvir.MapInfoList.Binding.FirstOrDefault(m => m.Index == body.Map.Value);
                if (mapInfo == null) return GameThread.NotFound("Map");
            }
            else
            {
                info = FindMonster(body.Monster);
                if (info == null) return GameThread.NotFound("Monster");
            }

            var targets = SEnvir.Objects.OfType<MonsterObject>()
                .Where(m => m.Node != null && m.PetOwner == null && m is not Server.Models.Monsters.Guard
                            && m is not Server.Models.Monsters.CastleObject // gates, flags, castle guards and lords belong to the castle
                            && (mapInfo == null || m.CurrentMap?.Info == mapInfo)
                            && (info == null || m.MonsterInfo == info))
                .ToList();
            foreach (MonsterObject monster in targets)
                monster.Despawn();

            string what = mapInfo != null ? $"map {mapInfo.FileName}" : $"kind {info.MonsterName}";
            SEnvir.Log($"[Web Admin] Clear monsters: {targets.Count} on {what}; by {GameThread.Who(context)}");
            return Results.Ok(new { cleared = targets.Count, map = mapInfo?.Description, monster = info?.MonsterName });
        }

        private static IResult LookupMonsters(string q)
        {
            string term = q?.Trim() ?? "";
            if (term.Length < 1) return Results.Ok(Array.Empty<object>());
            return Results.Ok(SEnvir.MonsterInfoList.Binding
                .Where(m => WebNames.Matches("monster", m.MonsterName, term))
                .OrderBy(m => m.MonsterName.Length).ThenBy(m => m.MonsterName).Take(30)
                .Select(m => new { index = m.Index, name = m.MonsterName, level = m.Level, boss = m.IsBoss }).ToList());
        }

        private static IResult LookupMagics(string q)
        {
            string term = q?.Trim() ?? "";
            if (term.Length < 1) return Results.Ok(Array.Empty<object>());
            return Results.Ok(SEnvir.MagicInfoList.Binding
                .Where(m => WebNames.Matches("magic", m.Name, term))
                .OrderBy(m => m.Name.Length).ThenBy(m => m.Name).Take(30)
                .Select(m => new { index = m.Index, name = m.Name, magic = m.Magic.ToString(), @class = m.RequiredClass.ToString(), school = m.School.ToString() }).ToList());
        }

        private static IResult LookupItems(string q, string type = null, bool autopot = false)
        {
            string term = q?.Trim() ?? "";
            if (term.Length < 1) return Results.Ok(Array.Empty<object>());
            // type: only items of this ItemType (e.g. Consumable for potions).
            ItemType? only = Enum.TryParse(type, out ItemType t) ? t : null;
            var items = SEnvir.ItemInfoList.Binding
                .Where(i => (only == null || i.ItemType == only) && (!autopot || i.CanAutoPot) && WebNames.Matches("item", i.ItemName, term))
                .OrderBy(i => i.ItemName.Length).ThenBy(i => i.ItemName).Take(30)
                .Select(i => new { index = i.Index, name = i.ItemName, type = i.ItemType.ToString(), stack = i.StackSize, currency = SEnvir.IsCurrencyItem(i) })
                .ToList();
            return Results.Ok(items);
        }
    }
}
