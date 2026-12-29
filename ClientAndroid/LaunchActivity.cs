using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using Client.Platform;
using Library;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Client.Phone
{
    /// <summary>
    /// Phase 10: the first screen, the phone's Launcher: the server's address, the update (the same patch files and updater as
    /// the desktop Launcher, from the server's patch/android/ site) and the start button.
    /// </summary>
    [Activity(Label = "Zircon", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop, ScreenOrientation = ScreenOrientation.SensorLandscape,
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard
            | ConfigChanges.UiMode | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.Density | ConfigChanges.Locale
            | ConfigChanges.LayoutDirection | ConfigChanges.FontScale | ConfigChanges.Navigation)]
    public class LaunchActivity : Activity
    {
        private const string Saved = "launcher";
        private EditText _server, _patch;
        private TextView _state;
        private ProgressBar _bar;
        private Button _update, _start;
        private CancellationTokenSource _cancel;
        private static Task _running;

        /// <summary>The app's folder on the phone's storage: settings, Data, Map and Sound (removed with the app).</summary>
        public static string UseDataFolder(Context context)
        {
            string folder = (context.GetExternalFilesDir(null) ?? context.FilesDir).AbsolutePath;
            ConfigReader.DataFolder = folder;
            Directory.SetCurrentDirectory(folder);
            return folder;
        }

        private static string T(string chinese, string english) =>
            Java.Util.Locale.Default?.Language == "zh" ? chinese : english;

        protected override void OnCreate(Bundle state)
        {
            base.OnCreate(state);
            RequestWindowFeature(WindowFeatures.NoTitle); // Android 15 on draws the page under a title bar
            string folder = UseDataFolder(this);
            var saved = GetSharedPreferences(Saved, FileCreationMode.Private);

            var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
            int pad = (int)(16 * Resources.DisplayMetrics.Density);
            page.SetPadding(pad * 2, pad, pad * 2, pad);

            EditText Field(string label, string value, string hint)
            {
                page.AddView(new TextView(this) { Text = label });
                var box = new EditText(this) { Text = value, Hint = hint };
                box.SetSingleLine(true);
                box.InputType = Android.Text.InputTypes.TextVariationUri | Android.Text.InputTypes.ClassText;
                page.AddView(box);
                return box;
            }
            _server = Field(T("服务器地址（可带端口）", "Server address (port optional)"), saved.GetString("server", ""), "192.168.1.10:7000");
            _patch = Field(T("更新地址（空着就用服务器地址的 7100 端口）", "Update address (empty: the server's port 7100)"), saved.GetString("patch", ""), "http://192.168.1.10:7100/patch/");

            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            _update = new Button(this) { Text = T("更新", "Update") };
            _start = new Button(this) { Text = T("进入游戏", "Play") };
            row.AddView(_update); row.AddView(_start);
            page.AddView(row);
            _bar = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 1000 };
            page.AddView(_bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            _state = new TextView(this) { Text = PhoneStart.HasData(folder) ? "" : T("第一次要先更新：下载约 3 GB，占用约 8 GB，请用 Wi-Fi。", "Update first: about 3 GB to download, 8 GB on the phone. Use Wi-Fi.") };
            page.AddView(_state);

            _update.Click += async (o, e) => { if (_cancel != null) { _cancel.Cancel(); return; } await Update(folder); };
            _start.Click += (o, e) =>
            {
                if (!PhoneStart.HasData(folder)) { _state.Text = T("还没有游戏文件，请先更新。", "No game files yet: update first."); return; }
                if (!PhoneStart.SaveServer(_server.Text, folder, Java.Util.Locale.Default?.Language == "zh")) { _state.Text = T("服务器地址不对。", "That server address is not valid."); return; }
                SaveAddresses();
                StartActivity(new Intent(this, typeof(GameActivity)));
            };
            var scroll = new ScrollView(this);
            scroll.SetFitsSystemWindows(true); // clear of the status bar and a notch
            scroll.AddView(page);
            SetContentView(scroll);
            if (state == null) OnNewIntent(Intent);
        }

        protected override void OnNewIntent(Intent intent)
        {
            base.OnNewIntent(intent);
            if (PackageUpdate.Answer(this, intent, out string error) && error != null)
                _state.Text = T("新版没有装上：", "The new version was not installed: ") + error;
        }

        /// <summary>Installs the app's new version when the update brought one: the server refuses the old one.</summary>
        private async Task InstallNewVersion(string folder)
        {
            string package = await Task.Run(() => PackageUpdate.Waiting(this, folder));
            if (package == null) return;
            _state.Text = T("游戏程序有新版：请在弹出的窗口里点安装，装好后重新打开。", "The game itself has a new version: press Install in the window that opens, then open the game again.");
            await Task.Run(() => PackageUpdate.Install(this, package));
        }

        protected override void OnResume()
        {
            base.OnResume();
            // The app's icon while a game runs: back to it (this page would change the settings and files it is using).
            if (GameActivity.Running) StartActivity(new Intent(this, typeof(GameActivity)));
        }

        protected override void OnPause()
        {
            SaveAddresses();
            base.OnPause();
        }

        protected override void OnDestroy()
        {
            _cancel?.Cancel();
            base.OnDestroy();
        }

        private void SaveAddresses() => GetSharedPreferences(Saved, FileCreationMode.Private).Edit()
            .PutString("server", _server.Text.Trim()).PutString("patch", _patch.Text.Trim()).Apply();

        private void ShowProgress(PatchProgress p)
        {
            if (p.Total > 0)
            {
                _bar.Progress = (int)(p.Done * _bar.Max / p.Total);
                _state.Text = $"{p.Status}  {p.Done / 1048576:N0} / {p.Total / 1048576:N0} MB";
            }
            else _state.Text = p.Status;
        }

        private async Task Update(string folder)
        {
            string site = PhoneStart.PatchSite(_patch.Text, _server.Text, "android");
            if (site == null) { _state.Text = T("先填对服务器地址或更新地址。", "Fill in a valid server or update address first."); return; }
            SaveAddresses();
            _cancel = new CancellationTokenSource();
            CancellationToken token = _cancel.Token;
            Window?.AddFlags(WindowManagerFlags.KeepScreenOn); // a dark screen stops the download
            _start.Enabled = false; _update.Text = T("停止", "Stop");
            try
            {
                try { if (_running != null) await _running; } catch { } // an earlier page's update must be off the files first
                var updater = new PatchUpdater { ClientFolder = folder, Host = site };
                DateTime shown = DateTime.MinValue;
                updater.Progress += p =>
                {
                    if (DateTime.UtcNow < shown) return;
                    shown = DateTime.UtcNow.AddMilliseconds(200);
                    RunOnUiThread(() => ShowProgress(p));
                };
                Task<PatchUpdateResult> run = Task.Run(() => updater.RunAsync(false, token));
                _running = run;
                PatchUpdateResult result = await run;
                _state.Text = !result.Ok ? T("更新失败：", "Update failed: ") + result.Error
                    : result.Failed.Count > 0 ? T($"有 {result.Failed.Count} 个文件没下完，再点一次更新。", $"{result.Failed.Count} files failed: press Update again.")
                    : T($"已是最新（检查 {result.Checked} 个，更新 {result.Updated.Count} 个）。", $"Up to date ({result.Checked} checked, {result.Updated.Count} updated).");
                if (result.Ok && result.Failed.Count == 0)
                {
                    _bar.Progress = _bar.Max;
                    await InstallNewVersion(folder);
                }
            }
            catch (System.OperationCanceledException) { _state.Text = T("已停止，下次接着下载。", "Stopped: the next update goes on from here."); }
            catch (Exception ex) { _state.Text = T("更新失败：", "Update failed: ") + ex.Message; }
            finally { Window?.ClearFlags(WindowManagerFlags.KeepScreenOn); _cancel.Dispose(); _cancel = null; _start.Enabled = true; _update.Text = T("更新", "Update"); }
        }
    }
}
