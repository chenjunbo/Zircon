using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using Library.SystemModels;
using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using C = Library.Network.ClientPackets;

//Cleaned
namespace Client.Scenes.Views
{
    public sealed class AutoPotionDialog : DXWindow
    {
        #region Properties
        public ClientAutoPotionLink[] Links;

        public AutoPotionRow[] Rows;
        public DXVScrollBar ScrollBar;

        public override WindowType Type => WindowType.AutoPotionBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => true;

        #endregion

        public AutoPotionDialog()
        {
            TitleLabel.Text = CEnvir.Language.AutoPotionTitle;
            HasFooter = true;

            SetClientSize(new Size(280, 398));

            Links = new ClientAutoPotionLink[Globals.MaxAutoPotionCount];
            Rows = new AutoPotionRow[Globals.MaxAutoPotionCount];


            ScrollBar = new DXVScrollBar
            {
                Parent = this,
                Size = new Size(14, ClientArea.Height - 2),
                Location = new Point(ClientArea.Right - 14, ClientArea.Top + 1),
                VisibleSize = ClientArea.Height,
                MaxValue = Rows.Length * 50 - 2

            };
            DXControl panel = new DXControl
            {
                Parent = this,
                Size = new Size(ClientArea.Size.Width - 16, ClientArea.Size.Height),
                Location = ClientArea.Location,
            };
            panel.MouseWheel += ScrollBar.DoMouseWheel;

            for (int i = 0; i < Links.Length; i++)
            {
                AutoPotionRow row;
                Rows[i] = row = new AutoPotionRow
                {
                    Parent = panel,
                    Location = new Point(1, 1 + 50 * i),
                    Index = i,
                };
                row.MouseWheel += ScrollBar.DoMouseWheel;
            }
            ScrollBar.ValueChanged += (o, e) => UpdateLocations();

            // 快速设置: health and mana rows at a percent of the maximum, with the potion that best fills the rest.
            QuickPercentBox = new DXNumberBox
            {
                Parent = this,
                Size = new Size(60, 20),
                ValueTextBox = { Size = new Size(22, 18) },
                MaxValue = 99,
                MinValue = 1,
                Value = Math.Clamp(Assist.Settings.PotionQuickPercent, 1, 99),
                UpButton = { Location = new Point(43, 1) },
            };
            // Footer: [比例 %][70][快速设置][按缺血量], inside the 280 wide client area.
            DXLabel quickLabel = new DXLabel { Parent = this, IsControl = false, Text = CEnvir.Language.AutoPotionQuickPercent };
            quickLabel.Location = new Point(ClientArea.Left + 2, Size.Height - 36);
            QuickPercentBox.Location = new Point(quickLabel.Location.X + quickLabel.Size.Width + 2, Size.Height - 38);
            QuickButton = new DXButton
            {
                Parent = this,
                ButtonType = ButtonType.SmallButton,
                Label = { Text = CEnvir.Language.AutoPotionQuickSet },
                Size = new Size(70, DefaultHeight),
            };
            QuickButton.Location = new Point(QuickPercentBox.Location.X + QuickPercentBox.Size.Width + 4, QuickPercentBox.Location.Y);
            QuickButton.MouseClick += (o, e) => QuickSet((int)QuickPercentBox.Value);
            MissingButton = new DXButton
            {
                Parent = this,
                ButtonType = ButtonType.SmallButton,
                Label = { Text = CEnvir.Language.AutoPotionQuickMissing },
                Hint = CEnvir.Language.AutoPotionQuickMissingHint,
                Size = new Size(76, DefaultHeight),
            };
            MissingButton.Location = new Point(QuickButton.Location.X + QuickButton.Size.Width + 4, QuickButton.Location.Y);
            MissingButton.MouseClick += (o, e) => QuickSetMissing();
        }

        public DXNumberBox QuickPercentBox;
        public DXButton QuickButton, MissingButton;

        /// <summary>The potions the player can drink now, from the bag and the companion's bag.</summary>
        private static System.Collections.Generic.List<ItemInfo> Potions(UserObject user) =>
            (GameScene.Game.Inventory ?? []).Concat(GameScene.Game.Companion?.InventoryArray ?? [])
                .Where(i => i?.Info != null && i.Info.ItemType == ItemType.Consumable
                            && (i.Info.RequiredType != RequiredType.Level || i.Info.RequiredAmount <= user.Level)
                            && (i.Info.Stats[Stat.Health] > 0 || i.Info.Stats[Stat.Mana] > 0))
                .Select(i => i.Info).Distinct().ToList();

