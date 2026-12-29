using Shared.Rendering;
using Library;
using System;
using System.Drawing;

namespace Client.Envir
{
    [ConfigPath(@".\Zircon.ini")]
    public static class Config
    {
        public static readonly Size IntroSceneSize = new Size(1024, 768);

        /// <summary>
        /// Writes Zircon.ini now. It used to be written only after the window closed and everything was shut down: on the Mac a
        /// crash in that shutdown (the renderer, sound) or the system ending the program lost every setting changed in the
        /// session, "remember account" included. Called when a setting that matters changes and as soon as the game loop ends.
        /// </summary>
        public static void Save(string why)
        {
            try
            {
                ConfigReader.Save(typeof(Config).Assembly);
                ClientLog.Write("Settings saved (" + why + ")");
            }
            catch (Exception ex)
            {
                ClientLog.Write("Settings could not be saved (" + why + "): " + ex.Message);
            }
        }


        public const string DefaultIPAddress = "127.0.0.1";
        public const int DefaultPort = 7000;

        [ConfigSection("Network")]
        public static bool UseNetworkConfig { get; set; } = false;
        public static string IPAddress { get; set; } = DefaultIPAddress;
        public static int Port { get; set; } = DefaultPort;
        public static TimeSpan TimeOutDuration { get; set; } = TimeSpan.FromSeconds(15);

        [ConfigSection("Audit")]
        public static bool SentryEnabled { get; set; } = false;
        public static string SentryDSN { get; set; } = "";


        [ConfigSection("Graphics")]
        public static bool FullScreen { get; set; } = true;
        public static bool VSync { get; set; }
        public static bool LimitFPS { get; set; }
        public static bool ExtendedLogin { get; set; }
        public static Size GameSize { get; set; } = IntroSceneSize;
        /// <summary>Decision 22: in full screen use a game size shaped like the screen (no stretching out of shape).</summary>
        public static bool FullScreenMatchAspect { get; set; } = true;
        /// <summary>The game size chosen for the window while full screen uses a size shaped like the screen; empty otherwise.</summary>
        public static Size WindowedGameSize { get; set; } = Size.Empty;
        public static string DefaultMonitor { get; set; } = string.Empty;
        // Zero follows the current monitor DPI.
        public static int WindowScalePercent { get; set; } = 0;
        public static int TextureUpscaling { get; set; } = (int)TextureUpscaleMode.Enhanced;
        public static int UITextureUpscaling { get; set; } = (int)TextureUpscaleMode.Enhanced;
        /// <summary>P8-3: draw the HD copies of the interface (Data/HD/, from Tools/UpscaleArt) when they are installed.</summary>
        public static bool HdArt { get; set; } = true;
        /// <summary>P8-5: HD for each kind of world art (the hd-world pack): characters and equipment, spells, monsters, map.</summary>
        public static bool HdCharacters { get; set; } = true;
        public static bool HdMagic { get; set; } = true;
        public static bool HdMonsters { get; set; } = true;
        public static bool HdMap { get; set; } = true;
        /// <summary>P8-5: most memory for picture textures: 0 automatic, 1 512 MB, 2 1 GB, 3 2 GB, 4 4 GB.</summary>
        public static int TextureMemoryLimit { get; set; } = 0;
        // Skill effects (EffectQuality): 0 full, 1 faint, 2 least.
        public static int SpellEffectLevel { get; set; } = 0;
        /// <summary>P7 interface theme: 0 Zircon, 1 classic 1.45 (needs Data\Classic145, made from the player's own 1.45 client).</summary>
        public static int UITheme { get; set; } = 0;
        /// <summary>1.45 belt: how far it was dragged from its place on the bar (empty: on the bar).</summary>
        public static Size ClassicBeltOffset { get; set; } = Size.Empty;
        public static bool HighQualityFonts { get; set; } = true;
        public static bool ThinTextOutline { get; set; } = true;
        public static int UIScalePercent { get; set; } = 100;
        /// <summary>Phase 10: the interface scale the phone last chose for its screen (WindowScaling.PhoneUIScale); 0 = not yet.
        /// While UIScalePercent is still this, it follows the screen; once the player picks another, that stays.</summary>
        public static int PhoneUIScalePercent { get; set; } = 0;
        public static string RenderingPipeline { get; set; } = RenderingPipelineIds.SilkDXD3D11;
        public static bool UseZlAtlasPages { get; set; } = true;
        public static bool UseD3D11SpriteBatch { get; set; } = false;
        public static TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(30);
        /// <summary>How long pictures, texts, window textures and sounds stay after they were last used: 5 minutes at most.
        /// Every settings file says 30 (upstream's), which kept half an hour of closed windows and left places in memory.</summary>
        public static TimeSpan CacheTime() => CacheDuration < TimeSpan.FromMinutes(5) ? CacheDuration : TimeSpan.FromMinutes(5);
        public static string FontName { get; set; } = "Segoe UI"; // upstream 2026-12 (was Microsoft Sans Serif)
        /// <summary>P4-2: GDI (TextRenderer, Windows) or Skia (SkiaSharp, any OS; always used off Windows).</summary>
        public static string TextEngine { get; set; } = "GDI";
        /// <summary>P4-3: Native (WinForms text box, Windows) or Own (the client's editor, any OS; always used off Windows).</summary>
        public static string TextInput { get; set; } = "Native";
        /// <summary>P4-5: WinForms (the game window as before, Windows) or SDL (any OS; always used off Windows).</summary>
        public static string Window { get; set; } = "WinForms";
        public static string MapPath { get; set; } = @".\Map\";
        public static bool ClipMouse { get; set; } = false;
        public static bool DebugLabel { get; set; } = false;
        public const float MinimumFontSizeModifier = -2F;
        public const float MaximumFontSizeModifier = 2F;

