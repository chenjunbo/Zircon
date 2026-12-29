using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Server.DBModels;
using Server.Envir.Commands;
using Server.Models;
using C = Library.Network.ClientPackets;
using G = Library.Network.GeneralPackets;
using S = Library.Network.ServerPackets;

namespace Server.Envir
{
    /// <summary>
    /// P9-17: a picture with five bent digits that a person can read and a simple program cannot. Asked before an account is
    /// made (HumanCheckRegister) and of suspicious players in the game (HumanCheckInGame, or anyone picked on the web).
    /// Nobody gets past it by changing address, which is what the limits in <see cref="BotGuard"/> go by. Both are off by
    /// default: a client older than this does not show the picture and so never answers. Game thread only.
    /// </summary>
    public static class HumanCheck
    {
        public const int Digits = 5, Tries = 3, Pictures = 8, Width = 160, Height = 56;
        /// <summary>For one connection as long as it lasts, however often it starts again: then it is closed.</summary>
        public const int RegisterPictures = 16, RegisterFails = 3;

        /// <summary>The question a connection has to answer now.</summary>
        public sealed class Question
        {
            public string Code;
            public DateTime Until;
            public int TriesLeft = Tries, PicturesLeft = Pictures;
            /// <summary>The registration that waits for the answer; null: a player in the game.</summary>
            public C.NewAccount Registration;
        }

        private static readonly Dictionary<int, DateTime> Passed = new(); // by account
        private static readonly Dictionary<int, bool> Owing = new(); // asked and not answered: asked again at the next log-in; true: picked on the web
        private static DateTime _next, _nextLook;

        private static bool Listed(string ip) => (Config.BotGuardExemptIPs ?? "").Split(new[] { ' ', ',', ';', '，', '；' }, StringSplitOptions.RemoveEmptyEntries).Contains(ip);

        /// <summary>True: this registration waits until the picture is answered, and then goes on by itself.</summary>
        public static bool Holds(SConnection con, C.NewAccount p)
        {
            // Players behind a tunnel all look local, and this check does not count by address: the server's own address is asked too.
            if (!Config.HumanCheckRegister || Listed(con.IPAddress)) return false;
            if (con.HumanPassed) { con.HumanPassed = false; return false; } // good for one account
            if (!BotGuard.RegistrationOpen(con, p.CheckSum)) return false; // refused anyway: no picture for nothing
            if (BotGuard.TooManyWrongAnswers(con.IPAddress))
            {
                con.Human = null;
                con.Enqueue(new S.ZZZZZZZZHumanCheck { State = S.HumanCheckState.Failed, Registering = true, Picture = Array.Empty<byte>() });
                BotGuard.Note("human-register", con.IPAddress, p.EMailAddress);
                return true;
            }
            Ask(con, p);
            return true;
        }

        /// <summary>Asks a player in the game; false when they are a GM or are being asked already.</summary>
        public static bool Ask(PlayerObject player, bool picked = false)
        {
            SConnection con = player?.Connection;
            if (con?.Account == null || con.Stage != GameStage.Game || con.Human != null || CommandLevels.Rank(con.Account) > GMLevel.None) return false;
            Owing[con.Account.Index] = picked || Owing.GetValueOrDefault(con.Account.Index);
            Ask(con, null);
            return true;
        }

        /// <summary>Lets a player off (one with an old client, say) as if the answer had been right; false: nothing was asked.</summary>
        public static bool Excuse(AccountInfo account)
        {
            if (account == null || !Owing.Remove(account.Index)) return false;
            Passed[account.Index] = SEnvir.Now;
            if (account.Connection is { Human.Registration: null } con)
            {
                Send(con, S.HumanCheckState.Passed);
                con.Human = null;
            }
            return true;
        }

        /// <summary>This player did something a program would: asked soon, when the check is on.</summary>
        public static void Suspect(AccountInfo account)
        {
            if (Config.HumanCheckInGame && account != null) Owing.TryAdd(account.Index, false);
        }

