// P4-7: checks of the macOS / Linux build's own code where it differs from Windows: Windows-style paths, the font
// stand-in, PNG decoding with SkiaSharp, the computed light texture, reading the game's .Zl libraries.
// Usage: PortableChecks [client folder]  (a folder holding Data\, run from it; default: the current folder).
// Windows:  dotnet run --project Tests/PortableChecks -- D:\code\ZirconTestData\client-latest
// Linux (Docker, see docs/ROADMAP_zh.md P4-7): publish -r linux-x64 --self-contained, mount the client's Data read-only.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using Library;
using Shared.Rendering;

int failed = 0, passed = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
    if (ok) passed++; else failed++;
}

if (args.Length > 0) Directory.SetCurrentDirectory(args[0]);
bool unix = Path.DirectorySeparatorChar == '/';
Console.WriteLine($"OS: {System.Runtime.InteropServices.RuntimeInformation.OSDescription}; folder {Directory.GetCurrentDirectory()}");

// Paths: Windows-style ones in the code reach the right file.
Check(PathUtil.Native(@".\Data\Interface.Zl") == (unix ? "./Data/Interface.Zl" : @".\Data\Interface.Zl"), "PathUtil.Native turns '\\' into the system's separator");
Check(PortablePath.Native(@".\Map\0.map") == PathUtil.Native(@".\Map\0.map"), "RenderingCore's PortablePath agrees");
Check(File.Exists(PathUtil.Native(@".\Data\Pallete.png")), "a Windows-style path finds Data/Pallete.png");
if (unix) Check(!File.Exists(@".\Data\Pallete.png"), "without it the Windows-style path is a different (missing) file on this system");

// Renderer: Direct3D only on Windows; elsewhere the default and a saved "DirectX 11" are Vulkan (MoltenVK on macOS).
string d3d = RenderingPipelineManager.NormalizePipelineId(RenderingPipelineIds.SilkDXD3D11);
Check(unix ? d3d == RenderingPipelineIds.SilkVulkan && RenderingPipelineManager.DefaultPipelineIdentifier == RenderingPipelineIds.SilkVulkan
           : d3d == RenderingPipelineIds.SilkDXD3D11 && RenderingPipelineManager.DefaultPipelineIdentifier == RenderingPipelineIds.SilkDXD3D11,
    $"renderer: \"DirectX 11\" becomes {d3d}, default {RenderingPipelineManager.DefaultPipelineIdentifier}");

// The client folder: the program's folder, or the folder holding Zircon.app (Finder starts apps in "/").
if (unix)
    Check(PatchUpdater.ClientFolderFor("/Users/player/Games/Zircon.app/Contents/MacOS/", null) == "/Users/player/Games/"
          && PatchUpdater.ClientFolderFor("/opt/zircon/", null) == "/opt/zircon/", "client folder: the folder holding Zircon.app, else the program's folder");
if (unix)
    Check(ConfigReader.ConfigBaseDirectory("/Users/player/Games/Zircon.app/Contents/MacOS/") == "/Users/player/Games/"
          && ConfigReader.AdjustPath(@".\Zircon.ini", typeof(ConfigReader).Assembly) == System.IO.Path.Combine(ConfigReader.ConfigBaseDirectory(AppContext.BaseDirectory), "Zircon.ini"),
        "Zircon.ini: next to Zircon.app, else in the program's folder");
string dbRoot = new MirDB.Session(MirDB.SessionMode.None, @".\Data\").Root;
Check(dbRoot == System.IO.Path.Combine(ConfigReader.ConfigBaseDirectory(AppContext.BaseDirectory), "Data") + System.IO.Path.DirectorySeparatorChar
      && (!unix || !dbRoot.Contains(".app/"))
      && (!AppContext.BaseDirectory.Contains(".app/") || System.IO.File.Exists(System.IO.Path.Combine(dbRoot, "System.db"))),
    $"the client database folder (.\\Data\\) is in the client folder ({dbRoot})");

// Font stand-in (on Windows the real System.Drawing.Font: same members).
using (Font font = new Font("Microsoft Sans Serif", 9F, FontStyle.Bold))
{
    Check(font.Name == "Microsoft Sans Serif" && font.Size == 9F && font.Bold && !font.Italic && font.Unit == GraphicsUnit.Point, "Font: name, size, style, unit");
    Check(Math.Abs(font.SizeInPoints - 9F) < 0.01F, "Font: size in points");
    using Font pixel = RenderingPipelineManager.CreatePixelFont(font, 2F);
    Check(pixel.Unit == GraphicsUnit.Pixel && Math.Abs(pixel.Size - 24F) < 0.01F && pixel.Bold, "CreatePixelFont: 9 pt at 2x = 24 px, style kept");
    using Font underline = new Font(font, FontStyle.Underline);
    Check(underline.Underline && !underline.Bold && underline.Size == 9F, "Font(prototype, style)");
}

// Palette: loaded through the Windows-style constant, decoded by SkiaSharp off Windows (GDI on Windows).
byte[] palette = ColourPaletteHelper.LoadPaletteData();
byte[] made = ColourPaletteHelper.CreatePaletteData();
Check(palette.Length == ColourPaletteHelper.PaletteWidth * ColourPaletteHelper.PaletteHeight * 4, "palette: 200x149 BGRA");
Check(!palette.SequenceEqual(made), "palette: read from Data/Pallete.png (not the built-in fallback)");
byte[] decoded = PortableImage.DecodeBgraFile(PathUtil.Native(@".\Data\Pallete.png"), out Size paletteSize);
Check(paletteSize == new Size(200, 149) && decoded.SequenceEqual(palette), "palette: the SkiaSharp decoding gives the same bytes as the game's loader");

// Light texture.
byte[] light = PortableImage.CreateLightData(1024, 768);
Check(light.Length == 1024 * 768 * 4 && light[(384 * 1024 + 512) * 4 + 3] >= 250 && light[3] == 0, "light texture: opaque at the centre, clear in the corner");

// The game's image libraries, opened by their Windows-style names.
int opened = 0, images = 0;
foreach (var pair in Libraries.LibraryList)
{
    string path = PathUtil.Native(@".\" + pair.Value);
    if (!File.Exists(path)) continue;
    using MirLibrary library = new MirLibrary(path);
    library.ReadLibrary();
    opened++;
    images += library.Images?.Count(x => x != null) ?? 0;
    if (opened >= 6) break;
}
Check(opened >= 3 && images > 0, $"libraries: {opened} opened by Windows-style names and read, {images} images indexed");

Console.WriteLine(failed == 0 ? $"Passed {passed} portable checks." : $"{failed} of {passed + failed} portable checks failed.");
return failed == 0 ? 0 : 1;
