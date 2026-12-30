// T-EDIT (ROADMAP P4-3): the client's own text editor. Part 1: TextEditModel against the WinForms TextBox rules the game
// relied on. Part 2: a DXTextBox with the own editor in an off-screen game window (keys, mouse, focus, drawing); writes
// text-edit-gdi.png and text-edit-skia.png next to the program.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Client;
using Client.Controls;
using Client.Envir;
using Client.Envir.Translations;
using Client.Platform;
using Library;
using Shared.Rendering;
using R = Shared.Rendering.RenderingPipelineManager;
using KeyEventArgs = Client.Platform.MirKeyEventArgs;
using KeyPressEventArgs = Client.Platform.MirKeyPressEventArgs;
using MouseEventArgs = Client.Platform.MirMouseEventArgs;

int checks = 0, failures = 0;
void Check(bool ok, string what)
{
    checks++;
    if (!ok) failures++;
    Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
}

var clip = new FakeClipboard();
TextEditModel New(string text = "", bool multi = false) { var m = new TextEditModel { Clipboard = clip, Multiline = multi, AcceptsReturn = multi }; m.Text = text; return m; }
void Type(TextEditModel m, string s) { foreach (char c in s) m.KeyChar(c); }

var m = New();
int changed = 0; m.Changed += () => changed++;
Type(m, "Hello");
Check(m.Text == "Hello" && m.Caret == 5 && changed == 5, "typing adds characters at the caret");
m.KeyDown(MirKeys.Left, false, false); m.KeyDown(MirKeys.Left, false, false); Type(m, "X");
Check(m.Text == "HelXlo" && m.Caret == 4, "the caret moves left and typing inserts there");
m.KeyChar('\b');
Check(m.Text == "Hello" && m.Caret == 3, "Backspace deletes before the caret");
m.KeyDown(MirKeys.Delete, false, false);
Check(m.Text == "Helo" && m.Caret == 3, "Delete deletes after the caret");
m.KeyDown(MirKeys.Home, false, false);
Check(m.Caret == 0, "Home goes to the start");
m.KeyDown(MirKeys.End, true, false);
Check(m.SelectionStart == 0 && m.SelectionLength == 4, "Shift+End selects to the end");
Type(m, "Z");
Check(m.Text == "Z" && m.Caret == 1 && m.SelectionLength == 0, "typing replaces the selection");

m = New("abc def");
Check(m.Caret == 0 && m.SelectionLength == 0, "setting Text puts the caret at the start (as WinForms)");
m.SelectAll();
Check(m.SelectionStart == 0 && m.SelectionLength == 7, "SelectAll");
m.KeyDown(MirKeys.Right, false, false);
Check(m.Caret == 7 && m.SelectionLength == 0, "Right with a selection goes to its end");
m.KeyDown(MirKeys.Left, false, true);
Check(m.Caret == 4, "Ctrl+Left goes to the start of the word");
m.KeyDown(MirKeys.Left, false, true);
Check(m.Caret == 0, "again: the previous word");
m.KeyDown(MirKeys.Right, false, true);
Check(m.Caret == 4, "Ctrl+Right goes past the word and its space");
m.KeyDown(MirKeys.End, false, false); m.KeyDown(MirKeys.Back, false, true);
Check(m.Text == "abc " && m.Caret == 4, "Ctrl+Backspace deletes the word before the caret");

// Limits and single line.
m = New(); m.MaxLength = 5;
Type(m, "1234567");
Check(m.Text == "12345", "MaxLength stops typing");
m.Text = "123456789";
Check(m.Text == "123456789", "MaxLength does not limit setting Text (as WinForms)");
m = New(); m.MaxLength = 4; clip.Text = "abcdef";
m.KeyDown(MirKeys.V, false, true);
Check(m.Text == "abcd", "a paste is cut to MaxLength");
m = New(); clip.Text = "first line\r\nsecond line";
m.KeyDown(MirKeys.V, false, true);
Check(m.Text == "first line", "a single-line box pastes the first line only");
Type(m, "\r");
Check(m.Text == "first line", "Enter does nothing in a single-line box");
m.KeyDown(MirKeys.Up, false, false);
Check(!m.KeyDown(MirKeys.Up, false, false), "Up is passed on in a single-line box (the chat uses it for history)");

