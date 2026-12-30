// // // T-PLAT (ROADMAP P4-1): the client's own input / text / timer types (Client/Platform) must behave exactly like the WinForms
// types they replaced, because key binds are saved as numbers and every control compares these values.
using System;
using System.Linq;
using System.Threading;
using Client.Platform;
using WF = System.Windows.Forms;

int checks = 0, failures = 0;
void Check(bool ok, string what)
{
    checks++;
    if (!ok) failures++;
    Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
}

bool SameEnum<TMine, TTheirs>() where TMine : struct, Enum where TTheirs : struct, Enum
{
    var theirs = Enum.GetNames<TTheirs>().ToDictionary(n => n, n => Convert.ToInt64(Enum.Parse<TTheirs>(n)));
    var mine = Enum.GetNames<TMine>().ToDictionary(n => n, n => Convert.ToInt64(Enum.Parse<TMine>(n)));
    bool same = theirs.Count == mine.Count && theirs.All(t => mine.TryGetValue(t.Key, out long v) && v == t.Value);
    if (!same)
        foreach (var t in theirs.Where(t => !mine.TryGetValue(t.Key, out long v) || v != t.Value)) Console.WriteLine($"         {typeof(TMine).Name}.{t.Key}: {t.Value}");
    return same;
}

Check(SameEnum<MirKeys, WF.Keys>(), "MirKeys has every WinForms key with the same value (saved key binds still match)");
Check(SameEnum<MirMouseButtons, WF.MouseButtons>(), "MirMouseButtons has the WinForms values");
Check(SameEnum<MirTextFormat, WF.TextFormatFlags>(), "MirTextFormat has the WinForms TextFormatFlags values");
Check(typeof(MirKeys).GetEnumUnderlyingType() == typeof(int), "MirKeys is stored as int, like Keys (the client database keeps the number)");

// Key events: every key with every modifier mix reads the same as WinForms.
bool keysOk = true;
foreach (WF.Keys code in Enum.GetValues<WF.Keys>().Where(k => (k & WF.Keys.Modifiers) == 0).Distinct())
    foreach (WF.Keys mods in new[] { WF.Keys.None, WF.Keys.Shift, WF.Keys.Control, WF.Keys.Alt, WF.Keys.Shift | WF.Keys.Control | WF.Keys.Alt })
    {
        var wf = new WF.KeyEventArgs(code | mods);
        var mir = WinFormsInput.ToMir(wf);
        if ((int)mir.KeyCode != (int)wf.KeyCode || (int)mir.KeyData != (int)wf.KeyData || (int)mir.Modifiers != (int)wf.Modifiers || mir.KeyValue != wf.KeyValue
            || mir.Shift != wf.Shift || mir.Control != wf.Control || mir.Alt != wf.Alt)
        { keysOk = false; Console.WriteLine($"         {code}|{mods}"); }
    }
Check(keysOk, "a converted key event has the same KeyCode, KeyData, Modifiers, KeyValue, Shift, Control and Alt for every key and modifier");

var down = new WF.KeyEventArgs(WF.Keys.A);
var mirDown = WinFormsInput.ToMir(down);
mirDown.SuppressKeyPress = true;
WinFormsInput.CopyBack(mirDown, down);
Check(mirDown.Handled && down.SuppressKeyPress && down.Handled, "SuppressKeyPress also sets Handled and is passed back to the WinForms event");

var press = new WF.KeyPressEventArgs('a');
var mirPress = WinFormsInput.ToMir(press);
mirPress.KeyChar = 'b'; mirPress.Handled = true;
WinFormsInput.CopyBack(mirPress, press);
Check(press.KeyChar == 'b' && press.Handled, "a key press handler can replace the character or swallow it, as before");

var handled = new WF.KeyEventArgs(WF.Keys.B) { Handled = true };
var handledPress = new WF.KeyPressEventArgs('x') { Handled = true };
Check(WinFormsInput.ToMir(handled).Handled && !WinFormsInput.ToMir(handled).SuppressKeyPress && WinFormsInput.ToMir(handledPress).Handled,
      "an event an earlier handler already handled stays handled after conversion");

var mouse = WinFormsInput.ToMir(new WF.MouseEventArgs(WF.MouseButtons.Right | WF.MouseButtons.Left, 2, 10, 20, -120));
Check(mouse.Button == (MirMouseButtons.Left | MirMouseButtons.Right) && mouse.Clicks == 2 && mouse.X == 10 && mouse.Y == 20 && mouse.Delta == -120 && mouse.Location == new System.Drawing.Point(10, 20),
      "a mouse event keeps buttons, clicks, position and wheel delta");

var preview = WinFormsInput.ToMir(new WF.PreviewKeyDownEventArgs(WF.Keys.Tab | WF.Keys.Shift));
Check(preview.KeyCode == MirKeys.Tab && preview.Shift && !preview.IsInputKey, "a preview key event reads Tab with Shift");

Check(MirText.ToWinForms(MirTextFormat.WordBreak | MirTextFormat.NoPrefix) == (WF.TextFormatFlags.WordBreak | WF.TextFormatFlags.NoPrefix), "text flags convert to the WinForms flags the drawing still uses");

foreach (MirCursor c in Enum.GetValues<MirCursor>())
    if (WinFormsInput.ToWinForms(c) == null) Check(false, $"cursor {c} has a WinForms cursor");
Check(WinFormsInput.ToWinForms(MirCursor.SizeNWSE) == WF.Cursors.SizeNWSE && WinFormsInput.ToWinForms(MirCursor.IBeam) == WF.Cursors.IBeam, "cursor shapes map to the WinForms cursors");

// The game-loop timer.
var timer = new UiTimer { Interval = 50 };
int ticks = 0;
timer.Tick += (_, _) => ticks++;
DateTime t0 = DateTime.UtcNow;
UiTimer.Process(t0.AddSeconds(1));
Check(ticks == 0 && !timer.Enabled, "a timer that is not started does not tick");
timer.Start();
UiTimer.Process(DateTime.UtcNow);
Check(ticks == 0 && timer.Enabled, "a started timer waits for its interval");
UiTimer.Process(DateTime.UtcNow.AddMilliseconds(60));
Check(ticks == 1, "it ticks once the interval has passed");
UiTimer.Process(DateTime.UtcNow.AddMilliseconds(70));
Check(ticks == 1, "and waits a full interval again");
var once = new UiTimer { Interval = 10 };
int onceTicks = 0;
once.Tick += (_, _) => { onceTicks++; once.Stop(); };
once.Start();
UiTimer.Process(DateTime.UtcNow.AddMilliseconds(20));
UiTimer.Process(DateTime.UtcNow.AddMilliseconds(40));
Check(onceTicks == 1 && !once.Enabled, "a timer stopped in its own Tick (as HorseTameDialog does) ticks once");
timer.Enabled = false;
UiTimer.Process(DateTime.UtcNow.AddSeconds(5));
Check(ticks == 1, "Enabled = false stops it");
timer.Dispose();

Check(PlatformServices.WheelDelta == WF.SystemInformation.MouseWheelScrollDelta, "the wheel step equals the Windows one");

// P4-5: the rendering code's own display type gives the same displays as WinForms' Screen.
var displays = Shared.Rendering.DisplayScreen.AllScreens;
var screens = WF.Screen.AllScreens;
Check(displays.Length == screens.Length && displays.Zip(screens).All(p => p.First.DeviceName == p.Second.DeviceName && p.First.Bounds == p.Second.Bounds && p.First.WorkingArea == p.Second.WorkingArea && p.First.Primary == p.Second.Primary),
    $"DisplayScreen lists the displays as WinForms does ({displays.Length}: {string.Join(", ", displays.Select(d => d.ToString()))})");
