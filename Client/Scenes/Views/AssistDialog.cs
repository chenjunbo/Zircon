using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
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
        private readonly DXTab CommonTab, ProtectTab, ClassTab, ChatTab;
        private DXCheckBox SoundBox, ReplyBox, ShoutBox;
        private DXTextBox ReplyTextBox, ShoutTextBox;
        private DXNumberBox ShoutSecondsBox;
        private DXLabel ChatOffLabel, StatsLabel;
        private DateTime NextStats;
        private DXControl SkillList;
        private readonly Dictionary<MagicType, DXCheckBox> SkillBoxes = new();
        private string SkillListKey, TimedListKey;
        private DXLabel ClassOffLabel;
        private DXCheckBox AmuletBox, PoisonBox;
        private DXComboBox TimedBox;
        private DXNumberBox TimedSecondsBox;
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
            ClassTab = NewTab(Assist.Text("职业", "Class"));
            BuildClass();
            ChatTab = NewTab(Assist.Text("聊天统计", "Chat & stats"));
            BuildChat();
            VisibleChanged += (o, e) => { if (Visible) Refresh(); else Assist.Flush(); };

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

        private void BuildClass()
        {
            DXTab tab = ClassTab;
            const int left = 16;
            Heading(tab, Assist.Text("自动技能（只列出已学会的）", "Automatic skills (learnt ones only)"), 8);
            SkillList = new DXControl { Parent = tab, Location = new Point(left, 28), Size = new Size(tab.Size.Width - 2 * left, 110), PassThrough = true };

            int y = 144;
            Heading(tab, Assist.Text("护身符和毒药", "Amulets and poison"), y);
            y += 20;
            AmuletBox = SimpleOption(tab, left, y, Assist.Text("护身符用完自动换上", "Equip an amulet when it runs out"), (s, v) => s.AutoAmulet = v);
            y += 22;
            PoisonBox = SimpleOption(tab, left, y, Assist.Text("毒药用完自动换上（优先同一种）", "Equip poison when it runs out (same kind first)"), (s, v) => s.AutoPoison = v);
            y += 30;

            Heading(tab, Assist.Text("定时技能", "Timed skill"), y);
            y += 22;
            TimedBox = new DXComboBox { Parent = tab, Location = new Point(left, y), Size = new Size(200, DXComboBox.DefaultNormalHeight) };
            TimedBox.SelectedItemChanged += (o, e) =>
            {
                if (Updating) return;
                MagicType type = TimedBox.SelectedItem is MagicType m ? m : MagicType.None;
                if (Assist.Settings.TimedSkill != type) Assist.Set(s => s.TimedSkill = type);
            };
            Text(tab, Assist.Text("每隔（秒）", "every (s)"), left + 215, y + 1);
            TimedSecondsBox = new DXNumberBox
            {
                Parent = tab, Location = new Point(left + 290, y), Size = new Size(80, 20),
                ValueTextBox = { Size = new Size(40, 18) }, MaxValue = 3600, MinValue = 1, UpButton = { Location = new Point(63, 1) },
            };
            TimedSecondsBox.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || Assist.Settings.TimedSeconds == (int)TimedSecondsBox.Value) return;
                Assist.Set(s => s.TimedSeconds = (int)TimedSecondsBox.Value);
            };
            y += 26;
            Text(tab, Assist.Text("像自己按键一样放（法力、冷却等照旧）；buff 等你停手再放；", "Cast as their keys would; buffs wait until you stop;"), left, y, Color.Gray);
            y += 16;
            Text(tab, Assist.Text("烈火类一次蓄一个，要选中旁边的怪；定时技能只能选对自己放的。", "one weapon skill at a time, with a monster next to you."), left, y, Color.Gray);
            y += 24;
            ClassOffLabel = Text(tab, Assist.Text("这台服务器没有开放大补帖的职业辅助。", "This server has turned the assist's class help off."), left, y, Color.Orange);
        }

        private DXTextBox Line(DXControl parent, int x, int y, int width, Action<AssistSettings, string> set)
        {
            DXTextBox box = new DXTextBox { Parent = parent, Border = true, BorderColour = Constants.PrimaryColour, Location = new Point(x, y), Size = new Size(width, 18) };
            box.TextBox.MaxLength = 80;
            box.InputTextChanged += (o, e) => { if (!Updating) Assist.SetQuietly(s => set(s, box.TextBox.Text)); };
            return box;
        }

        private void BuildChat()
        {
            DXTab tab = ChatTab;
            const int left = 16;
            int y = 8;
            Heading(tab, Assist.Text("私聊", "Whispers"), y);
            y += 20;
            SoundBox = SimpleOption(tab, left, y, Assist.Text("来私聊时响一声", "A sound when a whisper comes in"), (s, v) => s.WhisperSound = v);
            y += 22;
            ReplyBox = SimpleOption(tab, left, y, Assist.Text("自动回复（同一个人 5 分钟一次）：", "Answer automatically (once per person per 5 min):"), (s, v) => s.AutoReply = v);
            y += 20;
            ReplyTextBox = Line(tab, left + 17, y, 360, (s, v) => s.ReplyText = v);
            y += 30;

            Heading(tab, Assist.Text("喊话", "Shout"), y);
            y += 20;
            ShoutBox = SimpleOption(tab, left, y, Assist.Text("自动喊话，每隔（秒，至少 60）", "Shout every (seconds, at least 60)"), (s, v) => s.AutoShout = v);
            ShoutSecondsBox = new DXNumberBox
            {
                Parent = tab, Location = new Point(left + 290, y - 1), Size = new Size(80, 20),
                ValueTextBox = { Size = new Size(40, 18) }, MaxValue = 3600, MinValue = 1, UpButton = { Location = new Point(63, 1) },
            };
            ShoutSecondsBox.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || Assist.Settings.ShoutSeconds == (int)ShoutSecondsBox.Value) return;
                Assist.Set(s => s.ShoutSeconds = (int)ShoutSecondsBox.Value);
            };
            y += 22;
            ShoutTextBox = Line(tab, left + 17, y, 360, (s, v) => s.ShoutText = v);
            y += 24;
            ChatOffLabel = Text(tab, Assist.Text("这台服务器没有开放自动回复和自动喊话。", "This server has turned automatic replies and shouts off."), left, y, Color.Orange);
            y += 26;

            Heading(tab, Assist.Text("统计（这次登录）", "Counters (this login)"), y);
            int buttonY = y;
            y += 20;
            StatsLabel = Text(tab, "", left, y);
            DXButton reset = new DXButton
            {
                Parent = tab,
                Label = { Text = Assist.Text("清零", "Reset") },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(60, SmallButtonHeight),
                Location = new Point(tab.Size.Width - 60 - left, buttonY),
            };
            reset.MouseClick += (o, e) => { Assist.ResetStats(); NextStats = DateTime.MinValue; };
        }

        public override void Process()
        {
            base.Process();
            if (!IsVisible || StatsLabel == null || CEnvir.Now < NextStats) return;
            NextStats = CEnvir.Now.AddSeconds(1);
            TimeSpan time = Assist.StatsSince == DateTime.MinValue ? TimeSpan.Zero : CEnvir.Now - Assist.StatsSince;
            double minutes = Math.Max(1, time.TotalMinutes);
            StatsLabel.Text = Assist.Text(
                $"{(int)time.TotalHours} 小时 {time.Minutes} 分 | 经验（含道具、任务） {Assist.StatsExperience:#,##0}（每分钟 {Assist.StatsExperience / minutes:#,##0}）\n金币增加 {Assist.StatsGold:#,##0}（每分钟 {Assist.StatsGold / minutes:#,##0}，含交易、邮件、卖出）",
                $"{(int)time.TotalHours} h {time.Minutes} min | XP {Assist.StatsExperience:#,##0} ({Assist.StatsExperience / minutes:#,##0}/min)\nGold gained {Assist.StatsGold:#,##0} ({Assist.StatsGold / minutes:#,##0}/min, trades, mail and sales included)");
        }

        private DXCheckBox SimpleOption(DXControl parent, int x, int y, string name, Action<AssistSettings, bool> set)
        {
            DXCheckBox box = new DXCheckBox { Parent = parent, Location = new Point(x, y) };
            DXLabel label = new DXLabel { Parent = parent, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White, Text = name, Location = new Point(x + 17, y) };
            label.MouseClick += (o, e) => { if (!box.ReadOnly) box.Checked = !box.Checked; };
            box.CheckedChanged += (o, e) => { if (!Updating) Assist.Set(s => set(s, box.Checked)); };
            return box;
        }

        /// <summary>The learnt automatic skills as tick boxes, two columns; and the timed skill choices.</summary>
        private void RefreshClass()
        {
            bool allowed = Assist.Rules.ClassSkills;
            var types = Assist.WeaponSkills.Concat(Assist.SelfBuffs.Keys).Where(t => Assist.Known(t) != null).ToList();

            // Rebuilt only when the learnt skills change (never from inside a box's own click).
            string key = (MapObject.User == null ? "-" : "+") + string.Join(",", types);
            if (key != SkillListKey)
            {
                SkillListKey = key;
                foreach (DXControl old in SkillList.Controls.ToList()) old.Dispose();
                SkillBoxes.Clear();
                int i = 0;
                foreach (MagicType type in types)
                {
                    int x = (i % 2) * 200, y = (i / 2) * 22;
                    MagicType captured = type;
                    DXCheckBox box = new DXCheckBox { Parent = SkillList, Location = new Point(x, y) };
                    DXLabel label = new DXLabel { Parent = SkillList, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White, Text = Assist.Known(type).Info.Name, Location = new Point(x + 17, y) };
                    label.MouseClick += (o, e) => { if (!box.ReadOnly) box.Checked = !box.Checked; };
                    box.CheckedChanged += (o, e) =>
                    {
                        if (Updating) return;
                        Assist.Set(s =>
                        {
                            s.AutoSkills.Remove(captured);
                            if (!box.Checked) return;
                            s.AutoSkills.Add(captured);
                            // Defiance and Might remove each other on the server: only one of them.
                            if (captured == MagicType.Defiance) s.AutoSkills.Remove(MagicType.Might);
                            if (captured == MagicType.Might) s.AutoSkills.Remove(MagicType.Defiance);
                        });
                    };
                    SkillBoxes[type] = box;
                    i++;
                }
                if (types.Count == 0 && MapObject.User != null)
                    Text(SkillList, Assist.Text("还没有学会能自动放的技能。", "No learnt skill the assist can cast yet."), 0, 0, Color.Gray);
            }
            foreach (var (type, box) in SkillBoxes)
            {
                box.Checked = Assist.Settings.AutoSkills.Contains(type);
                box.ReadOnly = !allowed;
            }

            var magics = MapObject.User?.Magics?.Keys.Where(m => Array.IndexOf(Assist.TimedChoices, m.Magic) >= 0).OrderBy(m => m.Name).ToList()
                         ?? new List<Library.SystemModels.MagicInfo>();
            string timedKey = string.Join(",", magics.Select(m => m.Magic));
            if (timedKey != TimedListKey)
            {
                TimedListKey = timedKey;
                foreach (DXControl item in TimedBox.ListBox.Controls.ToList()) if (item is DXListBoxItem) item.Dispose();
                new DXListBoxItem { Parent = TimedBox.ListBox, Label = { Text = Assist.Text("不用", "Off") }, Item = MagicType.None };
                foreach (var magic in magics)
                    new DXListBoxItem { Parent = TimedBox.ListBox, Label = { Text = magic.Name }, Item = magic.Magic };
            }
            if (!Equals(TimedBox.SelectedItem, Assist.Settings.TimedSkill)) TimedBox.ListBox.SelectItem(Assist.Settings.TimedSkill);
            TimedSecondsBox.Value = Math.Clamp(Assist.Settings.TimedSeconds, 1, 3600);

            AmuletBox.Checked = Assist.Settings.AutoAmulet;
            PoisonBox.Checked = Assist.Settings.AutoPoison;
            AmuletBox.ReadOnly = PoisonBox.ReadOnly = !allowed;
            TimedBox.Enabled = TimedSecondsBox.Enabled = allowed;
            ClassOffLabel.Visible = !allowed;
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

                RefreshClass();

                bool reply = Assist.Rules.AutoReply;
                SoundBox.Checked = Assist.Settings.WhisperSound;
                SoundBox.ReadOnly = !Assist.Rules.Display;
                ReplyBox.Checked = Assist.Settings.AutoReply;
                ShoutBox.Checked = Assist.Settings.AutoShout;
                ReplyBox.ReadOnly = ShoutBox.ReadOnly = !reply;
                ReplyTextBox.Enabled = ShoutTextBox.Enabled = ShoutSecondsBox.Enabled = reply;
                if (ReplyTextBox.TextBox.Text != (Assist.Settings.ReplyText ?? "")) ReplyTextBox.TextBox.Text = Assist.Settings.ReplyText ?? "";
                if (ShoutTextBox.TextBox.Text != (Assist.Settings.ShoutText ?? "")) ShoutTextBox.TextBox.Text = Assist.Settings.ShoutText ?? "";
                ShoutSecondsBox.Value = Math.Clamp(Assist.Settings.ShoutSeconds, 1, 3600); // under 60 counts as 60
                ChatOffLabel.Visible = !reply;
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
            if (disposing) { Assist.Changed -= Refresh; Assist.Flush(); } // typing not yet written: the game is ending
            base.Dispose(disposing);
        }
    }
}
