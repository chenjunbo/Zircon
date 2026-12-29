using Client.Envir;
using Library;
using System;
using System.IO;

namespace Client.Platform
{
    /// <summary>Phase 10: what the phones' first screen does with the addresses typed in (Android and iOS share it).</summary>
    public static class PhoneStart
    {
        public const int DefaultPort = 7000, DefaultPatchPort = 7100;

        /// <summary>host or host:port (default 7000); false when it is neither.</summary>
        public static bool ParseServer(string text, out string host, out int port)
        {
            host = (text ?? "").Trim(); port = DefaultPort;
            int colon = host.LastIndexOf(':');
            if (colon > 0 && host.IndexOf(':') == colon)
            {
                if (!int.TryParse(host.AsSpan(colon + 1), out port) || port is < 1 or > 65535) return false;
                host = host.Substring(0, colon);
            }
            return host.Length > 0 && Uri.CheckHostName(host) != UriHostNameType.Unknown;
        }

        /// <summary>The patch site for <paramref name="platform"/> (android, ios): the address typed in, or the server's port 7100. null: neither is good.</summary>
        public static string PatchSite(string typed, string server, string platform)
        {
            string site = (typed ?? "").Trim();
            if (site.Length == 0) site = ParseServer(server, out string host, out _) ? $"http://{host}:{DefaultPatchPort}/patch/" : "";
            if (!Uri.TryCreate(site, UriKind.Absolute, out Uri uri) || uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
            if (!site.EndsWith("/")) site += "/";
            return site.EndsWith("/" + platform + "/") ? site : site + platform + "/";
        }

        public static bool HasData(string folder) => File.Exists(Path.Combine(folder, "Data", "System.db"));

        /// <summary>Whether <paramref name="file"/> exists and holds something else than <paramref name="other"/>.</summary>
        public static bool Differs(string file, string other)
        {
            if (!File.Exists(file) || !File.Exists(other)) return false;
            if (new FileInfo(file).Length != new FileInfo(other).Length) return true;
            using FileStream a = File.OpenRead(file), b = File.OpenRead(other);
            return !System.Security.Cryptography.SHA256.HashData(a).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(b));
        }

        /// <summary>Writes the server into Zircon.ini, which the game reads; the player's other settings stay. false: not an address.</summary>
        public static bool SaveServer(string server, string folder, bool chinese)
        {
            if (!ParseServer(server, out string host, out int port)) return false;
            bool first = !File.Exists(Path.Combine(folder, "Zircon.ini"));
            ConfigReader.Load(typeof(Config).Assembly);
            if (first)
            {
                Config.SoundInBackground = false; // no battle noise from a pocket
                Config.VSync = true; // as many frames as the screen shows: more only warms the phone
                Config.ExtendedLogin = true; // the first screens in the screen's shape too
                if (chinese) Config.Language = "Chinese";
            }
            Config.UseNetworkConfig = true;
            Config.IPAddress = host;
            Config.Port = port;
            ConfigReader.Save(typeof(Config).Assembly);
            return true;
        }
    }
}