Check(Shared.Rendering.DisplayScreen.PrimaryScreen.DeviceName == WF.Screen.PrimaryScreen.DeviceName, "and the same primary display");
// P4-9: text is rasterised at the screen's pixels in full screen (the frame is stretched from the game size).
{
    float Scale(float w, bool fs, int cw, int ch, int gw, int gh) => Client.Platform.WindowScaling.TextScale(w, fs, new System.Drawing.Size(cw, ch), new System.Drawing.Size(gw, gh));
    Check(Scale(1.5F, false, 1536, 1152, 1024, 768) == 1.5F, "windowed: text scale is the window scale");
    Check(Math.Abs(Scale(1F, true, 2984, 1961, 1280, 1024) - 1961F / 1024F) < 0.001F, "full screen 2984x1961 over 1280x1024: text drawn at the smaller stretch (1.91, fits its box)");
    Check(Math.Abs(Scale(1F, true, 3840, 2160, 1920, 1080) - 2F) < 0.001F, "4K over 1920x1080: text drawn at 2x");
    Check(Scale(1F, true, 1024, 768, 1024, 768) == 1F && Scale(1F, true, 800, 600, 1024, 768) == 1F, "full screen at the game size or smaller: scale 1");
    Check(Scale(1F, true, 7680, 4320, 1024, 768) == Client.Platform.WindowScaling.MaxTextScale, "very large screens are capped at 4");
    float Phone(int cw, int ch, int gw, int gh, float ratio, bool fs = true) => Client.Platform.WindowScaling.TextScale(1F, fs, new System.Drawing.Size(cw, ch), new System.Drawing.Size(gw, gh), ratio);
    Check(Math.Abs(Phone(852, 393, 1665, 768, 3F) - 1.535F) < 0.01F && Phone(1440, 900, 1440, 900, 2F) == 2F && Phone(1024, 768, 1024, 768, 2F, false) == 2F && Phone(1280, 720, 1365, 768, 1F) == 1F,
        "text scale counts the pixels of a point: an iPhone's 852x393 points at 3x draw a 1665x768 game's text at 1.5, a Retina Mac as before");
    Check(Scale(1.25F, true, 0, 0, 1024, 768) == 1.25F, "no client size yet: the window scale");
}
// Decision 22: full screen uses a display mode shaped like the desktop, the one nearest the chosen game height.
{
    System.Drawing.Size S(int w, int h) => new System.Drawing.Size(w, h);
    var modes = new[] { S(1024, 768), S(1280, 1024), S(1920, 1280), S(2160, 1440), S(2880, 1920), S(1920, 1080) };
    System.Drawing.Size Match(System.Drawing.Size chosen, float scale) => Client.Platform.WindowScaling.MatchScreenAspect(chosen, S(2880, 1920), modes, scale);
    Check(Match(S(1280, 1024), 1F) == S(1920, 1280), "3:2 screen, 1280x1024 chosen, scale 1: the 3:2 mode nearest 1024 high (1920x1280)");
    Check(Match(S(1280, 1024), 1.5F) == S(1440, 960), "the same at 150%: game 1440x960 (display 2160x1440)");
    Check(Match(S(1920, 1280), 1F) == S(1920, 1280), "a size already shaped like the screen is kept");
    Check(Match(S(1024, 768), 2F) == S(1440, 960), "at 200%: modes under 1024x768 of game size are skipped (1440x960 = 2880x1920)");
    Check(Client.Platform.WindowScaling.MatchScreenAspect(S(1280, 1024), S(2880, 1920), new[] { S(1280, 1024), S(1920, 1080) }, 1F) == S(1280, 1024), "no mode of the screen's shape: the chosen size is kept");
    Check(Client.Platform.WindowScaling.MatchScreenAspect(S(1024, 768), S(1961, 1307), new[] { S(1961, 1307) }, 1.5F) == S(1024, 768), "a mode no game size reaches exactly at 150% (1961 wide) is skipped");
    Check(Client.Platform.WindowScaling.MatchScreenAspect(S(1024, 768), S(2985, 1990), new[] { S(2985, 1990) }, 1.5F) == S(1990, 1327), "odd sizes at 150% that do round back are used (1990x1327 -> 2985x1990)");
}
// Decision 22 on this machine (reads the display only): the desktop size and what 1280x1024 becomes in full screen.
{
    var desktop = Shared.Rendering.RenderingPipelineManager.GetSelectedDesktopSize();
    var modes = Shared.Rendering.RenderingPipelineManager.GetSelectedDisplayModes();
    var picked = Client.Platform.WindowScaling.MatchScreenAspect(new System.Drawing.Size(1280, 1024), desktop, modes, 1F);
    Check(!desktop.IsEmpty && modes.Contains(desktop), $"this display: desktop {desktop.Width}x{desktop.Height} is one of its {modes.Count} modes; 1280x1024 in full screen becomes {picked.Width}x{picked.Height}");
}
// P4-7: the portable image code (SkiaSharp / computed, used on macOS and Linux) gives what GDI gives on Windows.
{
    byte[] gdiLight = Shared.Rendering.LightGenerator.CreateLightData(1024, 768);
    byte[] portableLight = Shared.Rendering.PortableImage.CreateLightData(1024, 768);
    long sum = 0; int max = 0;
    // Compared as seen: colour times alpha, and alpha (the colour of a transparent pixel does not show).
    for (int i = 0; i < gdiLight.Length; i += 4)
        for (int c = 0; c < 4; c++)
        {
            int a = c == 3 ? gdiLight[i + 3] : gdiLight[i + c] * gdiLight[i + 3] / 255, b = c == 3 ? portableLight[i + 3] : portableLight[i + c] * portableLight[i + 3] / 255;
            int d = Math.Abs(a - b); sum += d; if (d > max) max = d;
        }
    double mean = sum / (double)gdiLight.Length;
    Check(portableLight.Length == gdiLight.Length && mean < 4 && max <= 32, $"light texture 1024x768: computed vs GDI as seen (premultiplied), mean difference {mean:0.00}, largest {max} (of 255)");
    Check(portableLight[(384 * 1024 + 512) * 4 + 3] >= 250 && portableLight[3] == 0, "light texture: opaque at the centre, clear in the corner");

    using var bmp = new System.Drawing.Bitmap(7, 5, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
    for (int y = 0; y < 5; y++) for (int x = 0; x < 7; x++) bmp.SetPixel(x, y, System.Drawing.Color.FromArgb((x * 37 + y * 11) % 256, x * 30, y * 50, (x + y) * 20));
    using var ms = new System.IO.MemoryStream();
    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
    byte[] decoded = Shared.Rendering.PortableImage.DecodeBgra(ms.ToArray(), out var decodedSize);
    bool same = decodedSize == new System.Drawing.Size(7, 5);
    for (int y = 0; same && y < 5; y++) for (int x = 0; x < 7; x++)
    {
        var c = bmp.GetPixel(x, y); int i = (y * 7 + x) * 4;
        if (decoded[i] != c.B || decoded[i + 1] != c.G || decoded[i + 2] != c.R || decoded[i + 3] != c.A) { same = false; break; }
    }
    Check(same, "PNG decoded with SkiaSharp: same size and the same BGRA bytes, not premultiplied, as GDI (7x5, partly transparent)");
}
// P4-9: Chinese interface with the built-in default font uses an installed Chinese font; a chosen font stays.
{
    string Pick(string f, string l, params string[] installed) => Client.Platform.DefaultFont.Pick(f, l, installed);
    Check(Pick("Microsoft Sans Serif", "Chinese", "Arial", "Microsoft YaHei", "SimSun") == "Microsoft YaHei", "Chinese + default font: Microsoft YaHei");
    Check(Pick("Microsoft Sans Serif", "English", "Microsoft YaHei") == "Microsoft Sans Serif", "English keeps the default font");
    Check(Pick("Tahoma", "Chinese", "Microsoft YaHei") == "Tahoma", "a font the player chose is kept");
    Check(Pick("Microsoft Sans Serif", "Chinese", "Arial") == "Microsoft Sans Serif", "no Chinese font installed: unchanged");
    Check(Client.Platform.DefaultFont.InstalledFamilies().Any(), "installed font families can be listed (SkiaSharp)");
}
// Wrong version (2026-12-25): the client offers the Launcher beside it (Launcher.exe on Windows, Launcher.app on macOS).
{
    string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zircon-launcher-" + Guid.NewGuid().ToString("N"));
    System.IO.Directory.CreateDirectory(dir);
    bool none = Client.Envir.LauncherStart.Find(dir) == null;
    string name = OperatingSystem.IsWindows() ? "Launcher.exe" : "Launcher";
    System.IO.File.WriteAllText(System.IO.Path.Combine(dir, name), "");
    if (OperatingSystem.IsMacOS()) System.IO.Directory.CreateDirectory(System.IO.Path.Combine(dir, "Launcher.app"));
    string found = Client.Envir.LauncherStart.Find(dir);
    Check(none && found != null && System.IO.Path.GetFileName(found) == (OperatingSystem.IsMacOS() ? "Launcher.app" : name),
          $"the Launcher beside the client is found ({System.IO.Path.GetFileName(found)}), none when it is missing");
    System.IO.Directory.Delete(dir, true);
    // P2-16: the server's patch address goes to the Launcher; anything else is not passed.
    Check(Client.Envir.LauncherStart.Arguments("https://cdn.example.com/patch/") == "--patch-base \"https://cdn.example.com/patch/\""
          && Client.Envir.LauncherStart.Arguments(null) == "" && Client.Envir.LauncherStart.Arguments("file:///etc/") == "" && Client.Envir.LauncherStart.Arguments("http://a/\" --x") == "",
          "the Launcher is started with the server's patch address (http(s) only, nothing that breaks the command line)");
}
// Chat channel button (2026-12-25): every channel has a Chinese name; English unchanged.
{
    var modes = Enum.GetValues<Client.Scenes.Views.ChatMode>();
    bool en = modes.All(m => Library.GameText.EnumText(m) == m.ToString());
    Library.GameText.Chinese = true;
    var zh = modes.Select(m => Library.GameText.EnumText(m)).ToList();
    Library.GameText.Chinese = false;
    Check(en && zh.All(z => z.Any(c => c >= 0x4E00 && c <= 0x9FFF)), $"chat channel names: English as before, Chinese for every channel ({string.Join("/", zh)})");
}
// Words of the enums players see (user 2026-12-29: an item's needed gender was English): Chinese for every value, flags together too.
{
    var shown = new[] { typeof(Library.RequiredGender), typeof(Library.MirGender), typeof(Library.MirClass), typeof(Library.RequiredClass), typeof(Library.Rarity), typeof(Library.ItemType),
        typeof(Library.RequiredType), typeof(Library.Element), typeof(Library.MagicSchool), typeof(Library.MagicProperty), typeof(Library.AttackMode), typeof(Library.PetMode), typeof(Library.OnlineState),
        typeof(Library.InstanceType), typeof(Library.DungeonFinderSort), typeof(Library.MarketPlaceSort), typeof(Library.MilestoneGrade), typeof(Library.QuestType), typeof(Library.RefineQuality), typeof(Client.UserModels.KeyBindAction) };
    static bool Han(string s) => s.Any(c => c >= 0x4E00 && c <= 0x9FFF) && !System.Text.RegularExpressions.Regex.IsMatch(s, "[a-z]{3}");
    string english = Library.GameText.EnumText(Library.RequiredGender.Female);
    Library.GameText.Chinese = true;
    var missing = shown.SelectMany(t => Enum.GetValues(t).Cast<Enum>().Select(v => (t.Name + "." + v, Library.GameText.EnumText(v)))).Where(x => !Han(x.Item2)).Select(x => x.Item1).Distinct().ToList();
    string flags = Library.GameText.EnumText(Library.RequiredClass.Warrior | Library.RequiredClass.Taoist), female = Library.GameText.EnumText(Library.RequiredGender.Female);
    Library.GameText.Chinese = false;
    Check(missing.Count == 0 && flags == "战士、道士" && female == "女" && english == "Female", $"enum words: Chinese for every value of {shown.Length} kinds ({english} -> {female}, {flags}{(missing.Count == 0 ? "" : "; missing " + string.Join(", ", missing))})");
}
// Interface text (2026-12-25): every English text has Chinese, and both use the same {0}-style placeholders
// (a missing one would throw in string.Format while playing).
{
    var en = new Client.Envir.Translations.EnglishMessages();
    var zh = new Client.Envir.Translations.ChineseMessages();
    var props = typeof(Client.Envir.Translations.StringMessages).GetProperties().Where(p => p.PropertyType == typeof(string) && p.CanRead).ToList();
    static string Holes(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s.Replace("{{", "").Replace("}}", ""), @"\{(\d+)").Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x));
    var empty = props.Where(p => string.IsNullOrWhiteSpace((string)p.GetValue(zh)) && !string.IsNullOrWhiteSpace((string)p.GetValue(en))).Select(p => p.Name).ToList();
    var holes = props.Where(p => Holes((string)p.GetValue(en) ?? "") != Holes((string)p.GetValue(zh) ?? "")).Select(p => p.Name).ToList();
    var untranslated = props.Where(p => { string e = (string)p.GetValue(en) ?? "", z = (string)p.GetValue(zh) ?? ""; return e == z && e.Any(char.IsLetter) && System.Text.RegularExpressions.Regex.IsMatch(e, "[a-z]{3}"); }).Select(p => p.Name).ToList();
    Check(empty.Count == 0, $"interface text: all {props.Count} texts have Chinese{(empty.Count == 0 ? "" : "; empty: " + string.Join(", ", empty.Take(8)))}");
    Check(holes.Count == 0, $"interface text: Chinese and English use the same placeholders{(holes.Count == 0 ? "" : "; differ: " + string.Join(", ", holes.Take(8)))}");
    Console.WriteLine($"  note: {untranslated.Count} texts are the same in both languages{(untranslated.Count == 0 ? "" : " (" + string.Join(", ", untranslated.Take(12)) + ")")}");
}
// Announcements (the welcome): only chat windows that show system messages, else all of them. The default layout has a chat
// window above the chat box (system off) and a system window at the bottom right (system on): the welcome once, not twice.
{
    bool chatWindow = Client.Scenes.Views.ChatTab.ShowsAnnouncement(false, true), systemWindow = Client.Scenes.Views.ChatTab.ShowsAnnouncement(true, true);
    Check(!chatWindow && systemWindow, "announcement: default layout shows the welcome only in the system window, not again above the chat box");
    Check(Client.Scenes.Views.ChatTab.ShowsAnnouncement(false, false), "announcement: with no window showing system messages, every window still shows it");
}

// "Remember account": Zircon.ini is written when it matters, not only at the end of a clean exit (on the Mac the program
// could end in the renderer's shutdown before that, and the remembered account was gone the next time).
{
    string before = System.IO.Directory.GetCurrentDirectory();
    string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ZirconConfigCheck-" + Guid.NewGuid().ToString("N"));
    System.IO.Directory.CreateDirectory(dir);
    // Zircon.ini lives in the program's folder (next to Zircon.app on the Mac): keep whatever is there and put it back.
    string ini = Library.ConfigReader.AdjustPath(@".\Zircon.ini", typeof(Client.Envir.Config).Assembly);
    byte[] kept = System.IO.File.Exists(ini) ? System.IO.File.ReadAllBytes(ini) : null;
    try
    {
        System.IO.Directory.SetCurrentDirectory(dir);
        Library.ConfigReader.Load(typeof(Client.Envir.Config).Assembly); // as the client does first thing at start
        Client.Envir.Config.RememberDetails = true;
        Client.Envir.Config.RememberedEMail = "someone@example.test";
        Client.Envir.Config.RememberedPassword = "not-a-real-one";
        Client.Envir.Config.Save("logged in");
        // As if the program ended right here: read the file back the way the next start does.
        Client.Envir.Config.RememberDetails = false; Client.Envir.Config.RememberedEMail = ""; Client.Envir.Config.RememberedPassword = "";
        Library.ConfigReader.Load(typeof(Client.Envir.Config).Assembly);
        Check(System.IO.File.Exists(ini) && Client.Envir.Config.RememberDetails
              && Client.Envir.Config.RememberedEMail == "someone@example.test" && Client.Envir.Config.RememberedPassword == "not-a-real-one",
              "remember account: saved at login, read back on the next start even if the program never reached its normal exit");
        string log = System.IO.File.ReadAllText(Client.Envir.ClientLog.CurrentFile);
        Check(log.Contains("Settings saved (logged in)"), "remember account: the client log says when settings were saved" + (log.Contains("Settings saved (logged in)") ? "" : " — log: " + log.Trim().Replace("\n", " | ")));
        string program = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../Client/Program.cs"));
        int save = program.IndexOf("Config.Save(\"closing\")", StringComparison.Ordinal), shut = program.IndexOf("RenderingPipelineManager.Shutdown();", StringComparison.Ordinal);
        Check(save > 0 && shut > save, "settings are written before the renderer and sound shut down (a crash there no longer loses them)");
    }
    finally
    {
        Client.Envir.Config.RememberDetails = false; Client.Envir.Config.RememberedEMail = ""; Client.Envir.Config.RememberedPassword = "";
        System.IO.Directory.SetCurrentDirectory(before);
        if (kept != null) System.IO.File.WriteAllBytes(ini, kept); else System.IO.File.Delete(ini);
        try { System.IO.Directory.Delete(dir, true); } catch { }
    }
}

// The texts are saved at every run: those nobody edited follow the program (an installation of before 2026-12-30 showed old
// wordings for ever), edited ones stay.
{
    var assembly = typeof(Client.Envir.Config).Assembly;
    string texts = Library.ConfigReader.AdjustPath(@".\Translations\ChineseMessages.ini", assembly), record = texts + ".built";
    string english = Library.ConfigReader.AdjustPath(@".\Translations\EnglishMessages.ini", assembly), englishRecord = english + ".built";
    var files = new[] { texts, record, english, englishRecord, Library.ConfigReader.AdjustPath(@".\Zircon.ini", assembly) };
    var kept = files.ToDictionary(f => f, f => System.IO.File.Exists(f) ? System.IO.File.ReadAllBytes(f) : null);
    var language = Client.Envir.CEnvir.Language;
    Client.Envir.Translations.ChineseMessages Loaded() { Library.ConfigReader.Load(assembly); return (Client.Envir.Translations.ChineseMessages)Library.ConfigReader.ConfigObjects[typeof(Client.Envir.Translations.ChineseMessages)]; }
    void Replace(string file, string key, string text, System.Text.Encoding encoding) =>
        System.IO.File.WriteAllLines(file, System.IO.File.ReadAllLines(file).Select(l => l.StartsWith(key) ? key + text : l), encoding);
    try
    {
        foreach (string file in files) System.IO.File.Delete(file);
        var fresh = Loaded(); string title = fresh.CommunicationDialogTitle, block = fresh.CommunicationDialogBlockedTabLabel, group = fresh.GroupDialogTitle;
        Library.ConfigReader.Save(assembly);
        bool recorded = System.IO.File.Exists(record);
        System.IO.File.Delete(record); // as an older program left it
        Replace(texts, "CommunicationDialogTitle=", "聊天", System.Text.Encoding.Unicode);
        Replace(texts, "GroupDialogTitle=", "我的队伍", System.Text.Encoding.Unicode);
        var old = Loaded();
        Check(recorded && title != "聊天" && old.CommunicationDialogTitle == title && old.GroupDialogTitle == "我的队伍" && old.CommunicationDialogBlockedTabLabel == block,
            $"texts: an old wording saved by an earlier program follows the new one, an edited text stays ({old.CommunicationDialogTitle}, {old.GroupDialogTitle})");
        Library.ConfigReader.Save(assembly);
        // The next program: its own wording differs from what this one saved and recorded.
        Replace(texts, "CommunicationDialogBlockedTabLabel=", "某个词", System.Text.Encoding.Unicode);
        Replace(record, "CommunicationDialogBlockedTabLabel ", Library.ConfigReader.TextHash("某个词"), System.Text.Encoding.UTF8);
        var next = Loaded();
        Check(next.CommunicationDialogBlockedTabLabel == block && next.GroupDialogTitle == "我的队伍", "texts: a wording recorded beside the file follows the program too; the edited one still stays");
        Check(System.IO.File.ReadAllLines(record).All(l => l.Split(' ').Length == 2), "texts: one hash for each text in the record");
    }
    finally
    {
        foreach (var file in kept) if (file.Value != null) System.IO.File.WriteAllBytes(file.Key, file.Value); else System.IO.File.Delete(file.Key);
        Library.ConfigReader.Load(assembly);
        Client.Envir.CEnvir.Language = language;
    }
}

