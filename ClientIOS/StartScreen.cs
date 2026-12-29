using Client.Platform;
using CoreGraphics;
using Foundation;
using Library;
using System;
using System.Threading;
using System.Threading.Tasks;
using UIKit;

namespace Client.Phone
{
    /// <summary>
    /// Phase 10: the first screen, the phone's Launcher: the server's address, the update (the same patch files and updater as the
    /// desktop Launcher, from the server's patch/ios/ site) and the start button.
    /// </summary>
    public sealed class StartScreen : UIViewController
    {
        private readonly string _folder;
        private UITextField _server, _patch;
        private UILabel _state;
        private UIProgressView _bar;
        private UIButton _update, _start;
        private CancellationTokenSource _cancel;
        private bool _done;

        private StartScreen(string folder) => _folder = folder;

        /// <summary>Shows the screen and returns when the player starts the game.</summary>
        public static void Show(string folder)
        {
            // The game's files (gigabytes, downloadable again) must not go into the owner's iCloud backup.
            NSFileManager.SetSkipBackupAttribute(folder, true);

            // Testing in the simulator: `SIMCTL_CHILD_ZIRCON_AUTOPLAY=1 xcrun simctl launch ...` plays at once with the saved server
            // (a phone has no way to set it).
            if (Environment.GetEnvironmentVariable("ZIRCON_AUTOPLAY") == "1" && PhoneStart.HasData(folder)
                && PhoneStart.SaveServer(NSUserDefaults.StandardUserDefaults.StringForKey("server") ?? "", folder, Chinese))
                return;

            var screen = new StartScreen(folder);
            var window = new UIWindow(UIScreen.MainScreen.Bounds) { RootViewController = screen };
            foreach (UIScene scene in UIApplication.SharedApplication.ConnectedScenes)
                if (scene is UIWindowScene ws) { window.WindowScene = ws; break; }
            window.MakeKeyAndVisible();
            while (!screen._done)
                NSRunLoop.Current.RunUntil(NSRunLoopMode.Default, NSDate.FromTimeIntervalSinceNow(0.05));
            window.Hidden = true;
            window.Dispose();
        }

        private static bool Chinese => NSLocale.PreferredLanguages.Length > 0 && NSLocale.PreferredLanguages[0].StartsWith("zh");
        private static string T(string chinese, string english) => Chinese ? chinese : english;

        public override bool PrefersStatusBarHidden() => true;
        public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations() => UIInterfaceOrientationMask.Landscape;

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            View.BackgroundColor = UIColor.SystemBackground;
            var saved = NSUserDefaults.StandardUserDefaults;
            var column = new UIStackView { Axis = UILayoutConstraintAxis.Vertical, Spacing = 8, TranslatesAutoresizingMaskIntoConstraints = false };

            UITextField Field(string label, string value, string hint)
            {
                column.AddArrangedSubview(new UILabel { Text = label, Font = UIFont.PreferredSubheadline });
                var box = new UITextField
                {
                    Text = value, Placeholder = hint, BorderStyle = UITextBorderStyle.RoundedRect, KeyboardType = UIKeyboardType.Url,
                    AutocapitalizationType = UITextAutocapitalizationType.None, AutocorrectionType = UITextAutocorrectionType.No, ReturnKeyType = UIReturnKeyType.Done,
                };
                box.ShouldReturn = b => { b.ResignFirstResponder(); return true; };
                column.AddArrangedSubview(box);
                return box;
            }
            _server = Field(T("服务器地址（可带端口）", "Server address (port optional)"), saved.StringForKey("server") ?? "", "192.168.1.10:7000");
            _patch = Field(T("更新地址（空着就用服务器地址的 7100 端口）", "Update address (empty: the server's port 7100)"), saved.StringForKey("patch") ?? "", "http://192.168.1.10:7100/patch/");

            _update = UIButton.FromType(UIButtonType.System);
            _update.SetTitle(T("更新", "Update"), UIControlState.Normal);
            _start = UIButton.FromType(UIButtonType.System);
            _start.SetTitle(T("进入游戏", "Play"), UIControlState.Normal);
            var row = new UIStackView(new UIView[] { _update, _start }) { Axis = UILayoutConstraintAxis.Horizontal, Distribution = UIStackViewDistribution.FillEqually, Spacing = 16 };
            column.AddArrangedSubview(row);
            _bar = new UIProgressView(UIProgressViewStyle.Default);
            column.AddArrangedSubview(_bar);
            _state = new UILabel { Lines = 0, Text = PhoneStart.HasData(_folder) ? "" : T("第一次要先更新：下载约 4 GB，占用约 8 GB，请用 Wi-Fi。", "Update first: about 4 GB to download, 8 GB on the phone. Use Wi-Fi.") };
            column.AddArrangedSubview(_state);

