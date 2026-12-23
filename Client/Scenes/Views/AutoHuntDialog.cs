using Client.Controls;
using Client.Envir;
using Client.UserModels;
using Library;
using System.Drawing;
using System.Linq;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

namespace Client.Scenes.Views
{
    /// <summary>
    /// Decision 18: auto-hunt run by the server. This window only sends the switch and the settings (C.ZZAutoHuntSet)
    /// and shows the state the server sends (S.ZZAutoHunt).
    /// </summary>
    public sealed class AutoHuntDialog : DXWindow
    {
        public override WindowType Type => WindowType.AutoHuntBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        private readonly DXLabel StateLabel;
        private readonly DXComboBox SkillBox;
        private readonly DXNumberBox RangeBox, StopHpBox;
        private readonly DXButton StartButton;
        private bool Active, Allowed;
        private MagicType SavedSkill;

        private DXLabel Text(string text, int x, int y, Color? colour = null) => new DXLabel
        {
            Parent = this, Outline = true, OutlineColour = Color.Black, IsControl = false,
            ForeColour = colour ?? Color.AntiqueWhite, Text = text, Location = new Point(x, y),
        };

        private DXNumberBox Number(int x, int y, long max) => new DXNumberBox
        {
            Parent = this, Location = new Point(x, y), Size = new Size(80, 20),
            ValueTextBox = { Size = new Size(40, 18) }, MaxValue = max, MinValue = 0, UpButton = { Location = new Point(63, 1) },
        };

        public AutoHuntDialog()
        {
            HasTitle = true;
            TitleLabel.Text = CEnvir.Language.AutoHuntTitle;
            SetClientSize(new Size(330, 210));

            StateLabel = Text("", 15, 45, Color.Orange);

            Text(CEnvir.Language.AutoHuntSkill, 15, 75);
            SkillBox = new DXComboBox { Parent = this, Location = new Point(110, 74), Size = new Size(200, DXComboBox.DefaultNormalHeight) };

            Text(CEnvir.Language.AutoHuntRange, 15, 103);
            RangeBox = Number(235, 101, 50);
            Text(CEnvir.Language.AutoHuntStopHp, 15, 128);
            StopHpBox = Number(235, 126, 90);
            StopHpBox.Value = 30;

            Text(CEnvir.Language.AutoHuntHint, 15, 155, Color.Gray);

            StartButton = new DXButton
            {
                Parent = this,
                Label = { Text = CEnvir.Language.AutoHuntStart },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(90, SmallButtonHeight),
            };
            StartButton.Location = new Point((Size.Width - StartButton.Size.Width) / 2, Size.Height - 30);
            StartButton.MouseClick += (o, e) => Send(!Active);

            VisibleChanged += (o, e) => { if (Visible) FillSkills(); };
            Paint();
        }

        /// <summary>The user's attack skills (the server refuses the ones that only switch a state).</summary>
        private void FillSkills()
        {
            foreach (DXControl item in SkillBox.ListBox.Controls.ToList()) if (item is DXListBoxItem) item.Dispose();
            new DXListBoxItem { Parent = SkillBox.ListBox, Label = { Text = CEnvir.Language.AutoHuntNoSkill }, Item = MagicType.None };
            if (GameScene.Game?.User != null)
                foreach (var magic in GameScene.Game.User.Magics.Keys.OrderBy(m => m.Name))
                    new DXListBoxItem { Parent = SkillBox.ListBox, Label = { Text = magic.Name }, Item = magic.Magic };
            SkillBox.ListBox.SelectItem(SavedSkill);
            if (SkillBox.SelectedItem == null) SkillBox.ListBox.SelectItem(MagicType.None);
        }

        private void Send(bool active) => CEnvir.Enqueue(new C.ZZAutoHuntSet
        {
            Active = active,
            Skill = SkillBox.SelectedItem is MagicType type ? type : MagicType.None,
            Range = (int)RangeBox.Value,
            StopHpPercent = (int)StopHpBox.Value,
        });

        public void Update(S.ZZAutoHunt p)
        {
            Active = p.Active;
            Allowed = p.Allowed;
            SavedSkill = p.Skill;
            RangeBox.Value = p.Range;
            StopHpBox.Value = p.StopHpPercent;
            if (Visible) FillSkills();
            Paint();
            if (!string.IsNullOrEmpty(p.Message) && GameScene.Game != null) GameScene.Game.ReceiveChat(p.Message, MessageType.System);
        }

        private void Paint()
        {
            StateLabel.Text = !Allowed ? CEnvir.Language.AutoHuntNotAllowed : Active ? CEnvir.Language.AutoHuntActive : "";
            StartButton.Label.Text = Active ? CEnvir.Language.AutoHuntStop : CEnvir.Language.AutoHuntStart;
            StartButton.Enabled = Allowed || Active;
        }
    }
}