        /// <summary>One row: its potion, numbers, on, and how it follows the maximum.</summary>
        private void SetRow(int slot, ItemInfo item, int mode, int healthFollow, int manaFollow, int maxHp, int maxMp)
        {
            AutoPotionRow row = Rows[slot];
            Updating = true;
            row.ItemCell.QuickInfo = item;
            row.HealthTargetBox.Value = PotionPlan.Value(mode, maxHp, healthFollow);
            row.ManaTargetBox.Value = PotionPlan.Value(mode, maxMp, manaFollow);
            row.EnabledCheckBox.Checked = true;
            row.ModeBox.ListBox.SelectItem(mode);
            Updating = false;
            row.StoreFollow(mode, healthFollow, manaFollow);
            row.SendUpdate();
        }

        /// <summary>Rows an earlier quick set filled (they follow the maximum) and this one does not: off, so old rows do not mix in.</summary>
        private void TurnOffOldRows(int from)
        {
            for (int slot = from; slot < Rows.Length; slot++)
            {
                if (!Assist.Settings.PotionRowMode.ContainsKey(slot) || !Rows[slot].EnabledCheckBox.Checked) continue;
                Rows[slot].EnabledCheckBox.Checked = false; // sends the update
            }
        }

        /// <summary>按比例: row 1 for health and row 2 for mana at the percent of the maximum, with the potion that best fills
        /// what is missing there.</summary>
        public void QuickSet(int percent)
        {
            UserObject user = GameScene.Game?.User;
            if (user == null || GameScene.Game.Observer) return;
            percent = Math.Clamp(percent, 1, 99);
            Assist.Settings.PotionQuickPercent = percent;

            var bag = Potions(user);
            int maxHp = user.Stats[Stat.Health], maxMp = user.Stats[Stat.Mana];
            int hpAt = PotionPlan.Threshold(maxHp, percent), mpAt = PotionPlan.Threshold(maxMp, percent);
            ItemInfo hp = PotionPlan.Pick(bag.Where(i => i.Stats[Stat.Health] > 0).Select(i => (i, i.Stats[Stat.Health])), maxHp, hpAt);
            ItemInfo mp = PotionPlan.Pick(bag.Where(i => i.Stats[Stat.Health] == 0).Select(i => (i, i.Stats[Stat.Mana])), maxMp, mpAt);
            if (hp == null && mp == null)
            {
                GameScene.Game.ReceiveChat(CEnvir.Language.AutoPotionQuickNone, MessageType.System);
                return;
            }

            int slot = 0;
            if (hp != null) SetRow(slot++, hp, PotionPlan.Percent, percent, 0, maxHp, maxMp);
            if (mp != null) SetRow(slot++, mp, PotionPlan.Percent, 0, percent, maxHp, maxMp);
            TurnOffOldRows(slot);
            Assist.Save();
            GameScene.Game.ReceiveChat(string.Format(CEnvir.Language.AutoPotionQuickDone, percent,
                hp == null ? "-" : $"{hpAt} {hp.ItemName}",
                mp == null ? "-" : $"{mpAt} {mp.ItemName}"), MessageType.System);
        }