            View.AddSubview(column);
            var safe = View.SafeAreaLayoutGuide;
            NSLayoutConstraint.ActivateConstraints(new[]
            {
                column.TopAnchor.ConstraintEqualTo(safe.TopAnchor, 12),
                column.LeadingAnchor.ConstraintEqualTo(safe.LeadingAnchor, 24),
                column.TrailingAnchor.ConstraintEqualTo(safe.TrailingAnchor, -24),
            });

            _update.TouchUpInside += async (o, e) =>
            {
                View.EndEditing(true);
                if (_cancel != null) { _cancel.Cancel(); return; }
                await Update();
            };
            _start.TouchUpInside += (o, e) =>
            {
                View.EndEditing(true);
                if (!PhoneStart.HasData(_folder)) { _state.Text = T("还没有游戏文件，请先更新。", "No game files yet: update first."); return; }
                if (!PhoneStart.SaveServer(_server.Text, _folder, Chinese)) { _state.Text = T("服务器地址不对。", "That server address is not valid."); return; }
                Remember();
                _done = true;
            };
        }

        private void Remember()
        {
            NSUserDefaults.StandardUserDefaults.SetString(_server.Text?.Trim() ?? "", "server");
            NSUserDefaults.StandardUserDefaults.SetString(_patch.Text?.Trim() ?? "", "patch");
        }

        private async Task Update()
        {
            string site = PhoneStart.PatchSite(_patch.Text, _server.Text, "ios");
            if (site == null) { _state.Text = T("先填对服务器地址或更新地址。", "Fill in a valid server or update address first."); return; }
            Remember();
            _cancel = new CancellationTokenSource();
            _start.Enabled = false;
            _update.SetTitle(T("停止", "Stop"), UIControlState.Normal);
            UIApplication.SharedApplication.IdleTimerDisabled = true; // a dark screen would stop the download
            try
            {
                var settings = NSUrlSessionConfiguration.DefaultSessionConfiguration;
                settings.TimeoutIntervalForRequest = 60; // no byte for a minute: that file failed (the default waits a day)
                using var web = new System.Net.Http.NSUrlSessionHandler(settings) { DisableCaching = true }; // an old copy would never match the list
                var updater = new PatchUpdater { ClientFolder = _folder, Host = site, Handler = web };
                DateTime shown = DateTime.MinValue;
                updater.Progress += p =>
                {
                    if (DateTime.UtcNow < shown) return;
                    shown = DateTime.UtcNow.AddMilliseconds(200);
                    BeginInvokeOnMainThread(() =>
                    {
                        if (p.Total > 0) _bar.Progress = (float)p.Done / p.Total;
                        _state.Text = p.Total > 0 ? $"{p.Status}  {p.Done / 1048576:N0} / {p.Total / 1048576:N0} MB" : p.Status;
                    });
                };
                CancellationToken token = _cancel.Token;
                PatchUpdateResult result = await Task.Run(() => updater.RunAsync(false, token));
                _state.Text = !result.Ok ? T("更新失败：", "Update failed: ") + result.Error
                    : result.Failed.Count > 0 ? T($"有 {result.Failed.Count} 个文件没下完，再点一次更新。", $"{result.Failed.Count} files failed: press Update again.")
                    : T($"已是最新（检查 {result.Checked} 个，更新 {result.Updated.Count} 个）。", $"Up to date ({result.Checked} checked, {result.Updated.Count} updated).");
                if (result.Ok && result.Failed.Count == 0) _bar.Progress = 1;
            }
            catch (OperationCanceledException) { _state.Text = T("已停止，下次接着下载。", "Stopped: the next update goes on from here."); }
            catch (Exception ex) { _state.Text = T("更新失败：", "Update failed: ") + ex.Message; }
            finally
            {
                _cancel.Dispose(); _cancel = null;
                _start.Enabled = true;
                _update.SetTitle(T("更新", "Update"), UIControlState.Normal);
                UIApplication.SharedApplication.IdleTimerDisabled = false;
            }
        }
    }
}
