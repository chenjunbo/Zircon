using System;
using System.Linq;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;
using G = Library.Network.GeneralPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// Character management (replaces CharacterView): search, details with equipment / inventory /
    /// account storage / skills, set level, delete (soft) and restore.
    /// </summary>
    public static class CharacterEndpoints
    {
        public record LevelRequest(int Level);

        public static void Map(IEndpointRouteBuilder app)
        {
            var chars = app.MapGroup("/api/characters").RequireAuthorization();
            chars.MapGet("", (string q, string filter, int? page, int? pageSize) => GameThread.Run(() => List(q, filter, page, pageSize)));
            chars.MapGet("/{index:int}", (int index) => GameThread.Run(() => Details(index)));
            chars.MapPost("/{index:int}/level", (int index, LevelRequest body, HttpContext context) => GameThread.Run(() => SetLevel(index, body, context)));
            chars.MapPost("/{index:int}/delete", (int index, HttpContext context) => GameThread.Run(() => Delete(index, context)));
            chars.MapPost("/{index:int}/restore", (int index, HttpContext context) => GameThread.Run(() => Restore(index, context)));
            chars.MapPost("/{index:int}/kick", (int index, HttpContext context) => GameThread.Run(() => Kick(index, context)));
            // The account's currencies (shared by its characters), online or offline.
            chars.MapPost("/{index:int}/currency", (int index, CurrencyOps.CurrencyRequest body, HttpContext context) => GameThread.Run(() =>
                Find(index) is CharacterInfo c ? CurrencyOps.Change(c.Account, body, $"{c.CharacterName} ({c.Account?.EMailAddress})", context) : GameThread.NotFound("Character")));
        }

        /// <summary>Highest level the experience table defines.</summary>
        public static int MaxLevel => Math.Max(1, Globals.ExperienceList.Count);

        private static CharacterInfo Find(int index) =>
            SEnvir.CharacterInfoList?.Binding.FirstOrDefault(c => c.Index == index);

        private static DateTime? When(DateTime value) =>
            value == DateTime.MinValue ? null : DateTime.SpecifyKind(value, DateTimeKind.Utc);

        private static object Summary(CharacterInfo c) => new
        {
            index = c.Index,
            name = c.CharacterName,
            account = c.Account?.EMailAddress,
            accountIndex = c.Account?.Index,
            @class = c.Class.ToString(),
            gender = c.Gender.ToString(),
            level = c.Level,
            deleted = c.Deleted,
            online = c.Player != null,
            map = c.CurrentMap?.Description,
            lastLogin = When(c.LastLogin),
        };

        private static object Item(UserItem i, string slot) => new
        {
            index = i.Index,
            slot,
            name = i.Info?.ItemName ?? "?",
            type = i.Info?.ItemType.ToString(),
            rarity = i.Info?.Rarity.ToString(),
            count = i.Count,
            level = i.Level,
            durability = i.Info == null || i.MaxDurability <= 0 ? null : $"{i.CurrentDurability / 1000}/{i.MaxDurability / 1000}",
            addedStats = i.AddedStats?.Count ?? 0,
            bound = (i.Flags & UserItemFlags.Bound) == UserItemFlags.Bound,
        };

        private static IResult List(string q, string filter, int? page, int? pageSize)
        {
            int size = Math.Clamp(pageSize ?? 50, 1, 200);
            int pageNo = Math.Max(page ?? 1, 1);
            string term = q?.Trim();

            var query = SEnvir.CharacterInfoList.Binding.AsEnumerable();
            if (!string.IsNullOrEmpty(term))
                query = query.Where(c =>
                    (c.CharacterName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (c.Account?.EMailAddress?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));

            query = filter switch
            {
                "online" => query.Where(c => c.Player != null),
                "deleted" => query.Where(c => c.Deleted),
                "active" => query.Where(c => !c.Deleted),
                _ => query,
            };

            var matched = query.OrderByDescending(c => c.Level).ThenBy(c => c.CharacterName).ToList();
            var items = matched.Skip((pageNo - 1) * size).Take(size).Select(Summary).ToList();
            return Results.Ok(new { total = matched.Count, page = pageNo, pageSize = size, maxLevel = MaxLevel, items });
        }

        private static IResult Details(int index)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");

            var own = c.Items.Where(i => i != null).ToList();
            var equipment = own.Where(i => i.Slot >= Globals.EquipmentOffSet)
                .OrderBy(i => i.Slot)
                .Select(i => Item(i, Enum.IsDefined(typeof(EquipmentSlot), i.Slot - Globals.EquipmentOffSet) ? ((EquipmentSlot)(i.Slot - Globals.EquipmentOffSet)).ToString() : (i.Slot - Globals.EquipmentOffSet).ToString()))
                .ToList();
            var inventory = own.Where(i => i.Slot >= 0 && i.Slot < Globals.EquipmentOffSet)
                .OrderBy(i => i.Slot).Select(i => Item(i, (i.Slot + 1).ToString())).ToList();
            var storage = (c.Account?.Items.Where(i => i != null && i.Slot < Globals.PartsStorageOffset) ?? Enumerable.Empty<UserItem>())
                .OrderBy(i => i.Slot).Select(i => Item(i, (i.Slot + 1).ToString())).ToList();

            return Results.Ok(new
            {
                character = Summary(c),
                maxLevel = MaxLevel,
                experience = c.Experience,
                location = c.CurrentMap == null ? null : $"{c.CurrentLocation.X}, {c.CurrentLocation.Y}",
                created = When(c.CreationDate),
                creationIP = c.CreationIP,
                caption = c.Caption,
                hairType = c.HairType,
                hairColour = $"#{c.HairColour.R:X2}{c.HairColour.G:X2}{c.HairColour.B:X2}",
                rebirth = c.Rebirth,
                fame = c.Fame,
                hp = c.CurrentHP,
                mp = c.CurrentMP,
                partner = c.Partner?.CharacterName,
                guild = c.Account?.GuildMember?.Guild?.GuildName,
                wallet = CurrencyOps.Wallet(c.Account),
                equipment,
                inventory,
                storage,
                magics = c.Magics.Where(m => m?.Info != null).OrderBy(m => m.Info.Name)
                    .Select(m => new { name = m.Info.Name, magic = m.Info.Magic.ToString(), level = m.Level }).ToList(),
            });
        }

        private static IResult SetLevel(int index, LevelRequest body, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            if (body == null || body.Level < 1 || body.Level > MaxLevel)
                return GameThread.Invalid($"Level must be 1–{MaxLevel}.");
            if (c.Deleted)
                return GameThread.Error(StatusCodes.Status409Conflict, "deleted", "Restore the character first.");

            int old = c.Level;
            // At character select the client lists the level too: change it in the game or with the account offline.
            if (c.Player == null && c.Account?.Connection != null)
                return GameThread.Error(StatusCodes.Status409Conflict, "online", "The account is logged in; kick it first.");
            if (c.Player != null)
            {
                // Same path as the @level GM command: recalculates stats and tells the client.
                c.Player.Level = body.Level;
                c.Player.Experience = 0;
                c.Player.LevelUp();
            }
            else
            {
                c.Level = body.Level;
                c.Experience = 0;
            }

            SEnvir.Log($"[Web Admin] Level: {c.CharacterName} {old} -> {c.Level}{(c.Player != null ? " (online)" : "")}; by {GameThread.Who(context)}");
            return Results.Ok(Summary(c));
        }

        private static IResult Delete(int index, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            if (c.Deleted) return GameThread.Error(StatusCodes.Status409Conflict, "already_deleted", "The character is already deleted.");
            // At character select the client lists the account's characters too.
            if (c.Player != null || c.Account?.Connection != null) return GameThread.Error(StatusCodes.Status409Conflict, "online", "The account is logged in; kick it first.");

            c.Deleted = true; // soft delete, as the game does; restore brings it back
            SEnvir.Log($"[Web Admin] Delete character: {c.CharacterName} ({c.Account?.EMailAddress}); by {GameThread.Who(context)}");
            return Results.Ok(Summary(c));
        }

        private static IResult Restore(int index, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            if (!c.Deleted) return GameThread.Error(StatusCodes.Status409Conflict, "not_deleted", "The character is not deleted.");
            if (c.Account?.Connection != null) return GameThread.Error(StatusCodes.Status409Conflict, "online", "The account is logged in; kick it first.");

            // Same limits as creating a character: per-account maximum, and a name no other live character uses.
            int live = c.Account?.Characters.Count(x => !x.Deleted) ?? 0;
            if (live >= Globals.MaxCharacterCount)
                return GameThread.Error(StatusCodes.Status409Conflict, "max_characters", $"The account already has {Globals.MaxCharacterCount} characters.");
            if (SEnvir.CharacterInfoList.Binding.Any(x => x != c && !x.Deleted && string.Equals(x.CharacterName, c.CharacterName, StringComparison.OrdinalIgnoreCase)))
                return GameThread.Error(StatusCodes.Status409Conflict, "name_taken", "Another character now uses this name.");

            c.Deleted = false;
            SEnvir.Log($"[Web Admin] Restore character: {c.CharacterName} ({c.Account?.EMailAddress}); by {GameThread.Who(context)}");
            return Results.Ok(Summary(c));
        }

        private static IResult Kick(int index, HttpContext context)
        {
            CharacterInfo c = Find(index);
            if (c == null) return GameThread.NotFound("Character");
            if (c.Player?.Connection == null) return GameThread.Error(StatusCodes.Status409Conflict, "not_online", "The character is not online.");

            c.Player.Connection.SendDisconnect(new G.Disconnect { Reason = DisconnectReason.Kicked });
            SEnvir.Log($"[Web Admin] Kick: {c.CharacterName}; by {GameThread.Who(context)}");
            return Results.NoContent();
        }
    }
}
