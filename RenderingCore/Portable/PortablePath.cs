using System.IO;

namespace Shared.Rendering
{
    /// <summary>
    /// P4-7: the game writes paths Windows-style (".\Data\Interface.Zl"); on macOS / Linux '\' is part of a file name,
    /// so turn it into the system's separator (Library.PathUtil.Native does the same; RenderingCore does not reference it).
    /// </summary>
    public static class PortablePath
    {
        public static string Native(string path) =>
            string.IsNullOrEmpty(path) || Path.DirectorySeparatorChar == '\\' ? path : path.Replace('\\', '/');
    }
}