// P6-1 大补帖: settings per server and character, written whole (temporary file, then moved), a broken file gives defaults,
// and nothing works until the server's rules allow it.
{
    string before = System.IO.Directory.GetCurrentDirectory();
    string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ZirconAssistCheck-" + Guid.NewGuid().ToString("N"));
    System.IO.Directory.CreateDirectory(dir);
    try
    {
        System.IO.Directory.SetCurrentDirectory(dir);
        Client.Envir.Assist.Load("Tester");
        Check(!Client.Envir.Assist.Settings.HealthNumbers && Client.Envir.Assist.Settings.BuffTimes && Client.Envir.Assist.Settings.BossAlert,
            "assist: a new character starts with the default settings");
        Client.Envir.Assist.Set(s => { s.HealthNumbers = true; s.Bright = true; s.BossAlert = false; });
        string[] files = System.IO.Directory.GetFiles(System.IO.Path.Combine(dir, "Assist"));
        Check(files.Length == 1 && files[0].EndsWith("_Tester.json", StringComparison.Ordinal) && !files[0].EndsWith(".tmp"),
            "assist: a change is saved at once, one file per server and character, no temporary file left" + (files.Length == 1 ? "" : " — " + string.Join(", ", files)));
        Client.Envir.Assist.Set(s => s.GoodDropAlert = false);
        string again = System.IO.File.ReadAllText(files[0]);
        Check(again.Contains("\"GoodDropAlert\": false") && again.Contains("\"HealthNumbers\": true")
              && System.IO.Directory.GetFiles(System.IO.Path.Combine(dir, "Assist")).Length == 1,
            "assist: a second change replaces the file whole (both changes in it, no temporary file left)");
        Client.Envir.Assist.Load("Other");
        Check(!Client.Envir.Assist.Settings.HealthNumbers, "assist: another character has its own settings");
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.Settings.HealthNumbers && Client.Envir.Assist.Settings.Bright && !Client.Envir.Assist.Settings.BossAlert,
            "assist: the character's settings are read back when it enters the game again");
        Check(!Client.Envir.Assist.HealthNumbers && !Client.Envir.Assist.Bright,
            "assist: nothing works before the server says the common options are allowed");
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = true });
        Check(Client.Envir.Assist.HealthNumbers && Client.Envir.Assist.Bright && !Client.Envir.Assist.BossAlert && !Client.Envir.Assist.NoRunUp,
            "assist: with the server's yes, exactly the options the player ticked work");
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = false });
        Check(!Client.Envir.Assist.HealthNumbers, "assist: the server turning the common options off stops them at once");
        // ② 保护 (fourth round: health points, each with its own tick)
        Client.Envir.Assist.Set(s => { s.HpPointsMigrated = true; s.TownOn = true; s.TownHp = 300; s.RandomOn = false; s.RandomHp = 200; });
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = true });
        Check(Client.Envir.Assist.TownHp == 0 && Client.Envir.Assist.RandomHp == 0, "assist protection: off while the server does not allow it");
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Protect = true });
        Check(Client.Envir.Assist.TownHp == 300 && Client.Envir.Assist.RandomHp == 0 && !Client.Envir.Assist.HealthNumbers,
            "assist protection: on with the server's yes, only the ticked lines, and the common options still follow their own switch");
        string server = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../ServerLibrary/Models/PlayerObject.cs"));
        Check(server.Contains($"case {Client.Envir.Assist.TownTeleportShape}: //Town Teleport") && server.Contains($"case {Client.Envir.Assist.RandomTeleportShape}: //Random Teleport"),
            "assist protection: the scroll shapes are the ones the server reads as town and random teleport");
        // Percents of before become health points once, with the maximum of that time.
        Client.Envir.Assist.Set(s => { s.HpPointsMigrated = false; s.TownOn = false; s.TownHp = 0; s.TownHpPercent = 30; s.RandomHpPercent = 20; s.QuitHpPercent = 10; s.HealHpPercent = 40; s.HealHp = 0; });
        Client.Envir.Assist.MigrateHpPoints(1000);
        var mig = Client.Envir.Assist.Settings;
        bool migrated = mig.TownOn && mig.TownHp == 300 && mig.RandomOn && mig.RandomHp == 200 && mig.QuitOn && mig.QuitHp == 100 && mig.HealHp == 400
                        && mig.TownHpPercent == 0 && mig.RandomHpPercent == 0 && mig.QuitHpPercent == 0 && mig.HpPointsMigrated;
        Client.Envir.Assist.MigrateHpPoints(2000);
        Check(migrated && Client.Envir.Assist.Settings.TownHp == 300, "assist protection: the old percents become health points once (30/20/10% of 1000, heal 40%)");
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.Settings.TownHp == 300 && Client.Envir.Assist.Settings.HpPointsMigrated, "assist protection: the points are saved");
        Client.Envir.Assist.Set(s => { s.HpPointsMigrated = false; s.HealHpPercent = 50; s.HealHp = 0; });
        Client.Envir.Assist.MigrateHpPoints(1000);
        var band = Client.Envir.Assist.HealBand(1000); // the old default stays half the maximum
        var bandBigger = Client.Envir.Assist.HealBand(3000);
        Client.Envir.Assist.Set(s => s.HealHp = 700);
        var band2 = Client.Envir.Assist.HealBand(1000);
        Check(band == (500, 800) && bandBigger == (1500, 2400) && Client.Envir.Assist.Settings.HealHp == 700 && band2 == (700, 1000), $"assist Taoist heal: from the line to 30% of the maximum higher, at least 80% ({band}, {band2})");
        // 智能喝红/喝蓝: the lines the server gets.
        Client.Envir.Assist.Set(s => { s.SmartHpOn = true; s.SmartHpSync = true; s.SmartMpOn = true; s.SmartMpSync = false; s.SmartMp = 300; });
        var smartOn = Client.Envir.Assist.SmartLines(1000, 800);
        Client.Envir.Assist.Set(s => s.PauseAll = true);
        var smartPaused = Client.Envir.Assist.SmartLines(1000, 800);
        Client.Envir.Assist.Set(s => s.PauseAll = false);
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = true });
        var smartOff = Client.Envir.Assist.SmartLines(1000, 800);
        Check(smartOn == (1000, 300) && smartPaused == (0, 0) && smartOff == (0, 0),
            $"assist smart potions: the maximum while following it, the typed number otherwise; none while paused or not allowed ({smartOn} {smartPaused} {smartOff})");
        Client.Envir.Assist.Set(s => { s.TownOn = false; s.RandomOn = false; s.QuitOn = false; s.SmartHpOn = false; s.SmartMpOn = false; });
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = false });
        // 双莲月＋烈火: a blow every 0.9 s, 7 s cooldowns, a readied sword lasts 12 s (the server's numbers).
        {
            var combo = new Library.SwordCombo();
            DateTime c0 = new(2026, 1, 1), stormNext = c0, flameNext = c0, stormEnd = default, flameEnd = default, blow = c0, ready = c0;
            bool storm = false, flame = false; int lost = 0;
            var hits = new System.Collections.Generic.List<(double At, char Sword)>();
            for (DateTime now = c0; now < c0.AddSeconds(90); now = now.AddMilliseconds(50))
            {
                if (storm && now > stormEnd) { storm = false; lost++; }
                if (flame && now > flameEnd) { flame = false; lost++; }
                if (now >= ready)
                {
                    if (!storm && now >= stormNext) { storm = true; stormEnd = now.AddSeconds(12); stormNext = now.AddSeconds(7); if (flameNext < now.AddSeconds(2)) flameNext = now.AddSeconds(2); ready = now.AddSeconds(0.3); }
                    else if (!flame && now >= flameNext && combo.MayReadyOther(now, storm, stormNext)) { flame = true; flameEnd = now.AddSeconds(12); flameNext = now.AddSeconds(7); if (stormNext < now.AddSeconds(2)) stormNext = now.AddSeconds(2); ready = now.AddSeconds(0.3); }
                }
                if (now < blow) continue;
                blow = now.AddSeconds(0.9);
                if (!storm && !flame) continue;
                DateTime end = storm && flame ? (stormEnd < flameEnd ? stormEnd : flameEnd) : storm ? stormEnd : flameEnd;
                if (combo.Hold(now, storm, stormNext, end)) continue;
                if (storm) { storm = false; hits.Add(((now - c0).TotalSeconds, 'B')); } else { flame = false; hits.Add(((now - c0).TotalSeconds, 'F')); }
            }
            string order = string.Concat(hits.Select(h => h.Sword));
            int combos = 0;
            for (int i = 0; i + 2 < hits.Count; i++) if (order.Substring(i, 3) == "BBF" && hits[i + 2].At - hits[i].At <= 4) combos++;
            Check(combos >= 5 && lost == 0, $"sword combo: Blade Storm, Blade Storm, Flaming Sword within 4 seconds, again and again, no readied sword lost ({combos} in 90 s, lost {lost}; {string.Join(" ", hits.Select(h => $"{h.At:0.0}{h.Sword}"))})");
        }
        Check(!Client.Envir.Assist.QuietMessage("莲月的能量已经从你的武器上消失", Library.MessageType.System), "sword messages show while the combo is not in use");
        // 魔法 page 扩展: one more key per spell; a key given again moves; the modifiers and Escape are not keys.
        Client.Envir.CEnvir.Ctrl = true; Client.Envir.CEnvir.Alt = false; Client.Envir.CEnvir.Shift = false;
        int ctrl1 = (int)Client.Envir.Assist.WithModifiers(Client.Platform.MirKeys.NumPad1);
        Client.Envir.CEnvir.Ctrl = false;
        Client.Envir.Assist.SetExtraKey(Library.MagicType.FireBall, ctrl1);
        var movedFrom = Client.Envir.Assist.SetExtraKey(Library.MagicType.ThunderBolt, ctrl1);
        Check(ctrl1 == (int)(Client.Platform.MirKeys.D1 | Client.Platform.MirKeys.Control) && movedFrom == Library.MagicType.FireBall
              && !Client.Envir.Assist.Settings.MagicExtraKeys.ContainsKey(Library.MagicType.FireBall) && Client.Envir.Assist.Settings.MagicExtraKeys[Library.MagicType.ThunderBolt] == ctrl1
              && Client.Envir.Assist.ExtraKeyText(ctrl1).StartsWith("Ctrl + ") && Client.Envir.Assist.ExtraKeyText(0) == ""
              && !Client.Envir.Assist.ExtraKeyAllowed(Client.Platform.MirKeys.ControlKey) && !Client.Envir.Assist.ExtraKeyAllowed(Client.Platform.MirKeys.Escape)
              && Client.Envir.Assist.ExtraKeyAllowed(Client.Platform.MirKeys.Q) && !Client.Envir.Assist.ExtraKey(Client.Platform.MirKeys.D1),
            $"assist extra spell keys: Ctrl + numpad 1 is Ctrl + 1 ({Client.Envir.Assist.ExtraKeyText(ctrl1)}), giving it to another spell moves it, modifiers and Escape are refused, nothing is cast outside a game");
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.Settings.MagicExtraKeys.TryGetValue(Library.MagicType.ThunderBolt, out int keptKey) && keptKey == ctrl1, "assist extra spell keys are saved");
        Client.Envir.Assist.SetExtraKey(Library.MagicType.ThunderBolt, 0);

        // ③ 职业辅助
        Client.Envir.Assist.Set(s => { s.AutoSkills.Add(Library.MagicType.MagicShield); s.AutoSkills.Add(Library.MagicType.FlamingSword); s.TimedSkill = Library.MagicType.Heal; s.TimedSeconds = 15; s.AutoAmulet = true; });
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.Settings.AutoSkills.Count == 2 && Client.Envir.Assist.Settings.AutoSkills.Contains(Library.MagicType.MagicShield)
              && Client.Envir.Assist.Settings.TimedSkill == Library.MagicType.Heal && Client.Envir.Assist.Settings.TimedSeconds == 15 && Client.Envir.Assist.Settings.AutoAmulet,
            "assist class help: chosen skills, timed skill and amulet swap are saved and read back");
        string saved = System.IO.File.ReadAllText(files[0]);
        System.IO.File.WriteAllText(files[0], saved.Replace("\"AutoSkills\": [", "\"AutoSkills\": null, \"Unused\": ["));
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.Settings.AutoSkills != null && Client.Envir.Assist.Settings.AutoSkills.Count == 0, "assist class help: a file without a skill list gives an empty list");
        System.IO.File.WriteAllText(files[0], saved);
        Client.Envir.Assist.Load("Tester");
        // 大补帖 third round: 4 timed rows; row 1 is the old setting, the others are kept, and a file from before has 3 empty ones.
        Client.Envir.Assist.SetTimedRow(3, Library.MagicType.MagicShield, 40);
        Client.Envir.Assist.Load("Tester");
        bool rowsKept = Client.Envir.Assist.TimedRow(0) == (Library.MagicType.Heal, 15) && Client.Envir.Assist.TimedRow(3) == (Library.MagicType.MagicShield, 40)
                        && Client.Envir.Assist.TimedRow(1).Skill == Library.MagicType.None && Client.Envir.Assist.Settings.MoreTimed.Count == Client.Envir.Assist.TimedRows - 1;
        System.IO.File.WriteAllText(files[0], saved.Replace("\"MoreTimed\"", "\"Unused2\""));
        Client.Envir.Assist.Load("Tester");
        bool oldFile = Client.Envir.Assist.Settings.MoreTimed.Count == Client.Envir.Assist.TimedRows - 1 && Client.Envir.Assist.Settings.MoreTimed.All(x => x.Skill == Library.MagicType.None)
                       && Client.Envir.Assist.TimedRow(0).Skill == Library.MagicType.Heal;
        Check(rowsKept && oldFile, $"assist timed skills: {Client.Envir.Assist.TimedRows} rows saved and read back, the first is the old setting, an older file gets empty rows ({rowsKept}/{oldFile})");
        System.IO.File.WriteAllText(files[0], saved);
        Client.Envir.Assist.Load("Tester");
        string scene = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../Client/Scenes/GameScene.cs"));
        int cast = scene.IndexOf("public void CastMagic(ClientUserMagic magic, MapObject at = null)", StringComparison.Ordinal);
        string castBody = cast < 0 ? "" : scene.Substring(cast, scene.IndexOf("public void Displacement(", cast, StringComparison.Ordinal) - cast);
        var missing = Client.Envir.Assist.ClassPageSkills.Concat(Client.Envir.Assist.TimedChoices).Concat(Client.Envir.Assist.FourFlowers)
            .Concat(new[] { Library.MagicType.Heal, Library.MagicType.Invisibility })
            .Where(t => !castBody.Contains($"case MagicType.{t}:")).ToList();
        Check(cast > 0 && missing.Count == 0, "assist class help: every automatic skill is one the cast code handles" + (missing.Count == 0 ? "" : " — missing " + string.Join(", ", missing)));

        var unsafeTimed = new[] { Library.MagicType.FireBall, Library.MagicType.HalfMoon, Library.MagicType.Heal, Library.MagicType.FireWall,
            Library.MagicType.Teleportation, Library.MagicType.PoisonDust, Library.MagicType.FlamingSword };
        Check(!unsafeTimed.Any(t => Client.Envir.Assist.TimedChoices.Contains(t)),
            "assist class help: the timed skill cannot be a target, area, teleport or on/off spell");

        // ④ 聊天与统计
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = true, AutoReply = false });
        Client.Envir.Assist.Set(s => { s.AutoReply = true; s.AutoShout = true; s.ShoutSeconds = 90; });
        Client.Envir.Assist.SetQuietly(s => { s.ReplyText = "稍等"; s.ShoutText = "收材料"; });
        Check(!Client.Envir.Assist.AutoReply && !Client.Envir.Assist.AutoShout && Client.Envir.Assist.WhisperSound,
            "assist chat: replies and shouts stay off while the server's auto reply switch is off; the whisper sound is a display option");
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = true, AutoReply = true });
        Check(Client.Envir.Assist.AutoReply && Client.Envir.Assist.AutoShout, "assist chat: on with the server switch");
        Client.Envir.Assist.Load("Tester"); // flushes the typed text first
        Check(Client.Envir.Assist.Settings.ReplyText == "稍等" && Client.Envir.Assist.Settings.ShoutText == "收材料" && Client.Envir.Assist.Settings.ShoutSeconds == 90,
            "assist chat: typed texts are kept when the character's settings are read again");
        Client.Envir.Assist.SetQuietly(s => s.ReplyText = "   ");
        Check(!Client.Envir.Assist.AutoReply, "assist chat: an empty reply text sends nothing");
        Client.Envir.Assist.GainedExperience(1500); Client.Envir.Assist.GoldChanged(100, 350); Client.Envir.Assist.GoldChanged(350, 200);
        Check(Client.Envir.Assist.StatsExperience == 1500 && Client.Envir.Assist.StatsGold == 250, "assist stats: experience and gold gained are counted, gold spent is not");
        Client.Envir.Assist.ResetStats();
        Check(Client.Envir.Assist.StatsExperience == 0 && Client.Envir.Assist.StatsGold == 0, "assist stats: reset");
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = true });

        // ⑤ 显示（第二轮）
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = true });
        Client.Envir.Assist.Set(s => { s.HideExpMessages = true; s.HideCorpses = true; s.WeatherChoice = (int)Library.Weather.Snow; });
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.HideExpMessages && Client.Envir.Assist.Settings.HideCorpses && Client.Envir.Assist.WeatherFor(Library.Weather.Rain) == Library.Weather.Snow,
            "assist display: hidden experience lines, corpses and the chosen weather are saved and used");
        Client.Envir.Assist.Set(s => s.WeatherChoice = 0);
        Check(Client.Envir.Assist.WeatherFor(Library.Weather.Rain) == Library.Weather.None, "assist display: \"clear\" shows no weather on a rainy map");
        Client.Envir.Assist.Set(s => s.WeatherChoice = -1);
        Check(Client.Envir.Assist.WeatherFor(Library.Weather.Fog) == Library.Weather.Fog, "assist display: \"as the map\" keeps the map's weather");
        Client.Envir.Assist.Set(s => s.WeatherChoice = (int)Library.Weather.Snow);
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = false });
        Check(!Client.Envir.Assist.HideExpMessages && Client.Envir.Assist.WeatherFor(Library.Weather.Fog) == Library.Weather.Fog,
            "assist display: all of it is off while the server turns display options off");
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = true });
        Client.Envir.Assist.Set(s => { s.HideExpMessages = false; s.HideCorpses = false; s.WeatherChoice = -1; });
        string mapSource = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../Client/Scenes/Views/MapControl.cs"));
        Check(System.Text.RegularExpressions.Regex.Matches(mapSource, @"ob\.Dead[^\n]*!Assist\.HideCorpse\(ob\)").Count == 2
              && !mapSource.Contains("MapInfo.Weather.HasFlag"),
            "assist display: both corpse drawing paths check the setting, and every weather kind follows the choice");

        // ⑥ 物品
        Client.Envir.Assist.Set(s => { s.AutoBooks = true; s.DeathTown = true; s.DeathTownSeconds = 25; });
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.Settings.AutoBooks && Client.Envir.Assist.Settings.DeathTown && Client.Envir.Assist.Settings.DeathTownSeconds == 25,
            "assist items: new books and reviving in town (with its wait) are saved and read back");
        Client.Envir.Assist.Set(s => { s.AutoBooks = false; s.DeathTown = false; s.DeathTownSeconds = 10; });
        Check(typeof(Library.Network.ServerPackets.ZZZZAssistRules).GetProperty("Items") != null && !new Library.Network.ServerPackets.ZZZZAssistRules().Items,
            "assist items: the server's switch reaches the client and is off unless the server sends it");

        // ⑦ 更多职业技能
        Check(Client.Envir.Assist.CastOnSelf.All(t => Client.Envir.Assist.SelfBuffs.ContainsKey(t)) && Client.Envir.Assist.PetBuffs.Keys.All(t => Client.Envir.Assist.ClassPageSkills.Contains(t)),
            "assist class help 2: spells cast on oneself are kept-up buffs, and every pet buff can be ticked on the class page");
        Check(castBody.Contains("MapObject at = null") && castBody.Contains("if (at != null) target = at;") && castBody.Contains("at == null && !Functions.InRange(place"),
            "assist class help 2: a cast can name its own target, which also replaces the mouse for range and place");
        Check(Client.Envir.Assist.CastOnSelf.Concat(Client.Envir.Assist.PetBuffs.Keys).Concat(new[] { Library.MagicType.Invisibility, Library.MagicType.CelestialLight, Library.MagicType.StrengthOfFaith })
              .All(t => Client.Envir.Assist.AmuletsNeeded.ContainsKey(t)) && !scene.Contains("User.Buffs.All(x => x.Type == BuffType.CelestialLight)"),
            "assist class help 2: every amulet spell is checked for amulets first (no mana lost on empty casts), and Celestial Light can be cast");
        Client.Envir.Assist.Set(s => { s.PetBuffs = true; s.PoisonAlternate = true; s.LowHpHeal = true; });
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.Settings.PetBuffs && Client.Envir.Assist.Settings.PoisonAlternate && Client.Envir.Assist.Settings.LowHpHeal,
            "assist class help 2: pet buffs, alternating poison and low-health healing are saved and read back");
        Client.Envir.Assist.Set(s => { s.PetBuffs = false; s.PoisonAlternate = false; s.LowHpHeal = false; });

        // ⑧ 操作
        Client.Envir.Assist.Set(s => { s.NoShift = true; s.LockPlayers = true; s.AutoGroupOff = true; s.Dodge = true; s.PauseAll = true; });
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.NoShift && Client.Envir.Assist.Settings.LockPlayers && Client.Envir.Assist.Settings.PauseAll && Client.Envir.Assist.Settings.AutoGroupOff && Client.Envir.Assist.Settings.Dodge
              && !Client.Envir.Assist.LockPlayers, // not in the game: nothing to lock
            "assist operation: no Shift, player lock, group invites off, dodge and pause are saved and read back");
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = false });
        Check(!Client.Envir.Assist.NoShift && !Client.Envir.Assist.LockPlayers && Client.Envir.Assist.Settings.PauseAll,
            "assist operation: no Shift and player lock follow the server's display switch; pausing always works");
        Client.Envir.Assist.SetRules(new Library.Network.ServerPackets.ZZZZAssistRules { Display = true });
        Client.Envir.Assist.Set(s => { s.NoShift = false; s.LockPlayers = false; s.AutoGroupOff = false; s.Dodge = false; s.PauseAll = false; });
        string assistSource = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../Client/Envir/Assist.cs"));
        int pauseAt = assistSource.IndexOf("if (Settings.PauseAll) return;", StringComparison.Ordinal);
        Check(pauseAt > 0 && pauseAt < assistSource.IndexOf("            Protect();", StringComparison.Ordinal)
              && mapSource.Contains("CEnvir.Shift || Assist.NoShiftAttack(MapButtons)")
              && assistSource.Contains("!AutoReply || Settings.PauseAll")
              && assistSource.Contains("GroupBox.Members.Count > 0")
              && System.Text.RegularExpressions.Regex.Matches(scene, @"MouseObject.Race == ObjectType.Player && Assist.LocksPlayers\(magic.Info.Magic\)").Count == 2
              && System.Text.RegularExpressions.Regex.Matches(scene, @"Assist.LocksMonsters\(magic.Info.Magic\)").Count == 2
              && System.Text.RegularExpressions.Regex.Matches(scene, @"CanAttackTarget\(MagicObject\) && Assist.UsesLock\(magic.Info.Magic, MagicObject\)").Count == 2
              && scene.Contains("Assist.PrepareMagicItem(magic.Info.Magic);"),
            "assist operation: pause comes before every automatic part and stops replies, group invites go off only outside a group, and no Shift and the per-spell player and monster locks and amulet choice are wired in");
        {
            // 大补帖 魔法 page: the spells whose lock can be set are exactly the ones the game makes remember a target.
            int from = scene.IndexOf("case MagicType.FireBall:", StringComparison.Ordinal), to = scene.IndexOf("case MagicType.WraithGrip:", from, StringComparison.Ordinal);
            var cased = System.Text.RegularExpressions.Regex.Matches(scene.Substring(from, to - from), @"case MagicType\.(\w+):").Select(m => Enum.Parse<Library.MagicType>(m.Groups[1].Value)).ToHashSet();
            Check(cased.SetEquals(Client.Envir.Assist.LockableSpells),
                $"assist spells page: the lockable spells are the ones that remember a target ({cased.Count} in the game, {Client.Envir.Assist.LockableSpells.Count} listed; differ: {string.Join(",", cased.Except(Client.Envir.Assist.LockableSpells).Concat(Client.Envir.Assist.LockableSpells.Except(cased)))})");
        }

        {
            string root = System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../Client/");
            string sdl = System.IO.File.ReadAllText(root + "Platform/SdlGameWindow.cs");
            string own = System.IO.File.ReadAllText(root + "Controls/DXTextBox.Own.cs");
            string env = System.IO.File.ReadAllText(root + "Envir/CEnvir.cs");
            Check(sdl.Contains("MathF.Floor(hdpi / 96F + 0.25F)") && sdl.Contains("GetDisplayUsableBounds") && sdl.Contains("GDK_SCALE"),
                "Mac/Linux window: no physical-DPI scaling on Linux, and an automatic scale never makes the window bigger than the screen");
            Check(sdl.Contains("EventType.Textediting") && sdl.Contains("_composing && _textInput"),
                "Mac/Linux input method: Backspace/Enter while composing stay with the input method (no deleted text, no sent chat)");
            Check(sdl.Contains("_suppressText = false; // a suppressed key"),
                "Mac/Linux input: a Tab or arrow key in a text box no longer swallows the next input-method text");
            Check(sdl.Contains("Keymod.Gui") && own.Contains("e.Control || Client.Platform.GameInput.Command"),
                "Mac: ⌘C/⌘V/⌘X/⌘A work in text boxes, without ⌘ acting as Ctrl for game keys");
            Check(sdl.Contains("WindowEventID.Minimized") && env.Contains("Target.Minimized"),
                "Mac/Linux: a minimized window skips drawing while the game and network keep running");
            Check(sdl.Contains("pressedHere &&"),
                "Mac/Linux mouse: a click needs a press inside the window and a release inside it (no stray NPC/button clicks)");
        }

        {
            // Linux tells StoreItem.Zl and Storeitem.Zl apart: the game finds the file as the disk spells it.
            string caseDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zircon-case-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(caseDir, "Map Data", "wood"));
            System.IO.File.WriteAllText(System.IO.Path.Combine(caseDir, "Storeitem.Zl"), "x");
            System.IO.File.WriteAllText(System.IO.Path.Combine(caseDir, "Map Data", "wood", "innersc.Zl"), "x");
            string icons = Library.PathUtil.OnDisk(caseDir + "\\StoreItem.Zl");
            string inner = Library.PathUtil.OnDisk(caseDir + "\\map data\\Wood\\Innersc.Zl");
            string missingCase = Library.PathUtil.OnDisk(caseDir + "\\Nothing.Zl");
            Check(icons.EndsWith("Storeitem.Zl", StringComparison.Ordinal) && inner.EndsWith(System.IO.Path.Combine("Map Data", "wood", "innersc.Zl"), StringComparison.Ordinal)
                  && missingCase.EndsWith("Nothing.Zl"),
                "Linux file names: libraries, maps and sounds are found whatever their case on disk (item icons, Wood map objects, 4 spell sounds)");
            System.IO.Directory.Delete(caseDir, true);

            string root = System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../");
            string env = System.IO.File.ReadAllText(root + "Client/Envir/CEnvir.cs");
            string vk = System.IO.File.ReadAllText(root + "RenderingCore/Rendering/SilkVulkan/SilkVulcanRenderingPipeline.cs");
            string audio = System.IO.File.ReadAllText(root + "Client/Platform/Audio.cs");
            Check(env.Contains("Guarded(UpdateRealtime)") && env.Contains("Guarded(RenderGame)"),
                "Mac/Linux: an error in one packet or one game step is logged and the game goes on instead of closing");
            Check(vk.Contains("DynamicState.BlendConstants") && vk.Contains("DynamicStateCount = 4"),
                "Vulkan: a monster or NPC under the mouse is highlighted (blend constants are dynamic)");
            Check(vk.Contains("catch (Exception ex) { drawError = ex; }") && vk.Contains("RecoverAbandonedFrame") && vk.Contains("_swapchainPending"),
                "Vulkan: a drawing error still presents the frame, an abandoned frame is recovered, a failed swapchain is retried (no freeze, no black screen)");
            Check(audio.Contains("SourceBudget") && audio.Contains("al.GetError(); // an old error"),
                "OpenAL: idle sound sources are freed culture0 they run out, so sounds do not go mute in long fights");
            Check(env.Contains("ToUpperInvariant()") && env.Contains("Path.Combine(path, \"CheckSum.bin\")"),
                "client language works under a Turkish system locale; the id file has a proper path (Mac: Application Support)");
            float parsed = 0F;
            var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            var culture0 = System.Globalization.CultureInfo.CurrentCulture;
            System.Globalization.CultureInfo.CurrentCulture = de;
            try { parsed = float.Parse("0.5", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture); }
            finally { System.Globalization.CultureInfo.CurrentCulture = culture0; }
            string reader = System.IO.File.ReadAllText(root + "LibraryCore/ConfigReader.cs");
            Check(parsed == 0.5F && reader.Contains("Single.TryParse(entry, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture"),
                "settings: decimals written as 0.5 read back as 0.5 under a German system locale (shadow, font size)");
        }

        {
            // Vulkan memory blocks: thousands of sprites share a few allocations; pieces never overlap, keep their
            // alignment, and freed pieces merge back so the block is whole again.
            var block = new Shared.Rendering.SilkVulkan.SilkVulkanMemory.Block(default, 64UL * 1024 * 1024, 0, IntPtr.Zero, false, false);
            var random = new Random(7);
            var taken = new System.Collections.Generic.List<(ulong Offset, ulong Size)>();
            bool aligned = true, fits = true;
            for (int i = 0; i < 5000; i++)
            {
                ulong size = (ulong)random.Next(64, 16 * 1024); // about 40 MB in all
                ulong alignment = 1UL << random.Next(0, 13);
                if (!block.TryTake(size, alignment, out ulong offset)) { fits = false; break; }
                if (offset % alignment != 0) aligned = false;
                taken.Add((offset, size));
                if (taken.Count > 50 && random.Next(3) == 0)
                {
                    int k = random.Next(taken.Count);
                    block.Give(taken[k].Offset, taken[k].Size);
                    taken.RemoveAt(k);
                }
            }
            var sorted = taken.OrderBy(t => t.Offset).ToList();
            bool overlap = false;
            for (int i = 1; i < sorted.Count; i++)
                if (sorted[i - 1].Offset + sorted[i - 1].Size > sorted[i].Offset) overlap = true;
            ulong used = block.Used;
            ulong expected = 0;
            foreach (var t in taken) expected += t.Size;
            foreach (var t in taken.OrderBy(_ => random.Next())) block.Give(t.Offset, t.Size);
            if (!(fits && aligned && !overlap && used == expected && block.Used == 0 && block.FreeRanges == 1)) Console.WriteLine($"  memory: fits={fits} aligned={aligned} overlap={overlap} used={used}/{expected} left={block.Used} ranges={block.FreeRanges}");
            Check(fits && aligned && !overlap && used == expected && block.Used == 0 && block.FreeRanges == 1,
                "Vulkan memory: 5000 sprite-sized pieces share one 64 MB block, aligned and never overlapping, and merge back whole when freed");
            string vkSource = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../RenderingCore/Rendering/SilkVulkan/SilkVulcanRenderingPipeline.cs"));
            Check(!vkSource.Contains("_vk.AllocateMemory(") && vkSource.Contains("_memory.Allocate(") && vkSource.Contains("record into this frame"),
                "Vulkan: every image and buffer takes a piece of a shared block (no allocation each), and new textures in a frame do not wait for the GPU");
        }

        string zh = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../LibraryCore/Localization/zh-CN.json"));
        Check(Client.Envir.Assist.SelfBuffs.ContainsKey(Library.MagicType.SuperiorMagicShield) && zh.Contains("\"Superior Magic Shield\": \"魔光盾\"") && !zh.Contains("\"Tornado\": \"魔光盾\""),
            "assist: 魔光盾 (Superior Magic Shield, spell 233) is kept up, and the Chinese name is on the right spell");

        // ⑨ 命令和便签
        Client.Envir.Assist.SetQuietly(s => s.Notes = "沃玛三层 10 点刷\n记得买符");
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.Settings.Notes == "沃玛三层 10 点刷\n记得买符", "assist notes: the notepad is kept per character, line breaks included");
        Client.Envir.Assist.Set(s => s.Notes = "");
        string dialogSource = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../Client/Scenes/Views/AssistDialog.cs"));
        string aliases = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../ServerLibrary/Envir/Commands/CommandAliases.cs"));
        var sent = System.Text.RegularExpressions.Regex.Matches(dialogSource, "\"@([^\"]+)\"").Select(x => x.Groups[1].Value).Distinct().ToList();
        var unknown = sent.Where(c => c != "宠物技能" && !aliases.Contains($"[\"{c}\"]")).ToList();
        Check(sent.Count >= 8 && unknown.Count == 0 && dialogSource.Contains("\"@宠物技能\" + level")
              && new[] { 3, 5, 7, 10, 11, 13, 15 }.All(l => aliases.Contains($"[\"宠物技能{l}\"]")),
            "assist commands: every command button is a command the server knows" + (unknown.Count == 0 ? "" : " — unknown " + string.Join(", ", unknown)));

        Client.Envir.Assist.Load(null); // watching another player
        Client.Envir.Assist.Set(s => s.HealthNumbers = false);
        Client.Envir.Assist.Load("Tester");
        Check(Client.Envir.Assist.Settings.HealthNumbers, "assist: changes while watching someone are not saved into the last character's file");
        System.IO.File.WriteAllText(files[0], "{ not json");
        Client.Envir.Assist.Load("Tester");
        Check(!Client.Envir.Assist.Settings.HealthNumbers && Client.Envir.Assist.Settings.BuffTimes, "assist: a broken settings file gives the defaults instead of an error");
    }
    finally
    {
        Client.Envir.Assist.SetRules(null);
        System.IO.Directory.SetCurrentDirectory(before);
        try { System.IO.Directory.Delete(dir, true); } catch { }
    }
}

