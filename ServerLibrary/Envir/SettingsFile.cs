using System.IO;

namespace Server.Envir
{
    /// <summary>Where a settings file beside Server.ini lives. In a container the program folder is thrown away with every
    /// update and only the linked folders are kept, so there it goes into Config (a link); elsewhere the server's own folder.</summary>
    public static class SettingsFile
    {
        public static string Locate(string name, string folder = null)
        {
            folder ??= Directory.GetCurrentDirectory();
            string plain = Path.Combine(folder, name);
            var config = new DirectoryInfo(Path.Combine(folder, "Config"));
            if (!config.Exists || config.LinkTarget == null) return plain;
            string kept = Path.Combine(config.FullName, name);
            try { if (!File.Exists(kept) && File.Exists(plain)) File.Copy(plain, kept); }
            catch (IOException) { return plain; }
            return kept;
        }
    }
}
