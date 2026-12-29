using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Library;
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
    /// Edit one player item (P1-25): count, durability, level, experience, flags, colour, expiry, and its added stats
    /// (UserItemStat: add / change / remove). Runs on the game thread on the live objects.
    /// <para>When the owner is online and the item sits where the client shows it (equipment, bag, storage), the change is sent
    /// to the client with the packets the game itself uses and the character's stats are recalculated. Fields the game has no
    /// packet for (max durability, colour, expiry), and items the online client shows elsewhere (companion, mail), are refused
    /// while the owner is online (409 owner_online): disconnect them first.</para>
    /// </summary>
    public static class ItemEndpoints
    {
        public record StatRequest(string Stat, int? Amount, string Source);

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/items").RequireAuthorization();
            g.MapGet("/{index:int}", (int index) => GameThread.Run(() => Get(index)));
            g.MapPut("/{index:int}", (int index, Dictionary<string, JsonElement> values, HttpContext c) => GameThread.Run(() => Update(index, values, c)));
            g.MapPost("/{index:int}/stats", (int index, StatRequest body, HttpContext c) => GameThread.Run(() => AddStat(index, body, c)));
            g.MapPut("/{index:int}/stats/{stat:int}", (int index, int stat, StatRequest body, HttpContext c) => GameThread.Run(() => ChangeStat(index, stat, body, c)));
            g.MapDelete("/{index:int}/stats/{stat:int}", (int index, int stat, HttpContext c) => GameThread.Run(() => RemoveStat(index, stat, c)));
            g.MapDelete("/{index:int}", (int index, HttpContext c) => GameThread.Run(() => DeleteItem(index, c)));
            g.MapGet("/meta", () => Results.Ok(new
            {
                stats = Enum.GetNames(typeof(Stat)),
                sources = Enum.GetNames(typeof(StatSource)),
                flags = Enum.GetNames(typeof(UserItemFlags)).Where(f => f != nameof(UserItemFlags.None)).ToList(),
            }));
        }

        private static UserItem Find(int index) => SEnvir.UserItemList.Binding.FirstOrDefault(i => i.Index == index);

        /// <summary>Where an online owner's client shows the item, or null when no player online can see it.</summary>
        private sealed record Live(PlayerObject Player, GridType Grid, int Slot);

        /// <summary>
        /// Online owner and grid for the item. <paramref name="blocked"/> is set when an online player owns it but the
        /// client shows it somewhere this editor cannot update (companion, mail).
        /// </summary>
        private static Live Locate(UserItem item, out bool blocked)
        {
            blocked = false;
            if (item.Character?.Player is PlayerObject p)
                return item.Slot >= Globals.EquipmentOffSet ? new Live(p, GridType.Equipment, item.Slot - Globals.EquipmentOffSet) : new Live(p, GridType.Inventory, item.Slot);
            if (item.Account?.Connection?.Player is PlayerObject sp)
                return item.Slot >= Globals.PartsStorageOffset ? new Live(sp, GridType.PartsStorage, item.Slot - Globals.PartsStorageOffset) : new Live(sp, GridType.Storage, item.Slot);
            if (item.Companion?.Account?.Connection?.Player != null || item.Mail?.Account?.Connection?.Player != null) blocked = true;
            // Guild storage is shown to every online member; a set gem counts in its item's stats and tooltip: the web
            // cannot update those clients, so these wait until nobody who sees them is in the game.
            if (item.Guild != null && item.Guild.Members.Any(m => m.Account?.Connection?.Player != null)) blocked = true;
            if (item.Socket?.Item is UserItem parent && (Locate(parent, out bool parentBlocked) != null || parentBlocked)) blocked = true;
            return null;
        }

        /// <summary>The item is on the market, or is a gem set in an item that is.</summary>
        private static bool Listed(UserItem item)
        {
            for (UserItem i = item; i != null; i = i.Socket?.Item)
                if (i.Auction != null) return true;
            return false;
        }

        internal static void DeleteWithGems(UserItem item)
        {
            foreach (UserItem gem in item.Sockets.Select(s => s.Gem).Where(g => g != null).ToList()) gem.Delete();
            item.Delete();
        }

        /// <summary>
        /// P5-6: deletes an item. An online owner's client loses it from the bag, equipment or storage at once (stats and
        /// looks are recalculated); items on the market, in a refine, in mail or a companion of an online player are refused.
        /// </summary>
        private static IResult DeleteItem(int index, HttpContext context)
        {
            UserItem item = Find(index);
            if (item == null) return GameThread.NotFound("Item");
            if (Listed(item)) return GameThread.Error(StatusCodes.Status409Conflict, "on_market", "The item is listed on the market; take the listing down instead.");
            if (item.Refine != null) return GameThread.Error(StatusCodes.Status409Conflict, "in_refine", "The item is being refined.");
            // A gem set in an item has no owner of its own; it goes with (or out of) its item, not alone.
            if (item.Socket != null) return GameThread.Error(StatusCodes.Status409Conflict, "in_socket", "The gem is set in an item; delete that item instead.");
            Live live = Locate(item, out bool blocked);
            if (blocked) return GameThread.Error(StatusCodes.Status409Conflict, "owner_online", "The owner is online and this item is where the web cannot update their client; disconnect them first.");
            if (item.Guild != null && item.Guild.Members.Any(m => m.Account?.Connection?.Player != null))
                return GameThread.Error(StatusCodes.Status409Conflict, "owner_online", "Guild members are online and may have the guild storage open; try when they are offline.");
            string what = $"{item.Info?.ItemName} x{item.Count} ({Owner(item)})";
            if (live != null)
            {
                UserItem[] array = live.Grid switch
                {
                    GridType.Inventory => live.Player.Inventory,
                    GridType.Equipment => live.Player.Equipment,
                    GridType.Storage => live.Player.Storage,
                    GridType.PartsStorage => live.Player.PartsStorage,
                    _ => null,
                };
                if (array == null || live.Slot < 0 || live.Slot >= array.Length || array[live.Slot] != item)
                    return GameThread.Error(StatusCodes.Status409Conflict, "owner_online", "The online player's item is not where expected; disconnect them first.");
                array[live.Slot] = null;
                DeleteWithGems(item);
                live.Player.Enqueue(new S.ItemChanged { Link = new CellLinkInfo { GridType = live.Grid, Slot = live.Slot, Count = 0 }, Success = true });
                live.Player.RefreshStats();
                if (live.Grid == GridType.Equipment) live.Player.SendShapeUpdate();
            }
            else
            {
                MailInfo mail = item.Mail;
                DeleteWithGems(item);
                // A mail whose last attachment went shows as a plain letter.
                if (mail != null && !mail.Items.Any(i => i != null && i != item && !i.IsTemporary)) mail.HasItem = false;
            }
            SEnvir.Log($"[Web Admin] Item deleted: {what}; by {GameThread.Who(context)}");
            return Results.Ok(new { deleted = index, online = live != null });
        }

        private static string Owner(UserItem i) =>
            i.Character != null ? $"character:{i.Character.CharacterName}" :
            i.Account != null ? $"storage:{i.Account.EMailAddress}" :
            i.Companion != null ? $"companion:{i.Companion.Name}" :
            i.Mail != null ? $"mail:{i.Mail.Account?.EMailAddress}" :
            i.Guild != null ? $"guild:{i.Guild.GuildName}" :
            i.Auction != null ? "auction" : i.Refine != null ? "refine" : "none";

        private static object Json(UserItem i)
        {
            Live live = Locate(i, out bool blocked);
            return new
            {
                index = i.Index,
                info = i.Info == null ? null : new { index = i.Info.Index, name = i.Info.ItemName, stackSize = i.Info.StackSize, durability = i.Info.Durability, weapon = i.Info.ItemType == ItemType.Weapon },
                owner = Owner(i),
                slot = i.Slot,
                online = live != null || blocked,
                liveGrid = live?.Grid.ToString(),
                count = i.Count,
                currentDurability = i.CurrentDurability,
                maxDurability = i.MaxDurability,
                level = i.Level,
                experience = i.Experience,
                flags = Enum.GetValues<UserItemFlags>().Where(f => f != UserItemFlags.None && (i.Flags & f) == f).Select(f => f.ToString()).ToList(),
                colour = ColorTranslator.ToHtml(Color.FromArgb(i.Colour.R, i.Colour.G, i.Colour.B)),
                expireTime = i.ExpireTime.ToString("c"),
                stats = i.AddedStats.OrderBy(s => s.Index).Select(s => new { index = s.Index, stat = s.Stat.ToString(), amount = s.Amount, source = s.StatSource.ToString() }).ToList(),
                total = i.Stats.Values.Where(v => v.Value != 0).OrderBy(v => v.Key.ToString()).ToDictionary(v => v.Key.ToString(), v => v.Value),
                sockets = i.Sockets.Count,
            };
        }

        private static IResult Get(int index)
        {
            UserItem item = Find(index);
            return item == null ? GameThread.NotFound("Item") : Results.Ok(Json(item));
        }

        private static IResult OwnerOnline(string what) => GameThread.Error(StatusCodes.Status409Conflict, "owner_online",
            $"{what} cannot be changed while the owner is online (the game has no way to tell the client). Disconnect them first.");

        private static readonly string[] OfflineOnly = { "maxDurability", "colour", "expireTime" };

        private static IResult Update(int index, Dictionary<string, JsonElement> values, HttpContext c)
        {
            UserItem item = Find(index);
            if (item == null) return GameThread.NotFound("Item");
            if (values == null || values.Count == 0) return GameThread.Invalid("Nothing to change.");
            Live live = Locate(item, out bool blocked);
            if (blocked) return OwnerOnline("This item");
            // A listed item is what buyers pay for: it is changed only after the listing is taken down.
            if (Listed(item)) return GameThread.Error(StatusCodes.Status409Conflict, "on_market", "The item is listed on the market; take the listing down first.");
            string offline = values.Keys.FirstOrDefault(k => OfflineOnly.Contains(k) && live != null);
            if (offline != null) return OwnerOnline(offline);

            // Validate everything first, then apply: a bad value changes nothing.
            long count = item.Count; int cur = item.CurrentDurability, max = item.MaxDurability, level = item.Level;
            decimal exp = item.Experience; UserItemFlags flags = item.Flags; Color colour = item.Colour; TimeSpan expire = item.ExpireTime;
            var errors = new Dictionary<string, string>();
            foreach (var (key, v) in values)
            {
                try
                {
                    switch (key)
                    {
                        case "count":
                            count = v.GetInt64();
                            long stack = Math.Max(1, item.Info?.StackSize ?? 1);
                            if (count < 1 || count > stack) errors[key] = $"Count must be 1–{stack}.";
                            break;
                        case "currentDurability": cur = v.GetInt32(); break;
                        case "maxDurability": max = v.GetInt32(); if (max < 0) errors[key] = "Must be 0 or more."; break;
                        case "level": level = v.GetInt32(); if (level < 0) errors[key] = "Must be 0 or more."; break;
                        case "experience": exp = v.GetDecimal(); if (exp < 0) errors[key] = "Must be 0 or more."; break;
                        case "flags":
                            flags = UserItemFlags.None;
                            foreach (var f in v.EnumerateArray())
                                if (Enum.TryParse(f.GetString(), false, out UserItemFlags one) && one != UserItemFlags.None && Enum.IsDefined(one)) flags |= one;
                                else errors[key] = $"Unknown flag {f.GetString()}.";
                            break;
                        case "colour":
                            string html = v.GetString() ?? "";
                            if (!System.Text.RegularExpressions.Regex.IsMatch(html, "^#[0-9a-fA-F]{6}$")) errors[key] = "Use #RRGGBB.";
                            else colour = ColorTranslator.FromHtml(html);
                            break;
                        case "expireTime":
                            if (!TimeSpan.TryParse(v.GetString(), CultureInfo.InvariantCulture, out expire) || expire < TimeSpan.Zero) errors[key] = "Use d.hh:mm:ss (0 or more).";
                            break;
                        default: errors[key] = "Unknown or read-only field."; break;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is FormatException) { errors[key] = "Wrong type."; }
            }
            if (cur < 0 || cur > max) errors["currentDurability"] = $"Must be 0–{max} (the max durability).";
            if (errors.Count > 0) return Results.Json(new { error = "invalid", message = "Some values are not valid.", fields = errors }, statusCode: StatusCodes.Status400BadRequest);

            var changes = new List<string>();
            void Note(string name, object from, object to) { if (!Equals(from, to)) changes.Add($"{name} {from} -> {to}"); }
            Note("Count", item.Count, count); Note("Durability", item.CurrentDurability, cur); Note("MaxDurability", item.MaxDurability, max);
            Note("Level", item.Level, level); Note("Experience", item.Experience, exp); Note("Flags", item.Flags, flags);
            Note("Colour", item.Colour.ToArgb() & 0xFFFFFF, colour.ToArgb() & 0xFFFFFF); Note("Expire", item.ExpireTime, expire);
            bool countChanged = item.Count != count, durChanged = item.CurrentDurability != cur,
                 expChanged = item.Level != level || item.Experience != exp || item.Flags != flags;

            item.Count = count; item.MaxDurability = max; item.CurrentDurability = cur; item.Level = level; item.Experience = exp;
            item.Flags = flags; item.ExpireTime = expire;
            if ((item.Colour.ToArgb() & 0xFFFFFF) != (colour.ToArgb() & 0xFFFFFF)) item.Colour = colour;

            if (live != null)
            {
                var link = new CellLinkInfo { GridType = live.Grid, Slot = live.Slot, Count = item.Count };
                if (countChanged) live.Player.Enqueue(new S.ItemChanged { Link = link, Success = true });
                if (durChanged) live.Player.Enqueue(new S.ItemDurability { GridType = live.Grid, Slot = live.Slot, CurrentDurability = item.CurrentDurability });
                if (expChanged) live.Player.Enqueue(new S.ItemExperience { Target = link, Experience = item.Experience, Level = item.Level, Flags = item.Flags });
                Refresh(live);
            }
            SEnvir.Log($"[Web Admin] Item #{item.Index} {item.Info?.ItemName} ({Owner(item)}): {(changes.Count == 0 ? "no change" : string.Join(", ", changes))}{(live != null ? " (online)" : "")}; by {GameThread.Who(c)}");
            return Results.Ok(Json(item));
        }

        private static void Refresh(Live live)
        {
            if (live.Grid is GridType.Equipment or GridType.Inventory)
            {
                live.Player.RefreshWeight();
                live.Player.RefreshStats();
                if (live.Grid == GridType.Equipment) live.Player.SendShapeUpdate();
            }
        }

        private static IResult StatsChanged(UserItem item, Live live, string what, HttpContext c)
        {
            item.StatsChanged();
            if (live != null)
            {
                live.Player.Enqueue(new S.ItemStatsRefreshed { GridType = live.Grid, Slot = live.Slot, NewStats = new Stats(item.ShownStats, true) });
                Refresh(live);
            }
            SEnvir.Log($"[Web Admin] Item #{item.Index} {item.Info?.ItemName} ({Owner(item)}): {what}{(live != null ? " (online)" : "")}; by {GameThread.Who(c)}");
            return Results.Ok(Json(item));
        }

        private static string ParseStat(StatRequest body, out Stat stat, out StatSource source)
        {
            stat = default; source = StatSource.Added;
            if (body == null || !Enum.TryParse(body.Stat, false, out stat) || !Enum.IsDefined(stat)) return "Unknown stat.";
            if (!string.IsNullOrEmpty(body.Source) && (!Enum.TryParse(body.Source, false, out source) || !Enum.IsDefined(source))) return "Unknown stat source.";
            return null;
        }

        private static IResult OneElement(UserItem item, Stat has, Stat wanted) => GameThread.Error(StatusCodes.Status409Conflict, "weapon_element",
            item.AddedStats.Any(s => s.Stat == has) ? $"A weapon has only one attack element; this one has {has}. Change or remove it before adding {wanted}."
            : $"A weapon has only one attack element; this one's item data gives it {has}.");

        private static IResult AddStat(int index, StatRequest body, HttpContext c)
        {
            UserItem item = Find(index);
            if (item == null) return GameThread.NotFound("Item");
            Live live = Locate(item, out bool blocked);
            if (blocked) return OwnerOnline("This item");
            // A listed item is what buyers pay for: it is changed only after the listing is taken down.
            if (Listed(item)) return GameThread.Error(StatusCodes.Status409Conflict, "on_market", "The item is listed on the market; take the listing down first.");
            string error = ParseStat(body, out Stat stat, out StatSource source);
            if (error != null) return GameThread.Invalid(error);
            if (body.Amount is not int amount || amount == 0) return GameThread.Invalid("Amount must be a non-zero whole number.");

            // Taking off a second element it already has is fine.
            Stat has = amount < 0 && item.AddedStats.Any(s => s.Stat == stat) ? Stat.None : item.OtherWeaponElement(stat);
            if (has != Stat.None) return OneElement(item, has, stat);

            // Same as the game (and @AddStat): adds to an existing stat of the same kind and source, or makes a new one.
            item.AddStat(stat, amount, source);
            if (amount > 0) item.MarkWeaponElement(stat);
            return StatsChanged(item, live, $"stat {stat} {amount:+#;-#} ({source})", c);
        }

        private static IResult ChangeStat(int index, int statIndex, StatRequest body, HttpContext c)
        {
            UserItem item = Find(index);
            if (item == null) return GameThread.NotFound("Item");
            UserItemStat s = item.AddedStats.FirstOrDefault(x => x.Index == statIndex);
            if (s == null) return GameThread.NotFound("Stat");
            Live live = Locate(item, out bool blocked);
            if (blocked) return OwnerOnline("This item");
            // A listed item is what buyers pay for: it is changed only after the listing is taken down.
            if (Listed(item)) return GameThread.Error(StatusCodes.Status409Conflict, "on_market", "The item is listed on the market; take the listing down first.");
            string error = ParseStat(new StatRequest(body?.Stat ?? s.Stat.ToString(), body?.Amount, body?.Source ?? s.StatSource.ToString()), out Stat stat, out StatSource source);
            if (error != null) return GameThread.Invalid(error);
            Stat has = stat == s.Stat ? Stat.None : item.OtherWeaponElement(stat, s); // a weapon that has two already can still be corrected
            if (has != Stat.None) return OneElement(item, has, stat);
            int amount = body?.Amount ?? s.Amount;
            string what = $"stat {s.Stat} {s.Amount} ({s.StatSource}) -> {stat} {amount} ({source})";
            bool newKind = s.Stat != stat;
            s.Stat = stat; s.Amount = amount; s.StatSource = source;
            if (newKind) item.MarkWeaponElement(stat);
            return StatsChanged(item, live, what, c);
        }

        private static IResult RemoveStat(int index, int statIndex, HttpContext c)
        {
            UserItem item = Find(index);
            if (item == null) return GameThread.NotFound("Item");
            UserItemStat s = item.AddedStats.FirstOrDefault(x => x.Index == statIndex);
            if (s == null) return GameThread.NotFound("Stat");
            Live live = Locate(item, out bool blocked);
            if (blocked) return OwnerOnline("This item");
            // A listed item is what buyers pay for: it is changed only after the listing is taken down.
            if (Listed(item)) return GameThread.Error(StatusCodes.Status409Conflict, "on_market", "The item is listed on the market; take the listing down first.");
            string what = $"removed stat {s.Stat} {s.Amount} ({s.StatSource})";
            s.Delete();
            return StatsChanged(item, live, what, c);
        }
    }
}
