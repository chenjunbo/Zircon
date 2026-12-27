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

        private const int Width = 560, Height = 430;

        private readonly DXTabControl Tabs;
        private readonly DXTab CommonTab, DisplayTab, ProtectTab, ItemsTab, ClassTab, HuntTab, ChatTab, CommandTab;
        /// <summary>P6-10: the auto-hunt page (the same panel as the auto-hunt window).</summary>
        public AutoHuntPanel HuntPanel { get; private set; }
        public DXTabControl TabControl => Tabs;
        public DXTab HuntPage => HuntTab;
        public DXTab ChatPage => ChatTab;
        public DXTab DisplayPage => DisplayTab;
        public DXLabel DisplayOffText => DisplayOffLabel;
        public DXLabel NotesHeadingText => NotesHeading;
        public DXCheckBox LogSwitch => LogBox;
        public DXButton LogToggle => LogButton;
        public DXLabel StatsText => StatsLabel;
        public DXTab ClassPage => ClassTab;
        public DXLabel ClassOffText => ClassOffLabel;
        public DXTab[] Pages => new[] { CommonTab, DisplayTab, ProtectTab, ItemsTab, ClassTab, HuntTab, ChatTab, CommandTab };
        private DXTextBox NotesBox;
        private DXLabel NotesHeading;
        private DXButton LogButton;
        private DXCheckBox LogBox;
        public bool ShowingLog { get; private set; }
        private DXButton LeaveGuildButton;
        private DateTime LeaveGuildArmed;
        private DXCheckBox BookBox, DeathBox;
        private DXNumberBox DeathSecondsBox;
        private DXLabel ItemsOffLabel;
        private readonly List<(DXCheckBox Box, Func<bool> Get)> GameBoxes = new();
        private DXComboBox WeatherBox, MiddleBox;
        private DXLabel DisplayOffLabel;
        private DXCheckBox SoundBox, ReplyBox, ShoutBox;
        private DXTextBox ReplyTextBox, ShoutTextBox;
        private DXNumberBox ShoutSecondsBox;
        private DXLabel ChatOffLabel, StatsLabel;
        private DateTime NextStats;
        private DXControl SkillList;
        private readonly Dictionary<MagicType, DXCheckBox> SkillBoxes = new();
        private string SkillListKey, TimedListKey;
        private DXLabel ClassOffLabel;
        private DXCheckBox AmuletBox, PoisonBox, AlternateBox, PetBuffBox, LowHpBox;
        private DXComboBox TimedBox;
        private DXNumberBox TimedSecondsBox;
        private DXComboBox PracticeBox;
        private DXNumberBox PracticeSecondsBox;
        private DXLabel PracticeLevelLabel;
        private string PracticeListKey;
        private DXLabel ProtectOffLabel;
        private DXNumberBox TownBox, RandomBox;
        private DXLabel CommonOffLabel;
        private DXCheckBox PauseBox, DodgeBox;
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
            DisplayTab = NewTab(Assist.Text("显示", "Display"));
            BuildDisplay();
            ProtectTab = NewTab(Assist.Text("保护", "Protection"));
            BuildProtect();
            ItemsTab = NewTab(Assist.Text("物品", "Items"));
            BuildItems();
            ClassTab = NewTab(Assist.Text("职业", "Class"));
            BuildClass();
            HuntTab = NewTab(Assist.Text("挂机", "Auto-hunt"));
            HuntPanel = new AutoHuntPanel { Parent = HuntTab, Location = new Point(4, 4) };
            ChatTab = NewTab(Assist.Text("聊天统计", "Chat & stats"));
            BuildChat();
            CommandTab = NewTab(Assist.Text("命令便签", "Commands"));
            BuildCommands();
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

        /// <summary>A shortcut to one of the game's own settings (the same as in the settings window).</summary>
        private void GameOption(DXControl parent, int x, int y, string name, Func<bool> get, Action<bool> set)
        {
            DXCheckBox box = new DXCheckBox { Parent = parent, Location = new Point(x, y) };
            DXLabel label = new DXLabel { Parent = parent, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White, Text = name, Location = new Point(x + 17, y) };
            label.MouseClick += (o, e) => box.Checked = !box.Checked;
            box.CheckedChanged += (o, e) =>
            {
                if (Updating || get() == box.Checked) return;
                set(box.Checked);
                Config.Save("assist window");
            };
            GameBoxes.Add((box, get));
        }

        private void BuildDisplay()
        {
            DXTab tab = DisplayTab;
            const int left = 16, right = 216;
            int y = 8;

            Heading(tab, Assist.Text("游戏设置（和「画面与按键设置」里的是同一个）", "Game settings (the same as in the settings window)"), y);
            y += 20;
            GameOption(tab, left, y, Assist.Text("数字飘血（伤害数字）", "Damage numbers"), () => Config.ShowDamageNumbers, v => Config.ShowDamageNumbers = v);
            GameOption(tab, right, y, Assist.Text("物品名显示", "Item names"), () => Config.ShowItemNames, v => Config.ShowItemNames = v);
            y += 22;
            GameOption(tab, left, y, Assist.Text("怪物名显示", "Monster names"), () => Config.ShowMonsterNames, v => Config.ShowMonsterNames = v);
            GameOption(tab, right, y, Assist.Text("玩家名显示", "Player names"), () => Config.ShowPlayerNames, v => Config.ShowPlayerNames = v);
            y += 22;
            GameOption(tab, left, y, Assist.Text("NPC 名显示", "NPC names"), () => Config.ShowNPCNames, v => Config.ShowNPCNames = v);
            GameOption(tab, right, y, Assist.Text("天气效果", "Weather"), () => Config.DrawWeather, v => { Config.DrawWeather = v; RefreshWeather(); });
            y += 22;
            // P6-13: the game's auto run (its own key) and the monster info box.
            GameOption(tab, left, y, Assist.Text("跑不停（自动跑）", "Auto run"), () => GameScene.Game?.AutoRun ?? false, v => { if (GameScene.Game != null) GameScene.Game.AutoRun = v; });
            GameOption(tab, right, y, Assist.Text("怪物信息框", "Monster info box"), () => Config.MonsterBoxVisible, v => Config.MonsterBoxVisible = v);
            y += 30;

            Heading(tab, Assist.Text("大补帖", "Assist"), y);
            y += 20;
            Option(tab, left, y, Assist.Text("关经验提示", "No experience lines"),
                Assist.Text("聊天框里不再一行行显示获得多少经验（武器可以精炼、掉经验的提示照常显示）", "No \"gained experience\" lines in the chat box (refine-ready and lost experience still show)"),
                s => s.HideExpMessages, (s, v) => s.HideExpMessages = v);
            Option(tab, right, y, Assist.Text("清理尸体", "Hide corpses"),
                Assist.Text("死掉的怪物倒地后不再画出来（选中的那个除外，挖肉照样能挖）", "Dead monsters are not drawn once they fall (the selected one still is)"),
                s => s.HideCorpses, (s, v) => s.HideCorpses = v);
            y += 26;
            Text(tab, Assist.Text("天气（只改自己看到的）", "Weather (only what you see)"), left, y + 1);
            WeatherBox = new DXComboBox { Parent = tab, Location = new Point(left + 170, y), Size = new Size(160, DXComboBox.DefaultNormalHeight) };
            foreach (var (name, value) in new (string, int)[]
            {
                (Assist.Text("跟地图一样", "As the map"), -1), (Assist.Text("晴", "Clear"), 0), (Assist.Text("雨", "Rain"), (int)Weather.Rain),
                (Assist.Text("雪", "Snow"), (int)Weather.Snow), (Assist.Text("雾", "Fog"), (int)Weather.Fog),
                (Assist.Text("雷雨", "Thunderstorm"), (int)(Weather.Rain | Weather.Lightning)),
            })
                new DXListBoxItem { Parent = WeatherBox.ListBox, Label = { Text = name }, Item = value };
            WeatherBox.SelectedItemChanged += (o, e) =>
            {
                if (Updating || WeatherBox.SelectedItem is not int value || Assist.Settings.WeatherChoice == value) return;
                Assist.Set(s => s.WeatherChoice = value);
                RefreshWeather();
            };
            y += 26;
            // P6-13 鼠标中键
            Text(tab, Assist.Text("鼠标中键（在地图上按）", "Middle mouse button (on the map)"), left, y + 1);
            MiddleBox = new DXComboBox { Parent = tab, Location = new Point(left + 170, y), Size = new Size(160, DXComboBox.DefaultNormalHeight) };
            new DXListBoxItem { Parent = MiddleBox.ListBox, Label = { Text = Assist.Text("不用", "Nothing") }, Item = 0 };
            new DXListBoxItem { Parent = MiddleBox.ListBox, Label = { Text = Assist.Text("上马 / 下马", "Mount / dismount") }, Item = Assist.MiddleMount };
            for (int key = 1; key <= Assist.MiddleSpellKeys; key++)
                new DXListBoxItem { Parent = MiddleBox.ListBox, Label = { Text = Assist.Text($"放技能键 {key} 的技能", $"Cast spell key {key}") }, Item = key };
            MiddleBox.SelectedItemChanged += (o, e) =>
            {
                if (Updating || MiddleBox.SelectedItem is not int value || Assist.Settings.MiddleMouse == value) return;
                Assist.Set(s => s.MiddleMouse = value);
            };
            y += 30;
            Text(tab, Assist.Text("天气要「效果」和「粒子」都开着才画（画面与按键设置）。", "Weather needs effects and particles on (settings window)."), left, y, Color.Gray);
            y += 18;
            Text(tab, Assist.Text("数字显血、血条常显、Buff 时间、免蜡烛在「常用」页。", "Health numbers, bars, buff times, daylight: Common page."), left, y, Color.Gray);
            y += 24;
            DisplayOffLabel = Text(tab, Assist.Text("这台服务器没有开放大补帖的显示功能。", "This server has turned the assist's display options off."), left, y, Color.Orange);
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

            Heading(tab, Assist.Text("操作", "Operation"), y);
            y += 20;
            Option(tab, left, y, Assist.Text("免助跑", "Run at once"),
                Assist.Text("按住右键直接跑，不用先走一步", "Holding the right button runs at once, without the first walking step"),
                s => s.NoRunUp, (s, v) => s.NoRunUp = v);
            Option(tab, right, y, Assist.Text("免 Shift", "No Shift"),
                Assist.Text("左键按住选中的玩家时一直打，不用按 Shift；队友、行会、伴侣、宠物、和平模式和安全区里不算", "Holding the left button on the selected player keeps attacking without Shift; never allies, pets, peace mode or safe zones"),
                s => s.NoShift, (s, v) => s.NoShift = v);
            y += 22;
            Option(tab, left, y, Assist.Text("锁人", "Lock players"),
                Assist.Text("技能打过的玩家像怪一样记住，鼠标移开后同类技能还打他；点空地放开；队友和安全区里不锁", "A player hit by a spell is remembered like a monster; click empty ground to let go; never allies or in safe zones"),
                s => s.LockPlayers, (s, v) => s.LockPlayers = v);
            Option(tab, right, y, Assist.Text("自动关组", "Group invites off"),
                Assist.Text("没在队伍里时「允许组队」一打开就关掉，别人拉不了你（在队里不动，免得把自己踢出队）", "Turns \"allow group\" off while you are not in a group"),
                s => s.AutoGroupOff, (s, v) => s.AutoGroupOff = v);
            y += 22;
            PauseBox = SimpleOption(tab, left, y, Assist.Text("暂停所有自动辅助（保护、技能、物品、回复和喊话，设置不变）", "Pause every automatic part (settings kept)"),
                (s, v) => s.PauseAll = v);
            PauseBox.Hint = Assist.Text("显示类的功能不受影响", "Display options are not affected");
            y += 28;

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
            const int right = 216;
            Heading(tab, Assist.Text("护身符、毒药和宠物", "Amulets, poison and pets"), y);
            y += 20;
            AmuletBox = SimpleOption(tab, left, y, Assist.Text("护身符用完自动换上", "Refill amulets"), (s, v) => s.AutoAmulet = v);
            PoisonBox = SimpleOption(tab, right, y, Assist.Text("毒药用完自动换上", "Refill poison"), (s, v) => s.AutoPoison = v);
            y += 22;
            AlternateBox = SimpleOption(tab, left, y, Assist.Text("红绿毒交替", "Green and red by turns"), (s, v) => s.PoisonAlternate = v);
            PetBuffBox = SimpleOption(tab, right, y, Assist.Text("给宠物也放（上面勾的盾和猛虎）", "Pets too (ticked shields)"), (s, v) => s.PetBuffs = v);
            y += 22;
            LowHpBox = SimpleOption(tab, left, y, Assist.Text("血少一半：隐身后治疗到八成", "Low health: hide, heal to 80%"), (s, v) => s.LowHpHeal = v);
            DodgeBox = SimpleOption(tab, right, y, Assist.Text("自动躲避（法师、道士）", "Dodge (wizard, taoist)"), (s, v) => s.Dodge = v);
            DodgeBox.Hint = Assist.Text("战斗中怪贴身时，停手就往离怪远的空格退一步", "In a fight, steps away from a monster next to you while you are idle");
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
            // P6-11 自动练技能
            Text(tab, Assist.Text("练技能", "Practise"), left, y + 1, Color.Goldenrod);
            PracticeBox = new DXComboBox { Parent = tab, Location = new Point(left + 56, y), Size = new Size(144, DXComboBox.DefaultNormalHeight) };
            PracticeBox.SelectedItemChanged += (o, e) =>
            {
                if (Updating) return;
                MagicType type = PracticeBox.SelectedItem is MagicType m ? m : MagicType.None;
                if (Assist.Settings.PracticeSkill != type) Assist.Set(s => s.PracticeSkill = type);
            };
            Text(tab, Assist.Text("每隔（秒）", "every (s)"), left + 215, y + 1);
            PracticeSecondsBox = new DXNumberBox
            {
                Parent = tab, Location = new Point(left + 290, y), Size = new Size(80, 20),
                ValueTextBox = { Size = new Size(40, 18) }, MaxValue = 3600, MinValue = 1, UpButton = { Location = new Point(63, 1) },
            };
            PracticeSecondsBox.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || Assist.Settings.PracticeSeconds == (int)PracticeSecondsBox.Value) return;
                Assist.Set(s => s.PracticeSeconds = (int)PracticeSecondsBox.Value);
            };
            PracticeLevelLabel = Text(tab, "", left + 380, y + 1, Color.LightGreen);
            y += 24;
            Text(tab, Assist.Text("像按键一样放；buff 等你停手再放；练攻击技能要选中一只怪，练到 3 级停；", "Cast as their keys would; attack spells practise on the selected monster, up to level 3;"), left, y, Color.Gray);
            y += 16;
            Text(tab, Assist.Text("打怪的技能要选中身边的怪；定时技能只能选对自己放的。", "fight skills need a selected monster next to you."), left, y, Color.Gray);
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
                $"{(int)time.TotalHours} 小时 {time.Minutes} 分 | 经验（含道具、任务） {Assist.StatsExperience:#,##0}（每分钟 {Assist.StatsExperience / minutes:#,##0}）\n金币增加 {Assist.StatsGold:#,##0}（每分钟 {Assist.StatsGold / minutes:#,##0}，含交易、邮件、卖出）\n杀怪 {Assist.StatsKills:#,##0}（每分钟 {Assist.StatsKills / minutes:#,##0}，组队分到经验的也算） | 赏金 {Assist.StatsHuntGold:#,##0}（每分钟 {Assist.StatsHuntGold / minutes:#,##0}）",
                $"{(int)time.TotalHours} h {time.Minutes} min | XP {Assist.StatsExperience:#,##0} ({Assist.StatsExperience / minutes:#,##0}/min)\nGold gained {Assist.StatsGold:#,##0} ({Assist.StatsGold / minutes:#,##0}/min, trades, mail and sales included)\nKills {Assist.StatsKills:#,##0} ({Assist.StatsKills / minutes:#,##0}/min, group kills included) | Hunt gold {Assist.StatsHuntGold:#,##0} ({Assist.StatsHuntGold / minutes:#,##0}/min)");
        }

        /// <summary>⑨ The server's own player commands, one click each (the server answers in the chat box), and a notepad.</summary>
        private void BuildCommands()
        {
            DXTab tab = CommandTab;
            const int left = 16;
            int y = 8;
            Heading(tab, Assist.Text("常用命令（「允许」「屏蔽」类点一下切换；结果看聊天框）", "Commands (allow/block ones switch; the answer is in the chat box)"), y);
            y += 22;
            var commands = new (string Name, string Command, string Hint)[]
            {
                (Assist.Text("允许交易", "Allow trade"), "@允许交易", Assist.Text("开关别人向你发起交易", "Lets others ask you to trade, or not")),
                (Assist.Text("允许入会", "Allow guild invites"), "@允许加入行会", Assist.Text("开关别人邀请你加入行会", "Lets others invite you to a guild, or not")),
                (Assist.Text("允许召唤", "Allow recall"), "@允许召唤", Assist.Text("开关队长把你召唤过去", "Lets the group leader recall you, or not")),
                (Assist.Text("组队召唤", "Recall group"), "@组队召唤", Assist.Text("队长把队员召唤到身边（要有召唤道具）", "The leader recalls the group (needs the item)")),
                (Assist.Text("屏蔽私聊", "Block whispers"), "@屏蔽私聊", Assist.Text("开关所有人的私聊", "Blocks or allows whispers")),
                (Assist.Text("掷骰子", "Roll a die"), "@掷骰子", Assist.Text("掷一次骰子，队友都能看到点数（要在队伍里）", "Rolls a die for the group to see (in a group only)")),
                (Assist.Text("属性提取", "Extraction lock"), "@属性提取", Assist.Text("打开或锁上武器属性提取（锁着时用提取道具不会把武器属性提走，防止误用）", "Unlocks or locks weapon stat extraction (locked, extractor items do nothing)")),
            };
            for (int i = 0; i < commands.Length; i++)
            {
                var (name, command, hint) = commands[i];
                DXButton button = new DXButton
                {
                    Parent = tab, Label = { Text = name }, ButtonType = ButtonType.SmallButton, Hint = hint + "（" + command + "）",
                    Size = new Size(140, SmallButtonHeight), Location = new Point(left + (i % 3) * 148, y + (i / 3) * 26),
                };
                button.MouseClick += (o, e) => Send(command);
            }
            y += 3 * 26 + 6;

            LeaveGuildButton = new DXButton
            {
                Parent = tab, Label = { Text = Assist.Text("退出行会", "Leave guild") }, ButtonType = ButtonType.SmallButton,
                Size = new Size(140, SmallButtonHeight), Location = new Point(left, y),
                Hint = Assist.Text("3 秒内连点两下才退出（@退出行会）", "Click twice within 3 seconds to leave (@退出行会)"),
            };
            LeaveGuildButton.MouseClick += (o, e) =>
            {
                if (CEnvir.Now > LeaveGuildArmed)
                {
                    LeaveGuildArmed = CEnvir.Now.AddSeconds(3);
                    GameScene.Game?.ReceiveChat(Assist.Text("再点一下「退出行会」就会退出行会。", "Click \"Leave guild\" again to leave your guild."), MessageType.Hint);
                    return;
                }
                LeaveGuildArmed = DateTime.MinValue;
                Send("@退出行会");
            };
            y += 30;
            Text(tab, Assist.Text("允许重置伙伴的几级技能（再点一下取消）：", "Let a reset item change the companion's skill of level:"), left, y + 2);
            y += 20;
            int[] levels = { 3, 5, 7, 10, 11, 13, 15 };
            for (int i = 0; i < levels.Length; i++)
            {
                int level = levels[i];
                DXButton button = new DXButton
                {
                    Parent = tab, Label = { Text = level.ToString() }, ButtonType = ButtonType.SmallButton,
                    Size = new Size(48, SmallButtonHeight), Location = new Point(left + i * 54, y),
                    Hint = Assist.Text($"用伙伴技能重置道具时，允许改 {level} 级的技能（@宠物技能{level}）", $"A reset item may change the level {level} skill (@EnableLevel{level})"),
                };
                button.MouseClick += (o, e) => Send("@宠物技能" + level);
            }
            y += 32;

            NotesHeading = Heading(tab, Assist.Text("便签（只存在这台电脑上，每个角色一份）", "Notes (kept on this computer, one per character)"), y);
            // P6-13: the same box shows the system message log (read-only) at the click of a button.
            LogButton = new DXButton
            {
                Parent = tab, Label = { Text = Assist.Text("系统消息记录", "System messages") }, ButtonType = ButtonType.SmallButton,
                Size = new Size(96, SmallButtonHeight), Location = new Point(tab.Size.Width - left - 96, y - 2),
                Hint = Assist.Text("系统提示、公告最近 300 条；全部记录在游戏目录的 System Logs.txt", "The last 300 system messages; all of them in System Logs.txt in the game folder"),
            };
            LogButton.MouseClick += (o, e) => ShowLog(!ShowingLog);
            LogBox = new DXCheckBox { Parent = tab, Location = new Point(tab.Size.Width - left - 96 - 110, y), Hint = Assist.Text("关掉后不再记新的系统消息", "Off: new system messages are not kept") };
            DXLabel logLabel = new DXLabel { Parent = tab, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White, Text = Assist.Text("记录系统消息", "Keep them"), Location = new Point(LogBox.Location.X + 17, y), Hint = LogBox.Hint };
            logLabel.MouseClick += (o, e) => LogBox.Checked = !LogBox.Checked;
            LogBox.CheckedChanged += (o, e) => { if (!Updating) Assist.Set(s => s.LogSystem = LogBox.Checked); };
            y += 20;
            NotesBox = new DXTextBox
            {
                Parent = tab, Border = true, BorderColour = Constants.PrimaryColour, BackColour = Color.Black,
                TextBox = { Multiline = true, AcceptsReturn = true },
                Location = new Point(left, y), Size = new Size(tab.Size.Width - 2 * left, tab.Size.Height - y - 12), MaxLength = 2000,
            };
            NotesBox.InputTextChanged += (o, e) => { if (!Updating && !ShowingLog) Assist.SetQuietly(s => s.Notes = NotesBox.TextBox.Text, shoutText: false); };
        }

        /// <summary>P6-13: the notes box shows either the notes (editable) or the system message log (read-only, newest first).</summary>
        public void ShowLog(bool log)
        {
            ShowingLog = log;
            Updating = true;
            try
            {
                NotesBox.ReadOnly = log;
                NotesBox.TextBox.Text = log ? Assist.SystemLogText() : Assist.Settings.Notes ?? "";
            }
            finally { Updating = false; }
            LogButton.Label.Text = log ? Assist.Text("回到便签", "Back to notes") : Assist.Text("系统消息记录", "System messages");
            NotesHeading.Text = log ? Assist.Text("系统消息记录（最近 300 条，新的在上面，只读）", "System messages (last 300, newest first, read-only)")
                                    : Assist.Text("便签（只存在这台电脑上，每个角色一份）", "Notes (kept on this computer, one per character)");
        }

        private static void Send(string command)
        {
            if (GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return;
            CEnvir.Enqueue(new C.Chat { Text = command, LinkedItemIndexes = new List<int>() });
        }

        private void BuildItems()
        {
            DXTab tab = ItemsTab;
            const int left = 16;
            int y = 8;
            Heading(tab, Assist.Text("拾取", "Picking up"), y);
            y += 20;
            Text(tab, Assist.Text("手动捡按 Tab；自动捡和捡哪些在：", "By hand: Tab. Automatic pickup:"), left, y, Color.Gray);
            DXButton pickup = new DXButton
            {
                Parent = tab, Label = { Text = Assist.Text("拾取设置", "Pickup settings") }, ButtonType = ButtonType.SmallButton,
                Size = new Size(80, SmallButtonHeight), Location = new Point(tab.Size.Width - 80 - left, y - 2),
            };
            pickup.MouseClick += (o, e) => { if (GameScene.Game?.PickupFilterBox != null) GameScene.Game.PickupFilterBox.Visible = true; };
            y += 24;
            GameOption(tab, left, y, Assist.Text("修理时默认特修（游戏设置）", "Special repair by default (game setting)"), () => Config.SpecialRepair, v =>
            {
                Config.SpecialRepair = v;
                DXCheckBox open = GameScene.Game?.NPCRepairBox?.SpecialCheckBox; // the repair window reads it only once
                if (open != null && open.Checked != v) open.Checked = v;
            });
            y += 30;

            Heading(tab, Assist.Text("技能书", "Skill books"), y);
            y += 20;
            BookBox = SimpleOption(tab, left, y, Assist.Text("自动学背包里的新技能书（学过的书不动）", "Read new skill books in the bag (books for known skills are kept)"), (s, v) => s.AutoBooks = v);
            y += 20;
            Text(tab, Assist.Text("学失败书会用掉，和自己读一样；血量低于一半时不读。", "A failed read uses the book up, as by hand."), left + 17, y, Color.Gray);
            y += 30;

            Heading(tab, Assist.Text("死亡", "Death"), y);
            y += 20;
            DeathBox = SimpleOption(tab, left, y, Assist.Text("死后自动回城复活，等（秒）", "Revive in town after dying, wait (s)"), (s, v) => s.DeathTown = v);
            DeathSecondsBox = new DXNumberBox
            {
                Parent = tab, Location = new Point(left + 290, y - 1), Size = new Size(80, 20),
                ValueTextBox = { Size = new Size(40, 18) }, MaxValue = 600, MinValue = 0, UpButton = { Location = new Point(63, 1) },
            };
            DeathSecondsBox.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || Assist.Settings.DeathTownSeconds == (int)DeathSecondsBox.Value) return;
                Assist.Set(s => s.DeathTownSeconds = (int)DeathSecondsBox.Value);
            };
            y += 20;
            Text(tab, Assist.Text("多等一会儿道士还来得及救（设 0 就来不及）；在副本里会回到城里。", "Waiting gives a Taoist time; in an instance you go back to town."), left + 17, y, Color.Gray);
            y += 26;
            ItemsOffLabel = Text(tab, Assist.Text("这台服务器没有开放大补帖的自动学书和死亡回城。", "This server has turned the assist's book and revive help off."), left, y, Color.Orange);
        }

        private DXCheckBox SimpleOption(DXControl parent, int x, int y, string name, Action<AssistSettings, bool> set)
        {
            DXCheckBox box = new DXCheckBox { Parent = parent, Location = new Point(x, y) };
            DXLabel label = new DXLabel { Parent = parent, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White, Text = name, Location = new Point(x + 17, y) };
            label.MouseClick += (o, e) => { if (!box.ReadOnly) box.Checked = !box.Checked; };
            box.CheckedChanged += (o, e) => { if (!Updating) Assist.Set(s => set(s, box.Checked)); };
            return box;
        }

        /// <summary>The name on the class page: the spell's own, except the smart on/off ones and the four flowers.</summary>
        private static string SkillName(MagicType type) => type switch
        {
            MagicType.HalfMoon => Assist.Text("智能半月", "Smart Half Moon"),
            MagicType.DestructiveSurge => Assist.Text("智能十方斩", "Smart Surge"),
            MagicType.FullBloom => Assist.Text("四花连招", "Four flowers"),
            MagicType.BloodLust => Assist.Text("猛虎（给宠物）", "Blood Lust (pets)"),
            _ => Assist.Known(type)?.Info.Name ?? type.ToString(),
        };

        /// <summary>The learnt automatic skills as tick boxes, two columns; and the timed skill choices.</summary>
        private void RefreshClass()
        {
            bool allowed = Assist.Rules.ClassSkills;
            var types = Assist.ClassPageSkills.Where(t => Assist.Known(t) != null).ToList();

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
                    int x = (i % 3) * (SkillList.Size.Width / 3), y = (i / 3) * 22;
                    MagicType captured = type;
                    DXCheckBox box = new DXCheckBox { Parent = SkillList, Location = new Point(x, y) };
                    DXLabel label = new DXLabel { Parent = SkillList, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White, Text = SkillName(type), Location = new Point(x + 17, y) };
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

            var practice = MapObject.User?.Magics?.Values.Where(m => m?.Info != null && !Assist.NotPractised.Contains(m.Info.Magic) && m.Info.School != MagicSchool.Horse)
                               .OrderBy(m => m.Info.Name).ToList() ?? new List<ClientUserMagic>();
            string practiceKey = string.Join(",", practice.Select(m => m.Info.Magic));
            if (practiceKey != PracticeListKey)
            {
                PracticeListKey = practiceKey;
                foreach (DXControl item in PracticeBox.ListBox.Controls.ToList()) if (item is DXListBoxItem) item.Dispose();
                new DXListBoxItem { Parent = PracticeBox.ListBox, Label = { Text = Assist.Text("不练", "Off") }, Item = MagicType.None };
                foreach (var magic in practice)
                    new DXListBoxItem { Parent = PracticeBox.ListBox, Label = { Text = magic.Info.Name }, Item = magic.Info.Magic };
            }
            if (!Equals(PracticeBox.SelectedItem, Assist.Settings.PracticeSkill)) PracticeBox.ListBox.SelectItem(Assist.Settings.PracticeSkill);
            PracticeSecondsBox.Value = Math.Clamp(Assist.Settings.PracticeSeconds, 1, 3600);
            var practised = practice.FirstOrDefault(m => m.Info.Magic == Assist.Settings.PracticeSkill);
            PracticeLevelLabel.Text = practised == null ? "" : Assist.Text($"{practised.Level} 级", $"level {practised.Level}");

            AmuletBox.Checked = Assist.Settings.AutoAmulet;
            PoisonBox.Checked = Assist.Settings.AutoPoison;
            AlternateBox.Checked = Assist.Settings.PoisonAlternate;
            PetBuffBox.Checked = Assist.Settings.PetBuffs;
            LowHpBox.Checked = Assist.Settings.LowHpHeal;
            DodgeBox.Checked = Assist.Settings.Dodge;
            DodgeBox.ReadOnly = !allowed;
            AmuletBox.ReadOnly = PoisonBox.ReadOnly = AlternateBox.ReadOnly = PetBuffBox.ReadOnly = LowHpBox.ReadOnly = !allowed;
            TimedBox.Enabled = TimedSecondsBox.Enabled = PracticeBox.Enabled = PracticeSecondsBox.Enabled = allowed;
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
            if (IsDisposed || GameScene.Game == null) return; // also built outside a game (layout checks)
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
                PauseBox.Checked = Assist.Settings.PauseAll;

                bool protect = Assist.Rules.Protect;
                TownBox.Value = Math.Clamp(Assist.Settings.TownHpPercent, 0, 90);
                RandomBox.Value = Math.Clamp(Assist.Settings.RandomHpPercent, 0, 90);
                TownBox.Enabled = RandomBox.Enabled = protect;
                ProtectOffLabel.Visible = !protect;

                RefreshClass();

                foreach (var (box, get) in GameBoxes) box.Checked = get();

                bool items = Assist.Rules.Items;
                BookBox.Checked = Assist.Settings.AutoBooks;
                DeathBox.Checked = Assist.Settings.DeathTown;
                BookBox.ReadOnly = DeathBox.ReadOnly = !items;
                DeathSecondsBox.Enabled = items;
                DeathSecondsBox.Value = Math.Clamp(Assist.Settings.DeathTownSeconds, 0, 600);
                ItemsOffLabel.Visible = !items;
                if (!Equals(WeatherBox.SelectedItem, Assist.Settings.WeatherChoice)) WeatherBox.ListBox.SelectItem(Assist.Settings.WeatherChoice);
                WeatherBox.Enabled = Assist.Rules.Display;
                if (!Equals(MiddleBox.SelectedItem, Assist.Settings.MiddleMouse)) MiddleBox.ListBox.SelectItem(Assist.Settings.MiddleMouse);
                MiddleBox.Enabled = Assist.Rules.Display;
                DisplayOffLabel.Visible = !Assist.Rules.Display;
                if (!ShowingLog && NotesBox.TextBox.Text != (Assist.Settings.Notes ?? "")) NotesBox.TextBox.Text = Assist.Settings.Notes ?? "";
                LogBox.Checked = Assist.Settings.LogSystem;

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
            RefreshWeather();
        }

        /// <summary>The weather is redrawn only when what should show changed (redrawing restarts the rain and snow).</summary>
        private static void RefreshWeather()
        {
            var map = GameScene.Game?.MapControl;
            if (map?.MapInfo == null) return;
            if (map.DrawnWeather == (map.MapInfo, Assist.WeatherFor(map.MapInfo.Weather), Config.DrawWeather)) return;
            map.UpdateWeather();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Assist.Changed -= Refresh; Assist.Flush(); } // typing not yet written: the game is ending
            base.Dispose(disposing);
        }
    }
}
