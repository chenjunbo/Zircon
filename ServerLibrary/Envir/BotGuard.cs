using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Library;
using Server.DBModels;
using Server.Envir.Commands;
using G = Library.Network.GeneralPackets;

namespace Server.Envir
{
    /// <summary>
    /// P9-16: against programs that keep connecting, registering, guessing passwords, making characters or flooding the
    /// chat. Limits are per IP address or per device (the key a client install keeps; a program can invent one, so the
    /// address limits matter more) and are set in Server.ini [BotGuard]; 0 turns one off. Strict mode divides all by 3.
    /// Game masters and exempt addresses are never limited.
    /// </summary>
    public static class BotGuard
    {
        public sealed class Event { public DateTime First, Last; public string Kind, Ip, Detail; public int Count; }

        private const int MaxEvents = 200, MaxKeys = 20000, MaxDeviceKey = 64;
        private static readonly object Gate = new(); // the accept thread, the game thread and the web admin
        private static readonly Dictionary<(string What, string Who), Queue<DateTime>> Seen = new();
        private static readonly List<Event> Events = new();
        private static volatile HashSet<string> _local = new();
        private static DateTime _localRead, _pruned;
        private const int StrictChat = 8; // a third of the chat limit would mute people who only type fast

        /// <summary>A limit as it counts now; 0: none.</summary>
        public static int Limit(int value) => !Config.BotGuardEnabled || value <= 0 ? 0 : Config.BotGuardStrict ? Math.Max(1, value / 3) : value;

        /// <summary>This computer (when BotGuardExemptLocal) and the addresses in BotGuardExemptIPs.</summary>
        public static bool IsExempt(string ip)
        {
            if ((Config.BotGuardExemptIPs ?? "").Split(new[] { ' ', ',', ';', '，', '；' }, StringSplitOptions.RemoveEmptyEntries).Contains(ip)) return true;
            if (!Config.BotGuardExemptLocal) return false;
            if (IPAddress.TryParse(ip, out IPAddress address) && IPAddress.IsLoopback(address)) return true;
            if (DateTime.UtcNow - _localRead > TimeSpan.FromMinutes(5)) // not under the lock: a name lookup can be slow
            {
                _localRead = DateTime.UtcNow;
                var local = new HashSet<string> { Config.IPAddress };
                try { foreach (IPAddress a in Dns.GetHostAddresses(Dns.GetHostName())) local.Add(a.ToString()); } catch { }
                _local = local;
            }
            return _local.Contains(ip);
        }

        /// <summary>Counts one more <paramref name="what"/> by <paramref name="who"/>; true (and not counted) when the limit within the time is used up.</summary>
        public static bool TooMany(string what, string who, int limit, TimeSpan within)
        {
            if (limit <= 0) return false;
            lock (Gate)
            {
                if (UsedUp(what, who, limit, within)) return true; // the oldest ones run out and it works again
                Count(what, who);
                return false;
            }
        }

        private static bool UsedUp(string what, string who, int limit, TimeSpan within)
        {
            if (limit <= 0) return false;
            lock (Gate)
            {
                if (!Seen.TryGetValue((what, who), out var times)) return false;
                while (times.Count > 0 && DateTime.UtcNow - times.Peek() > within) times.Dequeue();
                return times.Count >= limit;
            }
        }

        private static void Count(string what, string who)
        {
            lock (Gate)
            {
                DateTime now = DateTime.UtcNow;
                Prune(now);
                if (!Seen.TryGetValue((what, who), out var times)) Seen[(what, who)] = times = new Queue<DateTime>();
                times.Enqueue(now);
            }
        }

        private static void Prune(DateTime now)
        {
            if (now - _pruned < TimeSpan.FromMinutes(10) && Seen.Count < MaxKeys) return;
            _pruned = now;
            foreach (var key in Seen.Where(p => p.Value.Count == 0 || now - p.Value.Last() > TimeSpan.FromDays(1)).Select(p => p.Key).ToList()) Seen.Remove(key);
            if (Seen.Count >= MaxKeys) // an attack: forget the invented device keys first, then the longest silent
                foreach (var key in Seen.OrderBy(p => p.Key.What == "register-device" ? 0 : 1).ThenBy(p => p.Value.Last()).Take(MaxKeys / 2).Select(p => p.Key).ToList()) Seen.Remove(key);
        }

