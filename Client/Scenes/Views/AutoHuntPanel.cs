using Client.Controls;
using Client.Envir;
using Library;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

namespace Client.Scenes.Views
{
    /// <summary>
    /// Decision 18 + P6-10 + P6-14: the auto-hunt settings and the start button, shown both in the 大补帖 挂机 page and in
    /// the old auto-hunt window. It only sends the switch and the settings (C.ZZAutoHuntSet); the server does the hunting
    /// and answers with its state (S.ZZAutoHunt).
    /// Left: the spells (one monster, a group, up to three support spells). Right: where (area, spot, patrol) and when.
    /// </summary>
    public sealed class AutoHuntPanel : DXControl
    {
        public const int PanelWidth = 524, PanelHeight = 360;
        public const int MaxPatrolPoints = 8;

        public readonly DXLabel StateLabel, TimeLabel, PatrolLabel;
        public readonly DXComboBox SkillBox, AoeBox, Support1Box, Support2Box, Support3Box;
        public readonly DXNumberBox AoeCountBox, RangeBox, StopHpBox, CenterXBox, CenterYBox, NoExpBox;
        public readonly DXCheckBox KeepDistanceBox, PickupBox;
        public readonly DXButton HereButton, StartButton, PatrolAddButton, PatrolClearButton;
        /// <summary>大补帖 hunt+ (the 「更多」 page): random scrolls, search range, target switch, town return, poison, support gaps, monster lists.</summary>
        public readonly DXCheckBox PlayerRandomBox, BossRandomBox, TownReturnBox, PoisonBox, PushBox, SwordBox;
        public readonly DXNumberBox FewMonstersBox, SearchRangeBox, SwitchBox, Support1SecondsBox, Support2SecondsBox, Support3SecondsBox;
        /// <summary>定时随机 (seconds) and 定时特修 (minutes); only usable where the server allows them.</summary>
        public readonly DXNumberBox TimedRandomBox, RepairBox;
        public bool TimedRandomAllowed { get; private set; }
        public bool RepairAllowed { get; private set; }
        public readonly DXTextBox SkipMonstersBox, PreferMonstersBox;
        public readonly DXButton MoreButton;
        /// <summary>The controls of the first page and of the 「更多」 page (one page shows at a time).</summary>
        public readonly List<DXControl> MainParts, MoreParts;
        public bool ShowingMore { get; private set; }
        public bool Active { get; private set; }
        public bool Allowed { get; private set; }
        /// <summary>The patrol points as they will be sent (the server checks them against the map).</summary>
        public readonly List<Point> PatrolPoints = new();
        private MagicType SavedSkill, SavedAoe, SavedSupport1, SavedSupport2, SavedSupport3;
        /// <summary>The panel's own controls (for the layout check).</summary>
        public IReadOnlyList<DXControl> Parts => Controls.ToList();
        private bool TimeLimited;
        private long TimeLeft;
        private DateTime TimeLeftAt;
        private DateTime NextTimeText;

        /// <summary>Spells that are never support spells (the server refuses them too): passive, switches, moving ones.</summary>
        private static readonly HashSet<MagicType> NoSupport = new()
        {
            MagicType.Swordsmanship, MagicType.SpiritSword, MagicType.WillowDance, MagicType.VineTreeDance,
            MagicType.Thrusting, MagicType.HalfMoon, MagicType.DestructiveSurge, MagicType.FlameSplash,
            MagicType.ShoulderDash, MagicType.Interchange, MagicType.Beckon, MagicType.MassBeckon, MagicType.Teleportation,
            MagicType.GeoManipulation, MagicType.DanceOfSwallow,
        };

        private DXLabel Text(string text, int x, int y, Color? colour = null) => new DXLabel
        {
            Parent = this, Outline = true, OutlineColour = Color.Black, IsControl = false,
            ForeColour = colour ?? Color.AntiqueWhite, Text = text, Location = new Point(x, y),
        };

        private DXNumberBox Number(int x, int y, long min, long max) => new DXNumberBox
        {
            Parent = this, Location = new Point(x, y), Size = new Size(80, 20),
            ValueTextBox = { Size = new Size(40, 18) }, MaxValue = max, MinValue = min, UpButton = { Location = new Point(63, 1) },
        };

        private DXComboBox Combo(int x, int y) => new DXComboBox { Parent = this, Location = new Point(x, y), Size = new Size(170, DXComboBox.DefaultNormalHeight) };

