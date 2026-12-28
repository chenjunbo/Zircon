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
    /// <summary>大补帖 third round: the 魔法 and 怪物 pages (tables of the learnt spells and of every monster).</summary>
    public sealed partial class AssistDialog
    {
        private AssistTable<ClientUserMagic> MagicTable;
        private DXComboBox MagicItemBox;
        private DXLabel MagicItemLabel, MagicOffLabel;
        private string MagicListKey, MagicItemListKey;

        private AssistTable<MonsterInfo> MonsterTable;
        private DXTextBox MonsterSearchBox, LookBox;
        private DXCheckBox BossOnlyBox;
        private DXLabel LookLabel;
        private int MonsterListCount = -1;
        private string MonsterFilter = "";

        public AssistTable<ClientUserMagic> SpellTable => MagicTable;
        public AssistTable<MonsterInfo> MonstersTable => MonsterTable;
        public DXTextBox MonsterSearch => MonsterSearchBox;

        private static string Tick(bool on) => on ? "√" : "";

        /// <summary>魔法: every learnt spell with its level and key; whether it keeps hitting a player or a monster it hit
        /// (only spells that remember a target); the amulet or poison put on before it is cast.</summary>
        private void BuildMagic()
        {
            DXTab tab = MagicTab;
            int width = tab.Size.Width - 2 * ColumnLeft;
            static bool Lockable(ClientUserMagic m) => Assist.LockableSpells.Contains(m.Info.Magic);
            MagicTable = new AssistTable<ClientUserMagic>(tab, new Rectangle(ColumnLeft, 8, width, 22 + 18 * 18),
                new AssistTable<ClientUserMagic>.Column { Title = Assist.Text("魔法名称", "Spell"), Width = 150, Text = m => m.Info.Name },
                new AssistTable<ClientUserMagic>.Column { Title = Assist.Text("等级", "Level"), Width = 44, Text = m => m.Level.ToString(),
                    Colour = m => m.Level >= CEnvir.MagicMaxLevel ? Color.Gold : Color.AntiqueWhite },
                new AssistTable<ClientUserMagic>.Column { Title = Assist.Text("快捷键", "Key"), Width = 70, Text = Assist.SpellKeyText },
                new AssistTable<ClientUserMagic>.Column
                {
                    Title = Assist.Text("锁人", "Lock players"), Width = 52,
                    Hint = Assist.Text("打过的玩家记住，鼠标移开还打他（只对会记住目标的技能；队友和安全区里不锁）", "Keeps hitting the player it hit (spells that remember a target)"),
                    Applies = Lockable, Get = m => Assist.Settings.MagicLockPlayer.TryGetValue(m.Info.Magic, out bool on) ? on : Assist.Settings.LockPlayers,
                    Set = (m, v) => Assist.Set(s => s.MagicLockPlayer[m.Info.Magic] = v),
                },
                new AssistTable<ClientUserMagic>.Column
                {
                    Title = Assist.Text("锁怪", "Lock monsters"), Width = 52,
                    Hint = Assist.Text("打过的怪记住，鼠标移开还打它（游戏原来就这样，可以单独关掉）", "Keeps hitting the monster it hit (the game's way; can be turned off)"),
                    Applies = Lockable, Get = m => !Assist.Settings.MagicLockMonster.TryGetValue(m.Info.Magic, out bool on) || on,
                    Set = (m, v) => Assist.Set(s => { if (v) s.MagicLockMonster.Remove(m.Info.Magic); else s.MagicLockMonster[m.Info.Magic] = false; }),
                },
                new AssistTable<ClientUserMagic>.Column
                {
                    Title = Assist.Text("自动", "Auto"), Width = 44,
                    Hint = Assist.Text("由大补帖自动放（和「辅助」页的自动技能是同一个）", "Cast by the assist (the same as on the Class page)"),
                    Applies = m => Assist.ClassPageSkills.Contains(m.Info.Magic), Get = m => Assist.Settings.AutoSkills.Contains(m.Info.Magic),
                    Set = (m, v) => Assist.Set(s => { s.AutoSkills.Remove(m.Info.Magic); if (v) s.AutoSkills.Add(m.Info.Magic); }),
                },
                new AssistTable<ClientUserMagic>.Column { Title = Assist.Text("毒符设定", "Amulet / poison"), Width = 150, Text = m => MagicItemName(m.Info.Magic) });

            int y = MagicTable.Location.Y + MagicTable.Size.Height + 10;
            MagicItemLabel = Text(tab, Assist.Text("选中的技能放之前换上：", "Before the selected spell, put on:"), ColumnLeft, y + 1);
            MagicItemBox = new DXComboBox { Parent = tab, Location = new Point(ColumnLeft + 160, y), Size = new Size(200, DXComboBox.DefaultNormalHeight) };
            MagicItemBox.SelectedItemChanged += (o, e) =>
            {
                if (Updating || MagicTable.Selected == null) return;
                MagicType type = MagicTable.Selected.Info.Magic;
                int index = MagicItemBox.SelectedItem is int i ? i : 0;
                int now = Assist.Settings.MagicItem.TryGetValue(type, out int v) ? v : 0;
                if (index == now) return;
                Assist.Set(s => { if (index <= 0) s.MagicItem.Remove(type); else s.MagicItem[type] = index; });
            };
            MagicTable.SelectedChanged += m => RefreshMagicItem();
            y += 24;
            Text(tab, Assist.Text("背包里有选的护身符或毒药、而身上戴的不是它时，先换上再放（召唤用普通符、施毒术换红绿毒）。", "With the chosen one in the bag, it goes on before the spell."), ColumnLeft, y, Color.Gray);
            y += 18;
            MagicOffLabel = Text(tab, Assist.Text("锁人、锁怪要服务器开放常用功能；自动和毒符设定要开放职业辅助。", "Locks need the common options; auto and amulets need the class help."), ColumnLeft, y, Color.Orange);
        }

        private static string MagicItemName(MagicType type)
        {
            if (!Assist.Settings.MagicItem.TryGetValue(type, out int index) || index <= 0) return Assist.Text("未选择", "None");
            return Globals.ItemInfoList?.Binding?.FirstOrDefault(x => x.Index == index)?.ItemName ?? Assist.Text("未选择", "None");
        }

        private void RefreshMagic()
        {
            if (MagicTable == null) return;
            var magics = MapObject.User?.Magics?.Values.Where(m => m?.Info != null).OrderBy(m => m.Info.School).ThenBy(m => m.Info.Index).ToList() ?? new List<ClientUserMagic>();
            string key = string.Join(",", magics.Select(m => m.Info.Index));
            if (key != MagicListKey)
            {
                MagicListKey = key;
                MagicTable.SetItems(magics);
            }
            else MagicTable.Refresh();
            MagicTable.Editable = Assist.Rules.Display;
            MagicOffLabel.Visible = !Assist.Rules.Display || !Assist.Rules.ClassSkills;
            RefreshMagicItem();
        }

        /// <summary>The amulet and poison choices (every amulet and poison in the game data) and the selected spell's choice.</summary>
        private void RefreshMagicItem()
        {
            var items = Globals.ItemInfoList?.Binding?.Where(x => x.ItemType is ItemType.Amulet or ItemType.Poison && !string.IsNullOrEmpty(x.ItemName))
                            .OrderBy(x => x.ItemType).ThenBy(x => x.Shape).ThenBy(x => x.Index).ToList() ?? new List<ItemInfo>();
            string key = string.Join(",", items.Select(x => x.Index));
            if (key != MagicItemListKey)
            {
                MagicItemListKey = key;
                foreach (DXControl item in MagicItemBox.ListBox.Controls.ToList()) if (item is DXListBoxItem) item.Dispose();
                new DXListBoxItem { Parent = MagicItemBox.ListBox, Label = { Text = Assist.Text("未选择", "None") }, Item = 0 };
                foreach (ItemInfo info in items)
                    new DXListBoxItem { Parent = MagicItemBox.ListBox, Label = { Text = info.ItemName }, Item = info.Index };
            }
            ClientUserMagic selected = MagicTable.Selected;
            bool was = Updating;
            Updating = true;
            try
            {
                int index = selected != null && Assist.Settings.MagicItem.TryGetValue(selected.Info.Magic, out int v) ? v : 0;
                if (!Equals(MagicItemBox.SelectedItem, index)) MagicItemBox.ListBox.SelectItem(index);
            }
            finally { Updating = was; }
            MagicItemBox.Enabled = selected != null && Assist.Rules.ClassSkills;
            MagicItemLabel.Text = selected == null ? Assist.Text("先点一个技能，再选放之前换上：", "Click a spell, then choose what goes on first:")
                                                   : Assist.Text($"{selected.Info.Name} 放之前换上：", $"Before {selected.Info.Name}, put on:");
        }

        /// <summary>怪物: every monster with its level, whether it attacks first, can be tamed or is undead; which ones raise the
        /// Boss alert; and the look each is drawn with (only on this screen, e.g. a small one for a big one that slows the game).</summary>
        private void BuildMonsters()
        {
            DXTab tab = MonsterTab;
            int width = tab.Size.Width - 2 * ColumnLeft;
            Text(tab, Assist.Text("搜索", "Search"), ColumnLeft, 9);
            MonsterSearchBox = new DXTextBox { Parent = tab, Border = true, BorderColour = Constants.PrimaryColour, Location = new Point(ColumnLeft + 36, 8), Size = new Size(140, 18) };
            MonsterSearchBox.TextBox.MaxLength = 30;
            MonsterSearchBox.InputTextChanged += (o, e) => { MonsterFilter = MonsterSearchBox.TextBox.Text.Trim(); FillMonsters(); };
            BossOnlyBox = new DXCheckBox { Parent = tab, Location = new Point(ColumnLeft + 190, 9) };
            DXLabel bossOnly = Text(tab, Assist.Text("只看提醒的", "Alerting only"), ColumnLeft + 207, 9, Color.White);
            bossOnly.IsControl = true;
            bossOnly.MouseClick += (o, e) => BossOnlyBox.Checked = !BossOnlyBox.Checked;
            BossOnlyBox.CheckedChanged += (o, e) => FillMonsters();
            Button(tab, Assist.Text("全部还原", "Reset all"), ColumnLeft + width - 90, 6, 90,
                Assist.Text("Boss 提醒和外形替换都回到默认（3 秒内连点两下）", "Boss alerts and looks back to the defaults (click twice within 3 seconds)"))
                .MouseClick += (o, e) => ResetMonsters();

            MonsterTable = new AssistTable<MonsterInfo>(tab, new Rectangle(ColumnLeft, 32, width, 22 + 18 * 18),
                new AssistTable<MonsterInfo>.Column { Title = Assist.Text("怪物名称", "Monster"), Width = 160, Text = m => m.MonsterName,
                    Colour = m => m.IsBoss ? Color.Orange : Color.AntiqueWhite },
                new AssistTable<MonsterInfo>.Column
                {
                    Title = Assist.Text("Boss提醒", "Boss alert"), Width = 64,
                    Hint = Assist.Text("进入视野时在聊天框提示（默认：勾了 Boss 且有经验的怪）", "Tells you when it comes into view (default: bosses that give experience)"),
                    Get = Assist.BossAlertFor,
                    Set = (m, v) => Assist.Set(s => { if (v == Assist.DefaultBossAlert(m)) s.BossAlertMonsters.Remove(m.Index); else s.BossAlertMonsters[m.Index] = v; }),
                },
                new AssistTable<MonsterInfo>.Column { Title = Assist.Text("等级", "Level"), Width = 44, Text = m => m.Level.ToString() },
                new AssistTable<MonsterInfo>.Column { Title = Assist.Text("主动", "Attacks"), Width = 44, Text = m => Tick(Assist.Aggressive(m)),
                    Hint = Assist.Text("会主动攻击人", "Attacks first") },
                new AssistTable<MonsterInfo>.Column { Title = Assist.Text("诱惑", "Tame"), Width = 44, Text = m => Tick(m.CanTame),
                    Hint = Assist.Text("能被诱惑之光收服", "Can be tamed") },
                new AssistTable<MonsterInfo>.Column { Title = Assist.Text("不死", "Undead"), Width = 44, Text = m => Tick(m.Undead),
                    Hint = Assist.Text("不死系（圣言术、驱魔有效）", "Undead") },
                new AssistTable<MonsterInfo>.Column { Title = Assist.Text("外形替换", "Look"), Width = 150, Text = LookName });
            MonsterTable.SelectedChanged += m => RefreshLook();

            int y = MonsterTable.Location.Y + MonsterTable.Size.Height + 10;
            LookLabel = Text(tab, Assist.Text("先点一个怪，", "Click a monster, "), ColumnLeft, y + 1);
            LookBox = new DXTextBox { Parent = tab, Border = true, BorderColour = Constants.PrimaryColour, Location = new Point(ColumnLeft + 250, y), Size = new Size(140, 18) };
            LookBox.TextBox.MaxLength = 30;
            Button(tab, Assist.Text("换成它", "Use it"), ColumnLeft + 398, y - 1, 70, Assist.Text("把选中的怪画成输入的怪的样子（只有自己看到）", "Draws the selected monster as the one typed (only you see it)"))
                .MouseClick += (o, e) => SetLook(LookBox.TextBox.Text.Trim());
            Button(tab, Assist.Text("还原", "Original"), ColumnLeft + 474, y - 1, 70).MouseClick += (o, e) => SetLook(null);
            y += 24;
            Text(tab, Assist.Text("外形替换只改自己看到的样子（名字、血条、打法都不变），可以把卡顿的大怪换成小怪。", "A look changes only what you see; name, health and fighting stay."), ColumnLeft, y, Color.Gray);
        }

        private static string LookName(MonsterInfo info)
        {
            if (!Assist.Settings.MonsterLooks.TryGetValue(info.Index, out int other)) return Assist.Text("原样", "Own");
            return Globals.MonsterInfoList?.Binding?.FirstOrDefault(x => x.Index == other)?.MonsterName ?? Assist.Text("原样", "Own");
        }

        private DateTime ResetArmed;

        private void ResetMonsters()
        {
            if (CEnvir.Now > ResetArmed)
            {
                ResetArmed = CEnvir.Now.AddSeconds(3);
                GameScene.Game?.ReceiveChat(Assist.Text("再点一下「全部还原」，Boss 提醒和外形替换都回到默认。", "Click \"Reset all\" again to reset the alerts and looks."), MessageType.Hint);
                return;
            }
            ResetArmed = DateTime.MinValue;
            var changed = Assist.Settings.MonsterLooks.Keys.ToList();
            Assist.Set(s => { s.BossAlertMonsters.Clear(); s.MonsterLooks.Clear(); });
            foreach (int index in changed) RedrawMonsters(index);
        }

        /// <summary>The selected monster is drawn as the named one (null: its own look); the ones in view change at once.</summary>
        private void SetLook(string name)
        {
            MonsterInfo selected = MonsterTable.Selected;
            if (selected == null || !Assist.Rules.Display) return;
            if (string.IsNullOrEmpty(name))
            {
                Assist.Set(s => s.MonsterLooks.Remove(selected.Index));
                RedrawMonsters(selected.Index);
                return;
            }
            var all = Globals.MonsterInfoList?.Binding?.Where(x => !string.IsNullOrEmpty(x.MonsterName)).ToList() ?? new List<MonsterInfo>();
            MonsterInfo look = all.FirstOrDefault(x => string.Equals(x.MonsterName, name, StringComparison.OrdinalIgnoreCase))
                               ?? all.FirstOrDefault(x => x.MonsterName.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (look == null)
            {
                GameScene.Game?.ReceiveChat(Assist.Text($"[大补帖] 没有叫「{name}」的怪。", $"[Assist] No monster called \"{name}\"."), MessageType.System);
                return;
            }
            Assist.Set(s => { if (look.Index == selected.Index) s.MonsterLooks.Remove(selected.Index); else s.MonsterLooks[selected.Index] = look.Index; });
            RedrawMonsters(selected.Index);
        }

        /// <summary>Monsters of this kind in view take their new look.</summary>
        private static void RedrawMonsters(int monsterIndex)
        {
            var objects = GameScene.Game?.MapControl?.Objects;
            if (objects == null) return;
            foreach (MapObject ob in objects.ToList())
                if (ob is MonsterObject mon && mon.MonsterInfo?.Index == monsterIndex)
                {
                    mon.UpdateLibraries();
                    mon.SetFrame(new ObjectAction(mon.Dead ? MirAction.Dead : MirAction.Standing, mon.Direction, mon.CurrentLocation));
                }
        }

        private void RefreshLook()
        {
            MonsterInfo selected = MonsterTable.Selected;
            LookLabel.Text = selected == null ? Assist.Text("先点一个怪，再输入要换成的怪名：", "Click a monster, then type the look:")
                                              : Assist.Text($"「{selected.MonsterName}」画成：", $"Draw \"{selected.MonsterName}\" as:");
        }

        /// <summary>Shows the monsters matching the search (by level, then name).</summary>
        private void FillMonsters()
        {
            if (MonsterTable == null) return;
            var all = Globals.MonsterInfoList?.Binding;
            MonsterListCount = all?.Count ?? 0;
            IEnumerable<MonsterInfo> list = all?.Where(x => !string.IsNullOrEmpty(x.MonsterName)) ?? Enumerable.Empty<MonsterInfo>();
            if (MonsterFilter.Length > 0) list = list.Where(x => x.MonsterName.Contains(MonsterFilter, StringComparison.OrdinalIgnoreCase));
            if (BossOnlyBox?.Checked == true) list = list.Where(Assist.BossAlertFor);
            MonsterTable.SetItems(list.OrderBy(x => x.Level).ThenBy(x => x.MonsterName));
        }

        private void RefreshMonsters()
        {
            if (MonsterTable == null) return;
            if ((Globals.MonsterInfoList?.Binding?.Count ?? 0) != MonsterListCount) FillMonsters();
            else MonsterTable.Refresh();
            MonsterTable.Editable = Assist.Rules.Display;
            RefreshLook();
        }
    }
}
