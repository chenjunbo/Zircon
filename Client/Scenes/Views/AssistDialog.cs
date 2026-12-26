using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using System;
using System.Collections.Generic;
using System.Drawing;
using C = Library.Network.ClientPackets;

namespace Client.Scenes.Views
{
    /// <summary>
    /// P6-1 大补帖 (built-in assist), opened with Home or from the game menu. Settings are kept per server and character
    /// (<see cref="Assist"/>); the server decides which groups may be used (S.ZZZZAssistRules).
    /// </summary>
    public sealed class AssistDialog : DXWindow
    {
        public override WindowType Type => WindowType.AssistBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        private const int Width = 420, Height = 400;

        private readonly DXTabControl Tabs;
        private readonly DXTab CommonTab, ProtectTab;
        private DXLabel ProtectOffLabel;
        private DXNumberBox TownBox, RandomBox;
        private DXLabel CommonOffLabel;
        private readonly List<(DXCheckBox Box, Func<AssistSettings, bool> Get)> CommonBoxes = new();
        private bool Updating;

        public AssistDialog()
        {
            HasTitle = true;
            TitleLabel.Text = Assist.Text("大补帖", "Assist");
            SetClientSize(new Size(Width, Height));

            Tabs = new DXTabControl
            {
                Parent = this,
                Location = new Point(ClientArea.X, ClientArea.Y),
                Size = ClientArea.Size,
                MarginLeft = 10,
            };

            CommonTab = NewTab(Assist.Text("常用", "Common"));
            BuildCommon();
            ProtectTab = NewTab(Assist.Text("保护", "Protection"));
            BuildProtect();

            Assist.Changed += Refresh;
            Refresh();
        }

        private DXTab NewTab(string title) => new DXTab
        {
            Parent = Tabs,
            BackColour = Color.Empty,
            Border = false,
            Location = new Point(0, 24),
            Size = new Size(ClientArea.Width, ClientArea.Height - 24),
            TabButton = { Label = { Text = title } },
        };

        private static DXLabel Text(DXControl parent, string text, int x, int y, Color? colour = null) => new DXLabel
        {
            Parent = parent, Outline = true, OutlineColour = Color.Black, IsControl = false,
            ForeColour = colour ?? Color.AntiqueWhite, Text = text, Location = new Point(x, y),
        };

        private static DXLabel Heading(DXControl parent, string text, int y) => Text(parent, text, 12, y, Color.Goldenrod);

        /// <summary>A check box with its name to the right; clicking the name ticks it too.</summary>
        private DXCheckBox Option(DXControl parent, int x, int y, string name, string hint,
            Func<AssistSettings, bool> get, Action<AssistSettings, bool> set, Action after = null)
        {
            DXCheckBox box = new DXCheckBox { Parent = parent, Location = new Point(x, y), Hint = hint };
            DXLabel label = new DXLabel
            {
                Parent = parent, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White,
                Text = name, Location = new Point(x + 17, y), Hint = hint,
            };
            label.MouseClick += (o, e) => { if (!box.ReadOnly) box.Checked = !box.Checked; };
            box.CheckedChanged += (o, e) =>
            {
                if (Updating) return;
                Assist.Set(s => set(s, box.Checked));
                after?.Invoke();
            };
            CommonBoxes.Add((box, get));
            return box;
        }

