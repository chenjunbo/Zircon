using Client.Controls;
using Client.Envir;
using Client.Models;
using Library;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace Client.Scenes.Views
{
    /// <summary>
    /// 大补帖 fourth round: the 保护 page laid out as the old assistants have it. 智能喝红 / 智能喝蓝 (the server picks the potion
    /// from the bag); the eight auto potion rows edited here (the same rows as the potion window, done by the server); and
    /// 其他: the town and random scrolls (which one, below what health), going back to the characters and the Taoist's heal,
    /// all in health points.
    /// </summary>
    public sealed partial class AssistDialog
    {
        private DXCheckBox SmartHpBox, SmartHpSyncBox, SmartMpBox, SmartMpSyncBox;
        private DXNumberBox SmartHpValue, SmartMpValue;
        private DXCheckBox TownOnBox, RandomOnBox, QuitOnBox, LowHpBox;
        private DXComboBox TownItemBox, RandomItemBox;
        private DXNumberBox TownBox, RandomBox, QuitBox, HealBox;
        private DXLabel ProtectOffLabel;
        private string ScrollListKey, PotionListKey;

        /// <summary>One auto potion row on the page: on, health below, mana below, the potion.</summary>
        private sealed class PotionLine
        {
            public DXCheckBox On;
            public DXNumberBox Health, Mana;
            public DXComboBox Potion;
        }
        private readonly PotionLine[] PotionLines = new PotionLine[Globals.MaxAutoPotionCount];

        public DXCheckBox SmartHealthBox => SmartHpBox;
        public DXCheckBox SmartHealthSyncBox => SmartHpSyncBox;
        public DXNumberBox SmartHealthValue => SmartHpValue;
        public DXComboBox TownScrollBox => TownItemBox;
        public DXNumberBox TownHealthBox => TownBox;
        public int PotionRowCount => PotionLines.Count(l => l != null);
        public DXLabel ProtectOffText => ProtectOffLabel;
        public DXTab ProtectPage => ProtectTab;

        private DXCheckBox TickOption(DXControl parent, int x, int y, string name, string hint, Action<AssistSettings, bool> set)
        {
            DXCheckBox box = SimpleOption(parent, x, y, name, set);
            box.Hint = hint;
            return box;
        }

        private DXNumberBox Points(DXControl parent, int x, int y, Func<AssistSettings, int> get, Action<AssistSettings, int> set)
        {
            DXNumberBox box = Number(parent, x, y, 0, 1_000_000);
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
            int L = AssistGroup.Left, width = tab.Size.Width - 2 * ColumnLeft;

            // 智能喝红 / 智能喝蓝
            AssistGroup red = Group(tab, Assist.Text("智能喝红", "Smart health potions"), ColumnLeft, 10, ColumnWidth, Rows(2));
            AssistGroup blue = Group(tab, Assist.Text("智能喝蓝", "Smart mana potions"), ColumnRight, 10, ColumnWidth, Rows(2));
            int y = AssistGroup.Top;
            string smartHint = Assist.Text("低于这个值时服务器从背包里挑药喝：补得不超过缺的最大的那种；都太大时喝最小的", "Below it the server drinks from the bag: the biggest potion that does not overfill; else the smallest");
            SmartHpBox = TickOption(red, L, y + 2, Assist.Text("HP保持值：", "Keep health at:"), smartHint, (s, v) => s.SmartHpOn = v);
            SmartHpValue = Number(red, L + 130, y, 0, 1_000_000);
            SmartHpValue.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || (!Assist.Settings.SmartHpSync && Assist.Settings.SmartHp == (int)SmartHpValue.Value)) return;
                Assist.Set(s => { s.SmartHp = (int)SmartHpValue.Value; s.SmartHpSync = false; s.SmartHpOn = s.SmartHp > 0; }); // a number typed by hand: no longer the maximum, and wanted
                ShowSmartTicks();
            };
            SmartMpBox = TickOption(blue, L, y + 2, Assist.Text("MP保持值：", "Keep mana at:"), smartHint, (s, v) => s.SmartMpOn = v);
            SmartMpValue = Number(blue, L + 130, y, 0, 1_000_000);
            SmartMpValue.ValueTextBox.ValueChanged += (o, e) =>
            {
                if (Updating || (!Assist.Settings.SmartMpSync && Assist.Settings.SmartMp == (int)SmartMpValue.Value)) return;
                Assist.Set(s => { s.SmartMp = (int)SmartMpValue.Value; s.SmartMpSync = false; s.SmartMpOn = s.SmartMp > 0; });
                ShowSmartTicks();
            };
            y += 24;
            string syncHint = Assist.Text("保持值就是最大值，升级、加减血上限时跟着变；缺的够一瓶药才喝，不浪费", "The line is the maximum and follows it; drinks only when a potion fits what is missing");
            SmartHpSyncBox = TickOption(red, L, y + 2, Assist.Text("保持与最大HP值自动同步", "Follow the maximum health"), syncHint, (s, v) => { s.SmartHpSync = v; if (v) s.SmartHpOn = true; else s.SmartHp = MapObject.User?.Stats[Stat.Health] ?? s.SmartHp; }); // the number shown stays
            SmartMpSyncBox = TickOption(blue, L, y + 2, Assist.Text("保持与最大MP值自动同步", "Follow the maximum mana"), syncHint, (s, v) => { s.SmartMpSync = v; if (v) s.SmartMpOn = true; else s.SmartMp = MapObject.User?.Stats[Stat.Mana] ?? s.SmartMp; });

            foreach (DXCheckBox box in new[] { SmartHpBox, SmartHpSyncBox, SmartMpBox, SmartMpSyncBox }) box.CheckedChanged += (o, e) => { if (!Updating) ShowSmartTicks(); };

            // 自动喝药: the eight rows of the potion window, done by the server
            int top = red.Location.Y + red.Size.Height + 10;
            AssistGroup potions = Group(tab, Assist.Text("自动喝药（服务器执行，先于智能喝药）", "Auto potions (done by the server, before the smart ones)"), ColumnLeft, top, width, Rows(Globals.MaxAutoPotionCount, 20));
            y = AssistGroup.Top;
            Text(potions, Assist.Text("HP低于", "Health below"), L + 22, y, Color.Gray);
            Text(potions, Assist.Text("MP低于", "Mana below"), L + 108, y, Color.Gray);
            Text(potions, Assist.Text("使用消耗道具", "Potion"), L + 194, y, Color.Gray);
            y += 20;
            for (int i = 0; i < PotionLines.Length; i++)
            {
                int slot = i, ry = y + i * 22;
                var line = PotionLines[i] = new PotionLine
                {
                    On = new DXCheckBox { Parent = potions, Location = new Point(L, ry + 2) },
                    Health = Number(potions, L + 22, ry, 0, 50000),
                    Mana = Number(potions, L + 108, ry, 0, 50000),
                    Potion = new DXComboBox { Parent = potions, Location = new Point(L + 194, ry), Size = new Size(150, DXComboBox.DefaultNormalHeight) },
                };
                line.On.CheckedChanged += (o, e) => { if (!Updating) EditPotionRow(slot, r => r.EnabledCheckBox.Checked = line.On.Checked); };
                line.Health.ValueTextBox.ValueChanged += (o, e) => { if (!Updating) EditPotionRow(slot, r => r.HealthTargetBox.Value = line.Health.Value); };
                line.Mana.ValueTextBox.ValueChanged += (o, e) => { if (!Updating) EditPotionRow(slot, r => r.ManaTargetBox.Value = line.Mana.Value); };
                line.Potion.SelectedItemChanged += (o, e) =>
                {
                    if (Updating) return;
                    int index = line.Potion.SelectedItem is int v ? v : 0;
                    EditPotionRow(slot, r =>
                    {
                        r.ItemCell.QuickInfo = index > 0 ? Globals.ItemInfoList?.Binding?.FirstOrDefault(x => x.Index == index) : null;
                        r.SendUpdate();
                    });
                };
            }
            int bx = L + 360, by = AssistGroup.Top + 20;
            Button(potions, Assist.Text("按比例一键设置", "Set by percent"), bx, by, 170,
                Assist.Text("第 1 行喝红、第 2 行喝蓝，按最大值的比例（在药水窗口里改比例），升级后跟着变", "Row 1 health and row 2 mana at a percent of the maximum; they follow it"))
                .MouseClick += (o, e) => GameScene.Game?.AutoPotionBox?.QuickSet(Assist.Settings.PotionQuickPercent);
            Button(potions, Assist.Text("按缺血一键设置", "Set by missing"), bx, by + 26, 170,
                Assist.Text("背包里每种药一行：缺的够这瓶药才喝，大的先喝", "One row per potion in the bag: drunk when what is missing fits it, bigger first"))
                .MouseClick += (o, e) => GameScene.Game?.AutoPotionBox?.QuickSetMissing();
            Button(potions, Assist.Text("药水窗口…", "Potion window…"), bx, by + 52, 170,
                Assist.Text("原来的自动喝药窗口：排顺序、按比例或缺血跟着最大值变", "The auto potion window: order, rows that follow the maximum"))
                .MouseClick += (o, e) => { if (GameScene.Game?.AutoPotionBox != null) GameScene.Game.AutoPotionBox.Visible = true; };
            Text(potions, Assist.Text("从上往下第一行合适的就喝；", "The first row that matches is drunk;"), bx, by + 84, Color.Gray);
            Text(potions, Assist.Text("药品可选背包里的药。", "potions from the bag."), bx, by + 100, Color.Gray);

            // 其他: scrolls, back to characters, Taoist heal
            top = potions.Location.Y + potions.Size.Height + 10;
            AssistGroup other = Group(tab, Assist.Text("其他（血量）", "Other (health)"), ColumnLeft, top, width, Rows(2));
            int R = L + width / 2;
            y = AssistGroup.Top;
            TownOnBox = new DXCheckBox { Parent = other, Location = new Point(L, y + 2), Hint = Assist.Text("血低于后面的值时用回城卷（地图不让回城时，勾了随机卷就用随机卷）", "Below the number: a town scroll (where town is not allowed, a random one if that is ticked)") };
            TownOnBox.CheckedChanged += (o, e) => { if (!Updating) Assist.Set(s => s.TownOn = TownOnBox.Checked); };
            TownItemBox = ScrollBox(other, L + 18, y, (s, v) => s.TownItem = v);
            Text(other, Assist.Text("低于", "below"), L + 142, y + 2);
            TownBox = Points(other, L + 190, y, s => s.TownHp, (s, v) => s.TownHp = v);
            RandomOnBox = new DXCheckBox { Parent = other, Location = new Point(R, y + 2), Hint = Assist.Text("血低于后面的值时用随机卷；随机后血没再掉就不再用", "Below the number: a random scroll; again only after more damage") };
            RandomOnBox.CheckedChanged += (o, e) => { if (!Updating) Assist.Set(s => s.RandomOn = RandomOnBox.Checked); };
            RandomItemBox = ScrollBox(other, R + 18, y, (s, v) => s.RandomItem = v);
            Text(other, Assist.Text("低于", "below"), R + 142, y + 2);
            RandomBox = Points(other, R + 190, y, s => s.RandomHp, (s, v) => s.RandomHp = v);
            y += 24;
            QuitOnBox = TickOption(other, L, y + 2, Assist.Text("自动下线 当HP低于", "Leave below"),
                Assist.Text("回到选人；战斗中游戏不让小退，会等脱离战斗 10 秒后再退", "Back to characters; the game refuses it within 10 s of a fight, so it waits"), (s, v) => s.QuitOn = v);
            QuitBox = Points(other, L + 190, y, s => s.QuitHp, (s, v) => s.QuitHp = v);
            LowHpBox = TickOption(other, R, y + 2, Assist.Text("道士加血 当HP低于", "Taoist heal below"),
                Assist.Text("先隐身（学了的话），再治疗自己到高出最大值的三成（至少八成）；要服务器开放职业辅助", "Hides first (if learnt), then heals 30% of the maximum higher (at least 80%)"), (s, v) => s.LowHpHeal = v);
            HealBox = Points(other, R + 190, y, s => s.HealHp, (s, v) => s.HealHp = v);

            ProtectOffLabel = Text(tab, Assist.Text("这台服务器没有开放大补帖的保护功能（智能喝药、卷轴、下线）。", "This server has turned the assist's protection off."), ColumnLeft, other.Location.Y + other.Size.Height + 6, Color.Orange);
        }

        private DXComboBox ScrollBox(DXControl parent, int x, int y, Action<AssistSettings, int> set)
        {
            DXComboBox box = new DXComboBox { Parent = parent, Location = new Point(x, y), Size = new Size(120, DXComboBox.DefaultNormalHeight),
                Hint = Assist.Text("先用选的这种；背包里没有时用同类的别的卷", "This one first; another of the kind when it is not in the bag") };
            box.SelectedItemChanged += (o, e) => { if (!Updating) Assist.Set(s => set(s, box.SelectedItem is int v ? v : 0)); };
            return box;
        }

        /// <summary>Changes a row of the potion window (which sends it to the server), as editing it there would.</summary>
        private void EditPotionRow(int slot, Action<AutoPotionRow> change)
        {
            var rows = GameScene.Game?.AutoPotionBox?.Rows;
            if (rows == null || slot >= rows.Length || rows[slot] == null || GameScene.Game.Observer) return;
            change(rows[slot]);
        }

        /// <summary>The potions a row may choose: those in the bag and the companion's bag, and the row's own.</summary>
        private static List<ItemInfo> PotionChoices()
        {
            var user = MapObject.User;
            var list = (GameScene.Game?.Inventory ?? []).Concat(GameScene.Game?.Companion?.InventoryArray ?? [])
                .Where(i => i?.Info != null && i.Info.ItemType == ItemType.Consumable && i.Info.CanAutoPot && i.Info.Shape == 0
                            && (i.Info.Stats[Stat.Health] > 0 || i.Info.Stats[Stat.Mana] > 0))
                .Select(i => i.Info).ToList();
            var rows = GameScene.Game?.AutoPotionBox?.Rows;
            if (rows != null) list.AddRange(rows.Where(r => r?.ItemCell?.QuickInfo != null).Select(r => r.ItemCell.QuickInfo));
            return list.Distinct().OrderBy(x => x.Stats[Stat.Health] > 0 ? 0 : 1).ThenBy(x => x.Stats[Stat.Health] + x.Stats[Stat.Mana]).ToList();
        }

        /// <summary>The rows as the potion window holds them now (it may have been changed there).</summary>
        private void RefreshPotionRows()
        {
            var rows = GameScene.Game?.AutoPotionBox?.Rows;
            if (rows == null || PotionLines[0] == null) return;
            var choices = PotionChoices();
            string key = string.Join(",", choices.Select(x => x.Index));
            // Not while one of the lists is open (it would be emptied under the mouse): the next refresh does it.
            if (key != PotionListKey && !PotionLines.Any(l => l.Potion.Showing))
            {
                PotionListKey = key;
                foreach (PotionLine line in PotionLines)
                {
                    foreach (DXControl item in line.Potion.ListBox.Controls.ToList()) if (item is DXListBoxItem) item.Dispose();
                    new DXListBoxItem { Parent = line.Potion.ListBox, Label = { Text = Assist.Text("（空）", "(empty)") }, Item = 0 };
                    foreach (ItemInfo info in choices)
                        new DXListBoxItem { Parent = line.Potion.ListBox, Label = { Text = info.ItemName }, Item = info.Index };
                }
            }
            bool was = Updating;
            Updating = true;
            try
            {
                // The smart lines that follow the maximum show it (a level up, a buff).
                UserObject user = MapObject.User;
                if (user != null && Assist.Settings.SmartHpSync && DXTextBox.ActiveTextBox != SmartHpValue.ValueTextBox) SmartHpValue.Value = user.Stats[Stat.Health];
                if (user != null && Assist.Settings.SmartMpSync && DXTextBox.ActiveTextBox != SmartMpValue.ValueTextBox) SmartMpValue.Value = user.Stats[Stat.Mana];
                for (int i = 0; i < PotionLines.Length && i < rows.Length; i++)
                {
                    PotionLine line = PotionLines[i];
                    AutoPotionRow row = rows[i];
                    if (row == null) continue;
                    line.On.Checked = row.EnabledCheckBox.Checked;
                    // Not while the player is typing in the box.
                    if (DXTextBox.ActiveTextBox != line.Health.ValueTextBox && line.Health.Value != row.HealthTargetBox.Value) line.Health.Value = row.HealthTargetBox.Value;
                    if (DXTextBox.ActiveTextBox != line.Mana.ValueTextBox && line.Mana.Value != row.ManaTargetBox.Value) line.Mana.Value = row.ManaTargetBox.Value;
                    int index = row.ItemCell.QuickInfo?.Index ?? 0;
                    if (!Equals(line.Potion.SelectedItem, index)) line.Potion.ListBox.SelectItem(index);
                }
            }
            finally { Updating = was; }
        }

        /// <summary>The smart potion ticks as they work: 自动同步 is ticked only while the line itself is on (ticked beside an
        /// unticked 保持值 it looked on, and nothing was drunk: user 2026-12-29).</summary>
        private void ShowSmartTicks()
        {
            var s = Assist.Settings;
            bool was = Updating;
            Updating = true;
            try
            {
                SmartHpBox.Checked = s.SmartHpOn;
                SmartHpSyncBox.Checked = s.SmartHpOn && s.SmartHpSync;
                SmartMpBox.Checked = s.SmartMpOn;
                SmartMpSyncBox.Checked = s.SmartMpOn && s.SmartMpSync;
            }
            finally { Updating = was; }
        }

        private void RefreshProtect()
        {
            var s = Assist.Settings;
            bool protect = Assist.Rules.Protect;
            UserObject user = MapObject.User;

            var scrolls = Globals.ItemInfoList?.Binding?.Where(x => x.ItemType == ItemType.Consumable
                && (x.Shape == Assist.TownTeleportShape || x.Shape == Assist.RandomTeleportShape) && !string.IsNullOrEmpty(x.ItemName)).OrderBy(x => x.Index).ToList() ?? new List<ItemInfo>();
            string key = string.Join(",", scrolls.Select(x => x.Index));
            if (key != ScrollListKey)
            {
                ScrollListKey = key;
                foreach (var (box, shape) in new[] { (TownItemBox, Assist.TownTeleportShape), (RandomItemBox, Assist.RandomTeleportShape) })
                {
                    foreach (DXControl item in box.ListBox.Controls.ToList()) if (item is DXListBoxItem) item.Dispose();
                    new DXListBoxItem { Parent = box.ListBox, Label = { Text = shape == Assist.TownTeleportShape ? Assist.Text("回城卷（任意）", "Town (any)") : Assist.Text("随机卷（任意）", "Random (any)") }, Item = 0 };
                    foreach (ItemInfo info in scrolls.Where(x => x.Shape == shape))
                        new DXListBoxItem { Parent = box.ListBox, Label = { Text = info.ItemName }, Item = info.Index };
                }
            }
            if (!Equals(TownItemBox.SelectedItem, s.TownItem)) TownItemBox.ListBox.SelectItem(scrolls.Any(x => x.Index == s.TownItem) ? s.TownItem : 0);
            if (!Equals(RandomItemBox.SelectedItem, s.RandomItem)) RandomItemBox.ListBox.SelectItem(scrolls.Any(x => x.Index == s.RandomItem) ? s.RandomItem : 0);

            ShowSmartTicks();
            SmartHpValue.Value = s.SmartHpSync && user != null ? user.Stats[Stat.Health] : Math.Max(0, s.SmartHp);
            SmartMpValue.Value = s.SmartMpSync && user != null ? user.Stats[Stat.Mana] : Math.Max(0, s.SmartMp);
            TownOnBox.Checked = s.TownOn;
            RandomOnBox.Checked = s.RandomOn;
            QuitOnBox.Checked = s.QuitOn;
            LowHpBox.Checked = s.LowHpHeal;
            TownBox.Value = Math.Max(0, s.TownHp);
            RandomBox.Value = Math.Max(0, s.RandomHp);
            QuitBox.Value = Math.Max(0, s.QuitHp);
            HealBox.Value = s.HealHp > 0 ? s.HealHp : (user != null ? user.Stats[Stat.Health] / 2 : 0); // never set: half the maximum

            SmartHpBox.ReadOnly = SmartHpSyncBox.ReadOnly = SmartMpBox.ReadOnly = SmartMpSyncBox.ReadOnly = !protect;
            TownOnBox.ReadOnly = RandomOnBox.ReadOnly = QuitOnBox.ReadOnly = !protect;
            SmartHpValue.Enabled = SmartMpValue.Enabled = TownBox.Enabled = RandomBox.Enabled = QuitBox.Enabled = protect;
            TownItemBox.Enabled = RandomItemBox.Enabled = protect;
            LowHpBox.ReadOnly = !Assist.Rules.ClassSkills;
            HealBox.Enabled = Assist.Rules.ClassSkills;
            ProtectOffLabel.Visible = !protect;
            RefreshPotionRows();
        }
    }
}
