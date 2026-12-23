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
using System.Windows.Forms;

namespace Client
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            ConfigReader.Load(Assembly.GetAssembly(typeof(Config)));
            Config.FontName = Client.Platform.DefaultFont.Pick(Config.FontName, Config.Language, Client.Platform.DefaultFont.InstalledFamilies());
            Client.Platform.MirText.Engine = Client.Platform.MirText.Parse(Config.TextEngine);
            Client.Platform.PlatformServices.OwnTextEditor = Client.Platform.PlatformServices.ParseOwnTextEditor(Config.TextInput);
            Client.Platform.PlatformServices.Clipboard = new Client.Platform.WinFormsClipboard();

            if (Config.SentryEnabled && !string.IsNullOrEmpty(Config.SentryDSN))
            {
                using (SentrySdk.Init(Config.SentryDSN))
                    Init(args);
            }
            else
            {
                Init(args);
            }

            ConfigReader.Save(typeof(Config).Assembly);
        }

        static void Init(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            MirLibrary.GetNow = () => CEnvir.Now;
            MirLibrary.GetCacheDuration = () => Config.CacheDuration;
            MirLibrary.GetUseZlAtlasPages = () => Config.UseZlAtlasPages;
            MirLibrary.DrawCounted = () => CEnvir.DPSCounter++;

            foreach (KeyValuePair<LibraryFile, string> pair in Libraries.LibraryList)
            {
                if (!File.Exists(@".\" + pair.Value)) continue;

                CEnvir.LibraryList[pair.Key] = new MirLibrary(@".\" + pair.Value);
            }

            CEnvir.Init(args);

            TargetForm form = null;
            Shared.Rendering.SdlRenderWindow sdlWindow = null;
            RenderingPipelineContext context;
            if (Client.Platform.PlatformServices.ParseSdlWindow(Config.Window))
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
                if (!OperatingSystem.IsWindows())
                    Shared.Rendering.DisplayScreen.Provider = Shared.Rendering.SdlRenderWindow.Displays;
                context = new RenderingPipelineContext(sdlWindow, CreateRenderingHostSettings(null));
            }
            else
            {
                form = new TargetForm();
                CEnvir.Target = form;
                Client.Platform.PlatformServices.Window = form;
                context = new RenderingPipelineContext(form, CreateRenderingHostSettings(form));
            }
            Client.Platform.PlatformServices.DoubleClickTime = SystemInformation.DoubleClickTime;
            string requestedPipelineId = RenderingPipelineManager.NormalizePipelineId(Config.RenderingPipeline);
            if (!string.Equals(Config.RenderingPipeline, requestedPipelineId, StringComparison.OrdinalIgnoreCase))
                Config.RenderingPipeline = requestedPipelineId;

            string activePipelineId = RenderingPipelineManager.InitializeWithFallback(requestedPipelineId, context);
            if (!string.Equals(Config.RenderingPipeline, activePipelineId, StringComparison.OrdinalIgnoreCase))
                Config.RenderingPipeline = activePipelineId;
            DXSoundManager.Create();

            DXControl.ActiveScene = new LoginScene(Config.ExtendedLogin ? Config.GameSize : Config.IntroSceneSize);

            RenderingPipelineManager.RunMessageLoop(CEnvir.GameLoop);

            CEnvir.Session?.Save(true);
            CEnvir.Unload();
            RenderingPipelineManager.Shutdown();
            DXSoundManager.Unload();
            sdlWindow?.Dispose();
        }

        private static RenderingHostSettings CreateRenderingHostSettings(TargetForm form)
        {
            return new RenderingHostSettings
            {
                Now = () => CEnvir.Now,
                SaveException = CEnvir.SaveException,
                InvalidateRenderCaches = InvalidateRenderCaches,
                RecreateRenderTarget = form != null ? form.RecreateRenderTarget : null,
                FullScreenChanged = fullScreen =>
                {
                    CEnvir.ApplyFullScreenGameSize();

                    if (DXConfigWindow.ActiveConfig?.FullScreenCheckBox != null)
                        DXConfigWindow.ActiveConfig.FullScreenCheckBox.Checked = fullScreen;

                    DXConfigWindow.ActiveConfig?.UpdateScaleControlState();
                },
                GetActiveSceneSize = () => DXControl.ActiveScene?.Size ?? Config.GameSize,
                GetWindowScale = () => CEnvir.Target?.WindowScale ?? 1F,
                GetUIScale = () => CEnvir.Target?.UIScale ?? 1F,
                GetTextRasterScale = () => CEnvir.Target?.TextRasterScale ?? 1F,
                GetMonitorScale = TargetForm.GetMonitorScale,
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

            control.DisposeTexture();

            foreach (DXControl child in control.Controls.ToArray())
                InvalidateControlTree(child, visited, skipWorld);
        }
    }
}
