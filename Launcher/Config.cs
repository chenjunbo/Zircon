using System;
using Library;

namespace Launcher
{
    [ConfigPath(@"./Launcher.ini")]
    public static class Config
    {
        [ConfigSection("Patcher")]
        /// <summary>The patch site (PatchManager / ServerCore output), ending with '/'. A ServerCore serves it at /patch/.</summary>
        public static string Host { get; set; } = @"https://mirfiles.com/resources/mir3/zircon/patch/";
        public static bool UseLogin { get; set; }
        public static string Username { get; set; }
        public static string Password { get; set; }
        /// <summary>P4-8: the patch site for the macOS / Linux client (its files differ from Windows'); empty uses Host.</summary>
        public static string MacHost { get; set; } = "";
        public static string LinuxHost { get; set; } = "";

        /// <summary>The patch site for this system.</summary>
        public static string HostForThisSystem =>
            OperatingSystem.IsMacOS() && !string.IsNullOrWhiteSpace(MacHost) ? MacHost.Trim()
            : OperatingSystem.IsLinux() && !string.IsNullOrWhiteSpace(LinuxHost) ? LinuxHost.Trim()
            : Host;

        [ConfigSection("Launcher")]
        /// <summary>
        /// The game started by "Start game", in the client folder. Empty: Zircon.exe on Windows, Zircon.app on macOS when it
        /// is there (else Zircon), Zircon on Linux.
        /// </summary>
        public static string ClientFileName { get; set; } = "";
        /// <summary>
        /// The client folder the launcher updates. Empty: the launcher's folder, except inside a macOS app, where it is the
        /// folder that holds the .app (files are not written into an app bundle, which would break its signature).
        /// </summary>
        public static string ClientFolder { get; set; } = "";
        /// <summary>Shown as the patch notes link; empty hides it.</summary>
        public static string PatchNotesUrl { get; set; } = "https://www.zirconserver.com";
        /// <summary>Check for updates as soon as the window opens.</summary>
        public static bool CheckOnStart { get; set; } = true;
        /// <summary>The window's language (Chinese / English); empty follows the game's, then the system's.</summary>
        public static string Language { get; set; } = "";

        [ConfigSection("Packs")]
        /// <summary>P8-6 optional packs (the player ticks them in the window): the interface's HD art, the world's HD art.</summary>
        public static bool HdInterface { get; set; }
        public static bool HdWorld { get; set; }

        public static bool PackWanted(string pack) => pack switch { "hd-ui" => HdInterface, "hd-world" => HdWorld, _ => false };
    }
}