        private static void Ask(SConnection con, C.NewAccount registration)
        {
            // Sending the registration again and again must not give endless pictures to try.
            int pictures = con.Human is { Registration: not null } open ? open.PicturesLeft : Pictures;
            con.Human = new Question { PicturesLeft = pictures, Registration = registration, Until = SEnvir.Now.AddSeconds(Math.Clamp(Config.HumanCheckSeconds, 30, 3600)) };
            if (pictures > 0) NewPicture(con); else Fail(con, "too many pictures");
        }

        private static void NewPicture(SConnection con)
        {
            Question q = con.Human;
            if (q.Registration != null && ++con.HumanPictures > RegisterPictures) { Fail(con, "too many pictures"); return; }
            q.PicturesLeft--;
            con.HumanNumber++;
            q.Code = string.Concat(Enumerable.Range(0, Digits).Select(_ => (char)('0' + RandomNumberGenerator.GetInt32(10))));
            Send(con, S.HumanCheckState.Ask, Draw(q.Code));
        }

        private static void Send(SConnection con, S.HumanCheckState state, byte[] picture = null) => con.Enqueue(new S.ZZZZZZZZHumanCheck
        {
            State = state, Picture = picture ?? Array.Empty<byte>(), Width = Width, Height = Height, Registering = con.Human?.Registration != null,
            Number = con.HumanNumber, PicturesLeft = con.Human?.PicturesLeft ?? 0,
            TriesLeft = con.Human?.TriesLeft ?? 0, Seconds = con.Human == null ? 0 : Math.Max(0, (int)(con.Human.Until - SEnvir.Now).TotalSeconds),
        });

        public static void Answer(SConnection con, C.ZZZZZZZZHumanAnswer p)
        {
            Question q = con.Human;
            if (q == null) return;
            if (p.Cancel)
            {
                if (q.Registration != null) con.Human = null; // the window was closed; in the game there is no way round it
                return;
            }
            if (p.Number != con.HumanNumber) return; // pressed twice: the picture it was about is gone
            string text = p.Answer?.Trim() ?? "";
            if (text.Length == 0) // another picture, please
            {
                if (q.PicturesLeft > 0) NewPicture(con);
                return;
            }
            if (text.Length <= 20 && new string(text.Select(c => c is >= '０' and <= '９' ? (char)(c - '０' + '0') : c).ToArray()) == q.Code)
            {
                Send(con, S.HumanCheckState.Passed);
                con.Human = null;
                if (q.Registration != null)
                {
                    con.HumanPassed = true;
                    SEnvir.NewAccount(q.Registration, con);
                }
                else if (con.Account != null)
                {
                    Owing.Remove(con.Account.Index);
                    Passed[con.Account.Index] = SEnvir.Now;
                    SEnvir.Log($"[Human Check] Passed: {con.Account.EMailAddress}, {con.IPAddress}");
                }
                return;
            }
            if (--q.TriesLeft <= 0) { Fail(con, "wrong"); return; }
            if (q.PicturesLeft <= 0) q.PicturesLeft = 1; // a wrong answer always gets a new one
            NewPicture(con);
        }

        private static void Fail(SConnection con, string why)
        {
            Question q = con.Human;
            Send(con, S.HumanCheckState.Failed);
            con.Human = null; // the connection itself closes later: this may run while its packets are read
            BotGuard.Note(q.Registration != null ? "human-register" : "human-game", con.IPAddress, $"{q.Registration?.EMailAddress ?? con.Account?.EMailAddress} ({why})");
            if (q.Registration != null)
            {
                BotGuard.WrongAnswers(con.IPAddress);
                if (++con.HumanFails < RegisterFails && con.HumanPictures < RegisterPictures) return;
            }
            var kick = new G.Disconnect { Reason = Library.DisconnectReason.Kicked };
            // In a fight the character stays as long as after any lost connection: failing must be no way out of it.
            if (con.Stage == GameStage.Game && SEnvir.Now < con.Player.CombatTime.AddSeconds(10)) con.TrySendDisconnect(kick);
            else con.SendDisconnect(kick);
        }

        /// <summary>From the game loop: runs out the time and looks for players to ask.</summary>
        public static void Tick()
        {
            if (SEnvir.Now < _next) return;
            _next = SEnvir.Now.AddSeconds(1);
            try { Look(); }
            catch (Exception ex) // never worth stopping the world for
            {
                _next = SEnvir.Now.AddMinutes(1);
                SEnvir.Log("[Human Check] " + ex);
            }
        }

