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
    /// Third round: the pages of the old assistants (常用 辅助 保护 聊天 记录 拾取 魔法 怪物, plus our 挂机), options in titled
    /// frames, the spells and the monsters as tables.
    /// </summary>
    public sealed partial class AssistDialog : DXWindow
    {
        public override WindowType Type => WindowType.AssistBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        private const int Width = 600, Height = 480;
        /// <summary>Two columns of frames on a page.</summary>
        private const int ColumnLeft = 8, ColumnWidth = 288, ColumnRight = 304, Option2 = 140;

        private readonly DXTabControl Tabs;
        private readonly DXTab CommonTab, ClassTab, HuntTab, ProtectTab, ChatTab, RecordTab, ItemsTab, MagicTab, MonsterTab;
        /// <summary>P6-10: the auto-hunt page (the same panel as the auto-hunt window).</summary>
        public AutoHuntPanel HuntPanel { get; private set; }
        public DXTabControl TabControl => Tabs;
        public DXTab HuntPage => HuntTab;
        /// <summary>The page with the counters (记录).</summary>
        public DXTab ChatPage => RecordTab;
        public DXTab DisplayPage => CommonTab;
        public DXTab RecordPage => RecordTab;
        public DXTab MagicPage => MagicTab;
        public DXTab MonsterPage => MonsterTab;
        public DXLabel DisplayOffText => DisplayOffLabel;
        public DXLabel NotesHeadingText => NotesHeading;
        public DXCheckBox LogSwitch => LogBox;
        public DXButton LogToggle => LogButton;
        public DXLabel StatsText => StatsLabel;
        public DXTab ClassPage => ClassTab;
        public DXLabel ClassOffText => ClassOffLabel;
        public DXTab[] Pages => new[] { CommonTab, ClassTab, HuntTab, ProtectTab, ChatTab, RecordTab, ItemsTab, MagicTab, MonsterTab };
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
        private readonly DXComboBox[] TimedBoxes = new DXComboBox[Assist.TimedRows];
        private readonly DXNumberBox[] TimedSecondsBoxes = new DXNumberBox[Assist.TimedRows];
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
            ClassTab = NewTab(Assist.Text("辅助", "Class"));
            BuildClass();
            HuntTab = NewTab(Assist.Text("挂机", "Auto-hunt"));
            HuntPanel = new AutoHuntPanel { Parent = HuntTab, Location = new Point((HuntTab.Size.Width - AutoHuntPanel.PanelWidth) / 2, 8) };
            ProtectTab = NewTab(Assist.Text("保护", "Protection"));
            BuildProtect();
            ChatTab = NewTab(Assist.Text("聊天", "Chat"));
            BuildChat();
            RecordTab = NewTab(Assist.Text("记录", "Records"));
            BuildRecords();
            ItemsTab = NewTab(Assist.Text("拾取", "Items"));
            BuildItems();
            MagicTab = NewTab(Assist.Text("魔法", "Spells"));
            BuildMagic();
            MonsterTab = NewTab(Assist.Text("怪物", "Monsters"));
            BuildMonsters();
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

        /// <summary>A titled frame on a page: left or right column (or the full width), from y, so many option rows high.</summary>
        private static AssistGroup Group(DXControl page, string title, int x, int y, int width, int height) =>
            new AssistGroup(page, title, new Rectangle(x, y, width, height));

        /// <summary>The height of a frame holding so many 22-pixel rows.</summary>
        private static int Rows(int rows, int extra = 0) => AssistGroup.Top + rows * 22 + 4 + extra;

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

        private DXNumberBox Number(DXControl parent, int x, int y, long min, long max) => new DXNumberBox
        {
            Parent = parent, Location = new Point(x, y), Size = new Size(80, 20),
            ValueTextBox = { Size = new Size(40, 18) }, MaxValue = max, MinValue = min, UpButton = { Location = new Point(63, 1) },
        };

        private DXButton Button(DXControl parent, string text, int x, int y, int width, string hint = null) => new DXButton
        {
            Parent = parent, Label = { Text = text }, ButtonType = ButtonType.SmallButton, Hint = hint,
            Size = new Size(width, SmallButtonHeight), Location = new Point(x, y),
        };

        /// <summary>常用: the assist's display options, alerts and operation on the left; the game's own settings on the right.</summary>
        private void BuildCommon()
        {
            DXTab tab = CommonTab;
            int L = AssistGroup.Left, R = AssistGroup.Left + Option2;

            AssistGroup show = Group(tab, Assist.Text("显示", "Display"), ColumnLeft, 10, ColumnWidth, Rows(4));
            int y = AssistGroup.Top;
            Option(show, L, y, Assist.Text("数字显血", "Health numbers"),
                Assist.Text("在怪物、自己和队友的血条上显示 当前/最大 生命", "Shows current/maximum health over monster, own and party health bars"),
                s => s.HealthNumbers, (s, v) => s.HealthNumbers = v);
            Option(show, R, y, Assist.Text("怪物血条常显", "Bars always"),
                Assist.Text("视野里的怪物一直显示血条（原来只在打到或选中时显示）", "Monsters in view always show their health bar (normally only after a hit)"),
                s => s.MonsterBarsAlways, (s, v) => s.MonsterBarsAlways = v);
            y += 22;
            Option(show, L, y, Assist.Text("Buff 剩余时间", "Buff time left"),
                Assist.Text("在 Buff 图标下面显示还剩多久", "Shows the time left under each buff icon"),
                s => s.BuffTimes, (s, v) => s.BuffTimes = v);
            Option(show, R, y, Assist.Text("免蜡烛", "Daylight"),
                Assist.Text("夜晚和暗的地图也像白天一样亮（黑暗中毒时照样变黑）", "Night and dark maps look like day (the darkness poison still works)"),
                s => s.Bright, (s, v) => s.Bright = v);
            y += 22;
            Option(show, L, y, Assist.Text("关经验提示", "No XP lines"),
                Assist.Text("聊天框里不再一行行显示获得多少经验（武器可以精炼、掉经验的提示照常显示）", "No \"gained experience\" lines in the chat box (refine-ready and lost experience still show)"),
                s => s.HideExpMessages, (s, v) => s.HideExpMessages = v);
            Option(show, R, y, Assist.Text("清理尸体", "Hide corpses"),
                Assist.Text("死掉的怪物倒地后不再画出来（选中的那个除外，挖肉照样能挖）", "Dead monsters are not drawn once they fall (the selected one still is)"),
                s => s.HideCorpses, (s, v) => s.HideCorpses = v);
            y += 22;
            Option(show, L, y, Assist.Text("屏蔽伙伴说话", "Quiet companions"),
                Assist.Text("不显示伙伴（自己和别人的）头顶和聊天框里的闲话", "Hides what companions (yours and others') say, over their heads and in the chat box"),
                s => s.HideCompanionChat, (s, v) => s.HideCompanionChat = v);

            AssistGroup alerts = Group(tab, Assist.Text("提醒", "Alerts"), ColumnLeft, show.Location.Y + show.Size.Height + 14, ColumnWidth, Rows(1));
            Option(alerts, L, AssistGroup.Top, Assist.Text("Boss 提醒", "Boss alert"),
                Assist.Text("「怪物」页勾了 Boss 提醒的怪进入视野时，在聊天框提示名字和坐标", "Tells you in the chat box when a monster ticked on the Monsters page comes into view"),
                s => s.BossAlert, (s, v) => s.BossAlert = v);
            Option(alerts, R, AssistGroup.Top, Assist.Text("极品掉落提醒", "Good drop alert"),
                Assist.Text("附近地上出现高级、稀世物品或「拾取」页勾了提示的物品时在聊天框提示", "Tells you when a superior or elite item, or one ticked on the Items page, lies nearby"),
                s => s.GoodDropAlert, (s, v) => s.GoodDropAlert = v);

            AssistGroup operation = Group(tab, Assist.Text("操作", "Operation"), ColumnLeft, alerts.Location.Y + alerts.Size.Height + 14, ColumnWidth, Rows(3));
            y = AssistGroup.Top;
            Option(operation, L, y, Assist.Text("免助跑", "Run at once"),
                Assist.Text("按住右键直接跑，不用先走一步", "Holding the right button runs at once, without the first walking step"),
                s => s.NoRunUp, (s, v) => s.NoRunUp = v);
            Option(operation, R, y, Assist.Text("免 Shift", "No Shift"),
                Assist.Text("左键按住选中的玩家时一直打，不用按 Shift；队友、行会、伴侣、宠物、和平模式和安全区里不算", "Holding the left button on the selected player keeps attacking without Shift; never allies, pets, peace mode or safe zones"),
                s => s.NoShift, (s, v) => s.NoShift = v);
            y += 22;
            Option(operation, L, y, Assist.Text("锁人", "Lock players"),
                Assist.Text("技能打过的玩家像怪一样记住，鼠标移开后同类技能还打他；点空地放开；队友和安全区里不锁。每个技能也可以在「魔法」页单独设", "A player hit by a spell is remembered like a monster; each spell can differ on the Spells page"),
                s => s.LockPlayers, (s, v) => s.LockPlayers = v);
            Option(operation, R, y, Assist.Text("自动关组", "Group invites off"),
                Assist.Text("没在队伍里时「允许组队」一打开就关掉，别人拉不了你（在队里不动，免得把自己踢出队）", "Turns \"allow group\" off while you are not in a group"),
                s => s.AutoGroupOff, (s, v) => s.AutoGroupOff = v);
            y += 22;
            PauseBox = SimpleOption(operation, L, y, Assist.Text("暂停所有自动辅助（设置不变）", "Pause every automatic part"), (s, v) => s.PauseAll = v);
            PauseBox.Hint = Assist.Text("保护、技能、物品、回复和喊话都停下；显示类的功能不受影响", "Protection, skills, items, replies and shouts stop; display options are not affected");

            AssistGroup game = Group(tab, Assist.Text("游戏设置（和「画面与按键设置」是同一个）", "Game settings"), ColumnRight, 10, ColumnWidth, Rows(4, 2 * 26 + 4));
            y = AssistGroup.Top;
            GameOption(game, L, y, Assist.Text("数字飘血", "Damage numbers"), () => Config.ShowDamageNumbers, v => Config.ShowDamageNumbers = v);
            GameOption(game, R, y, Assist.Text("物品名显示", "Item names"), () => Config.ShowItemNames, v => Config.ShowItemNames = v);
            y += 22;
            GameOption(game, L, y, Assist.Text("怪物名显示", "Monster names"), () => Config.ShowMonsterNames, v => Config.ShowMonsterNames = v);
            GameOption(game, R, y, Assist.Text("玩家名显示", "Player names"), () => Config.ShowPlayerNames, v => Config.ShowPlayerNames = v);
            y += 22;
            GameOption(game, L, y, Assist.Text("NPC 名显示", "NPC names"), () => Config.ShowNPCNames, v => Config.ShowNPCNames = v);
            GameOption(game, R, y, Assist.Text("天气效果", "Weather"), () => Config.DrawWeather, v => { Config.DrawWeather = v; RefreshWeather(); });
            y += 22;
            // P6-13: the game's auto run (its own key) and the monster info box.
            GameOption(game, L, y, Assist.Text("跑不停", "Auto run"), () => GameScene.Game?.AutoRun ?? false, v => { if (GameScene.Game != null) GameScene.Game.AutoRun = v; });
            GameOption(game, R, y, Assist.Text("怪物信息框", "Monster box"), () => Config.MonsterBoxVisible, v => Config.MonsterBoxVisible = v);
            y += 26;
            Text(game, Assist.Text("自己看到的天气", "Weather shown"), L, y + 1).Hint = Assist.Text("只改自己看到的；天气要「效果」和「粒子」都开着才画", "Only what you see; weather needs effects and particles on");
            WeatherBox = new DXComboBox { Parent = game, Location = new Point(ColumnWidth - 130 - L, y), Size = new Size(130, DXComboBox.DefaultNormalHeight) };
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
            Text(game, Assist.Text("鼠标中键（地图上）", "Middle button"), L, y + 1);
            MiddleBox = new DXComboBox { Parent = game, Location = new Point(ColumnWidth - 130 - L, y), Size = new Size(130, DXComboBox.DefaultNormalHeight) };
            new DXListBoxItem { Parent = MiddleBox.ListBox, Label = { Text = Assist.Text("不用", "Nothing") }, Item = 0 };
            new DXListBoxItem { Parent = MiddleBox.ListBox, Label = { Text = Assist.Text("上马 / 下马", "Mount / dismount") }, Item = Assist.MiddleMount };
            for (int key = 1; key <= Assist.MiddleSpellKeys; key++)
                new DXListBoxItem { Parent = MiddleBox.ListBox, Label = { Text = Assist.Text($"放技能键 {key} 的技能", $"Cast spell key {key}") }, Item = key };
            MiddleBox.SelectedItemChanged += (o, e) =>
            {
                if (Updating || MiddleBox.SelectedItem is not int value || Assist.Settings.MiddleMouse == value) return;
                Assist.Set(s => s.MiddleMouse = value);
            };

            int buttonsY = game.Location.Y + game.Size.Height + 12;
            Button(tab, Assist.Text("画面与按键设置", "Graphics and keys"), ColumnRight, buttonsY, 136,
                Assist.Text("打开游戏设置：分辨率、全屏、界面缩放、帧率、按键", "Opens the game settings: resolution, full screen, scale, frame rate, keys"))
                .MouseClick += (o, e) => GameScene.Game.ConfigBox.Visible = true;
            Button(tab, Assist.Text("小退（回到选人）", "Back to characters"), ColumnRight + ColumnWidth - 136, buttonsY, 136,
                Assist.Text("马上回到选择角色（战斗中 10 秒内不行）", "Goes back to the character list at once (not within 10 seconds of a fight)"))
                .MouseClick += (o, e) => QuickLogout();

            int offY = operation.Location.Y + operation.Size.Height + 10;
            CommonOffLabel = Text(tab, Assist.Text("这台服务器没有开放大补帖的常用功能。", "This server has turned the assist's common options off."), ColumnLeft, offY, Color.Orange);
            DisplayOffLabel = CommonOffLabel;
        }

        private DXNumberBox Percent(DXControl parent, int x, int y, Func<AssistSettings, int> get, Action<AssistSettings, int> set)
        {
            DXNumberBox box = Number(parent, x, y, 0, 90);
            box.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || get(Assist.Settings) == (int)box.Value) return;
                Assist.Set(s => set(s, (int)box.Value));
            };
            return box;
        }

        private DXNumberBox QuitBox, HealBox;
        private AssistTable<ClientAutoPotionLink> PotionTable;
        public AssistTable<ClientAutoPotionLink> PotionsTable => PotionTable;

        /// <summary>保护: scrolls, going back to the characters and the Taoist's heal when health is low; the server's potion rows.</summary>
        private void BuildProtect()
        {
            DXTab tab = ProtectTab;
            int L = AssistGroup.Left, width = tab.Size.Width - 2 * ColumnLeft, R = L + 280;
            AssistGroup low = Group(tab, Assist.Text("血量低时（0 = 不用）", "When health is low (0 = off)"), ColumnLeft, 10, width, Rows(2, 2 * 16 + 6));
            int y = AssistGroup.Top;
            Text(low, Assist.Text("回城卷：生命低于 %", "Town scroll below %"), L, y + 2);
            TownBox = Percent(low, L + 150, y, s => s.TownHpPercent, (s, v) => s.TownHpPercent = v);
            Text(low, Assist.Text("随机卷：生命低于 %", "Random scroll below %"), R, y + 2);
            RandomBox = Percent(low, R + 150, y, s => s.RandomHpPercent, (s, v) => s.RandomHpPercent = v);
            y += 24;
            Text(low, Assist.Text("自动小退：生命低于 %", "Leave below %"), L, y + 2).Hint =
                Assist.Text("回到选人；战斗中游戏不让小退，会等脱离战斗 10 秒后再退", "Back to characters; the game refuses it within 10 s of a fight, so it waits");
            QuitBox = Percent(low, L + 150, y, s => s.QuitHpPercent, (s, v) => s.QuitHpPercent = v);
            LowHpBox = SimpleOption(low, R, y, Assist.Text("道士加血：低于 %", "Taoist heal below %"), (s, v) => s.LowHpHeal = v);
            LowHpBox.Hint = Assist.Text("先隐身（学了的话），再治疗自己到高出 30 点（至少八成）；要服务器开放职业辅助", "Hides first (if learnt), then heals to 30 points more (at least 80%)");
            HealBox = Number(low, R + 150, y, 10, 90);
            HealBox.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || Assist.Settings.HealHpPercent == (int)HealBox.Value) return;
                Assist.Set(s => s.HealHpPercent = (int)HealBox.Value);
            };
            y += 28;
            Text(low, Assist.Text("先用回城卷，地图不让回城或没有回城卷再用随机卷；随机后血没再掉就不再随机；", "Town scroll first, random if not allowed; random again only after more damage;"), L, y, Color.Gray);
            y += 16;
            Text(low, Assist.Text("死亡、安全区、和 NPC 对话时都不用。", "never while dead, in a safe zone or talking to an NPC."), L, y, Color.Gray);

            int top = low.Location.Y + low.Size.Height + 14;
            AssistGroup potions = Group(tab, Assist.Text("自动喝药（服务器执行）", "Auto potions (done by the server)"), ColumnLeft, top, width, AssistGroup.Top + 22 + 8 * 18 + 36);
            PotionTable = new AssistTable<ClientAutoPotionLink>(potions, new Rectangle(L, AssistGroup.Top, width - 2 * L, 22 + 8 * 18),
                new AssistTable<ClientAutoPotionLink>.Column { Title = "#", Width = 30, Text = p => (p.Slot + 1).ToString() },
                new AssistTable<ClientAutoPotionLink>.Column { Title = Assist.Text("药品", "Potion"), Width = 190, Text = p => PotionName(p) },
                new AssistTable<ClientAutoPotionLink>.Column { Title = Assist.Text("生命低于", "Health below"), Width = 100, Text = p => p.LinkInfoIndex > 0 && p.Health > 0 ? p.Health.ToString("#,##0") : "" },
                new AssistTable<ClientAutoPotionLink>.Column { Title = Assist.Text("魔法低于", "Mana below"), Width = 100, Text = p => p.LinkInfoIndex > 0 && p.Mana > 0 ? p.Mana.ToString("#,##0") : "" },
                new AssistTable<ClientAutoPotionLink>.Column { Title = Assist.Text("启用", "On"), Width = 50, Text = p => p.LinkInfoIndex > 0 && p.Enabled ? "√" : "" });
            Button(potions, Assist.Text("自动喝药设置", "Auto potions"), L, AssistGroup.Top + PotionTable.Size.Height + 8, 110,
                Assist.Text("改药品和血量线；「按最大值」一键设好红蓝（智能喝红、喝蓝）也在那里", "Change the rows there; one click sets them from your maximum health and mana"))
                .MouseClick += (o, e) => GameScene.Game.AutoPotionBox.Visible = true;
            Text(potions, Assist.Text("智能喝红、喝蓝：在设置里选「按最大值」，升级后血量线跟着变。", "Smart rows follow your maximum health and mana."), L + 120, AssistGroup.Top + PotionTable.Size.Height + 10, Color.Gray);

            ProtectOffLabel = Text(tab, Assist.Text("这台服务器没有开放大补帖的保护功能。", "This server has turned the assist's protection off."), ColumnLeft, potions.Location.Y + potions.Size.Height + 6, Color.Orange);
        }

        private static string PotionName(ClientAutoPotionLink link)
        {
            if (link.LinkInfoIndex <= 0) return Assist.Text("（空）", "(empty)");
            return Globals.ItemInfoList?.Binding?.FirstOrDefault(x => x.Index == link.LinkInfoIndex)?.ItemName ?? "?";
        }

        /// <summary>The server's potion rows as the potion window holds them (8 rows; empty ones too).</summary>
        private void RefreshPotions()
        {
            if (PotionTable == null) return;
            var links = GameScene.Game?.AutoPotionBox?.Links;
            var rows = Enumerable.Range(0, Globals.MaxAutoPotionCount).Select(i => links != null && i < links.Length && links[i] != null ? links[i] : new ClientAutoPotionLink { Slot = i }).ToList();
            PotionTable.SetItems(rows);
        }

        /// <summary>辅助: the class's automatic skills, amulets and poison, the timed skill and practice.</summary>
        private void BuildClass()
        {
            DXTab tab = ClassTab;
            int L = AssistGroup.Left, width = tab.Size.Width - 2 * ColumnLeft;
            AssistGroup skills = Group(tab, Assist.Text("自动技能（只列出已学会的）", "Automatic skills (learnt ones only)"), ColumnLeft, 10, width, 132);
            SkillList = new DXControl { Parent = skills, Location = new Point(L, AssistGroup.Top), Size = new Size(width - 2 * L, 110), PassThrough = true };

            AssistGroup items = Group(tab, Assist.Text("护身符、毒药和宠物", "Amulets, poison and pets"), ColumnLeft, skills.Location.Y + skills.Size.Height + 14, width, Rows(3));
            int right = L + width / 2;
            int y = AssistGroup.Top;
            AmuletBox = SimpleOption(items, L, y, Assist.Text("护身符用完自动换上", "Refill amulets"), (s, v) => s.AutoAmulet = v);
            PoisonBox = SimpleOption(items, right, y, Assist.Text("毒药用完自动换上", "Refill poison"), (s, v) => s.AutoPoison = v);
            y += 22;
            AlternateBox = SimpleOption(items, L, y, Assist.Text("红绿毒交替", "Green and red by turns"), (s, v) => s.PoisonAlternate = v);
            PetBuffBox = SimpleOption(items, right, y, Assist.Text("给宠物也放（勾了的盾和猛虎）", "Pets too (ticked shields)"), (s, v) => s.PetBuffs = v);
            y += 22;
            DodgeBox = SimpleOption(items, L, y, Assist.Text("自动躲避（法师、道士）", "Dodge (wizard, taoist)"), (s, v) => s.Dodge = v);
            Text(items, Assist.Text("道士加血在「保护」页。", "Taoist heal: Protection page."), right, y, Color.Gray);
            DodgeBox.Hint = Assist.Text("战斗中怪贴身时，停手就往离怪远的空格退一步", "In a fight, steps away from a monster next to you while you are idle");

            AssistGroup timed = Group(tab, Assist.Text("定时技能和练技能", "Timed skills and practice"), ColumnLeft, items.Location.Y + items.Size.Height + 14, width, Rows(3, 2 * 16 + 4));
            y = AssistGroup.Top;
            for (int row = 0; row < Assist.TimedRows; row++)
            {
                int index = row, x = L + (row % 2) * 287, ry = y + (row / 2) * 24;
                Text(timed, Assist.Text($"定时{row + 1}", $"#{row + 1}"), x, ry + 1);
                DXComboBox box = TimedBoxes[row] = new DXComboBox { Parent = timed, Location = new Point(x + 44, ry), Size = new Size(118, DXComboBox.DefaultNormalHeight) };
                box.SelectedItemChanged += (o, e) =>
                {
                    if (Updating) return;
                    MagicType type = box.SelectedItem is MagicType m ? m : MagicType.None;
                    if (Assist.TimedRow(index).Skill != type) Assist.SetTimedRow(index, type, null);
                };
                DXNumberBox seconds = TimedSecondsBoxes[row] = Number(timed, x + 168, ry, 1, 3600);
                seconds.ValueTextBox.ValueChanged += (o, e) =>
                {
                    if (Updating || Assist.TimedRow(index).Seconds == (int)seconds.Value) return;
                    Assist.SetTimedRow(index, null, (int)seconds.Value);
                };
                Text(timed, Assist.Text("秒", "s"), x + 252, ry + 1);
            }
            y += 48;
            // P6-11 自动练技能
            Text(timed, Assist.Text("练技能", "Practise"), L, y + 1);
            PracticeBox = new DXComboBox { Parent = timed, Location = new Point(L + 56, y), Size = new Size(160, DXComboBox.DefaultNormalHeight) };
            PracticeBox.SelectedItemChanged += (o, e) =>
            {
                if (Updating) return;
                MagicType type = PracticeBox.SelectedItem is MagicType m ? m : MagicType.None;
                if (Assist.Settings.PracticeSkill != type) Assist.Set(s => s.PracticeSkill = type);
            };
            Text(timed, Assist.Text("每隔（秒）", "every (s)"), L + 230, y + 1);
            PracticeSecondsBox = Number(timed, L + 305, y, 1, 3600);
            PracticeSecondsBox.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || Assist.Settings.PracticeSeconds == (int)PracticeSecondsBox.Value) return;
                Assist.Set(s => s.PracticeSeconds = (int)PracticeSecondsBox.Value);
            };
            PracticeLevelLabel = Text(timed, "", L + 395, y + 1, Color.LightGreen);
            y += 26;
            Text(timed, Assist.Text("像按键一样放；buff 等你停手再放；练攻击技能要选中一只怪，练到 3 级停；", "Cast as their keys would; attack spells practise on the selected monster, up to level 3;"), L, y, Color.Gray);
            y += 16;
            Text(timed, Assist.Text("打怪的技能要选中身边的怪；定时技能只能选对自己放的。", "fight skills need a selected monster next to you."), L, y, Color.Gray);

            ClassOffLabel = Text(tab, Assist.Text("这台服务器没有开放大补帖的职业辅助。", "This server has turned the assist's class help off."), ColumnLeft, timed.Location.Y + timed.Size.Height + 10, Color.Orange);
        }

        private DXTextBox Line(DXControl parent, int x, int y, int width, Action<AssistSettings, string> set)
        {
            DXTextBox box = new DXTextBox { Parent = parent, Border = true, BorderColour = Constants.PrimaryColour, Location = new Point(x, y), Size = new Size(width, 18) };
            box.TextBox.MaxLength = 80;
            box.InputTextChanged += (o, e) => { if (!Updating) Assist.SetQuietly(s => set(s, box.TextBox.Text)); };
            return box;
        }

        /// <summary>聊天: whispers, shouting, and the server's own player commands one click each.</summary>
        private void BuildChat()
        {
            DXTab tab = ChatTab;
            int L = AssistGroup.Left, width = tab.Size.Width - 2 * ColumnLeft;
            AssistGroup whisper = Group(tab, Assist.Text("私聊", "Whispers"), ColumnLeft, 10, width, Rows(3));
            int y = AssistGroup.Top;
            SoundBox = SimpleOption(whisper, L, y, Assist.Text("来私聊时响一声", "A sound when a whisper comes in"), (s, v) => s.WhisperSound = v);
            y += 22;
            ReplyBox = SimpleOption(whisper, L, y, Assist.Text("自动回复（同一个人 5 分钟一次）：", "Answer automatically (once per person per 5 min):"), (s, v) => s.AutoReply = v);
            y += 22;
            ReplyTextBox = Line(whisper, L + 17, y, 400, (s, v) => s.ReplyText = v);

            AssistGroup shout = Group(tab, Assist.Text("喊话", "Shout"), ColumnLeft, whisper.Location.Y + whisper.Size.Height + 14, width, Rows(2));
            y = AssistGroup.Top;
            ShoutBox = SimpleOption(shout, L, y, Assist.Text("自动喊话，每隔（秒，至少 60）", "Shout every (seconds, at least 60)"), (s, v) => s.AutoShout = v);
            ShoutSecondsBox = Number(shout, L + 290, y - 1, 1, 3600);
            ShoutSecondsBox.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || Assist.Settings.ShoutSeconds == (int)ShoutSecondsBox.Value) return;
                Assist.Set(s => s.ShoutSeconds = (int)ShoutSecondsBox.Value);
            };
            y += 22;
            ShoutTextBox = Line(shout, L + 17, y, 400, (s, v) => s.ShoutText = v);
            ChatOffLabel = Text(tab, Assist.Text("这台服务器没有开放自动回复和自动喊话。", "This server has turned automatic replies and shouts off."), ColumnLeft, shout.Location.Y + shout.Size.Height + 4, Color.Orange);

            AssistGroup commands = Group(tab, Assist.Text("常用命令（「允许」「屏蔽」类点一下切换；结果看聊天框）", "Commands (the answer is in the chat box)"),
                ColumnLeft, shout.Location.Y + shout.Size.Height + 26, width, Rows(6, 2));
            BuildCommands(commands);
        }

        private void BuildCommands(DXControl box)
        {
            int L = AssistGroup.Left;
            int y = AssistGroup.Top;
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
                Button(box, name, L + (i % 4) * 140, y + (i / 4) * 26, 132, hint + "（" + command + "）").MouseClick += (o, e) => Send(command);
            }
            LeaveGuildButton = Button(box, Assist.Text("退出行会", "Leave guild"), L + 3 * 140, y + 26, 132,
                Assist.Text("3 秒内连点两下才退出（@退出行会）", "Click twice within 3 seconds to leave (@退出行会)"));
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
            y += 2 * 26 + 8;
            Text(box, Assist.Text("允许重置伙伴的几级技能（再点一下取消）：", "Let a reset item change the companion's skill of level:"), L, y + 2);
            y += 22;
            int[] levels = { 3, 5, 7, 10, 11, 13, 15 };
            for (int i = 0; i < levels.Length; i++)
            {
                int level = levels[i];
                Button(box, level.ToString(), L + i * 54, y, 48,
                    Assist.Text($"用伙伴技能重置道具时，允许改 {level} 级的技能（@宠物技能{level}）", $"A reset item may change the level {level} skill (@EnableLevel{level})"))
                    .MouseClick += (o, e) => Send("@宠物技能" + level);
            }
        }

        /// <summary>记录: this login's counters, the notes and the system message log.</summary>
        private void BuildRecords()
        {
            DXTab tab = RecordTab;
            int L = AssistGroup.Left, width = tab.Size.Width - 2 * ColumnLeft;
            AssistGroup stats = Group(tab, Assist.Text("统计（这次登录）", "Counters (this login)"), ColumnLeft, 10, width, Rows(3, 4));
            StatsLabel = Text(stats, "", L, AssistGroup.Top);
            Button(stats, Assist.Text("清零", "Reset"), width - 60 - L, AssistGroup.Top, 60).MouseClick += (o, e) => { Assist.ResetStats(); NextStats = DateTime.MinValue; };

            int y = stats.Location.Y + stats.Size.Height + 14;
            AssistGroup notes = Group(tab, Assist.Text("便签和系统消息", "Notes and system messages"), ColumnLeft, y, width, tab.Size.Height - y - 10);
            y = AssistGroup.Top;
            NotesHeading = Text(notes, Assist.Text("便签（只存在这台电脑上，每个角色一份）", "Notes (kept on this computer, one per character)"), L, y);
            // P6-13: the same box shows the system message log (read-only) at the click of a button.
            LogButton = Button(notes, Assist.Text("系统消息记录", "System messages"), width - L - 96, y - 2, 96,
                Assist.Text("系统提示、公告最近 300 条；全部记录在游戏目录的 System Logs.txt", "The last 300 system messages; all of them in System Logs.txt in the game folder"));
            LogButton.MouseClick += (o, e) => ShowLog(!ShowingLog);
            LogBox = new DXCheckBox { Parent = notes, Location = new Point(width - L - 96 - 110, y), Hint = Assist.Text("关掉后不再记新的系统消息", "Off: new system messages are not kept") };
            DXLabel logLabel = new DXLabel { Parent = notes, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White, Text = Assist.Text("记录系统消息", "Keep them"), Location = new Point(LogBox.Location.X + 17, y), Hint = LogBox.Hint };
            logLabel.MouseClick += (o, e) => LogBox.Checked = !LogBox.Checked;
            LogBox.CheckedChanged += (o, e) => { if (!Updating) Assist.Set(s => s.LogSystem = LogBox.Checked); };
            y += 22;
            NotesBox = new DXTextBox
            {
                Parent = notes, Border = true, BorderColour = Constants.PrimaryColour, BackColour = Color.Black,
                TextBox = { Multiline = true, AcceptsReturn = true },
                Location = new Point(L, y), Size = new Size(width - 2 * L, notes.Size.Height - y - 8), MaxLength = 2000,
            };
            NotesBox.InputTextChanged += (o, e) => { if (!Updating && !ShowingLog) Assist.SetQuietly(s => s.Notes = NotesBox.TextBox.Text, shoutText: false); };
        }

        public override void Process()
        {
            base.Process();
            if (!IsVisible || StatsLabel == null || CEnvir.Now < NextStats) return;
            NextStats = CEnvir.Now.AddSeconds(1);
            if (ProtectTab.IsVisible) RefreshPotions(); // the potion window may have changed a row
            TimeSpan time = Assist.StatsSince == DateTime.MinValue ? TimeSpan.Zero : CEnvir.Now - Assist.StatsSince;
            double minutes = Math.Max(1, time.TotalMinutes);
            StatsLabel.Text = Assist.Text(
                $"{(int)time.TotalHours} 小时 {time.Minutes} 分 | 经验（含道具、任务） {Assist.StatsExperience:#,##0}（每分钟 {Assist.StatsExperience / minutes:#,##0}）\n金币增加 {Assist.StatsGold:#,##0}（每分钟 {Assist.StatsGold / minutes:#,##0}，含交易、邮件、卖出）\n杀怪 {Assist.StatsKills:#,##0}（每分钟 {Assist.StatsKills / minutes:#,##0}，组队分到经验的也算） | 赏金 {Assist.StatsHuntGold:#,##0}（每分钟 {Assist.StatsHuntGold / minutes:#,##0}）",
                $"{(int)time.TotalHours} h {time.Minutes} min | XP {Assist.StatsExperience:#,##0} ({Assist.StatsExperience / minutes:#,##0}/min)\nGold gained {Assist.StatsGold:#,##0} ({Assist.StatsGold / minutes:#,##0}/min, trades, mail and sales included)\nKills {Assist.StatsKills:#,##0} ({Assist.StatsKills / minutes:#,##0}/min, group kills included) | Hunt gold {Assist.StatsHuntGold:#,##0} ({Assist.StatsHuntGold / minutes:#,##0}/min)");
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
            NotesHeading.Text = log ? Assist.Text("系统消息记录（最近 300 条，新的在上面，只读）", "System messages (last 300, newest first)")
                                    : Assist.Text("便签（只存在这台电脑上，每个角色一份）", "Notes (kept on this computer, one per character)");
        }

        private static void Send(string command)
        {
            if (GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return;
            CEnvir.Enqueue(new C.Chat { Text = command, LinkedItemIndexes = new List<int>() });
        }

        /// <summary>拾取: the item table (alert, not picked up, name hidden, not picked up by the companion), automatic pickup,
        /// skill books, reviving and the default repair.</summary>
        private void BuildItems()
        {
            DXTab tab = ItemsTab;
            int L = AssistGroup.Left, width = tab.Size.Width - 2 * ColumnLeft;
            BuildItemTable(tab, width);

            int y = ItemTable.Location.Y + ItemTable.Size.Height + 14;
            AssistGroup other = Group(tab, Assist.Text("学书、复活和修理", "Books, revive and repair"), ColumnLeft, y, width, Rows(3));
            y = AssistGroup.Top;
            BookBox = SimpleOption(other, L, y, Assist.Text("自动学背包里的新技能书", "Read new skill books in the bag"), (s, v) => s.AutoBooks = v);
            BookBox.Hint = Assist.Text("学过的书不动；学失败书会用掉，和自己读一样；血量低于一半时不读", "Books for known skills are kept; a failed read uses the book up");
            GameOption(other, L + width / 2, y, Assist.Text("修理时默认特修", "Special repair by default"), () => Config.SpecialRepair, v =>
            {
                Config.SpecialRepair = v;
                DXCheckBox open = GameScene.Game?.NPCRepairBox?.SpecialCheckBox; // the repair window reads it only once
                if (open != null && open.Checked != v) open.Checked = v;
            });
            y += 22;
            DeathBox = SimpleOption(other, L, y, Assist.Text("死后自动回城复活，等（秒）", "Revive in town after dying, wait (s)"), (s, v) => s.DeathTown = v);
            DeathBox.Hint = Assist.Text("多等一会儿道士还来得及救（设 0 就来不及）；在副本里会回到城里", "Waiting gives a Taoist time; in an instance you go back to town");
            DeathSecondsBox = Number(other, L + 210, y - 1, 0, 600);
            DeathSecondsBox.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || Assist.Settings.DeathTownSeconds == (int)DeathSecondsBox.Value) return;
                Assist.Set(s => s.DeathTownSeconds = (int)DeathSecondsBox.Value);
            };
            y += 22;
            ItemsOffLabel = Text(other, Assist.Text("这台服务器没有开放大补帖的自动学书和死亡回城。", "This server has turned the assist's book and revive help off."), L, y, Color.Orange);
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

        /// <summary>The learnt automatic skills as tick boxes, three columns; and the timed skill choices.</summary>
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
                foreach (DXComboBox box in TimedBoxes)
                {
                    foreach (DXControl item in box.ListBox.Controls.ToList()) if (item is DXListBoxItem) item.Dispose();
                    new DXListBoxItem { Parent = box.ListBox, Label = { Text = Assist.Text("不用", "Off") }, Item = MagicType.None };
                    foreach (var magic in magics)
                        new DXListBoxItem { Parent = box.ListBox, Label = { Text = magic.Name }, Item = magic.Magic };
                    box.ListBox.SelectItem(null); // the list was rebuilt: select again below
                }
            }
            for (int row = 0; row < Assist.TimedRows; row++)
            {
                var (skill, seconds) = Assist.TimedRow(row);
                if (!Equals(TimedBoxes[row].SelectedItem, skill)) TimedBoxes[row].ListBox.SelectItem(skill);
                TimedSecondsBoxes[row].Value = Math.Clamp(seconds, 1, 3600);
            }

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
            foreach (DXComboBox box in TimedBoxes) box.Enabled = allowed;
            foreach (DXNumberBox box in TimedSecondsBoxes) box.Enabled = allowed;
            PracticeBox.Enabled = PracticeSecondsBox.Enabled = allowed;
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
                QuitBox.Value = Math.Clamp(Assist.Settings.QuitHpPercent, 0, 90);
                HealBox.Value = Math.Clamp(Assist.Settings.HealHpPercent, 10, 90);
                TownBox.Enabled = RandomBox.Enabled = QuitBox.Enabled = protect;
                HealBox.Enabled = Assist.Rules.ClassSkills;
                RefreshPotions();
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

                RefreshMagic();
                RefreshMonsters();
                RefreshItems();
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
