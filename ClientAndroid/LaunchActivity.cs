using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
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
    [Activity(Label = "Zircon", MainLauncher = true, Exported = true, ScreenOrientation = ScreenOrientation.SensorLandscape,
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard)]
    public class LaunchActivity : Activity
    {
        private const string Saved = "launcher";
        private EditText _server, _patch;
        private TextView _state;
        private ProgressBar _bar;
        private Button _update, _start;
        private CancellationTokenSource _cancel;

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
            _state = new TextView(this) { Text = HasData(folder) ? "" : T("第一次要先更新：下载约 4 GB，占用约 8 GB，请用 Wi-Fi。", "Update first: about 4 GB to download, 8 GB on the phone. Use Wi-Fi.") };
            page.AddView(_state);

            _update.Click += async (o, e) => { if (_cancel != null) { _cancel.Cancel(); return; } await Update(folder); };
            _start.Click += (o, e) =>
            {
                if (!HasData(folder)) { _state.Text = T("还没有游戏文件，请先更新。", "No game files yet: update first."); return; }
                if (!SaveAddresses(folder)) { _state.Text = T("服务器地址不对。", "That server address is not valid."); return; }
                StartActivity(new Intent(this, typeof(GameActivity)));
            };
            var scroll = new ScrollView(this);
            scroll.AddView(page);
            SetContentView(scroll);
        }

        private static bool HasData(string folder) => File.Exists(Path.Combine(folder, "Data", "System.db"));

        /// <summary>host or host:port (default 7000); false when it is neither.</summary>
        internal static bool ParseServer(string text, out string host, out int port)
        {
            host = (text ?? "").Trim(); port = 7000;
            int colon = host.LastIndexOf(':');
            if (colon > 0 && host.IndexOf(':') == colon)
            {
                if (!int.TryParse(host.AsSpan(colon + 1), out port) || port is < 1 or > 65535) return false;
                host = host.Substring(0, colon);
            }
            return host.Length > 0 && Uri.CheckHostName(host) != UriHostNameType.Unknown;
        }

        private bool SaveAddresses(string folder)
        {
            if (!ParseServer(_server.Text, out string host, out int port)) return false;
            GetSharedPreferences(Saved, FileCreationMode.Private).Edit()
                .PutString("server", _server.Text.Trim()).PutString("patch", _patch.Text.Trim()).Apply();
            // The game reads its server from Zircon.ini: the two lines are put in, the player's other settings stay.
            bool first = !File.Exists(Path.Combine(folder, "Zircon.ini"));
            ConfigReader.Load(typeof(Client.Envir.Config).Assembly);
            if (first) Client.Envir.Config.SoundInBackground = false; // no battle noise from a pocket
            if (first && Java.Util.Locale.Default?.Language == "zh") Client.Envir.Config.Language = "Chinese";
            Client.Envir.Config.UseNetworkConfig = true;
            Client.Envir.Config.IPAddress = host;
            Client.Envir.Config.Port = port;
            ConfigReader.Save(typeof(Client.Envir.Config).Assembly);
            return true;
        }

        private string PatchSite()
        {
            string site = _patch.Text.Trim();
            if (site.Length == 0) site = ParseServer(_server.Text, out string host, out _) ? $"http://{host}:7100/patch/" : null;
            if (site == null) return null;
            if (!site.EndsWith("/")) site += "/";
            return site.EndsWith("/android/") ? site : site + "android/";
        }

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
            string site = PatchSite();
            if (site == null) { _state.Text = T("先填服务器地址。", "Fill in the server address first."); return; }
            _cancel = new CancellationTokenSource();
            _start.Enabled = false; _update.Text = T("停止", "Stop");
            try
            {
                var updater = new PatchUpdater { ClientFolder = folder, Host = site };
                DateTime shown = DateTime.MinValue;
                updater.Progress += p =>
                {
                    if (DateTime.UtcNow < shown) return;
                    shown = DateTime.UtcNow.AddMilliseconds(200);
                    RunOnUiThread(() => ShowProgress(p));
                };
                PatchUpdateResult result = await Task.Run(() => updater.RunAsync(false, _cancel.Token));
                _state.Text = !result.Ok ? T("更新失败：", "Update failed: ") + result.Error
                    : result.Failed.Count > 0 ? T($"有 {result.Failed.Count} 个文件没下完，再点一次更新。", $"{result.Failed.Count} files failed: press Update again.")
                    : T($"已是最新（检查 {result.Checked} 个，更新 {result.Updated.Count} 个）。", $"Up to date ({result.Checked} checked, {result.Updated.Count} updated).");
                if (result.Ok && result.Failed.Count == 0) _bar.Progress = _bar.Max;
            }
            catch (System.OperationCanceledException) { _state.Text = T("已停止，下次接着下载。", "Stopped: the next update goes on from here."); }
            catch (Exception ex) { _state.Text = T("更新失败：", "Update failed: ") + ex.Message; }
            finally { _cancel.Dispose(); _cancel = null; _start.Enabled = true; _update.Text = T("更新", "Update"); }
        }
    }
}