// Settings 技能光效: lasting spells (fire wall, tempest) fainter, without light, and still at the least level.
{
    int saved = Client.Envir.Config.SpellEffectLevel;
    Client.Envir.Config.SpellEffectLevel = 0;
    bool full = Client.Models.EffectQuality.LastingRate(0.55F) == 0.55F && Client.Models.EffectQuality.LastingLight && Client.Models.EffectQuality.LastingAnimated && Client.Models.EffectQuality.CastLight;
    Client.Envir.Config.SpellEffectLevel = 1;
    bool faint = Client.Models.EffectQuality.LastingRate(0.55F) < 0.3F && !Client.Models.EffectQuality.LastingLight && Client.Models.EffectQuality.LastingAnimated && Client.Models.EffectQuality.CastLight;
    Client.Envir.Config.SpellEffectLevel = 2;
    bool least = Client.Models.EffectQuality.LastingRate(0.55F) < 0.2F && Client.Models.EffectQuality.LastingRate(0.55F) > 0F && !Client.Models.EffectQuality.LastingAnimated && !Client.Models.EffectQuality.CastLight && Client.Models.EffectQuality.CastRate(0.7F) == 0.35F;
    Client.Envir.Config.SpellEffectLevel = 9;
    bool clamped = Client.Models.EffectQuality.Level == 2;
    bool savedDraw = Client.Envir.Config.DrawEffects;
    Client.Envir.Config.DrawEffects = false; Client.Envir.Config.SpellEffectLevel = 0;
    bool offShown = Client.Models.EffectQuality.Choice == 3; // "full" with effects off used to look like a broken setting
    Client.Models.EffectQuality.Choice = 1;
    bool pickOn = Client.Envir.Config.DrawEffects && Client.Envir.Config.SpellEffectLevel == 1 && Client.Models.EffectQuality.Choice == 1;
    Client.Models.EffectQuality.Choice = 3;
    bool pickOff = !Client.Envir.Config.DrawEffects && Client.Envir.Config.SpellEffectLevel == 1;
    Client.Envir.Config.DrawEffects = savedDraw;
    Check(offShown && pickOn && pickOff, $"skill effects choice: effects off shows as 关闭; picking a level turns effects on; 关闭 turns them off ({offShown} {pickOn} {pickOff})");
    Client.Envir.Config.SpellEffectLevel = saved;
    Check(full && faint && least && clamped, $"skill effects setting: full as before; faint halves lasting spells and drops their light; least keeps them visible but still, without effect lights ({full} {faint} {least} {clamped})");
}

