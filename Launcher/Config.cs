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

        [ConfigSection("Launcher")]
        /// <summary>The game started by "Start game", in the launcher's folder. Empty: Zircon.exe on Windows, Zircon elsewhere.</summary>
        public static string ClientFileName { get; set; } = "";
        /// <summary>Shown as the patch notes link; empty hides it.</summary>
        public static string PatchNotesUrl { get; set; } = "https://www.zirconserver.com";
        /// <summary>Check for updates as soon as the window opens.</summary>
        public static bool CheckOnStart { get; set; } = true;
    }
}
