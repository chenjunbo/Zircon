using System.Globalization;

namespace Launcher
{
    /// <summary>
    /// The window's words in Chinese or English: the launcher's own choice (its language box, [Launcher] Language), else the
    /// game's (Zircon.ini), else the system's.
    /// </summary>
    static class Text
    {
        public static bool Zh { get; private set; } = CultureInfo.CurrentUICulture.Name.StartsWith("zh");

        public static void Choose(string clientFolder)
        {
            string language = Library.GameLanguage.Normalise(Config.Language) ?? Library.GameLanguage.Read(clientFolder);
            Zh = language != null ? language == Library.GameLanguage.Chinese : CultureInfo.CurrentUICulture.Name.StartsWith("zh");
        }

        public static void Set(bool chinese) => Zh = chinese;

        public static string Language => Zh ? "语言：" : "Language:";
        public static string LanguageSaved => Zh ? "语言已改，游戏下次启动也用中文" : "Language changed; the game uses English too from its next start";
        public static string LanguageNotSaved => Zh ? "语言已改，但游戏设置没写进去（游戏开着？）" : "Language changed, but the game's settings could not be written (is it running?)";
        public static string Title => Zh ? "Zircon 启动器" : "Zircon Launcher";
        public static string Status => Zh ? "状态：" : "Status:";
        public static string Download => Zh ? "下载：" : "Download:";
        public static string Speed => Zh ? "速度：" : "Speed:";
        public static string Start => Zh ? "开始游戏" : "Start Game";
        public static string Repair => Zh ? "修复" : "Repair";
        public static string Check => Zh ? "检查更新" : "Check for updates";
        public static string Notes => Zh ? "更新说明" : "Latest patch notes";
        public static string Idle => Zh ? "等待" : "Waiting";
        public static string Done => Zh ? "已是最新" : "Up to date";
        public static string Failed(int n) => Zh ? $"{n} 个文件更新失败（游戏可能正在运行），可以点「修复」重试" : $"{n} file(s) failed (is the game running?); try Repair";
        public static string Restart => Zh ? "启动器自己的文件已更新，正在重新启动…" : "The launcher was updated; starting it again…";
        public static string NoGame(string f) => Zh ? $"找不到游戏程序：{f}" : $"The game was not found: {f}";
        public static string Status_(string s) => Zh ? Translate(s) : s;
        public static string Packs => Zh ? "高清包：" : "HD packs:";
        public static string HdInterface => Zh ? "界面高清（约 1 GB）" : "Sharp interface (about 1 GB)";
        public static string HdWorld => Zh ? "人物、技能等高清（很大）" : "Sharp characters, skills... (large)";
        /// <summary>A ticked pack the server does not offer (yet): said, not counted as a failed file.</summary>
        public static string PacksNotOffered(System.Collections.Generic.IEnumerable<string> packs) =>
            (Zh ? "；这个服务器还没有：" : "; this server does not offer yet: ")
            + string.Join(Zh ? "、" : ", ", System.Linq.Enumerable.Select(packs, p => p == "hd-ui" ? HdInterface : p == "hd-world" ? HdWorld : p));
        public static string PacksChanged => Zh ? "高清包的选择改了：点「检查更新」下载或删除" : "HD packs changed: Check for updates to download or remove them";

        static string Translate(string s)
        {
            if (s.StartsWith("Downloading the patch list of ")) return "正在下载更新列表：" + s.Substring("Downloading the patch list of ".Length);
            if (s.StartsWith("Downloading the patch list")) return "正在下载更新列表";
            if (s.StartsWith("Checking files: ")) return "正在检查文件：" + s.Substring("Checking files: ".Length).Replace(" of ", " / ");
            if (s.StartsWith("Downloading ")) return "正在下载 " + s.Substring("Downloading ".Length);
            if (s == "Complete") return "完成";
            if (s.StartsWith("Complete, ")) return "完成，" + s.Substring("Complete, ".Length).Replace("file(s) failed", "个文件失败");
            if (s.StartsWith("The patch list could not be downloaded: ")) return "下载更新列表失败：" + s.Substring("The patch list could not be downloaded: ".Length);
            return s;
        }
    }
}
