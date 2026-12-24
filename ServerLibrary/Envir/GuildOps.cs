using Library;
using Server.DBModels;
using Server.Models;
using System.Linq;
using S = Library.Network.ServerPackets;

namespace Server.Envir
{
    /// <summary>Admin guild changes shared by the web admin (GuildEndpoints) and the GM commands (P2-17 ⑥): telling the member
    /// and the guild, as joining or being kicked in game does.</summary>
    public static class GuildOps
    {
        public static bool IsLeader(GuildMemberInfo m) => (m.Permission & GuildPermission.Leader) == GuildPermission.Leader;

        /// <summary>A member was just added: the member (if online) and the rest of the guild see it at once.</summary>
        public static void Joined(GuildMemberInfo member)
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

        /// <summary>Deletes the membership; the member (if online) is told they were removed by a GM, and the others too when asked.</summary>
        public static void Remove(GuildMemberInfo info, bool tellOthers)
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

        /// <summary>Why this member cannot be taken out of their guild, or null: the last member, or the only leader of others.</summary>
        public static string CannotRemove(GuildMemberInfo m)
        {
            GuildInfo g = m.Guild;
            if (g.Members.Count == 1) return "last_member";
            if (IsLeader(m) && g.Members.Count(IsLeader) == 1) return "last_leader";
            return null;
        }

        /// <summary>P2-17 ⑥: puts the account in the guild (leaving its old guild first) as a member who cannot leave by
        /// themselves. Returns an error text, or null.</summary>
        public static string ForceJoin(AccountInfo account, GuildInfo guild, CharacterInfo character = null)
        {
            if (account.GuildMember?.Guild == guild) { account.GuildMember.Forced = true; return null; }
            if (guild.Members.Count >= guild.MemberLimit) return $"行会 {guild.GuildName} 已满（{guild.MemberLimit} 人）";
            if (account.GuildMember != null)
            {
                string why = CannotRemove(account.GuildMember);
                if (why == "last_leader") return $"这个账号是行会 {account.GuildMember.Guild.GuildName} 唯一的会长，先让别人当会长";
                if (why == "last_member") return $"这个账号是行会 {account.GuildMember.Guild.GuildName} 唯一的成员，先解散那个行会";
                Remove(account.GuildMember, true);
            }

            // The guild window names members by the account's last character; one that never entered the game has none.
            account.LastCharacter ??= character ?? account.Characters.FirstOrDefault(c => !c.Deleted);
            GuildMemberInfo member = SEnvir.GuildMemberInfoList.CreateNewObject();
            member.Account = account;
            member.Guild = guild;
            member.Rank = guild.DefaultRank;
            member.JoinDate = SEnvir.Now;
            member.Permission = guild.DefaultPermission;
            member.Forced = true;
            Joined(member);
            return null;
        }
    }
}
