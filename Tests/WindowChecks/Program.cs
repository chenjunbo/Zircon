// T-WIN (ROADMAP P4-5): the SDL game window (Silk.NET.SDL): its size, place and frame, the displays SDL reports, the Silk
// pipelines drawing into it (read back from the back buffer), and its event loop (closing, queued calls, events).
using System;
using System.IO;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Shared.Rendering;
using Silk.NET.SDL;
using VK = Silk.NET.Vulkan;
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

if (Environment.GetEnvironmentVariable("HUMANCHECK_PICTURE") != null) // for a look at the P9-17 window as players see it: the sizes come from the art when the first control is made
{
    foreach (Type messages in new[] { typeof(Client.Envir.Translations.EnglishMessages), typeof(Client.Envir.Translations.ChineseMessages) }) Library.ConfigReader.ConfigObjects.TryAdd(messages, Activator.CreateInstance(messages));
    Client.Envir.Config.Language = "CHINESE";
    var early = new MirLibrary(@"D:\code\ZirconTestData\client-latest\Data\Interface.Zl"); early.ReadLibrary();
    Client.Envir.CEnvir.LibraryList[Library.LibraryFile.Interface] = early;
}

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
    // P4-7: off Windows the resolution list and the desktop size come from SDL: compare them with Windows' own here.
    DisplayScreen sdlPrimary = sdlDisplays.First(d => d.Primary), winPrimary = winDisplays.First(w => w.Primary);
    List<Size> sdlModes = SdlRenderWindow.DisplayModes(sdlPrimary);
    IReadOnlyList<Size> winModes = RenderingPipelineManager.GetSelectedDisplayModes();
    Check(SdlRenderWindow.DisplayIndex(sdlPrimary) >= 0 && SdlRenderWindow.DesktopSize(sdlPrimary) == RenderingPipelineManager.GetSelectedDesktopSize(),
        $"SDL's desktop size for the primary display equals Windows' ({SdlRenderWindow.DesktopSize(sdlPrimary).Width}x{SdlRenderWindow.DesktopSize(sdlPrimary).Height})");
    Check(sdlModes.Count > 0 && sdlModes.Contains(SdlRenderWindow.DesktopSize(sdlPrimary)) && sdlModes.All(m => winModes.Contains(m)),
        $"SDL's display modes ({sdlModes.Count}) include the desktop size and are all modes Windows lists ({winModes.Count})");

    // Drawing: each Silk pipeline into the SDL window; clear to a colour and read the back buffer.
    foreach (string pipeline in new[] { RenderingPipelineIds.SilkDXD3D11, RenderingPipelineIds.SilkVulkan })
    {
        window.Frame = RenderWindowFrame.FixedSingle;
        // A game resolution (the pipelines snap other sizes to the nearest one the game supports).
        window.ClientSize = new Size(1024, 768);
        R.PipelineSession session;
        bool borderless = false, fullScreen = false;
        try
        {
            session = R.CreateSession(pipeline, new RenderingPipelineContext(window, new RenderingHostSettings
            {
                GameSize = new Size(1024, 768),
                GetActiveSceneSize = () => new Size(1024, 768),
                GetMonitorScale = _ => 1F, // the pipelines scale the window to the display DPI; keep 1:1 here
                GetBorderless = () => borderless,
                GetFullScreen = () => fullScreen,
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
            {
                Check(R.GetBackBufferSize() == window.ClientSize, $"{pipeline}: the swap chain has the window's size ({R.GetBackBufferSize()})");
                Check(!window.CanCreateVulkanSurface && Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.SurfaceSource == "Win32",
                    $"a window made without Vulkan support: the surface comes from its Win32 handle ({Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.SurfaceSource})");
            }
            // A texture, its view and a render target are freed when released: Silk.NET's ComPtr constructor AddRefs, so
            // wrapping new D3D objects with it kept every picture in memory for good (the HD art grew the client to 27 GB).
            if (pipeline == RenderingPipelineIds.SilkDXD3D11)
            {
                RenderTexture texture = R.CreateTexture(new Size(64, 64), RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);
                using (R.LockTexture(texture, TextureLockMode.Discard)) { }
                R.RenderFrame(() => R.DrawTexture(texture, new Rectangle(0, 0, 64, 64), new RectangleF(0, 0, 64, 64), Color.White));
                var held = ComRefs.Hold(texture.NativeHandle, "Texture", "ShaderResourceView");
                R.ReleaseTexture(texture);
                R.ReleaseTexture(texture); // a second release (a stale copy of the handle) must not release it again
                string left = ComRefs.Drop(held);
                RenderTargetResource target = R.CreateRenderTarget(new Size(64, 64));
                var heldTarget = ComRefs.Hold(target.Texture.NativeHandle, "Texture", "ShaderResourceView", "RenderTargetView");
                R.ReleaseRenderTarget(target);
                R.ReleaseRenderTarget(target);
                string targetLeft = ComRefs.Drop(heldTarget);
                Check(left == "0 0" && targetLeft == "0 0 0",
                    $"{pipeline}: a released texture and its view are freed, released twice only once (references left: {left}), a render target too ({targetLeft})");
                void Batch()
                {
                    for (int i = 0; i < 3000; i++)
                    {
                        RenderTexture t = R.CreateTexture(new Size(256, 256), RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);
                        using (R.LockTexture(t, TextureLockMode.Discard)) { }
                        R.ReleaseTexture(t);
                        if (i % 500 == 0) R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                    }
                    R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                }
                // The driver keeps freed memory to reuse it: the first batch sets that level, later ones must stay there.
                Batch();
                long before = ComRefs.Private();
                Batch(); Batch();
                long grown = ComRefs.Private() - before;
                Check(grown < 100L * 1024 * 1024, $"{pipeline}: twice more 3000 pictures of 256 KB made and released grow the process by {grown / 1024 / 1024} MB (before the fix: 3 GB)");
            }
            // P8-5 borderless: the window covers the whole monitor (no display mode change) and keeps it when the game size is
            // set again; switched off it is the game size again.
            {
                Rectangle monitor = R.GetMonitorDisplayBounds(R.GetSelectedScreen());
                borderless = true;
                R.ResetDevice();
                for (int f = 0; f < 3; f++) { window.PumpEvents(); R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0)); }
                Rectangle filled = window.Bounds;
                R.SetResolution(new Size(1024, 768));
                for (int f = 0; f < 3; f++) { window.PumpEvents(); R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0)); }
                Rectangle afterResolution = window.Bounds;
                Size backBuffer = R.GetBackBufferSize();
                borderless = false;
                R.ResetDevice();
                for (int f = 0; f < 3; f++) { window.PumpEvents(); R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0)); }
                Check(filled == monitor && afterResolution == monitor && backBuffer == monitor.Size,
                    $"{pipeline}: borderless covers the monitor {monitor} ({filled}; after setting the game size {afterResolution}; back buffer {backBuffer})");
                Check(window.ClientSize == new Size(1024, 768), $"{pipeline}: borderless off: the window is the game size again ({window.ClientSize})");
            }
            // Full screen and back (opt in: it changes the primary display's mode for a moment). The window must come back on
            // the selected monitor, inside it, with the desktop mode restored: the monitors' positions move with the mode.
            if (Environment.GetEnvironmentVariable("ZIRCON_FULLSCREEN_TOGGLE") == "1")
            {
                void Settle() { for (int f = 0; f < 10; f++) { window.PumpEvents(); R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0)); System.Threading.Thread.Sleep(50); } }
                DisplayScreen selected = R.GetSelectedScreen();
                Rectangle desktop = R.GetMonitorDisplayBounds(selected);
                fullScreen = true;
                R.ResetDevice();
                Settle();
                Rectangle inFullScreen = window.Bounds, modeBounds = R.GetMonitorDisplayBounds(selected);
                fullScreen = false;
                R.ResetDevice();
                Settle();
                Rectangle back = window.Bounds, after = R.GetMonitorDisplayBounds(selected);
                Point centre = new Point(back.X + back.Width / 2, back.Y + back.Height / 2);
                Console.WriteLine($"    full screen toggle on {selected.DeviceName}: desktop {desktop}, in full screen {inFullScreen} (mode {modeBounds}), back {back} (monitor {after})");
                Check(inFullScreen == modeBounds, $"{pipeline}: full screen covers the selected monitor in its new mode ({inFullScreen} / {modeBounds})");
                Check(after == desktop && after.Contains(back) && after.Contains(centre),
                    $"{pipeline}: back from full screen the window is inside the same monitor ({back} in {after}; desktop was {desktop})");
            }
            if (pipeline == RenderingPipelineIds.SilkDXD3D11)
            {
                Check(size == new Size(1024, 768) && size == window.ClientSize, $"{pipeline}: the back buffer has the window's size ({size})");
                int at = (384 * size.Width + 512) * 4;
                Check(pixels != null && pixels[at] == 255 && pixels[at + 1] == 144 && pixels[at + 2] == 30, $"{pipeline}: the frame holds what was drawn (B{pixels?[at]} G{pixels?[at + 1]} R{pixels?[at + 2]})");
                string hdDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zircon-hdw-" + Guid.NewGuid().ToString("N"));
                System.IO.Directory.CreateDirectory(hdDir);
                byte[] D3DFrame(Action draw) { byte[] got = null; R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.Black, 0, 0); draw(); got = ReadBackBuffer().Pixels; }); return got; }
                foreach (var (ok, message) in HdWorld.Check(hdDir, D3DFrame, size.Width)) Check(ok, $"{pipeline}: " + message);
                foreach (var (ok, message) in HdBudget.Check(hdDir, D3DFrame)) Check(ok, $"{pipeline}: " + message);
                foreach (var (ok, message) in AtlasBudget.Check(D3DFrame)) Check(ok, $"{pipeline}: " + message);
                // P8-5: D3D11 keeps a texture's CPU copy only during a lock (every picture kept one for life: 2x memory).
                {
                    RenderTexture t = R.CreateTexture(new Size(4, 4), RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);
                    using (TextureLock w = R.LockTexture(t, TextureLockMode.Discard))
                        for (int i = 0; i < 64; i++) Marshal.WriteByte(w.DataPointer + i, (byte)(i * 3));
                    bool kept = (bool)t.NativeHandle.GetType().GetProperty("HasData").GetValue(t.NativeHandle);
                    bool same = true;
                    using (TextureLock r = R.LockTexture(t, TextureLockMode.ReadOnly))
                        for (int i = 0; i < 64; i++) same &= Marshal.ReadByte(r.DataPointer + i) == (byte)(i * 3);
                    bool keptAfterRead = (bool)t.NativeHandle.GetType().GetProperty("HasData").GetValue(t.NativeHandle);
                    R.ReleaseTexture(t);
                    Check(!kept && !keptAfterRead && same, $"{pipeline}: a texture keeps no CPU copy after a lock, and reading it back gives what was written (copy kept {kept}/{keptAfterRead}, same {same})");
                }
                try { System.IO.Directory.Delete(hdDir, true); } catch (System.IO.IOException) { }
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