        private DXCheckBox Option(string name, string hint, int x, int y)
        {
            DXCheckBox box = new DXCheckBox { Parent = this, Location = new Point(x, y), Hint = hint };
            DXLabel label = new DXLabel { Parent = this, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White, Text = name, Location = new Point(x + 17, y), Hint = hint };
            label.MouseClick += (o, e) => box.Checked = !box.Checked;
            return box;
        }

        private DXButton Button(string text, int x, int y, int width) => new DXButton
        {
            Parent = this, Label = { Text = text }, ButtonType = ButtonType.SmallButton, Size = new Size(width, DXWindow.SmallButtonHeight), Location = new Point(x, y),
        };

        public AutoHuntPanel()
        {
            Size = new Size(PanelWidth, PanelHeight);
            const int left = 8, combo = 84, right = 272, number = 436;

            StateLabel = Text("", left, 4, Color.Orange);
            int first = Controls.Count;

            // Left: spells
            int y = 28;
            Text(Assist.Text("技能", "Spells"), left, y, Color.Goldenrod);
            y += 22;
            Text(Assist.Text("单怪技能", "One monster"), left, y + 1);
            SkillBox = Combo(combo, y);
            SkillBox.Hint = Assist.Text("一只怪时放；不选就普通攻击", "Cast at a lone monster; none: hit only");
            y += 26;
            Text(Assist.Text("群怪技能", "Group"), left, y + 1);
            AoeBox = Combo(combo, y);
            AoeBox.Hint = Assist.Text("目标身边 2 格内的怪够数量时改放这个", "Cast instead when enough monsters stand within 2 cells of the target");
            y += 26;
            Text(Assist.Text("怪数达到", "From monsters"), left, y + 2);
            AoeCountBox = Number(combo, y, 2, 10);
            AoeCountBox.Value = 3;
            y += 30;
            Text(Assist.Text("辅助技能", "Support"), left, y, Color.Goldenrod);
            y += 22;
            Support1Box = Combo(combo, y);
            Text("1", left + 60, y + 1);
            y += 26;
            Support2Box = Combo(combo, y);
            Text("2", left + 60, y + 1);
            y += 26;
            Support3Box = Combo(combo, y);
            Text("3", left + 60, y + 1);
            y += 26;
            Text(Assist.Text("buff 身上没有就放；治愈术血低于七成放；", "Buffs when missing; heal below 70% health;"), left, y, Color.Gray);
            y += 16;
            Text(Assist.Text("召唤没宝宝时放；其他每 30 秒一次", "summons with no pet; others every 30 s"), left, y, Color.Gray);

            // Right: where and when
            y = 28;
            Text(Assist.Text("范围和巡逻", "Area and patrol"), right, y, Color.Goldenrod);
            y += 22;
            Text(Assist.Text("范围（格，0 = 不限）", "Area (cells, 0: any)"), right, y + 2);
            RangeBox = Number(number, y, 0, 50);
            y += 26;
            Text(Assist.Text("挂机地点 X / Y（0 = 开始的位置）", "Spot X / Y (0: where you start)"), right, y + 2);
            y += 20;
            Text("X", right, y + 2);
            CenterXBox = Number(right + 12, y, 0, 2000);
            Text("Y", right + 98, y + 2);
            CenterYBox = Number(right + 110, y, 0, 2000);
            HereButton = Button(Assist.Text("现在位置", "Here"), right + 196, y, 56);
            HereButton.MouseClick += (o, e) =>
            {
                if (GameScene.Game?.User == null) return;
                CenterXBox.Value = GameScene.Game.User.CurrentLocation.X;
                CenterYBox.Value = GameScene.Game.User.CurrentLocation.Y;
            };
            y += 28;
            Text(Assist.Text("巡逻点", "Patrol"), right, y + 1);
            PatrolAddButton = Button(Assist.Text("加现在位置", "Add here"), right + 56, y, 80);
            PatrolAddButton.Hint = Assist.Text($"最多 {MaxPatrolPoints} 个；没怪时按顺序走这些点，循环巡逻；有巡逻点时不用挂机地点", $"Up to {MaxPatrolPoints}; walked in turn while no monster is in reach");
            PatrolAddButton.MouseClick += (o, e) =>
            {
                if (GameScene.Game?.User == null || PatrolPoints.Count >= MaxPatrolPoints) return;
                Point here = GameScene.Game.User.CurrentLocation;
                if (PatrolPoints.Count > 0 && PatrolPoints[^1] == here) return;
                PatrolPoints.Add(here);
                PaintPatrol();
            };
            PatrolClearButton = Button(Assist.Text("清空", "Clear"), right + 142, y, 50);
            PatrolClearButton.MouseClick += (o, e) => { PatrolPoints.Clear(); PaintPatrol(); };
            y += 24;
            PatrolLabel = new DXLabel
            {
                Parent = this, Outline = true, OutlineColour = Color.Black, IsControl = false, ForeColour = Color.LightSkyBlue,
                AutoSize = false, Location = new Point(right, y), Size = new Size(PanelWidth - right - 4, 32),
            };
            y += 36;
            Text(Assist.Text("生命低于 % 停止", "Stop below health %"), right, y + 2);
            StopHpBox = Number(number, y, 0, 90);
            StopHpBox.Value = 30;
            y += 26;
            Text(Assist.Text("没经验多少秒换地方", "Move on after s without XP"), right, y + 2);
            NoExpBox = Number(number, y, 0, 3600);
            NoExpBox.Hint = Assist.Text("0 = 不换。巡逻时去下一个点；没限定范围时用随机卷；限定了就在范围里换个地方", "0: never. Patrol: next point; no area: random scroll; else elsewhere in the area");
            y += 26;
            KeepDistanceBox = Option(Assist.Text("远程：怪贴身先跑开再放", "Ranged: back off, then cast"),
                Assist.Text("跑开两格（没地方就一格），法师和道士不勾也会；要选了技能、蓝够时才退", "Runs two cells away (one without room); Wizards and Taoists always do; only with a spell and enough mana"), right, y);
            y += 22;
            PickupBox = Option(Assist.Text("挂机时捡东西（按拾取设置）", "Pick up items (pickup settings)"),
                Assist.Text("身边没有贴身的怪时走过去捡；捡不起来的（包满、太重、别人的）不再去", "Walks to items when no monster is next to you"), right, y);
            MainParts = Controls.Skip(first).ToList();

            // The 「更多」 page.
            first = Controls.Count;
            const int moreNumber = 176;
            y = 28;
            Text(Assist.Text("随机、换目标和回城", "Random, target and town"), left, y, Color.Goldenrod);
            y += 22;
            PlayerRandomBox = Option(Assist.Text("遇人随机", "Random on a player"),
                Assist.Text("看到不是你队友的玩家就用随机卷换个地方", "A player not in your group in view: random scroll"), left, y);
            y += 22;
            BossRandomBox = Option(Assist.Text("Boss 随机", "Random on a boss"),
                Assist.Text("看到 Boss 就用随机卷换个地方", "A boss in view: random scroll"), left, y);
            y += 24;
            Text(Assist.Text("怪少于（只）随机", "Random below monsters"), left, y + 2);
            FewMonstersBox = Number(moreNumber, y, 0, 20);
            FewMonstersBox.Hint = Assist.Text("附近能打的怪少于这么多只就随机；0 = 不用", "Fewer huntable monsters near than this: random scroll; 0: off");
            y += 26;
            Text(Assist.Text("检测范围（格，0 = 默认）", "Search range (0: default)"), left, y + 2);
            SearchRangeBox = Number(moreNumber, y, 0, 30);
            SearchRangeBox.Hint = Assist.Text("多远的怪和东西会去打、去捡；0 = 服务器的默认", "How far monsters and items are looked for; 0: the server's");
            y += 26;
            Text(Assist.Text("多少秒没打死换目标", "Switch target after s"), left, y + 2);
            SwitchBox = Number(moreNumber, y, 0, 600);
            SwitchBox.Hint = Assist.Text("打一只怪这么久还没打死就换附近另一只；0 = 不换", "A target not killed this long: another one near; 0: never");
            y += 26;
            TownReturnBox = Option(Assist.Text("自动回城（药用完或背包满）", "Town when out of potions or bag full"),
                Assist.Text("开始时带着的红药或蓝药用完、或背包满了：用回城卷回城，然后停止挂机", "Potions you started with run out, or the bag is full: town scroll, then stop"), left, y);
            y += 22;
            PoisonBox = Option(Assist.Text("自动上毒（道士，施毒术）", "Auto poison (Taoist)"),
                Assist.Text("目标身上没有你毒符的那种毒时先放施毒术（辅助页勾了「红绿毒轮流」就两种都上）", "Poison Dust when the target lacks your poison (both kinds with \"by turns\" on the class page)"), left, y);
            y += 24;
            Text(Assist.Text("定时随机（秒，0 = 不用）", "Random every s (0: off)"), left, y + 2);
            TimedRandomBox = Number(moreNumber, y, 0, 3600);
            y += 26;
            Text(Assist.Text("定时特修（分，0 = 不用）", "Repair every min (0: off)"), left, y + 2);
            RepairBox = Number(moreNumber, y, 0, 600);
            y += 26;
            Text(Assist.Text("随机只在范围是 0、不巡逻时起作用，", "Random only with area 0 and no patrol,"), left, y, Color.Gray);
            y += 16;
            Text(Assist.Text("用背包里的随机卷；没有就提示一下", "using random scrolls from the bag"), left, y, Color.Gray);

            y = 28;
            Text(Assist.Text("辅助技能间隔（秒，0 = 默认）", "Support gaps (s, 0: default)"), right, y, Color.Goldenrod);
            y += 22;
            Text(Assist.Text("辅助技能 1", "Support 1"), right, y + 2);
            Support1SecondsBox = Number(number, y, 0, 3600);
            y += 26;
            Text(Assist.Text("辅助技能 2", "Support 2"), right, y + 2);
            Support2SecondsBox = Number(number, y, 0, 3600);
            y += 26;
            Text(Assist.Text("辅助技能 3", "Support 3"), right, y + 2);
            Support3SecondsBox = Number(number, y, 0, 3600);
            y += 24;
            Text(Assist.Text("buff、治愈、召唤：最少隔这么久；", "Buffs, heals, summons: at most this often;"), right, y, Color.Gray);
            y += 16;
            Text(Assist.Text("其他的：每隔这么久放一次", "others once every gap"), right, y, Color.Gray);
            y += 22;
            Text(Assist.Text("怪物（名字用 ; 分开）", "Monsters (names, ; between)"), right, y, Color.Goldenrod);
            y += 22;
            Text(Assist.Text("不打", "Never"), right, y + 1);
            SkipMonstersBox = NamesBox(right + 44, y);
            SkipMonstersBox.Hint = Assist.Text("这些怪不打", "Never attack these");
            y += 26;
            Text(Assist.Text("优先", "First"), right, y + 1);
            PreferMonstersBox = NamesBox(right + 44, y);
            PreferMonstersBox.Hint = Assist.Text("附近有这些怪时先打它们", "Attack these first when near");
            y += 30;
            PushBox = Option(Assist.Text("被怪堵住时推开怪", "Push monsters away when blocked"),
                Assist.Text("战士用野蛮冲撞，法师用抗拒火环，道士用空拳刀法（要学会、蓝够）；推几次还出不去就先不推，下次被堵住再试",
                            "Shoulder Dash, Repulsion or Combat Kick (learned, enough mana); gives up after a few tries until blocked again"), right, y);
            PushBox.Checked = true;
            y += 20;
            SwordBox = Option(Assist.Text("自动用剑法（战士、刺客）", "Use the sword skills"),
                Assist.Text("学会的都用。战士：莲月、翔空、烈火，怪多用十方斩和半月，排成一线用刺杀；刺客：四花。双莲月连招和隔位刺杀按辅助的职业页", "All learnt ones: the Warrior's swords by the monsters around, the Assassin's flowers. The combo and the stab from two cells follow the class page"), right, y);
            SwordBox.Checked = true;
            MoreParts = Controls.Skip(first).ToList();
            foreach (DXControl part in MoreParts) part.Visible = false;

            MoreButton = Button(Assist.Text("更多…", "More…"), PanelWidth - 78, 2, 70);
            MoreButton.MouseClick += (o, e) => ShowMore(!ShowingMore);

            TimeLabel = Text("", left, PanelHeight - 48, Color.LightGreen);
            Text(CEnvir.Language.AutoHuntHint, left, PanelHeight - 30, Color.Gray);

            StartButton = new DXButton
            {
                Parent = this,
                Label = { Text = CEnvir.Language.AutoHuntStart },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(90, DXWindow.SmallButtonHeight),
            };
            StartButton.Location = new Point(PanelWidth - StartButton.Size.Width - 8, PanelHeight - StartButton.Size.Height - 8);
            StartButton.MouseClick += (o, e) => Send(!Active);

            // IsVisible, not Visible: inside the 大补帖 the panel sits on a tab and its own Visible never changes, so the
            // lists were never filled there. IsVisible changes when the window opens or the tab is chosen.
            IsVisibleChanged += (o, e) => { if (IsVisible) FillSkills(); };
            PaintPatrol();
            Paint();
        }