// Multi-line.
m = New("", multi: true);
Type(m, "one\rtwo");
Check(m.Text == "one\r\ntwo" && m.Caret == 8, "Enter adds a line break (\\r\\n, as the WinForms box) in a multi-line box");
m.KeyDown(MirKeys.Home, false, false);
Check(m.Caret == 5, "Home goes to the start of the line");
m.KeyChar('\b');
Check(m.Text == "onetwo" && m.Caret == 3, "Backspace removes the whole line break");
m.MoveVertically = (i, d) => d < 0 ? 0 : m.Text.Length;
Check(m.KeyDown(MirKeys.Up, false, false) && m.Caret == 0, "Up uses the view's line layout");

// Clipboard, password, read only, undo.
m = New("secret"); m.SelectAll(); clip.Text = "";
m.KeyDown(MirKeys.C, false, true);
Check(clip.Text == "secret", "Ctrl+C copies the selection");
m.KeyDown(MirKeys.X, false, true);
Check(m.Text == "" && clip.Text == "secret", "Ctrl+X cuts");
m.KeyDown(MirKeys.Z, false, true);
Check(m.Text == "secret", "Ctrl+Z undoes");
m.Password = true; m.SelectAll(); clip.Text = "";
Check(!m.KeyDown(MirKeys.C, false, true) && clip.Text == "" && m.DisplayText == "●●●●●●", "a password box shows marks and never copies");
m.ReadOnly = true;
Type(m, "x"); m.KeyChar('\b');
Check(m.Text == "secret", "a read-only box ignores typing");

// Chinese and characters outside the BMP.
m = New();
Type(m, "中文"); m.Insert("😀");
Check(m.Text == "中文😀" && m.Caret == 4, "Chinese (from the IME) and a surrogate pair insert");
m.KeyDown(MirKeys.Left, false, false);
Check(m.Caret == 2, "Left steps over a surrogate pair as one character");
m.KeyDown(MirKeys.End, false, false); m.KeyChar('\b');
Check(m.Text == "中文", "Backspace removes a surrogate pair whole");
m = New(); m.MaxLength = 3; m.Insert("ab😀");
Check(m.Text == "ab", "a pair cut by MaxLength is not split");
Check(!m.KeyChar('\x01') && !m.KeyChar('\t'), "control characters and Tab are not inserted");

// ---------------- Part 2: the own editor inside a DXTextBox ----------------
System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);
ConfigReader.ConfigObjects[typeof(EnglishMessages)] = new EnglishMessages();
ConfigReader.ConfigObjects[typeof(ChineseMessages)] = new ChineseMessages();
Config.WindowScalePercent = Config.UIScalePercent = 100;
PlatformServices.OwnTextEditor = true;
PlatformServices.Clipboard = clip;

using var form = new TargetForm { ShowInTaskbar = false, ClientSize = new Size(1024, 768) };
CEnvir.Target = form;
PlatformServices.Window = form;
using var session = R.CreateSession(RenderingPipelineIds.SilkDXD3D11,
    new RenderingPipelineContext(form, new RenderingHostSettings
    {
        GameSize = form.ClientSize,
        GetActiveSceneSize = () => form.ClientSize,
        VSync = false,
        SaveException = ex => throw new Exception("Render failed", ex),
    }));
using var scene = new TestScene(form.ClientSize);
DXControl.ActiveScene = scene;
CEnvir.Now = DateTime.Now;

void Press(DXTextBox box, string s) { foreach (char c in s) box.OwnKeyPress(new KeyPressEventArgs(c)); }
KeyEventArgs Key(DXTextBox box, MirKeys key) { var e = new KeyEventArgs(key); box.OwnKeyDown(e); box.OwnKeyUp(new KeyEventArgs(key)); return e; }
MouseEventArgs Mouse(int x, int y, MirMouseButtons b = MirMouseButtons.Left) => new MouseEventArgs(b, 1, x, y, 0);

