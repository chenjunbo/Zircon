using System;
using System.IO;

namespace Library
{
    /// <summary>
    /// Paths written Windows-style (".\Map\" in Server.ini or in code) are literal file names on Linux / macOS, where only '/'
    /// separates folders. Native turns either separator into the one the running system uses ('/' also works on Windows).
    /// </summary>
    public static class PathUtil
    {
        public static string Native(string path)
        {
            if (string.IsNullOrEmpty(path) || Path.DirectorySeparatorChar == '\\') return path;
            return path.Replace('\\', '/');
        }
    }
}