        private DXTextBox NamesBox(int x, int y)
        {
            DXTextBox box = new DXTextBox { Parent = this, Border = true, BorderColour = Constants.PrimaryColour, Location = new Point(x, y), Size = new Size(PanelWidth - x - 8, 18) };
            box.TextBox.MaxLength = 600;
            return box;
        }

        /// <summary>Shows the 「更多」 page (or the first page again).</summary>
        public void ShowMore(bool more)
        {
            ShowingMore = more;
            foreach (DXControl part in MainParts) part.Visible = !more;
            foreach (DXControl part in MoreParts) part.Visible = more;
            MoreButton.Label.Text = more ? Assist.Text("返回", "Back") : Assist.Text("更多…", "More…");
        }

        private void PaintPatrol() =>
            PatrolLabel.Text = PatrolPoints.Count == 0 ? Assist.Text("（没有巡逻点）", "(no patrol points)")
                : string.Join(" → ", PatrolPoints.Select(p => $"{p.X},{p.Y}"));

        private static void Fill(DXComboBox box, IEnumerable<Library.SystemModels.MagicInfo> magics, string none, MagicType saved)
        {
            foreach (DXControl item in box.ListBox.Controls.ToList()) if (item is DXListBoxItem) item.Dispose();
            new DXListBoxItem { Parent = box.ListBox, Label = { Text = none }, Item = MagicType.None };
            foreach (var magic in magics)
                new DXListBoxItem { Parent = box.ListBox, Label = { Text = magic.Name }, Item = magic.Magic };
            box.ListBox.SelectItem(saved);
            if (box.SelectedItem == null) box.ListBox.SelectItem(MagicType.None);
        }

