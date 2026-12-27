using Client.Controls;
using Client.Envir;
using Library;
using System;
using System.Drawing;
using System.Linq;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

namespace Client.Scenes.Views
{
    /// <summary>
    /// Decision 18 + P6-10: the auto-hunt settings and the start button, shown both in the 大补帖 挂机 page and in the
    /// old auto-hunt window. It only sends the switch and the settings (C.ZZAutoHuntSet); the server does the hunting and
    /// answers with its state (S.ZZAutoHunt).
    /// </summary>
    public sealed class AutoHuntPanel : DXControl
    {
        public const int PanelWidth = 440, PanelHeight = 330;

        public readonly DXLabel StateLabel, TimeLabel;
        public readonly DXComboBox SkillBox;
        public readonly DXNumberBox RangeBox, StopHpBox, CenterXBox, CenterYBox, NoExpBox;
        public readonly DXCheckBox KeepDistanceBox, PickupBox;
        public readonly DXButton HereButton, StartButton;
        public bool Active { get; private set; }
        public bool Allowed { get; private set; }
        private MagicType SavedSkill;
        /// <summary>The panel's own controls (for the layout check).</summary>
        public System.Collections.Generic.IReadOnlyList<DXControl> Parts => Controls.ToList();
        private bool TimeLimited;
        private long TimeLeft;
        private DateTime TimeLeftAt;
        private DateTime NextTimeText;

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

        private DXCheckBox Option(string name, string hint, int x, int y)
        {
            DXCheckBox box = new DXCheckBox { Parent = this, Location = new Point(x, y), Hint = hint };
            DXLabel label = new DXLabel { Parent = this, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White, Text = name, Location = new Point(x + 17, y), Hint = hint };
            label.MouseClick += (o, e) => box.Checked = !box.Checked;
            return box;
        }

        public AutoHuntPanel()
        {
            Size = new Size(PanelWidth, PanelHeight);
            const int left = 12, box = 300;
            int y = 4;

            StateLabel = Text("", left, y, Color.Orange);
            y += 26;

            Text(CEnvir.Language.AutoHuntSkill, left, y + 1);
            SkillBox = new DXComboBox { Parent = this, Location = new Point(110, y), Size = new Size(200, DXComboBox.DefaultNormalHeight) };
            y += 28;

            Text(CEnvir.Language.AutoHuntRange, left, y + 2);
            RangeBox = Number(box, y, 50);
            y += 26;

            Text(Assist.Text("挂机地点 X / Y（都是 0 = 开始的位置；范围大于 0 才用）：", "Hunting spot X / Y (0: where you start; needs an area):"), left, y + 2);
            y += 22;
            Text("X", left + 16, y + 2);
            CenterXBox = Number(left + 32, y, 2000);
            Text("Y", left + 128, y + 2);
            CenterYBox = Number(left + 144, y, 2000);
            HereButton = new DXButton
            {
                Parent = this, Label = { Text = Assist.Text("用现在的位置", "Use where I am") },
                ButtonType = ButtonType.SmallButton, Size = new Size(96, DXWindow.SmallButtonHeight), Location = new Point(left + 240, y),
            };
            HereButton.MouseClick += (o, e) =>
            {
                if (GameScene.Game?.User == null) return;
                CenterXBox.Value = GameScene.Game.User.CurrentLocation.X;
                CenterYBox.Value = GameScene.Game.User.CurrentLocation.Y;
            };
            y += 28;

            Text(CEnvir.Language.AutoHuntStopHp, left, y + 2);
            StopHpBox = Number(box, y, 90);
            StopHpBox.Value = 30;
            y += 26;

            Text(Assist.Text("多少秒没经验就换地方（0 = 不换）：", "Move on after this many seconds without experience (0: never):"), left, y + 2);
            NoExpBox = Number(box, y, 3600);
            y += 28;

            KeepDistanceBox = Option(Assist.Text("远程：怪贴身时退一步再放技能（法师、道士）", "Ranged: step back from monsters next to you, then cast"),
                Assist.Text("要选了技能、蓝够时才退；退不开就照常打", "Only with a skill and enough mana; hits when it cannot step back"), left, y);
            y += 22;
            PickupBox = Option(Assist.Text("挂机时捡东西（按「拾取设置」里捡哪些）", "Pick up items while hunting (as the pickup settings say)"),
                Assist.Text("身边没有贴身的怪时走过去捡；捡不起来的（包满、太重、别人的）不再去", "Walks to items when no monster is next to you; skips ones it cannot pick up"), left, y);
            y += 26;

            TimeLabel = Text("", left, y, Color.LightGreen);
            y += 20;
            Text(CEnvir.Language.AutoHuntHint, left, y, Color.Gray);
            y += 16;
            Text(Assist.Text("没有限定范围时，没经验会用背包里的随机卷；限定了范围就在范围里换个地方。", "Without an area it uses a random scroll; with one it walks elsewhere in it."), left, y, Color.Gray);

            StartButton = new DXButton
            {
                Parent = this,
                Label = { Text = CEnvir.Language.AutoHuntStart },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(90, DXWindow.SmallButtonHeight),
            };
            StartButton.Location = new Point((PanelWidth - StartButton.Size.Width) / 2, PanelHeight - StartButton.Size.Height - 4);
            StartButton.MouseClick += (o, e) => Send(!Active);

            VisibleChanged += (o, e) => { if (IsVisible) FillSkills(); };
            Paint();
        }

