using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinSCP;

namespace PatchManager
{
    public partial class PMain : System.Windows.Forms.Form
    {
        public const string ClientFileName = "Zircon.exe";

        private PatchUploader Uploader = new PatchUploader();

        public PMain()
        {
            InitializeComponent();
        }

        #region Event Handlers
        private void PMain_Load(object sender, EventArgs e)
        {
            CleanClientButtonEdit.Text = Config.CleanClient;
            HostTextEdit.Text = Config.Host;
            UseLoginCheckEdit.Checked = Config.UseLogin;
            UsernameTextEdit.Text = Config.Username;
            PasswordTextEdit.Text = Config.Password;
            ProtocolDropDown.SelectedItem = Config.Protocol;
        }

        private void CleanClientButtonEdit_EditValueChanged(object sender, EventArgs e)
        {
            Config.CleanClient = CleanClientButtonEdit.Text;
        }

        private void HostTextEdit_EditValueChanged(object sender, EventArgs e)
        {
            Config.Host = HostTextEdit.Text;
        }

        private void UseLoginCheckEdit_CheckedChanged(object sender, EventArgs e)
        {
            Config.UseLogin = UseLoginCheckEdit.Checked;
        }

        private void UsernameTextEdit_EditValueChanged(object sender, EventArgs e)
        {
            Config.Username = UsernameTextEdit.Text;
        }

        private void PasswordTextEdit_EditValueChanged(object sender, EventArgs e)
        {
            Config.Password = PasswordTextEdit.Text;
        }

        private void ProtocolDropDown_SelectedIndexChanged(object sender, EventArgs e)
        {
            Config.Protocol = (string)ProtocolDropDown.SelectedItem;
        }

        private void UploadPatchButton_Click(object sender, EventArgs e)
        {
            CreatePatch();
        }
        #endregion

        private void InterfaceLock(bool enabled)
        {
            CleanClientButtonEdit.Enabled = enabled;
            HostTextEdit.Enabled = enabled;
            UseLoginCheckEdit.Enabled = enabled;
            UsernameTextEdit.Enabled = enabled;
            PasswordTextEdit.Enabled = enabled;
            UploadPatchButton.Enabled = enabled;
            ProtocolDropDown.Enabled = enabled;
        }


        private async void CreatePatch()
        {
            InterfaceLock(false);

            Uploader = new PatchUploader();
            Progress<string> progress = new Progress<string>(s => StatusLabel.Text = s);

            Task<bool> task = Task.Run(() => Uploader.Run(progress));

            while (!task.IsCompleted)
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
                CreateSizeLabel();
            }

            InterfaceLock(true);

            UploadSizeLabel.Text = "Complete.";
            UploadSpeedLabel.Text = "Complete.";
        }

        private void CreateSizeLabel()
        {
            const decimal KB = 1024;
            const decimal MB = KB * 1024;
            const decimal GB = MB * 1024;

            long progress = Uploader.TotalProgress;
            long TotalUpload = Uploader.TotalUpload, TotalProgressPercent = Uploader.TotalProgressPercent;

            StringBuilder text = new StringBuilder();

            if (progress > GB)
                text.Append($"{progress / GB:#,##0.0}GB");
            else if (progress > MB)
                text.Append($"{progress / MB:#,##0.0}MB");
            else if (progress > KB)
                text.Append($"{progress / KB:#,##0}KB");
            else
                text.Append($"{progress:#,##0}B");

            if (TotalUpload > GB)
                text.Append($" / {TotalUpload / GB:#,##0.0}GB");
            else if (TotalUpload > MB)
                text.Append($" / {TotalUpload / MB:#,##0.0}MB");
            else if (TotalUpload > KB)
                text.Append($" / {TotalUpload / KB:#,##0}KB");
            else
                text.Append($" / {TotalUpload:#,##0}B");

            UploadSizeLabel.Text = text.ToString();

            if (TotalUpload > 0)
                TotalProgressBar.Value = (int)Math.Max(0, Math.Min(100, TotalProgressPercent));

            long speed = Uploader.Speed;

            if (speed > GB)
                UploadSpeedLabel.Text = $"{speed / GB:#,##0.0}GBps";
            else if (speed > MB)
                UploadSpeedLabel.Text = $"{speed / MB:#,##0.0}MBps";
            else if (speed > KB)
                UploadSpeedLabel.Text = $"{speed / KB:#,##0}KBps";
            else
                UploadSpeedLabel.Text = $"{speed:#,##0}Bps";
        }
    }
}