// ---------------- P12-15: the graphics card is reset (a driver update, a hung card): the renderer is made again ----------------
foreach (string pipeline in new[] { RenderingPipelineIds.SilkDXD3D11, RenderingPipelineIds.SilkVulkan })
{
    using var lostWindow = new SdlRenderWindow("T-WIN lost", new Size(1024, 768), hidden: true, vulkan: pipeline == RenderingPipelineIds.SilkVulkan);
    int targets = 0;
    var errors = new List<string>();
    try
    {
        R.CreateSession(pipeline, new RenderingPipelineContext(lostWindow, new RenderingHostSettings
        {
            GameSize = new Size(1024, 768), GetActiveSceneSize = () => new Size(1024, 768), GetMonitorScale = _ => 1F, VSync = false,
            RenderingPipeline = pipeline, RecreateRenderTarget = () => targets++, SaveException = ex => errors.Add(ex.GetBaseException().Message),
        }));
    }
    catch (Exception ex) when (pipeline == RenderingPipelineIds.SilkVulkan)
    {
        Console.WriteLine($"  skip a lost {pipeline} device: not available here ({ex.GetBaseException().Message})");
        continue;
    }
    typeof(R).GetField("_nextRestart", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.SetValue(null, DateTime.MinValue);
    var sound = new QuietSound();
    R.RegisterSoundCache(sound);
    bool Frame()
    {
        lostWindow.PumpEvents();
        RenderTexture texture = R.CreateTexture(new Size(64, 64), RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);
        using (R.LockTexture(texture, TextureLockMode.Discard)) { }
        bool ok = false;
        for (int i = 0; i < 3; i++) ok |= R.RenderFrame(() => R.DrawTexture(texture, new Rectangle(0, 0, 64, 64), new RectangleF(0, 0, 64, 64), Color.White));
        R.ReleaseTexture(texture);
        return ok;
    }
    bool before = Frame(), idle = R.ApplyPendingPipelineSwitch();
    int generation = R.Generation;
    // Lost in the middle of a frame, with lines and pictures still to be drawn.
    RenderTexture half = R.CreateTexture(new Size(64, 64), RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);
    R.RenderFrame(() =>
    {
        R.DrawTexture(half, new Rectangle(0, 0, 64, 64), new RectangleF(0, 0, 64, 64), Color.White);
        R.DrawLine(new[] { new LinePoint(1, 1), new LinePoint(30, 30) }, Color.White);
        throw new DeviceLostException("test");
    });
    R.ReleaseTexture(half);
    Check(errors.Count == 1, $"{pipeline}: a frame that loses the device says so once ({errors.Count})");
    errors.Clear();
    bool restarted = R.ApplyPendingPipelineSwitch(), again = R.ApplyPendingPipelineSwitch(), after = Frame();
    Check(before && !idle && restarted && !again && after && R.Generation == generation + 1 && targets == 1 && R.ActivePipelineId == pipeline && errors.Count == 0,
        $"{pipeline}: after the device is lost the renderer is made again once and draws ({before} {idle} {restarted} {again} {after}, generation +{R.Generation - generation}, {R.ActivePipelineId}, {string.Join(" | ", errors)})");
    bool kept = R.GetRegisteredSoundCaches().Contains(sound) && sound.Freed == 0;
    R.DeviceLost();
    bool soon = R.ApplyPendingPipelineSwitch();
    Check(kept && !soon && R.Generation == generation + 1, $"{pipeline}: the sounds playing are kept, and a card that fails again at once is not restarted in every frame (kept {kept}, {soon})");
    typeof(R).GetField("_deviceLost", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.SetValue(null, false);
    R.UnregisterSoundCache(sound);
    R.Shutdown();
}

// ---------------- P4-6: Vulkan with a surface the SDL window makes (the path macOS/Linux take) ----------------
using (var vkWindow = new SdlRenderWindow("T-WIN Vulkan", new Size(1024, 768), hidden: true, vulkan: true))
{
    if (!vkWindow.CanCreateVulkanSurface)
        Console.WriteLine($"  skip Vulkan SDL surface: no Vulkan loader here ({vkWindow.VulkanError})");
    else
    {
        string[] extensions = vkWindow.GetVulkanInstanceExtensions();
        Check(extensions.Contains("VK_KHR_surface") && extensions.Length >= 2, $"SDL names the surface extensions ({string.Join(", ", extensions)})");
        using (R.CreateSession(RenderingPipelineIds.SilkVulkan, new RenderingPipelineContext(vkWindow, new RenderingHostSettings
        {
            GameSize = new Size(1024, 768),
            GetActiveSceneSize = () => new Size(1024, 768),
            GetMonitorScale = _ => 1F,
            VSync = false,
            SaveException = ex => throw new Exception("Render failed", ex),
        })))
        {
            Check(Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.SurfaceSource == "SDL", $"the Vulkan pipeline takes its surface from the SDL window ({Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.SurfaceSource})");
            int drawn = 0;
            for (int frame = 0; frame < 5; frame++)
            {
                vkWindow.PumpEvents();
                if (R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.FromArgb(255, 200, 40, 40), 0, 0))) drawn++;
            }
            Check(drawn >= 4, $"frames are drawn and presented on the SDL surface ({drawn} of 5)");
            Check(R.GetBackBufferSize() == vkWindow.ClientSize, $"the swap chain has the window's size ({R.GetBackBufferSize()})");
            vkWindow.ClientSize = new Size(1280, 800);
            vkWindow.PumpEvents();
            R.SetResolution(new Size(1280, 800));
            for (int frame = 0; frame < 3; frame++) R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
            Check(R.GetBackBufferSize() == new Size(1280, 800), $"changing the resolution rebuilds the swap chain on the SDL surface ({R.GetBackBufferSize()})");

            // Screenshots on macOS / Linux: the renderer copies the presented frame back (BGRA, top row first).
            byte[] shot = null; Size shotSize = Size.Empty;
            R.CaptureNextFrame((pixels, size) => { shot = pixels; shotSize = size; });
            R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.FromArgb(255, 200, 40, 90), 0, 0));
            int middle = shot == null ? 0 : ((shotSize.Height / 2) * shotSize.Width + shotSize.Width / 2) * 4;
            Check(shot != null && shotSize == new Size(1280, 800) && shot.Length == 1280 * 800 * 4
                  && shot[middle] == 90 && shot[middle + 1] == 40 && shot[middle + 2] == 200,
                $"Vulkan screenshot: the next frame is read back at {shotSize} with its colours ({(shot == null ? "none" : $"{shot[middle + 2]},{shot[middle + 1]},{shot[middle]}")})");
            if (shot != null)
            {
                string saved = Client.Platform.GameInput.SaveScreenshot(shot, shotSize, "Date: 1/1/2027\nTime: 12:00:00\n", "Arial", 11F);
                string savedPath = System.IO.Path.Combine(Library.ConfigReader.ConfigBaseDirectory(AppContext.BaseDirectory), "Screenshots", saved);
                using (var decoded = SkiaSharp.SKBitmap.Decode(savedPath))
                    Check(decoded != null && decoded.Width == 1280 && decoded.Height == 800 && decoded.GetPixel(640, 600) == new SkiaSharp.SKColor(200, 40, 90)
                          && decoded.GetPixel(10, 40) != new SkiaSharp.SKColor(200, 40, 90),
                        $"the read-back frame is saved as {saved} (PNG, right size and colours, the date text drawn in the corner)");
                System.IO.File.Delete(savedPath);
            }

            // Memory: 6000 small textures (sprites, labels) made, drawn and freed, half of them while a frame is being
            // drawn. Each used to be its own vkAllocateMemory (drivers allow about 4096 at once); now a few blocks hold all.
            var made = new System.Collections.Generic.List<RenderTexture>();
            for (int i = 0; i < 3000; i++)
                made.Add(R.CreateTexture(new Size(16 + i % 48, 16 + i % 32), RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed));
            bool drewAll = R.RenderFrame(() =>
            {
                R.Clear(RenderClearFlags.Target, Color.Black, 0, 0);
                for (int i = 0; i < 3000; i++)
                    made.Add(R.CreateTexture(new Size(16 + i % 40, 16 + i % 24), RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed));
                foreach (RenderTexture texture in made)
                    R.DrawTexture(texture, new Rectangle(0, 0, 8, 8), new RectangleF(0, 0, 8, 8), Color.White);
            });
            int blocksWhileHeld = Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.MemoryBlocks;
            foreach (RenderTexture texture in made) R.ReleaseTexture(texture);
            int after = 0;
            for (int frame = 0; frame < 4; frame++)
                if (R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0))) after++;
            int blocksAfter = Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.MemoryBlocks;
            Check(drewAll && after >= 3 && made.Count == 6000 && blocksWhileHeld > 0 && blocksWhileHeld <= 16 && blocksAfter <= blocksWhileHeld,
                $"Vulkan memory: 6000 textures (half made mid-frame) are drawn from {blocksWhileHeld} memory blocks, {blocksAfter} left after freeing them");

            // P8-3 HD art: a library's HD copy (4x bigger pictures) is drawn instead of the original, in the original's place
            // and size; switched off, the original is drawn. Original: 8x8 red. HD copy: 32x32, left half green, right half blue.
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zircon-hd-" + Guid.NewGuid().ToString("N"));
                System.IO.Directory.CreateDirectory(dir);
                string sd = System.IO.Path.Combine(dir, "Test.Zl"), hdFile = System.IO.Path.Combine(dir, "HD-Test.Zl");
                HdArt.WriteSolidZl(sd, 8, 8, (x, y) => y < 4 || x < 4 ? (255, 0, 0) : (-1, 0, 0)); // bottom-right block transparent
                HdArt.WriteSolidZl(hdFile, 32, 32, (x, y) => x < 16 ? (0, 255, 0) : (0, 0, 255));
                // Window = game size, so screen pixels are game pixels.
                vkWindow.ClientSize = new Size(1024, 768);
                vkWindow.PumpEvents();
                R.SetResolution(new Size(1024, 768));
                for (int frame = 0; frame < 2; frame++) R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                var lib = new MirLibrary(sd) { Hd = new MirLibrary(hdFile) };
                lib.ReadLibrary();
                bool useHd = true;
                MirLibrary.GetUseHd = () => useHd;
                byte[] Frame(Action draw)
                {
                    byte[] got = null;
                    R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                    R.CaptureNextFrame((pixels, size) => got = pixels);
                    R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.Black, 0, 0); draw(); });
                    return got;
                }
                int W = R.GetBackBufferSize().Width;
                string Px(byte[] f, int x, int y) => f == null ? "none" : $"{f[(y * W + x) * 4 + 2]},{f[(y * W + x) * 4 + 1]},{f[(y * W + x) * 4]}";
                bool Is(byte[] f, int x, int y, int r, int g, int b) => f != null && Math.Abs(f[(y * W + x) * 4 + 2] - r) < 40 && Math.Abs(f[(y * W + x) * 4 + 1] - g) < 40 && Math.Abs(f[(y * W + x) * 4] - b) < 40;

                byte[] hdShot = Frame(() => lib.Draw(0, 100, 100, Color.White, new Rectangle(0, 0, 8, 8), 1F, Shared.Envir.ImageType.Image));
                Check(Is(hdShot, 101, 103, 0, 255, 0) && Is(hdShot, 106, 103, 0, 0, 255) && Is(hdShot, 109, 103, 0, 0, 0) && Is(hdShot, 103, 109, 0, 0, 0),
                    $"HD art: the 4x copy is drawn in the original's 8x8 place (left {Px(hdShot, 101, 103)}, right {Px(hdShot, 106, 103)}, past the edge {Px(hdShot, 109, 103)})");
                useHd = false;
                byte[] sdShot = Frame(() => lib.Draw(0, 100, 100, Color.White, new Rectangle(0, 0, 8, 8), 1F, Shared.Envir.ImageType.Image));
                Check(Is(sdShot, 101, 103, 255, 0, 0) && Is(sdShot, 106, 103, 255, 0, 0) && Is(sdShot, 109, 103, 0, 0, 0),
                    $"HD art switched off: the original is drawn ({Px(sdShot, 101, 103)})");
                useHd = true;
                byte[] scaled = Frame(() => lib.Draw(0, 200, 200, Color.White, false, 1F, Shared.Envir.ImageType.Image, 2F));
                Check(Is(scaled, 202, 205, 0, 255, 0) && Is(scaled, 213, 205, 0, 0, 255) && Is(scaled, 217, 205, 0, 0, 0) && Is(scaled, 205, 217, 0, 0, 0),
                    $"HD art through a transform (drawn at 2x): still the original's 16x16 place (left {Px(scaled, 202, 205)}, right {Px(scaled, 213, 205)}, past it {Px(scaled, 217, 205)})");
                byte[] ui = Frame(() =>
                {
                    R.PushUIScale(2F);
                    try { lib.Draw(0, 50, 50, Color.White, new Rectangle(0, 0, 8, 8), 1F, Shared.Envir.ImageType.Image); }
                    finally { R.PopUIScale(); }
                });
                Check(Is(ui, 102, 105, 0, 255, 0) && Is(ui, 113, 105, 0, 0, 255) && Is(ui, 117, 105, 0, 0, 0),
                    $"HD art at UI scale 2: the 8x8 picture covers 16x16 screen pixels from the HD copy (left {Px(ui, 102, 105)}, right {Px(ui, 113, 105)}, past it {Px(ui, 117, 105)})");
                bool hits = lib.VisiblePixel(0, new Point(1, 6)) && !lib.VisiblePixel(0, new Point(6, 6)) && lib.VisiblePixel(0, new Point(6, 1));
                Check(hits, "HD art: mouse hits still follow the original's transparent pixels (not the whole rectangle)");
                MirImage hdPicture = lib.Hd.Images[0], original = lib.Images[0];
                hdPicture.ExpireTime = DateTime.MinValue;
                Frame(() => lib.Draw(0, 100, 100, Color.White, new Rectangle(0, 0, 8, 8), 1F, Shared.Envir.ImageType.Image));
                Check(original.ExpireTime > DateTime.MinValue && Math.Abs((hdPicture.ExpireTime - MirLibrary.GetNow() - MirLibrary.HdIdleTime).TotalSeconds) < 5,
                    "HD art: drawing refreshes the HD picture's expiry (kept while on screen, released 3 minutes after it was last drawn)");
                foreach (var (ok, message) in HdWorld.Check(dir, Frame, W)) Check(ok, "Vulkan: " + message);

                MirLibrary.GetUseHd = () => false;
                lib.Dispose();
                // After the other HD pictures are gone, so only the budget test's count.
                foreach (var (ok, message) in HdBudget.Check(dir, Frame)) Check(ok, "Vulkan: " + message);
                try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { }
            }

            // P7 theme: the main bar switches between the Zircon bar and the classic 1.45 bar (when its art is installed).
            {
                string zirconData = @"D:\code\ZirconTestData\client-latest\Data\GameInter.Zl";
                string classicData = @"D:\code\ZirconTestData\hd-pack\Data\Classic145\GameInter.Zl";
                if (!System.IO.File.Exists(zirconData) || !System.IO.File.Exists(classicData))
                    Console.WriteLine("  skip 1.45 theme checks: test art not found");
                else
                {
                    Library.ConfigReader.ConfigObjects[typeof(Client.Envir.Translations.EnglishMessages)] = new Client.Envir.Translations.EnglishMessages();
                    Library.ConfigReader.ConfigObjects[typeof(Client.Envir.Translations.ChineseMessages)] = new Client.Envir.Translations.ChineseMessages();
                    var zirconLib = new MirLibrary(zirconData); zirconLib.ReadLibrary();
                    var classicLib = new MirLibrary(classicData); classicLib.ReadLibrary();
                    Client.Envir.CEnvir.LibraryList[Library.LibraryFile.GameInter] = zirconLib;
                    Client.Envir.CEnvir.LibraryList[Library.LibraryFile.Classic145GameInter] = classicLib;
                    Client.Envir.Config.UITheme = 0;
                    var panel = new Client.Scenes.Views.MainPanel();
                    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    var zirconLayer = (Client.Controls.DXControl)typeof(Client.Scenes.Views.MainPanel).GetField("ZirconLayer", flags).GetValue(panel);
                    Size zirconSize = panel.Size;
                    Check(zirconSize == zirconLib.GetSize(50) && zirconLayer.Visible && !panel.PassThrough,
                        $"1.45 theme off: the Zircon bar ({zirconSize})");
                    Client.Envir.Config.UITheme = 1;
                    panel.ApplyTheme();
                    var classicLayer = (Client.Controls.DXControl)typeof(Client.Scenes.Views.MainPanel).GetField("ClassicLayer", flags).GetValue(panel);
                    int buttons = ((System.Collections.Generic.List<Client.Controls.DXControl>)typeof(Client.Controls.DXControl).GetProperty("Controls", flags).GetValue(classicLayer)).Count(c => !string.IsNullOrEmpty(c.Hint) && c.Size.Width < 60);
                    Check(panel.Size == new Size(800, 152) && !zirconLayer.Visible && classicLayer.Visible && buttons == 14,
                        $"1.45 theme on: the 800x134 bar with the chat box 18 above it (800x152), the Zircon bar hidden, 14 buttons with hints (with the horse, attack and pet mode) ({panel.Size}, {buttons})");
                    {
                        // 1024x768: the Zircon bar's top is 700, the 1.45 bar's 634 (shift -66).
                        Point beltNow = Client.Scenes.GameScene.FollowBar(new Rectangle(700, 660, 300, 40), 700, -66);
                        Point movedByUser = Client.Scenes.GameScene.FollowBar(new Rectangle(700, 300, 300, 40), 700, -66);
                        var solid = Client.Scenes.GameScene.SolidParts(new Rectangle(112, 634, 800, 134), true);
                        Point overEnd = Client.Scenes.GameScene.AboveBar(new Rectangle(120, 600, 200, 60), solid, 634);
                        Point overMiddle = Client.Scenes.GameScene.AboveBar(new Rectangle(400, 650, 100, 40), solid, 634);
                        Check(beltNow == new Point(700, 594) && movedByUser == new Point(700, 300) && overEnd == new Point(120, 574) && overMiddle == new Point(400, 650),
                            $"1.45 bar: windows on the bar's top edge move with it, others stay, nothing covers its solid ends ({beltNow}, {movedByUser}, {overEnd}, {overMiddle})");
                    }
                    {
                        var tall = Client.Scenes.GameScene.SolidParts(new Rectangle(112, 616, 800, 152), true);
                        Check(tall[0] == new Rectangle(112, 634, 178, 134) && tall[1] == new Rectangle(726, 634, 186, 134),
                            $"1.45 bar with its chat box: the solid ends start at the bar, below the chat box's rise ({tall[0]}, {tall[1]})");
                    }
                    {
                        // 1.45 login / select pictures fill the area above the strip with no black bands: cut off the sides when
                        // the area is wider in shape, off the top (the ground stays) when it is taller.
                        Rectangle wide = Client.Scenes.LoginScene.ClassicPictureCrop(new Rectangle(0, 0, 640, 360), new Size(1440, 400));
                        Rectangle tall = Client.Scenes.LoginScene.ClassicPictureCrop(new Rectangle(0, 0, 640, 480), new Size(1440, 1200));
                        Check(wide.Width == 640 && wide.Bottom == 360 && Math.Abs(wide.Height - 178) <= 1 && tall == new Rectangle(32, 0, 576, 480),
                            $"1.45 login/select picture: fills the area cut to its shape ({wide}, {tall})");
                    }
                    {
                        // 1.45's select characters: five sets, each animation's shadow right after its frames' block, the
                        // picture point mapped onto a screen of the picture's shape and on a wider one (its top cut off: the ground matters).
                        bool setsOk = true;
                        foreach (var (c, g) in new[] { (Library.MirClass.Warrior, Library.MirGender.Male), (Library.MirClass.Warrior, Library.MirGender.Female), (Library.MirClass.Wizard, Library.MirGender.Male), (Library.MirClass.Wizard, Library.MirGender.Female), (Library.MirClass.Taoist, Library.MirGender.Male) })
                        {
                            var set = Client.Scenes.ClassicSelectArt.For(c, g);
                            foreach (var anim in new[] { set.Idle, set.Step, set.Ready, set.Back, set.Large })
                                setsOk &= anim.Count > 0 && anim.Shadow >= anim.Start + anim.Count && anim.Shadow - anim.Start <= 20;
                        }
                        setsOk &= Client.Scenes.ClassicSelectArt.For(Library.MirClass.Assassin, Library.MirGender.Male) == null && Client.Scenes.ClassicSelectArt.For(Library.MirClass.Taoist, Library.MirGender.Female).Large.IsEmpty;
                        Point same = Client.Scenes.ClassicSelectArt.OnScreen(new Point(320, 240), new Rectangle(0, 0, 1280, 960), out float s1);
                        Point wide = Client.Scenes.ClassicSelectArt.OnScreen(new Point(320, 480), new Rectangle(0, 0, 1920, 1080), out float s2);
                        Check(setsOk && same == new Point(640, 480) && s1 == 2F && wide == new Point(960, 1080) && s2 == 3F,
                            $"1.45 select characters: sets and their shadows, picture points on the screen ({same} x{s1}, {wide} x{s2})");
                    }
                    {
                        // A 1.45 window shows one tab as its page: buttons out of sight, the tab still shown (hiding the
                        // buttons themselves left no tab shown: the 1.45 character window had no doll and no slots).
                        var tabs = new Client.Controls.DXTabControl { Size = new Size(300, 300) };
                        var one = new Client.Controls.DXTab { Parent = tabs, TabButton = { Label = { Text = "1" } } };
                        var two = new Client.Controls.DXTab { Parent = tabs, TabButton = { Label = { Text = "2" } } };
                        tabs.SelectedTab = two;
                        tabs.ButtonsHidden = true;
                        bool hiddenOk = tabs.SelectedTab == two && two.Visible && !one.TabButton.Visible && !two.TabButton.Visible;
                        tabs.TabsChanged();
                        hiddenOk &= tabs.SelectedTab == two && !two.TabButton.Visible;
                        tabs.ButtonsHidden = false;
                        Check(hiddenOk && one.TabButton.Visible && two.TabButton.Visible && tabs.SelectedTab == two,
                            "1.45 character window: tab buttons hidden, its page still shown, buttons back after");
                        tabs.Dispose();
                    }
                    {
                        // A 1.45 window's slots: cells moved to its pitch (38) and back, the same cells (hooks on them stay).
                        var grid = new Client.Controls.DXItemGrid { GridSize = new Size(6, 8), GridPadding = 1 };
                        var first = grid.Grid[7];
                        Point zirconAt = first.Location;
                        grid.SetPitch(38);
                        Point classic = first.Location;
                        Size classicSize = grid.Size;
                        grid.SetPitch(null);
                        Check(ReferenceEquals(grid.Grid[7], first) && classic == new Point(39, 39) && classicSize == new Size(229, 305) && first.Location == zirconAt,
                            $"1.45 bag: slots 38 apart on the same cells, back after ({zirconAt} -> {classic}, {classicSize})");
                        grid.Dispose();
                    }
                    {
                        // A small minimap picture is drawn bigger (same shape) until it fills the window; a big one is left alone.
                        Size small = Client.Scenes.Views.MiniMapDialog.CoverSize(new Size(100, 50), new Size(200, 200));
                        Size big = Client.Scenes.Views.MiniMapDialog.CoverSize(new Size(500, 400), new Size(200, 200));
                        Check(small == new Size(400, 200) && big == new Size(500, 400), $"Minimap: a small picture fills the window ({small}, {big})");
                    }
                    {
                        // The level shows in the black ball inside the gold ring on top of the chat box (between the dragons), centred on it.
                        var level = (Client.Controls.DXLabel)typeof(Client.Scenes.Views.MainPanel).GetField("ClassicLevelLabel", flags).GetValue(panel);
                        var chatFrame = (Client.Controls.DXControl)typeof(Client.Scenes.Views.MainPanel).GetField("ClassicChatFrame", flags).GetValue(panel);
                        Point centre = new Point(level.Location.X + level.Size.Width / 2, level.Location.Y + level.Size.Height / 2);
                        Check(level.Parent == chatFrame && Math.Abs(centre.X - 223) <= 1 && Math.Abs(centre.Y - 25) <= 1 && !level.IsControl,
                            $"1.45 bar: the level label sits in the chat box's black orb ({level.Location}/{level.Size})");
                    }
                    {
                        // The chat box's right pane holds the portrait (1.45 ProgUse 650-655) with a health bar under it.
                        var M = typeof(Client.Scenes.Views.MainPanel);
                        bool faces = Client.Scenes.Views.MainPanel.ClassicPortraitIndex(Library.MirClass.Warrior, Library.MirGender.Male) == 650
                            && Client.Scenes.Views.MainPanel.ClassicPortraitIndex(Library.MirClass.Warrior, Library.MirGender.Female) == 651
                            && Client.Scenes.Views.MainPanel.ClassicPortraitIndex(Library.MirClass.Wizard, Library.MirGender.Male) == 652
                            && Client.Scenes.Views.MainPanel.ClassicPortraitIndex(Library.MirClass.Taoist, Library.MirGender.Female) == 655
                            && Client.Scenes.Views.MainPanel.ClassicPortraitIndex(Library.MirClass.Assassin, Library.MirGender.Male) == -1;
                        Rectangle pane = Client.Scenes.Views.MainPanel.ClassicPortraitArea;
                        bool inPane = pane.X >= 354 && pane.Right <= 440 && pane.Y >= 32 && pane.Bottom <= 136;
                        string progData = @"D:\code\ZirconTestData\hd-pack\Data\Classic145\ProgUse.Zl";
                        bool art = true;
                        if (System.IO.File.Exists(progData))
                        {
                            using var prog = new MirLibrary(progData); prog.ReadLibrary();
                            art = Enumerable.Range(650, 6).All(i => prog.GetSize(i) == new Size(84, 94)) && prog.GetSize(660).Width == 84 && prog.GetSize(661).Width == 84
                                  && 94 + prog.GetSize(660).Height <= pane.Height;
                        }
                        var portrait = (Client.Controls.DXControl)M.GetField("ClassicPortrait", flags).GetValue(panel);
                        Check(faces && inPane && art && portrait.Parent == (Client.Controls.DXControl)M.GetField("ClassicChatFrame", flags).GetValue(panel) && !portrait.IsControl,
                            $"1.45 bar: the character's portrait (by class and gender) and health bar fill the chat box's right pane ({pane}, faces {faces}, art {art})");
                    }
                    Check(panel.NewMailIcon.Parent?.Parent == classicLayer && panel.CompletedQuestIcon.Parent?.Parent == classicLayer && panel.AvailableQuestIcon.Parent?.Parent == classicLayer,
                        "1.45 bar: the new-mail and quest alerts sit on its mail and quest buttons");
                    var root = new Client.Controls.DXControl { Size = new Size(1024, 768) };
                    root.IsVisible = true; // stands in for the scene
                    panel.Parent = root;
                    panel.Location = new Point(100, 500);
                    bool middleOpen = !panel.IsMouseOver(new Point(100 + 570, 500 + 80)) && !panel.IsMouseOver(new Point(100 + 300, 500 + 80));
                    bool endsTaken = panel.IsMouseOver(new Point(100 + 20, 500 + 40)) && panel.IsMouseOver(new Point(100 + 780, 500 + 138)) && panel.IsMouseOver(new Point(100 + 400, 500 + 10));
                    Check(middleOpen && endsTaken, $"1.45 bar: the chat log and the open pane let clicks through, the ends and the chat box's frame take them (open {middleOpen}, taken {endsTaken})");
                    byte[] barShot = null;
                    R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                    R.CaptureNextFrame((pixels, size) => barShot = pixels);
                    R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.Black, 0, 0); root.Draw(); });
                    int bw = R.GetBackBufferSize().Width;
                    int BarLum(int x, int y) => barShot == null ? -1 : barShot[(y * bw + x) * 4] + barShot[(y * bw + x) * 4 + 1] + barShot[(y * bw + x) * 4 + 2];
                    // The left end's carving, the oval, the chat box's top ornament; its black log; its open pane stays clear.
                    Check(BarLum(100 + 20, 500 + 78) > 60 && BarLum(100 + 720, 500 + 68) > 60 && BarLum(100 + 392, 500 + 20) > 60
                          && BarLum(100 + 300, 500 + 80) is > 0 and < 90 && BarLum(100 + 570, 500 + 80) is > 0 and < 90,
                        $"1.45 bar drawn: ends, chat box and its dark log show, its right pane is dark too (the map showed through it) (left {BarLum(120, 578)}, oval {BarLum(820, 568)}, ornament {BarLum(492, 520)}, log {BarLum(400, 580)}, pane {BarLum(670, 580)})");

                    {
                        // 1.45 on a wider screen: the whole bar is drawn bigger (as wide as the screen, at most a third of its height).
                        float wide = Client.Scenes.Views.MainPanel.ClassicBarScale(new Size(1440, 900));
                        float low = Client.Scenes.Views.MainPanel.ClassicBarScale(new Size(2560, 1080));
                        float small = Client.Scenes.Views.MainPanel.ClassicBarScale(new Size(800, 600));
                        Point at = panel.Location;
                        panel.SetBarScale(1.25F);
                        panel.Location = new Point(0, 500);
                        Rectangle shown = panel.VisualBounds;
                        Point back = panel.ToBar(new Point(900, 585));
                        Rectangle log = panel.FromBar(new Rectangle(178, 38, 344, 82));
                        bool mouse = panel.IsMouseOver(new Point(25, 550)) && !panel.IsMouseOver(new Point(400, 600));
                        var solid = Client.Scenes.GameScene.SolidParts(shown, true, 1.25F);
                        byte[] big = null;
                        R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                        R.CaptureNextFrame((pixels, size) => big = pixels);
                        R.RenderFrame(() =>
                        {
                            R.Clear(RenderClearFlags.Target, Color.Black, 0, 0);
                            R.PushUIScale(1F);
                            try { R.SetUIScale(1.25F, new PointF(0, 500)); root.Draw(); }
                            finally { R.PopUIScale(); }
                        });
                        int Lum(int x, int y) => big == null ? -1 : big[(y * bw + x) * 4] + big[(y * bw + x) * 4 + 1] + big[(y * bw + x) * 4 + 2];
                        // The oval at (720,68) of the bar is at 900,585 now; where it was unscaled (720,568) is the chat box's dark pane.
                        bool bigDrawn = Lum(900, 585) > 60 && Lum(720, 568) is >= 0 and < 90;
                        Check(Math.Abs(wide - 1.8F) < 0.01F && Math.Abs(low - 1080 / 3F / 152) < 0.01F && small == 1F
                              && shown == new Rectangle(0, 500, 1000, 190) && back == new Point(720, 568) && log == new Rectangle(222, 548, 430, 102)
                              && mouse && solid[0] == new Rectangle(0, 522, 222, 168) && solid[1] == new Rectangle(768, 522, 232, 168) && bigDrawn,
                            $"1.45 bar stretched across the screen: scale (1440x900 {wide}, 2560x1080 {low}, 800 {small}), on screen {shown}, mouse back {back} {mouse}, chat log {log}, solid ends {solid[0]} {solid[1]}, drawn (oval {Lum(900, 585)}, pane {Lum(720, 568)})");
                        // Text on the bigger bar is rasterised bigger too (it stayed 800x600 size in the corner of its box), and
                        // hints show next to where a button really is.
                        var acLabel = (Client.Controls.DXLabel)typeof(Client.Scenes.Views.MainPanel).GetField("ClassicACLabel", flags).GetValue(panel);
                        acLabel.Text = "105-105";
                        int TextWidth(float k)
                        {
                            panel.SetBarScale(k);
                            byte[] f = null;
                            R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                            R.CaptureNextFrame((pixels, size) => f = pixels);
                            R.RenderFrame(() =>
                            {
                                R.Clear(RenderClearFlags.Target, Color.Black, 0, 0);
                                R.PushUIScale(1F);
                                try { if (k != 1F) R.SetUIScale(k, new PointF(0, 500)); root.Draw(); }
                                finally { R.PopUIScale(); }
                            });
                            if (f == null) return -1;
                            int left = int.MaxValue, right = -1;
                            for (int y = 500 + (int)(120 * k); y < 500 + (int)(144 * k); y++)
                                for (int x = (int)(660 * k); x < (int)(714 * k); x++)
                                {
                                    int i = (y * bw + x) * 4;
                                    if (f[i + 2] > 200 && f[i + 1] > 180 && f[i] > 120) { left = Math.Min(left, x); right = Math.Max(right, x); }
                                }
                            return right < 0 ? 0 : right - left + 1;
                        }
                        int plain = TextWidth(1F), bigger = TextWidth(1.25F);
                        var mailButton = (Client.Controls.DXControl)typeof(Client.Scenes.Views.MainPanel).GetField("ClassicMailButton", flags).GetValue(panel);
                        Rectangle mailShown = mailButton.ScreenArea;
                        Check(plain > 10 && Math.Abs(bigger / (float)plain - 1.25F) < 0.15F && Math.Abs(mailShown.X - 742 * 1.25F) <= 2 && Math.Abs(mailShown.Y - (500 + (18 + 61) * 1.25F)) <= 2,
                            $"1.45 bar stretched: its text grows with it ({plain} -> {bigger} px wide), a button's hint goes where the button really is ({mailShown})");
                        acLabel.Text = string.Empty;
                        panel.SetBarScale(1F);
                        panel.Location = at;
                    }

                    // P7: windows are framed with 1.45 art under the classic style.
                    string interfaceData = @"D:\code\ZirconTestData\client-latest\Data\Interface.Zl";
                    var interfaceLib = new MirLibrary(interfaceData); interfaceLib.ReadLibrary();
                    Client.Envir.CEnvir.LibraryList[Library.LibraryFile.Interface] = interfaceLib;
                    typeof(Client.Controls.DXControl).GetField("InterfaceLibrary", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.SetValue(null, interfaceLib);
                    var window = new FrameTestWindow { Parent = root, Location = new Point(300, 100), Size = new Size(300, 200), Visible = true };
                    byte[] Shot()
                    {
                        byte[] got = null;
                        R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                        R.CaptureNextFrame((pixels, size) => got = pixels);
                        R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.Black, 0, 0); window.Draw(); });
                        return got;
                    }
                    (int r, int g, int b) Px(byte[] f, int x, int y) => f == null ? (-1, -1, -1) : (f[(y * bw + x) * 4 + 2], f[(y * bw + x) * 4 + 1], f[(y * bw + x) * 4]);
                    Client.Controls.DXWindow.InvalidateFrames();
                    var classicShot = Shot();
                    var wood = Px(classicShot, 300 + 150, 100 + 100);
                    var corner = Px(classicShot, 300 + 10, 100 + 6);
                    Client.Envir.Config.UITheme = 0;
                    Client.Controls.DXWindow.InvalidateFrames();
                    var zirconShot = Shot();
                    Check(window.CloseButton.LibraryFile == Library.LibraryFile.Interface && window.CloseButton.Index == 15, "Zircon style: the close button is Zircon's again");
                    var zircon = Px(zirconShot, 300 + 10, 100 + 6);
                    Client.Envir.Config.UITheme = 1;
                    Client.Controls.DXWindow.InvalidateFrames();
                    Shot();
                    bool closeClassic = window.CloseButton.LibraryFile == Library.LibraryFile.Classic145GameInter && window.CloseButton.Index == 1211;
                    Check(closeClassic, $"1.45 style: the window's close button is the 1.45 round one ({window.CloseButton.LibraryFile} {window.CloseButton.Index})");
                    // The minimap draws its frame over the map: the 1.45 wood must stay out of the inside (it hid the map).
                    window.FillsInside = false;
                    Client.Controls.DXWindow.InvalidateFrames();
                    var noWood = Px(Shot(), 300 + 150, 100 + 100);
                    var keptCorner = Px(Shot(), 300 + 10, 100 + 6);
                    window.FillsInside = true;
                    Client.Controls.DXWindow.InvalidateFrames();
                    Check(noWood != wood && noWood.r < 40 && keptCorner.r > 120,
                        $"1.45 style: a window drawn over its contents (the minimap) takes the frame's edges only (inside {noWood}, with the wood {wood}; corner {keptCorner})");
                    Check(wood.r > wood.b + 8 && wood.r < 120 && corner.r > 120 && corner.g > 100 && corner.b < corner.r && zircon != corner,
                        $"1.45 style: a window is framed with 1.45 art (wood inside {wood}, gold corner {corner}; Zircon frame there {zircon})");
                    {
                        // Shortcuts on the portrait: as big as other windows' text however far the bar is scaled (user 2026-12-29).
                        var shortcuts = (Client.Controls.DXLabel[])typeof(Client.Scenes.Views.MainPanel).GetField("ClassicPortraitButtons", flags).GetValue(panel);
                        float scaleBefore = panel.BarScale; Point placeBefore = panel.Location;
                        bool good = true; string sizes = "";
                        foreach (float k in new[] { 1F, 1.28F, 1.7F, 2.37F, 3F })
                        {
                            panel.SetBarScale(k);
                            Rectangle pane = Client.Scenes.Views.MainPanel.ClassicPortraitArea;
                            var at = shortcuts.Select(b => new Rectangle(b.Location, b.Size)).ToArray();
                            bool inside = at.All(r => r.X >= pane.X && r.Right <= pane.Right && r.Y > pane.Y + pane.Height / 2 && r.Bottom <= pane.Bottom - 8);
                            bool apart = !at.SelectMany((r, i) => at.Skip(i + 1).Select(o => r.IntersectsWith(o))).Any(x => x);
                            float text = shortcuts[0].Font.Size * k, full = Client.Envir.CEnvir.FontSize(8F);
                            good &= panel.BarScale == k && inside && apart && Math.Abs(text - full) < 0.1F && at.All(r => r.Width * k <= 54 && r.Height * k <= 19);
                            sizes += $"x{k}: {at[0].Width * k:0}x{at[0].Height * k:0} text {text:0.0} inside {inside} apart {apart}; ";
                            if (Environment.GetEnvironmentVariable("WINDOWCHECKS_SHOTS") is string dir)
                            {
                                panel.Location = new Point(Math.Max(-520, 400 - (int)(560 * k)), 740 - (int)(152 * k)); // the bar's own size must touch the picture, or it is not drawn
                                bool windowShown = window.Visible; window.Visible = false;
                                string[] words = shortcuts.Select(b => b.Text).ToArray(), zh = { "大补帖", "设置", "仓库", "菜单" };
                                for (int i = 0; i < 4; i++) shortcuts[i].Text = zh[i];
                                byte[] seen = null;
                                R.CaptureNextFrame((pixels, size) => seen = pixels);
                                R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.FromArgb(40, 70, 40), 0, 0); R.PushUIScale(1F); if (k > 1F) R.SetUIScale(k, panel.DisplayArea.Location); panel.Draw(); R.PopUIScale(); });
                                if (seen != null) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"portrait-{k * 100:0}-{seen.Length}.bgra"), seen);
                                for (int i = 0; i < 4; i++) shortcuts[i].Text = words[i];
                                window.Visible = windowShown;
                            }
                        }
                        panel.SetBarScale(scaleBefore); panel.Location = placeBefore;
                        Check(good, $"1.45 bar: the portrait's shortcut buttons keep the size of normal text at every bar scale ({sizes})");
                    }
                    if (Environment.GetEnvironmentVariable("WINDOWCHECKS_SHOTS") is string shots)
                    {
                        // For a look by eye: the bar with its chat box and a framed window, as raw BGRA.
                        Client.Controls.DXWindow.InvalidateFrames();
                        byte[] all = null;
                        R.CaptureNextFrame((pixels, size) => all = pixels);
                        R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.FromArgb(40, 70, 40), 0, 0); root.Draw(); });
                        if (all != null) System.IO.File.WriteAllBytes(System.IO.Path.Combine(shots, $"classic-{bw}x{all.Length / 4 / bw}.bgra"), all);
                    }
                    // A strip window (no top border: belt, buffs, typing bar...) keeps its own light look.
                    window.HasTopBorder = false;
                    Client.Controls.DXWindow.InvalidateFrames();
                    var strip = Px(Shot(), 300 + 10, 100 + 6);
                    Check(strip != corner && window.CloseButton.LibraryFile == Library.LibraryFile.Interface,
                        $"1.45 style: a window without a top border keeps the Zircon look ({strip}, close {window.CloseButton.LibraryFile})");
                    {
                        // The belt under the 1.45 style: 1.45's quick item strip, ten slots in its slot frames, not resizable;
                        // back to the Zircon belt (its own size) when the style goes back.
                        Client.Envir.Config.UITheme = 1;
                        var belt = new Client.Scenes.Views.BeltDialog { Parent = root, Location = new Point(200, 300), Visible = true };
                        bool classicBelt = belt.IsClassic && belt.Size == new Size(448, 48) && belt.Grid.Grid.Length == 10 && !belt.AllowResize
                            && belt.Grid.Grid[0].Location == new Point(17, 6) && belt.Grid.Grid[9].Location == new Point(17 + 9 * 42, 6);
                        byte[] f = null;
                        Client.Controls.DXWindow.InvalidateFrames();
                        R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                        R.CaptureNextFrame((pixels, size) => f = pixels);
                        R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.Black, 0, 0); belt.Draw(); });
                        int L(int x, int y) => f == null ? -1 : f[(y * bw + x) * 4] + f[(y * bw + x) * 4 + 1] + f[(y * bw + x) * 4 + 2];
                        // The frame between slots 7 and 8 (the repeated part) and the right end are drawn.
                        bool stripDrawn = L(200 + 17 + 6 * 42 + 38, 300 + 24) > 60 && L(200 + 448 - 8, 300 + 24) > 30 && L(200 + 4, 300 + 24) > 30;
                        // What goes into the settings while it is the strip: the Zircon belt's size, never the strip's.
                        Size saved = (Size)typeof(Client.Scenes.Views.BeltDialog).GetProperty("SavedSize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(belt);
                        Point savedAt = (Point)typeof(Client.Scenes.Views.BeltDialog).GetProperty("SavedLocation", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(belt);
                        Client.Envir.Config.UITheme = 0;
                        belt.ApplyTheme();
                        bool back = !belt.IsClassic && belt.Size != new Size(448, 48) && belt.AllowResize && saved == belt.Size
                            && belt.Location == savedAt;
                        Size zirconBelt = belt.Size;
                        belt.Size = new Size(448, 48); // a strip size restored on the Zircon belt (saved by an older build)
                        back &= belt.Grid.Grid.Length <= 10;
                        belt.Size = zirconBelt;
                        Check(classicBelt && stripDrawn && back,
                            $"1.45 belt: the quick item strip with ten slots in its frames ({classicBelt}, drawn {stripDrawn}: {L(200 + 17 + 6 * 42 + 38, 324)} {L(640, 324)} {L(204, 324)}), the Zircon belt again after, its size saved meanwhile, never more than ten cells, back where it was ({back}: saved {saved} at {savedAt}, now {belt.Location})");
                        belt.Dispose();
                        Client.Envir.Config.UITheme = 1;
                    }
                    ClassicWindows.Run(Check, root, bw);
                    {
                        // P9-17: the picture of digits, 160x56 points drawn at 320x112; here the left half dark, the right half light.
                        var before = Client.Controls.DXControl.ActiveScene;
                        using var humanScene = new RecordingScene(new Size(1024, 768));
                        Client.Controls.DXControl.ActiveScene = humanScene;
                        string file = Environment.GetEnvironmentVariable("HUMANCHECK_PICTURE");
                        byte[] points = file == null ? Enumerable.Range(0, 160 * 56).Select(i => (byte)(i % 160 < 80 ? 20 : 220)).ToArray() : System.IO.File.ReadAllBytes(file)[^(160 * 56)..];
                        void Say(Library.Network.ServerPackets.HumanCheckState state, int tries) => Client.Scenes.Views.HumanCheckDialog.Handle(new Library.Network.ServerPackets.ZZZZZZZZHumanCheck
                        { State = state, Picture = points, Width = 160, Height = 56, TriesLeft = tries, Seconds = 90 });
                        Say(Library.Network.ServerPackets.HumanCheckState.Ask, 3);
                        var human = Client.Scenes.Views.HumanCheckDialog.Current;
                        human.Process();
                        var picture = (Client.Controls.DXControl)typeof(Client.Scenes.Views.HumanCheckDialog).GetField("Picture", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(human);
                        byte[] seen = null;
                        for (int i = 0; i < 2; i++) R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.Black, 0, 0); human.Draw(); });
                        R.CaptureNextFrame((pixels, size) => seen = pixels);
                        R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.Black, 0, 0); human.Draw(); });
                        int At(int x, int y) => seen == null ? -1 : seen[((picture.DisplayArea.Y + y) * bw + picture.DisplayArea.X + x) * 4];
                        if (seen != null && Environment.GetEnvironmentVariable("WINDOWCHECKS_SHOTS") is string humanShots)
                            System.IO.File.WriteAllBytes(System.IO.Path.Combine(humanShots, $"human-{bw}x{seen.Length / 4 / bw}.bgra"), seen);
                        int left = At(40, 56), right = At(280, 56);
                        Check(!human.CloseButton.Visible && (file != null || left is > 10 and < 30 && right is > 210 and < 230), $"the human check shows the server's picture and has no close button in the game (left {left}, right {right})");
                        Say(Library.Network.ServerPackets.HumanCheckState.Ask, 2);
                        bool same = ReferenceEquals(human, Client.Scenes.Views.HumanCheckDialog.Current);
                        Say(Library.Network.ServerPackets.HumanCheckState.Passed, 0);
                        Check(same && Client.Scenes.Views.HumanCheckDialog.Current == null && human.IsDisposed, "a wrong answer brings a new picture into the same window; it goes when passed");
                        Client.Controls.DXControl.ActiveScene = before;
                    }
                    // Phase 10: the phone's buttons as they are drawn (on a 1365x768 phone-shaped scene).
                    {
                        using var phoneScene = new RecordingScene(new Size(1024, 768));
                        var before = Client.Controls.DXControl.ActiveScene;
                        Client.Controls.DXControl.ActiveScene = phoneScene;
                        var phoneButtons = new Client.Scenes.Views.PhoneButtons { Parent = phoneScene };
                        phoneButtons.Arrange(new Size(1024, 768), 768 - 130);
                        byte[] frame = null; Size frameSize = Size.Empty;
                        R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.FromArgb(255, 60, 110, 60), 0, 0); phoneButtons.Draw(); });
                        R.CaptureNextFrame((pixels, size) => { frame = pixels; frameSize = size; });
                        R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.FromArgb(255, 60, 110, 60), 0, 0); phoneButtons.Draw(); });
                        var wrong = new List<string>();
                        foreach (var (kind, index, area) in Client.Scenes.Views.PhoneButtons.Layout(new Size(1024, 768), 768 - 130))
                        {
                            if (kind == Client.Scenes.Views.PhoneButtonKind.Stick) continue; // see-through on purpose; its knob is light
                            int dark = 0, light = 0, all = 0;
                            for (int y = area.Top + 3; y < area.Bottom - 3 && frame != null; y++)
                                for (int x = area.Left + 3; x < area.Right - 3; x++)
                                {
                                    if (!Client.Scenes.Views.PhoneButtons.Hits(area, new Point(x, y), 0.88F)) continue;
                                    int g = frame[(y * frameSize.Width + x) * 4 + 1];
                                    all++; if (g < 90) dark++; if (g > 180) light++;
                                }
                            bool words = kind is Client.Scenes.Views.PhoneButtonKind.Attack or Client.Scenes.Views.PhoneButtonKind.PickUp or Client.Scenes.Views.PhoneButtonKind.Skill;
                            if (all == 0 || dark < all / 2 || words && light < 8) wrong.Add($"{kind}{index}: {dark} dark, {light} light of {all}");
                        }
                        if (frame != null && Environment.GetEnvironmentVariable("WINDOWCHECKS_SHOTS") is string phoneShots && phoneShots.Length > 1)
                            File.WriteAllBytes(Path.Combine(phoneShots, $"phone-{frameSize.Width}x{frameSize.Height}.bgra"), frame);
                        // The corner with the bars: half the health is half a red bar, the rest dark; full mana is blue to its end.
                        using (var several = new Client.Controls.DXControl { Parent = phoneScene, Size = new Size(50, 50) })
                        {
                            // A window that comes to the front while its neighbours are being processed (the belt on a phone's first frame).
                            var first = new Client.Controls.DXControl { Parent = several, Size = new Size(9, 9) };
                            var second = new Client.Controls.DXControl { Parent = several, Size = new Size(9, 9) };
                            var third = new Client.Controls.DXControl { Parent = several, Size = new Size(9, 9) };
                            int ran = 0; string stopped = "";
                            second.ProcessAction = () => first.BringToFront();
                            third.ProcessAction = () => ran++;
                            try { several.Process(); several.Process(); } catch (Exception ex) { stopped = ex.Message; }
                            Check(stopped == "" && ran > 0, $"a window coming to the front does not stop the others' processing ({stopped} {ran})");
                        }
                        using (var status = new Client.Scenes.Views.PhoneStatus { Parent = phoneScene })
                        {
                            status.Arrange(new Size(1024, 768));
                            var draw = typeof(Client.Scenes.Views.PhoneStatus).GetMethod("Draw", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(int), typeof(float), typeof(float), typeof(float?), typeof(float)]);
                            byte[] shown = null; Size wide = Size.Empty;
                            void Frame() => R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.FromArgb(255, 60, 110, 60), 0, 0); draw.Invoke(status, [650, 0.5F, 1F, null, 0.25F]); });
                            Frame();
                            R.CaptureNextFrame((pixels, size) => { shown = pixels; wide = size; });
                            Frame();
                            var at = Client.Scenes.Views.PhoneStatus.Layout(new Size(1024, 768));
                            (int B, int G, int R) Dot(Rectangle row, float along) { int i = ((status.Location.Y + row.Y + row.Height * 3 / 4) * wide.Width + status.Location.X + row.X + (int)(row.Width * along)) * 4; return (shown[i], shown[i + 1], shown[i + 2]); }
                            var full = shown == null ? default : Dot(at.Health, 0.4F); var empty = shown == null ? default : Dot(at.Health, 0.6F); var mana = shown == null ? default : Dot(at.Mana, 0.95F);
                            Check(full.R > 150 && full.G < 60 && empty.R < 60 && empty.G < 60 && mana.B > 150 && mana.R < 80, $"phone status: the bars are as long as what is left ({full}, {empty}, {mana})");
                        }
                        // The bag is a picture, not a DXWindow: it takes the finger all the same; what is hidden or no control does not.
                        using (var bag = new Client.Controls.DXControl { Parent = phoneScene, Location = new Point(600, 300), Size = new Size(200, 200) })
                        {
                            bool Covered(int x, int y) => Client.Scenes.Views.PhoneButtons.Covered(phoneScene, phoneButtons, new Point(x, y));
                            bool on = Covered(650, 350), beside = Covered(500, 350);
                            bag.Visible = false; bool hidden = Covered(650, 350);
                            bag.Visible = true; bag.IsControl = false; bool picture = Covered(650, 350);
                            Check(on && !beside && !hidden && !picture, $"phone buttons: any window over them takes the finger ({on}, {beside}, {hidden}, {picture})");
                        }
                        // A finger that just misses a button means it; one on something else that takes clicks, or too far off, does not.
                        using (var shop = new Client.Controls.DXControl { Parent = phoneScene, Location = new Point(300, 200), Size = new Size(300, 200) })
                        {
                            var close = new Client.Controls.DXButton { Parent = shop, Location = new Point(280, 4), Size = new Size(16, 16) };
                            var entry = new Client.Controls.DXControl { Parent = shop, Location = new Point(200, 4), Size = new Size(60, 16) };
                            entry.MouseClick += (o, e) => { };
                            bool On(int x, int y) => phoneScene.ControlAt(Client.Controls.FingerAim.At(phoneScene, new Point(x, y), 30)) == close;
                            bool inside = On(588, 212), below = On(588, 240), outside = On(610, 190), far = On(588, 262), row = On(555, 212);
                            Point same = Client.Controls.FingerAim.At(phoneScene, new Point(555, 212), 30);
                            close.Enabled = false; bool off = phoneScene.ControlAt(Client.Controls.FingerAim.At(phoneScene, new Point(588, 240), 30)) == close;
                            Check(inside && below && outside && !far && !row && same == new Point(555, 212) && !off, $"finger: a tap beside a small button presses it, not from afar, from another choice or when it is off ({inside}, {below}, {outside}, {far}, {row}, {off})");
                        }
                        // A finger dragged on a list moves the list with it; on the bar itself, or where nothing scrolls, it stays a drag.
                        using (var list = new Client.Controls.DXControl { Parent = phoneScene, Location = new Point(100, 100), Size = new Size(220, 300) })
                        {
                            var row = new Client.Controls.DXControl { Parent = list, Location = new Point(0, 40), Size = new Size(200, 30) };
                            var bar = new Client.Controls.DXVScrollBar { Parent = list, Location = new Point(204, 0), Size = new Size(14, 300), VisibleSize = 10, MaxValue = 30 };
                            var up = Client.Controls.FingerScroll.At(row, new Point(150, 150));
                            up?.Invoke(-90); int third = bar.Value; up?.Invoke(-3000); int end = bar.Value; up?.Invoke(0); int back = bar.Value;
                            bool knob = Client.Controls.FingerScroll.At(bar.PositionBar, new Point(310, 150)) == null;
                            bar.MaxValue = 8; bool allShown = Client.Controls.FingerScroll.At(row, new Point(150, 150)) == null;
                            // The scene can go while the finger is down (the connection drops): the finger then moves nothing.
                            var gone = new Client.Controls.DXVScrollBar { Parent = row, Location = new Point(180, 0), Size = new Size(14, 30), VisibleSize = 10, MaxValue = 30 };
                            gone.Value = 5; row.Size = new Size(200, 80); gone.Size = new Size(14, 80);
                            var held = Client.Controls.FingerScroll.At(row, new Point(150, 150));
                            gone.Dispose(); bool safe = held != null;
                            try { held?.Invoke(0); } catch (Exception) { safe = false; }
                            Check(third == 3 && end == 20 && back == 0 && knob && allShown && safe, $"finger scrolling: the list follows the finger to its ends, not from the bar or when all is shown ({third}, {end}, {back}, {knob}, {allShown}, {safe})");

                            var tab = new Client.Controls.DXConfigTab { Parent = list, Size = new Size(200, 100) };
                            for (int i = 0; i < 3; i++) tab.AddSection(new Client.Controls.DXConfigSection("t") { Parent = tab, Size = new Size(200, 150) });
                            var settings = Client.Controls.FingerScroll.At(tab.Sections[1], new Point(150, 150));
                            settings?.Invoke(-60); int down = tab.ScrollOffsetY, first = tab.Sections[0].Location.Y; settings?.Invoke(-900);
                            var closing = Client.Controls.FingerScroll.At(tab, new Point(150, 150));
                            int all = tab.ScrollOffsetY, page = tab.Size.Height;
                            var combo = new Client.Controls.DXComboBox { Parent = list, Size = new Size(80, 16) };
                            combo.Showing = true; combo.Visible = false;
                            Check(!combo.Showing, "a drop-down's open list goes when its window closes");
                            tab.Dispose(); bool tabSafe = true;
                            try { closing?.Invoke(-10); } catch (Exception) { tabSafe = false; }
                            Check(tabSafe && down == 60 && first == -60 && all == 460 - page, $"finger scrolling: the settings page too, and not once it is gone ({down}, {first}, {all} of {460 - page}, {tabSafe})");
                        }
                        Check(wrong.Count == 0, $"phone buttons: each is drawn in its place, see-through dark with its words {string.Join("; ", wrong)}");
                        Client.Controls.DXControl.ActiveScene = before;
                    }
                    window.Dispose();
                    typeof(Client.Controls.DXControl).GetField("InterfaceLibrary", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.SetValue(null, null);
                    Client.Envir.CEnvir.LibraryList.Remove(Library.LibraryFile.Interface);
                    interfaceLib.Dispose();
                    Client.Envir.Config.UITheme = 0;
                    panel.ApplyTheme();
                    Check(panel.Size == zirconSize && zirconLayer.Visible && !classicLayer.Visible && !panel.PassThrough && panel.NewMailIcon.Parent?.Parent == zirconLayer,
                        "1.45 theme switched back: the Zircon bar again (alerts back on its buttons)");
                    root.Dispose();
                    Client.Envir.CEnvir.LibraryList.Remove(Library.LibraryFile.GameInter);
                    Client.Envir.CEnvir.LibraryList.Remove(Library.LibraryFile.Classic145GameInter);
                    zirconLib.Dispose(); classicLib.Dispose();
                }
            }
        }
        // Phase 10: Android's screens are RGBA and often turned on their side.
        {
            static VK.SurfaceFormatKHR F(VK.Format format, VK.ColorSpaceKHR space = VK.ColorSpaceKHR.SpaceSrgbNonlinearKhr) => new(format, space);
            static VK.Format? Pick(params VK.SurfaceFormatKHR[] formats) => Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.PickSurfaceFormat(formats)?.Format;
            Check(Pick(F(VK.Format.R8G8B8A8Unorm), F(VK.Format.B8G8R8A8Unorm)) == VK.Format.B8G8R8A8Unorm && Pick(F(VK.Format.R8G8B8A8Srgb), F(VK.Format.R5G6B5UnormPack16), F(VK.Format.R8G8B8A8Unorm)) == VK.Format.R8G8B8A8Unorm
                && Pick(F(VK.Format.R5G6B5UnormPack16)) == null, "phones: a screen with only RGBA is drawn on too, BGRA stays first");
            Check(Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.ChooseTransform(VK.SurfaceTransformFlagsKHR.IdentityBitKhr | VK.SurfaceTransformFlagsKHR.Rotate90BitKhr, VK.SurfaceTransformFlagsKHR.Rotate90BitKhr) == VK.SurfaceTransformFlagsKHR.IdentityBitKhr
                && Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.ChooseTransform(VK.SurfaceTransformFlagsKHR.Rotate90BitKhr, VK.SurfaceTransformFlagsKHR.Rotate90BitKhr) == VK.SurfaceTransformFlagsKHR.Rotate90BitKhr
                && Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.ChooseCompositeAlpha(VK.CompositeAlphaFlagsKHR.InheritBitKhr) == VK.CompositeAlphaFlagsKHR.InheritBitKhr
                && Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline.ChooseCompositeAlpha(VK.CompositeAlphaFlagsKHR.InheritBitKhr | VK.CompositeAlphaFlagsKHR.OpaqueBitKhr) == VK.CompositeAlphaFlagsKHR.OpaqueBitKhr,
                "phones: the system turns the picture for a phone held sideways");
        }
        // Phase 10: phones have no shader compiler: the shaders built into the library are the current sources compiled.
        {
            var pipeline = typeof(R).Assembly.GetType("Shared.Rendering.SilkVulkan.SilkVulkanRenderingPipeline");
            var compile = pipeline.GetMethod("CompileShaderFromFile", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var stale = new System.Collections.Generic.List<string>();
            foreach (var (file, kind) in new[] { ("Texture.vert", 0), ("Texture.frag", 1), ("Line.vert", 0), ("Line.frag", 1) })
            {
                byte[] now = (byte[])compile.Invoke(null, new object[] { file, Enum.ToObject(compile.GetParameters()[1].ParameterType, kind) });
                if (Environment.GetEnvironmentVariable("WRITE_SPIRV") is string folder && folder.Length > 1) System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, file + ".spv"), now);
                byte[] builtIn = (byte[])pipeline.GetMethod("BuiltInShader").Invoke(null, new object[] { file });
                if (builtIn == null || !builtIn.AsSpan().SequenceEqual(now)) stale.Add(file);
            }
            Check(stale.Count == 0, $"the built-in shaders for phones are the current ones{(stale.Count == 0 ? "" : ": make them again with WRITE_SPIRV=<Shaders folder>, stale: " + string.Join(", ", stale))}");
        }
        // Phase 10: most phones cannot read DXT pictures: decoded by the program they look the same as decoded by the chip.
        foreach (var (format, blockSize) in new[] { (RenderTextureFormat.Dxt1, 8), (RenderTextureFormat.Dxt5, 16) })
        {
            const int side = 256;
            var random = new Random(7);
            byte[] blocks = new byte[side / 4 * (side / 4) * blockSize];
            random.NextBytes(blocks);
            for (int i = 0; i < blocks.Length / 10; i += blockSize) blocks.AsSpan(i + (blockSize - 8), 4).Clear(); // equal end colours
            if (blockSize == 8) for (int i = 0; i < blocks.Length / 5; i += 8) { blocks.AsSpan(i, 4).Clear(); blocks.AsSpan(i + 4, 4).Fill(255); } // clear blocks
            byte[][] shots = new byte[2][]; int[] counted = new int[2];
            for (int run = 0; run < 2; run++)
            {
                Environment.SetEnvironmentVariable("ZIRCON_VK_NO_BC", run == 1 ? "1" : null);
                using (R.CreateSession(RenderingPipelineIds.SilkVulkan, new RenderingPipelineContext(vkWindow, new RenderingHostSettings
                {
                    GameSize = new Size(1024, 768), GetActiveSceneSize = () => new Size(1024, 768), GetMonitorScale = _ => 1F, VSync = false,
                    SaveException = ex => throw new Exception("Render failed", ex),
                })))
                {
                    vkWindow.ClientSize = new Size(1024, 768);
                    vkWindow.PumpEvents();
                    R.SetResolution(new Size(1024, 768));
                    if (run == 0 && Environment.GetEnvironmentVariable("ZIRCON_VK_RGBA") == "1") // the whole suite can run in Android's picture format
                    {
                        object live = typeof(R).GetField("_activePipeline", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.GetValue(null);
                        object used = live?.GetType().GetField("_swapchainFormat", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(live);
                        if (blockSize == 8) Check(used is VK.Format.R8G8B8A8Unorm, $"this run draws in RGBA, as Android does ({used})");
                    }
                    counted[run] = R.TextureBytes(new Size(side, side), blocks.Length);
                    RenderTexture picture = R.CreateTexture(new Size(side, side), format, RenderTextureUsage.None, RenderTexturePool.Managed);
                    using (TextureLock locked = R.LockTexture(picture, TextureLockMode.Discard))
                        System.Runtime.InteropServices.Marshal.Copy(blocks, 0, locked.DataPointer, blocks.Length);
                    R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                    int slot = run;
                    R.CaptureNextFrame((pixels, _) => shots[slot] = pixels);
                    R.RenderFrame(() =>
                    {
                        R.Clear(RenderClearFlags.Target, Color.FromArgb(255, 40, 80, 120), 0, 0);
                        R.DrawTexture(picture, new Rectangle(0, 0, side, side), new RectangleF(0, 0, side, side), Color.White);
                    });
                    R.ReleaseTexture(picture);
                }
            }
            Environment.SetEnvironmentVariable("ZIRCON_VK_NO_BC", null);
            int worst = 0, off = 0, drawn = 0;
            if (shots[0] != null && shots[1] != null)
                for (int y = 0; y < side; y++)
                    for (int x = 0; x < side; x++)
                        for (int c = 0; c < 3; c++)
                        {
                            int at = (y * 1024 + x) * 4 + c, difference = Math.Abs(shots[0][at] - shots[1][at]);
                            worst = Math.Max(worst, difference);
                            if (difference > 8) off++;
                            if (Math.Abs(shots[0][at] - new[] { 120, 80, 40 }[c]) > 8) drawn++;
                        }
            Check(shots[0] != null && shots[1] != null && off == 0 && drawn > side * side && counted[0] == blocks.Length && counted[1] == side * side * 4,
                $"{format} decoded by the program (phones) looks as decoded by the graphics chip, and its real memory is counted (biggest difference {worst}/255, {off} colours off by more than 8, {drawn} drawn; {counted[0]} and {counted[1]} bytes)");
        }
        // Lines wider than one pixel where the device has no wide lines (MoltenVK on a Mac): drawn as quads.
        foreach (bool forceQuads in new[] { false, true })
        {
            Environment.SetEnvironmentVariable("ZIRCON_VK_NO_WIDE_LINES", forceQuads ? "1" : null);
            byte[] lines = null; Size linesSize = Size.Empty; bool back = false;
            using (R.CreateSession(RenderingPipelineIds.SilkVulkan, new RenderingPipelineContext(vkWindow, new RenderingHostSettings
            {
                GameSize = new Size(1024, 768), GetActiveSceneSize = () => new Size(1024, 768), GetMonitorScale = _ => 1F, VSync = false,
                SaveException = ex => throw new Exception("Render failed", ex),
            })))
            {
                vkWindow.ClientSize = new Size(1024, 768);
                vkWindow.PumpEvents();
                R.SetResolution(new Size(1024, 768));
                R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                R.CaptureNextFrame((pixels, size) => { lines = pixels; linesSize = size; });
                R.RenderFrame(() =>
                {
                    R.Clear(RenderClearFlags.Target, Color.Black, 0, 0);
                    R.SetLineWidth(5F);
                    R.DrawLine(new[] { new LinePoint(100, 100), new LinePoint(300, 100), new LinePoint(300, 200) }, Color.FromArgb(255, 0, 255, 0));
                    R.SetLineWidth(1F);
                });
                if (forceQuads) // phase 10: twice, as a player switches apps more than once
                {
                    back = true;
                    for (int round = 0; round < 2; round++)
                    {
                        R.SurfaceLost();
                        byte[] after = null;
                        for (int i = 0; i < 3; i++) R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.Black, 0, 0));
                        R.CaptureNextFrame((pixels, _) => after = pixels);
                        bool drawn = R.RenderFrame(() => R.Clear(RenderClearFlags.Target, Color.FromArgb(255, 10, 200, 30), 0, 0));
                        back &= drawn && after != null && after[(400 * 1024 + 500) * 4 + 1] is > 195 and < 205;
                    }
                }
            }
            if (forceQuads) Check(back, "back from the background: with its drawing surface taken away the game makes a new one and draws on");
            int Green(int x, int y) => lines == null ? -1 : lines[(y * linesSize.Width + x) * 4 + 1];
            Check(lines != null && linesSize == new Size(1024, 768) && Green(200, 98) > 200 && Green(200, 102) > 200 && Green(200, 105) < 50 && Green(302, 150) > 200 && Green(310, 150) < 50,
                $"a 5 px line is 5 px thick{(forceQuads ? " drawn as quads (no wide lines, as on MoltenVK)" : "")} (green at 200,98/102: {Green(200, 98)}/{Green(200, 102)}, past it: {Green(200, 105)})");
        }
        Environment.SetEnvironmentVariable("ZIRCON_VK_NO_WIDE_LINES", null);
    }
}