        /// <summary>The user's skills (the server refuses the ones that do not fit a box).</summary>
        public void FillSkills()
        {
            var magics = GameScene.Game?.User?.Magics.Keys.OrderBy(m => m.Name).ToList() ?? new List<Library.SystemModels.MagicInfo>();
            Fill(SkillBox, magics, CEnvir.Language.AutoHuntNoSkill, SavedSkill);
            Fill(AoeBox, magics, Assist.Text("（不用）", "(none)"), SavedAoe);
            var support = magics.Where(m => !NoSupport.Contains(m.Magic)).ToList();
            Fill(Support1Box, support, Assist.Text("（不用）", "(none)"), SavedSupport1);
            Fill(Support2Box, support, Assist.Text("（不用）", "(none)"), SavedSupport2);
            Fill(Support3Box, support, Assist.Text("（不用）", "(none)"), SavedSupport3);
        }

        private static MagicType Chosen(DXComboBox box) => box.SelectedItem is MagicType type ? type : MagicType.None;

        public C.ZZAutoHuntSet Settings(bool active) => new C.ZZAutoHuntSet
        {
            Active = active,
            Skill = Chosen(SkillBox),
            Range = (int)RangeBox.Value,
            StopHpPercent = (int)StopHpBox.Value,
            CenterX = (int)CenterXBox.Value,
            CenterY = (int)CenterYBox.Value,
            NoExpSeconds = (int)NoExpBox.Value,
            KeepDistance = KeepDistanceBox.Checked,
            Pickup = PickupBox.Checked,
            AoeSkill = Chosen(AoeBox),
            AoeCount = (int)AoeCountBox.Value,
            Support1 = Chosen(Support1Box),
            Support2 = Chosen(Support2Box),
            Support3 = Chosen(Support3Box),
            Patrol = string.Join(";", PatrolPoints.Select(p => $"{p.X},{p.Y}")),
            PlayerRandom = PlayerRandomBox.Checked,
            BossRandom = BossRandomBox.Checked,
            FewMonsters = (int)FewMonstersBox.Value,
            SearchRange = (int)SearchRangeBox.Value,
            SwitchSeconds = (int)SwitchBox.Value,
            TownReturn = TownReturnBox.Checked,
            Poison = PoisonBox.Checked,
            Support1Seconds = (int)Support1SecondsBox.Value,
            Support2Seconds = (int)Support2SecondsBox.Value,
            Support3Seconds = (int)Support3SecondsBox.Value,
            SkipMonsters = SkipMonstersBox.TextBox.Text ?? "",
            PreferMonsters = PreferMonstersBox.TextBox.Text ?? "",
            RandomSeconds = (int)TimedRandomBox.Value,
            RepairMinutes = (int)RepairBox.Value,
            NoPush = !PushBox.Checked,
            NoSwords = !SwordBox.Checked,
            SwordCombo = Assist.HuntFlags.Combo,
            Stab = Assist.HuntFlags.Stab,
            PoisonBoth = Assist.HuntFlags.PoisonBoth,
        };

