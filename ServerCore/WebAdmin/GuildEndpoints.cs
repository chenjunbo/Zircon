using System;
using System.Collections.Generic;
using System.Linq;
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
    /// Guild management (P5-1): list, details, create, edit settings, member rank / permissions / leader,
    /// add and remove members, disband. Online members get the same packets the game sends when a leader
    /// does these things in game, so their guild window updates at once.
    /// </summary>
    public static class GuildEndpoints
    {
        public record CreateRequest(string Name, string Leader);
        public record EditRequest(string Notice, long? Funds, int? Level, int? MemberLimit, int? StorageSize, int? Tax, string DefaultRank);
        public record MemberRequest(string Rank, string[] Permissions);
        public record AddMemberRequest(string Character);

        public const int MaxMemberLimit = 1000, MaxStorageSize = 1000, MaxLevel = 1000;

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/guilds").RequireAuthorization();
            g.MapGet("", (string q, int? page, int? pageSize) => GameThread.Run(() => List(q, page, pageSize)));
            g.MapGet("/{index:int}", (int index) => GameThread.Run(() => Details(index)));
            g.MapPost("", (CreateRequest body, HttpContext c) => GameThread.Run(() => Create(body, c)));
            g.MapPut("/{index:int}", (int index, EditRequest body, HttpContext c) => GameThread.Run(() => Edit(index, body, c)));
            g.MapPost("/{index:int}/members", (int index, AddMemberRequest body, HttpContext c) => GameThread.Run(() => AddMember(index, body, c)));
            g.MapPut("/{index:int}/members/{member:int}", (int index, int member, MemberRequest body, HttpContext c) => GameThread.Run(() => EditMember(index, member, body, c)));
            g.MapPost("/{index:int}/members/{member:int}/leader", (int index, int member, HttpContext c) => GameThread.Run(() => MakeLeader(index, member, c)));
            g.MapPost("/{index:int}/members/{member:int}/remove", (int index, int member, HttpContext c) => GameThread.Run(() => RemoveMember(index, member, c)));
            g.MapPost("/{index:int}/disband", (int index, HttpContext c) => GameThread.Run(() => Disband(index, c)));
        }

        private static GuildInfo Find(int index) => SEnvir.GuildInfoList?.Binding.FirstOrDefault(x => x.Index == index);

        private static bool IsLeader(GuildMemberInfo m) => (m.Permission & GuildPermission.Leader) == GuildPermission.Leader;

        private static string[] PermissionNames(GuildPermission p) => IsLeaderValue(p)
            ? new[] { nameof(GuildPermission.Leader) }
            : Enum.GetValues<GuildPermission>().Where(v => v > 0 && (p & v) == v).Select(v => v.ToString()).ToArray();

        private static bool IsLeaderValue(GuildPermission p) => (p & GuildPermission.Leader) == GuildPermission.Leader;

        private static DateTime? When(DateTime value) =>
            value == DateTime.MinValue ? null : DateTime.SpecifyKind(value, DateTimeKind.Utc);

        private static object Summary(GuildInfo g)
        {
            var leader = g.Members.FirstOrDefault(IsLeader);
            return new
            {
                index = g.Index,
                name = g.GuildName,
                level = g.GuildLevel,
                members = g.Members.Count,
                memberLimit = g.MemberLimit,
                online = g.Members.Count(m => m.Account?.Connection?.Player != null),
                funds = g.GuildFunds,
                leader = leader?.Account?.LastCharacter?.CharacterName,
                castle = g.Castle?.Name,
                starter = g.StarterGuild,
            };
        }

        private static object Member(GuildMemberInfo m)
        {
            CharacterInfo c = m.Account?.LastCharacter;
            return new
            {
                index = m.Index,
                account = m.Account?.EMailAddress,
                accountIndex = m.Account?.Index,
                character = c == null ? null : new { index = c.Index, name = c.CharacterName, level = c.Level, @class = c.Class.ToString() },
                rank = m.Rank,
                permissions = PermissionNames(m.Permission),
                leader = IsLeader(m),
                joined = When(m.JoinDate),
                totalContribution = m.TotalContribution,
                dailyContribution = m.DailyContribution,
                online = m.Account?.Connection?.Player != null,
            };
        }

        private static IResult List(string q, int? page, int? pageSize)
        {
            int size = Math.Clamp(pageSize ?? 50, 1, 200);
            int pageNo = Math.Max(page ?? 1, 1);
            string term = q?.Trim();
            var query = SEnvir.GuildInfoList.Binding.AsEnumerable();
            if (!string.IsNullOrEmpty(term))
                query = query.Where(g => (g.GuildName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                                         || g.Members.Any(m => m.Account?.LastCharacter?.CharacterName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
            var matched = query.OrderByDescending(g => g.GuildLevel).ThenByDescending(g => g.Members.Count).ThenBy(g => g.GuildName).ToList();
            return Results.Ok(new { total = matched.Count, page = pageNo, pageSize = size, items = matched.Skip((pageNo - 1) * size).Take(size).Select(Summary).ToList() });
        }

        private static IResult Details(int index)
        {
            GuildInfo g = Find(index);
            if (g == null) return GameThread.NotFound("Guild");
            var wars = SEnvir.GuildWarInfoList.Binding.Where(w => w.Guild1 == g || w.Guild2 == g)
                .Select(w => new { against = (w.Guild1 == g ? w.Guild2 : w.Guild1)?.GuildName, remaining = w.Duration.TotalSeconds }).ToList();
            return Results.Ok(new
            {
                guild = Summary(g),
                notice = g.GuildNotice,
                tax = (int)(g.GuildTax * 100),
                storageSize = g.StorageSize,
                totalContribution = g.TotalContribution,
                dailyContribution = g.DailyContribution,
                dailyGrowth = g.DailyGrowth,
                defaultRank = g.DefaultRank,
                defaultPermissions = PermissionNames(g.DefaultPermission),
                colour = $"#{g.Colour.R:X2}{g.Colour.G:X2}{g.Colour.B:X2}",
                flag = g.Flag,
                conquest = g.Conquest?.Castle?.Name,
                members = g.Members.OrderByDescending(IsLeader).ThenBy(m => m.JoinDate).Select(Member).ToList(),
                items = g.Items.Where(i => i != null).OrderBy(i => i.Slot)
                    .Select(i => new { index = i.Index, slot = i.Slot, name = i.Info?.ItemName ?? "?", count = i.Count }).ToList(),
                wars,
                permissionNames = Enum.GetValues<GuildPermission>().Where(v => v > 0).Select(v => v.ToString()).ToArray(),
            });
        }

        /// <summary>Sends the guild's settings (and optionally changed members) to its online members.</summary>
        private static void SendUpdate(GuildInfo g, params GuildMemberInfo[] changed)
        {
            S.GuildUpdate update = g.GetUpdatePacket();
            foreach (GuildMemberInfo m in changed) update.Members.Add(m.ToClientInfo());
            foreach (GuildMemberInfo member in g.Members)
                member.Account?.Connection?.Player?.Enqueue(update);
        }

        private static IResult Create(CreateRequest body, HttpContext context)
        {
            string name = body?.Name?.Trim();
            if (string.IsNullOrEmpty(name) || !Globals.GuildNameRegex.IsMatch(name))
                return GameThread.Invalid("The guild name is not valid.");
            if (SEnvir.GuildInfoList.Binding.Any(x => string.Equals(x.GuildName, name, StringComparison.OrdinalIgnoreCase)))
                return GameThread.Error(StatusCodes.Status409Conflict, "name_taken", "A guild with this name exists.");
            CharacterInfo leader = SEnvir.GetCharacter(body.Leader?.Trim());
            if (leader == null || leader.Deleted) return GameThread.NotFound("Character");
            if (leader.Account.GuildMember != null)
                return GameThread.Error(StatusCodes.Status409Conflict, "in_guild", "This character's account already belongs to a guild.");

            leader.Account.LastCharacter ??= leader;
            GuildInfo g = SEnvir.GuildInfoList.CreateNewObject();
            g.GuildName = name;
            g.MemberLimit = 10;
            g.StorageSize = 10;
            g.GuildLevel = 1;
            g.DefaultRank = "Member";

            GuildMemberInfo member = SEnvir.GuildMemberInfoList.CreateNewObject();
            member.Rank = "Guild Leader";
            member.JoinDate = SEnvir.Now;
            member.Permission = GuildPermission.Leader;
            member.Guild = g;
            member.Account = leader.Account;

            JoinedOnline(member);
            SEnvir.Log($"[Web Admin] Guild created: {name}, leader {leader.CharacterName}; by {GameThread.Who(context)}");
            return Results.Ok(new { index = g.Index, name = g.GuildName });
        }

        /// <summary>What GuildJoin does for an online player: guild window, name over the head, buffs.</summary>
        private static void JoinedOnline(GuildMemberInfo member)
        {
            PlayerObject player = member.Account.Connection?.Player;
            if (player != null)
            {
                player.SendGuildInfo();
                player.Broadcast(new S.GuildChanged { ObjectID = player.ObjectID, GuildName = member.Guild.GuildName, GuildRank = member.Rank });
                player.AddAllObjects();
                player.ApplyGuildBuff();
                player.ApplyCastleBuff();
            }
            S.GuildUpdate update = member.Guild.GetUpdatePacket();
            update.Members.Add(member.ToClientInfo());
            foreach (GuildMemberInfo other in member.Guild.Members)
            {
                if (other == member) continue;
                other.Account?.Connection?.Player?.Enqueue(update);
            }
        }

        private static IResult Edit(int index, EditRequest body, HttpContext context)
        {
            GuildInfo g = Find(index);
            if (g == null) return GameThread.NotFound("Guild");
            if (body == null) return GameThread.Invalid("Nothing to change.");
            if (body.Notice != null && body.Notice.Length > Globals.MaxGuildNoticeLength) return GameThread.Invalid($"The notice is longer than {Globals.MaxGuildNoticeLength} characters.");
            if (body.Funds is < 0) return GameThread.Invalid("Funds cannot be negative.");
            if (body.Level is < 1 or > MaxLevel) return GameThread.Invalid($"Level must be 1–{MaxLevel}.");
            if (body.MemberLimit is < 1 or > MaxMemberLimit) return GameThread.Invalid($"Member limit must be 1–{MaxMemberLimit}.");
            if (body.MemberLimit != null && body.MemberLimit < g.Members.Count) return GameThread.Invalid($"The guild has {g.Members.Count} members; the limit cannot be lower.");
            if (body.StorageSize is < 1 or > MaxStorageSize) return GameThread.Invalid($"Storage size must be 1–{MaxStorageSize}.");
            if (body.StorageSize != null && g.Items.Any(i => i != null && i.Slot >= body.StorageSize)) return GameThread.Invalid("Items are stored in slots past the new size.");
            if (body.Tax is < 0 or > 100) return GameThread.Invalid("Tax must be 0–100.");
            if (body.DefaultRank != null && body.DefaultRank.Length > Globals.MaxCharacterNameLength) return GameThread.Invalid("The rank name is too long.");

            var changed = new List<string>();
            if (body.Funds != null) { g.GuildFunds = body.Funds.Value; changed.Add("funds " + g.GuildFunds); }
            if (body.Level != null) { g.GuildLevel = body.Level.Value; changed.Add("level " + g.GuildLevel); }
            if (body.MemberLimit != null) { g.MemberLimit = body.MemberLimit.Value; changed.Add("member limit " + g.MemberLimit); }
            if (body.StorageSize != null) { g.StorageSize = body.StorageSize.Value; changed.Add("storage " + g.StorageSize); }
            if (body.Tax != null) { g.GuildTax = body.Tax.Value / 100M; changed.Add("tax " + body.Tax); }
            if (body.DefaultRank != null) { g.DefaultRank = body.DefaultRank; changed.Add("default rank"); }
            if (changed.Count > 0) SendUpdate(g);
            if (body.Notice != null)
            {
                g.GuildNotice = body.Notice;
                changed.Add("notice");
                foreach (GuildMemberInfo member in g.Members)
                    member.Account?.Connection?.Player?.Enqueue(new S.GuildNoticeChanged { Notice = g.GuildNotice, ObserverPacket = false });
            }
            if (changed.Count == 0) return GameThread.Invalid("Nothing to change.");
            SEnvir.Log($"[Web Admin] Guild {g.GuildName}: {string.Join(", ", changed)}; by {GameThread.Who(context)}");
            return Results.Ok(Summary(g));
        }

        private static IResult AddMember(int index, AddMemberRequest body, HttpContext context)
        {
            GuildInfo g = Find(index);
            if (g == null) return GameThread.NotFound("Guild");
            CharacterInfo c = SEnvir.GetCharacter(body?.Character?.Trim());
            if (c == null || c.Deleted) return GameThread.NotFound("Character");
            if (c.Account.GuildMember != null) return GameThread.Error(StatusCodes.Status409Conflict, "in_guild", "This character's account already belongs to a guild.");
            if (g.Members.Count >= g.MemberLimit) return GameThread.Error(StatusCodes.Status409Conflict, "guild_full", "The guild is full; raise the member limit first.");

            // The guild window names members by the account's last character; one that never entered the game has none.
            c.Account.LastCharacter ??= c;
            GuildMemberInfo member = SEnvir.GuildMemberInfoList.CreateNewObject();
            member.Account = c.Account;
            member.Guild = g;
            member.Rank = g.DefaultRank;
            member.JoinDate = SEnvir.Now;
            member.Permission = g.DefaultPermission;
            JoinedOnline(member);
            SEnvir.Log($"[Web Admin] Guild {g.GuildName}: added {c.CharacterName}; by {GameThread.Who(context)}");
            return Results.Ok(Member(member));
        }

        private static GuildPermission? ParsePermissions(string[] names)
        {
            GuildPermission result = GuildPermission.None;
            foreach (string n in names ?? Array.Empty<string>())
            {
                if (!Enum.TryParse(n, true, out GuildPermission p) || p == GuildPermission.None) return null;
                result |= p;
            }
            return result;
        }

        private static IResult EditMember(int index, int memberIndex, MemberRequest body, HttpContext context)
        {
            GuildInfo g = Find(index);
            if (g == null) return GameThread.NotFound("Guild");
            GuildMemberInfo m = g.Members.FirstOrDefault(x => x.Index == memberIndex);
            if (m == null) return GameThread.NotFound("Member");
            if (body == null || (body.Rank == null && body.Permissions == null)) return GameThread.Invalid("Nothing to change.");
            if (body.Rank != null && (body.Rank.Length == 0 || body.Rank.Length > Globals.MaxCharacterNameLength)) return GameThread.Invalid("The rank name is empty or too long.");
            GuildPermission? permission = body.Permissions == null ? null : ParsePermissions(body.Permissions);
            if (body.Permissions != null && permission == null) return GameThread.Invalid("Unknown permission.");
            if (permission != null && IsLeader(m) && !IsLeaderValue(permission.Value) && g.Members.Count(IsLeader) == 1)
                return GameThread.Error(StatusCodes.Status409Conflict, "last_leader", "This is the guild's only leader; make another member leader first.");

            if (body.Rank != null) m.Rank = body.Rank;
            if (permission != null) m.Permission = permission.Value;
            SendUpdate(g, m);
            PlayerObject player = m.Account?.Connection?.Player;
            player?.Broadcast(new S.GuildChanged { ObjectID = player.ObjectID, GuildName = g.GuildName, GuildRank = m.Rank });
            SEnvir.Log($"[Web Admin] Guild {g.GuildName}: member {m.Account?.LastCharacter?.CharacterName} rank '{GameThread.OneLine(m.Rank)}', permissions {string.Join("|", PermissionNames(m.Permission))}; by {GameThread.Who(context)}");
            return Results.Ok(Member(m));
        }

        /// <summary>Makes the member the guild's leader; other leaders become ordinary members with the default rank.</summary>
        private static IResult MakeLeader(int index, int memberIndex, HttpContext context)
        {
            GuildInfo g = Find(index);
            if (g == null) return GameThread.NotFound("Guild");
            GuildMemberInfo m = g.Members.FirstOrDefault(x => x.Index == memberIndex);
            if (m == null) return GameThread.NotFound("Member");

            var changed = new List<GuildMemberInfo> { m };
            foreach (GuildMemberInfo other in g.Members.Where(x => x != m && IsLeader(x)).ToList())
            {
                other.Permission = g.DefaultPermission;
                other.Rank = g.DefaultRank;
                changed.Add(other);
            }
            m.Permission = GuildPermission.Leader;
            m.Rank = "Guild Leader";
            SendUpdate(g, changed.ToArray());
            foreach (GuildMemberInfo c in changed)
            {
                PlayerObject player = c.Account?.Connection?.Player;
                player?.Broadcast(new S.GuildChanged { ObjectID = player.ObjectID, GuildName = g.GuildName, GuildRank = c.Rank });
            }
            SEnvir.Log($"[Web Admin] Guild {g.GuildName}: new leader {m.Account?.LastCharacter?.CharacterName}; by {GameThread.Who(context)}");
            return Results.Ok(Member(m));
        }

        /// <summary>Takes a member out like the in-game kick, without the one-day rejoin wait.</summary>
        private static void Remove(GuildMemberInfo info, bool tellOthers)
        {
            GuildInfo guild = info.Guild;
            PlayerObject player = info.Account?.Connection?.Player;
            int index = info.Index;
            string memberName = info.Account?.LastCharacter?.CharacterName;

            info.Guild = null;
            info.Account = null;
            info.Delete();

            if (player != null)
            {
                player.Connection.ReceiveChat(string.Format(player.Connection.Language.GuildKicked, "GM"), MessageType.System);
                player.Enqueue(new S.GuildInfo { ObserverPacket = false });
                player.Broadcast(new S.GuildChanged { ObjectID = player.ObjectID });
                player.RemoveAllObjects();
                player.ApplyGuildBuff();
                player.ApplyCastleBuff();
            }

            if (!tellOthers) return;
            foreach (GuildMemberInfo member in guild.Members)
            {
                PlayerObject other = member.Account?.Connection?.Player;
                if (other == null) continue;
                other.Connection.ReceiveChat(string.Format(other.Connection.Language.GuildMemberKicked, memberName, "GM"), MessageType.System);
                other.Enqueue(new S.GuildKick { Index = index, ObserverPacket = false });
                other.RemoveAllObjects();
                other.ApplyGuildBuff();
            }
        }

        private static IResult RemoveMember(int index, int memberIndex, HttpContext context)
        {
            GuildInfo g = Find(index);
            if (g == null) return GameThread.NotFound("Guild");
            GuildMemberInfo m = g.Members.FirstOrDefault(x => x.Index == memberIndex);
            if (m == null) return GameThread.NotFound("Member");
            if (g.Members.Count == 1)
                return GameThread.Error(StatusCodes.Status409Conflict, "last_member", "This is the guild's last member; disband the guild instead.");
            if (IsLeader(m) && g.Members.Count(IsLeader) == 1)
                return GameThread.Error(StatusCodes.Status409Conflict, "last_leader", "This is the guild's only leader; make another member leader first, or disband the guild.");
            string name = m.Account?.LastCharacter?.CharacterName;
            Remove(m, true);
            SEnvir.Log($"[Web Admin] Guild {g.GuildName}: removed {name}; by {GameThread.Who(context)}");
            return Results.Ok(new { members = g.Members.Count });
        }

        /// <summary>Removes every member, ends its wars and siege registration, gives up its castle and deletes the guild with its storage.</summary>
        private static IResult Disband(int index, HttpContext context)
        {
            GuildInfo g = Find(index);
            if (g == null) return GameThread.NotFound("Guild");
            if (g.StarterGuild || g == SEnvir.StarterGuild)
                return GameThread.Error(StatusCodes.Status409Conflict, "starter_guild", "The starter guild new players join cannot be disbanded.");
            if (SEnvir.ConquestWars.Any(w => w.Participants.Contains(g) || (g.Castle != null && w.Castle == g.Castle)))
                return GameThread.Error(StatusCodes.Status409Conflict, "at_siege", "The guild is in a running siege; end the siege first.");

            string name = g.GuildName;
            int members = g.Members.Count;
            foreach (GuildMemberInfo m in g.Members.ToList()) Remove(m, false);
            foreach (GuildWarInfo war in SEnvir.GuildWarInfoList.Binding.Where(w => w.Guild1 == g || w.Guild2 == g).ToList())
            {
                GuildInfo other = war.Guild1 == g ? war.Guild2 : war.Guild1;
                war.Delete();
                foreach (GuildMemberInfo member in other?.Members ?? Enumerable.Empty<GuildMemberInfo>())
                    member.Account?.Connection?.Player?.Enqueue(new S.GuildWarFinished { GuildName = name, ObserverPacket = false });
            }
            if (g.Conquest != null) { UserConquest c = g.Conquest; c.Guild = null; c.Castle = null; c.Delete(); }
            Library.SystemModels.CastleInfo castle = g.Castle;
            bool hadCastle = castle != null;
            g.Castle = null;
            foreach (UserItem item in g.Items.Where(i => i != null).ToList()) { item.Guild = null; ItemEndpoints.DeleteWithGems(item); }
            g.Delete();
            if (hadCastle)
            {
                // As when a castle is lost: every client repaints the castle with no owner.
                SEnvir.Broadcast(new S.GuildCastleInfo { Index = castle.Index, Owner = string.Empty, Flag = 0, Colour = System.Drawing.Color.White });
                foreach (SConnection con in SEnvir.Connections)
                    con.Player?.ApplyCastleBuff();
            }
            SEnvir.Log($"[Web Admin] Guild disbanded: {name} ({members} members{(hadCastle ? ", castle released" : "")}); by {GameThread.Who(context)}");
            return Results.Ok(new { disbanded = name, members });
        }
    }
}