var one = new DXTextBox { Parent = scene, Location = new Point(100, 100), Size = new Size(220, 20), IsVisible = true };
var two = new DXTextBox { Parent = scene, Location = new Point(100, 140), Size = new Size(220, 20), IsVisible = true };
Check(one.UsesOwnEditor && one.TextBox.GetType().Name == "OwnTextInput", "a DXTextBox uses the own editor when it is switched on");
Check(one.Size.Height > 8 && one.Size.Height < 30, $"a single-line box takes its height from the font ({one.Size.Height})");
int textChanged = 0; one.InputTextChanged += (o, e) => textChanged++;
one.SetFocus();
Check(DXTextBox.ActiveTextBox == one, "SetFocus gives the box focus");
Press(one, "Hello 世界");
Check(one.TextBox.Text == "Hello 世界" && textChanged == 8, "key presses (and IME text) go into the box and raise InputTextChanged");
int enters = 0; one.InputKeyDown += (o, e) => { if (e.KeyCode == MirKeys.Enter) { enters++; e.Handled = true; } };
Key(one, MirKeys.Enter); one.OwnKeyPress(new KeyPressEventArgs('\r'));
Check(enters == 1 && one.TextBox.Text == "Hello 世界", "callers see InputKeyDown (the chat's Enter) and Enter adds nothing to a single line");
Key(one, MirKeys.Home);
Check(one.TextBox.SelectionStart == 0, "Home moves the caret");
Key(one, MirKeys.Tab);
Check(DXTextBox.ActiveTextBox == two, "Tab moves to the next text box");
two.OwnKeyDown(new KeyEventArgs(MirKeys.Tab | MirKeys.Shift)); one.OwnKeyUp(new KeyEventArgs(MirKeys.Tab));
Check(DXTextBox.ActiveTextBox == one, "Shift+Tab moves back");
Check(one.TextBox.SelectionLength == one.TextBox.TextLength, "focusing by Tab selects all (as SetFocus did)");

// Mouse: click positions the caret, a drag selects, a double click selects all.
CEnvir.Now = DateTime.Now.AddSeconds(5);
one.OnMouseDown(Mouse(one.DisplayArea.Left + 2, one.DisplayArea.Top + 8)); one.OnMouseUp(Mouse(one.DisplayArea.Left + 2, one.DisplayArea.Top + 8));
Check(one.TextBox.SelectionStart == 0 && one.TextBox.SelectionLength == 0, "a click at the left puts the caret at the start");
CEnvir.Now = DateTime.Now.AddSeconds(10);
one.OnMouseDown(Mouse(one.DisplayArea.Left + 2, one.DisplayArea.Top + 8));
one.OnMouseMove(Mouse(one.DisplayArea.Right - 2, one.DisplayArea.Top + 8));
one.OnMouseUp(Mouse(one.DisplayArea.Right - 2, one.DisplayArea.Top + 8));
Check(one.TextBox.SelectionStart == 0 && one.TextBox.SelectionLength == one.TextBox.TextLength, "a drag across selects the text");
CEnvir.Now = DateTime.Now.AddSeconds(12);
one.OnMouseDown(Mouse(one.DisplayArea.Left + 2, one.DisplayArea.Top + 8));
one.OnMouseMove(new MouseEventArgs(MirMouseButtons.None, 0, one.DisplayArea.Left + 2, one.DisplayArea.Top + 8, 0)); // the scene's own report in every frame
one.OnMouseMove(Mouse(one.DisplayArea.Right - 2, one.DisplayArea.Top + 8));
int dragged = one.TextBox.SelectionLength;
one.OnLostFocus();
one.OnMouseMove(Mouse(one.DisplayArea.Left + 2, one.DisplayArea.Top + 8));
Check(dragged == one.TextBox.TextLength && one.TextBox.SelectionLength == dragged, $"P12-15: a drag goes on after a mouse report without buttons and ends when the box is left ({dragged}, {one.TextBox.SelectionLength})");
one.OnMouseUp(Mouse(one.DisplayArea.Left + 2, one.DisplayArea.Top + 8)); one.SetFocus();
CEnvir.Now = DateTime.Now.AddSeconds(15);
one.OnMouseDown(Mouse(one.DisplayArea.Left + 30, one.DisplayArea.Top + 8)); one.OnMouseUp(Mouse(one.DisplayArea.Left + 30, one.DisplayArea.Top + 8));
int mid = one.TextBox.SelectionStart;
Check(mid > 0 && mid < one.TextBox.TextLength, $"a click in the middle puts the caret between characters ({mid})");
one.OnMouseDown(Mouse(one.DisplayArea.Left + 30, one.DisplayArea.Top + 8));
Check(one.TextBox.SelectionLength == one.TextBox.TextLength, "a double click selects all (as the old box)");

