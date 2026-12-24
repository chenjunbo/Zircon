using System;
using System.IO;
using Library;

namespace Launcher
{
    /// <summary>
    /// Logs/Launcher-yyyy-MM-dd.log in the client folder (beside Launcher.app on macOS): start, update results and errors,
    /// so a launcher that closes at once on another computer can still say why.
    /// </summary>
    static class LauncherLog
    {
        private static readonly object Lock = new();

        public static string Folder { get; set; } = Path.Combine(ConfigReader.ConfigBaseDirectory(AppContext.BaseDirectory), "Logs");

        public static void Write(string text)
        {
            try
            {
                lock (Lock)
                {
                    Directory.CreateDirectory(Folder);
                    File.AppendAllText(Path.Combine(Folder, $"Launcher-{DateTime.Now:yyyy-MM-dd}.log"), $"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");
                }
            }
            catch (Exception) { }
        }
    }
}