        public static float FontSizeMod
        {
            get => _FontSizeMod;
            set => _FontSizeMod = Math.Max(MinimumFontSizeModifier, Math.Min(MaximumFontSizeModifier, value));
        }
        private static float _FontSizeMod;
        public static string Language { get; set; } = "English";
        public static bool Borderless { get; set; } = false;
        public static bool SmoothMove { get; set; } = false;
        public static float ShadowOpacity { get; set; } = 0.5F;
        public static bool ColourGrading { get; set; } = true;


        [ConfigSection("Sound")]
        public static bool SoundInBackground { get; set; } = true;
        /// <summary>P4-4: DirectSound (default on Windows) or OpenAL (any OS; always used off Windows).</summary>
        public static string AudioEngine { get; set; } = "DirectSound";
        public static int SoundOverLap { get; set; } = 5;
        public static int SystemVolume { get; set; } = 25;
        public static bool SystemVolumeMuted { get; set; } = false;
        public static int MusicVolume { get; set; } = 25;
        public static bool MusicVolumeMuted { get; set; } = false;
        public static int PlayerVolume { get; set; } = 25;
        public static bool PlayerVolumeMuted { get; set; } = false;
        public static int MonsterVolume { get; set; } = 25;
        public static bool MonsterVolumeMuted { get; set; } = false;
        public static int MagicVolume { get; set; } = 25;
        public static bool MagicVolumeMuted { get; set; } = false;

        [ConfigSection("Login")]
        public static bool RememberDetails { get; set; } = false;
        public static string RememberedEMail { get; set; } = string.Empty;
        public static string RememberedPassword { get; set; } = string.Empty;

        [ConfigSection("Game")]
        public static bool DrawEffects { get; set; } = true;
        public static bool DrawParticles { get; set; } = false;
        public static bool DrawWeather { get; set; } = true;
        public static bool ShowTargetOutline { get; set; } = true;
        public static bool ShowItemNames { get; set; } = true;
        public static bool DenseLoot { get; set; } = false;
        public static bool ShowMonsterNames { get; set; } = true;
        public static bool ShowPlayerNames { get; set; } = true;
        public static bool ShowNPCNames { get; set; } = true;
        public static bool ShowUserHealth { get; set; } = true;
        public static bool ShowMonsterHealth { get; set; } = true;
        public static bool ShowDamageNumbers { get; set; } = true;
        public static bool EscapeCloseAll { get; set; } = false;
        public static bool ShiftOpenChat { get; set; } = true;
        public static bool SpecialRepair { get; set; } = true;
        public static bool RightClickDeTarget { get; set; } = true;
        public static bool HideChatBar { get; set; } = true;
        public static bool ShowMagicBarFrames { get; set; } = true;

        public static bool MonsterBoxExpanded { get; set; } = true;
        public static bool MonsterBoxVisible { get; set; } = true;
        public static bool QuestTrackerVisible { get; set; } = true;

        public static bool LogChat { get; set; } = true;

        public static int RankingClass { get; set; } = (int)RequiredClass.All;
        public static bool RankingOnline { get; set; } = true;
        public static string HighlightedItems { get; set; } = string.Empty;

        [ConfigSection("Colours")]
        public static Color LocalTextForeColour { get; set; } = Color.White;
        public static Color GMWhisperInTextForeColour { get; set; } = Color.Red;
        public static Color WhisperInTextForeColour { get; set; } = Color.Cyan;
        public static Color WhisperOutTextForeColour { get; set; } = Color.Aquamarine;
        public static Color GroupTextForeColour { get; set; } = Color.Plum;
        public static Color GuildTextForeColour { get; set; } = Color.LightPink;
        public static Color ShoutTextForeColour { get; set; } = Color.Yellow;
        public static Color GlobalTextForeColour { get; set; } = Color.Lime;
        public static Color ObserverTextForeColour { get; set; } = Color.Silver;
        public static Color HintTextForeColour { get; set; } = Color.AntiqueWhite;
        public static Color SystemTextForeColour { get; set; } = Color.Red;
        public static Color GainsTextForeColour { get; set; } = Color.GreenYellow;
        public static Color AnnouncementTextForeColour { get; set; } = Color.DarkBlue;

        public static Color LocalTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color GMWhisperInTextBackColour { get; set; } = Color.FromArgb(200, 255, 255, 255);
        public static Color WhisperInTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color WhisperOutTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color GroupTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color GuildTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color ShoutTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color GlobalTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color ObserverTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color HintTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color SystemTextBackColour { get; set; } = Color.FromArgb(200, 255, 255, 255);
        public static Color GainsTextBackColour { get; set; } = Color.FromArgb(0, 0, 0, 0);
        public static Color AnnouncementTextBackColour { get; set; } = Color.FromArgb(200, 255, 255, 255);

        [ConfigSection("Target Colours")]
        public static Color TargetMonsterLowLevelColour { get; set; } = Color.LimeGreen;
        public static Color TargetMonsterSameLevelColour { get; set; } = Color.Yellow;
        public static Color TargetMonsterHighLevelColour { get; set; } = Color.Red;
        public static Color TargetMonsterFriendlyColour { get; set; } = Color.Cyan;
        public static Color TargetPlayerFriendlyColour { get; set; } = Color.Cyan;
        public static Color TargetPlayerEnemyColour { get; set; } = Color.Red;
        public static Color TargetNPCColour { get; set; } = Color.Cyan;
    }
}