// The day/night hint on the small map: the server's UTC times all move to the player's clock.
{
    string cycle = Client.Scenes.Views.MiniMapDialog.LocalDayCycle("[##GAME_TIME##] Current: Day (20:00–22:29) Next: Dusk (22:30–01:14)",
        new DateTime(2026, 12, 30, 21, 5, 0, DateTimeKind.Utc), TimeSpan.FromHours(8), true);
    Check(cycle == "[05:05] 现在：白天 (04:00–06:29) 接着：黄昏 (06:30–09:14)", $"the day and night hint shows the player's own clock ({cycle})");
}

// Times, buffs and currencies in the player's language.
{
    bool was = Library.GameText.Chinese;
    Library.GameText.Chinese = true;
    string[] zh = { Library.Functions.ToString(TimeSpan.FromSeconds(2), true), Library.Functions.ToString(new TimeSpan(1, 2, 30, 5), true), Library.Functions.ToString(TimeSpan.FromMinutes(1), true, true),
        Library.Functions.ToString(TimeSpan.Zero, true), Client.Scenes.Views.BuffDialog.BuffText("Magic Shield\n"), Client.Scenes.Views.BuffDialog.BuffText("Red Gem\n\nYour weapon gains a red aura.") };
    Library.GameText.Chinese = false;
    string en = Library.Functions.ToString(new TimeSpan(1, 2, 30, 5), true) + Client.Scenes.Views.BuffDialog.BuffText("Might\n");
    Library.GameText.Chinese = was;
    Check(string.Join("|", zh) == "2 秒|1 天 2 小时|1 分|0 秒|魔法盾\n|红宝石\n\n武器带有红色光环。" && en == "1 Day 2 HoursMight\n", $"lengths of time and buffs are Chinese in a Chinese client ({string.Join("|", zh).Replace("\n", "/")})");
}

// Remote desktop has one mode, its own size: the usual sizes that fit are offered too; a normal monitor's list stays as it is.
{
    var minimum = new System.Drawing.Size(1024, 768); var desktop = new System.Drawing.Size(2984, 1961);
    var remote = new System.Collections.Generic.List<System.Drawing.Size> { desktop };
    Shared.Rendering.DisplayModeManager.AddUsualSizes(remote, minimum, desktop);
    var normal = new System.Collections.Generic.List<System.Drawing.Size> { minimum, desktop };
    Shared.Rendering.DisplayModeManager.AddUsualSizes(normal, minimum, desktop);
    Check(remote.Contains(minimum) && remote.Contains(new System.Drawing.Size(1920, 1080)) && remote.Contains(desktop) && !remote.Contains(new System.Drawing.Size(3840, 2160))
        && remote.All(x => x.Width >= 1024) && normal.Count == 2, $"on a remote desktop, which has one mode, the usual window sizes can be chosen ({remote.Count})");
}

// A portrait monitor (1440×2560) lists the usual landscape game sizes that fit on it, not its own 1200×1600-like modes.
{
    var portrait = Shared.Rendering.DisplayModeManager.GetSupportedSizes(null, new System.Drawing.Size(1024, 768), new System.Drawing.Size(1440, 2560));
    var landscape = Shared.Rendering.DisplayModeManager.GetSupportedSizes(null, new System.Drawing.Size(1024, 768), new System.Drawing.Size(2560, 1440));
    Check(portrait.Count > 3 && portrait.All(x => x.Width > x.Height && x.Width <= 1440 && x.Width >= 1024) && portrait.Contains(new System.Drawing.Size(1440, 900))
          && landscape.Contains(new System.Drawing.Size(2560, 1440)),
        $"resolutions on a portrait monitor are landscape sizes that fit ({string.Join(", ", portrait.Select(x => $"{x.Width}x{x.Height}"))})");
}