// The number box filters through InputKeyPress, as callers do.
var number = new DXNumberTextBox { Parent = scene, Location = new Point(100, 180), Size = new Size(120, 20), IsVisible = true, MaxValue = 1000000 };
number.SetFocus();
number.TextBox.SelectAll();
Press(number, "12a34");
Check(number.Value == 1234 && number.TextBox.Text == "1,234", $"the number box keeps digits only and formats ({number.TextBox.Text})");

// Multi-line: wrapping, lines, scrolling (the guild notice and the mail text).
var notes = new DXTextBox { Parent = scene, Location = new Point(400, 100), Size = new Size(120, 48), IsVisible = true };
notes.TextBox.Multiline = true; notes.TextBox.AcceptsReturn = true;
notes.Size = new Size(120, 48);
notes.SetFocus();
Press(notes, "The quick brown fox jumps over the lazy dog. 中文也要换行显示，测试一下。\rSecond paragraph.");
int lastLine = notes.TextBox.GetLineFromCharIndex(notes.TextBox.TextLength);
Check(lastLine >= 3, $"long text wraps to the box width ({lastLine + 1} lines)");
Check(notes.TextBox.Text.Contains("\r\nSecond"), "Enter adds a line break in a multi-line box");
Check(notes.TextBox.FirstVisibleLine > 0, "the box scrolls to keep the caret in view");
notes.TextBox.ScrollLines(-100);
Check(notes.TextBox.FirstVisibleLine == 0, "ScrollLines scrolls (the scroll bar uses it)");
notes.OnMouseWheel(new MouseEventArgs(MirMouseButtons.None, 0, 420, 110, -120));
Check(notes.TextBox.FirstVisibleLine > 0, "the mouse wheel scrolls");
Key(notes, MirKeys.Up);
Check(notes.TextBox.GetLineFromCharIndex(notes.TextBox.SelectionStart) == lastLine - 1, "Up moves one line up (onto a wrapped line)");
Key(notes, MirKeys.End);
Check(notes.TextBox.GetLineFromCharIndex(notes.TextBox.SelectionStart) == lastLine - 1, "End on a wrapped line stays on that line");
Key(notes, MirKeys.Down);
Check(notes.TextBox.GetLineFromCharIndex(notes.TextBox.SelectionStart) == lastLine, "Down moves back to the last line");

var secret = new DXTextBox { Parent = scene, Location = new Point(100, 220), Size = new Size(220, 20), IsVisible = true, Password = true };
secret.SetFocus(); Press(secret, "hunter2"); secret.TextBox.SelectAll(); clip.Text = "";
Key(secret, MirKeys.C | MirKeys.Control);
Check(secret.TextBox.Text == "hunter2" && clip.Text == "", "a password box keeps the text and never copies it");

// Drawing, in both text engines: ink, selection colour and caret show up in the box's texture.
foreach (TextEngine engine in new[] { TextEngine.Gdi, TextEngine.Skia })
{
    MirText.Engine = engine;
    one.SetFocus();
    one.TextBox.Text = "Draw 中文 test";
    one.TextBox.SelectionStart = 5; one.TextBox.SelectionLength = 2;
    one.TextBox.SetSuggestion("");
    notes.TextBox.ScrollLines(-100);
    byte[] pixels = null; Size size = Size.Empty;
    var images = new System.Collections.Generic.List<(DXTextBox Box, byte[] Pixels, Size Size)>();
    if (!R.RenderFrame(() =>
    {
        R.PushUIScale(1F);
        foreach (DXTextBox box in new[] { one, notes, secret })
        {
            if (box != one) { box.SetFocus(); box.TextBox.SelectionStart = 0; }
            box.TextureValid = false;
            R.SetUIScaleOrigin(box.Location);
            box.Draw();
            images.Add((box, ReadTexture(box.ControlTexture, box.TextureSize), box.TextureSize));
            if (box != one) one.SetFocus();
        }
        R.PopUIScale();
    })) throw new Exception("Frame failed");

    (_, pixels, size) = images[0];
    int ink = 0, blue = 0;
    for (int i = 0; i < pixels.Length; i += 4)
    {
        byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
        if (r > 128 && g > 128 && b > 128) ink++;
        if (b > 180 && r < 40 && g > 90 && g < 150) blue++;
    }
    Check(size.Width >= 220 && ink > 40, $"{engine}: the text is drawn ({ink} light pixels in {size.Width}x{size.Height})");
    Check(blue > 20, $"{engine}: the selection is highlighted ({blue} pixels)");
    SavePng(images, Path.Combine(AppContext.BaseDirectory, $"text-edit-{engine.ToString().ToLowerInvariant()}.png"));
}
MirText.Engine = TextEngine.Gdi;

