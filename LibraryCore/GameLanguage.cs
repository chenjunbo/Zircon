using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Library
{
    /// <summary>
    /// The game's language as the client keeps it (Zircon.ini, [Graphics] Language = Chinese / English), read and written by
    /// the launcher so both speak the same language. The file keeps its encoding (the client writes UTF-16) and every other
    /// line; a client that has not written its file yet is left alone (it starts with the launcher's choice next time it is
    /// asked, see <see cref="Write"/>).
    /// </summary>
    public static class GameLanguage
    {
        public const string Chinese = "Chinese", English = "English";
        private const string Section = "Graphics", Key = "Language";

        public static string FilePath(string clientFolder) => Path.Combine(clientFolder, "Zircon.ini");

        /// <summary>Chinese or English as the game has it, null when there is no file or no such line.</summary>
        public static string Read(string clientFolder)
        {
            string path = FilePath(clientFolder);
            if (!File.Exists(path)) return null;
            try
            {
                string section = "";
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("[") && line.EndsWith("]")) { section = line[1..^1].Trim(); continue; }
                    if (!section.Equals(Section, StringComparison.OrdinalIgnoreCase)) continue;
                    int eq = line.IndexOf('=');
                    if (eq < 0 || !line[..eq].Trim().Equals(Key, StringComparison.OrdinalIgnoreCase)) continue;
                    return Normalise(line[(eq + 1)..].Trim());
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        /// <summary>Chinese or English for any spelling of them, null for anything else.</summary>
        public static string Normalise(string value) =>
            value == null ? null
            : value.Equals(Chinese, StringComparison.OrdinalIgnoreCase) || value.StartsWith("zh", StringComparison.OrdinalIgnoreCase) || value == "中文" ? Chinese
            : value.Equals(English, StringComparison.OrdinalIgnoreCase) || value.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? English
            : null;

        /// <summary>
        /// Sets the game's language in its file (the line replaced, added to [Graphics], or the section added), keeping its
        /// encoding. Creates the file when the client has none yet. False when it cannot be written (the game holding it).
        /// </summary>
        public static bool Write(string clientFolder, string language)
        {
            language = Normalise(language);
            if (language == null) return false;
            string path = FilePath(clientFolder);
            try
            {
                Encoding encoding = Encoding.Unicode;
                var lines = new List<string>();
                if (File.Exists(path))
                {
                    using (var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null) lines.Add(line);
                        encoding = reader.CurrentEncoding;
                    }
                }

                int sectionAt = -1, keyAt = -1;
                bool inSection = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    string line = lines[i].Trim();
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        inSection = line[1..^1].Trim().Equals(Section, StringComparison.OrdinalIgnoreCase);
                        if (inSection && sectionAt < 0) sectionAt = i;
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (inSection && keyAt < 0 && eq > 0 && line[..eq].Trim().Equals(Key, StringComparison.OrdinalIgnoreCase)) keyAt = i;
                }

                string entry = $"{Key}={language}";
                if (keyAt >= 0) lines[keyAt] = entry;
                else if (sectionAt >= 0) lines.Insert(sectionAt + 1, entry);
                else { lines.Add($"[{Section}]"); lines.Add(entry); }

                PathUtil.WriteSafely(path, file => File.WriteAllText(file, string.Join(Environment.NewLine, lines) + Environment.NewLine, encoding));
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
