using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Client.Envir
{
    /// <summary>
    /// The client's own log (2026-12-24, asked for while finding why a Mac client did not reach the server):
    /// Logs/Client-yyyy-MM-dd.log in the client folder (next to Zircon.app on macOS). Start-up, renderer, each
    /// attempt to reach the server and why it failed, the handshake, loading the game data, disconnects and errors.
    /// Writing never throws; repeated lines (the same failure every 5 seconds) are written once a minute.
    /// </summary>
    public static class ClientLog
    {
        private static readonly object Gate = new object();
        private static string _lastLine;
        private static DateTime _lastTime;
        private static int _repeats;

        public static string Folder => Path.Combine(Directory.GetCurrentDirectory(), "Logs");
        public static string CurrentFile => Path.Combine(Folder, $"Client-{DateTime.Now:yyyy-MM-dd}.log");

        public static void Write(string text)
        {
            try
            {
                lock (Gate)
                {
                    DateTime now = DateTime.Now;
                    if (text == _lastLine && now - _lastTime < TimeSpan.FromMinutes(1)) { _repeats++; return; }
                    Directory.CreateDirectory(Folder);
                    string prefix = _repeats > 0 ? $"{now:HH:mm:ss.fff} (previous line {_repeats} more times){Environment.NewLine}" : "";
                    File.AppendAllText(CurrentFile, $"{prefix}{now:HH:mm:ss.fff} {text}{Environment.NewLine}");
                    _lastLine = text; _lastTime = now; _repeats = 0;
                }
            }
            catch { }
        }

        public static void Started()
        {
            Write("==== Client started ====");
            Write($"Version {typeof(ClientLog).Assembly.GetName().Version}, {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}, .NET {Environment.Version}");
            Write($"Program folder: {AppContext.BaseDirectory}");
            Write($"Client folder: {Directory.GetCurrentDirectory()}");
            string db = Library.PathUtil.Native(@".\Data\System.db");
            Write($"Data/System.db: {(File.Exists(db) ? new FileInfo(db).Length + " bytes" : "missing")}; Zircon.ini: {(File.Exists("Zircon.ini") ? "found" : "missing")}");
            Write($"Server: {(Config.UseNetworkConfig ? Config.IPAddress + ":" + Config.Port : Config.DefaultIPAddress + ":" + Config.DefaultPort + " (default)")}; language {Config.Language}");
        }
    }
}