        /// <summary>The user's skills (the server refuses the ones that only switch a state).</summary>
        public void FillSkills()
        {
            foreach (DXControl item in SkillBox.ListBox.Controls.ToList()) if (item is DXListBoxItem) item.Dispose();
            new DXListBoxItem { Parent = SkillBox.ListBox, Label = { Text = CEnvir.Language.AutoHuntNoSkill }, Item = MagicType.None };
            if (GameScene.Game?.User != null)
                foreach (var magic in GameScene.Game.User.Magics.Keys.OrderBy(m => m.Name))
                    new DXListBoxItem { Parent = SkillBox.ListBox, Label = { Text = magic.Name }, Item = magic.Magic };
            SkillBox.ListBox.SelectItem(SavedSkill);
            if (SkillBox.SelectedItem == null) SkillBox.ListBox.SelectItem(MagicType.None);
        }

        public C.ZZAutoHuntSet Settings(bool active) => new C.ZZAutoHuntSet
        {
            Active = active,
            Skill = SkillBox.SelectedItem is MagicType type ? type : MagicType.None,
            Range = (int)RangeBox.Value,
            StopHpPercent = (int)StopHpBox.Value,
            CenterX = (int)CenterXBox.Value,
            CenterY = (int)CenterYBox.Value,
            NoExpSeconds = (int)NoExpBox.Value,
            KeepDistance = KeepDistanceBox.Checked,
            Pickup = PickupBox.Checked,
        };

        private void Send(bool active) => CEnvir.Enqueue(Settings(active));

        public void Update(S.ZZAutoHunt p)
        {
            Active = p.Active;
            Allowed = p.Allowed;
            SavedSkill = p.Skill;
            RangeBox.Value = p.Range;
            StopHpBox.Value = p.StopHpPercent;
            CenterXBox.Value = p.CenterX;
            CenterYBox.Value = p.CenterY;
            NoExpBox.Value = p.NoExpSeconds;
            KeepDistanceBox.Checked = p.KeepDistance;
            PickupBox.Checked = p.Pickup;
            TimeLimited = p.TimeLimited;
            TimeLeft = p.TimeLeft;
            TimeLeftAt = CEnvir.Now;
            if (IsVisible) FillSkills();
            Paint();
        }

        /// <summary>Hunting time left now: counts down while hunting, from what the server last sent.</summary>
        public long SecondsLeft => Math.Max(0, TimeLeft - (Active ? (long)(CEnvir.Now - TimeLeftAt).TotalSeconds : 0));

        public static string TimeText(long seconds) =>
            seconds >= 3600 ? Assist.Text($"{seconds / 3600} 小时 {seconds % 3600 / 60} 分", $"{seconds / 3600} h {seconds % 3600 / 60} min")
            : seconds >= 60 ? Assist.Text($"{seconds / 60} 分 {seconds % 60} 秒", $"{seconds / 60} min {seconds % 60} s")
            : Assist.Text($"{seconds} 秒", $"{seconds} s");

        public override void Process()
        {
            base.Process();
            if (!IsVisible || CEnvir.Now < NextTimeText) return;
            NextTimeText = CEnvir.Now.AddSeconds(1);
            TimeLabel.Text = TimeLimited ? Assist.Text("剩余挂机时间：", "Hunting time left: ") + TimeText(SecondsLeft) : Assist.Text("这个服务器挂机不限时。", "Hunting time is not limited here.");
        }

        private void Paint()
        {
            StateLabel.Text = !Allowed ? CEnvir.Language.AutoHuntNotAllowed : Active ? CEnvir.Language.AutoHuntActive : "";
            StartButton.Label.Text = Active ? CEnvir.Language.AutoHuntStop : CEnvir.Language.AutoHuntStart;
            StartButton.Enabled = Allowed || Active;
            NextTimeText = DateTime.MinValue;
        }
    }
}
