using Client.Controls;
using Client.Envir;
using Client.Scenes;
using Client.Scenes.Views;
using Library;
using Sentry;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
#if WINDOWS
using System.Windows.Forms;
#endif

namespace Client
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        internal static void Main(string[] args)
        {
#if !WINDOWS
            // P4-7: the game reads Data, Map, Sound and Zircon.ini from the client folder. An app started from Finder
            // runs in "/": use the folder holding Zircon.app (as the Launcher updates it), else the program's folder.
            Directory.SetCurrentDirectory(ConfigReader.DataFolder ?? PatchUpdater.ClientFolderFor(AppContext.BaseDirectory, null));
#endif
#if WINDOWS
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
#endif
            ConfigReader.Load(Assembly.GetAssembly(typeof(Config)));
            ClientLog.Started();
            AppDomain.CurrentDomain.UnhandledException += (o, e) => ClientLog.Write("Unhandled error: " + e.ExceptionObject);
#if WINDOWS
            // An error in a window event (a click...) shows the WinForms box and was never written down: log it with its
            // stack, then let the box come up as before.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (o, e) =>
            {
                ClientLog.Write("Unhandled error in a window event: " + e.Exception);
                using var box = new ThreadExceptionDialog(e.Exception);
                if (box.ShowDialog() == DialogResult.Abort) Application.Exit();
            };
#endif
            Config.FontName = Client.Platform.DefaultFont.Pick(Config.FontName, Config.Language, Client.Platform.DefaultFont.InstalledFamilies());
            Client.Platform.MirText.Engine = Client.Platform.MirText.Parse(Config.TextEngine);
            Client.Platform.PlatformServices.OwnTextEditor = Client.Platform.PlatformServices.ParseOwnTextEditor(Config.TextInput);
#if WINDOWS
            Client.Platform.PlatformServices.Clipboard = new Client.Platform.WinFormsClipboard();
#else
            // P4-7: the font stand-in's line height from Skia (as text is laid out), not an estimate.
            System.Drawing.Font.HeightProvider = (font, pixels) =>
                (int)Math.Ceiling(Client.Platform.SkiaText.LineMetrics(Client.Platform.MirFontSpec.From(font)).LineHeight);
#endif

            if (Config.SentryEnabled && !string.IsNullOrEmpty(Config.SentryDSN))
            {
                using (SentrySdk.Init(Config.SentryDSN))
                    Init(args);
            }
            else
            {
                Init(args);
            }

            // A read-only install folder (Linux /opt, a locked Mac app) must not make quitting fail; Config.Save("closing")
            // already saved the settings where it could.
            try { ConfigReader.Save(typeof(Config).Assembly); }
            catch (Exception ex) { ClientLog.Write("Saving settings on exit failed: " + ex.Message); }
        }

        static void Init(string[] args)
        {
#if WINDOWS
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
#endif

            MirLibrary.GetNow = () => CEnvir.Now;
            MirLibrary.GetCacheDuration = () => Config.CacheTime();
            MirLibrary.GetUseZlAtlasPages = () => Config.UseZlAtlasPages;
            MirLibrary.DrawCounted = () => CEnvir.DPSCounter++;
            // HD art only where the picture is shown at least ~2x bigger than its pixels (4K, UI scale 2): shrinking a 4x
            // copy to near 1x would only lose detail. Below that the original is drawn (with the chosen upscale filter).
            MirLibrary.GetUseHd = () => Config.HdArt && (CEnvir.Target?.TextRasterScale ?? 1F) >= 1.75F;
            // Interface art drawn bigger than the rest right now (the 1.45 bar stretched across the screen): HD for it alone.
            MirLibrary.GetUseHdInterfaceNow = () => Config.HdArt && (CEnvir.Target?.TextRasterScale ?? 1F)
                * RenderingPipelineManager.CurrentUIScale / Math.Max(1F, (DXControl.ActiveScene as Client.Scenes.GameScene)?.UIScale ?? 1F) >= 1.75F;
            MirLibrary.GetUseHdKind = kind => kind switch
            {
                MirLibrary.ArtKind.Character => Config.HdCharacters,
                MirLibrary.ArtKind.Magic => Config.HdMagic,
                MirLibrary.ArtKind.Monster => Config.HdMonsters,
                MirLibrary.ArtKind.Map => Config.HdMap,
                _ => true,
            };
            MirLibrary.GetTextureMemoryBudget = () => TextureMemoryBudget(Config.TextureMemoryLimit);

            foreach (KeyValuePair<LibraryFile, string> pair in Libraries.LibraryList)
            {
                string libraryPath = PathUtil.Existing(@".\" + pair.Value);
                if (!File.Exists(libraryPath)) continue;

                var library = new MirLibrary(libraryPath);

                // The Chinese fork's copy of the same library (Data\ForkX.Zl next to Data\X.Zl, from the fork patch) supplies
                // the images the official one lacks: fork item icons, minimaps, spell effects. Official images always win.
                string forkPath = PathUtil.Existing(Path.Combine(Path.GetDirectoryName(libraryPath) ?? ".", "Fork" + Path.GetFileName(libraryPath)));
                if (File.Exists(forkPath))
                    library.Fallback = new MirLibrary(forkPath);

                // P8-3: HD copies (Data\HD\X.Zl, from Tools/UpscaleArt), drawn instead of the originals while HD art is on.
                // The 1.45 art's HD copies are made with `UpscaleArt tonezl` (the AI copy's detail on the original's colours):
                // the plain AI copies were too bright and redrew small icons.
                library.Hd = OpenHd(libraryPath);
                if (library.Fallback != null) library.Fallback.Hd = OpenHd(forkPath);

                CEnvir.LibraryList[pair.Key] = library;

                // P8-5: the world is drawn at 2x only when some of its art has an HD copy (the optional hd-world pack).
                if (library.Hd != null && !MirLibrary.IsInterfaceArt(Path.GetFileNameWithoutExtension(libraryPath)))
                    Client.Scenes.Views.MapControl.WorldHdInstalled = true;
            }

            CEnvir.Init(args);

            Shared.Rendering.SdlRenderWindow sdlWindow = null;
            RenderingPipelineContext context;
#if WINDOWS
            TargetForm form = null;
            if (Client.Platform.PlatformServices.ParseSdlWindow(Config.Window))
#endif
            {
                // P4-5: the SDL window. The client's own text boxes (the native ones need a WinForms form) and SDL's clipboard.
                // P4-6: with Vulkan the window makes the surface itself (the only way off Windows: Metal through MoltenVK, X11/Wayland).
                bool vulkan = !OperatingSystem.IsWindows()
                    || string.Equals(RenderingPipelineManager.NormalizePipelineId(Config.RenderingPipeline), Shared.Rendering.RenderingPipelineIds.SilkVulkan, StringComparison.OrdinalIgnoreCase);
                sdlWindow = new Shared.Rendering.SdlRenderWindow(Globals.ClientName, new System.Drawing.Size(1024, 768), vulkan: vulkan);
                var game = new Client.Platform.SdlGameWindow(sdlWindow);
                CEnvir.Target = game;
                Client.Platform.PlatformServices.Window = game;
                Client.Platform.PlatformServices.Clipboard = game;
                Client.Platform.PlatformServices.OwnTextEditor = true;
#if WINDOWS
                if (!OperatingSystem.IsWindows())
#endif
                    Shared.Rendering.DisplayScreen.Provider = Shared.Rendering.SdlRenderWindow.Displays;
                context = new RenderingPipelineContext(sdlWindow, CreateRenderingHostSettings(null));
            }
#if WINDOWS
            else
            {
                form = new TargetForm();
                CEnvir.Target = form;
                Client.Platform.PlatformServices.Window = form;
                context = new RenderingPipelineContext(form, CreateRenderingHostSettings(form));
            }
            Client.Platform.PlatformServices.DoubleClickTime = SystemInformation.DoubleClickTime;
#endif
            string requestedPipelineId = RenderingPipelineManager.NormalizePipelineId(Config.RenderingPipeline);
            if (!string.Equals(Config.RenderingPipeline, requestedPipelineId, StringComparison.OrdinalIgnoreCase))
                Config.RenderingPipeline = requestedPipelineId;

            string activePipelineId = RenderingPipelineManager.InitializeWithFallback(requestedPipelineId, context);
            ClientLog.Write($"Renderer: asked {requestedPipelineId}, using {activePipelineId}");
            if (!string.Equals(Config.RenderingPipeline, activePipelineId, StringComparison.OrdinalIgnoreCase))
                Config.RenderingPipeline = activePipelineId;
            DXSoundManager.Create();

            if (Client.Platform.PlatformServices.Touch != null) CEnvir.ApplyFullScreenGameSize(); // the login screen in the phone's shape too
            DXControl.ActiveScene = new LoginScene(Config.ExtendedLogin ? Config.GameSize : Config.IntroSceneSize);

            RenderingPipelineManager.RunMessageLoop(CEnvir.GameLoop);

            // Settings first: what follows talks to native code (renderer, sound) and on the Mac a crash there ended the program
            // before Main wrote Zircon.ini. Each step is logged, so a client log shows where an exit stopped.
            ClientLog.Write("Closing: game loop ended");
            Config.Save("closing");
            try { if (CEnvir.Loaded) CEnvir.Session?.Save(true); } // closed while loading: the tables are not there yet
            catch (Exception ex) { CEnvir.SaveException(ex); }
            CEnvir.Unload();
            ClientLog.Write("Closing: renderer");
#if WINDOWS
            DirectWriteLabel.Shutdown();
#endif
            RenderingPipelineManager.Shutdown();
            ClientLog.Write("Closing: sound");
            DXSoundManager.Unload();
            sdlWindow?.Dispose();
            ClientLog.Write("Closing: done");
        }

#if WINDOWS
        private static RenderingHostSettings CreateRenderingHostSettings(TargetForm form)
#else
        private static RenderingHostSettings CreateRenderingHostSettings(object form)
#endif
        {
            return new RenderingHostSettings
            {
                Now = () => CEnvir.Now,
                SaveException = CEnvir.SaveException,
                InvalidateRenderCaches = InvalidateRenderCaches,
#if WINDOWS
                RecreateRenderTarget = form != null ? form.RecreateRenderTarget : null,
                GetMonitorScale = TargetForm.GetMonitorScale,
#else
                // P4-7: the SDL window's scale (its display's DPI, or the configured one), and Skia measures text.
                GetMonitorScale = screen => CEnvir.Target?.WindowScale ?? 1F,
                MeasureText = (text, font, box, format) => Client.Platform.MirText.MeasureText(text, font, box ?? System.Drawing.Size.Empty, (Client.Platform.MirTextFormat)(int)format),
#endif
                FullScreenChanged = fullScreen =>
                {
                    CEnvir.ApplyFullScreenGameSize();

                    if (DXConfigWindow.ActiveConfig?.FullScreenCheckBox != null)
                        DXConfigWindow.ActiveConfig.FullScreenCheckBox.Checked = fullScreen;

                    DXConfigWindow.ActiveConfig?.UpdateScaleControlState();
                },
                GetActiveSceneSize = () => DXControl.ActiveScene?.Size ?? Config.GameSize,
                GetWindowScale = () => CEnvir.Target?.WindowScale ?? 1F,
                GetUIUpscaling = () => (TextureUpscaleMode)Config.UITextureUpscaling,
                GetUIScale = () => CEnvir.Target?.UIScale ?? 1F,
                GetTextRasterScale = () => CEnvir.Target?.TextRasterScale ?? 1F,
                GetDefaultMonitor = () => Config.DefaultMonitor,
                SetDefaultMonitor = value => Config.DefaultMonitor = value,
                GetRenderingPipeline = () => Config.RenderingPipeline,
                SetRenderingPipeline = value => Config.RenderingPipeline = value,
                GetGameSize = () => Config.GameSize,
                SetGameSize = value => Config.GameSize = value,
                GetFullScreen = () => Config.FullScreen,
                SetFullScreen = value => Config.FullScreen = value,
                GetBorderless = () => Config.Borderless,
                SetBorderless = value => Config.Borderless = value,
                GetVSync = () => Config.VSync,
                SetVSync = value => Config.VSync = value,
                GetUseD3D11SpriteBatch = () => Config.UseD3D11SpriteBatch,
                SetUseD3D11SpriteBatch = value => Config.UseD3D11SpriteBatch = value,
            };
        }

        internal static void InvalidateRenderCaches()
        {
            InvalidateControlCaches(false);

            foreach (MirLibrary library in CEnvir.LibraryList.Values)
                library?.DisposeTextures();
        }

        /// <summary>P8-3: the HD copy of a library: Data\HD\ plus the same file name, if installed.</summary>
        private static MirLibrary OpenHd(string libraryPath)
        {
            string hdPath = PathUtil.Existing(Path.Combine(Path.GetDirectoryName(libraryPath) ?? ".", "HD", Path.GetFileName(libraryPath)));
            return File.Exists(hdPath) ? new MirLibrary(hdPath) : null;
        }

        /// <summary>
        /// The picture texture budget for a <see cref="Config.TextureMemoryLimit"/> choice. Automatic: an eighth of the
        /// computer's memory, from 512 MB to 2 GB (integrated graphics share that memory).
        /// </summary>
        internal static long TextureMemoryBudget(int choice)
        {
            const long MB = 1024L * 1024;
            switch (choice)
            {
                case 1: return 512 * MB;
                case 2: return 1024 * MB;
                case 3: return 2048 * MB;
                case 4: return 4096 * MB;
            }
            long total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            // A phone's graphics chip uses the same memory as everything else, and Android ends the app that takes too much.
            if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS()) return Client.Platform.PlatformServices.PhoneTextureMemory(total);
            return Math.Clamp(total / 8, 512 * MB, 2048 * MB);
        }

        internal static void InvalidateUiRenderCaches()
        {
            InvalidateControlCaches(true);
        }

        private static void InvalidateControlCaches(bool skipWorld)
        {
            HashSet<DXControl> visited = new();
            InvalidateControlTree(DXControl.ActiveScene, visited, skipWorld);

            foreach (DXControl messageBox in DXControl.MessageBoxList.ToArray())
                InvalidateControlTree(messageBox, visited, skipWorld);

            InvalidateControlTree(DXControl.MouseControl, visited, skipWorld);
            InvalidateControlTree(DXControl.FocusControl, visited, skipWorld);
            InvalidateControlTree(DXControl.DebugLabel, visited, skipWorld);
            InvalidateControlTree(DXControl.HintLabel, visited, skipWorld);
            InvalidateControlTree(DXControl.PingLabel, visited, skipWorld);
        }

        private static void InvalidateControlTree(DXControl control, HashSet<DXControl> visited, bool skipWorld)
        {
            // Detached overlays can still reference disposed controls whose child list has been cleared.
            if (control == null || control.IsDisposed || !visited.Add(control))
                return;

            if (skipWorld && control is MapControl)
                return;

            if (control is DXLabel label) label.RefreshFontFamily();
            if (control is DXTextBox textBox) textBox.RefreshFontFamily();
            control.DisposeTexture();

            foreach (DXControl child in control.Controls.ToArray())
                InvalidateControlTree(child, visited, skipWorld);
        }
    }
}