        /// <summary>Notes what was refused for the web page; the same thing again only counts up, so an attack does not fill the log.</summary>
        public static void Note(string kind, string ip, string detail)
        {
            lock (Gate)
            {
                DateTime now = DateTime.UtcNow;
                Event e = Events.FirstOrDefault(x => x.Kind == kind && x.Ip == ip && now - x.Last < TimeSpan.FromMinutes(10));
                if (e != null)
                {
                    e.Count++; e.Last = now; e.Detail = detail;
                    return;
                }
                Events.Add(new Event { First = now, Last = now, Kind = kind, Ip = ip, Detail = detail, Count = 1 });
                if (Events.Count > MaxEvents) Events.RemoveAt(0);
            }
            SEnvir.Log($"[Bot Guard] {kind}: {ip} {detail}");
        }

        public static List<Event> Recent()
        {
            lock (Gate)
                return Events.OrderByDescending(e => e.Last).Select(e => new Event { First = e.First, Last = e.Last, Kind = e.Kind, Ip = e.Ip, Detail = e.Detail, Count = e.Count }).ToList();
        }

        /// <summary>Accept thread: a new connection from this address; false: close it.</summary>
        public static bool MayConnect(string ip)
        {
            int limit = Limit(Config.MaxConnectsPerMinutePerIP);
            if (limit == 0 || IsExempt(ip) || !TooMany("connect", ip, limit, TimeSpan.FromMinutes(1))) return true;
            Block(ip, "connect", "连接太频繁");
            return false;
        }

        /// <summary>Refuses the address for BotGuardBlockMinutes (0: only this once).</summary>
        private static void Block(string ip, string kind, string reason)
        {
            if (Config.BotGuardBlockMinutes > 0) IpBlocks.Add(ip, DateTime.UtcNow.AddMinutes(Config.BotGuardBlockMinutes), reason);
            Note(kind, ip, reason);
        }

        /// <summary>Game thread: this connection was just added; false when its address has too many (it is told to leave).</summary>
        public static bool MayStay(SConnection con, int open)
        {
            int limit = Limit(Config.MaxConnectionsPerIP);
            if (limit == 0 || open <= limit || IsExempt(con.IPAddress)) return true;
            Note("connections", con.IPAddress, $"{open} > {limit}");
            con.SendDisconnect(new G.Disconnect { Reason = DisconnectReason.Kicked });
            return false;
        }

        /// <summary>A login with an unknown account or a wrong password. Too many: the address is refused for a while and its
        /// connections that are not playing are closed; people already in the game from there stay.</summary>
        public static void FailedLogin(SConnection con)
        {
            int limit = Limit(Config.MaxFailedLoginsPerIP);
            if (limit == 0 || IsExempt(con.IPAddress) || !TooMany("login", con.IPAddress, limit, TimeSpan.FromMinutes(10))) return;
            Block(con.IPAddress, "login", "登录失败太多");
            foreach (SConnection c in SEnvir.Connections.Where(c => c.IPAddress == con.IPAddress && c.Stage != GameStage.Game && c.Stage != GameStage.Observer).ToList())
                c.Disconnecting = true;
        }

        /// <summary>Whether <see cref="MayRegister"/> would let this one through now; counts nothing.</summary>
        public static bool RegistrationOpen(SConnection con, string device) => IsExempt(con.IPAddress)
            || !(device?.Length > MaxDeviceKey) && !(!string.IsNullOrEmpty(device) && UsedUp("register-device", device, Limit(Config.MaxNewAccountsPerDevicePerDay), TimeSpan.FromDays(1)))
            && !UsedUp("register-all", "", Limit(Config.MaxNewAccountsPerMinute), TimeSpan.FromMinutes(1));