        private static void Look()
        {
            foreach (SConnection con in SEnvir.Connections.Where(c => c.Human != null && SEnvir.Now > c.Human.Until).ToList())
                Fail(con, "no answer");

            if (SEnvir.Now < _nextLook) return;
            _nextLook = SEnvir.Now.AddSeconds(10);
            if (!Config.HumanCheckInGame && Owing.Count == 0) return;
            var players = SEnvir.Players.Where(p => p.Connection?.Account != null).ToList();
            var perDevice = players.Where(p => !string.IsNullOrEmpty(p.Connection.Account.LastSum)).GroupBy(p => p.Connection.Account.LastSum).ToDictionary(g => g.Key, g => g.Count());
            var perIp = players.GroupBy(p => p.Connection.IPAddress).ToDictionary(g => g.Key, g => g.Count());
            foreach (PlayerObject player in players)
            {
                if (player.Connection.InGameSince == default) { player.Connection.InGameSince = SEnvir.Now; continue; } // just in: asked at the next look
                if (player.Connection.Human != null || player.Connection.Disconnecting) continue;
                if (Due(player, perDevice, perIp)) Ask(player);
            }
        }

        private static bool Due(PlayerObject player, Dictionary<string, int> perDevice, Dictionary<string, int> perIp)
        {
            AccountInfo account = player.Connection.Account;
            string ip = player.Connection.IPAddress;
            if (Owing.TryGetValue(account.Index, out bool picked) && (picked || Config.HumanCheckInGame)) return true;
            if (!Config.HumanCheckInGame || Listed(ip)) return false;
            DateTime since = player.Connection.InGameSince, last = Passed.GetValueOrDefault(account.Index);
            if (Config.HumanCheckEveryMinutes > 0 && SEnvir.Now >= (last > since ? last : since).AddMinutes(Config.HumanCheckEveryMinutes)) return true;
            if (last != default && SEnvir.Now < last.AddHours(Math.Clamp(Config.HumanCheckValidHours, 1, 87600))) return false;
            if (Config.HumanCheckPlayersPerDevice > 0 && !string.IsNullOrEmpty(account.LastSum) && perDevice[account.LastSum] >= Config.HumanCheckPlayersPerDevice) return true;
            return Config.HumanCheckPlayersPerIP > 0 && perIp[ip] >= Config.HumanCheckPlayersPerIP && !BotGuard.IsExempt(ip); // behind a tunnel everybody has one address
        }

        // ---------- the picture ----------

        // Each digit as lines in a box of 1 by 1.
        private static readonly float[][][] Shapes =
        {
            new[] { new[] { .5f, 0, .15f, .15f, 0, .5f, .15f, .85f, .5f, 1, .85f, .85f, 1, .5f, .85f, .15f, .5f, 0 } },
            new[] { new[] { .15f, .25f, .55f, 0, .55f, 1 }, new[] { .15f, 1, .95f, 1 } },
            new[] { new[] { .05f, .25f, .2f, .05f, .5f, 0, .85f, .08f, .95f, .3f, .8f, .5f, 0, 1, 1, 1 } },
            new[] { new[] { .05f, .1f, .4f, 0, .85f, .08f, .9f, .3f, .7f, .45f, .4f, .48f }, new[] { .4f, .48f, .8f, .55f, 1, .75f, .8f, .95f, .4f, 1, 0, .88f } },
            new[] { new[] { .75f, 1, .75f, 0, 0, .7f, 1, .7f } },
            new[] { new[] { .95f, 0, .15f, 0, .08f, .45f, .5f, .38f, .9f, .5f, 1, .72f, .8f, .95f, .4f, 1, 0, .88f } },
            new[] { new[] { .85f, .05f, .4f, .1f, .08f, .4f, 0, .7f, .2f, .95f, .5f, 1, .85f, .92f, 1, .7f, .8f, .5f, .45f, .45f, .05f, .62f } },
            new[] { new[] { 0, 0, 1, 0, .4f, 1 } },
            new[] { new[] { .5f, .46f, .15f, .35f, .12f, .12f, .5f, 0, .88f, .12f, .85f, .35f, .5f, .46f, .1f, .6f, 0, .8f, .25f, .97f, .5f, 1, .75f, .97f, 1, .8f, .9f, .6f, .5f, .46f } },
            new[] { new[] { .15f, .95f, .6f, .9f, .92f, .6f, 1, .3f, .8f, .05f, .5f, 0, .15f, .08f, 0, .3f, .2f, .5f, .55f, .55f, .95f, .38f } },
        };