        private void Send(bool active)
        {
            // 跑不停 sends moves, and any move the server gets stops the hunt: starting it ends the auto run.
            if (active && GameScene.Game != null) GameScene.Game.AutoRun = false;
            CEnvir.Enqueue(Settings(active));
        }

        public void Update(S.ZZAutoHunt p)
        {
            Active = p.Active;
            Allowed = p.Allowed;
            SavedSkill = p.Skill;
            SavedAoe = p.AoeSkill;
            SavedSupport1 = p.Support1;
            SavedSupport2 = p.Support2;
            SavedSupport3 = p.Support3;
            RangeBox.Value = p.Range;
            StopHpBox.Value = p.StopHpPercent;
            CenterXBox.Value = p.CenterX;
            CenterYBox.Value = p.CenterY;
            NoExpBox.Value = p.NoExpSeconds;
            AoeCountBox.Value = Math.Clamp(p.AoeCount <= 0 ? 3 : p.AoeCount, 2, 10);
            KeepDistanceBox.Checked = p.KeepDistance;
            PickupBox.Checked = p.Pickup;
            PatrolPoints.Clear();
            foreach (string part in (p.Patrol ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] xy = part.Split(',');
                if (xy.Length == 2 && int.TryParse(xy[0], out int x) && int.TryParse(xy[1], out int y) && PatrolPoints.Count < MaxPatrolPoints) PatrolPoints.Add(new Point(x, y));
            }
            PaintPatrol();
            PlayerRandomBox.Checked = p.PlayerRandom;
            BossRandomBox.Checked = p.BossRandom;
            FewMonstersBox.Value = Math.Clamp(p.FewMonsters, 0, 20);
            SearchRangeBox.Value = Math.Clamp(p.SearchRange, 0, 30);
            SwitchBox.Value = Math.Clamp(p.SwitchSeconds, 0, 600);
            TownReturnBox.Checked = p.TownReturn;
            PoisonBox.Checked = p.Poison;
            PushBox.Checked = !p.NoPush;
            SwordBox.Checked = !p.NoSwords;
            Support1SecondsBox.Value = Math.Clamp(p.Support1Seconds, 0, 3600);
            Support2SecondsBox.Value = Math.Clamp(p.Support2Seconds, 0, 3600);
            Support3SecondsBox.Value = Math.Clamp(p.Support3Seconds, 0, 3600);
            // An older server sends no lists: keep what is typed.
            if (p.SkipMonsters != null) SkipMonstersBox.TextBox.Text = p.SkipMonsters;
            if (p.PreferMonsters != null) PreferMonstersBox.TextBox.Text = p.PreferMonsters;
            TimedRandomBox.Value = Math.Clamp(p.RandomSeconds, 0, 3600);
            RepairBox.Value = Math.Clamp(p.RepairMinutes, 0, 600);
            TimedRandomAllowed = p.TimedRandomAllowed;
            RepairAllowed = p.RepairAllowed;
            TimedRandomBox.Enabled = TimedRandomAllowed;
            RepairBox.Enabled = RepairAllowed;
            TimedRandomBox.Hint = TimedRandomAllowed
                ? Assist.Text("每隔这么久用一张随机卷换个地方（最少 30 秒；打怪时等打完；任何一次随机都重新计时）", "A random scroll this often (at least 30 s; not mid-fight)")
                : Assist.Text("这台服务器没有开放定时随机", "Not allowed on this server");
            RepairBox.Hint = RepairAllowed
                ? Assist.Text($"每隔这么久花金币特修身上的装备，不用找 NPC（最少 5 分钟；价格是 NPC 特修的 {p.RepairCostPercent}%；开始挂机时先修一次）",
                              $"Special repair of worn items for gold this often (at least 5 min; {p.RepairCostPercent}% of the NPC price)")
                : Assist.Text("这台服务器没有开放定时特修", "Not allowed on this server");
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
