using System;
using System.Collections.Generic;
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
    /// <summary>Looking into things (read only): accounts that share a computer or address (P9-6), where an item is on the
    /// whole server (P9-7), and which bosses are alive (P9-9).</summary>
    public static class InvestigationEndpoints
    {
        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/investigate").RequireAuthorization();
            g.MapGet("/accounts", (string by, string q, int? min) => GameThread.Run(() => Accounts(by, q, min)));
            g.MapGet("/items", (string q, bool? twins, int? page) => GameThread.Run(() => Items(q, twins ?? false, page)));
            g.MapGet("/bosses", (bool? all) => GameThread.Run(() => Bosses(all ?? false)));
        }

        private static DateTime? When(DateTime value) => value == DateTime.MinValue ? null : DateTime.SpecifyKind(value, DateTimeKind.Utc);

        // ---- P9-6 ----

        private const int MaxGroups = 100, MaxMembers = 100;

        private static IResult Accounts(string by, string q, int? min)
        {
            if (by is not (null or "device" or "ip")) return GameThread.Invalid("by must be device or ip");
            bool device = by != "ip";
            int least = Math.Clamp(min ?? 2, 1, 1000);
            string term = q?.Trim() ?? "";
            IEnumerable<string> Keys(AccountInfo a) => (device ? new[] { a.LastSum } : new[] { a.LastIP, a.CreationIP }).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct();

            var groups = SEnvir.AccountInfoList.Binding.SelectMany(a => Keys(a).Select(k => (Key: k, Account: a))).GroupBy(x => x.Key)
                .Select(x => (x.Key, Accounts: x.Select(y => y.Account).ToList())).Where(x => x.Accounts.Count >= least)
                .Where(x => term.Length == 0 || x.Key.Contains(term, StringComparison.OrdinalIgnoreCase) || x.Accounts.Any(a =>
                    (a.EMailAddress?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) || a.Characters.Any(c => c.CharacterName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)))
                .OrderByDescending(x => x.Accounts.Count(a => a.Connection != null)).ThenByDescending(x => x.Accounts.Count).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();
            return Results.Ok(new
            {
                total = groups.Count,
                groups = groups.Take(MaxGroups).Select(x => new
                {
                    key = x.Key, count = x.Accounts.Count, online = x.Accounts.Count(a => a.Connection != null),
                    accounts = x.Accounts.OrderByDescending(a => a.Connection != null).ThenByDescending(a => a.LastLogin).Take(MaxMembers).Select(a => new
                    {
                        index = a.Index, email = a.EMailAddress, online = a.Connection != null, banned = a.Banned && a.BanExpiry > SEnvir.Now, lastIP = a.LastIP,
                        created = When(a.CreationDate), lastLogin = When(a.LastLogin),
                        characters = a.Characters.Where(c => !c.Deleted).OrderByDescending(c => c.Level).Select(c => new { index = c.Index, name = c.CharacterName, level = c.Level }).ToList(),
                    }).ToList(),
                }).ToList(),
            });
        }

        // ---- P9-7 ----

        private const int ItemPage = 100;

        /// <summary>What makes two pieces "the same": the item, its level and everything added to it. Null for items without
        /// anything added, of which equal ones are normal.</summary>
        private static ulong? Fingerprint(UserItem i)
        {
            if (i.AddedStats == null || i.AddedStats.Count == 0) return null;
            // A number, not text: this runs over every item of the server on the game thread. The stats are summed, so their order does not matter.
            static ulong Mix(ulong h, long v)
            {
                h = (h ^ (ulong)v) + 0x9E3779B97F4A7C15UL;
                h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
                h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
                return h ^ (h >> 31);
            }
            ulong stats = 0;
            foreach (UserItemStat s in i.AddedStats) stats += Mix(Mix(Mix(1, (int)s.Stat), s.Amount), (int)s.StatSource);
            return Mix(Mix(Mix(Mix(Mix(2, i.Info.Index), i.Level), (long)i.Experience), i.MaxDurability), (long)stats);
        }

        private static object Holder(UserItem item)
        {
            UserItem i = item;
            for (int n = 0; n < 5 && i.Socket?.Item != null; n++) i = i.Socket.Item; // a gem is where its item is
            (string place, AccountInfo account, CharacterInfo character, string other) =
                i.Character != null ? (i.Slot >= Globals.EquipmentOffSet ? "equipment" : "bag", i.Character.Account, i.Character, null)
                : i.Mail != null ? ("mail", i.Mail.Account, null, i.Mail.Subject)
                : i.Auction != null ? ("market", i.Auction.Account, i.Auction.Character, null)
                : i.Refine != null ? ("refine", i.Refine.Character?.Account, i.Refine.Character, null)
                : i.Companion != null ? ("companion", i.Companion.Account, i.Companion.Character, i.Companion.Name)
                : i.Guild != null ? ("guild", null, null, i.Guild.GuildName)
                : i.Account != null ? ("storage", i.Account, null, null)
                : ("none", null, null, (string)null);
            return new { place, gem = i != item, account = account?.EMailAddress, accountIndex = account?.Index, character = character?.CharacterName, characterIndex = character?.Index, other };
        }

        private static IResult Items(string q, bool twinsOnly, int? page)
        {
            string term = q?.Trim() ?? "";
            if (term.Length == 0 && !twinsOnly) return GameThread.Invalid("Give an item name.");
            var all = SEnvir.UserItemList.Binding.Where(i => i.Info != null);
            if (term.Length > 0)
            {
                bool exact = SEnvir.ItemInfoList.Binding.Any(i => string.Equals(i.ItemName, term, StringComparison.OrdinalIgnoreCase));
                all = all.Where(i => exact ? string.Equals(i.Info.ItemName, term, StringComparison.OrdinalIgnoreCase) : i.Info.ItemName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false);
            }
            var found = all.Select(i => (Item: i, Print: Fingerprint(i))).ToList();
            var same = found.Where(x => x.Print != null).GroupBy(x => x.Print).Where(x => x.Count() > 1).ToDictionary(x => x.Key.Value, x => x.Count());
            int Twins(ulong? print) => print is ulong p && same.TryGetValue(p, out int n) ? n : 0;
            if (twinsOnly) found = found.Where(x => Twins(x.Print) > 0).ToList();
            int pageNo = Math.Max(page ?? 1, 1);
            return Results.Ok(new
            {
                total = found.Count, count = found.Sum(x => x.Item.Count), page = pageNo, pageSize = ItemPage,
                items = found.OrderByDescending(x => Twins(x.Print)).ThenBy(x => x.Print ?? ulong.MaxValue).ThenByDescending(x => x.Item.Count).ThenBy(x => x.Item.Index)
                    .Skip((pageNo - 1) * ItemPage).Take(ItemPage).Select(x => new
                    {
                        index = x.Item.Index, name = x.Item.Info.ItemName, count = x.Item.Count, level = x.Item.Level, twins = Twins(x.Print),
                        added = x.Item.AddedStats.Select(s => new { stat = s.Stat.ToString(), amount = s.Amount }).ToList(), holder = Holder(x.Item),
                    }).ToList(),
            });
        }

        // ---- P9-9 ----

        private static IResult Bosses(bool everything)
        {
            DateTime now = SEnvir.Now;
            var alive = SEnvir.Objects.OfType<MonsterObject>().Where(m => m.SpawnInfo != null && !m.Dead && m.MonsterInfo.IsBoss).ToLookup(m => m.SpawnInfo);
            var spawns = SEnvir.Spawns.Where(s => s.Info.Monster?.IsBoss == true && s.CurrentMap != null).ToList();
            var loaded = spawns.Select(s => s.Info).ToHashSet();

            DateTime? Next(SpawnInfo s)
            {
                if (s.Info.EventSpawn) return null;
                if (s.Info.Delay < 1000000) return s.NextSpawn > now ? When(s.NextSpawn) : When(now);
                TimeSpan at = TimeSpan.FromMinutes(s.Info.Delay - 1000000); // once a day at this time (UTC, as the game counts it)
                DateTime today = now.Date + at;
                return When(today > now ? today : today.AddDays(1));
            }

            var rows = spawns.Where(s => s.CurrentMap.RespawnIndex == s.Info.RespawnIndex).Select(s => new
            {
                spawn = s.Info.Index, monster = s.Info.Monster.MonsterName, level = s.Info.Monster.Level, map = s.CurrentMap.Info.Description, mapIndex = s.CurrentMap.Info.Index,
                instance = s.CurrentMap.Instance == null ? (int?)null : s.CurrentMap.InstanceSequence + 1,
                state = s.AliveCount > 0 ? "alive" : s.Info.EventSpawn ? "event" : "waiting",
                alive = s.AliveCount, target = s.TargetCount(), delay = s.Info.Delay, next = s.AliveCount >= s.TargetCount() ? null : Next(s),
                at = alive[s].Take(20).Select(m => new { x = m.CurrentLocation.X, y = m.CurrentLocation.Y, hp = m.CurrentHP, maxHp = m.Stats[Stat.Health] }).ToList(),
            }).ToList();
            // Maps nobody has entered are not loaded; their bosses are there as soon as somebody comes, except those of events and of a time of day.
            var sleeping = SEnvir.RespawnInfoList.Binding.Where(r => r.Monster?.IsBoss == true && r.Region?.Map != null && !loaded.Contains(r)).ToList();
            var asleep = (everything ? sleeping : new List<RespawnInfo>()).Select(r => new
            {
                spawn = r.Index, monster = r.Monster.MonsterName, level = r.Monster.Level, map = r.Region.Map.Description, mapIndex = r.Region.Map.Index, delay = r.Delay, count = r.Count, eventSpawn = r.EventSpawn,
            }).OrderByDescending(r => r.level).ThenBy(r => r.monster, StringComparer.Ordinal).ToList();
            return Results.Ok(new
            {
                now = When(now), notLoaded = sleeping.Count, asleep,
                bosses = rows.OrderBy(r => r.state == "alive" ? 0 : r.state == "waiting" ? 1 : 2).ThenBy(r => r.next ?? DateTime.MaxValue).ThenByDescending(r => r.level).ThenBy(r => r.monster, StringComparer.Ordinal).ToList(),
            });
        }
    }
}