        /// <summary>按缺血量 (缺多少喝什么): one row per potion, the biggest first: missing at least what it heals → drink it.</summary>
        public void QuickSetMissing()
        {
            UserObject user = GameScene.Game?.User;
            if (user == null || GameScene.Game.Observer) return;
            var bag = Potions(user);
            int maxHp = user.Stats[Stat.Health], maxMp = user.Stats[Stat.Mana];
            var hpRows = PotionPlan.MissingRows(bag.Where(i => i.Stats[Stat.Health] > 0).Select(i => (i, i.Stats[Stat.Health])), maxHp, Rows.Length);
            var mpRows = PotionPlan.MissingRows(bag.Where(i => i.Stats[Stat.Health] == 0).Select(i => (i, i.Stats[Stat.Mana])), maxMp, Rows.Length);
            // Leave room for the mana potions: at most half the rows each when both kinds are there.
            if (hpRows.Count + mpRows.Count > Rows.Length)
            {
                int hpTake = Math.Max(Rows.Length - mpRows.Count, Rows.Length / 2);
                hpRows = hpRows.Take(hpTake).ToList();
                mpRows = mpRows.Take(Rows.Length - hpRows.Count).ToList();
            }
            if (hpRows.Count + mpRows.Count == 0)
            {
                GameScene.Game.ReceiveChat(CEnvir.Language.AutoPotionQuickNone, MessageType.System);
                return;
            }

            int slot = 0;
            foreach (var r in hpRows) SetRow(slot++, r.Item, PotionPlan.Missing, r.Missing, 0, maxHp, maxMp);
            foreach (var r in mpRows) SetRow(slot++, r.Item, PotionPlan.Missing, 0, r.Missing, maxHp, maxMp);
            TurnOffOldRows(slot);
            Assist.Save();
            GameScene.Game.ReceiveChat(string.Format(CEnvir.Language.AutoPotionQuickMissingDone,
                hpRows.Count == 0 ? "-" : string.Join(CEnvir.Language.AutoPotionListSeparator, hpRows.Select(r => string.Format(CEnvir.Language.AutoPotionMissingItem, r.Missing, r.Item.ItemName))),
                mpRows.Count == 0 ? "-" : string.Join(CEnvir.Language.AutoPotionListSeparator, mpRows.Select(r => string.Format(CEnvir.Language.AutoPotionMissingItem, r.Missing, r.Item.ItemName)))),
                MessageType.System);
        }

        private int _lastMaxHp, _lastMaxMp;

        /// <summary>Rows by percent or by missing amount follow the maximum: a level up, or a buff that raises or lowers it (凝血离魂).</summary>
        public void FollowMaximum()
        {
            UserObject user = GameScene.Game?.User;
            if (user == null || GameScene.Game.Observer) return;
            int maxHp = user.Stats[Stat.Health], maxMp = user.Stats[Stat.Mana];
            if (maxHp == _lastMaxHp && maxMp == _lastMaxMp) return;
            _lastMaxHp = maxHp; _lastMaxMp = maxMp;
            for (int slot = 0; slot < Rows.Length; slot++)
            {
                if (!Assist.Settings.PotionRowMode.TryGetValue(slot, out int mode)) continue;
                AutoPotionRow row = Rows[slot];
                int health = PotionPlan.Value(mode, maxHp, Assist.Settings.PotionHealthFollow.GetValueOrDefault(slot));
                int mana = PotionPlan.Value(mode, maxMp, Assist.Settings.PotionManaFollow.GetValueOrDefault(slot));
                if (health == row.HealthTargetBox.Value && mana == row.ManaTargetBox.Value) continue;
                Updating = true;
                row.HealthTargetBox.Value = health;
                row.ManaTargetBox.Value = mana;
                Updating = false;
                row.SendUpdate();
            }
        }

        #region Methods
        public void UpdateLocations()
        {
            int y = -ScrollBar.Value;

            foreach (AutoPotionRow row in Rows)
                row.Location = new Point(1, 1 + 50 * row.Index + y);
        }

        public bool Updating;

        public void UpdateLinks()
        {
            Updating = true;
            foreach (ClientAutoPotionLink link in Links)
            {
                if (link == null || link.Slot < 0 || link.Slot >= Rows.Length) continue;

                Rows[link.Slot].ItemCell.QuickInfo = Globals.ItemInfoList.Binding.FirstOrDefault(x => x.Index == link.LinkInfoIndex);
                Rows[link.Slot].HealthTargetBox.Value = link.Health;
                Rows[link.Slot].ManaTargetBox.Value = link.Mana;
                Rows[link.Slot].EnabledCheckBox.Checked = link.Enabled;
            }
            foreach (AutoPotionRow row in Rows)
                row.ModeBox.ListBox.SelectItem(Assist.Settings.PotionRowMode.GetValueOrDefault(row.Index));
            Updating = false;
            _lastMaxHp = _lastMaxMp = -1; // numbers from the server: bring the percent rows up to date
        }

        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                if (Links != null)
                {
                    for (int i = 0; i < Links.Length; i++)
                        Links[i] = null;

                    Links = null;
                }

                for (int i = 0; i < Rows.Length; i++)
                {
                    if (Rows[i] == null) continue;

                    if (!Rows[i].IsDisposed)
                        Rows[i].Dispose();

                    Rows[i] = null;
                }

