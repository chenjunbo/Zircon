using System;
using System.Diagnostics;
using System.IO;

namespace Client.Envir
{
    /// <summary>
    /// The Launcher beside the game (it updates the client from the patch): Launcher.exe on Windows, Launcher.app on macOS
    /// (next to Zircon.app), Launcher on Linux, all in the client folder (the current folder, see Program).
    /// </summary>
    public static class LauncherStart
    {
        public static string Find(string clientFolder = null)
        {
            string folder = clientFolder ?? Directory.GetCurrentDirectory();
            string[] names = OperatingSystem.IsWindows() ? new[] { "Launcher.exe" }
                : OperatingSystem.IsMacOS() ? new[] { "Launcher.app", "Launcher" }
                : new[] { "Launcher" };
            foreach (string name in names)
            {
                string path = Path.Combine(folder, name);
                if (name.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? Directory.Exists(path) : File.Exists(path)) return path;
            }
            return null;
        }

        /// <summary>The Launcher's arguments for the patch address the server gave (P2-16); empty when there is none or
        /// it is not an http(s) address.</summary>
        public static string Arguments(string patchBase)
        {
            if (string.IsNullOrWhiteSpace(patchBase) || !Uri.TryCreate(patchBase.Trim(), UriKind.Absolute, out Uri uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || patchBase.Contains('"')) return "";
            return $"--patch-base \"{patchBase.Trim()}\"";
        }

        /// <summary>Starts the Launcher, with the server's patch address when given; false when there is none or it does not start.</summary>
        public static bool Start(string patchBase = null)
        {
            string path = Find();
            string arguments = Arguments(patchBase);
            if (path == null) { ClientLog.Write("Launcher not found in " + Directory.GetCurrentDirectory()); return false; }
            try
            {
                var info = path.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                    ? new ProcessStartInfo("open", $"-n \"{path}\"" + (arguments.Length > 0 ? " --args " + arguments : "")) { UseShellExecute = false }
                    : new ProcessStartInfo(path, arguments) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) };
                Process.Start(info);
                ClientLog.Write("Launcher started: " + path + (arguments.Length > 0 ? " " + arguments : ""));
                return true;
            }
            catch (Exception ex)
            {
                ClientLog.Write("Launcher did not start: " + ex.Message);
                return false;
            }
        }
    }
}
