using Client.Controls;
using Client.Envir;
using Client.UserModels;
using System.Drawing;
using S = Library.Network.ServerPackets;

namespace Client.Scenes.Views
{
    /// <summary>
    /// Decision 18: the auto-hunt window (opened from the drop filter window). P6-10: the same panel as the 大补帖 挂机 page.
    /// </summary>
    public sealed class AutoHuntDialog : DXWindow
    {
        public override WindowType Type => WindowType.AutoHuntBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        public readonly AutoHuntPanel Panel;

        public AutoHuntDialog()
        {
            HasTitle = true;
            TitleLabel.Text = CEnvir.Language.AutoHuntTitle;
            SetClientSize(new Size(AutoHuntPanel.PanelWidth, AutoHuntPanel.PanelHeight));
            Panel = new AutoHuntPanel { Parent = this, Location = new Point(ClientArea.X, ClientArea.Y) };
        }

        public void Update(S.ZZAutoHunt p) => Panel.Update(p);
    }
}
