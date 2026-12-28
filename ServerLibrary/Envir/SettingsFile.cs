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
            // Files of a version before this one: beside the program, or (program run from data/app) in the image's own folder,
            // which holds the data folder the link points to.
            string image = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(config.LinkTarget, folder).TrimEnd(Path.DirectorySeparatorChar)));
            try
            {
                foreach (string old in new[] { plain, image == null ? null : Path.Combine(image, name) })
                    if (!File.Exists(kept) && old != null && File.Exists(old)) File.Copy(old, kept);
            }
            catch (IOException) { return plain; }
            return kept;
        }
    }
}