        private void BuildCommon()
        {
            DXTab tab = CommonTab;
            const int left = 16, right = 216;
            int y = 8;

            Heading(tab, Assist.Text("显示", "Display"), y);
            y += 20;
            Option(tab, left, y, Assist.Text("数字显血", "Health numbers"),
                Assist.Text("在怪物、自己和队友的血条上显示 当前/最大 生命", "Shows current/maximum health over monster, own and party health bars"),
                s => s.HealthNumbers, (s, v) => s.HealthNumbers = v);
            Option(tab, right, y, Assist.Text("怪物血条常显", "Monster bars always"),
                Assist.Text("视野里的怪物一直显示血条（原来只在打到或选中时显示）", "Monsters in view always show their health bar (normally only after a hit)"),
                s => s.MonsterBarsAlways, (s, v) => s.MonsterBarsAlways = v);
            y += 22;
            Option(tab, left, y, Assist.Text("Buff 剩余时间", "Buff time left"),
                Assist.Text("在 Buff 图标下面显示还剩多久", "Shows the time left under each buff icon"),
                s => s.BuffTimes, (s, v) => s.BuffTimes = v);
            Option(tab, right, y, Assist.Text("免蜡烛（白天模式）", "Always daylight"),
                Assist.Text("夜晚和暗的地图也像白天一样亮（黑暗中毒时照样变黑）", "Night and dark maps look like day (the darkness poison still works)"),
                s => s.Bright, (s, v) => s.Bright = v);
            y += 22;
            Option(tab, left, y, Assist.Text("屏蔽伙伴说话", "Hide companion chatter"),
                Assist.Text("不显示伙伴（自己和别人的）头顶和聊天框里的闲话", "Hides what companions (yours and others') say, over their heads and in the chat box"),
                s => s.HideCompanionChat, (s, v) => s.HideCompanionChat = v);
            y += 30;

            Heading(tab, Assist.Text("提醒", "Alerts"), y);
            y += 20;
            Option(tab, left, y, Assist.Text("Boss 提醒", "Boss alert"),
                Assist.Text("Boss 进入视野时在聊天框提示名字和坐标", "Tells you in the chat box when a boss comes into view, with where it is"),
                s => s.BossAlert, (s, v) => s.BossAlert = v);
            Option(tab, right, y, Assist.Text("好东西掉落提醒", "Good drop alert"),
                Assist.Text("附近地上出现高级或稀世物品时在聊天框提示", "Tells you when a superior or elite item lies nearby"),
                s => s.GoodDropAlert, (s, v) => s.GoodDropAlert = v);
            y += 30;

            Heading(tab, Assist.Text("操作", "Movement"), y);
            y += 20;
            Option(tab, left, y, Assist.Text("免助跑", "Run at once"),
                Assist.Text("按住右键直接跑，不用先走一步", "Holding the right button runs at once, without the first walking step"),
                s => s.NoRunUp, (s, v) => s.NoRunUp = v);
            y += 30;

            CommonOffLabel = Text(tab, Assist.Text("这台服务器没有开放大补帖的常用功能。", "This server has turned the assist's common options off."), left, y, Color.Orange);

            DXButton settings = new DXButton
            {
                Parent = tab,
                Label = { Text = Assist.Text("画面与按键设置", "Graphics and keys") },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(120, SmallButtonHeight),
                Location = new Point(left, tab.Size.Height - 34),
                Hint = Assist.Text("打开游戏设置：分辨率、全屏、界面缩放、帧率、按键", "Opens the game settings: resolution, full screen, scale, frame rate, keys"),
            };
            settings.MouseClick += (o, e) => GameScene.Game.ConfigBox.Visible = true;

            DXButton logout = new DXButton
            {
                Parent = tab,
                Label = { Text = Assist.Text("小退（回到选人）", "Back to characters") },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(130, SmallButtonHeight),
                Hint = Assist.Text("马上回到选择角色（战斗中 10 秒内不行）", "Goes back to the character list at once (not within 10 seconds of a fight)"),
            };
            logout.Location = new Point(tab.Size.Width - logout.Size.Width - left, tab.Size.Height - 34);
            logout.MouseClick += (o, e) => QuickLogout();
        }

