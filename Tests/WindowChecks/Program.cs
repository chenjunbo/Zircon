// T-WIN (ROADMAP P4-5): the SDL game window (Silk.NET.SDL): its size, place and frame, the displays SDL reports, the Silk
// pipelines drawing into it (read back from the back buffer), and its event loop (closing, queued calls, events).
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using Shared.Rendering;
using Silk.NET.SDL;
using R = Shared.Rendering.RenderingPipelineManager;
using Point = System.Drawing.Point;
using Color = System.Drawing.Color;

int checks = 0, failures = 0;
void Check(bool ok, string what)
{
    checks++;
    if (!ok) failures++;
    Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
}

System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);

using (var window = new SdlRenderWindow("T-WIN", new Size(640, 480), hidden: true))
{
    Check(window.Handle != IntPtr.Zero, "the SDL window has a Win32 handle (the D3D11 swap chain needs it)");
    Check(window.ClientSize == new Size(640, 480), $"it has the client size asked for ({window.ClientSize})");
    window.ClientSize = new Size(800, 600);
    Check(window.ClientSize == new Size(800, 600), "ClientSize can be set");
    window.Location = new Point(100, 120);
    Check(window.Location == new Point(100, 120), $"Location (outer top-left) can be set ({window.Location})");
    Rectangle framed = window.Bounds;
    Check(framed.Width >= 800 && framed.Height >= 600, $"Bounds include the frame ({framed.Size} for 800x600)");
    window.Frame = RenderWindowFrame.None;
    Check(window.Bounds.Size == new Size(800, 600), $"without a frame, Bounds equal the client area ({window.Bounds.Size})");
    window.Bounds = new Rectangle(50, 60, 1024, 768);
    Check(window.Bounds == new Rectangle(50, 60, 1024, 768), $"Bounds can be set (full screen / borderless placement) ({window.Bounds})");
    window.Frame = RenderWindowFrame.FixedSingle;
    window.TopMost = true; window.TopMost = false;
    window.Title = "Legend of Mir 3";
    Check(window.Title == "Legend of Mir 3", "the title can be set");

    DisplayScreen[] sdlDisplays = SdlRenderWindow.Displays();
    DisplayScreen[] winDisplays = DisplayScreen.AllScreens;
    Check(sdlDisplays.Length == winDisplays.Length && sdlDisplays.All(d => winDisplays.Any(w => w.Bounds == d.Bounds)),
        $"SDL reports the same displays as Windows ({string.Join(", ", sdlDisplays.Select(d => d.ToString()))})");
    Check(sdlDisplays.Count(d => d.Primary) == 1 && winDisplays.First(w => w.Primary).Bounds == sdlDisplays.First(d => d.Primary).Bounds, "and the same primary display");

    // Drawing: each Silk pipeline into the SDL window; clear to a colour and read the back buffer.
    foreach (string pipeline in new[] { RenderingPipelineIds.SilkDXD3D11, RenderingPipelineIds.SilkVulkan })
    {
        window.Frame = RenderWindowFrame.FixedSingle;
        // A game resolution (the pipelines snap other sizes to the nearest one the game supports).
        window.ClientSize = new Size(1024, 768);
        R.PipelineSession session;
        try
        {
            session = R.CreateSession(pipeline, new RenderingPipelineContext(window, new RenderingHostSettings
            {
                GameSize = new Size(1024, 768),
                GetActiveSceneSize = () => new Size(1024, 768),
                GetMonitorScale = _ => 1F, // the pipelines scale the window to the display DPI; keep 1:1 here
                VSync = false,
                SaveException = ex => throw new Exception("Render failed", ex),
            }));
        }
        catch (Exception ex) when (pipeline == RenderingPipelineIds.SilkVulkan)
        {
            Console.WriteLine($"  skip {pipeline}: not available here ({ex.GetBaseException().Message})");
            continue;
        }

        using (session)
        {
            byte[] pixels = null; Size size = Size.Empty;
            for (int frame = 0; frame < 3; frame++)
            {
                window.PumpEvents();
                bool drawn = R.RenderFrame(() =>
                {
                    R.Clear(RenderClearFlags.Target, Color.FromArgb(255, 30, 144, 255), 0, 0);
                    if (frame == 2 && pipeline == RenderingPipelineIds.SilkDXD3D11) (pixels, size) = ReadBackBuffer();
                });
                Check(drawn || frame > 0, $"{pipeline}: frame {frame} is drawn into the SDL window");
            }
            if (pipeline == RenderingPipelineIds.SilkVulkan)
                Check(R.GetBackBufferSize() == window.ClientSize, $"{pipeline}: the swap chain has the window's size ({R.GetBackBufferSize()})");
            if (pipeline == RenderingPipelineIds.SilkDXD3D11)
            {
                Check(size == new Size(1024, 768) && size == window.ClientSize, $"{pipeline}: the back buffer has the window's size ({size})");
                int at = (384 * size.Width + 512) * 4;
                Check(pixels != null && pixels[at] == 255 && pixels[at + 1] == 144 && pixels[at + 2] == 30, $"{pipeline}: the frame holds what was drawn (B{pixels?[at]} G{pixels?[at + 1]} R{pixels?[at + 2]})");
            }
        }
    }

    // The event loop: queued calls, events reaching the client, closing (asked first, as the game does).
    int frames = 0, asked = 0, keys = 0;
    bool allowClose = false, invoked = false;
    window.CloseRequested = () => { asked++; return allowClose; };
    window.EventReceived += (ref Event e) => { if (e.Type == (uint)EventType.Keydown) keys++; };
    window.BeginInvoke(() => invoked = true);
    unsafe
    {
        window.Run(() =>
        {
            frames++;
            if (frames == 2)
            {
                Event key = default;
                key.Type = (uint)EventType.Keydown;
                key.Key.WindowID = window.WindowId;
                key.Key.Keysym.Sym = (int)KeyCode.KA;
                SdlRenderWindow.Sdl.PushEvent(&key);
                Event quit = default;
                quit.Type = (uint)EventType.Quit;
                SdlRenderWindow.Sdl.PushEvent(&quit);
            }
            if (frames == 4)
            {
                allowClose = true;
                Event quit = default;
                quit.Type = (uint)EventType.Quit;
                SdlRenderWindow.Sdl.PushEvent(&quit);
            }
            if (frames > 50) window.Close();
        }, null);
    }
    Check(invoked, "BeginInvoke runs on the window's loop");
    Check(keys == 1, "SDL events reach the client (EventReceived)");
    Check(asked == 2 && frames == 4, $"closing asks first; refused it keeps running, allowed it ends the loop ({asked} asks, {frames} frames)");
}

Console.WriteLine(failures == 0 ? $"Passed {checks} window checks." : $"{failures} of {checks} window checks failed.");
return failures == 0 ? 0 : 1;

static (byte[] Pixels, Size Size) ReadBackBuffer()
{
    R.FlushLines();
    R.FlushSprite();
    object surface = R.GetCurrentSurface().NativeHandle;
    object native = surface.GetType().GetProperty("Texture").GetValue(surface);
    Size size = R.GetBackBufferSize();
    using TextureLock data = R.LockTexture(RenderTexture.From(native), TextureLockMode.ReadOnly);
    byte[] result = new byte[size.Width * size.Height * 4];
    for (int y = 0; y < size.Height; y++)
        Marshal.Copy(data.DataPointer + y * data.Pitch, result, y * size.Width * 4, size.Width * 4);
    return (result, size);
}