        /// <summary>P9-17: wrong answers from one address in an hour; behind a tunnel everybody has one address, so only the connection counts there.</summary>
        public static bool TooManyWrongAnswers(string ip) => !IsExempt(ip) && UsedUp("human", ip, 10, TimeSpan.FromHours(1));
        public static void WrongAnswers(string ip) { if (!IsExempt(ip)) Count("human", ip); }

        /// <summary>Whether this registration may go on (the per-address daily limit is checked with the accounts themselves); counts it when so.</summary>
        public static bool MayRegister(SConnection con, string device)
        {
            if (IsExempt(con.IPAddress)) return true;
            if (device?.Length > MaxDeviceKey) return false; // the game's own keys are much shorter
            // Only a registration that goes through is counted: one refused for everybody must not use up a player's own share.
            int perDevice = string.IsNullOrEmpty(device) ? 0 : Limit(Config.MaxNewAccountsPerDevicePerDay), all = Limit(Config.MaxNewAccountsPerMinute);
            if (UsedUp("register-device", device, perDevice, TimeSpan.FromDays(1)))
            {
                Note("register-device", con.IPAddress, device);
                return false;
            }
            if (UsedUp("register-all", "", all, TimeSpan.FromMinutes(1)))
            {
                Note("register-all", con.IPAddress, "");
                return false;
            }
            if (perDevice > 0) Count("register-device", device);
            if (all > 0) Count("register-all", "");
            return true;
        }

        public static bool MayCreateCharacter(SConnection con)
        {
            if (IsExempt(con.IPAddress) || CommandLevels.Rank(con.Account) > GMLevel.None
                || !TooMany("character", con.IPAddress, Limit(Config.MaxNewCharactersPerIPPerHour), TimeSpan.FromHours(1))) return true;
            Note("character", con.IPAddress, con.Account.EMailAddress);
            return false;
        }

        /// <summary>Why this connection may not enter the game now (in its language), or null.</summary>
        public static string MayPlay(SConnection con)
        {
            if (IsExempt(con.IPAddress) || CommandLevels.Rank(con.Account) > GMLevel.None) return null;
            int perIp = Limit(Config.MaxOnlinePerIP), perDevice = Limit(Config.MaxOnlinePerDevice);
            if (perIp > 0 && SEnvir.Players.Count(p => p.Connection?.IPAddress == con.IPAddress) >= perIp)
            {
                Note("online", con.IPAddress, con.Account.EMailAddress);
                return string.Format(con.Language.TooManyOnlineIP, perIp);
            }
            string device = con.Account.LastSum;
            if (perDevice > 0 && !string.IsNullOrEmpty(device) && SEnvir.Players.Count(p => p.Character?.Account?.LastSum == device) >= perDevice)
            {
                Note("online-device", con.IPAddress, con.Account.EMailAddress);
                return string.Format(con.Language.TooManyOnlineDevice, perDevice);
            }
            return null;
        }

        /// <summary>False: this account talks too fast; it is muted for ChatFloodMuteMinutes.</summary>
        public static bool MayChat(SConnection con, AccountInfo account)
        {
            if (account == null || CommandLevels.Rank(account) > GMLevel.None) return true;
            int limit = Limit(Config.MaxChatPer10Seconds);
            if (limit > 0 && Config.BotGuardStrict) limit = Math.Max(limit, Math.Min(StrictChat, Config.MaxChatPer10Seconds));
            if (!TooMany("chat", account.Index.ToString(), limit, TimeSpan.FromSeconds(10))) return true;
            Note("chat", con.IPAddress, account.EMailAddress);
            HumanCheck.Suspect(account);
            if (Config.ChatFloodMuteMinutes > 0 && SEnvir.Now >= account.ChatBanExpiry)
            {
                account.ChatBanExpiry = SEnvir.Now.AddMinutes(Config.ChatFloodMuteMinutes);
                con.ReceiveChat(string.Format(con.Language.ChatFloodMuted, Config.ChatFloodMuteMinutes), MessageType.System);
            }
            return false;
        }
    }
}
