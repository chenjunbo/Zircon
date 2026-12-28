using System;
using System.Linq;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Library;

namespace Launcher
{
    /// <summary>The launcher window, laid out like the upstream LMain: header picture, status, download, speed, progress, buttons.</summary>
    public sealed class MainWindow : Window
    {
        // Made again when the language is changed (the window's words all come from Text).
        private TextBlock _status, _size, _speed;
        private ProgressBar _bar;
        private Button _start, _repair, _check;
        private DateTime _lastTime = DateTime.UtcNow;
        private long _lastDone;
        private bool _running;

        public MainWindow()
        {
            Width = 620; Height = 410; CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            try { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Launcher/Zircon.ico"))); } catch { }
            Build();
            _status.Text = Text.Idle; _size.Text = "–"; _speed.Text = "–";
            Opened += (_, _) => { if (Config.CheckOnStart) Update(false); };
        }

        /// <summary>The window's controls, in the language chosen; what they showed is kept.</summary>
        private void Build()
        {
            string status = _status?.Text, size = _size?.Text, speed = _speed?.Text;
            double done = _bar?.Value ?? 0;
            _status = new TextBlock(); _size = new TextBlock(); _speed = new TextBlock();
            _bar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 18, Value = done };
            _start = new Button { Content = Text.Start }; _repair = new Button { Content = Text.Repair }; _check = new Button { Content = Text.Check };
            _start.IsEnabled = _repair.IsEnabled = _check.IsEnabled = !_running;
            Title = Text.Title;

            var root = new DockPanel { Margin = new Thickness(0) };
            try
            {
                var header = new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://Launcher/Resources/PatchHeader.png"))), Stretch = Stretch.UniformToFill, Height = 170 };
                DockPanel.SetDock(header, Dock.Top);
                root.Children.Add(header);
            }
            catch { }

            var grid = new Grid { Margin = new Thickness(16, 12), ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,*,Auto") };
            void Row(int r, string label, TextBlock value)
            {
                var l = new TextBlock { Text = label, Margin = new Thickness(0, 2, 10, 2), Foreground = Brushes.Gray };
                Grid.SetRow(l, r); Grid.SetRow(value, r); Grid.SetColumn(value, 1);
                value.Margin = new Thickness(0, 2); value.TextTrimming = TextTrimming.CharacterEllipsis;
                grid.Children.Add(l); grid.Children.Add(value);
            }
            Row(0, Text.Status, _status);
            Row(1, Text.Download, _size);
            Row(2, Text.Speed, _speed);
            Grid.SetRow(_bar, 3); Grid.SetColumnSpan(_bar, 2); _bar.Margin = new Thickness(0, 8);
            grid.Children.Add(_bar);

            // P8-6: optional HD packs, applied (downloaded or removed) at the next update.
            var packs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            var hdUi = new CheckBox { Content = Text.HdInterface, IsChecked = Config.HdInterface };
            var hdWorld = new CheckBox { Content = Text.HdWorld, IsChecked = Config.HdWorld };
            hdUi.IsCheckedChanged += (_, _) => { Config.HdInterface = hdUi.IsChecked == true; _status.Text = Text.PacksChanged; };
            hdWorld.IsCheckedChanged += (_, _) => { Config.HdWorld = hdWorld.IsChecked == true; _status.Text = Text.PacksChanged; };
            packs.Children.Add(hdUi);
            packs.Children.Add(hdWorld);
            var packsLabel = new TextBlock { Text = Text.Packs, Margin = new Thickness(0, 6, 10, 2), Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(packsLabel, 4); Grid.SetRow(packs, 4); Grid.SetColumn(packs, 1);
            grid.Children.Add(packsLabel);
            grid.Children.Add(packs);

            // The language, for this window and the game alike (written into the game's settings too).
            var language = new ComboBox { ItemsSource = new[] { "中文", "English" }, SelectedIndex = Text.Zh ? 0 : 1, MinWidth = 96 };
            language.SelectionChanged += (_, _) =>
            {
                bool chinese = language.SelectedIndex == 0;
                if (chinese == Text.Zh) return;
                Text.Set(chinese);
                Config.Language = chinese ? GameLanguage.Chinese : GameLanguage.English;
                bool saved = GameLanguage.Write(Program.ClientFolder, Config.Language);
                LauncherLog.Write($"Language {Config.Language}{(saved ? "" : " (the game's settings not written)")}");
                Dispatcher.UIThread.Post(() => { Build(); _status.Text = saved ? Text.LanguageSaved : Text.LanguageNotSaved; });
            };
            var languageRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            languageRow.Children.Add(new TextBlock { Text = Text.Language, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center });
            languageRow.Children.Add(language);
            Grid.SetRow(languageRow, 6);
            grid.Children.Add(languageRow);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            if (!string.IsNullOrWhiteSpace(Config.PatchNotesUrl))
            {
                var notes = new Button { Content = Text.Notes, Background = Brushes.Transparent };
                notes.Click += (_, _) => Open(Config.PatchNotesUrl);
                buttons.Children.Add(notes);
            }
            buttons.Children.Add(_check);
            buttons.Children.Add(_repair);
            buttons.Children.Add(_start);
            Grid.SetRow(buttons, 6); Grid.SetColumnSpan(buttons, 2);
            grid.Children.Add(buttons);
            root.Children.Add(grid);
            Content = root;

            _status.Text = status; _size.Text = size; _speed.Text = speed;
            _start.Classes.Add("accent");
            _start.Click += (_, _) => StartGame();
            _repair.Click += (_, _) => Update(true);
            _check.Click += (_, _) => Update(false);
        }

        private async void Update(bool repair)
        {
            if (_running) return;
            _running = true;
            _start.IsEnabled = _repair.IsEnabled = _check.IsEnabled = false;
            _bar.Value = 0; _lastDone = 0; _lastTime = DateTime.UtcNow;
            var updater = Program.NewUpdater();
            updater.Progress += p => Dispatcher.UIThread.Post(() => Show(p));
            PatchUpdateResult r;
            try
            {
                r = await updater.RunAsync(repair);
                if (r.Ok) await Program.UpdatePacks(r, repair, p => Dispatcher.UIThread.Post(() => Show(p)));
            }
            catch (Exception ex) { r = new PatchUpdateResult { Ok = false, Error = ex.Message }; LauncherLog.Write("Update error: " + ex); }
            LauncherLog.Write(r.Ok ? $"Update: checked {r.Checked}, updated {r.Updated.Count}, removed {r.Removed.Count}{(r.RemovalSkipped != null ? " (" + r.RemovalSkipped + ")" : "")}, failed {r.Failed.Count}{(r.Failed.Count > 0 ? ": " + string.Join("; ", r.Failed.Take(5)) : "")}" : "Update failed: " + r.Error);
            _running = false;
            _start.IsEnabled = _repair.IsEnabled = _check.IsEnabled = true;
            if (!r.Ok) { _status.Text = Text.Status_(r.Error); return; }
            _bar.Value = 100;
            _status.Text = (r.Failed.Count > 0 ? Text.Failed(r.Failed.Count) : Text.Done)
                           + (r.PacksNotOffered.Count > 0 ? Text.PacksNotOffered(r.PacksNotOffered) : "");
            if (r.PacksNotOffered.Count > 0) LauncherLog.Write("Packs this server does not offer: " + string.Join(", ", r.PacksNotOffered));
            if (r.RestartNeeded)
            {
                _status.Text = Text.Restart;
                try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = Program.ClientFolder }); } catch { }
                Close();
            }
        }

        private void Show(PatchProgress p)
        {
            _status.Text = Text.Status_(p.Status);
            if (p.Total <= 0) return;
            _size.Text = $"{Ui.Bytes(p.Done)} / {Ui.Bytes(p.Total)}";
            _bar.Value = Math.Clamp(p.Done * 100.0 / p.Total, 0, 100);
            var now = DateTime.UtcNow;
            double seconds = (now - _lastTime).TotalSeconds;
            if (seconds >= 0.5)
            {
                _speed.Text = Ui.Bytes((long)((p.Done - _lastDone) / seconds)) + "/s";
                _lastDone = p.Done; _lastTime = now;
            }
        }

        private void StartGame()
        {
            string game = Program.GameFile();
            if (!File.Exists(game) && !Directory.Exists(game)) { _status.Text = Text.NoGame(game); return; }
            try
            {
                if (OperatingSystem.IsMacOS() && game.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) Process.Start("open", $"\"{game}\"");
                else Process.Start(new ProcessStartInfo(game) { UseShellExecute = false, WorkingDirectory = Program.ClientFolder });
                LauncherLog.Write("Game started: " + game);
                Close();
            }
            catch (Exception ex) { _status.Text = ex.Message; LauncherLog.Write("Game did not start: " + ex.Message); }
        }

        private static void Open(string url)
        {
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }

    static class Ui
    {
        public static string Bytes(long n) =>
            n >= 1L << 30 ? $"{n / (double)(1L << 30):0.0} GB" : n >= 1 << 20 ? $"{n / (double)(1 << 20):0.0} MB" : n >= 1 << 10 ? $"{n / 1024.0:0} KB" : $"{n} B";
    }
}
