using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Patcher
{
    /// <summary>
    /// Waits for the launcher to close, swaps in the new launcher file and starts it.
    /// P3-2: a plain WinForms window (was a DevExpress WaitForm); same arguments and steps.
    /// </summary>
    public sealed class PMain : Form
    {
        private readonly Label caption = new() { Text = "Please Wait", Dock = DockStyle.Top, Height = 26, Font = new Font("Microsoft Sans Serif", 12F), TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label description = new() { Text = "Loading ...", Dock = DockStyle.Top, Height = 20, TextAlign = ContentAlignment.MiddleLeft };
        private readonly ProgressBar progress = new() { Style = ProgressBarStyle.Marquee, Dock = DockStyle.Bottom, Height = 10 };

        public PMain()
        {
            Text = "Patcher";
            ClientSize = new Size(260, 78);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ControlBox = false;
            ShowInTaskbar = true;
            TopMost = true;
            Padding = new Padding(12, 8, 12, 10);
            Controls.Add(description);
            Controls.Add(caption);
            Controls.Add(progress);
            Load += PMain_Load;
        }

        public void SetDescription(string text) => description.Text = text;

        private async void PMain_Load(object sender, EventArgs e)
        {
            try
            {
                if (Program.Arguments.Length < 2)
                    throw new ArgumentException("Usage: Patcher <new launcher file> <launcher file>");

                string patchFrom = Program.Arguments[0];
                string patchTo = Program.Arguments[1];

                SetDescription("Waiting 5 seconds Launcher to close...");

                await Task.Delay(TimeSpan.FromSeconds(5));

                if (File.Exists(patchTo))
                    File.Delete(patchTo);

                SetDescription("Updating Launcher...");

                await Task.Delay(TimeSpan.FromSeconds(3));

                File.Move(patchFrom, patchTo);
                Process.Start(patchTo);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Update Failed.");
            }

            Close();
        }
    }
}