// ---------------- Part 2: the client's SDL game window turns SDL events into the game's input ----------------
Library.ConfigReader.ConfigObjects[typeof(Client.Envir.Translations.EnglishMessages)] = new Client.Envir.Translations.EnglishMessages();
Library.ConfigReader.ConfigObjects[typeof(Client.Envir.Translations.ChineseMessages)] = new Client.Envir.Translations.ChineseMessages();
Client.Envir.Config.WindowScalePercent = Client.Envir.Config.UIScalePercent = 100;
using (var sdl = new SdlRenderWindow("T-WIN input", new Size(1024, 768), hidden: true))
{
    var game = new Client.Platform.SdlGameWindow(sdl);
    Client.Envir.CEnvir.Target = game;
    Client.Platform.PlatformServices.Window = game;
    Client.Platform.PlatformServices.OwnTextEditor = true;
    Client.Platform.PlatformServices.Clipboard = game;
    using var session2 = R.CreateSession(RenderingPipelineIds.SilkDXD3D11, new RenderingPipelineContext(sdl, new RenderingHostSettings
    {
        GameSize = new Size(1024, 768),
        GetActiveSceneSize = () => new Size(1024, 768),
        GetMonitorScale = _ => 1F,
        VSync = false,
        SaveException = ex => throw new Exception("Render failed", ex),
    }));
    Size desktop = DisplayScreen.PrimaryScreen.Bounds.Size;
    Check(R.GetSupportedResolutions().Contains(desktop) && R.GetSupportedResolutions().Max(r => (long)r.Width * r.Height) >= (long)desktop.Width * desktop.Height,
        $"the game resolutions go up to the display's own size ({desktop}; offered: {string.Join(", ", R.GetSupportedResolutions().Select(r => $"{r.Width}x{r.Height}"))})");
    using var scene = new RecordingScene(new Size(1024, 768));
    Client.Controls.DXControl.ActiveScene = scene;
    Client.Envir.CEnvir.Now = DateTime.Now;

    void Push(Event e) { unsafe { SdlRenderWindow.Sdl.PushEvent(&e); } }
    void Key(EventType type, Scancode code, Keymod mod = Keymod.None, KeyCode sym = KeyCode.KUnknown)
    {
        Event e = default;
        e.Type = (uint)type;
        e.Key.WindowID = sdl.WindowId;
        e.Key.Keysym.Scancode = code;
        e.Key.Keysym.Sym = (int)sym;
        e.Key.Keysym.Mod = (ushort)mod;
        Push(e);
    }
    void Text(string value)
    {
        Event e = default;
        e.Type = (uint)EventType.Textinput;
        e.Text.WindowID = sdl.WindowId;
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value);
        unsafe { for (int i = 0; i < bytes.Length; i++) e.Text.Text[i] = bytes[i]; e.Text.Text[bytes.Length] = 0; }
        Push(e);
    }
    void Button(EventType type, byte button, int x, int y, byte clicks = 1)
    {
        Event e = default;
        e.Type = (uint)type;
        e.Button.WindowID = sdl.WindowId;
        e.Button.Button = button; e.Button.Clicks = clicks; e.Button.X = x; e.Button.Y = y;
        e.Button.State = (byte)(type == EventType.Mousebuttondown ? 1 : 0);
        Push(e);
    }
    void Pump() { sdl.PumpEvents(); }

    scene.Log.Clear();
    Key(EventType.Keydown, Scancode.ScancodeA, Keymod.Lshift, KeyCode.KA);
    Key(EventType.Keyup, Scancode.ScancodeA, Keymod.Lshift, KeyCode.KA);
    Pump();
    Check(string.Join(" | ", scene.Log) == "down A, Shift | press A | up A, Shift", $"a key gives KeyDown, KeyPress, KeyUp as in WinForms ({string.Join(" | ", scene.Log)})");

    scene.Log.Clear();
    Key(EventType.Keydown, Scancode.ScancodeF5, sym: KeyCode.KF5);
    Key(EventType.Keydown, Scancode.ScancodeBackspace, sym: KeyCode.KBackspace);
    Key(EventType.Keydown, Scancode.ScancodeC, Keymod.Lctrl, KeyCode.KC);
    Key(EventType.Keydown, Scancode.ScancodeReturn, sym: KeyCode.KReturn);
    Key(EventType.Keydown, Scancode.Scancode1, Keymod.Lshift, KeyCode.K1);
    Pump();
    Check(string.Join(" | ", scene.Log) == "down F5 | down Back | press \\b | down C, Control | press \\u0003 | down Enter | press \\r | down D1, Shift | press !",
        $"function keys give no character; Backspace, Ctrl+C, Enter and Shift+1 give WinForms' characters ({string.Join(" | ", scene.Log)})");

    // Every key the game can bind maps to the same Windows key code WinForms gives.
    bool allMapped = Enumerable.Range(4, 26).All(sc => Client.Platform.SdlGameWindow.ToMir((Scancode)sc) == Client.Platform.MirKeys.A + (sc - 4))
        && Client.Platform.SdlGameWindow.ToMir(Scancode.ScancodeKP7) == Client.Platform.MirKeys.NumPad7
        && Client.Platform.SdlGameWindow.ToMir(Scancode.ScancodeGrave) == Client.Platform.MirKeys.Oemtilde
        && Client.Platform.SdlGameWindow.ToMir(Scancode.ScancodeF12) == Client.Platform.MirKeys.F12
        && Client.Platform.SdlGameWindow.ToMir(Scancode.ScancodeRshift) == Client.Platform.MirKeys.ShiftKey;
    Check(allMapped, "SDL keys map to the Windows key codes the key bindings use (letters, keypad, ~, F12, right Shift)");

    // Mouse: down, then click, then up (as WinForms); a double click; the wheel; moves with buttons held.
    scene.Log.Clear();
    Button(EventType.Mousebuttondown, 1, 300, 200);
    Button(EventType.Mousebuttonup, 1, 300, 200);
    Button(EventType.Mousebuttondown, 1, 300, 200, 2);
    Button(EventType.Mousebuttonup, 1, 300, 200, 2);
    Button(EventType.Mousebuttondown, 3, 10, 20);
    Button(EventType.Mousebuttonup, 3, 10, 20);
    Pump();
    Check(string.Join(" | ", scene.Log) == "mdown Left 1 300,200 | click Left 1 300,200 | mup Left 300,200 | mdown Left 2 300,200 | click Left 2 300,200 | mup Left 300,200 | mdown Right 1 10,20 | click Right 1 10,20 | mup Right 10,20",
        $"mouse buttons in WinForms' order, with double clicks ({string.Join(" | ", scene.Log)})");
    scene.Log.Clear();
    Event motion = default; motion.Type = (uint)EventType.Mousemotion; motion.Motion.WindowID = sdl.WindowId; motion.Motion.X = 400; motion.Motion.Y = 300; motion.Motion.State = 1; Push(motion);
    Event wheel = default; wheel.Type = (uint)EventType.Mousewheel; wheel.Wheel.WindowID = sdl.WindowId; wheel.Wheel.Y = 1; Push(wheel);
    wheel.Wheel.Y = -2; Push(wheel);
    Pump();
    Check(string.Join(" | ", scene.Log) == "move Left 400,300 | wheel 120 400,300 | wheel -240 400,300", $"moves carry the held buttons; the wheel gives 120 a notch at the mouse ({string.Join(" | ", scene.Log)})");

    // Cursors: a resize arrow shown for the moment goes when the mouse moves on; the window's own cursor stays.
    game.ShowCursor(Client.Platform.MirCursor.SizeWE, false);
    var shownArrow = game.ShownCursor;
    motion.Motion.X = 410; Push(motion); Pump();
    var afterMove = game.ShownCursor;
    game.ShowCursor(Client.Platform.MirCursor.IBeam, true);
    motion.Motion.X = 420; Push(motion); Pump();
    var keptBeam = game.ShownCursor;
    game.ShowCursor(Client.Platform.MirCursor.Default, true);
    scene.Log.Clear();
    Check(shownArrow == Client.Platform.MirCursor.SizeWE && afterMove == Client.Platform.MirCursor.Default && keptBeam == Client.Platform.MirCursor.IBeam,
        $"a resize arrow lasts until the mouse moves on (as on Windows), a set window cursor stays ({shownArrow} -> {afterMove}; {keptBeam})");

    // Focus: losing it releases the modifier keys.
    Client.Envir.CEnvir.Ctrl = true;
    Event focus = default; focus.Type = (uint)EventType.Windowevent; focus.Window.WindowID = sdl.WindowId; focus.Window.Event = (byte)WindowEventID.FocusLost; Push(focus);
    Pump();
    Check(!Client.Envir.CEnvir.Ctrl, "losing focus releases Ctrl/Shift/Alt (as TargetForm)");

    // A text box: the IME's committed text arrives as SDL text; keys type through it, not twice.
    var box = new Client.Controls.DXTextBox { Parent = scene, Location = new Point(100, 100), Size = new Size(300, 20), IsVisible = true };
    box.SetFocus();
    Text("中文");
    Key(EventType.Keydown, Scancode.ScancodeA, sym: KeyCode.KA);
    Text("a");
    Key(EventType.Keydown, Scancode.ScancodeBackspace, sym: KeyCode.KBackspace);
    Pump();
    Check(box.TextBox.Text == "中文", $"a text box takes the IME's text and SDL's typed text once; Backspace deletes ({box.TextBox.Text})");
    // Clicking the box (down, then up) gives it focus and keeps it: the mouse-up used to take it away again (macOS login).
    Client.Controls.DXTextBox.ActiveTextBox = null;
    Client.Controls.DXControl.FocusControl = null;
    // (The recording scene keeps mouse events to itself, so the box gets them as the scene would pass them on.)
    var click = new Client.Platform.MirMouseEventArgs(Client.Platform.MirMouseButtons.Left, 1, 150, 110, 0);
    box.OnMouseDown(click); box.OnMouseUp(click);
    bool keptFocus = Client.Controls.DXTextBox.ActiveTextBox == box;
    box.OnMouseDown(click); box.OnMouseUp(click);
    Check(box.UsesOwnEditor && keptFocus && Client.Controls.DXTextBox.ActiveTextBox == box, $"a click gives the game's own text box focus and the mouse-up does not take it away (own editor {box.UsesOwnEditor})");
    Client.Controls.DXTextBox.ActiveTextBox = null;
    box.Dispose();

    // The settings page scrolls about three rows a notch (it moved 10 pixels), wheel down shows what is below, and it
    // reaches both ends exactly.
    {
        var tab = new Client.Controls.DXConfigTab { Size = new Size(360, 300) };
        for (int i = 0; i < 3; i++)
        {
            var section = new Client.Controls.DXConfigSection("s" + i) { Parent = tab };
            section.Size = new Size(348, 250);
            tab.AddSection(section);
        }
        int notch = Client.Platform.PlatformServices.WheelDelta;
        var down = new Client.Platform.MirMouseEventArgs(Client.Platform.MirMouseButtons.None, 0, 10, 10, -notch);
        var up = new Client.Platform.MirMouseEventArgs(Client.Platform.MirMouseButtons.None, 0, 10, 10, notch);
        tab.OnMouseWheel(down);
        int one = tab.ScrollOffsetY;
        for (int i = 0; i < 20; i++) tab.OnMouseWheel(down);
        int bottom = tab.ScrollOffsetY;
        tab.OnMouseWheel(up);
        int back = tab.ScrollOffsetY;
        for (int i = 0; i < 20; i++) tab.OnMouseWheel(up);
        Check(one >= 60 && bottom == 3 * 250 + 10 - 300 && back == bottom - one && tab.ScrollOffsetY == 0 && tab.Sections[0].Location.Y == 0,
            $"settings page: a wheel notch scrolls about three rows down ({one} px), to the very bottom ({bottom} of {3 * 250 + 10 - 300}) and back to the top ({tab.ScrollOffsetY})");
        tab.Dispose();
    }

    // The auto potion window: the quick set controls (比例 %, 快速设置, 按缺血量) and each row's mode box fit inside it.
    {
        string why = "";
        bool fits = false;
        try
        {
            var dialog = new Client.Scenes.Views.AutoPotionDialog();
            var footer = new Client.Controls.DXControl[] { dialog.QuickPercentBox, dialog.QuickButton, dialog.MissingButton };
            int right = footer.Max(c => c.Location.X + c.Size.Width);
            var row = dialog.Rows[0];
            bool rowFits = row.ModeBox.Location.X >= row.HealthTargetBox.Location.X + row.HealthTargetBox.Size.Width && row.ModeBox.Location.X + row.ModeBox.Size.Width <= row.Size.Width
                           && row.ModeBox.Location.Y >= row.EnabledCheckBox.Location.Y + row.EnabledCheckBox.Size.Height - 2;
            bool apart = dialog.QuickButton.Location.X >= dialog.QuickPercentBox.Location.X + dialog.QuickPercentBox.Size.Width
                         && dialog.MissingButton.Location.X >= dialog.QuickButton.Location.X + dialog.QuickButton.Size.Width;
            fits = right <= dialog.Size.Width - 4 && apart && rowFits && footer.All(c => c.Location.Y + c.Size.Height <= dialog.Size.Height);
            why = $"footer right {right} of {dialog.Size.Width}, apart {apart}, row mode box {row.ModeBox.Location}/{row.ModeBox.Size} in {row.Size}";
            try { dialog.Dispose(); } catch (NullReferenceException) { } // its dispose expects a running game scene
        }
        catch (Exception ex) { why = ex.GetType().Name + ": " + ex.Message; }
        Check(fits, $"auto potion window: quick set buttons and the row mode boxes fit inside ({why})");
    }

    // P6-10: the 大补帖 has an auto-hunt page; its eight tab buttons fit in the window and the hunt panel fits in its page,
    // with each label clear of the number box on its row.
    {
        string why = "";
        bool ok = false;
        try
        {
            var panel = new Client.Scenes.Views.AutoHuntPanel();
            var controls = panel.Parts.Where(c => c.IsVisible).ToList();
            bool inside = controls.All(c => c.Location.X >= 0 && c.Location.Y >= 0 && c.Location.X + c.Size.Width <= panel.Size.Width && c.Location.Y + c.Size.Height <= panel.Size.Height);
            var boxes = new Client.Controls.DXControl[] { panel.RangeBox, panel.StopHpBox, panel.NoExpBox, panel.AoeCountBox,
                panel.SkillBox, panel.AoeBox, panel.Support1Box, panel.Support2Box, panel.Support3Box };
            var labels = controls.OfType<Client.Controls.DXLabel>().ToList();
            bool clear = boxes.All(b => labels.Where(l => Math.Abs(l.Location.Y - b.Location.Y) <= 4).All(l => l.Location.X + l.Size.Width <= b.Location.X));
            var bad = controls.Where(c => c.Location.X + c.Size.Width > panel.Size.Width || c.Location.Y + c.Size.Height > panel.Size.Height).Select(c => $"{c.GetType().Name} {c.Location}/{c.Size}");
            var assist = new Client.Scenes.Views.AssistDialog();
            var buttons = assist.Pages.Select(t => t.TabButton).ToList();
            int tabsRight = buttons.Max(b => b.Location.X + b.Size.Width);
            bool page = assist.HuntPanel.Location.X + assist.HuntPanel.Size.Width <= assist.HuntPage.Size.Width && assist.HuntPanel.Location.Y + assist.HuntPanel.Size.Height <= assist.HuntPage.Size.Height;
            assist.StatsText.Text = "0 小时 5 分 | 经验（含道具、任务） 1,234,567（每分钟 246,913）\n金币增加 12,345（每分钟 2,469，含交易、邮件、卖出）\n杀怪 120（每分钟 24，组队分到经验的也算） | 赏金 30（每分钟 6）";
            bool stats = assist.StatsText.Location.Y + assist.StatsText.Size.Height <= assist.ChatPage.Size.Height && assist.StatsText.Location.X + assist.StatsText.Size.Width <= assist.ChatPage.Size.Width;
            bool classFits = assist.ClassOffText.Location.Y + assist.ClassOffText.Size.Height <= assist.ClassPage.Size.Height;
            bool displayFits = assist.DisplayOffText.Location.Y + assist.DisplayOffText.Size.Height <= assist.DisplayPage.Size.Height;
            bool logRow = assist.NotesHeadingText.Location.X + assist.NotesHeadingText.Size.Width <= assist.LogSwitch.Location.X
                          && assist.LogToggle.Location.X + assist.LogToggle.Parent.Location.X + assist.LogToggle.Size.Width <= assist.RecordPage.Size.Width;
            // 大补帖 third round: every control of every page (frames, tables, rows) lies inside its page.
            Point Abs(Client.Controls.DXControl c, Client.Controls.DXControl page) { var p = c.Location; for (var q = c.Parent; q != null && q != page; q = q.Parent) p.Offset(q.Location); return p; }
            IEnumerable<Client.Controls.DXControl> All(Client.Controls.DXControl c) { foreach (var k in ((List<Client.Controls.DXControl>)typeof(Client.Controls.DXControl).GetProperty("Controls", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(c)!).ToList()) { yield return k; foreach (var d in All(k)) yield return d; } }
            var spill = assist.Pages.SelectMany(pg => All(pg).Where(c => !(c is Client.Controls.DXListBox) && !(c.Parent is Client.Controls.DXListBox) && !(c is Client.Controls.DXListBoxItem))
                .Where(c => { var a = Abs(c, pg); return a.X < 0 || a.Y < -8 || a.X + c.Size.Width > pg.Size.Width || a.Y + c.Size.Height > pg.Size.Height; })
                .Select(c => $"{pg.TabButton.Label.Text}:{c.GetType().Name} {Abs(c, pg)}/{c.Size} {(c as Client.Controls.DXLabel)?.Text}")).Take(8).ToList();
            why = $"tabs scroll {tabsRight}; inside {inside} {string.Join("; ", bad)}, labels clear {clear}, panel in page {page} ({assist.HuntPage.Size}), {buttons.Count} tabs to {tabsRight} of {assist.TabControl.Size.Width}, three stats lines {assist.StatsText.Location}/{assist.StatsText.Size} fit {stats}, class page with practice fits {classFits} ({assist.ClassOffText.Location.Y}), display page {displayFits} ({assist.DisplayOffText.Location.Y}), notes row {logRow}";
            ok = inside && clear && page && stats && classFits && displayFits && logRow && buttons.Count == 9 && spill.Count == 0;
            why += $"; controls outside their page: [{string.Join("; ", spill)}]";
            {
                // The spell lists are filled when the hunt page comes into view (opening the window, choosing the tab):
                // the panel's own Visible never changes on a tab, so they stayed empty in the 大补帖.
                int Items(Client.Controls.DXComboBox box) => ((System.Collections.Generic.List<Client.Controls.DXControl>)typeof(Client.Controls.DXControl).GetProperty("Controls", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(box.ListBox)).OfType<Client.Controls.DXListBoxItem>().Count();
                var root = new Client.Controls.DXControl { Size = new Size(1024, 768) };
                root.IsVisible = true;
                assist.Visible = false;
                assist.Parent = root;
                assist.TabControl.SelectedTab = assist.HuntPage;
                int closed = Items(assist.HuntPanel.SkillBox);
                assist.Visible = true;
                int opened = Items(assist.HuntPanel.SkillBox), support = Items(assist.HuntPanel.Support3Box);
                Check(closed == 0 && opened > 0 && support > 0,
                    $"大补帖 hunt page: the spell lists are filled when the window opens on it (closed {closed}, open {opened}, support {support})");
                assist.Parent = null;
                root.Dispose();
            }
            try { assist.Dispose(); panel.Dispose(); } catch (NullReferenceException) { }
        }
        catch (Exception ex) { why = ex.GetType().Name + ": " + ex.Message + " at " + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
        Check(ok, $"assist window: the auto-hunt page (single, group and support spells, patrol), the practice row and three stats lines fit, and all nine pages keep their controls inside ({why})");
    }

    // 大补帖 third round: in both languages, nothing in a frame runs past the frame or over the next control on its row;
    // the table shows its rows, ticks change the item, scrolling moves the rows, cells that mean nothing stay empty.
    {
        string why = "";
        bool ok = true;
        var before = Client.Envir.CEnvir.Language;
        List<Client.Controls.DXControl> Kids(Client.Controls.DXControl c) => (List<Client.Controls.DXControl>)typeof(Client.Controls.DXControl).GetProperty("Controls", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(c)!;
        IEnumerable<Client.Controls.DXControl> Deep(Client.Controls.DXControl c) { foreach (var k in Kids(c).ToList()) { yield return k; foreach (var d in Deep(k)) yield return d; } }
        try
        {
            foreach (bool english in new[] { false, true })
            {
                Client.Envir.CEnvir.Language = english ? new Client.Envir.Translations.EnglishMessages() : new Client.Envir.Translations.ChineseMessages();
                var assist = new Client.Scenes.Views.AssistDialog();
                var bad = new List<string>();
                foreach (var group in assist.Pages.SelectMany(Deep).OfType<Client.Scenes.Views.AssistGroup>())
                {
                    var parts = Kids(group).Where(c => c.Visible && !(c is Client.Controls.DXListBox)).ToList();
                    foreach (var c in parts)
                        if (c.Location.X + c.Size.Width > group.Size.Width - 2 || c.Location.Y + c.Size.Height > group.Size.Height)
                            bad.Add($"{group.Title.Text.Trim()}: {(c as Client.Controls.DXLabel)?.Text ?? c.GetType().Name} {c.Location}/{c.Size} past {group.Size}");
                    foreach (var a in parts) foreach (var b in parts)
                        if (a != b && Math.Abs(a.Location.Y - b.Location.Y) <= 4 && a.Location.X < b.Location.X && a.Location.X + a.Size.Width > b.Location.X + 1)
                            bad.Add($"{group.Title.Text.Trim()}: {(a as Client.Controls.DXLabel)?.Text ?? a.GetType().Name} over {(b as Client.Controls.DXLabel)?.Text ?? b.GetType().Name}");
                }
                ok &= bad.Count == 0;
                why += (english ? " | English: " : "Chinese: ") + string.Join("; ", bad.Take(6));
                try { assist.Dispose(); } catch (NullReferenceException) { }
            }

            var ticked = new HashSet<string>();
            var host = new Client.Controls.DXControl { Size = new Size(400, 400) };
            var table = new Client.Scenes.Views.AssistTable<string>(host, new Rectangle(0, 0, 300, 22 + 5 * 18),
                new Client.Scenes.Views.AssistTable<string>.Column { Title = "name", Width = 100, Text = x => x },
                new Client.Scenes.Views.AssistTable<string>.Column { Title = "on", Width = 40, Get = ticked.Contains, Set = (x, v) => { if (v) ticked.Add(x); else ticked.Remove(x); }, Applies = x => x != "b" });
            int changed = 0;
            table.Changed += x => changed++;
            var items = Enumerable.Range(0, 12).Select(i => i == 1 ? "b" : "item" + i).ToList();
            table.SetItems(items);
            int rows = table.VisibleRows;
            table.Tick("item0", 1, true);
            bool tick = ticked.Contains("item0") && changed == 1;
            table.Scroll.Value = 3;
            bool scrolled = table.Start == 3 && table.RowOf("item3") == 0 && table.RowOf("item0") == -1;
            table.Editable = false;
            table.Scroll.Value = 0;
            table.Tick("item2", 1, true);
            bool locked = !ticked.Contains("item2");
            table.SetItems(items.Take(2));
            bool shrink = table.Start == 0 && table.RowOf("item0") == 0;
            ok &= rows == 5 && tick && scrolled && locked && shrink;
            why += $" | table: {rows} rows, tick {tick}, scroll {scrolled}, read-only {locked}, shorter list {shrink}";
            host.Dispose();
        }
        catch (Exception ex) { ok = false; why += " " + ex.GetType().Name + ": " + ex.Message + " at " + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
        finally { Client.Envir.CEnvir.Language = before; }
        Check(ok, $"大补帖 frames: nothing runs past its frame or over its neighbour in Chinese or English; tables tick, scroll and lock ({why})");
    }

    // 大补帖 fourth round: 保护 as the old assistants (smart red and blue, eight potion rows, scrolls by health points),
    // the 扩展 key column and its button on 魔法, the look list on 怪物, 重置 on 拾取; every table's columns fit its width.
    {
        string why = "";
        bool ok;
        try
        {
            var assist = new Client.Scenes.Views.AssistDialog();
            bool rows = assist.PotionRowCount == Library.Globals.MaxAutoPotionCount;
            bool smart = assist.SmartHealthBox != null && assist.SmartHealthValue.MaxValue >= 100000 && assist.TownScrollBox != null && assist.TownHealthBox.MaxValue >= 100000;
            bool extra = assist.SpellTable.Columns.Count == 8 && assist.ExtraKeySetButton != null;
            int Fits<T>(Client.Scenes.Views.AssistTable<T> t) where T : class => t.Size.Width - Client.Scenes.Views.AssistTable<T>.ScrollWidth - t.Columns.Sum(c => c.Width);
            int spellRoom = Fits(assist.SpellTable), monsterRoom = Fits(assist.MonstersTable), itemRoom = Fits(assist.ItemsTable);
            bool offFits = assist.ProtectOffText.Location.Y + assist.ProtectOffText.Size.Height <= assist.ProtectPage.Size.Height;
            ok = rows && smart && extra && spellRoom >= 0 && monsterRoom >= 0 && itemRoom >= 0 && offFits;
            // 自动同步 ticked means the smart potions are on; the line switched off shows it unticked.
            var keep = Client.Envir.Assist.Settings;
            keep.SmartHpOn = false; keep.SmartHpSync = false;
            assist.SmartHealthBox.Checked = assist.SmartHealthSyncBox.Checked = false;
            assist.SmartHealthSyncBox.Checked = true;
            bool syncOn = keep.SmartHpOn && keep.SmartHpSync && assist.SmartHealthBox.Checked;
            assist.SmartHealthBox.Checked = false;
            bool syncOff = !keep.SmartHpOn && !assist.SmartHealthSyncBox.Checked;
            assist.SmartHealthBox.Checked = true;
            bool syncBack = keep.SmartHpOn && assist.SmartHealthSyncBox.Checked;
            assist.SmartHealthBox.Checked = false;
            ok &= syncOn && syncOff && syncBack;
            why = $"ticking 自动同步 switches the smart potion on {syncOn}, off shows it unticked {syncOff}, on again {syncBack}, potion rows {rows}, smart and scroll boxes {smart}, 扩展 column and button {extra}, room left in spell/monster/item tables {spellRoom}/{monsterRoom}/{itemRoom}, protection note fits {offFits}";
            try { assist.Dispose(); } catch (NullReferenceException) { }
        }
        catch (Exception ex) { ok = false; why = ex.GetType().Name + ": " + ex.Message + " at " + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
        Check(ok, $"大补帖 fourth round pages: protection rows and boxes, the extra key column, tables within their width ({why})");
    }

    // 技能导师 window: the skill table's columns fit; both buttons and the "closed" note stay inside the window in both languages.
    {
        string why = "";
        bool ok = true;
        var before = Client.Envir.CEnvir.Language;
        try
        {
            foreach (bool english in new[] { false, true })
            {
                Client.Envir.CEnvir.Language = english ? new Client.Envir.Translations.EnglishMessages() : new Client.Envir.Translations.ChineseMessages();
                var tutor = new Client.Scenes.Views.NPCSkillUpgradeDialog();
                tutor.Update(new Library.Network.ServerPackets.ZZZZZZZSkillUpgradeInfo { Enabled = false, Gold = new List<long> { 5000, 20000, 50000, 200000 } });
                tutor.RefreshList();
                var t = tutor.SkillTable;
                int room = t.Size.Width - Client.Scenes.Views.AssistTable<Library.ClientUserMagic>.ScrollWidth - t.Columns.Sum(c => c.Width);
                Rectangle area = tutor.ClientArea;
                bool Inside(Client.Controls.DXControl c) => c.Location.X >= area.Left && c.Location.X + c.Size.Width <= area.Right && c.Location.Y + c.Size.Height <= area.Bottom;
                var labels = tutor.TextLabels.Where(l => !string.IsNullOrEmpty(l.Text)).ToList();
                var outside = labels.Where(l => !Inside(l)).Select(l => l.Text).ToList();
                bool buttons = Inside(tutor.GoldButton) && Inside(tutor.GameGoldButton) && !tutor.GoldButton.Enabled && !tutor.GameGoldButton.Enabled;
                ok &= room >= 0 && buttons && outside.Count == 0 && t.Location.Y + t.Size.Height <= tutor.GoldButton.Location.Y;
                why += $"{(english ? " | English" : "Chinese")}: room {room}, buttons inside and off {buttons}, labels outside [{string.Join("; ", outside)}]";
                tutor.Dispose();
            }
        }
        catch (Exception ex) { ok = false; why += " " + ex.GetType().Name + ": " + ex.Message + " at " + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
        finally { Client.Envir.CEnvir.Language = before; }
        Check(ok, $"技能导师 window: the table fits, the buttons and notes stay inside, nothing to press with no skill chosen ({why})");
    }

    // Mail: 「回复」 on a read mail opens the send page with the sender and "RE: subject" filled in, no error (user 2026-12-29:
    // "Parameter is not valid"), also with a long Chinese subject.
    {
        string why = "";
        bool ok = true;
        try
        {
            foreach (string subject in new[] { "你好", new string('长', 60) })
            {
                // The whole window needs a game scene: only the parts the list uses.
                var group = (Client.Scenes.Views.GroupDialog)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Client.Scenes.Views.GroupDialog));
                group.LFGList = new List<Library.ClientLookingForGroup>();
                group.LFGRows = Enumerable.Range(0, 5).Select(_ => new Client.Scenes.Views.GroupLFGRow()).ToArray();
                group.LFGScrollBar = new Client.Controls.DXVScrollBar { VisibleSize = 5 };
                group.UpdateList(Enumerable.Range(1, 8).Select(i => new Library.ClientLookingForGroup { GroupName = "G" + i, LeaderName = "L" + i, Enabled = true, MemberInfo = new List<string>() }).ToList());
                group.LFGScrollBar.Value = 3; group.UpdateList();
                string scrolled = string.Join(" ", group.LFGRows.Where(x => x.Visible).Select(x => x.Info?.GroupName));
                group.UpdateList(new List<Library.ClientLookingForGroup> { new() { GroupName = "G1", LeaderName = "L1", Enabled = true, MemberInfo = new List<string>() } });
                group.LFGScrollBar.Value = 0; group.UpdateList();
                string one = string.Join(" ", group.LFGRows.Where(x => x.Visible).Select(x => x.Info?.GroupName));
                Check(scrolled == "G4 G5 G6 G7 G8" && one == "G1", $"P12-15: the list of groups looking for members can be scrolled ({scrolled} | {one})");
                GC.SuppressFinalize(group);
                var mail = new Client.Scenes.Views.CommunicationDialog();
                mail.ReadMail = new Library.ClientMailInfo { Index = 1, Sender = "测试者", Subject = subject, Message = "内容", Date = DateTime.Now, Items = new List<Library.ClientUserItem>() };
                mail.ReadReplyButton.InvokeMouseClick();
                var f = typeof(Client.Scenes.Views.CommunicationDialog).GetField("SendRecipientBox", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                string to = ((Client.Controls.DXTextBox)f.GetValue(mail)).TextBox.Text;
                ok &= to == "测试者";
                why += $"[{subject.Length}: to '{to}'] ";
                mail.Dispose();
            }
        }
        catch (Exception ex) { ok = false; why += ex.GetType().Name + ": " + ex.Message + " at " + string.Join(" / ", (ex.StackTrace ?? "").Split('\n').Take(6).Select(l => l.Trim())); }
        Check(ok, $"mail reply fills the send page without an error ({why})");
    }

    // 大补帖 hunt+: the 「更多」 page of the hunt panel: its controls fit, labels clear their boxes, only one page shows at a time,
    // and the settings it holds go out in the packet and come back from the server's.
    {
        string why = "";
        bool ok = true;
        var before = Client.Envir.CEnvir.Language;
        try
        {
        foreach (bool english in new[] { false, true })
        {
            Client.Envir.CEnvir.Language = english ? new Client.Envir.Translations.EnglishMessages() : new Client.Envir.Translations.ChineseMessages();
        try
        {
            var panel = new Client.Scenes.Views.AutoHuntPanel();
            var root = new Client.Controls.DXControl { Size = new Size(1024, 768) };
            root.IsVisible = true;
            panel.Parent = root;
            bool startHidden = panel.MoreParts.All(c => !c.IsVisible) && panel.MainParts.Any(c => c.IsVisible);
            panel.ShowMore(true);
            var controls = panel.Parts.Where(c => c.IsVisible).ToList();
            bool onlyMore = panel.MainParts.All(c => !c.IsVisible) && panel.MoreParts.All(c => c.IsVisible) && panel.StartButton.IsVisible && panel.MoreButton.IsVisible;
            var outside = controls.Where(c => c.Location.X < 0 || c.Location.Y < 0 || c.Location.X + c.Size.Width > panel.Size.Width || c.Location.Y + c.Size.Height > panel.Size.Height)
                .Concat(panel.MoreParts.Where(c => c.Location.Y + c.Size.Height > panel.TimeLabel.Location.Y)).Select(c => $"{c.GetType().Name} {c.Location}/{c.Size}").ToList();
            bool inside = outside.Count == 0;
            var boxes = new Client.Controls.DXControl[] { panel.FewMonstersBox, panel.SearchRangeBox, panel.SwitchBox, panel.Support1SecondsBox,
                panel.Support2SecondsBox, panel.Support3SecondsBox, panel.SkipMonstersBox, panel.PreferMonstersBox };
            var labels = controls.OfType<Client.Controls.DXLabel>().ToList();
            var overlaps = boxes.SelectMany(b => labels.Where(l => Math.Abs(l.Location.Y - b.Location.Y) <= 4 && l.Location.X < b.Location.X + b.Size.Width && l.Location.X + l.Size.Width > b.Location.X).Select(l => l.Text)).ToList();
            var middle = panel.Size.Width / 2 + 10;
            var wide = labels.Where(l => panel.MoreParts.Contains(l) && l.Location.X < middle && l.Location.X + l.Size.Width > 268).Select(l => $"{l.Text} {l.Size.Width}").ToList();
            bool columns = wide.Count == 0;
            bool more = panel.MoreButton.Location.X + panel.MoreButton.Size.Width <= panel.Size.Width && panel.MoreButton.Location.Y + panel.MoreButton.Size.Height <= 26;
            panel.Update(new Library.Network.ServerPackets.ZZAutoHunt { Allowed = true, PlayerRandom = true, FewMonsters = 2, SwitchSeconds = 10, Support2Seconds = 15, Poison = true, SkipMonsters = "鸡;鹿", PreferMonsters = "" });
            var sent = panel.Settings(false);
            bool pushDefault = panel.PushBox.Checked && !sent.NoPush;
            panel.PushBox.Checked = false;
            bool round = pushDefault && panel.Settings(false).NoPush && panel.SwordBox.Checked && !sent.NoSwords && !sent.SwordCombo && sent.PlayerRandom && !sent.BossRandom && sent.FewMonsters == 2 && sent.SwitchSeconds == 10 && sent.Support2Seconds == 15 && sent.Poison && !sent.TownReturn && sent.SkipMonsters == "鸡;鹿" && sent.PreferMonsters == "";
            panel.ShowMore(false);
            bool back = panel.MoreParts.All(c => !c.IsVisible) && panel.MainParts.All(c => c.IsVisible || c is Client.Controls.DXLabel { Text: "" });
            ok &= startHidden && onlyMore && inside && overlaps.Count == 0 && columns && more && round && back;
            why += (english ? " | English: " : "Chinese: ") + $"starts on page 1 {startHidden}, only the more page {onlyMore}, inside {inside} [{string.Join(", ", outside)}], labels on boxes [{string.Join(", ", overlaps)}], left column clear {columns} [{string.Join(", ", wide)}], more button {panel.MoreButton.Location} {more}, settings round trip {round}, back {back}";
            panel.Parent = null;
            try { root.Dispose(); panel.Dispose(); } catch (NullReferenceException) { }
        }
        catch (Exception ex) { ok = false; why += ex.GetType().Name + ": " + ex.Message + " at " + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
        }
        }
        finally { Client.Envir.CEnvir.Language = before; }
        Check(ok, $"auto-hunt 「更多」 page: random, search range, target switch, town return, poison, support gaps and monster lists fit and round-trip ({why})");
    }

    // 1.45: the typing bar held in the chat box's black line under the log: no frame, everything inside its width and centred.
    {
        bool ok; string why;
        try
        {
            var typing = new Client.Scenes.Views.ChatTextBox();
            Size own = typing.Size;
            why = ""; ok = true;
            foreach (float k in new[] { 1F, 1.25F, 2.37F })
            {
                var line = Client.Scenes.Views.MainPanel.ClassicTypingLine;
                var strip = new Rectangle((int)(line.X * k), (int)(line.Y * k), (int)(line.Width * k), (int)(line.Height * k));
                typing.HoldInStrip(strip);
                var parts = new Client.Controls.DXControl[] { typing.ChatModeButton, typing.TextBox, typing.OptionsButton };
                bool across = parts[0].Location.X >= 0 && parts.Zip(parts.Skip(1)).All(p => p.First.Location.X + p.First.Size.Width <= p.Second.Location.X) && parts[2].Location.X + parts[2].Size.Width <= strip.Width;
                bool centred = parts.All(p => Math.Abs(p.Location.Y * 2 + p.Size.Height - strip.Height) <= 1);
                bool fits = k < 1.5F || parts.All(p => p.Location.Y >= 0 && p.Location.Y + p.Size.Height <= strip.Height);
                ok &= typing.Size == strip.Size && typing.Location == strip.Location && typing.Frameless && across && centred && fits;
                why += $"x{k}: strip {strip.Size}, heights {string.Join("/", parts.Select(p => p.Size.Height))}, across {across}, centred {centred}, fits {fits}; ";
            }
            typing.LeaveStrip(own);
            bool back = typing.Size == own && !typing.Frameless && typing.AllowResize && typing.TextBox.Location.Y == typing.ClientArea.Y;
            ok &= back; why += $"back to its own size {back}";
            try { typing.Dispose(); } catch (NullReferenceException) { }
        }
        catch (Exception ex) { ok = false; why = ex.GetType().Name + ": " + ex.Message + " at " + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
        Check(ok, $"1.45 chat box: the typing bar sits in the black line under the log ({why})");
    }

    // 1.45: the chat log fills the black area (user 2026-12-29), and gets its own margins back.
    {
        bool ok = true; string why = "";
        try
        {
            var root = new Client.Controls.DXControl { Size = new Size(2400, 1400) };
            var window = new Client.Controls.DXTabControl { Parent = root, Size = new Size(400, 200) };
            var tab = new Client.Scenes.Views.ChatTab { Parent = window };
            Rectangle ownText = tab.TextPanel.DisplayArea;
            foreach (float k in new[] { 1F, 1.25F, 2.37F })
            {
                var a = Client.Scenes.Views.MainPanel.ClassicChatArea;
                var black = new Rectangle((int)(a.X * k), (int)(a.Y * k) + 100, (int)(a.Width * k), (int)(a.Height * k));
                var place = Client.Scenes.Views.MainPanel.ChatPlace(black);
                window.Size = place.Size; window.Location = place.Location; tab.Held = true;
                var text = tab.TextPanel.DisplayArea; var bar = tab.ScrollBar.DisplayArea;
                bool page = tab.DisplayArea == black;
                bool fills = text.Left - black.Left <= 2 && text.Top - black.Top <= 2 && black.Bottom - text.Bottom <= 2 && black.Right - bar.Right <= 2 && bar.Left - text.Right <= 1 && black.Contains(text) && black.Contains(bar);
                ok &= page && fills;
                why += $"x{k}: black {black}, page {tab.DisplayArea}, text {text}; ";
            }
            window.Size = new Size(400, 200); window.Location = Point.Empty; tab.Held = false;
            bool back = tab.TextPanel.DisplayArea == ownText;
            ok &= back; why += $"own margins back {back}";
            Client.Scenes.Views.ChatTab.Tabs.Remove(tab);
            try { root.Dispose(); } catch (NullReferenceException) { }
        }
        catch (Exception ex) { ok = false; why = ex.GetType().Name + ": " + ex.Message + " at " + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
        Check(ok, $"1.45 chat box: the chat log fills the black area ({why})");
    }

    // Combat words (Miss, Block, Critical) are English art; in Chinese they are drawn as Chinese text.
    {
        var before = Client.Envir.CEnvir.Language;
        string why;
        bool ok;
        try
        {
            Client.Envir.CEnvir.Language = new Client.Envir.Translations.EnglishMessages();
            bool englishArt = Client.Models.DamageInfo.WordLabel(Client.Envir.CEnvir.Language.DamageMiss, Client.Models.DamageInfo.MissColour) == null;
            Client.Envir.CEnvir.Language = new Client.Envir.Translations.ChineseMessages();
            var miss = Client.Models.DamageInfo.WordLabel(Client.Envir.CEnvir.Language.DamageMiss, Client.Models.DamageInfo.MissColour);
            var block = Client.Models.DamageInfo.WordLabel(Client.Envir.CEnvir.Language.DamageBlock, Client.Models.DamageInfo.BlockColour);
            var critical = Client.Models.DamageInfo.WordLabel(Client.Envir.CEnvir.Language.DamageCritical, Client.Models.DamageInfo.CriticalColour);
            ok = englishArt && miss?.Text == "闪避" && block?.Text == "格挡" && critical?.Text == "暴击"
                 && miss.Size.Width > 0 && miss.Size.Height > 0 && ReferenceEquals(miss, Client.Models.DamageInfo.WordLabel("闪避", Client.Models.DamageInfo.MissColour));
            why = $"english art {englishArt}, {miss?.Text}/{block?.Text}/{critical?.Text}, miss size {miss?.Size}";
        }
        catch (Exception ex) { ok = false; why = ex.GetType().Name + ": " + ex.Message; }
        finally { Client.Envir.CEnvir.Language = before; }
        Check(ok, $"combat words: English keeps the art, Chinese draws 闪避 / 格挡 / 暴击 as text, one label each ({why})");
    }

    Check(Client.Platform.SdlGameWindow.ToMir((Scancode)270) == Client.Platform.MirKeys.Escape, "a phone's Back button is the Escape key");

    // Clipboard through SDL (the user's clipboard is put back afterwards).
    string saved = game.GetText();
    game.SetText("剪贴板 test");
    Check(game.GetText() == "剪贴板 test", "the SDL clipboard holds Chinese text");
    if (!string.IsNullOrEmpty(saved)) game.SetText(saved);

    Check(game.WindowScale >= 1F && game.NativeHandle == sdl.Handle, $"window scale from the display DPI ({game.WindowScale}) and the HWND for DirectSound");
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

/// <summary>P9-14 and P9-15: 1.45's skill window and NPC window, with a player who has learnt some skills.</summary>
static class ClassicWindows
{
    const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    static object Raw(Type type)
    {
        object made = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        GC.SuppressFinalize(made); // never built, so its clean-up must not run
        return made;
    }
    static void Set(object target, string field, object value)
    {
        for (Type t = target.GetType(); t != null; t = t.BaseType)
            if (t.GetField(field, Any | System.Reflection.BindingFlags.DeclaredOnly) is { } f) { f.SetValue(target, value); return; }
        throw new Exception($"no field {field} on {target.GetType().Name}");
    }
    static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, Any).GetValue(target);
    static System.Collections.Generic.List<Client.Controls.DXControl> Children(Client.Controls.DXControl c) =>
        (System.Collections.Generic.List<Client.Controls.DXControl>)typeof(Client.Controls.DXControl).GetProperty("Controls", Any).GetValue(c);

    public static void Run(Action<bool, string> check, Client.Controls.DXControl root, int width)
    {
        const string data = @"D:\code\ZirconTestData\client-latest\Data\";
        var opened = new System.Collections.Generic.List<Library.LibraryFile>();
        foreach (var (file, path) in new[] { (Library.LibraryFile.MagicIcon, "MIcon.Zl"), (Library.LibraryFile.GameInter2, "GameInter2.Zl") })
        {
            if (Client.Envir.CEnvir.LibraryList.ContainsKey(file)) continue;
            string found = System.IO.Directory.EnumerateFiles(data, path, System.IO.SearchOption.AllDirectories).FirstOrDefault();
            if (found == null) continue;
            var library = new MirLibrary(found); library.ReadLibrary();
            Client.Envir.CEnvir.LibraryList[file] = library;
            opened.Add(file);
        }
        var before = Client.Scenes.GameScene.Game;
        Client.Envir.Config.UITheme = 1;
        try
        {
            byte[] Shot(Client.Controls.DXControl control)
            {
                byte[] got = null;
                for (int i = 0; i < 2; i++) R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.Black, 0, 0); control.Draw(); });
                R.CaptureNextFrame((pixels, size) => got = pixels);
                R.RenderFrame(() => { R.Clear(RenderClearFlags.Target, Color.Black, 0, 0); control.Draw(); });
                return got;
            }
            void Save(string name, byte[] frame)
            {
                if (frame != null && Environment.GetEnvironmentVariable("WINDOWCHECKS_SHOTS") is string dir)
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"{name}-{width}x{frame.Length / 4 / width}.bgra"), frame);
            }
            int Lum(byte[] f, int x, int y) => f == null ? -1 : f[(y * width + x) * 4] + f[(y * width + x) * 4 + 1] + f[(y * width + x) * 4 + 2];

            var magic = new Client.Scenes.Views.MagicDialog { Parent = root, Location = new Point(300, 20), Visible = true };
            var game = (Client.Scenes.GameScene)Raw(typeof(Client.Scenes.GameScene));
            var user = (Client.Models.UserObject)Raw(typeof(Client.Models.UserObject));
            user.Magics = new();
            Set(user, "_level", 20);
            Set(game, "_User", user);
            var bar = (Client.Scenes.Views.MagicBarDialog)Raw(typeof(Client.Scenes.Views.MagicBarDialog));
            Set(bar, "_SpellSet", 1);
            Set(game, "MagicBarBox", bar);
            Client.Scenes.GameScene.Game = game;

            Library.SystemModels.MagicInfo Magic(string name, Library.MagicSchool school, int icon, int level)
            {
                var info = (Library.SystemModels.MagicInfo)Raw(typeof(Library.SystemModels.MagicInfo));
                Set(info, "_Name", name); Set(info, "_School", school); Set(info, "_Icon", icon); Set(info, "_NeedLevel1", level); Set(info, "_Experience1", 100);
                return info;
            }
            var list = new System.Collections.Generic.List<Library.SystemModels.MagicInfo>();
            for (int i = 0; i < 9; i++) list.Add(Magic($"Fire {i}", Library.MagicSchool.Fire, i + 1, 7 + i * 4));
            list.Add(Magic("Dark one", Library.MagicSchool.Dark, 12, 10));
            list.Add(Magic("Passive one", Library.MagicSchool.Passive, 13, 10));
            list.Add(Magic("Active one", Library.MagicSchool.Active, 14, 10));
            user.Magics[list[0]] = new Library.ClientUserMagic { Info = list[0], Level = 0, Experience = 60, Set1Key = Library.SpellKey.Spell01 };
            user.Magics[list[1]] = new Library.ClientUserMagic { Info = list[1], Level = 3, Experience = 100 };
            var M = typeof(Client.Scenes.Views.MagicDialog);
            M.GetMethod("CreateClassicCells", Any).Invoke(magic, new object[] { list });

            var buttons = Get<Client.Controls.DXImageControl[]>(magic, "ClassicButtons");
            var scroll = Get<Client.Controls.DXVScrollBar>(magic, "ClassicScroll");
            var text = Get<Client.Controls.DXLabel>(magic, "ClassicText");
            bool At(int i, Client.Controls.DXControl c) => c.Location == Client.Scenes.Views.MagicDialog.ClassicSchoolAt(i);
            bool schools = buttons.Select(b => b.Visible).SequenceEqual(new[] { true, false, false, false, false, true, false, true }) && buttons.Select((b, i) => At(i, b)).All(x => x);
            check(magic.IsClassic && magic.Size == new Size(360, 448) && !magic.CloseButton.Visible && schools && buttons[0].Index == 1641 && magic.Magics.Count == 12,
                $"1.45 skill window: 360x448, only the schools with skills have a button, the first one open ({magic.Size}, {string.Join("", buttons.Select(b => b.Visible ? 1 : 0))}, {buttons[0].Index})");
            byte[] fire = Shot(magic);
            Save("magic", fire);
            check(text.Text.Contains("2 / 9") && Lum(fire, 300 + 3, 20 + 100) > 60 && Lum(fire, 300 + 331, 20 + 416) > 60,
                $"1.45 skill window drawn: its stone frame and close button, the learnt count below the list ({text.Text}, {Lum(fire, 303, 120)}, {Lum(fire, 631, 436)})");
            var last = magic.Magics[list[8]];
            scroll.Value = 100000;
            bool scrolledDown = scroll.Value == 9 * Client.Scenes.Views.MagicCell.ClassicPitch - Client.Scenes.Views.MagicDialog.ClassicListArea.Height && last.Location.Y + last.Size.Height <= Client.Scenes.Views.MagicDialog.ClassicListArea.Height;
            Save("magic-end", Shot(magic));
            M.GetMethod("ShowClassicSchool", Any).Invoke(magic, new object[] { 7 });
            bool claw = magic.Magics[list[10]].Visible && magic.Magics[list[11]].Visible && !magic.Magics[list[0]].Visible && buttons[7].Index == 1655 && buttons[0].Index == 1640 && scroll.Value == 0;
            check(scrolledDown && claw, $"1.45 skill window: the list scrolls to its last skill; the fighting schools 1.45 did not have are under the claw ({scrolledDown}, {claw})");

            Client.Envir.Config.UITheme = 0;
            Client.Scenes.GameScene.Game = null;
            magic.ApplyTheme();
            check(!magic.IsClassic && magic.Size == new Size(419, 511) && magic.CloseButton.Visible && !magic.Frameless && magic.Location.X == 300 + 360 - 419,
                $"1.45 skill window: Zircon's again after, its right edge where it was ({magic.Size} at {magic.Location})");
            magic.Dispose();

            Client.Envir.Config.UITheme = 1;
            var npc = new Client.Scenes.Views.NPCDialog();
            // Straight into the fields: opening it the usual way needs the whole game scene.
            Set(npc, "_Parent", root); Set(npc, "_IsVisible", true);
            foreach (var child in Children(npc)) typeof(Client.Controls.DXControl).GetMethod("CheckIsVisible", Any).Invoke(child, null);
            npc.Location = new Point(100, 20);
            void Say(string say)
            {
                Set(npc, "CurrentPageSay", say);
                Get<Client.Controls.DXLabel>(npc, "PageText").Text = System.Text.RegularExpressions.Regex.Replace(say, @"\[(?<Text>.*?):(?<ID>\d+)\]", "${Text}");
                typeof(Client.Scenes.Views.NPCDialog).GetMethod("RefreshTextLayout", Any).Invoke(npc, new object[] { true });
            }
            var bar2 = Get<Client.Controls.DXVScrollBar>(npc, "ScrollBar");
            var box = Get<Client.Controls.DXControl>(npc, "PageTextContainer");
            Say("Welcome to the shop.\n\n[Buy:1]\n[Leave:0]");
            Size small = npc.Size;
            byte[] first = Shot(npc);
            Save("npc", first);
            bool fits = !bar2.Visible && !Children(npc).OfType<Client.Controls.DXButton>().Any(b => b.Visible); // no scroll bar, no Zircon close button
            Say(string.Join("\n", Enumerable.Range(1, 14).Select(i => $"Line number {i} of what this person says.")) + "\n[The last link:5]");
            Size middle = npc.Size;
            var pageText = Get<Client.Controls.DXLabel>(npc, "PageText");
            bool allShown = pageText.Size.Height <= box.Size.Height || middle.Height == 160 + 44 + 6 * 20;
            Save("npc-middle", Shot(npc));
            Say(string.Join("\n", Enumerable.Range(1, 60).Select(i => $"Line number {i} of what this person says.")) + "\n[The last link:5]");
            Size tall = npc.Size;
            bar2.Value = 100000;
            bool endSeen = pageText.Location.Y + pageText.Size.Height <= box.Size.Height;
            Save("npc-tall", Shot(npc));
            check(npc.IsClassic && small == new Size(386, 204) && tall == new Size(386, 324) && fits && allShown && endSeen && bar2.Visible && Lum(first, 100 + 361, 20 + 160 + 16) > 60 && Lum(first, 100 + 3, 20 + 80) > 60,
                $"1.45 NPC window: 386 wide, grows with its text to six rows more and then scrolls to the end ({small}, {middle} text {pageText.Size.Height}, {tall}, fits {fits}, shown {allShown}, end {endSeen})");
            Client.Envir.Config.UITheme = 0;
            npc.ApplyTheme();
            check(!npc.IsClassic && npc.Size.Width == 380 && npc.CloseButton.Visible && box.Location == new Point(15, 45) && pageText.Size.Width == 350,
                $"1.45 NPC window: Zircon's again after, the page laid out for it ({npc.Size}, text {pageText.Size.Width} wide)");
            Set(npc, "_IsVisible", false); Set(npc, "_Parent", null);
            npc.Dispose();

            // The minimap: the map fills the window up to a thin edge, a click goes on to the next mode (user 2026-12-29).
            Client.Envir.Config.UITheme = 1;
            var world = (Client.Scenes.Views.MapControl)Raw(typeof(Client.Scenes.Views.MapControl));
            Set(game, "MapControl", world); Set(game, "DataDictionary", new System.Collections.Generic.SortedDictionary<uint, Library.ClientObjectData>()); Set(game, "_TimeOfDayLabel", "");
            Client.Scenes.GameScene.Game = game;
            var mini = new Client.Scenes.Views.MiniMapDialog();
            Set(mini, "_Parent", root); Set(mini, "_IsVisible", true);
            foreach (var child in Children(mini)) typeof(Client.Controls.DXControl).GetMethod("CheckIsVisible", Any).Invoke(child, null);
            mini.Location = new Point(400, 50);
            var picture = Get<Client.Controls.DXImageControl>(mini, "Image");
            picture.BackColour = Color.FromArgb(40, 160, 60); picture.DrawTexture = true; picture.FixedSize = true; picture.Size = new Size(600, 600);
            mini.TitleLabel.Text = "比奇县";
            byte[] map = Shot(mini);
            Save("minimap", map);
            bool Green(int x, int y) { int i = ((50 + y) * width + 400 + x) * 4; return map != null && map[i + 1] > 140 && map[i] < 90 && map[i + 2] < 70; }
            int seen = 0; for (int y = 0; y < 200; y++) for (int x = 0; x < 200; x++) if (Green(x, y)) seen++;
            var press = new Client.Platform.MirMouseEventArgs(Client.Platform.MirMouseButtons.Left, 1, 480, 120, 0);
            string Mode() => $"{mini.Size.Width}/{mini.Opacity:0.0}";
            picture.Movable = false; // moving needs the active scene
            var modes = new System.Collections.Generic.List<string> { Mode() };
            void Click(int dragged) { picture.OnMouseDown(press); picture.OnMouseClick(new Client.Platform.MirMouseEventArgs(Client.Platform.MirMouseButtons.Left, 1, 480 + dragged, 120, 0)); picture.OnMouseUp(press); modes.Add(Mode()); }
            Click(0); Click(0); Click(20); Click(0);
            check(mini.Panel.Size == new Size(190, 190) && seen > 200 * 200 * 8 / 10 && string.Join(" ", modes) == "200/1.0 300/1.0 300/0.5 300/0.5 200/1.0",
                $"1.45 minimap: the map fills the window but for a thin edge ({seen * 100 / 40000}% of it, panel {mini.Panel.Size}, name {mini.TitleLabel.IsVisible} {mini.TitleLabel.DisplayArea} {mini.TitleLabel.Text}), a click changes the mode, a drag does not ({string.Join(" ", modes)})");
            Client.Envir.Config.UITheme = 0;
            mini.Process();
            Rectangle own = mini.ClientArea; own.Inflate(6, 6);
            check(new Rectangle(mini.Panel.Location, mini.Panel.Size) == own && own.Width != 190, $"Zircon's minimap has its own layout after a switch back ({mini.Panel.Location}, {mini.Panel.Size})");
            Children(root).Remove(mini); // a click brought it to the front of its parent: left there, disposing the parent never ends
            Set(mini, "_IsVisible", false); Set(mini, "_Parent", null);
            mini.Dispose();

            // A map change draws the ground again at once, not only when the character moves.
            Set(world, "Objects", new System.Collections.Generic.List<Client.Models.MapObject>());
            world.FLayer = new Client.Scenes.Views.MapControl.Floor { TextureValid = true };
            world.LLayer = new Client.Scenes.Views.MapControl.Light();
            var place = (Library.SystemModels.MapInfo)Raw(typeof(Library.SystemModels.MapInfo));
            Set(place, "_FileName", "none");
            typeof(Client.Scenes.Views.MapControl).GetField("MapInfoChanged", Any)?.SetValue(world, null);
            string thrown = "";
            try { world.MapInfo = place; } catch (Exception ex) { thrown = ex.GetType().Name; }
            check(!world.FLayer.TextureValid, $"a map change has the ground drawn again (it stayed black after a town recall until a step) {thrown}");
            world.FLayer.Dispose(); world.LLayer.Dispose();
        }
        finally
        {
            Client.Scenes.GameScene.Game = before;
            Client.Envir.Config.UITheme = 1;
            foreach (var file in opened) Client.Envir.CEnvir.LibraryList.Remove(file);
        }
    }
}

sealed class RecordingScene : Client.Controls.DXScene
{
    public readonly System.Collections.Generic.List<string> Log = new();
    public RecordingScene(Size size) : base(size, false) { }
    static string K(Client.Platform.MirKeyEventArgs e) => e.KeyCode + (e.Modifiers == 0 ? "" : ", " + e.Modifiers);
    public override void OnKeyDown(Client.Platform.MirKeyEventArgs e) { Log.Add("down " + K(e)); base.OnKeyDown(e); }
    public override void OnKeyUp(Client.Platform.MirKeyEventArgs e) { Log.Add("up " + K(e)); base.OnKeyUp(e); }
    public override void OnKeyPress(Client.Platform.MirKeyPressEventArgs e) { Log.Add("press " + (char.IsControl(e.KeyChar) ? (e.KeyChar == '\b' ? "\\b" : e.KeyChar == '\r' ? "\\r" : $"\\u{(int)e.KeyChar:x4}") : e.KeyChar.ToString())); base.OnKeyPress(e); }
    public override void OnMouseDown(Client.Platform.MirMouseEventArgs e) { Log.Add($"mdown {e.Button} {e.Clicks} {e.X},{e.Y}"); }
    public override void OnMouseUp(Client.Platform.MirMouseEventArgs e) { Log.Add($"mup {e.Button} {e.X},{e.Y}"); }
    public override void OnMouseClick(Client.Platform.MirMouseEventArgs e) { Log.Add($"click {e.Button} {e.Clicks} {e.X},{e.Y}"); }
    public override void OnMouseMove(Client.Platform.MirMouseEventArgs e) { Log.Add($"move {e.Button} {e.X},{e.Y}"); }
    public override void OnMouseWheel(Client.Platform.MirMouseEventArgs e) { Log.Add($"wheel {e.Delta} {e.X},{e.Y}"); }
}


/// <summary>
/// P8-5 the HD world: the map texture is 2x its logical size and draws into it (or into the scratch surface the players
/// are built on) are scaled to it, so a 2x HD picture keeps every texel. HD copy: 16x16 in 4-texel columns alternating
/// green/blue (the test writer makes 4x4 blocks); at 2x each column is 4 texels wide on screen, drawn at 1x it would be 2.
/// </summary>
static class HdWorld
{
    public static (bool, string)[] Check(string dir, Func<Action, byte[]> frame, int width)
    {
        bool Is(byte[] f, int x, int y, int r, int g, int b) => f != null && Math.Abs(f[(y * width + x) * 4 + 2] - r) < 40 && Math.Abs(f[(y * width + x) * 4 + 1] - g) < 40 && Math.Abs(f[(y * width + x) * 4] - b) < 40;
        string Px(byte[] f, int x, int y) => f == null ? "none" : $"{f[(y * width + x) * 4 + 2]},{f[(y * width + x) * 4 + 1]},{f[(y * width + x) * 4]}";
        string sd = System.IO.Path.Combine(dir, "World.Zl"), hd = System.IO.Path.Combine(dir, "HD-World.Zl");
        HdArt.WriteSolidZl(sd, 8, 8, (x, y) => (255, 0, 0));
        HdArt.WriteSolidZl(hd, 16, 16, (x, y) => x / 4 % 2 == 0 ? (0, 255, 0) : (0, 0, 255));
        var world = new MirLibrary(sd) { Hd = new MirLibrary(hd) };
        world.ReadLibrary();
        Func<bool> useHd = MirLibrary.GetUseHd;
        MirLibrary.GetUseHd = () => true;
        var worldTarget = R.CreateRenderTarget(new Size(200, 200));
        int scaleInside = 0, scratchScaleAfter = -1;
        try
        {
            byte[] shot = frame(() =>
            {
                RenderSurface screen = R.GetCurrentSurface();
                R.SetSurface(worldTarget.Surface);
                R.Clear(RenderClearFlags.Target, Color.Black, 0, 0);
                using (R.PushWorldScale(worldTarget.Surface, 2))
                {
                    scaleInside = R.WorldScale;
                    world.Draw(0, 10, 10, Color.White, new Rectangle(0, 0, 8, 8), 1F, Shared.Envir.ImageType.Image);
                    // A player: built on the scratch surface in logical pixels, then copied onto the map.
                    R.SetSurface(R.GetScratchSurface());
                    R.Clear(RenderClearFlags.Target, Color.FromArgb(0), 0, 0);
                    world.Draw(0, 40, 10, Color.White, new Rectangle(0, 0, 8, 8), 1F, Shared.Envir.ImageType.Image);
                    R.SetSurface(worldTarget.Surface);
                    R.DrawTexture(R.GetScratchTexture(), new Rectangle(40, 10, 8, 8), new RectangleF(40, 10, 8, 8), Color.White);
                }
                scratchScaleAfter = R.GetTexelScale(R.GetScratchTexture());
                R.SetSurface(screen);
                R.DrawTexture(worldTarget.Texture, new Rectangle(0, 0, 200, 200), new RectangleF(0, 0, 200, 200), Color.White);
            });
            // A line (fishing line) and the see-through player behind tiles (OccludedComposite) in the 2x world.
            byte[] more = frame(() =>
            {
                RenderSurface screen = R.GetCurrentSurface();
                R.SetSurface(worldTarget.Surface);
                R.Clear(RenderClearFlags.Target, Color.Black, 0, 0);
                using (R.PushWorldScale(worldTarget.Surface, 2))
                {
                    R.DrawLine(new[] { new LinePoint(10, 60), new LinePoint(30, 60) }, Color.Red);
                    R.FlushLines();
                    R.DrawOccludedComposite(new Size(100, 100),
                        () => world.Draw(0, 60, 10, Color.White, new Rectangle(0, 0, 8, 8), 1F, Shared.Envir.ImageType.Image),
                        () => world.Draw(0, 60, 10, Color.White, new Rectangle(0, 0, 8, 8), 1F, Shared.Envir.ImageType.Image), 1F); // a tile over the whole player
                }
                R.SetSurface(screen);
                R.DrawTexture(worldTarget.Texture, new Rectangle(0, 0, 200, 200), new RectangleF(0, 0, 200, 200), Color.White);
            });
            bool lineAt2x = Is(more, 40, 120, 255, 0, 0) && Is(more, 25, 120, 255, 0, 0) && !Is(more, 15, 60, 255, 0, 0);
            bool ghostColumns = true;
            for (int x = 120; x < 136; x++) ghostColumns &= Is(more, x, 26, 0, (x - 120) / 4 % 2 == 0 ? 255 : 0, (x - 120) / 4 % 2 == 0 ? 0 : 255);
            bool columns = true, scratchColumns = true;
            for (int x = 20; x < 36; x++) columns &= Is(shot, x, 26, 0, (x - 20) / 4 % 2 == 0 ? 255 : 0, (x - 20) / 4 % 2 == 0 ? 0 : 255);
            for (int x = 80; x < 96; x++) scratchColumns &= Is(shot, x, 26, 0, (x - 80) / 4 % 2 == 0 ? 255 : 0, (x - 80) / 4 % 2 == 0 ? 0 : 255);
            return new[]
            {
                (scaleInside == 2 && columns && Is(shot, 37, 26, 0, 0, 0) && Is(shot, 19, 26, 0, 0, 0),
                    $"HD world: the map texture at 2x keeps each texel of the 2x art (texels 20-35 in 4-wide columns: {Px(shot, 23, 26)} / {Px(shot, 24, 26)}, past it {Px(shot, 37, 26)})"),
                (scratchColumns && Is(shot, 97, 26, 0, 0, 0) && scratchScaleAfter == 1 && R.WorldScale == 1,
                    $"HD world: a player built on the scratch surface keeps the texels too ({Px(shot, 83, 26)} / {Px(shot, 84, 26)}), and the scratch is back to 1x afterwards ({scratchScaleAfter})"),
                (lineAt2x, $"HD world: a line into the 2x map lands at 2x its points (at 40,120: {Px(more, 40, 120)}; not at its logical 15,60: {Px(more, 15, 60)})"),
                (ghostColumns && Is(more, 137, 26, 0, 0, 0), $"HD world: the see-through player behind tiles is composited at 2x too ({Px(more, 123, 26)} / {Px(more, 124, 26)})"),
            };
        }
        finally
        {
            R.ReleaseRenderTarget(worldTarget);
            world.Dispose();
            MirLibrary.GetUseHd = useHd;
        }
    }
}

/// <summary>
/// P8-5 the HD memory budget: HD pictures keep no pixel copy after upload, and past the budget the ones drawn longest ago
/// are released (the originals stay). Four libraries, one 16x16 BC1 HD picture each (128 bytes); budget 300 bytes.
/// </summary>
static class HdBudget
{
    public static (bool, string)[] Check(string dir, Func<Action, byte[]> frame)
    {
        var libs = new MirLibrary[4];
        for (int i = 0; i < libs.Length; i++)
        {
            string sd = System.IO.Path.Combine(dir, $"B{i}.Zl"), hd = System.IO.Path.Combine(dir, $"HD-B{i}.Zl");
            HdArt.WriteSolidZl(sd, 8, 8, (x, y) => (255, 0, 0));
            HdArt.WriteSolidZl(hd, 16, 16, (x, y) => (0, 255, 0));
            libs[i] = new MirLibrary(sd) { Hd = new MirLibrary(hd) };
            libs[i].ReadLibrary();
        }
        Func<bool> useHd = MirLibrary.GetUseHd;
        Func<DateTime> now = MirLibrary.GetNow;
        Func<long> budget = MirLibrary.GetTextureMemoryBudget;
        Func<MirLibrary.ArtKind, bool> useKind = MirLibrary.GetUseHdKind;
        DateTime clock = DateTime.Now;
        MirLibrary.GetUseHd = () => true;
        MirLibrary.GetNow = () => clock;
        long before = MirLibrary.TextureBytes, beforeHd = MirLibrary.HdBytes; // 0 unless an earlier check left pictures loaded
        try
        {
            // Each picture: a 128-byte HD texture and its 32-byte original (loaded for mouse hits). Budget 400.
            MirLibrary.GetTextureMemoryBudget = () => before + 400;
            long afterTwo = 0;
            for (int i = 0; i < libs.Length; i++)
            {
                int n = i;
                clock = clock.AddSeconds(1);
                frame(() => libs[n].Draw(0, 10 + n * 20, 10, Color.White, new Rectangle(0, 0, 8, 8), 1F, Shared.Envir.ImageType.Image));
                if (i == 1) afterTwo = MirLibrary.HdBytes - beforeHd;
            }
            MirImage[] hd = libs.Select(l => l.Hd.Images[0]).ToArray();
            long after = MirLibrary.TextureBytes - before;
            bool hdIdle = hd[3].ExpireTime == clock + MirLibrary.HdIdleTime;
            var results = new List<(bool, string)>
            {
                (hd.All(h => h.ImageData == null) && libs[3].Images[0].ImageData != null,
                    "Picture memory: an HD picture keeps no pixel copy after upload (the original keeps its own, for mouse hits)"),
                (afterTwo == 128 * 2,
                    $"Picture memory: HD texture bytes are counted ({afterTwo} after two 128-byte pictures, under the budget)"),
                (after <= 400 && hd[3].ImageValid && libs[3].Images[0].ImageValid && !hd[0].ImageValid,
                    $"Picture memory: originals and HD share one budget; past it the pictures drawn longest ago go ({after} bytes kept of 400; newest kept {hd[3].ImageValid}, oldest HD released {!hd[0].ImageValid})"),
                (hdIdle, $"Picture memory: an HD picture not drawn for {MirLibrary.HdIdleTime.TotalMinutes} minutes expires (originals keep the cache time)"),
            };
            MirLibrary.ReleaseTextures(hdOnly: true);
            results.Add((!hd[3].ImageValid && libs[3].Images[0].ImageValid,
                $"Picture memory: releasing HD keeps the originals (HD {hd[3].ImageValid}, original {libs[3].Images[0].ImageValid})"));
            MirLibrary.ReleaseTextures(hdOnly: false);
            results.Add((!libs[3].Images[0].ImageValid && !libs[2].Images[0].ImageValid && MirLibrary.TextureBytes == 0 && MirLibrary.LoadedPictures == 0,
                $"Picture memory: releasing everything (a minute minimized) frees the originals too ({MirLibrary.TextureBytes} bytes left)"));
            // A kind switched off draws its original: no HD texture is made.
            MirLibrary.GetUseHdKind = _ => false;
            frame(() => libs[1].Draw(0, 10, 10, Color.White, new Rectangle(0, 0, 8, 8), 1F, Shared.Envir.ImageType.Image));
            results.Add((!hd[1].ImageValid && libs[1].Images[0].ImageValid, $"Picture memory: a world kind with HD off draws the original (HD loaded {hd[1].ImageValid})"));
            results.Add((MirLibrary.KindOf("Data/Mon-12.Zl") == MirLibrary.ArtKind.Monster && MirLibrary.KindOf("Data/MagicEx3.Zl") == MirLibrary.ArtKind.Magic
                && MirLibrary.KindOf("Data/MonMagicEx2.Zl") == MirLibrary.ArtKind.Magic && MirLibrary.KindOf("Data/Map Data/Tilesc.Zl") == MirLibrary.ArtKind.Map
                && MirLibrary.KindOf("Data/M-HumEx3.Zl") == MirLibrary.ArtKind.Character && MirLibrary.KindOf("Data/Interface1c.Zl") == MirLibrary.ArtKind.Interface,
                "Picture memory: libraries are sorted into the HD switches' kinds (monsters, spells, map, characters, interface)"));
            return results.ToArray();
        }
        finally
        {
            foreach (var l in libs) l.Dispose();
            MirLibrary.GetTextureMemoryBudget = budget;
            MirLibrary.GetUseHdKind = useKind;
            MirLibrary.GetUseHd = useHd;
            MirLibrary.GetNow = now;
        }
    }
}

/// <summary>P8-3 test art: a version 0 .Zl (BC1) with one picture made of solid 4x4 blocks.</summary>
static class HdArt
{
    public static void WriteSolidZl(string path, int w, int h, Func<int, int, (int r, int g, int b)> colour)
    {
        var data = new System.IO.MemoryStream();
        for (int by = 0; by < h; by += 4)
            for (int bx = 0; bx < w; bx += 4)
            {
                var (r, g, b) = colour(bx, by);
                if (r < 0) { data.Write(new byte[4]); data.Write(new byte[] { 255, 255, 255, 255 }); continue; } // transparent block
                ushort c = (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));
                data.Write(BitConverter.GetBytes(c)); data.Write(BitConverter.GetBytes(c)); data.Write(new byte[4]);
            }
        using var writer = new System.IO.BinaryWriter(System.IO.File.Create(path));
        int headerSize = 4 + 1 + 25;
        writer.Write(headerSize);
        writer.Write(1);                 // one picture, version 0 (BC1)
        writer.Write(true);
        writer.Write(headerSize + 4);    // where its data starts
        writer.Write((short)w); writer.Write((short)h); writer.Write((short)0); writer.Write((short)0);
        writer.Write((byte)0);
        for (int i = 0; i < 6; i++) writer.Write((short)0);
        writer.Write(data.ToArray());
    }
}


/// <summary>P7: the smallest window, to see its frame.</summary>
sealed class FrameTestWindow : Client.Controls.DXWindow
{
    public bool FillsInside = true;
    protected override bool ClassicFrameFillsInside => FillsInside;
    public override Client.UserModels.WindowType Type => Client.UserModels.WindowType.None;
    public override bool CustomSize => false;
    public override bool AutomaticVisibility => false;
}

/// <summary>
/// Atlas pages (the newer client's libraries pack pictures into big pages) count in the texture budget and are released:
/// they were made once and kept forever, 20 GB in minutes with the HD art off. Needs a client library that has atlas
/// pages (ZIRCON_ATLAS_DATA or D:/code/ZirconTestData/client-latest/Data); skipped without one.
/// </summary>
static class AtlasBudget
{
    public static (bool, string)[] Check(Func<Action, byte[]> frame)
    {
        string dir = Environment.GetEnvironmentVariable("ZIRCON_ATLAS_DATA") ?? "D:/code/ZirconTestData/client-latest/Data";
        if (!Directory.Exists(dir)) { Console.WriteLine("  skip atlas pages: no client data"); return Array.Empty<(bool, string)>(); }
        Func<bool> useAtlas = MirLibrary.GetUseZlAtlasPages;
        Func<long> budget = MirLibrary.GetTextureMemoryBudget;
        MirLibrary.GetUseZlAtlasPages = () => true;
        MirLibrary? lib = null;
        try
        {
            foreach (string file in Directory.GetFiles(dir, "*.Zl", SearchOption.AllDirectories).OrderBy(f => new FileInfo(f).Length))
            {
                var candidate = new MirLibrary(file);
                candidate.ReadLibrary();
                if (candidate.AtlasPages != null && candidate.AtlasPages.Count(p => p != null) >= 2) { lib = candidate; break; }
                candidate.Dispose();
            }
            if (lib == null) { Console.WriteLine($"  skip atlas pages: no library with atlas pages in {dir}"); return Array.Empty<(bool, string)>(); }
            MirLibrary.ReleaseTextures(hdOnly: false);
            long before = MirLibrary.TextureBytes;
            // Draw a picture from each of the first pages.
            var pages = new List<MirAtlasPage>();
            for (int i = 0; i < lib.Images.Length && pages.Count < 3; i++)
            {
                MirImage? img = lib.Images[i];
                if (img == null || img.Width <= 0) continue;
                int at = img.GetAtlasPage(Shared.Envir.ImageType.Image);
                if (at < 0 || at >= lib.AtlasPages.Length || lib.AtlasPages[at] == null || pages.Contains(lib.AtlasPages[at])) continue;
                int n = i;
                frame(() => lib.Draw(n, 10, 10, Color.White, false, 1F, Shared.Envir.ImageType.Image));
                if (lib.AtlasPages[at].TextureValid) pages.Add(lib.AtlasPages[at]);
            }
            long counted = MirLibrary.TextureBytes - before;
            bool expires = pages.Count > 0 && pages.All(p => p.ExpireTime > MirLibrary.GetNow());
            var results = new List<(bool, string)>
            {
                (pages.Count >= 2 && counted > 0 && expires,
                    $"Atlas pages: drawn pages count in the texture memory ({pages.Count} pages, {counted / 1024:#,##0} KB) and expire like pictures ({Path.GetFileName(lib.FileName)})"),
            };
            MirLibrary.GetTextureMemoryBudget = () => 1; // anything over: everything not just drawn goes
            MirLibrary.TrimTextures((MirImage)null!);
            results.Add((pages.All(p => !p.TextureValid) && MirLibrary.TextureBytes == 0,
                $"Atlas pages: past the budget the pages are released too ({pages.Count(p => p.TextureValid)} kept, {MirLibrary.TextureBytes} bytes left)"));
            return results.ToArray();
        }
        finally
        {
            lib?.Dispose();
            MirLibrary.GetUseZlAtlasPages = useAtlas;
            MirLibrary.GetTextureMemoryBudget = budget;
        }
    }
}

/// <summary>Reference counts of a D3D11 texture's COM objects (AddRef then Release returns the count).</summary>
static unsafe class ComRefs
{
    public static (IntPtr pointer, int)[] Hold(object resource, params string[] fields)
    {
        var held = new (IntPtr, int)[fields.Length];
        for (int i = 0; i < fields.Length; i++)
        {
            object com = resource.GetType().GetField(fields[i]).GetValue(resource);
            void* p = System.Reflection.Pointer.Unbox(com.GetType().GetField("Handle").GetValue(com));
            ((delegate* unmanaged[Stdcall]<void*, uint>)(*(void***)p)[1])(p);
            held[i] = ((IntPtr)p, 0);
        }
        return held;
    }
    /// <summary>Lets go of the references Hold took: what is left besides them, per object.</summary>
    public static string Drop((IntPtr pointer, int)[] held)
    {
        var left = new List<uint>();
        // Views first: each keeps a reference on its texture.
        for (int i = held.Length - 1; i >= 0; i--)
        {
            void* p = (void*)held[i].pointer;
            left.Insert(0, ((delegate* unmanaged[Stdcall]<void*, uint>)(*(void***)p)[2])(p));
        }
        return string.Join(" ", left);
    }
    public static long Private() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); var p = System.Diagnostics.Process.GetCurrentProcess(); p.Refresh(); return p.PrivateMemorySize64; }
}

/// <summary>A sound that only counts how often it was freed.</summary>
sealed class QuietSound : ISoundCacheItem
{
    public int Freed;
    public DateTime ExpireTime => DateTime.MaxValue;
    public void DisposeSoundBuffer() => Freed++;
    public void Stop() { }
    public void UpdateFlags() { }
}
