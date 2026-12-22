using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Server.WebAdmin
{
    public enum AdminRole
    {
        /// <summary>Logged in with [System] MasterPassword.</summary>
        Master,
        /// <summary>Logged in with an account that has AccountInfo.Admin.</summary>
        Admin,
    }

    public sealed class AdminSession
    {
        public string Token { get; init; }
        public AdminRole Role { get; init; }
        /// <summary>Account e-mail for <see cref="AdminRole.Admin"/>, null for master logins.</summary>
        public string Account { get; init; }
        public DateTime ExpiresUtc { get; init; }
        public string RemoteAddress { get; init; }
    }

    /// <summary>
    /// Opaque, server-side admin sessions. Tokens are random 256-bit values held only in memory:
    /// logout and refresh revoke immediately, and a server restart signs everyone out.
    /// </summary>
    public sealed class AdminSessionStore
    {
        private readonly ConcurrentDictionary<string, AdminSession> _sessions = new ConcurrentDictionary<string, AdminSession>(StringComparer.Ordinal);
        private readonly Func<DateTime> _utcNow;

        public AdminSessionStore(Func<DateTime> utcNow = null)
        {
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public AdminSession Create(AdminRole role, string account, string remoteAddress, TimeSpan lifetime)
        {
            RemoveExpired();

            var session = new AdminSession
            {
                Token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
                Role = role,
                Account = account,
                RemoteAddress = remoteAddress,
                ExpiresUtc = _utcNow() + lifetime,
            };

            _sessions[session.Token] = session;
            return session;
        }

        public AdminSession Find(string token)
        {
            if (string.IsNullOrEmpty(token) || !_sessions.TryGetValue(token, out AdminSession session)) return null;

            if (session.ExpiresUtc > _utcNow()) return session;

            _sessions.TryRemove(token, out _);
            return null;
        }

        public bool Revoke(string token) => token != null && _sessions.TryRemove(token, out _);

        /// <summary>Signs out every session of an account (e.g. after it loses Admin).</summary>
        public void RevokeAccount(string account)
        {
            foreach (var pair in _sessions)
                if (string.Equals(pair.Value.Account, account, StringComparison.OrdinalIgnoreCase))
                    _sessions.TryRemove(pair.Key, out _);
        }

        /// <summary>Signs out every session of a role except <paramref name="keepToken"/> (e.g. after the master password changed).</summary>
        public void RevokeRole(AdminRole role, string keepToken = null)
        {
            foreach (var pair in _sessions)
                if (pair.Value.Role == role && pair.Key != keepToken)
                    _sessions.TryRemove(pair.Key, out _);
        }

        private void RemoveExpired()
        {
            DateTime now = _utcNow();
            foreach (var pair in _sessions)
                if (pair.Value.ExpiresUtc <= now)
                    _sessions.TryRemove(pair.Key, out _);
        }
    }

    /// <summary>
    /// Counts failed logins per (remote address, login name). Once the limit is reached the pair is locked
    /// for the lockout time, even for a correct password, so guessing cannot continue.
    /// </summary>
    public sealed class LoginThrottle
    {
        private sealed class Entry
        {
            public int Failures;
            public DateTime WindowStartUtc;
            public DateTime LockedUntilUtc;
        }

        private readonly ConcurrentDictionary<string, Entry> _entries = new ConcurrentDictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private readonly Func<DateTime> _utcNow;

        public LoginThrottle(Func<DateTime> utcNow = null)
        {
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        private static string Key(string remoteAddress, string login) => $"{remoteAddress}|{login}";

        /// <returns>Time left on the lockout, or null when attempts are allowed.</returns>
        public TimeSpan? LockedFor(string remoteAddress, string login)
        {
            if (!_entries.TryGetValue(Key(remoteAddress, login), out Entry entry)) return null;

            lock (entry)
            {
                TimeSpan left = entry.LockedUntilUtc - _utcNow();
                return left > TimeSpan.Zero ? left : null;
            }
        }

        public void RecordFailure(string remoteAddress, string login, int maxFailures, TimeSpan lockout)
        {
            DateTime now = _utcNow();
            Entry entry = _entries.GetOrAdd(Key(remoteAddress, login), _ => new Entry { WindowStartUtc = now });

            lock (entry)
            {
                if (now - entry.WindowStartUtc > lockout)
                {
                    entry.Failures = 0;
                    entry.WindowStartUtc = now;
                }

                if (++entry.Failures >= Math.Max(1, maxFailures))
                {
                    entry.LockedUntilUtc = now + lockout;
                    entry.Failures = 0;
                    entry.WindowStartUtc = now;
                }
            }
        }

        public void RecordSuccess(string remoteAddress, string login) => _entries.TryRemove(Key(remoteAddress, login), out _);
    }
}