// Auto potions by percent: 70% of the maximum, following it, and the potion that best fills the rest.
{
    bool math = Client.Envir.PotionPlan.Threshold(1000, 70) == 700 && Client.Envir.PotionPlan.Threshold(600, 70) == 420 // 凝血离魂 lowered the maximum
        && Client.Envir.PotionPlan.Threshold(1000, 0) == 0 && Client.Envir.PotionPlan.Threshold(1000, 100) == 990
        && Client.Envir.PotionPlan.PercentOf(450, 1000) == 45 && Client.Envir.PotionPlan.PercentOf(0, 1000) == 0;
    var potions = new[] { ("small", 50), ("medium", 150), ("big", 400), ("none", 0) };
    string forBig = Client.Envir.PotionPlan.Pick(potions, 1000, 700);   // 300 missing: the medium (the big one would waste 100)
    string forSmall = Client.Envir.PotionPlan.Pick(potions, 200, 140);  // 60 missing: the small one
    string tie = Client.Envir.PotionPlan.Pick(new[] { ("a", 100), ("b", 300) }, 400, 200); // 200 missing: the one that fits
    Check(math && forBig == "medium" && forSmall == "small" && tie == "a" && Client.Envir.PotionPlan.Pick(new[] { ("none", 0) }, 100, 70) == null
          && Client.Envir.PotionPlan.Pick(new[] { ("big", 400), ("huge", 900) }, 1000, 900) == "big", // all heal more than 100: the smallest
        $"auto potions by percent: 70% of the maximum follows it; a typed number becomes a percent; the biggest potion that wastes nothing (else the smallest) ({math} {forBig} {forSmall} {tie})");
}

// Auto potions by missing amount (缺多少喝什么): one row per potion, the biggest first, following the maximum.
{
    var plan = Client.Envir.PotionPlan.MissingRows(new[] { ("small", 100), ("big", 300), ("small", 100), ("huge", 2000), ("none", 0) }, 1000, 8);
    bool order = plan.Count == 2 && plan[0] == ("big", 300) && plan[1] == ("small", 100); // the huge one heals more than the maximum
    bool values = Client.Envir.PotionPlan.Value(Client.Envir.PotionPlan.Missing, 1000, 300) == 700
        && Client.Envir.PotionPlan.Value(Client.Envir.PotionPlan.Missing, 600, 300) == 300   // 凝血离魂 lowered the maximum: still "missing 300"
        && Client.Envir.PotionPlan.Value(Client.Envir.PotionPlan.Missing, 1200, 300) == 900  // level up
        && Client.Envir.PotionPlan.Value(Client.Envir.PotionPlan.Missing, 1000, 0) == 0
        && Client.Envir.PotionPlan.Value(Client.Envir.PotionPlan.Percent, 1000, 70) == 700
        && Client.Envir.PotionPlan.Value(Client.Envir.PotionPlan.Fixed, 1000, 450) == 450
        && Client.Envir.PotionPlan.Follow(Client.Envir.PotionPlan.Missing, 1000, 850) == 150  // typed 850: now "missing 150"
        && Client.Envir.PotionPlan.Follow(Client.Envir.PotionPlan.Percent, 1000, 600) == 60;
    bool limit = Client.Envir.PotionPlan.MissingRows(Enumerable.Range(1, 12).Select(i => ($"p{i}", i * 10)), 1000, 8).Count == 8;
    Check(order && values && limit, $"auto potions by missing amount: a row per potion, biggest first; 'missing 300' stays 300 missing when the maximum changes; a typed number becomes the amount ({order} {values} {limit})");
}

// P6-11 自动练技能: which spells can be practised, up to level 3, and the character level each training level needs.
{
    bool can = Client.Envir.Assist.CanPractise(Library.MagicType.FireBall, Library.MagicSchool.Fire, 0) && Client.Envir.Assist.PracticeNeedLevel(0, 7, 11, 16) == 7;
    bool next = Client.Envir.Assist.CanPractise(Library.MagicType.FireBall, Library.MagicSchool.Fire, 2) && Client.Envir.Assist.PracticeNeedLevel(2, 7, 11, 16) == 16;
    bool top = !Client.Envir.Assist.CanPractise(Library.MagicType.FireBall, Library.MagicSchool.Fire, 3);
    bool passive = !Client.Envir.Assist.CanPractise(Library.MagicType.Swordsmanship, Library.MagicSchool.Passive, 0)
                   && !Client.Envir.Assist.CanPractise(Library.MagicType.HalfMoon, Library.MagicSchool.Passive, 0)
                   && !Client.Envir.Assist.CanPractise(Library.MagicType.FireBall, Library.MagicSchool.Horse, 0)
                   && !Client.Envir.Assist.CanPractise((Library.ClientUserMagic)null)
                   && !Client.Envir.Assist.CanPractise(Library.MagicType.ShoulderDash, Library.MagicSchool.Active, 0)
                   && !Client.Envir.Assist.CanPractise(Library.MagicType.Teleportation, Library.MagicSchool.Active, 0);
    bool wild = Client.Envir.Assist.WildMonster("", false) && Client.Envir.Assist.WildMonster(null, false)
                && !Client.Envir.Assist.WildMonster("Someone", false) && !Client.Envir.Assist.WildMonster("", true);
    bool self = wild && Client.Envir.Assist.PractisedOnSelf(Library.MagicType.Heal) && Client.Envir.Assist.PractisedOnSelf(Library.MagicType.SummonSkeleton)
                && !Client.Envir.Assist.CanPractise(Library.MagicType.DanceOfSwallow, Library.MagicSchool.Active, 0) && Client.Envir.Assist.PractisedOnSelf(Library.MagicType.MagicShield)
                && !Client.Envir.Assist.PractisedOnSelf(Library.MagicType.FireBall);
    Check(can && next && top && passive && self, $"practising skills: a spell trains until level 3, each level needs its character level, passive, switch, horse and moving skills are left out, attack spells wait for a selected monster ({can} {next} {top} {passive} {self})");
}

// P6-13 系统消息记录: system lines, hints and announcements only, the last 300, newest first; switched off keeps nothing new.
{
    var A = Client.Envir.Assist.Settings;
    bool keep = A.LogSystem;
    var t = new DateTime(2026, 12, 28, 9, 30, 0);
    for (int i = 1; i <= 305; i++) Client.Envir.Assist.RecordSystemMessage($"line {i}", Library.MessageType.System, t);
    Client.Envir.Assist.RecordSystemMessage("whisper", Library.MessageType.WhisperIn, t);
    Client.Envir.Assist.RecordSystemMessage("hint", Library.MessageType.Hint, t);
    string text = Client.Envir.Assist.SystemLogText();
    string[] lines = text.Split("\r\n");
    bool kept = lines.Length == 300 && lines[0] == "[2026-12-28 09:30:00] hint" && lines[1].EndsWith("line 305") && lines[^1].EndsWith("line 7") && !text.Contains("whisper");
    A.LogSystem = false;
    Client.Envir.Assist.RecordSystemMessage("off", Library.MessageType.System, t);
    bool off = !Client.Envir.Assist.SystemLogText().Contains("off");
    A.LogSystem = keep;
    while (Client.Envir.Assist.SystemLogFile.TryDequeue(out _)) { } // not written by this check
    Check(kept && off, $"system message log: only system lines, hints and announcements, the last 300, newest first; off keeps nothing new ({kept} {off}, {lines.Length} lines)");
}

// Phase 10: the phones' first screen.
{
    string Server(string text) => PhoneStart.ParseServer(text, out string host, out int port) ? $"{host}|{port}" : "no";
    Check(Server(" 192.168.1.10 ") == "192.168.1.10|7000" && Server("play.example.com:7001") == "play.example.com|7001" && Server("") == "no" && Server("a b") == "no"
        && Server("host:0") == "no" && Server("host:x") == "no" && Server(null) == "no", "phones: a server address with or without a port; nonsense is refused");
    Check(PhoneStart.PatchSite("", "192.168.1.10:7001", "ios") == "http://192.168.1.10:7100/patch/ios/" && PhoneStart.PatchSite("https://cdn.example.com/p", "", "android") == "https://cdn.example.com/p/android/"
        && PhoneStart.PatchSite("http://h/patch/android/", "", "android") == "http://h/patch/android/" && PhoneStart.PatchSite("", "", "ios") == null && PhoneStart.PatchSite("ftp://h/", "h", "ios") == null,
        "phones: the update address is the one typed in, else the server's port 7100, with the phone's own folder");
}

// Phase 10: a phone installs the app the update brought only when it is another one.
{
    string folder = System.IO.Directory.CreateTempSubdirectory("PhoneStart").FullName, a = System.IO.Path.Combine(folder, "a"), b = System.IO.Path.Combine(folder, "b");
    System.IO.File.WriteAllText(a, "one");
    bool missing = PhoneStart.Differs(b, a);
    System.IO.File.WriteAllText(b, "one"); bool same = PhoneStart.Differs(b, a);
    System.IO.File.WriteAllText(b, "two"); bool other = PhoneStart.Differs(b, a);
    System.IO.File.WriteAllText(b, "longer"); bool longer = PhoneStart.Differs(b, a);
    Check(!missing && !same && other && longer, "phones: the app's new version is one with other contents; none or the same one is left alone");
    System.IO.Directory.Delete(folder, true);
}

// Phase 10: a notch at the right edge moves every button by its width.
{
    var ui = new System.Drawing.Size(1665, 768);
    var plain = Client.Scenes.Views.PhoneButtons.Layout(ui, 640); var notch = Client.Scenes.Views.PhoneButtons.Layout(ui, 640, 115);
    Check(plain.Zip(notch).All(p => p.First.Area.X - (p.First.Kind == Client.Scenes.Views.PhoneButtonKind.Stick ? 0 : 115) == p.Second.Area.X && p.First.Area.Y == p.Second.Area.Y) && notch.All(b => b.Area.Right <= ui.Width - 115), "phone buttons: they keep clear of a notch at the right edge");
}

// Phase 10: what phones differ in: the screen's shape, its picture format, who spells go to, what lies over the buttons.
{
    System.Drawing.Size Game(int w, int h) => WindowScaling.PhoneGameSize(new System.Drawing.Size(w, h));
    Check(Game(2400, 1080) == new System.Drawing.Size(1707, 768) && Game(1080, 2400) == new System.Drawing.Size(1707, 768) && Game(852, 393) == new System.Drawing.Size(1665, 768) && Game(1024, 768) == new System.Drawing.Size(1024, 768)
        && Game(1180, 820) == new System.Drawing.Size(1105, 768) && Game(1000, 1000) == new System.Drawing.Size(1024, 1024) && Game(0, 0) == new System.Drawing.Size(1024, 768), "phones: the game is laid out 768 high in the screen's shape, never narrower than 1024");
    bool F(Library.MagicType type) => Client.Scenes.Views.PhoneButtons.ForFriends(type);
    Check(F(Library.MagicType.Heal) && F(Library.MagicType.MassHeal) && F(Library.MagicType.Purification) && F(Library.MagicType.BloodLust) && F(Library.MagicType.MagicShield) && !F(Library.MagicType.FireBall) && !F(Library.MagicType.PoisonDust) && !F(Library.MagicType.ShoulderDash)
        && Client.Scenes.Views.PhoneButtons.ForTouched(Library.MagicType.Resurrection) && Client.Scenes.Views.PhoneButtons.ForTouched(Library.MagicType.SummonDead) && !Client.Scenes.Views.PhoneButtons.ForTouched(Library.MagicType.Heal),
        "phone buttons: healing, cleansing and helping spells stay with the player and friends, attacks do not");
    PlatformServices.Ending = true;
    bool closes = GameInput.CloseRequested();
    PlatformServices.Ending = false;
    Check(closes, "phones: when the system takes the game's screen away the game ends without asking");
}

