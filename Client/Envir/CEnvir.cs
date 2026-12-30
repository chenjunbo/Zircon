using Client.Controls;
using Client.Envir.Translations;
using Client.Models;
using Shared.Rendering;
using Client.Scenes;
using Client.Scenes.Views;
using Client.UserModels;
using Library;
using Library.Network;
using Library.SystemModels;
using MirDB;
using Sentry;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Client.Envir
{
    public static class CEnvir
    {
        /// <summary>The game window (P4-5: TargetForm, or the SDL window).</summary>
        public static Client.Platform.IGameWindow Target;
        public static Random Random = new Random();

        private static DateTime _FPSTime;
        private static int FPSCounter;
        private static int FPSCount;
        private static readonly long LimitFPSTicks = Stopwatch.Frequency / 60;
        private static readonly long SimulationStepTicks = Stopwatch.Frequency / 60;
        private static long _nextLimitedFrameTicks;
        private static long _nextSimulationTicks;

        public static int DPSCounter;
        private static int DPSCount;

        public static bool Shift, Alt, Ctrl;
        public static DateTime Now;
        public static Point MouseLocation;

        public static CConnection Connection;
        public static bool WrongVersion;

        public static Dictionary<LibraryFile, MirLibrary> LibraryList = new Dictionary<LibraryFile, MirLibrary>();

        public static ClientUserItem[] Storage, MainStorage, PartsStorage, MainPartsStorage;

        public static List<ClientBlockInfo> BlockList = new List<ClientBlockInfo>();
        public static DBCollection<KeyBindInfo> KeyBinds;
        public static DBCollection<WindowSetting> WindowSettings;
        public static DBCollection<CastleInfo> CastleInfoList;
        public static MirDB.Session Session;
        public static string ClientSystemDatabaseVersion, ServerSystemDatabaseVersion;
        /// <summary>Decision 15: the server's weapon level cap by quality (0: none); see Globals.WeaponMaxLevel.</summary>
        public static int WeaponRefineCap, WeaponRefineCapRarityStep = 3;
        /// <summary>P2-18: the server's FastFireMagic switch (S.ZZZCastSettings).</summary>
        public static bool FastFireMagic;
        /// <summary>The server's highest skill level (S.ZZZCastSettings; an older server: 4).</summary>
        public static int MagicMaxLevel = Globals.MagicMaxLevel;
        public static int WeaponMaxLevel(Rarity rarity) => Globals.WeaponMaxLevel(rarity, WeaponRefineCap, WeaponRefineCapRarityStep);
        public static bool ClientSystemDatabaseExists;

        public static ConcurrentQueue<string> ChatLog = new ConcurrentQueue<string>();

        public static bool Loaded;
        public static bool DatabaseLoadAttempted;
        public static bool Loading { get; private set; }

        // P1-23: game data updates from the server (see Library.ClientDataReceiver).
        public static readonly string SystemDbPath = Library.PathUtil.Native(@".\Data\System.db");
        public static ClientDataReceiver ClientData;
        public static bool ClientDataUpdating => ClientData != null;
        private static volatile bool _clientDataApplying; // all of it arrived; being written to System.db
        private static bool _clientDataReloadAfter;
        private static volatile bool _clientDataReloadPending;
        private static volatile string _clientDataMessage;

        /// <summary>Asks the server for the tables that differ from the local System.db.</summary>
        private static bool _clientDataMergeInGame;
        private static volatile MirDB.Session _clientDataMergeSession;
        private static string _clientDataMergeVersion;

        public static void BeginClientDataUpdate(bool reloadAfter, bool mergeInGame = false)
        {
            if (ClientData != null || Connection == null) return;
            ClientData = new ClientDataReceiver();
            _clientDataReloadAfter = reloadAfter;
            _clientDataMergeInGame = mergeInGame && !reloadAfter;
            CConnection connection = Connection;
            Task.Run(() => connection.Enqueue(ClientDataReceiver.Request(SystemDbPath)));
        }

        /// <summary>
        /// The connection closed: forget a half-received update, so the next connection can ask again (it stayed on
        /// "updating game data" until the client was restarted). One that arrived completely finishes by itself.
        /// </summary>
        public static void CancelClientDataUpdate()
        {
            if (!_clientDataApplying) ClientData = null;
        }

        public static void ClientDataPart(Library.Network.ServerPackets.ZClientDataPart p)
        {
            ClientDataReceiver receiver = ClientData;
            if (receiver == null) return;
            bool done;
            try { done = receiver.Add(p); }
            catch (Exception ex) { FinishClientData(false, ex.Message); return; }
            if (!done) return;
            _clientDataApplying = true;
            Task.Run(() =>
            {
                try { receiver.ApplyTo(SystemDbPath); FinishClientData(true, null); }
                catch (Exception ex) { FinishClientData(false, ex.Message); }
            });
        }

        private static void FinishClientData(bool ok, string error)
        {
            string version = ClientData?.DataVersion;
            ClientData = null;
            _clientDataApplying = false;
            bool read = false; // the new file was read for the main thread (not the shared field: the main thread may take it at once)
            if (!ok) _clientDataMessage = string.Format(Language.ClientDataUpdateFailed, error);
            else if (_clientDataMergeInGame || !_clientDataReloadAfter)
            {
                // In game: the new file is read either way (the shop is always brought up to date); its other new rows
                // only with the server's hot-reload switch on.
                // Decision 12 ③: read the new file on this (background) thread; the main thread adds its new rows.
                try
                {
                    string folder = Path.Combine(Path.GetTempPath(), "ZirconClientData-" + Guid.NewGuid().ToString("N")) + Path.DirectorySeparatorChar;
                    Directory.CreateDirectory(folder);
                    File.Copy(SystemDbPath, Path.Combine(folder, "System.db"));
                    var session = new MirDB.Session(SessionMode.System, folder, Path.Combine(folder, "Backup") + Path.DirectorySeparatorChar) { BackUp = false };
                    session.Initialize(Assembly.GetAssembly(typeof(ItemInfo)));
                    _clientDataMergeVersion = session.SystemDatabaseVersion;
                    _clientDataMergeSession = session;
                    read = true;
                    try { Directory.Delete(folder, true); } catch { }
                }
                catch (Exception ex)
                {
                    // Downloaded and saved all the same: without the in-game merge it is simply used at the next login.
                    if (_clientDataMergeInGame) _clientDataMessage = string.Format(Language.ClientDataUpdateFailed, ex.Message);
                    else read = true;
                }
            }
            if (ok && !_clientDataMergeInGame && !_clientDataReloadAfter && read) _clientDataMessage = string.Format(Language.ClientDataUpdatedNextLogin, version);
            if (_clientDataReloadAfter) _clientDataReloadPending = true; // load the new (or, after a failure, the old) data
        }

        /// <summary>On the main thread: load the updated data at the login screen, or tell the player in game.</summary>
        private static void ProcessClientData()
        {
            MirDB.Session merge = _clientDataMergeSession;
            if (merge != null)
            {
                _clientDataMergeSession = null;
                try
                {
                    // New rows first, so a new shop row's new item is there when the shop is brought up to date.
                    int storeRows = Session?.GetCollection<StoreInfo>().Binding.Count ?? 0;
                    int added = 0;
                    if (_clientDataMergeInGame) added = Session == null ? 0 : ClientDataMerge.AddNewRows(Session, merge);
                    int shop = Session == null ? 0 : ClientDataMerge.SyncStore(Session, merge);
                    if (Session != null && Session.GetCollection<StoreInfo>().Binding.Count != storeRows) shop++;
                    if (_clientDataMergeInGame)
                    {
                        ClientSystemDatabaseVersion = _clientDataMergeVersion;
                        Enqueue(new Library.Network.ClientPackets.ZZClientDataVersion { DataVersion = _clientDataMergeVersion });
                        _clientDataMessage = string.Format(Language.ClientDataLoadedInGame, _clientDataMergeVersion, added);
                    }
                    if (shop > 0) GameScene.Game?.GameStoreBox?.StoreDataChanged();
                }
                catch (Exception ex) { _clientDataMessage = string.Format(Language.ClientDataUpdateFailed, ex.Message); }
            }

            if (_clientDataReloadPending)
            {
                _clientDataReloadPending = false;
                (DXControl.ActiveScene as LoginScene)?.LoadDatabase();
            }
            string message = _clientDataMessage;
            if (message != null && (GameScene.Game != null || DXControl.ActiveScene is LoginScene))
            {
                _clientDataMessage = null;
                GameScene.Game?.ReceiveChat(message, MessageType.System);
            }
        }

        public static string BuyAddress;
        public static string C;

        public static bool TestServer;

        public static StringMessages Language { get; set; }


        static CEnvir()
        {
            LoadLanguage();

            Thread workThread = new Thread(SaveChatLoop) { IsBackground = true };
            workThread.Start();

            try
            { A(); }
            catch { }
        }

        public static void Init(string[] args)
        {
            ProcessArgs(args);
        }

        private static void ProcessArgs(string[] args)
        {
            if (args == null || args.Length == 0) return;
        }

        public static void LoadLanguage()
        {
            switch ((Config.Language ?? "").ToUpperInvariant()) // invariant: in Turkish "chinese".ToUpper() is "CHİNESE"
            {
                case "ENGLISH":
                    Language = (StringMessages)ConfigReader.ConfigObjects[typeof(EnglishMessages)];
                    break;
                case "CHINESE":
                    Language = (StringMessages)ConfigReader.ConfigObjects[typeof(ChineseMessages)];
                    break;
                default:
                    Language = (StringMessages)ConfigReader.ConfigObjects[typeof(EnglishMessages)];
                    break;
            }
            if (Language != null) Globals.MissingItemName = Language.ClientDataMissingItem; // decision 12
            GameText.Chinese = string.Equals(Config.Language, "Chinese", StringComparison.OrdinalIgnoreCase); // P5-14

        }

        private static void A()
        {
            // Mac: Application Support (Documents asks the player for access on first start); elsewhere as before.
            string path = OperatingSystem.IsMacOS()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Zircon")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Zircon");

            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);

            string file = Path.Combine(path, "CheckSum.bin");
            if (File.Exists(file))
            {
                using (BinaryReader E = new BinaryReader(File.OpenRead(file)))
                    C = E.ReadString();
            }
            else
            {
                using (BinaryWriter E = new BinaryWriter(File.Create(file)))
                    E.Write(C = Functions.RandomString(Random, 20));
            }

        }

        public static void SaveChatLoop()
        {
            List<string> lines = new List<string>();
            while (true)
            {
                while (ChatLog.IsEmpty)
                    Thread.Sleep(1000);

                while (!ChatLog.IsEmpty)
                {
                    string line;

                    if (!ChatLog.TryDequeue(out line)) continue;

                    lines.Add(line);
                }

                try
                {
                    File.AppendAllLines(Library.PathUtil.Native(@".\Chat Logs.txt"), lines);
                    lines.Clear();
                }
                catch
                {
                }
            }
        }

        private static Size _phoneScreen;
        private static DateTime _phoneScreenSince;

        /// <summary>Phase 10: the game keeps the screen's shape when that changes while it runs (a window made bigger on a tablet
        /// or an emulator, a folding phone), once the size has settled.</summary>
        private static void FollowPhoneScreen()
        {
            if (Client.Platform.PlatformServices.Touch == null || !Loaded || Client.Platform.PlatformServices.Window is not { } window) return;
            if (DXControl.ActiveScene is not GameScene) return; // the login and character pages are laid out once: they keep their shape
            Size screen = window.ClientSize;
            if (screen.Width <= 1 || screen.Height <= 1) return;
            if (screen != _phoneScreen) { _phoneScreen = screen; _phoneScreenSince = DateTime.UtcNow; return; }
            if ((DateTime.UtcNow - _phoneScreenSince).TotalMilliseconds < 300 || Client.Platform.WindowScaling.PhoneGameSize(screen) == Config.GameSize) return;
            // The scale first: the windows' places are chosen and remembered for the new size with its own scale.
            FollowPhoneUIScale(Client.Platform.WindowScaling.PhoneGameSize(screen));
            ApplyFullScreenGameSize();
            window.ApplyUIScale(Math.Clamp(Config.UIScalePercent / 100F, 1F, 3F));
        }

        /// <summary>The interface scale for a phone's screen, unless the player has picked one (then that stays).</summary>
        public static void FollowPhoneUIScale(Size gameSize)
        {
            bool own = Config.UIScalePercent != (Config.PhoneUIScalePercent == 0 ? 100 : Config.PhoneUIScalePercent);
            int fitting = Client.Platform.WindowScaling.PhoneUIScale(gameSize);
            if (!own) Config.UIScalePercent = Config.PhoneUIScalePercent = fitting;
            else if (Config.PhoneUIScalePercent == 0) Config.PhoneUIScalePercent = fitting;
        }

        /// <summary>A phone may end a game in the background without a word: keep the settings and the windows' places now.</summary>
        public static void SaveInBackground()
        {
            if (Client.Platform.PlatformServices.Touch == null) return;
            try
            {
                Config.Save("in the background");
                if (Loaded) Session?.Save(true); // still loading: nothing of the player's to keep, and the tables are not there yet
            }
            catch (Exception ex) { SaveException(ex); } // called while the window reads its events: an error there ends the game
        }

        public static void GameLoop()
        {
            if (RenderingPipelineManager.ApplyPendingPipelineSwitch())
                return;

            // An error in one packet or one scene step is logged and the game goes on (the SDL window of Mac/Linux had
            // nothing above this to catch it, so the game closed; WinForms showed its error box).
            Guarded(DXControl.DisposeOrphans);
            Guarded(UpdateRealtime);
            Guarded(() => Client.Platform.UiTimer.Process(DateTime.UtcNow));
            Guarded(() => Client.Platform.PlatformServices.Touch?.Tick(DateTime.UtcNow));
            Guarded(FollowPhoneScreen);
            Guarded(ProcessClientData);
            Guarded(UpdateSimulation);
            Guarded(RenderGame);
            Guarded(LogMemory); Guarded(ReleaseWhileMinimized);

            if (Config.LimitFPS)
                LimitFrameRate();
            else
                _nextLimitedFrameTicks = 0;
        }

        private static DateTime _nextMemoryLog;

        /// <summary>P8-5: once a minute, the client's memory and what holds it (a player reported 20 GB with HD art and 4K).</summary>
        private static void LogMemory()
        {
            DateTime now = DateTime.UtcNow;
            if (now < _nextMemoryLog) return;
            bool first = _nextMemoryLog == DateTime.MinValue;
            _nextMemoryLog = now.AddMinutes(1);
            if (first) return;
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            const long MB = 1024 * 1024;
            // iOS has neither number (PlatformNotSupportedException): the rest of the line is still written.
            static string Size(Func<long> read) { try { return (read() / MB).ToString("#,##0"); } catch (PlatformNotSupportedException) { return "?"; } }
            ClientLog.Write($"Memory: {Size(() => process.PrivateMemorySize64)} MB private, {Size(() => process.WorkingSet64)} MB in RAM, {GC.GetTotalMemory(false) / MB:#,##0} MB managed; " +
                $"pictures {MirLibrary.TextureBytes / MB:#,##0} MB of {MirLibrary.GetTextureMemoryBudget() / MB:#,##0} in {MirLibrary.LoadedPictures:#,##0}, HD {MirLibrary.HdBytes / MB:#,##0} MB (shown {MirLibrary.GetUseHd()}); " +
                $"{Shared.Rendering.RenderingStats.Describe()}; " +
                $"game {Config.GameSize.Width}x{Config.GameSize.Height}, window {Target?.ClientSize.Width}x{Target?.ClientSize.Height}, " +
                $"full screen {Config.FullScreen}, borderless {Config.Borderless}, minimized {Target?.Minimized}");
        }

        private static DateTime _minimizedSince;
        private static bool _releasedWhileMinimized;

        private static DateTime _nextLowMemory;

        /// <summary>The phone runs short of memory and will end programs: let go of what can be read again.</summary>
        public static void LowMemory()
        {
            if (DateTime.UtcNow < _nextLowMemory) return;
            _nextLowMemory = DateTime.UtcNow.AddSeconds(30);
            Guarded(() => ReleasePictures("The phone is short of memory"));
        }

        private static void ReleasePictures(string why)
        {
            long before = MirLibrary.TextureBytes;
            MirLibrary.ReleaseTextures(hdOnly: false);
            RenderingPipelineManager.FreeReleased();
            ClientLog.Write($"{why}: released {(before - MirLibrary.TextureBytes) / (1024 * 1024):#,##0} MB of picture textures.");
        }

        /// <summary>P8-5: a minute minimized releases the picture textures (read again when drawn after restoring). A phone stops
        /// a game soon after it leaves the screen, and ends the big ones first: there at once.</summary>
        private static void ReleaseWhileMinimized()
        {
            if (Target == null || !Target.Minimized)
            {
                _minimizedSince = DateTime.MinValue;
                _releasedWhileMinimized = false;
                return;
            }
            DateTime now = DateTime.UtcNow;
            if (_minimizedSince == DateTime.MinValue) _minimizedSince = now;
            bool phone = Client.Platform.PlatformServices.Touch != null;
            if (_releasedWhileMinimized || now - _minimizedSince < (phone ? TimeSpan.FromSeconds(1) : TimeSpan.FromMinutes(1))) return;
            _releasedWhileMinimized = true;
            ReleasePictures(phone ? "In the background" : "Minimized for a minute");
        }

        private static DateTime _nextLoopErrorLog;
        private static int _loopErrorsSkipped;

        private static void Guarded(Action step)
        {
            try { step(); }
            catch (Exception ex)
            {
                // At most one log a second: a fault that repeats every frame must not fill the disk.
                if (DateTime.UtcNow < _nextLoopErrorLog) { _loopErrorsSkipped++; return; }
                _nextLoopErrorLog = DateTime.UtcNow.AddSeconds(1);
                if (_loopErrorsSkipped > 0) SaveError($"({_loopErrorsSkipped} more errors in the last second not logged)");
                _loopErrorsSkipped = 0;
                SaveException(ex);
            }
        }

        private static void LimitFrameRate()
        {
            long now = Stopwatch.GetTimestamp();

            if (_nextLimitedFrameTicks == 0 || _nextLimitedFrameTicks < now - LimitFPSTicks)
                _nextLimitedFrameTicks = now + LimitFPSTicks;

            while (true)
            {
                now = Stopwatch.GetTimestamp();
                long remainingTicks = _nextLimitedFrameTicks - now;

                if (remainingTicks <= 0)
                    break;

                int remainingMilliseconds = (int)(remainingTicks * 1000 / Stopwatch.Frequency);

                if (remainingMilliseconds > 1)
                    Thread.Sleep(remainingMilliseconds - 1);
                else
                    Thread.Sleep(0);
            }

            _nextLimitedFrameTicks += LimitFPSTicks;
        }

        private static void UpdateRealtime()
        {
            Now = Time.Now;
            DXControl.ActiveScene?.OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, MouseLocation.X, MouseLocation.Y, 0));

            if (Time.Now >= _FPSTime)
            {
                _FPSTime = Time.Now.AddSeconds(1);
                FPSCount = FPSCounter;
                FPSCounter = 0;
                DPSCount = DPSCounter;
                DPSCounter = 0;
                RenderingPipelineManager.MemoryClear();
            }

            Connection?.Process();

            string debugText = $"FPS: {FPSCount}";

            if (DXControl.MouseControl != null)
                debugText += $", Mouse Control: {DXControl.MouseControl.GetType().Name}";

            if (DXControl.FocusControl != null)
                debugText += $", Focus Control: {DXControl.FocusControl.GetType().Name}";

            debugText += $", Mouse: {CEnvir.MouseLocation}";

            if (GameScene.Game != null)
            {
                if (DXControl.MouseControl is MapControl)
                    debugText += $", Co Ords: {GameScene.Game.MapControl.MapLocation}";

                debugText += $", Objects: {GameScene.Game.MapControl.Objects.Count}";

                if (MapObject.MouseObject != null)
                    debugText += $", Mouse Object: {MapObject.MouseObject.Name}";
            }
            debugText += $", DPS: {DPSCount}";

            string connectionText = string.Empty;

            if (Connection != null)
            {
                const decimal KB = 1024;
                const decimal MB = KB * 1024;

                string sent, received;

                if (Connection.TotalBytesSent > MB)
                    sent = $"{Connection.TotalBytesSent / MB:#,##0.0}MB";
                else if (Connection.TotalBytesSent > KB)
                    sent = $"{Connection.TotalBytesSent / KB:#,##0}KB";
                else
                    sent = $"{Connection.TotalBytesSent:#,##0}B";

                if (Connection.TotalBytesReceived > MB)
                    received = $"{Connection.TotalBytesReceived / MB:#,##0.0}MB";
                else if (Connection.TotalBytesReceived > KB)
                    received = $"{Connection.TotalBytesReceived / KB:#,##0}KB";
                else
                    received = $"{Connection.TotalBytesReceived:#,##0}B";

                connectionText = $"Ping: {Connection.Ping}, Sent: {sent}, Received: {received}";
            }

            if (Config.FullScreen || Config.Borderless)
            {
                DXControl.DebugLabel.Text = debugText;
                DXControl.DebugLabel.IsVisible = Config.DebugLabel;
                DXControl.PingLabel.IsVisible = Config.DebugLabel;

                if (Connection != null)
                {
                    DXControl.PingLabel.Text = connectionText;
                    DXControl.PingLabel.Location = new Point(DXControl.DebugLabel.DisplayArea.Right + 5, DXControl.DebugLabel.DisplayArea.Y);
                }
            }
            else
            {
                Client.Platform.PlatformServices.Window.Title = Config.DebugLabel ? $"{Globals.ClientName} - {debugText} - {connectionText}" : Globals.ClientName;

                DXControl.PingLabel.Text = string.Empty;
                DXControl.DebugLabel.Text = string.Empty;

                DXControl.DebugLabel.Visible = false;
                DXControl.PingLabel.Visible = false;
            }

            if (DXControl.MouseControl != null && DXControl.ActiveScene != null)
            {
                DXControl.HintLabel.Text = Client.Platform.PlatformServices.Touch?.ShowsHint(DateTime.UtcNow) == false ? null : DXControl.MouseControl.Hint;

                var c = DXControl.MouseControl;
                Rectangle shown = c.ScreenArea; // where it really is (the 1.45 bar is drawn bigger than its layout)

                int x;
                int y;

                switch (DXControl.MouseControl.HintPosition)
                {
                    default:
                    case HintPosition.TopLeft:
                        x = shown.Left;
                        y = shown.Top - DXControl.HintLabel.Size.Height;
                        break;
                    case HintPosition.BottomLeft:
                        x = shown.Left;
                        y = shown.Bottom;
                        break;
                    case HintPosition.FixedY:
                        x = MouseLocation.X;
                        y = shown.Top - DXControl.HintLabel.Size.Height;
                        break;
                    case HintPosition.Fluid:
                        x = MouseLocation.X;
                        y = MouseLocation.Y + 17;
                        break;
                }

                Point location = new(x, y);

                if (location.X + DXControl.HintLabel.Size.Width > DXControl.SceneLayoutSize.Width)
                    location.X = DXControl.SceneLayoutSize.Width - DXControl.HintLabel.Size.Width - 1;

                if (location.Y + DXControl.HintLabel.Size.Height > DXControl.SceneLayoutSize.Height)
                    location.Y = DXControl.SceneLayoutSize.Height - DXControl.HintLabel.Size.Height - 1;

                if (location.X < 0) location.X = 0;
                if (location.Y < 0) location.Y = 0;

                DXControl.HintLabel.Location = location;
            }
            else
            {
                DXControl.HintLabel.Text = null;
            }
        }
        private static void UpdateSimulation()
        {
            long now = Stopwatch.GetTimestamp();

            if (_nextSimulationTicks == 0 || _nextSimulationTicks < now - SimulationStepTicks * 4)
                _nextSimulationTicks = now;

            if (now < _nextSimulationTicks) return;

            try { DXControl.ActiveScene?.Process(); }
            finally { _nextSimulationTicks += SimulationStepTicks; } // an error must not make the scene run every loop
        }
        private static void RenderGame()
        {
            if (Target.ClientSize.Width == 0 || Target.ClientSize.Height == 0 || Target.Minimized)
            {
                Thread.Sleep(Client.Platform.PlatformServices.Touch != null ? 20 : 1); // a phone in a pocket: save its battery
                return;
            }

            static void drawScene() => DXControl.ActiveScene?.Draw();

            if (RenderingPipelineManager.RenderFrame(drawScene))
                FPSCounter++;
        }

        public static void ReturnToLogin()
        {
            if (DXControl.ActiveScene is LoginScene) return; // handle ?

            DXControl.ActiveScene.Dispose();
            DXSoundManager.StopAllSounds();
            DXControl.ActiveScene = new LoginScene(Config.ExtendedLogin ? Config.GameSize : Config.IntroSceneSize);

            BlockList = new List<ClientBlockInfo>();
        }

        public static void LoadDatabase()
        {
            DatabaseLoadAttempted = true;
            Loaded = false;
            ClientSystemDatabaseVersion = null;
            ClientSystemDatabaseExists = false;

            Loading = true;
            ClientLog.Write("Loading the game data (Data/System.db)");
            Task.Run(() =>
            {
                try
                {
                    Session = new MirDB.Session(SessionMode.Users, Library.PathUtil.Native(@".\Data\")) { BackUp = false };

                    Session.Initialize(
                        Assembly.GetAssembly(typeof(ItemInfo)),
                        Assembly.GetAssembly(typeof(WindowSetting))
                    );

                    ClientSystemDatabaseVersion = Session.SystemDatabaseVersion;
                    ClientSystemDatabaseExists = Session.SystemDatabaseExists;

                    if (!ClientSystemDatabaseExists) { ClientLog.Write("Data/System.db is missing (Database: Missing)"); return; }

                    Globals.ItemInfoList = Session.GetCollection<ItemInfo>();
                    Globals.MagicInfoList = Session.GetCollection<MagicInfo>();
                    Globals.MapInfoList = Session.GetCollection<MapInfo>();
                    Globals.CurrencyInfoList = Session.GetCollection<CurrencyInfo>();
                    Globals.InstanceInfoList = Session.GetCollection<InstanceInfo>();
                    Globals.NPCPageList = Session.GetCollection<NPCPage>();
                    Globals.MonsterInfoList = Session.GetCollection<MonsterInfo>();
                    Globals.FishingInfoList = Session.GetCollection<FishingInfo>();
                    Globals.StoreInfoList = Session.GetCollection<StoreInfo>();
                    Globals.NPCInfoList = Session.GetCollection<NPCInfo>();
                    Globals.MovementInfoList = Session.GetCollection<MovementInfo>();
                    Globals.QuestInfoList = Session.GetCollection<QuestInfo>();
                    Globals.QuestTaskList = Session.GetCollection<QuestTask>();
                    Globals.CompanionInfoList = Session.GetCollection<CompanionInfo>();
                    Globals.CompanionLevelInfoList = Session.GetCollection<CompanionLevelInfo>();
                    Globals.DisciplineInfoList = Session.GetCollection<DisciplineInfo>();
                    Globals.FameInfoList = Session.GetCollection<FameInfo>();
                    Globals.BundleInfoList = Session.GetCollection<BundleInfo>();
                    Globals.LootBoxInfoList = Session.GetCollection<LootBoxInfo>();
                    Globals.HelpInfoList = Session.GetCollection<HelpInfo>();
                    Globals.MilestoneInfoList = Session.GetCollection<MilestoneInfo>();
                    Globals.MilestoneTaskInfoList = Session.GetCollection<MilestoneInfoTask>();
                    Globals.CraftingLevelInfoList = Session.GetCollection<CraftingLevelInfo>();
                    Globals.CraftingRecipeInfoList = Session.GetCollection<CraftingRecipeInfo>();

                    KeyBinds = Session.GetCollection<KeyBindInfo>();
                    WindowSettings = Session.GetCollection<WindowSetting>();
                    CastleInfoList = Session.GetCollection<CastleInfo>();

                    Globals.GoldInfo = Globals.CurrencyInfoList.Binding.First(x => x.Type == CurrencyType.Gold).DropItem;

                    ApplyGameText();

                    CheckKeyBinds();

                    // Decision 22: the saved size is the chosen one, the full-screen size is worked out again below.
                    if (!Config.WindowedGameSize.IsEmpty)
                    {
                        Config.GameSize = Config.WindowedGameSize;
                        Config.WindowedGameSize = Size.Empty;
                    }

                    IReadOnlyList<Size> supportedResolutions = RenderingPipelineManager.GetSupportedResolutions();

                    if (Client.Platform.PlatformServices.Touch != null) { } // a phone's size comes from its screen (below)
                    else if (supportedResolutions.Count > 0)
                    {
                        if (!supportedResolutions.Contains(Config.GameSize))
                        {
                            long configuredArea = (long)Config.GameSize.Width * Config.GameSize.Height;
                            Config.GameSize = supportedResolutions
                                .OrderBy(x => Math.Abs((long)x.Width * x.Height - configuredArea))
                                .ThenBy(x => Math.Abs(x.Width - Config.GameSize.Width) + Math.Abs(x.Height - Config.GameSize.Height))
                                .First();
                        }
                    }
                    else
                    {
                        // Handle the case where no valid resolutions are found.
                        // For example, set a default resolution.
                        Config.GameSize = new Size(1024, 768);  // Default resolution
                    }

                    ApplyFullScreenGameSize();
                    if (Client.Platform.PlatformServices.Touch != null) FollowPhoneUIScale(Config.GameSize);

                    Loaded = true;
                    ClientLog.Write($"Game data loaded: version {ClientSystemDatabaseVersion}, {Globals.ItemInfoList.Count} items, {Globals.MapInfoList.Count} maps");
                }
                catch (Exception ex)
                {
                    ClientLog.Write("Loading the game data failed: " + ex);
                    throw;
                }
                finally
                {
                    Loading = false;
                }
            });
        }

        /// <summary>
        /// P5-14: in Chinese, show the Chinese names of items, skills, monsters, NPCs, maps and quests. Only this
        /// read-only copy of the game data changes (the client never saves System.db), and it is loaded again each time.
        /// </summary>
        public static int ApplyGameText()
        {
            if (!GameText.Chinese) return 0;
            int changed = 0;
            void Set<T>(DBCollection<T> list, string table, Func<T, string> get, Action<T, string> set) where T : DBObject, new()
            {
                if (list == null) return;
                foreach (T ob in list.Binding)
                {
                    string name = GameText.ChineseName(table, get(ob));
                    if (name == null) continue;
                    set(ob, name);
                    changed++;
                }
            }
            // Descriptions first: they are looked up by their English text.
            Set(Globals.ItemInfoList, GameText.ItemDescriptions, x => x.Description, (x, v) => x.Description = v);
            Set(Globals.MagicInfoList, GameText.MagicDescriptions, x => x.Description, (x, v) => x.Description = v);
            Set(Globals.ItemInfoList, GameText.Items, x => x.ItemName, (x, v) => x.ItemName = v);
            Set(Globals.MagicInfoList, GameText.Magics, x => x.Name, (x, v) => x.Name = v);
            Set(Globals.MonsterInfoList, GameText.Monsters, x => x.MonsterName, (x, v) => x.MonsterName = v);
            Set(Globals.NPCInfoList, GameText.NPCs, x => x.NPCName, (x, v) => x.NPCName = v);
            Set(Globals.MapInfoList, GameText.Maps, x => x.Description, (x, v) => x.Description = v);
            Set(Globals.QuestInfoList, GameText.Quests, x => x.QuestName, (x, v) => x.QuestName = v);
            // NPC dialog pages and quest texts (their [buttons:N] and [PLAYERNAME]-style placeholders are kept in the table).
            Set(Globals.NPCPageList, GameText.NPCPages, x => x.Say, (x, v) => x.Say = v);
            Set(Globals.QuestInfoList, GameText.QuestTexts, x => x.AcceptText, (x, v) => x.AcceptText = v);
            Set(Globals.QuestInfoList, GameText.QuestTexts, x => x.ProgressText, (x, v) => x.ProgressText = v);
            Set(Globals.QuestInfoList, GameText.QuestTexts, x => x.CompletedText, (x, v) => x.CompletedText = v);
            Set(Globals.QuestInfoList, GameText.QuestTexts, x => x.ArchiveText, (x, v) => x.ArchiveText = v);
            return changed;
        }

        /// <summary>
        /// Decision 22 (P4-9): in full screen the game is laid out at a size shaped like the screen, so nothing is
        /// stretched out of shape; the chosen size is kept in Config.WindowedGameSize and comes back in a window.
        /// Called when full screen is switched (before the window is resized) and when the game size is chosen.
        /// Resizes the scene laid out at the game size; the caller applies the resolution when the window does not.
        /// </summary>
        public static void ApplyFullScreenGameSize()
        {
            Size size = Config.GameSize;

            if (Client.Platform.PlatformServices.Touch != null)
                size = Client.Platform.WindowScaling.PhoneGameSize(Client.Platform.PlatformServices.Window.ClientSize);
            else if (Config.FullScreen && Config.FullScreenMatchAspect)
            {
                Size chosen = Config.WindowedGameSize.IsEmpty ? Config.GameSize : Config.WindowedGameSize;
                // Full screen switches the display to the game size: the Silk pipelines size the game in logical pixels
                // (times the monitor scale), the older ones in pixels.
                bool logical = RenderingPipelineIds.SupportsEnhancedEffects(Config.RenderingPipeline ?? "");
                Size matched;
                try
                {
                    matched = Client.Platform.WindowScaling.MatchScreenAspect(chosen, RenderingPipelineManager.GetSelectedDesktopSize(),
                        RenderingPipelineManager.GetSelectedDisplayModes(), logical ? RenderingPipelineManager.GetSelectedMonitorScale() : 1F);
                }
                catch (Exception ex)
                {
                    SaveException(ex);
                    matched = chosen;
                }

                size = matched;
                Config.WindowedGameSize = matched == chosen ? Size.Empty : chosen;
            }
            else if (!Config.WindowedGameSize.IsEmpty)
            {
                size = Config.WindowedGameSize;
                Config.WindowedGameSize = Size.Empty;
            }

            if (size == Config.GameSize)
                return;

            Size previous = Config.GameSize;
            Config.GameSize = size;

            if (DXControl.ActiveScene != null && DXControl.ActiveScene.Size == previous && (DXControl.ActiveScene is GameScene || Config.ExtendedLogin))
                DXControl.ActiveScene.Size = size;
        }

        public static IEnumerable<KeyBindAction> GetKeyAction(Keys key)
        {
            if (!Loaded) yield break;

            switch (key)
            {
                case Keys.NumPad0:
                    key = Keys.D0;
                    break;
                case Keys.NumPad1:
                    key = Keys.D1;
                    break;
                case Keys.NumPad2:
                    key = Keys.D2;
                    break;
                case Keys.NumPad3:
                    key = Keys.D3;
                    break;
                case Keys.NumPad4:
                    key = Keys.D4;
                    break;
                case Keys.NumPad5:
                    key = Keys.D5;
                    break;
                case Keys.NumPad6:
                    key = Keys.D6;
                    break;
                case Keys.NumPad7:
                    key = Keys.D7;
                    break;
                case Keys.NumPad8:
                    key = Keys.D8;
                    break;
                case Keys.NumPad9:
                    key = Keys.D9;
                    break;
            }

            foreach (KeyBindInfo bind in KeyBinds.Binding)
            {
                if ((bind.Control1 == Ctrl && bind.Alt1 == Alt && bind.Shift1 == Shift && bind.Key1 == key) ||
                    (bind.Control2 == Ctrl && bind.Alt2 == Alt && bind.Shift2 == Shift && bind.Key2 == key))
                    yield return bind.Action;
            }
        }

        public static string GetKeyBindLabel(KeyBindAction action)
        {
            var bind = KeyBinds?.Binding?.FirstOrDefault(x => x.Action == action);

            if (bind == null)
            {
                return Keys.None.ToString();
            }

            string text = "";
            if (bind.Control1)
                text += "Ctrl + ";

            if (bind.Alt1)
                text += "Alt + ";

            if (bind.Shift1)
                text += "Shift + ";

            text += CEnvir.GetText(bind.Key1);

            if (bind.Key2 != Keys.None)
            {
                text += ", ";
                if (bind.Control2)
                    text += "Ctrl + ";

                if (bind.Alt2)
                    text += "Alt + ";

                if (bind.Shift2)
                    text += "Shift + ";

                text += CEnvir.GetText(bind.Key2);
            }

            return text;
        }

        public static void FillStorage(List<ClientUserItem> items, bool observer)
        {
            Storage = new ClientUserItem[1000];
            PartsStorage = new ClientUserItem[1000];

            if (!observer)
            {
                MainStorage = Storage;
                MainPartsStorage = PartsStorage;
            }

            foreach (ClientUserItem item in items)
                if (item.Slot >= 2000)
                    PartsStorage[item.Slot - Globals.PartsStorageOffset] = item;
                else
                    Storage[item.Slot] = item;
        }
        public static void Enqueue(Packet packet)
        {
            Connection?.Enqueue(packet);
        }

        public static void ResetKeyBinds()
        {
            for (int i = KeyBinds.Count - 1; i >= 0; i--)
                KeyBinds[i].Delete();

            CheckKeyBinds();
        }
        public static void CheckKeyBinds()
        {
            foreach (KeyBindAction action in Enum.GetValues(typeof(KeyBindAction)).Cast<KeyBindAction>())
            {
                switch (action)
                {
                    case KeyBindAction.None:
                        break;
                    default:
                        if (KeyBinds.Binding.Any(x => x.Action == action)) continue;

                        ResetKeyBind(action);
                        break;
                }
            }
        }

        public static void ResetKeyBind(KeyBindAction action)
        {
            KeyBindInfo bind = KeyBinds.CreateNewObject();
            bind.Action = action;

            switch (action)
            {
                case KeyBindAction.MenuWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.N;
                    break;
                case KeyBindAction.HelpWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.H;
                    break;
                case KeyBindAction.ConfigWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.O;
                    break;
                case KeyBindAction.CharacterWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Q;
                    break;
                case KeyBindAction.InventoryWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.W;
                    break;
                case KeyBindAction.MagicWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.E;
                    break;
                case KeyBindAction.MagicBarWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.E;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.RankingWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.R;
                    break;
                case KeyBindAction.GameStoreWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Y;
                    break;
                case KeyBindAction.DungeonFinderWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.D;
                    bind.Shift1 = true;
                    break;
                case KeyBindAction.CompanionWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.U;
                    break;
                case KeyBindAction.GroupWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.P;
                    break;
                case KeyBindAction.AutoPotionWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.A;
                    break;
                case KeyBindAction.StorageWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.S;
                    break;
                case KeyBindAction.BlockListWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.F;
                    break;
                case KeyBindAction.GuildWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.G;
                    break;
                case KeyBindAction.QuestLogWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.J;
                    break;
                case KeyBindAction.QuestTrackerWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.L;
                    break;
                case KeyBindAction.BeltWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Z;
                    break;
                case KeyBindAction.UNUSED:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.C;
                    break;
                case KeyBindAction.MapMiniWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.V;
                    break;
                case KeyBindAction.MapBigWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.B;
                    break;
                case KeyBindAction.MailBoxWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Oemcomma;
                    break;
                case KeyBindAction.MailSendWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.OemPeriod;
                    break;
                case KeyBindAction.ChatOptionsWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.O;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.ExitGameWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Q;
                    bind.Alt1 = true;
                    bind.Key2 = Keys.X;
                    bind.Alt2 = true;
                    break;
                case KeyBindAction.ChangeAttackMode:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.H;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.ChangePetMode:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.A;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.GroupAllowSwitch:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.P;
                    bind.Alt1 = true;
                    break;
                case KeyBindAction.GroupTarget:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.G;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.TradeRequest:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.T;
                    break;
                case KeyBindAction.TradeAllowSwitch:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.T;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.MountToggle:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.M;
                    break;
                case KeyBindAction.AutoRunToggle:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.D;
                    break;
                case KeyBindAction.ChangeChatMode:
                    bind.Category = "Functions";
                    bind.Key1 = Keys.K;
                    break;
                case KeyBindAction.ItemPickUp:
                    bind.Category = "Items";
                    bind.Key1 = Keys.Tab;
                    break;
                case KeyBindAction.PartnerTeleport:
                    bind.Category = "Items";
                    bind.Key1 = Keys.Z;
                    bind.Shift1 = true;
                    break;
                case KeyBindAction.ToggleItemLock:
                    bind.Category = "Items";
                    bind.Key1 = Keys.Scroll;
                    break;
                case KeyBindAction.UseBelt01:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D1;
                    bind.Key2 = Keys.D1;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt02:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D2;
                    bind.Key2 = Keys.D2;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt03:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D3;
                    bind.Key2 = Keys.D3;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt04:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D4;
                    bind.Key2 = Keys.D4;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt05:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D5;
                    bind.Key2 = Keys.D5;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt06:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D6;
                    bind.Key2 = Keys.D6;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt07:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D7;
                    bind.Key2 = Keys.D7;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt08:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D8;
                    bind.Key2 = Keys.D8;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt09:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D9;
                    bind.Key2 = Keys.D9;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.UseBelt10:
                    bind.Category = "Items";
                    bind.Key1 = Keys.D0;
                    bind.Key2 = Keys.D0;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellSet01:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F1;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellSet02:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F2;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellSet03:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F3;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellSet04:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F4;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.SpellUse01:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F1;
                    bind.Key2 = Keys.F1;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse02:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F2;
                    bind.Key2 = Keys.F2;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse03:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F3;
                    bind.Key2 = Keys.F3;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse04:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F4;
                    bind.Key2 = Keys.F4;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse05:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F5;
                    bind.Key2 = Keys.F5;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse06:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F6;
                    bind.Key2 = Keys.F6;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse07:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F7;
                    bind.Key2 = Keys.F7;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse08:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F8;
                    bind.Key2 = Keys.F8;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse09:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F9;
                    bind.Key2 = Keys.F9;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse10:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F10;
                    bind.Key2 = Keys.F10;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse11:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F11;
                    bind.Key2 = Keys.F11;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse12:
                    bind.Category = "Magic";
                    bind.Key1 = Keys.F12;
                    bind.Key2 = Keys.F12;
                    bind.Shift2 = true;
                    break;
                case KeyBindAction.SpellUse13:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse14:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse15:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse16:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse17:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse18:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse19:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse20:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse21:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse22:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse23:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.SpellUse24:
                    bind.Category = "Magic";
                    break;
                case KeyBindAction.FortuneWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.W;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.CurrencyWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.C;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.FilterDropWindow:
                    bind.Category = "Windows";
                    bind.Key1 = Keys.F;
                    bind.Control1 = true;
                    break;
                case KeyBindAction.AssistWindow: // P6-1 大补帖
                    bind.Category = "Windows";
                    bind.Key1 = Keys.Home;
                    break;
            }
        }

        public static float FontSize(float size)
        {
            return size - Config.FontSizeMod;
        }

        public static int ErrorCount;
        private static string LastError;
        public static void SaveError(string ex)
        {
            try
            {
                if (++ErrorCount > 20 || String.Compare(ex, LastError, StringComparison.OrdinalIgnoreCase) == 0) return;

                string LogPath = Library.PathUtil.Native(@".\Errors\");

                LastError = ex;
                ClientLog.Write("Error: " + ex);
                string state = $"State = {(Target == null ? "" : new System.Drawing.Rectangle(System.Drawing.Point.Empty, Target.ClientSize).ToString())}";

                if (!Directory.Exists(LogPath))
                    Directory.CreateDirectory(LogPath);

                File.AppendAllText($"{LogPath}{Now.Year}-{Now.Month}-{Now.Day}.txt", LastError + Environment.NewLine + state + Environment.NewLine);
            }
            catch
            { }
        }

        public static void SaveException(Exception ex)
        {
            SaveError(ex.ToString());
            if (Config.SentryEnabled) SentrySdk.CaptureException(ex);
        }

        public static void Unload()
        {
            CConnection con = Connection;

            Connection = null;

            con?.Disconnect();
        }
        public static KeyBindInfo GetKeyBind(KeyBindAction action)
        {
            return KeyBinds.Binding.FirstOrDefault(x => x.Action == action);
        }
        public static string GetText(Keys key)
        {
            switch (key)
            {
                case Keys.None:
                    return string.Empty;
                case Keys.Back:
                    return "Backspace";
                case Keys.Capital:
                    return "Cap Lock";
                case Keys.Scroll:
                    return "Scroll Lock";
                case Keys.NumLock:
                    return "Num Lock";
                case Keys.Prior:
                    return "Page Up";
                case Keys.Next:
                    return "Page Down";
                case Keys.Multiply:
                    return "Num Pad *";
                case Keys.Add:
                    return "Num Pad +";
                case Keys.Subtract:
                    return "Num Pad -";
                case Keys.Decimal:
                    return "Num Pad .";
                case Keys.Divide:
                    return "Num Pad /";
                case Keys.OemSemicolon:
                    return ";";
                case Keys.Oemplus:
                    return "=";
                case Keys.Oemcomma:
                    return ",";
                case Keys.OemMinus:
                    return "-";
                case Keys.OemPeriod:
                    return ".";
                case Keys.OemQuestion:
                    return "/";
                case Keys.Oemtilde:
                    return "'";
                case Keys.OemOpenBrackets:
                    return "[";
                case Keys.OemCloseBrackets:
                    return "]";
                case Keys.OemQuotes:
                    return "#";
                case Keys.Oem8:
                    return "`";
                case Keys.OemBackslash:
                    return "\\";
                case Keys.D1:
                    return "1";
                case Keys.D2:
                    return "2";
                case Keys.D3:
                    return "3";
                case Keys.D4:
                    return "4";
                case Keys.D5:
                    return "5";
                case Keys.D6:
                    return "6";
                case Keys.D7:
                    return "7";
                case Keys.D8:
                    return "8";
                case Keys.D9:
                    return "9";
                case Keys.D0:
                    return "0";
                default:
                    return key.ToString();
            }
        }

        public static bool IsCurrencyItem(ItemInfo info)
        {
            return Globals.CurrencyInfoList.Binding.FirstOrDefault(x => x.DropItem == info) != null;
        }

        public static int CurrencyImage(ItemInfo info, long count)
        {
            var currency = Globals.CurrencyInfoList.Binding.FirstOrDefault(x => x.DropItem == info);

            if (currency == null)
                return 0;

            var image = currency.Images.OrderByDescending(x => x.Amount).FirstOrDefault(x => x.Amount <= count);

            if (image != null)
                return image.Image;
            else
                return currency.DropItem.Image;
        }
    }
}