// Phase 10: a line taller than its box (Android's fonts) hangs over evenly on both sides, a lower one is in the middle as before.
Check(Client.Controls.DXTextBox.CentredTop(20, 14) == 3 && Client.Controls.DXTextBox.CentredTop(21, 14) == 3 && Client.Controls.DXTextBox.CentredTop(20, 20) == 0 && Client.Controls.DXTextBox.CentredTop(20, 26) == -3,
    "a single line is centred in its box, also when it is taller");
// P4-5: the window's input goes through GameInput, whichever window it comes from.
one.SetFocus(); one.TextBox.Text = "ab"; one.TextBox.SelectionStart = 2;
GameInput.KeyPress(new KeyPressEventArgs('c'));
var gameKey = new KeyEventArgs(MirKeys.Left);
GameInput.KeyDown(gameKey);
Check(one.TextBox.Text == "abc" && one.TextBox.SelectionStart == 2 && gameKey.Handled, "GameInput sends the window's keys to the focused text box");
GameInput.KeyUp(new KeyEventArgs(MirKeys.Left));
MouseEventArgs scene2 = GameInput.ToScene(new MouseEventArgs(MirMouseButtons.Left, 1, 1023, 767, 0), new Size(2048, 1536), 2F);
Check(scene2.X == 511 && scene2.Y == 383 && scene2.Button == MirMouseButtons.Left, $"GameInput maps window pixels to the scene ({scene2.X},{scene2.Y} for 1023,767 at 2x)");
Check(GameInput.CloseRequested(), "closing outside the game needs no confirmation");

// Focus moves the IME on and off with the box.
DXTextBox.ActiveTextBox = null;
Check(DXTextBox.ActiveTextBox == null, "focus leaves the box");

foreach (var box in new DXTextBox[] { one, two, number, notes, secret }) box.Dispose();

Console.WriteLine(failures == 0 ? $"Passed {checks} text edit checks." : $"{failures} of {checks} text edit checks failed.");
return failures == 0 ? 0 : 1;

static byte[] ReadTexture(RenderTexture texture, Size size)
{
    using TextureLock data = R.LockTexture(texture, TextureLockMode.ReadOnly);
    byte[] result = new byte[size.Width * size.Height * 4];
    for (int y = 0; y < size.Height; y++)
        Marshal.Copy(data.DataPointer + y * data.Pitch, result, y * size.Width * 4, size.Width * 4);
    return result;
}

static void SavePng(System.Collections.Generic.List<(DXTextBox Box, byte[] Pixels, Size Size)> images, string path)
{
    int width = images.Max(i => i.Size.Width) + 16, height = images.Sum(i => i.Size.Height + 8) + 8;
    using var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
    using (Graphics g = Graphics.FromImage(bitmap)) g.Clear(Color.DimGray);
    int top = 8;
    foreach (var (_, pixels, size) in images)
    {
        for (int y = 0; y < size.Height; y++)
            for (int x = 0; x < size.Width; x++)
            {
                int i = (y * size.Width + x) * 4;
                bitmap.SetPixel(8 + x, top + y, Color.FromArgb(255, pixels[i + 2], pixels[i + 1], pixels[i]));
            }
        top += size.Height + 8;
    }
    bitmap.Save(path);
}

sealed class TestScene : DXScene
{
    public TestScene(Size size) : base(size, false) { }
}

sealed class FakeClipboard : IClipboardText
{
    public string Text = "";
    public string GetText() => Text;
    public void SetText(string text) => Text = text;
}
