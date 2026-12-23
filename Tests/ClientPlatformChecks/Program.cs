// T-PLAT (ROADMAP P4-1): the client's own input / text / timer types (Client/Platform) must behave exactly like the WinForms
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
Console.WriteLine(failures == 0 ? $"Passed {checks} client platform checks." : $"{failures} of {checks} client platform checks failed.");
return failures == 0 ? 0 : 1;
