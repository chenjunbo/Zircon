// P4-7: checks of the macOS / Linux build's own code where it differs from Windows: Windows-style paths, the font
// stand-in, PNG decoding with SkiaSharp, the computed light texture, reading the game's .Zl libraries.
// Usage: PortableChecks [client folder]  (a folder holding Data\, run from it; default: the current folder).
// Windows:  dotnet run --project Tests/PortableChecks -- D:\code\ZirconTestData\client-latest
// Linux (Docker, see docs/ROADMAP_zh.md P4-7): publish -r linux-x64 --self-contained, mount the client's Data read-only.
using System;
using System.Collections.Generic;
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

// P5-14: Chinese names of the game's content, for every row of the client's (official) game data.
{
    var tables = GameText.ChineseTables;
    Check(tables[GameText.Items].Count >= 1000 && tables[GameText.Magics].Count >= 150 && tables[GameText.Monsters].Count >= 250 && tables[GameText.Stats].Count >= 100,
        $"Chinese names: {tables[GameText.Items].Count} items, {tables[GameText.Magics].Count} skills, {tables[GameText.Monsters].Count} monsters, {tables[GameText.Stats].Count} stat titles built in");
    string dataDb = PathUtil.Native(@".\Data\System.db");
    if (File.Exists(dataDb))
    {
        string copy = Path.Combine(Path.GetTempPath(), "zircon-gametext-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        File.Copy(dataDb, Path.Combine(copy, "System.db"));
        var session = new MirDB.Session(MirDB.SessionMode.Users, copy + Path.DirectorySeparatorChar) { BackUp = false };
        session.Initialize(typeof(Library.SystemModels.ItemInfo).Assembly);
        List<string> Missing<T>(string table, Func<T, string> name) where T : MirDB.DBObject, new() =>
            session.GetCollection<T>().Binding.Select(name).Where(n => !string.IsNullOrWhiteSpace(n) && !n.Any(c => c >= 0x4E00 && c <= 0x9FFF) /* added in Chinese by the owner */ && GameText.ChineseName(table, n) == null).Distinct().ToList();
        var mItems = Missing<Library.SystemModels.ItemInfo>(GameText.Items, x => x.ItemName);
        var mMagic = Missing<Library.SystemModels.MagicInfo>(GameText.Magics, x => x.Name);
        var mMon = Missing<Library.SystemModels.MonsterInfo>(GameText.Monsters, x => x.MonsterName);
        var mMap = Missing<Library.SystemModels.MapInfo>(GameText.Maps, x => x.Description);
        var mQuest = Missing<Library.SystemModels.QuestInfo>(GameText.Quests, x => x.QuestName);
        var mNpc = Missing<Library.SystemModels.NPCInfo>(GameText.NPCs, x => x.NPCName);
        var mDesc = Missing<Library.SystemModels.ItemInfo>(GameText.ItemDescriptions, x => x.Description).Concat(Missing<Library.SystemModels.MagicInfo>(GameText.MagicDescriptions, x => x.Description)).ToList();
        var mPages = Missing<Library.SystemModels.NPCPage>(GameText.NPCPages, x => x.Say);
        var mQuestText = Missing<Library.SystemModels.QuestInfo>(GameText.QuestTexts, x => x.AcceptText).Concat(Missing<Library.SystemModels.QuestInfo>(GameText.QuestTexts, x => x.CompletedText)).ToList();
        mDesc = mDesc.Concat(mPages).Concat(mQuestText).ToList();
        var all = mItems.Concat(mMagic).Concat(mMon).Concat(mMap).Concat(mQuest).Concat(mNpc).Concat(mDesc).ToList();
        Check(all.Count == 0, $"every item, skill, monster, map, quest, NPC, description, NPC dialog page and quest text of the client's game data has Chinese ({session.GetCollection<Library.SystemModels.ItemInfo>().Binding.Count} items){(all.Count == 0 ? "" : "; missing: " + string.Join(", ", all.Take(10)))}");
        Directory.Delete(copy, true);
    }
    else Console.WriteLine("  skip: no Data/System.db here for the Chinese name check");

    var dc = new Stats { [Stat.MinDC] = 2, [Stat.MaxDC] = 5 };
    GameText.Chinese = false;
    string en = dc.GetDisplay(Stat.MaxDC);
    GameText.Chinese = true;
    string zh = dc.GetDisplay(Stat.MaxDC);
    string zhSpell = new Stats { [Stat.MinMC] = 1, [Stat.MaxMC] = 3, [Stat.MinSC] = 1, [Stat.MaxSC] = 3 }.GetDisplay(Stat.MaxSC);
    GameText.Chinese = false;
    Check(en == "DC: 2-5" && zh == "攻击: 2-5" && zhSpell != null && zhSpell.StartsWith("魔法/道术"), $"stat titles follow the language: \"{en}\" / \"{zh}\" / \"{zhSpell}\"");
    Check(GameText.Show(GameText.Items, "Bronze Sword") == "Bronze Sword" && GameText.ChineseName(GameText.Items, "Bronze Sword") == "青铜剑"
          && GameText.ChineseName(GameText.Items, "No Such Item") == null, "names: English while off, Chinese looked up by the English name, unknown names left alone");
}

// Tooltip line breaking (2026-12-25): Chinese descriptions have no spaces and stayed one long line (the tooltip filled the screen).
{
    static string OldBreak(string input, int max)
    {
        string result = ""; int len = 0;
        foreach (string word in input.Split(' '))
        {
            if (len + word.Length + 1 <= max) { result += word + " "; len += word.Length + 1; }
            else { result += "\n" + word + " "; len = word.Length + 1; }
        }
        return result.Trim();
    }
    string[] english =
    {
        "Strikes the target with a powerful blow that deals extra damage and has a chance to stun the enemy for a short time.",
        "Short text.", "A verylongwordwithoutanyspacesthatisfarlongerthanthelimitofthisline and more", "",
    };
    static string Lines(string s) => string.Join("\n", s.Split('\n').Select(l => l.TrimEnd())); // the old one left a space before each break
    bool same = english.All(t => Lines(Functions.BreakStringIntoLines(t, 45)) == Lines(OldBreak(t, 45)));
    Check(same, "English descriptions break into the same lines as before (trailing spaces aside)");

    GameText.Chinese = true;
    string desc = GameText.Show(GameText.MagicDescriptions, "Swordsmanship") ?? "";
    var zhDescs = new[] { desc, "对目标造成强力一击，造成额外伤害，并有几率使敌人短时间内陷入眩晕状态。持续时间随技能等级提升而增加，冷却时间减少。" }
        .Where(s => s.Length > 30).ToList();
    GameText.Chinese = false;
    static int W(string s) => s.Sum(c => c >= 0x2E80 && c <= 0x9FFF || c >= 0xFF00 && c <= 0xFFEF || c >= 0x3000 && c <= 0x303F ? 2 : 1);
    bool ok = zhDescs.Count > 0 && zhDescs.All(d =>
    {
        string[] lines = Functions.BreakStringIntoLines(d, 45).Split('\n');
        return lines.Length > 1 && lines.All(l => W(l) <= 46) && lines.Skip(1).All(l => l.Length > 0 && "，。、；：！？）".IndexOf(l[0]) < 0)
               && string.Concat(lines) == d.Replace(" ", "") || string.Join("", lines).Replace(" ", "") == d.Replace(" ", "");
    });
    Check(ok, $"Chinese descriptions break between characters into lines about as wide as English ones, punctuation never starts a line: {Functions.BreakStringIntoLines(zhDescs.FirstOrDefault() ?? "", 45).Replace("\n", " | ")}");
}

Console.WriteLine(failed == 0 ? $"Passed {passed} portable checks." : $"{failed} of {passed + failed} portable checks failed.");
return failed == 0 ? 0 : 1;