                Rows = null;

                if (ScrollBar != null)
                {
                    if (!ScrollBar.IsDisposed)
                        ScrollBar.Dispose();

                    ScrollBar = null;
                }
            }

        }

        #endregion
    }

    public sealed class AutoPotionRow : DXControl
    {
        #region Properties

        #region UseItem

        public ItemInfo UseItem
        {
            get => _UseItem;
            set
            {
                if (_UseItem == value) return;

                ItemInfo oldValue = _UseItem;
                _UseItem = value;

                OnUseItemChanged(oldValue, value);
            }
        }
        private ItemInfo _UseItem;
        public event EventHandler<EventArgs> UseItemChanged;
        public void OnUseItemChanged(ItemInfo oValue, ItemInfo nValue)
        {
            UseItemChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region Index

        public int Index
        {
            get => _Index;
            set
            {
                if (_Index == value) return;

                int oldValue = _Index;
                _Index = value;

                OnIndexChanged(oldValue, value);
            }
        }
        private int _Index;
        public event EventHandler<EventArgs> IndexChanged;
        public void OnIndexChanged(int oValue, int nValue)
        {
            IndexChanged?.Invoke(this, EventArgs.Empty);
            IndexLabel.Text = (Index + 1).ToString();
            ItemCell.Slot = Index;

            UpButton.Enabled = Index > 0;
            DownButton.Enabled = Index < 7;
        }

        #endregion

        public DXLabel IndexLabel, HealthLabel, ManaLabel;
        public DXItemCell ItemCell;
        public DXNumberBox HealthTargetBox, ManaTargetBox;
        public DXCheckBox EnabledCheckBox;
        public DXComboBox ModeBox;
        public DXButton UpButton, DownButton;

        #endregion

        public AutoPotionRow()
        {
            Size = new Size(260, 46);

            Border = true;
            BorderColour = Constants.PrimaryColour;

            UpButton = new DXButton
            {
                Index = 44,
                LibraryFile = LibraryFile.Interface,
                Location = new Point(5, 5),
                Parent = this,
                Enabled = false,
            };
            UpButton.MouseClick += (o, e) =>
            {
                GameScene.Game.AutoPotionBox.Updating = true;

                int hp = (int)HealthTargetBox.Value;
                int mp = (int)ManaTargetBox.Value;
                bool enabled = EnabledCheckBox.Checked;
                ItemInfo info = ItemCell.QuickInfo;

                ItemCell.QuickInfo = GameScene.Game.AutoPotionBox.Rows[Index - 1].ItemCell.QuickInfo;
                HealthTargetBox.Value = GameScene.Game.AutoPotionBox.Rows[Index - 1].HealthTargetBox.Value;
                ManaTargetBox.Value = GameScene.Game.AutoPotionBox.Rows[Index - 1].ManaTargetBox.Value;
                EnabledCheckBox.Checked = GameScene.Game.AutoPotionBox.Rows[Index - 1].EnabledCheckBox.Checked;

                GameScene.Game.AutoPotionBox.Rows[Index - 1].ItemCell.QuickInfo = info;
                GameScene.Game.AutoPotionBox.Rows[Index - 1].HealthTargetBox.Value = hp;
                GameScene.Game.AutoPotionBox.Rows[Index - 1].ManaTargetBox.Value = mp;
                GameScene.Game.AutoPotionBox.Rows[Index - 1].EnabledCheckBox.Checked = enabled;

                GameScene.Game.AutoPotionBox.Updating = false;

                SendUpdate();
                GameScene.Game.AutoPotionBox.Rows[Index - 1].SendUpdate();
            };

            DownButton = new DXButton
            {
                Index = 46,
                LibraryFile = LibraryFile.Interface,
                Location = new Point(5, 29),
                Parent = this,
            };
            DownButton.MouseClick += (o, e) =>
            {
                GameScene.Game.AutoPotionBox.Updating = true;

                int hp = (int)HealthTargetBox.Value;
                int mp = (int)ManaTargetBox.Value;
                bool enabled = EnabledCheckBox.Checked;
                ItemInfo info = ItemCell.QuickInfo;

                ItemCell.QuickInfo = GameScene.Game.AutoPotionBox.Rows[Index + 1].ItemCell.QuickInfo;
                HealthTargetBox.Value = GameScene.Game.AutoPotionBox.Rows[Index + 1].HealthTargetBox.Value;
                ManaTargetBox.Value = GameScene.Game.AutoPotionBox.Rows[Index + 1].ManaTargetBox.Value;
                EnabledCheckBox.Checked = GameScene.Game.AutoPotionBox.Rows[Index + 1].EnabledCheckBox.Checked;

                GameScene.Game.AutoPotionBox.Rows[Index + 1].ItemCell.QuickInfo = info;
                GameScene.Game.AutoPotionBox.Rows[Index + 1].HealthTargetBox.Value = hp;
                GameScene.Game.AutoPotionBox.Rows[Index + 1].ManaTargetBox.Value = mp;
                GameScene.Game.AutoPotionBox.Rows[Index + 1].EnabledCheckBox.Checked = enabled;

                GameScene.Game.AutoPotionBox.Updating = false;

                SendUpdate();
                GameScene.Game.AutoPotionBox.Rows[Index + 1].SendUpdate();
            };

            ItemCell = new DXItemCell
            {
                Parent = this,
                Location = new Point(20, 5),
                AllowLink = true,
                FixedBorder = true,
                Border = true,
                GridType = GridType.AutoPotion,
            };

            IndexLabel = new DXLabel
            {
                Parent = ItemCell,
                Text = (Index + 1).ToString(),
                Font = new Font(Config.FontName, CEnvir.FontSize(8F), FontStyle.Italic),
                IsControl = false,
                Location = new Point(-2, -1)
            };


            HealthTargetBox = new DXNumberBox
            {
                Parent = this,
                Location = new Point(105, 5),
                Size = new Size(80, 20),
                ValueTextBox = { Size = new Size(40, 18) },
                MaxValue = 50000,
                MinValue = 0,
                UpButton = { Location = new Point(63, 1) }
            };
            HealthTargetBox.ValueTextBox.ValueChanged += (o, e) => { TypedByHand(); SendUpdate(); };

            ManaTargetBox = new DXNumberBox
            {
                Parent = this,
                Location = new Point(105, 25),
                Size = new Size(80, 20),
                ValueTextBox = { Size = new Size(40, 18) },
                MaxValue = 50000,
                MinValue = 0,
                UpButton = { Location = new Point(63, 1) }
            };
            ManaTargetBox.ValueTextBox.ValueChanged += (o, e) => { TypedByHand(); SendUpdate(); };

            HealthLabel = new DXLabel
            {
                Parent = this,
                IsControl = false,
                Text = CEnvir.Language.CommonStatusHealth + ":"
            };
            HealthLabel.Location = new Point(HealthTargetBox.Location.X - HealthLabel.Size.Width, HealthTargetBox.Location.Y + (HealthTargetBox.Size.Height - HealthLabel.Size.Height) / 2);


            ManaLabel = new DXLabel
            {
                Parent = this,
                IsControl = false,
                Text = CEnvir.Language.CommonStatusMana + ":"
            };
            ManaLabel.Location = new Point(ManaTargetBox.Location.X - ManaLabel.Size.Width, ManaTargetBox.Location.Y + (ManaTargetBox.Size.Height - ManaLabel.Size.Height) / 2);

            EnabledCheckBox = new DXCheckBox
            {
                Label = { Text = CEnvir.Language.AutoPotionEnabledLabel },
                Parent = this,
            };
            EnabledCheckBox.CheckedChanged += (o, e) => SendUpdate();

            EnabledCheckBox.SetRightAlignedLocation(Size.Width - 5, 5);

            // How the numbers are kept: 固定 (as typed), 按比例 (a percent of the maximum) or 按缺血 (missing at least N);
            // the last two follow the maximum (PotionPlan), and a number typed by hand becomes the new percent or amount.
            ModeBox = new DXComboBox
            {
                Parent = this,
                Size = new Size(66, DXComboBox.DefaultNormalHeight),
                Hint = CEnvir.Language.AutoPotionFollowHint,
            };
            new DXListBoxItem { Parent = ModeBox.ListBox, Label = { Text = CEnvir.Language.AutoPotionModeFixed }, Item = PotionPlan.Fixed };
            new DXListBoxItem { Parent = ModeBox.ListBox, Label = { Text = CEnvir.Language.AutoPotionFollow }, Item = PotionPlan.Percent };
            new DXListBoxItem { Parent = ModeBox.ListBox, Label = { Text = CEnvir.Language.AutoPotionModeMissing }, Item = PotionPlan.Missing };
            ModeBox.ListBox.SelectItem(PotionPlan.Fixed);
            ModeBox.Location = new Point(Size.Width - 5 - ModeBox.Size.Width, 25);
            ModeBox.SelectedItemChanged += (o, e) =>
            {
                if (GameScene.Game?.AutoPotionBox == null || GameScene.Game.AutoPotionBox.Updating) return;
                TypedByHand(force: true);
            };
        }

        public int Mode => ModeBox?.SelectedItem is int mode ? mode : PotionPlan.Fixed;

        /// <summary>Keeps how this row follows the maximum (none for 固定).</summary>
        public void StoreFollow(int mode, int healthFollow, int manaFollow)
        {
            var s = Assist.Settings;
            if (mode == PotionPlan.Fixed || (healthFollow <= 0 && manaFollow <= 0))
            {
                s.PotionRowMode.Remove(Index); s.PotionHealthFollow.Remove(Index); s.PotionManaFollow.Remove(Index);
            }
            else
            {
                s.PotionRowMode[Index] = mode;
                if (healthFollow > 0) s.PotionHealthFollow[Index] = healthFollow; else s.PotionHealthFollow.Remove(Index);
                if (manaFollow > 0) s.PotionManaFollow[Index] = manaFollow; else s.PotionManaFollow.Remove(Index);
            }
            Assist.Save();
        }

        /// <summary>The numbers in the boxes become the row's percents or missing amounts of the current maximum.</summary>
        private void TypedByHand(bool force = false)
        {
            if (GameScene.Game?.AutoPotionBox == null || GameScene.Game.AutoPotionBox.Updating || GameScene.Game.User == null) return;
            if (!force && Mode == PotionPlan.Fixed) return;
            int mode = Mode;
            StoreFollow(mode, PotionPlan.Follow(mode, GameScene.Game.User.Stats[Stat.Health], (int)HealthTargetBox.Value),
                PotionPlan.Follow(mode, GameScene.Game.User.Stats[Stat.Mana], (int)ManaTargetBox.Value));
        }

        #region Methods

        public void SendUpdate()
        {
            if (GameScene.Game.Observer) return;

            if (GameScene.Game.AutoPotionBox.Updating) return;

            CEnvir.Enqueue(new C.AutoPotionLinkChanged { Slot = Index, LinkIndex = ItemCell.Item?.Info.Index ?? -1, Enabled = EnabledCheckBox.Checked, Health = (int)HealthTargetBox.Value, Mana = (int)ManaTargetBox.Value });
        }
        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                _UseItem = null;
                UseItemChanged = null;

                _Index = 0;
                IndexChanged = null;

                if (IndexLabel != null)
                {
                    if (!IndexLabel.IsDisposed)
                        IndexLabel.Dispose();

                    IndexLabel = null;
                }

                if (HealthLabel != null)
                {
                    if (!HealthLabel.IsDisposed)
                        HealthLabel.Dispose();

                    HealthLabel = null;
                }

                if (ManaLabel != null)
                {
                    if (!ManaLabel.IsDisposed)
                        ManaLabel.Dispose();

                    ManaLabel = null;
                }

                if (ItemCell != null)
                {
                    if (!ItemCell.IsDisposed)
                        ItemCell.Dispose();

                    ItemCell = null;
                }

                if (HealthTargetBox != null)
                {
                    if (!HealthTargetBox.IsDisposed)
                        HealthTargetBox.Dispose();

                    HealthTargetBox = null;
                }

                if (ManaTargetBox != null)
                {
                    if (!ManaTargetBox.IsDisposed)
                        ManaTargetBox.Dispose();

                    ManaTargetBox = null;
                }

                if (EnabledCheckBox != null)
                {
                    if (!EnabledCheckBox.IsDisposed)
                        EnabledCheckBox.Dispose();

                    EnabledCheckBox = null;
                }

                if (UpButton != null)
                {
                    if (!UpButton.IsDisposed)
                        UpButton.Dispose();

                    UpButton = null;
                }

                if (DownButton != null)
                {
                    if (!DownButton.IsDisposed)
                        DownButton.Dispose();

                    DownButton = null;
                }

            }

        }

        #endregion
    }

}