// Phase 10: the phones' sound mixer.
{
    var mixer = new MixerAudio();
    byte[] Pcm(params short[] s) { var b = new byte[s.Length * 2]; Buffer.BlockCopy(s, 0, b, 0, b.Length); return b; }
    short[] Render(int frames) { var o = new short[frames * 2]; mixer.Render(o); return o; }

    var mono = mixer.CreateClip(PcmFormat.Pcm16(44100, 1), Pcm(1000, 2000, 3000)).CreateVoice();
    mono.Play(false);
    short[] monoHeard = Render(5);
    Check(monoHeard.SequenceEqual(new short[] { 1000, 1000, 2000, 2000, 3000, 3000, 0, 0, 0, 0 }) && !mono.IsPlaying && mono.Position == 0,
        "mixer: a mono sound plays once on both sides, then silence, and is back at its start");

    var stereo = mixer.CreateClip(PcmFormat.Pcm16(44100, 2), Pcm(100, -100, 200, -200)).CreateVoice();
    stereo.Play(true);
    bool loops = Render(4).SequenceEqual(new short[] { 100, -100, 200, -200, 100, -100, 200, -200 }) && stereo.IsPlaying;
    stereo.Volume = -10000;
    bool mute = Render(2).All(v => v == 0) && stereo.IsPlaying;
    stereo.Stop();
    Check(loops && mute && !stereo.IsPlaying, "mixer: a loop goes round with left and right kept apart; volume -10000 is silent but goes on");

    var half = mixer.CreateClip(PcmFormat.Pcm16(22050, 1), Pcm(0, 1000, 2000)).CreateVoice();
    half.Play(false);
    Check(Render(4).Where((_, i) => i % 2 == 0).SequenceEqual(new short[] { 0, 500, 1000, 1500 }), "mixer: a 22050 Hz sound plays at its own speed (points between are filled in)");
    half.Stop();

    // Music from the file must sound exactly as from memory: across the pieces read, round the loop, any format.
    {
        string wav = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zircon-mixer-" + Guid.NewGuid().ToString("N") + ".wav");
        bool same = true, freed = true, readOnce = true;
        foreach (var (rate, channels, bits) in new[] { (44100, 2, 16), (22050, 1, 16), (44100, 1, 8) })
        {
            var samples = new byte[150_000 / (channels * bits / 8) * (channels * bits / 8)]; new Random(7).NextBytes(samples);
            using (var w = new System.IO.BinaryWriter(System.IO.File.Create(wav)))
            {
                w.Write("RIFF"u8); w.Write(0); w.Write("WAVE"u8); w.Write("LIST"u8); w.Write(3); w.Write(new byte[4]); // an odd chunk first, with its padding
                w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate); w.Write(rate * channels * bits / 8); w.Write((short)(channels * bits / 8)); w.Write((short)bits);
                w.Write("data"u8); w.Write(samples.Length); w.Write(samples); w.Write("tail"u8); w.Write(0);
            }
            var format = new PcmFormat(PcmFormat.Pcm, rate, channels, bits, channels * bits / 8, rate * channels * bits / 8);
            var whole = mixer.CreateClip(format, samples).CreateVoice(); whole.Play(true); short[] expected = Render(350_000); whole.Stop();
            var clip = mixer.CreateStream(wav); var voice = clip.CreateVoice(); voice.Play(true); short[] heard = Render(350_000);
            same &= heard.SequenceEqual(expected) && heard.Any(v => v != 0);
            double pieces = 350_000.0 * rate / 44100 * channels * bits / 8 / samples.Length * 3; // 3 pieces each time round
            readOnce &= MixerAudio.PiecesRead(clip) <= pieces + 3;
            clip.Dispose();
            freed &= !voice.IsPlaying && Render(2).All(v => v == 0);
            using (System.IO.File.Open(wav, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None)) { } // throws while still open
        }
        System.IO.File.WriteAllText(wav, "no sound");
        bool refused = mixer.CreateStream(wav) == null;
        System.IO.File.Delete(wav);
        Check(same && freed && refused && readOnce, $"mixer: music played from its file sounds exactly as from memory, the file is let go afterwards (same {same}, each piece read once a round {readOnce}, freed {freed}, not a wav refused {refused})");
    }

    var eight = mixer.CreateClip(new PcmFormat(PcmFormat.Pcm, 44100, 1, 8, 1, 44100), new byte[] { 128, 255, 0 }).CreateVoice();
    eight.Play(false);
    Check(Render(3).Where((_, i) => i % 2 == 0).SequenceEqual(new short[] { 0, 32512, -32768 }), "mixer: 8-bit sounds");

    var loud = mixer.CreateClip(PcmFormat.Pcm16(44100, 1), Pcm(30000, -30000));
    IAudioVoice a = loud.CreateVoice(), b = loud.CreateVoice();
    a.Play(true); b.Play(true);
    bool clipped = Render(2).SequenceEqual(new short[] { 32767, 32767, -32768, -32768 });
    mixer.PlayInBackground = false; mixer.SetWindowFocused(false);
    bool hidden = Render(2).All(v => v == 0) && a.IsPlaying;
    mixer.SetWindowFocused(true);
    loud.Dispose();
    Check(clipped && hidden && a.IsDisposed && !b.IsPlaying && Render(2).All(v => v == 0), "mixer: loud sounds together stop at the limit; silent in the background when asked; a freed sound ends");
}

{
    long MB = 1L << 20;
    Check(PlatformServices.PhoneTextureMemory(2048 * MB) == 256 * MB && PlatformServices.PhoneTextureMemory(6000 * MB) == 600 * MB && PlatformServices.PhoneTextureMemory(16384 * MB) == 1024 * MB,
        "phones: pictures may take a tenth of the memory, 256 MB to 1 GB");
}

// Phase 10: the phone's corner with the portrait and the bars.
{
    var bad = new System.Collections.Generic.List<string>();
    foreach (var ui in new[] { new System.Drawing.Size(1024, 768), new System.Drawing.Size(1707, 768), new System.Drawing.Size(1214, 560), new System.Drawing.Size(2400, 1080), new System.Drawing.Size(800, 600) })
    {
        var p = Client.Scenes.Views.PhoneStatus.Layout(ui);
        var rows = new[] { p.Health, p.Mana, p.Focus, p.Experience, p.Mode };
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i].Right > p.Size.Width || rows[i].Bottom > p.Size.Height) bad.Add($"{ui}: row {i} outside");
            if (i > 0 && rows[i].Top < rows[i - 1].Bottom - (i == 4 ? 1 : 0)) bad.Add($"{ui}: row {i} on the one above");
        }
        if (p.Face.Width != p.Face.Height || p.Health.Left > p.Face.Right || p.Level.Bottom > p.Size.Height || !p.Level.IntersectsWith(p.Face)) bad.Add($"{ui}: the portrait");
        var stick = Client.Scenes.Views.PhoneButtons.Layout(ui, ui.Height).First(b => b.Kind == Client.Scenes.Views.PhoneButtonKind.Stick).Area;
        if (p.Size.Height + 6 > stick.Top || p.Size.Width + 6 > ui.Width / 2) bad.Add($"{ui}: too big");
    }
    Check(bad.Count == 0, $"phone status: portrait, level, bars and text fit beside each other and over the joystick on five screens {string.Join("; ", bad)}");
    var all = from job in Enum.GetValues<Library.MirClass>() from gender in Enum.GetValues<Library.MirGender>() select Client.Scenes.Views.PhoneStatus.Portrait(job, gender);
    Check(all.SequenceEqual(Enumerable.Range(650, 8)), "phone status: a portrait of its own for man and woman of each class");
    foreach (var ui in new[] { new System.Drawing.Size(1024, 768), new System.Drawing.Size(1707, 768), new System.Drawing.Size(955, 537), new System.Drawing.Size(2400, 1080), new System.Drawing.Size(800, 600) })
    {
        var buttons = Client.Scenes.Views.PhoneButtons.Layout(ui, ui.Height - ui.Height / 60);
        var places = Client.Scenes.Views.PhoneButtons.ChatPlaces(Client.Scenes.Views.PhoneButtons.ChatArea(ui, buttons), 2);
        foreach (var chat in places)
        {
            if (chat.Width < 200 || chat.Height < 50 || chat.Left < 0 || chat.Bottom > ui.Height || chat.Top < ui.Height / 3) bad.Add($"{ui}: chat {chat}");
            foreach (var b in buttons) if (b.Area.IntersectsWith(chat)) bad.Add($"{ui}: chat {chat} on {b.Kind}{b.Index}");
        }
        if (places[0].IntersectsWith(places[1])) bad.Add($"{ui}: one chat on the other");
        var row = buttons.Where(b => b.Kind is Client.Scenes.Views.PhoneButtonKind.Actions or Client.Scenes.Views.PhoneButtonKind.Chat or Client.Scenes.Views.PhoneButtonKind.PickUp or Client.Scenes.Views.PhoneButtonKind.SkillSet).ToList();
        if (row.Count != 4 || row.Max(b => b.Area.Bottom) > buttons.Where(b => b.Kind == Client.Scenes.Views.PhoneButtonKind.Skill).Min(b => b.Area.Top) || row.Min(b => b.Area.Left) < ui.Width / 2 || row.Min(b => b.Area.Top) < 186) bad.Add($"{ui}: menu, chat, pick up and spell set are not over the spells, under the minimap");
    }
    Check(bad.Count == 0, $"phone: the chat stands at the bottom off every button; menu, chat, pick up and spell set over the spells {string.Join("; ", bad)}");
}

// Phase 10: the phone's buttons fit every screen shape and never overlap.
{
    var bad = new System.Collections.Generic.List<string>();
    foreach (var (ui, bar) in new[] { (new System.Drawing.Size(1024, 768), 100), (new System.Drawing.Size(1707, 768), 172), (new System.Drawing.Size(1365, 614), 120), (new System.Drawing.Size(2400, 1080), 400), (new System.Drawing.Size(800, 600), 120) })
    {
        var places = Client.Scenes.Views.PhoneButtons.Layout(ui, ui.Height - bar);
        for (int i = 0; i < places.Count; i++)
        {
            var area = places[i].Area;
            bool stick = places[i].Kind == Client.Scenes.Views.PhoneButtonKind.Stick;
            if (stick ? area.Right > ui.Width / 3 || area.Left < 0 : area.Left < ui.Width / 3) bad.Add($"{ui} {places[i].Kind}{places[i].Index} {area} on the wrong side");
            if (area.Width != area.Height || area.Right > ui.Width || area.Top < 0 || area.Bottom > ui.Height - bar) bad.Add($"{ui} {places[i].Kind}{places[i].Index} {area} outside");
            for (int j = 0; j < i; j++) if (Math.Sqrt(Math.Pow(area.X + area.Width / 2.0 - places[j].Area.X - places[j].Area.Width / 2.0, 2) + Math.Pow(area.Y + area.Height / 2.0 - places[j].Area.Y - places[j].Area.Height / 2.0, 2)) < (area.Width + places[j].Area.Width) / 2.0 + 1) bad.Add($"{ui} {places[i].Kind}{places[i].Index} on {places[j].Kind}{places[j].Index}");
        }
        if (places.Count(x => x.Kind == Client.Scenes.Views.PhoneButtonKind.Skill) != 8 || places.Count != 18) bad.Add($"{ui}: {places.Count} buttons");
    }
    // A 6-inch phone's glass is about 68 mm high: what hits a button is at least 6.5 mm across there, and between two the nearer is meant.
    var phone = Client.Scenes.Views.PhoneButtons.Layout(new System.Drawing.Size(1214, 560), 494).Select(x => (x.Kind, x.Area)).ToList();
    bool Small(Client.Scenes.Views.PhoneButtonKind kind) => kind is Client.Scenes.Views.PhoneButtonKind.Actions or Client.Scenes.Views.PhoneButtonKind.Chat or Client.Scenes.Views.PhoneButtonKind.PickUp or Client.Scenes.Views.PhoneButtonKind.SkillSet;
    double smallest = phone.Min(x => x.Area.Width * (Small(x.Kind) ? 1.5 : 1.3)) * 68.0 / 560; // they are drawn smaller than they are hit
    int Pick(double x, double y) => Client.Scenes.Views.PhoneButtons.Pick(phone, new System.Drawing.Point((int)Math.Round(x), (int)Math.Round(y)));
    double CX(int i) => phone[i].Area.X + phone[i].Area.Width / 2.0; double CY(int i) => phone[i].Area.Y + phone[i].Area.Height / 2.0;
    bool nearer = Enumerable.Range(0, phone.Count).All(i => Pick(CX(i), CY(i)) == i);
    for (int i = 4; i < 8; i++) nearer &= Pick(CX(i) * 0.55 + CX(i + 1) * 0.45, CY(i) * 0.55 + CY(i + 1) * 0.45) == i && Pick(CX(i) * 0.45 + CX(i + 1) * 0.55, CY(i) * 0.45 + CY(i + 1) * 0.55) == i + 1;
    Check(smallest >= 6.5 && nearer && Pick(600, 100) == -1, $"phone buttons: big enough for a thumb (the smallest {smallest:0.0} mm on a 6-inch phone), and between two the nearer one is pressed");
    var circles = phone.Where(x => x.Kind != Client.Scenes.Views.PhoneButtonKind.Stick).Select(x => x.Area).ToList();
    var beltAt = new System.Drawing.Rectangle(circles.Min(c => c.Left) - 20, 430, 60, 50);
    System.Drawing.Point aside = Client.Scenes.Views.PhoneButtons.Beside(beltAt, circles), stays = Client.Scenes.Views.PhoneButtons.Beside(new System.Drawing.Rectangle(300, 430, 60, 50), circles);
    var wideBelt = new System.Drawing.Rectangle(100, 430, 1000, 50);
    System.Drawing.Point over = Client.Scenes.Views.PhoneButtons.Beside(wideBelt, circles);
    Check(aside.Y == 430 && !circles.Any(c => c.IntersectsWith(new System.Drawing.Rectangle(aside, beltAt.Size))) && stays == new System.Drawing.Point(300, 430) && !circles.Any(c => c.IntersectsWith(new System.Drawing.Rectangle(over, wideBelt.Size))),
        $"phone buttons: the belt's window keeps off them ({aside}, {stays}, {over})");
    Check(bad.Count == 0, $"phone buttons: 17 on the right, the joystick on the left, above the main bar, none on another, on five screen shapes {string.Join("; ", bad)}");
}

// Phase 10: a phone's interface scale.
{
    int S(int w, int h) => Client.Platform.WindowScaling.PhoneUIScale(new System.Drawing.Size(w, h));
    Check(S(1365, 768) == 133 && S(1664, 768) == 137 && S(1024, 768) == 100, $"phones: words as big as the main bar and the highest windows allow (16:9 {S(1365, 768)}%, 19.5:9 {S(1664, 768)}%, 4:3 {S(1024, 768)}%)");

    var (size, ui, phone) = (Client.Envir.Config.GameSize, Client.Envir.Config.UIScalePercent, Client.Envir.Config.PhoneUIScalePercent);
    int At(int w) { Client.Envir.CEnvir.FollowPhoneUIScale(new System.Drawing.Size(w, 768)); return Client.Envir.Config.UIScalePercent; }
    (Client.Envir.Config.UIScalePercent, Client.Envir.Config.PhoneUIScalePercent) = (100, 0);
    int first = At(1651), grown = At(1365);
    Client.Envir.Config.UIScalePercent = 100;
    int own = At(1651);
    (Client.Envir.Config.UIScalePercent, Client.Envir.Config.PhoneUIScalePercent) = (150, 0);
    int before = At(1651);
    (Client.Envir.Config.GameSize, Client.Envir.Config.UIScalePercent, Client.Envir.Config.PhoneUIScalePercent) = (size, ui, phone);
    Check((first, grown, own, before) == (137, 133, 100, 150), $"phones: the interface scale follows the screen until the player picks one ({first}, {grown}, {own}, {before})");
}