        private DXNumberBox Percent(DXControl parent, int x, int y, Func<AssistSettings, int> get, Action<AssistSettings, int> set)
        {
            DXNumberBox box = new DXNumberBox
            {
                Parent = parent, Location = new Point(x, y), Size = new Size(80, 20),
                ValueTextBox = { Size = new Size(40, 18) }, MaxValue = 90, MinValue = 0, UpButton = { Location = new Point(63, 1) },
            };
            box.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || get(Assist.Settings) == (int)box.Value) return;
                Assist.Set(s => set(s, (int)box.Value));
            };
            return box;
        }

        private void BuildProtect()
        {
            DXTab tab = ProtectTab;
            const int left = 16;
            int y = 8;

            Heading(tab, Assist.Text("血量低时", "When health is low"), y);
            y += 24;
            Text(tab, Assist.Text("生命低于 % 时用回城卷", "Town teleport below health %"), left, y + 2);
            TownBox = Percent(tab, 250, y, s => s.TownHpPercent, (s, v) => s.TownHpPercent = v);
            y += 26;
            Text(tab, Assist.Text("生命低于 % 时用随机卷", "Random teleport below health %"), left, y + 2);
            RandomBox = Percent(tab, 250, y, s => s.RandomHpPercent, (s, v) => s.RandomHpPercent = v);
            y += 28;
            Text(tab, Assist.Text("0 = 不用。先用回城卷，地图不让回城或没有回城卷再用随机卷；", "0 = off. Town scroll first, random if the map or bag"), left, y, Color.Gray);
            y += 16;
            Text(tab, Assist.Text("随机后血没再掉就不再随机；死亡、安全区、和 NPC 对话时不用。", "does not allow it. Random again only after more damage."), left, y, Color.Gray);
            y += 16;
            Text(tab, Assist.Text("战斗中不能小退（服务器规定 10 秒），所以这里不做自动小退。", "No automatic logout: refused within 10 s of a fight."), left, y, Color.Gray);
            y += 30;

            Heading(tab, Assist.Text("喝药", "Potions"), y);
            y += 22;
            Text(tab, Assist.Text("自动喝药由服务器执行，在原来的自动喝药窗口里设置：", "The server drinks potions; set them here:"), left, y);
            y += 22;
            DXButton potions = new DXButton
            {
                Parent = tab,
                Label = { Text = Assist.Text("自动喝药设置", "Auto potions") },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(110, SmallButtonHeight),
                Location = new Point(left, y),
            };
            potions.MouseClick += (o, e) => GameScene.Game.AutoPotionBox.Visible = true;
            y += 34;

            ProtectOffLabel = Text(tab, Assist.Text("这台服务器没有开放大补帖的保护功能。", "This server has turned the assist's protection off."), left, y, Color.Orange);
        }

        /// <summary>The same as the exit window's "to character select", without the window.</summary>
        public static void QuickLogout()
        {
            if (GameScene.Game == null || MapObject.User == null) return;
            if (CEnvir.Now < MapObject.User.CombatTime.AddSeconds(10) && !GameScene.Game.Observer)
            {
                GameScene.Game.ReceiveChat(CEnvir.Language.LogoutInCombat, MessageType.System);
                return;
            }
            CEnvir.Enqueue(new C.Logout());
        }

        /// <summary>Shows the saved settings and what the server allows.</summary>
        private void Refresh()
        {
            if (IsDisposed) return;
            Updating = true;
            try
            {
                bool allowed = Assist.Rules.Display;
                foreach (var (box, get) in CommonBoxes)
                {
                    box.Checked = get(Assist.Settings);
                    box.ReadOnly = !allowed;
                }
                CommonOffLabel.Visible = !allowed;

                bool protect = Assist.Rules.Protect;
                TownBox.Value = Math.Clamp(Assist.Settings.TownHpPercent, 0, 90);
                RandomBox.Value = Math.Clamp(Assist.Settings.RandomHpPercent, 0, 90);
                TownBox.Enabled = RandomBox.Enabled = protect;
                ProtectOffLabel.Visible = !protect;
            }
            finally
            {
                Updating = false;
            }
            RefreshScreen();
        }

        /// <summary>Light and buff icons follow the settings at once (only once the character is in the game).</summary>
        public static void RefreshScreen()
        {
            if (GameScene.Game == null || MapObject.User == null) return;
            if (GameScene.Game.MapControl?.MapInfo != null) GameScene.Game.MapControl.LLayer?.UpdateLights();
            GameScene.Game.BuffBox?.BuffsChanged();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Assist.Changed -= Refresh;
            base.Dispose(disposing);
        }
    }
}
