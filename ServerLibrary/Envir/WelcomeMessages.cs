using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Server.Envir
{
    /// <summary>
    /// P2-10: extra welcome lines from <see cref="Config.WelcomeMessagesFile"/>, read again whenever the file or the setting changes.
    /// </summary>
    public static class WelcomeMessages
    {
        private static string _path;
        private static DateTime _written;
        private static long _length;
        private static IReadOnlyList<string> _lines = Array.Empty<string>();

        public static IReadOnlyList<string> Lines
        {
            get
            {
                string path = Config.WelcomeMessagesFile?.Trim();
                if (string.IsNullOrEmpty(path)) return Array.Empty<string>();

                try
                {
                    var file = new FileInfo(Library.PathUtil.Native(path));
                    if (!file.Exists) return Array.Empty<string>();

                    if (path != _path || file.LastWriteTimeUtc != _written || file.Length != _length)
                    {
                        _lines = File.ReadAllLines(file.FullName).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                        _path = path;
                        _written = file.LastWriteTimeUtc;
                        _length = file.Length;
                    }
                }
                catch (Exception ex)
                {
                    SEnvir.Log($"[Welcome] Cannot read {path}: {ex.Message}");
                    return Array.Empty<string>();
                }

                return _lines;
            }
        }
    }
}