// Memory: a library's pictures and a map's cells are made when asked for, with the file's values.
{
    var bytes = new System.IO.MemoryStream(); var writer = new System.IO.BinaryWriter(bytes);
    writer.Write(150);
    bool Holds(int i) => i % 3 == 1 || i is 63 or 64 or 149;
    for (int i = 0; i < 150; i++)
    {
        writer.Write(Holds(i));
        if (!Holds(i)) continue;
        writer.Write(1000 + i); foreach (int v in new[] { i, i + 1, -i, i + 2 }) writer.Write((short)v);
        writer.Write((byte)7); for (int k = 0; k < 6; k++) writer.Write((short)(i + k));
    }
    writer.Write(12345);
    byte[] header = bytes.ToArray();
    var reader = new System.IO.BinaryReader(new System.IO.MemoryStream(header)); reader.ReadInt32();
    var table = new Shared.Rendering.MirImageTable(header, reader, 150, 0, "Test");
    bool behind = reader.ReadInt32() == 12345, none = table.Made().Count == 0;
    bool right = true;
    foreach (int i in new[] { 149, 64, 63, 1, 0, 100, 2, 148 })
    {
        var image = table[i];
        right &= table.Has(i) == Holds(i) && (image != null) == Holds(i)
            && (image == null || (image.Index, image.Position, (int)image.Width, (int)image.OffSetX, (int)image.OverlayHeight, image.OwnerName) == (i, 1000 + i, i, -i, i + 5, "Test") && image == table[i]);
    }
    int made = table.Made().Count;
    table.MarkHd();
    Check(behind && none && right && made == 6 && table[149].IsHd && table[4].IsHd && !table.Has(-1) && !table.Has(150),
        $"memory: a library makes a picture's object when it is asked for, with the file's values (none at first {none}, right {right}, {made} made, HD marked later too)");

    var file = new byte[28 + 2 * 1 * 3 + 5 * 3 * 14]; file[22] = 5; file[24] = 3; // 5 x 3 cells, ground for 2 x 1
    file[28 + 3] = 9; file[28 + 4] = 44; // the ground of 2,0
    int at = 28 + 6 + (2 * 3 + 1) * 14; // cell 2,1
    file[at] = 3; file[at + 1] = 5; file[at + 2] = 0x92; file[at + 3] = 11; file[at + 4] = 12; file[at + 5] = 20; file[at + 7] = 30; file[at + 12] = 0xF3;
    var cells = new Client.Scenes.Views.MapCells(file);
    bool open = !cells.Blocked(2, 1) && cells.Blocked(4, 2);
    var cell = cells[2, 1]; cell.Flag = true;
    Check(open && cells.Blocked(2, 1) && cells[2, 1] == cell && (cells[2, 0].BackFile, cells[2, 0].BackImage, cells[4, 2].BackFile) == (9, 44, 0)
          && (cell.MiddleAnimationFrame, cell.FrontAnimationFrame, cell.FrontFile, cell.MiddleFile, cell.MiddleImage, cell.FrontImage, cell.Light) == (5, 0x82, 11, 12, 21, 31, 6),
        "memory: a map makes a cell when it is asked for, with the file's values, and keeps it");
}

// Phase 10: the joystick.
{
    var area = new System.Drawing.Rectangle(100, 100, 200, 200);
    string Push(int x, int y) => Client.Scenes.Views.PhoneButtons.StickPush(area, new System.Drawing.Point(x, y)) is { } p ? $"{Client.Scenes.Views.PhoneButtons.DirectionOf(p.Angle)} {(p.Run ? "run" : "walk")}" : "rest";
    string got = string.Join(", ", Push(205, 195), Push(200, 160), Push(200, 60), Push(290, 200), Push(270, 270), Push(200, 290), Push(120, 200), Push(130, 130), Push(190, 60));
    Check(got == "rest, Up walk, Up run, Right run, DownRight run, Down run, Left run, UpLeft run, Up run", $"joystick: rests in the middle, walks a little out, runs further out, in eight directions ({got})");
    Check(Client.Scenes.Views.PhoneButtons.Hits(area, new System.Drawing.Point(200, 101)) && !Client.Scenes.Views.PhoneButtons.Hits(area, new System.Drawing.Point(105, 105)), "phone buttons: a round button is touched on its circle, not in its square's corners");
}

// Phase 10: a finger as the mouse.
{
    var sent = new System.Collections.Generic.List<string>();
    bool map = true;
    TouchInput touch = null;
    DateTime start = new DateTime(2026, 12, 29, 21, 0, 0);
    void New() { sent.Clear(); touch = new TouchInput((x, button, at, clicks) => sent.Add($"{x} {button} {at.X},{at.Y} {clicks}"), () => map) { Slip = 16 }; }
    string Sent() => string.Join("; ", sent);
    System.Drawing.Point P(int x, int y) => new(x, y);

    New();
    touch.Down(1, P(50, 60), start); touch.Up(1, P(52, 60), start.AddMilliseconds(80));
    bool waits = Sent() == "Move None 50,60 0";
    touch.Tick(start.AddMilliseconds(90)); // the game now sees what is under the finger
    bool still = sent.Count == 1;
    touch.Tick(start.AddMilliseconds(106)); bool pressed = sent.Count == 2;
    touch.Tick(start.AddMilliseconds(122)); touch.Tick(start.AddMilliseconds(140));
    Check(waits && still && pressed && Sent() == "Move None 50,60 0; Down Left 50,60 1; Click Left 50,60 1; Up Left 50,60 1", $"touch: a tap is a left click, pressed a frame after the move and let go a frame later ({Sent()})");

    touch.Down(1, P(51, 61), start.AddMilliseconds(200)); touch.Up(1, P(51, 61), start.AddMilliseconds(260));
    for (int i = 0; i < 4; i++) touch.Tick(start.AddMilliseconds(270 + i * 16));
    Check(sent.Contains("Click Left 51,61 2"), "touch: two quick taps are a double click");

    New();
    bool hintBefore = touch.ShowsHint(start);
    touch.Down(1, P(5, 5), start); bool hintHeld = touch.ShowsHint(start.AddSeconds(9));
    touch.Up(1, P(5, 5), start.AddSeconds(9));
    Check(!hintBefore && hintHeld && touch.ShowsHint(start.AddSeconds(10)) && !touch.ShowsHint(start.AddSeconds(11.5)), "touch: a hint goes two seconds after the finger left");

    New(); map = true;
    touch.Down(1, P(100, 100), start); touch.Tick(start.AddMilliseconds(100)); touch.Tick(start.AddMilliseconds(260));
    touch.Move(1, P(300, 100), start.AddMilliseconds(300)); touch.Move(2, P(9, 9), start.AddMilliseconds(310)); touch.Up(1, P(300, 100), start.AddMilliseconds(900));
    Check(Sent() == "Move None 100,100 0; Down Right 100,100 1; Move Right 300,100 0; Up Right 300,100 1", $"touch: a finger held on the map runs (right button) and follows the finger; a second finger does nothing ({Sent()})");

    New(); map = true;
    var buttonsHit = new System.Collections.Generic.List<int>();
    var buttonMoves = new System.Collections.Generic.List<string>();
    touch.Button = (finger, at) => { if (at.X < 900) return false; buttonsHit.Add(at.X); return true; };
    touch.ButtonMove = (finger, at) => buttonMoves.Add($"{finger}>{at.X}"); touch.ButtonUp = finger => buttonMoves.Add(finger == null ? "all" : $"{finger} up");
    touch.Down(1, P(100, 100), start); touch.Tick(start.AddMilliseconds(300));
    touch.Down(2, P(950, 700), start.AddMilliseconds(400)); touch.Move(2, P(960, 700), start.AddMilliseconds(420)); touch.Up(2, P(960, 700), start.AddMilliseconds(450));
    touch.Move(1, P(200, 100), start.AddMilliseconds(500));
    touch.Down(2, P(955, 700), start.AddMilliseconds(600)); touch.Up(2, P(955, 700), start.AddMilliseconds(650));
    touch.Up(1, P(200, 100), start.AddMilliseconds(900));
    Check(buttonsHit.SequenceEqual(new[] { 950, 955 }) && Sent() == "Move None 100,100 0; Down Right 100,100 1; Move Right 200,100 0; Up Right 200,100 1",
        $"touch: a second finger presses the buttons while the first keeps running ({Sent()})");
    touch.Down(3, P(990, 700), start.AddMilliseconds(950)); touch.Cancel(); touch.Move(3, P(995, 700), start.AddMilliseconds(960));
    Check(string.Join(" ", buttonMoves) == "2>960 2 up 2 up all", $"touch: a button's finger is followed until it leaves or the window loses focus ({string.Join(" ", buttonMoves)})");

    New(); map = false;
    touch.Down(1, P(10, 10), start); touch.Move(1, P(15, 10), start.AddMilliseconds(50)); bool slip = sent.Count == 1;
    touch.Move(1, P(60, 10), start.AddMilliseconds(100)); touch.Up(1, P(80, 10), start.AddMilliseconds(200));
    Check(slip && Sent() == "Move None 10,10 0; Down Left 10,10 1; Move Left 60,10 0; Click Left 80,10 1; Up Left 80,10 1", $"touch: on a window a finger drags with the left button ({Sent()})");

    New();
    var scrolled = new System.Collections.Generic.List<int>();
    touch.Scroll = at => at.X < 500 ? scrolled.Add : null;
    touch.Down(1, P(10, 100), start); touch.Move(1, P(12, 60), start.AddMilliseconds(100)); touch.Tick(start.AddMilliseconds(900)); touch.Move(1, P(90, 30), start.AddMilliseconds(950)); touch.Up(1, P(90, 30), start.AddMilliseconds(990));
    for (int i = 0; i < 4; i++) touch.Tick(start.AddMilliseconds(1000 + i * 16));
    bool scrolls = scrolled.SequenceEqual(new[] { -40, -70 }) && Sent() == "Move None 10,100 0";
    touch.Down(1, P(10, 100), start.AddSeconds(2)); touch.Move(1, P(80, 105), start.AddSeconds(2.1)); touch.Up(1, P(80, 105), start.AddSeconds(2.2));
    touch.Down(1, P(600, 100), start.AddSeconds(3)); touch.Move(1, P(600, 60), start.AddSeconds(3.1)); touch.Up(1, P(600, 60), start.AddSeconds(3.2));
    Check(scrolls && scrolled.Count == 2 && Sent().Contains("Down Left 10,100") && Sent().Contains("Down Left 600,100"), $"touch: a finger dragged up or down scrolls and clicks nothing; sideways, or where nothing scrolls, it drags ({string.Join(",", scrolled)}; {Sent()})");
    touch.Scroll = null;

    New();
    touch.Down(1, P(10, 10), start); touch.Tick(start.AddMilliseconds(300)); bool early = sent.Count == 1;
    for (int i = 0; i < 4; i++) touch.Tick(start.AddMilliseconds(510 + i * 16));
    touch.Up(1, P(10, 10), start.AddMilliseconds(700)); touch.Tick(start.AddMilliseconds(720));
    Check(early && Sent() == "Move None 10,10 0; Down Right 10,10 1; Click Right 10,10 1; Up Right 10,10 1", $"touch: a finger held still on a window is one right click ({Sent()})");

    // A tap beside a button goes to it; a drag or a held finger stays where the finger is.
    New(); map = false; touch.Aim = at => at.X < 100 ? P(at.X + 12, at.Y) : at;
    touch.Down(1, P(50, 60), start); touch.Move(1, P(53, 60), start.AddMilliseconds(40)); touch.Up(1, P(53, 60), start.AddMilliseconds(80));
    for (int i = 0; i < 4; i++) touch.Tick(start.AddMilliseconds(90 + i * 16));
    string tapped = Sent(); sent.Clear();
    touch.Down(1, P(50, 60), start.AddSeconds(2)); touch.Move(1, P(50, 90), start.AddSeconds(2.1)); touch.Up(1, P(50, 95), start.AddSeconds(2.2));
    string dragged = Sent(); sent.Clear(); map = true;
    touch.Down(1, P(50, 60), start.AddSeconds(4)); touch.Tick(start.AddSeconds(4.3)); touch.Move(1, P(80, 60), start.AddSeconds(4.4)); touch.Up(1, P(80, 60), start.AddSeconds(4.5));
    Check(tapped == "Move None 62,60 0; Down Left 62,60 1; Click Left 62,60 1; Up Left 62,60 1"
        && dragged == "Move None 62,60 0; Move None 50,60 0; Down Left 50,60 1; Move Left 50,90 0; Click Left 50,95 1; Up Left 50,95 1"
        && Sent() == "Move None 62,60 0; Move None 50,60 0; Down Right 50,60 1; Move Right 80,60 0; Up Right 80,60 1", $"touch: only a tap goes to the button beside the finger ({tapped} | {dragged} | {Sent()})");

    New(); map = true;
    touch.Down(1, P(10, 10), start); touch.Tick(start.AddMilliseconds(300)); touch.Cancel(); touch.Up(1, P(10, 10), start.AddMilliseconds(400));
    Check(Sent() == "Move None 10,10 0; Down Right 10,10 1; Up Right 10,10 1", "touch: losing the window's focus lets go once");

    System.Drawing.Size talk = new(355, 190), low = new(960, 540), bagWide = new(247, 0);
    System.Drawing.Point fits = Client.Scenes.Views.NPCDialog.Beneath(talk, new System.Drawing.Size(300, 200), low, bagWide.Width, false), fitsRight = Client.Scenes.Views.NPCDialog.Beneath(talk, new System.Drawing.Size(300, 200), low, bagWide.Width, true);
    System.Drawing.Point goodsAt = Client.Scenes.Views.NPCDialog.Beneath(talk, new System.Drawing.Size(230, 380), low, bagWide.Width, false), wideAt = Client.Scenes.Views.NPCDialog.Beneath(talk, new System.Drawing.Size(490, 380), low, bagWide.Width, false);
    Check(fits == new System.Drawing.Point(0, 190) && fitsRight == new System.Drawing.Point(55, 190) && goodsAt == new System.Drawing.Point(355, 0) && wideAt == new System.Drawing.Point(0, 160),
        $"a shopkeeper's window shows its buttons on a low screen ({fits} {fitsRight} {goodsAt} {wideAt})");
}

Console.WriteLine(failures == 0 ? $"Passed {checks} client platform checks." : $"{failures} of {checks} client platform checks failed.");
return failures == 0 ? 0 : 1;