        /// <summary>One byte of brightness for each point, row by row: each digit turned, slanted, sized and moved a little, all of it bent in waves, with lines and specks over it.</summary>
        public static byte[] Draw(string code)
        {
            var random = new Random(RandomNumberGenerator.GetInt32(int.MaxValue));
            float R(double from, double to) => (float)(from + random.NextDouble() * (to - from));
            var strokes = new List<(float X1, float Y1, float X2, float Y2, float Thick, float Ink)>();
            float step = (Width - 24f) / code.Length;
            for (int i = 0; i < code.Length; i++)
            {
                float w = R(15, 20), h = R(27, 35), cx = 12 + step * (i + .5f) + R(-2.5, 2.5), cy = Height / 2f + R(-5, 5);
                float turn = R(-.32, .32), slant = R(-.22, .22), cos = MathF.Cos(turn), sin = MathF.Sin(turn), thick = R(1.4, 2.1), ink = R(.75, 1);
                (float, float) At(float x, float y)
                {
                    float px = (x - .5f) * w + (.5f - y) * h * slant, py = (y - .5f) * h;
                    return (cx + px * cos - py * sin, cy + px * sin + py * cos);
                }
                foreach (float[] line in Shapes[code[i] - '0'])
                    for (int k = 0; k + 3 < line.Length; k += 2)
                    {
                        var (x1, y1) = At(line[k], line[k + 1]);
                        var (x2, y2) = At(line[k + 2], line[k + 3]);
                        strokes.Add((x1, y1, x2, y2, thick, ink));
                    }
            }
            for (int i = 0; i < 4; i++) // thin lines across, as dark as the digits
            {
                float y = R(6, Height - 6), amp = R(4, 11), per = R(25, 60), at = R(0, 6), slope = R(-.12, .12), ink = R(.5, .85);
                float Y(float x) => y + (x - Width / 2f) * slope + amp * MathF.Sin(x / per * 3 + at);
                for (float x = 0; x < Width; x += 5) strokes.Add((x, Y(x), x + 5, Y(x + 5), R(.5, .8), ink));
            }

            float ax = R(1.2, 2.6), ay = R(1.2, 2.6), px1 = R(14, 26), px2 = R(18, 34), s1 = R(0, 6), s2 = R(0, 6), tone = R(196, 222), sway = R(8, 20), swayAt = R(0, 6);
            var picture = new byte[Width * Height];
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    float sx = x + ax * MathF.Sin(y / px1 * 3 + s1), sy = y + ay * MathF.Sin(x / px2 * 3 + s2), dark = 0;
                    foreach (var s in strokes)
                    {
                        float reach = s.Thick + 1;
                        if (sx < Math.Min(s.X1, s.X2) - reach || sx > Math.Max(s.X1, s.X2) + reach || sy < Math.Min(s.Y1, s.Y2) - reach || sy > Math.Max(s.Y1, s.Y2) + reach) continue;
                        float dx = s.X2 - s.X1, dy = s.Y2 - s.Y1, len = dx * dx + dy * dy;
                        float t = len == 0 ? 0 : Math.Clamp(((sx - s.X1) * dx + (sy - s.Y1) * dy) / len, 0, 1);
                        float ex = sx - s.X1 - t * dx, ey = sy - s.Y1 - t * dy;
                        dark = Math.Max(dark, Math.Clamp(s.Thick + .5f - MathF.Sqrt(ex * ex + ey * ey), 0, 1) * s.Ink);
                    }
                    float paper = tone + sway * MathF.Sin(x / 23f + swayAt) * MathF.Cos(y / 17f) + R(-16, 16);
                    if (random.Next(28) == 0) paper -= R(50, 120);
                    picture[y * Width + x] = (byte)Math.Clamp(paper * (1 - dark) + (45 + R(-14, 14)) * dark, 0, 255);
                }
            return picture;
        }
    }
}
