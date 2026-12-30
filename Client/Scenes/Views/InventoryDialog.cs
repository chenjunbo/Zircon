using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using C = Library.Network.ClientPackets;

namespace Client.Scenes.Views
{
    public sealed class InventoryDialog : DXImageControl
    {
        #region Properties

        public DXItemGrid Grid;

        public DXLabel TitleLabel, PrimaryCurrencyLabel, SecondaryCurrencyLabel, WeightLabel, WalletLabel, PrimaryCurrencyTitle, SecondaryCurrencyTitle;
        public DXButton CloseButton, SortButton, TrashButton, SellButton;

        public List<DXItemCell> SelectedItems = new();
        private DXControl WeightBar;

        public List<ItemType> SellableItemTypes = new();

        #region PrimaryCurrency

        public CurrencyInfo PrimaryCurrency
        {
            get => _PrimaryCurrency;
            set
            {
                if (_PrimaryCurrency == value) return;

                CurrencyInfo oldValue = _PrimaryCurrency;
                _PrimaryCurrency = value;

                OnPrimaryCurrencyChanged(oldValue, value);
            }
        }
        private CurrencyInfo _PrimaryCurrency;

        public event EventHandler<EventArgs> PrimaryCurrencyChanged;
        public void OnPrimaryCurrencyChanged(CurrencyInfo oValue, CurrencyInfo nValue)
        {
            if (GameScene.Game.User == null)
                return;

            foreach (DXItemCell cell in Grid.Grid)
                cell.Selected = false;

            RefreshPrimaryCurrency();

            PrimaryCurrencyChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region SecondaryCurrency

        public CurrencyInfo SecondaryCurrency
        {
            get => _SecondaryCurrency;
            set
            {
                if (_SecondaryCurrency == value) return;

                CurrencyInfo oldValue = _SecondaryCurrency;
                _SecondaryCurrency = value;

                OnPrimaryCurrencyChanged(oldValue, value);
            }
        }
        private CurrencyInfo _SecondaryCurrency;

        public event EventHandler<EventArgs> SecondaryCurrencyChanged;
        public void OnSecondaryCurrencyChanged(CurrencyInfo oValue, CurrencyInfo nValue)
        {
            if (GameScene.Game.User == null)
                return;

            foreach (DXItemCell cell in Grid.Grid)
                cell.Selected = false;

            RefreshSecondaryCurrency();

            SecondaryCurrencyChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        public override void OnIsVisibleChanged(bool oValue, bool nValue)
        {
            if (!IsVisible)
                Grid.ClearLinks();

            if (IsVisible)
                BringToFront();

            if (Settings != null)
                Settings.Visible = nValue;

            base.OnIsVisibleChanged(oValue, nValue);
        }

        public override void OnLocationChanged(Point oValue, Point nValue)
        {
            base.OnLocationChanged(oValue, nValue);

            if (Settings != null && IsMoving)
                Settings.Location = nValue;
        }

        public override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            switch (e.KeyCode)
            {
                case Keys.Escape:
                    if (_classic && Visible) // Zircon's close button is hidden then
                    {
                        Visible = false;
                        if (!Config.EscapeCloseAll) e.Handled = true;
                    }
                    else if (CloseButton.Visible)
                    {
                        CloseButton.InvokeMouseClick();
                        if (!Config.EscapeCloseAll)
                            e.Handled = true;
                    }
                    break;
            }
        }

        #endregion

        #region Settings

        public WindowSetting Settings;
        public WindowType Type => WindowType.InventoryBox;

        public void LoadSettings()
        {
            if (Type == WindowType.None || !CEnvir.Loaded) return;

            Settings = CEnvir.WindowSettings.Binding.FirstOrDefault(x => x.Resolution == Config.GameSize && x.Window == Type);

            if (Settings != null)
            {
                ApplySettings();
                return;
            }

            Settings = CEnvir.WindowSettings.CreateNewObject();
            Settings.Resolution = Config.GameSize;
            Settings.Window = Type;
            Settings.Size = Size;
            Settings.Visible = Visible;
            Settings.Location = Location;
        }

        public void ApplySettings()
        {
            if (Settings == null) return;

            Location = Settings.Location;

            Visible = Settings.Visible;
        }


        #endregion

        #region 1.45 style (P7)

        // GameInter 1220 is 1.45's bag: a 282x466 picture at (114,23) of its texture. Six by eight slots of 38 from (17,58),
        // a black box top left (the weight here), a button top right (sort), the gold box at the bottom (a line splits it in
        // two: gold above, the second currency below), a small square beside it (trash, or sell at a shop) and the close button.
        public static readonly Rectangle ClassicPage = new Rectangle(114, 23, 282, 466);
        public static readonly Point ClassicGridAt = new Point(18, 59);

        private bool _classic;
        private int _zirconIndex;
        private readonly Dictionary<DXControl, (Point Location, Size Size, bool Visible)> _zirconPlaces = new();
        private DXControl ClassicLayer, ClassicTrash;

        public bool IsClassic => _classic;

        public void ApplyTheme()
        {
            bool classic = Views.ClassicPage.Available(1220);
            if (classic == _classic) return;
            _classic = classic;
            if (classic) EnterClassic(); else LeaveClassic();
        }

        private void Remember(DXControl control)
        {
            if (control != null && !_zirconPlaces.ContainsKey(control)) _zirconPlaces[control] = (control.Location, control.Size, control.Visible);
        }

        private void EnterClassic()
        {
            if (ClassicLayer == null)
            {
                BeforeDraw += (o, e) => { if (_classic) Views.ClassicPage.Draw(this, 1220, ClassicPage, Point.Empty); };
                ClassicLayer = new DXControl { Parent = this, Size = ClassicPage.Size, PassThrough = true, Visible = false };
                Views.ClassicPage.Spot(ClassicLayer, new Rectangle(225, 11, 44, 26), CEnvir.Language.InventoryDialogSortButtonHint, () => SortButton.InvokeMouseClick());
                ClassicTrash = Views.ClassicPage.Spot(ClassicLayer, new Rectangle(200, 398, 34, 34), CEnvir.Language.InventoryDialogTrashButtonHint,
                    () => (SellButton.Visible ? SellButton : TrashButton).InvokeMouseClick());
                Views.ClassicPage.Spot(ClassicLayer, new Rectangle(242, 421, 30, 30), CEnvir.Language.CommonControlClose, () => Visible = false);
                ClassicLayer.BeforeDraw += (o, e) => ClassicTrash.Hint = SellButton.Visible ? CEnvir.Language.ViewsUiInventorySellAll : CEnvir.Language.InventoryDialogTrashButtonHint;
            }
            _zirconPlaces.Clear();
            _zirconIndex = Index;
            DrawImage = false;
            FixedSize = true;
            Size = ClassicPage.Size;

            foreach (DXControl control in new DXControl[] { CloseButton, TitleLabel, SortButton, TrashButton, SellButton, PrimaryCurrencyTitle, SecondaryCurrencyTitle })
            {
                Remember(control);
                control.Visible = false;
            }
            // The sell button is shown at shops: kept hidden here (the square does its work), its own place restored later.
            SellButton.VisibleChanged += KeepSellHidden;

            Remember(Grid); Grid.SetPitch(38); Grid.Location = ClassicGridAt;
            Remember(WeightBar); WeightBar.Location = new Point(12, 10); WeightBar.Size = new Size(76, 28);
            Remember(WeightLabel); WeightLabel.Location = new Point(WeightBar.Location.X + (WeightBar.Size.Width - WeightLabel.Size.Width) / 2, WeightBar.Location.Y + (WeightBar.Size.Height - WeightLabel.Size.Height) / 2);
            Remember(PrimaryCurrencyLabel); PrimaryCurrencyLabel.Location = new Point(64, 397); PrimaryCurrencyLabel.Size = new Size(112, 19);
            Remember(SecondaryCurrencyLabel); SecondaryCurrencyLabel.Location = new Point(64, 418); SecondaryCurrencyLabel.Size = new Size(112, 19);
            Remember(WalletLabel); WalletLabel.Location = new Point(16, 388); WalletLabel.Size = new Size(44, 34);
            ClassicLayer.Visible = true;
        }

        private void KeepSellHidden(object sender, EventArgs e)
        {
            if (_classic && SellButton.Visible) SellButton.Visible = false;
        }

        private void LeaveClassic()
        {
            SellButton.VisibleChanged -= KeepSellHidden;
            DrawImage = true;
            FixedSize = false;
            Index = _zirconIndex;
            Grid.SetPitch(null);
            foreach (var pair in _zirconPlaces)
            {
                pair.Key.Location = pair.Value.Location;
                pair.Key.Size = pair.Value.Size;
                pair.Key.Visible = pair.Value.Visible;
            }
            _zirconPlaces.Clear();
            if (ClassicLayer != null) ClassicLayer.Visible = false;
        }

        #endregion

        public InventoryDialog()
        {
            LibraryFile = LibraryFile.Interface;
            Index = 130;
            Movable = true;
            Sort = true;
            DropShadow = true;

            CloseButton = new DXButton
            {
                Parent = this,
                Index = 15,
                LibraryFile = LibraryFile.Interface,
                Hint = CEnvir.Language.CommonControlClose,
                HintPosition = HintPosition.TopLeft
            };
            CloseButton.Location = new Point(DisplayArea.Width - CloseButton.Size.Width - 3, 3);
            CloseButton.MouseClick += (o, e) => Visible = false;

            TitleLabel = new DXWindowTitleLabel
            {
                Text = CEnvir.Language.InventoryDialogTitle,
                Parent = this,
            };

            Grid = new DXItemGrid
            {
                GridSize = new Size(6, 8),
                Parent = this,
                ItemGrid = GameScene.Game.Inventory,
                GridType = GridType.Inventory,
                Location = new Point(20, 39),
                GridPadding = 1,
                BackColour = Color.Empty,
                Border = false
            };

            foreach (DXItemCell cell in Grid.Grid)
            {
                cell.SelectedChanged += Cell_SelectedChanged;
            }

            CEnvir.LibraryList.TryGetValue(LibraryFile.GameInter, out MirLibrary library);

            WeightBar = new DXControl
            {
                Parent = this,
                Location = new Point(53, 355),
                Size = library.GetSize(360),
            };
            WeightBar.BeforeDraw += (o, e) =>
            {
                if (library == null || _classic) return;

                if (MapObject.User.Stats[Stat.BagWeight] == 0) return;

                float percent = Math.Min(1, Math.Max(0, MapObject.User.BagWeight / (float)MapObject.User.Stats[Stat.BagWeight]));

                if (percent == 0) return;

                if (!library.TryGetTexture(360, ImageType.Image, out MirImage image, out var texture, out var sourceRectangle)) return;

                PresentTexture(texture, sourceRectangle, this, new Rectangle(WeightBar.DisplayArea.X, WeightBar.DisplayArea.Y, (int)(image.Width * percent), image.Height), Color.White, WeightBar);
            };

            WeightLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter
            };
            WeightLabel.SizeChanged += (o, e) =>
            {
                WeightLabel.Location = new Point(WeightBar.Location.X + (WeightBar.Size.Width - WeightLabel.Size.Width) / 2, WeightBar.Location.Y - 1 + (WeightBar.Size.Height - WeightLabel.Size.Height) / 2);
            };

            PrimaryCurrencyTitle = new DXLabel
            {
                AutoSize = false,
                ForeColour = Color.Goldenrod,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.Left,
                Parent = this,
                Location = new Point(55, 381),
                Font = new Font(Config.FontName, CEnvir.FontSize(8F), FontStyle.Bold),
                Text = CEnvir.Language.InventoryDialogPrimaryCurrencyTitle,
                Size = new Size(97, 20)
            };

            PrimaryCurrencyLabel = new DXLabel
            {
                AutoSize = false,
                ForeColour = Color.White,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.Right,
                Parent = this,
                Location = new Point(80, 381),
                Text = "0",
                Size = new Size(97, 20)
            };
            PrimaryCurrencyLabel.MouseClick += PrimaryCurrencyLabel_MouseClick;

            SecondaryCurrencyTitle = new DXLabel
            {
                AutoSize = false,
                ForeColour = Color.DarkOrange,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.Left,
                Parent = this,
                Location = new Point(55, 400),
                Font = new Font(Config.FontName, CEnvir.FontSize(8F), FontStyle.Bold),
                Text = CEnvir.Language.InventoryDialogSecondaryCurrencyTitle,
                Size = new Size(97, 20)
            };

            SecondaryCurrencyLabel = new DXLabel
            {
                AutoSize = false,
                ForeColour = Color.White,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.Right,
                Parent = this,
                Location = new Point(80, 400),
                Text = "0",
                Size = new Size(97, 20)
            };
            SecondaryCurrencyLabel.MouseClick += SecondaryCurrencyLabel_MouseClick;

            SortButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 364,
                Parent = this,
                Location = new Point(180, 384),
                Hint = CEnvir.Language.InventoryDialogSortButtonHint
            };
            SortButton.MouseClick += SortButton_MouseClick;

            TrashButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 358,
                Parent = this,
                Location = new Point(218, 384),
                Hint = CEnvir.Language.InventoryDialogTrashButtonHint
            };
            TrashButton.MouseClick += TrashButton_MouseClick;

            SellButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 354,
                Parent = this,
                Location = new Point(218, 384),
                Hint = CEnvir.Language.ViewsUiInventorySellAll,
                Enabled = true,
                Visible = false
            };
            SellButton.MouseClick += SellButton_MouseClick;

            WalletLabel = new DXLabel
            {
                Parent = this,
                AutoSize = false,
                Location = new Point(8, 380),
                Hint = string.Format(CEnvir.Language.InventoryDialogWalletLabelHint, CEnvir.GetKeyBindLabel(KeyBindAction.CurrencyWindow)),
                Size = new Size(45, 40),
                Sound = SoundIndex.GoldPickUp
            };
            WalletLabel.MouseClick += WalletLabel_MouseClick;
        }

        private void SortButton_MouseClick(object sender, MouseEventArgs e)
        {
            if (GameScene.Game.Observer) return;

            C.ItemSort packet = new C.ItemSort { Grid = GridType.Inventory };
            CEnvir.Enqueue(packet);
        }

        private void TrashButton_MouseClick(object sender, MouseEventArgs e)
        {
            if (GameScene.Game.Observer) return;

            var cell = DXItemCell.SelectedCell;

            if (cell == null || cell.Item == null) return;
            if ((cell.Item.Flags & UserItemFlags.Locked) == UserItemFlags.Locked) return;
            if ((cell.Item.Flags & UserItemFlags.Marriage) == UserItemFlags.Marriage) return;

            if (cell.GridType != GridType.Inventory) return;

            ClientUserItem item = cell.Item;
            string name = item.Count > 1 ? $"{item.Info.ItemName} x{item.Count:#,##0}" : item.Info.ItemName;
            DXMessageBox box = new DXMessageBox(Assist.Text($"确定要销毁 {name} 吗？\n销毁后找不回来。", $"Destroy {name}?\nIt cannot be brought back."), Assist.Text("销毁物品", "Destroy item"), DXMessageBoxButtons.YesNo);
            box.YesButton.MouseClick += (o, args) =>
            {
                if (cell.Item != item || cell.Locked || (item.Flags & UserItemFlags.Locked) == UserItemFlags.Locked) return; // moved meanwhile
                cell.Locked = true;
                CEnvir.Enqueue(new C.ItemDelete { Grid = cell.GridType, Slot = cell.Slot });
            };
        }

        /// <summary>Whether the open shop takes it. The server refuses the whole sale when one item is not for sale.</summary>
        private bool CanSell(ClientUserItem item) =>
            item != null && item.Info.CanSell && (item.Flags & (UserItemFlags.Locked | UserItemFlags.Marriage | UserItemFlags.Worthless)) == 0
            && (SellableItemTypes.Count == 0 || SellableItemTypes.Contains(item.Info.ItemType));

        private long SellPrice(ClientUserItem item) =>
            (long)(item.Price(item.Count) / (PrimaryCurrency.ExchangeRate <= 0M ? 1M : PrimaryCurrency.ExchangeRate));

        private void Cell_SelectedChanged(object sender, EventArgs e)
        {
            var cell = sender as DXItemCell;

            if (InvMode == InventoryMode.Sell)
            {
                if (cell.Selected)
                {
                    if (cell.Item != null && (cell.Item.Flags & UserItemFlags.Locked) != UserItemFlags.Locked)
                    {
                        if (!SellableItemTypes.Contains(cell.Item.Info.ItemType) || !CanSell(cell.Item))
                        {
                            GameScene.Game.ReceiveChat(string.Format(CEnvir.Language.UnableToSellHere, cell.Item.Info.ItemName), MessageType.System);
                            cell.Selected = false;
                            return;
                        }

                        SelectedItems.Add(cell);
                    }
                }
                else
                    SelectedItems.Remove(cell);

                long sum = 0;
                int count = 0;
                foreach (DXItemCell itemCell in SelectedItems)
                {
                    if (itemCell.Item == null) continue;
                    count++;
                    sum += SellPrice(itemCell.Item);
                }

                SecondaryCurrencyLabel.Text = sum.ToString("#,##0");

                SellButton.Enabled = true;
                SellButton.Hint = count == 1 ? CEnvir.Language.ViewsUiInventorySell : CEnvir.Language.ViewsUiInventorySellAll;
            }
        }

        private void SellButton_MouseClick(object sender, MouseEventArgs e)
        {
            if (GameScene.Game.Observer) return;

            var cell = DXItemCell.SelectedCell;

            if (cell != null && cell.Item != null && (cell.Item.Flags & UserItemFlags.Locked) == UserItemFlags.Locked) return;

            if (SelectedItems.Count > 0)
            {
                Sell(SelectedItems.Where(x => CanSell(x.Item)).Select(x => (x, x.Item)).ToList());
                return;
            }

            // Nothing chosen: everything the shop takes, but only after asking.
            List<(DXItemCell Cell, ClientUserItem Item)> all = Grid.Grid.Where(x => CanSell(x.Item)).Select(x => (x, x.Item)).ToList();
            if (all.Count == 0) return;
            long total = all.Sum(x => SellPrice(x.Item));
            DXMessageBox box = new DXMessageBox(Assist.Text($"没有选中物品。要把背包里这里收购的 {all.Count} 件物品全部卖掉吗？\n总价：{total:#,##0}", $"Nothing is selected. Sell all {all.Count} items this shop takes?\nTotal: {total:#,##0}"), Assist.Text("全部出售", "Sell all"), DXMessageBoxButtons.YesNo);
            box.YesButton.MouseClick += (o, args) =>
            {
                if (InvMode == InventoryMode.Sell) Sell(all.Where(x => x.Cell.Item == x.Item && CanSell(x.Item)).ToList());
            };
        }

        private static void Sell(List<(DXItemCell Cell, ClientUserItem Item)> items)
        {
            if (items.Count == 0) return;
            CEnvir.Enqueue(new C.NPCSell { Links = items.Select(x => new CellLinkInfo { Count = x.Item.Count, GridType = GridType.Inventory, Slot = x.Cell.Slot }).ToList() });
        }

        private void PrimaryCurrencyLabel_MouseClick(object sender, MouseEventArgs e)
        {
            if (GameScene.Game.SelectedCell == null)
            {
                var userCurrency = GameScene.Game.User.GetCurrency(PrimaryCurrency);

                if (!userCurrency.CanPickup) return;
                DXSoundManager.Play(SoundIndex.GoldPickUp);

                if (GameScene.Game.CurrencyPickedUp == null && userCurrency.Amount > 0)
                    GameScene.Game.CurrencyPickedUp = userCurrency;
                else
                    GameScene.Game.CurrencyPickedUp = null;
            }
        }

        private void SecondaryCurrencyLabel_MouseClick(object sender, MouseEventArgs e)
        {
            if (GameScene.Game.SelectedCell == null)
            {
                var userCurrency = GameScene.Game.User.GetCurrency(SecondaryCurrency);

                if (!userCurrency.CanPickup) return;
                DXSoundManager.Play(SoundIndex.GoldPickUp);

                if (GameScene.Game.CurrencyPickedUp == null && userCurrency.Amount > 0)
                    GameScene.Game.CurrencyPickedUp = userCurrency;
                else
                    GameScene.Game.CurrencyPickedUp = null;
            }
        }

        private void WalletLabel_MouseClick(object sender, MouseEventArgs e)
        {
            GameScene.Game.CurrencyBox.Visible = !GameScene.Game.CurrencyBox.Visible;
        }

        #region Methods

        public void RefreshCurrency()
        {
            RefreshPrimaryCurrency();
            RefreshSecondaryCurrency();
        }

        private void SetPrimaryCurrency(CurrencyInfo currency)
        {
            PrimaryCurrency = currency ?? Globals.CurrencyInfoList.Binding.First(x => x.Type == CurrencyType.Gold);
        }

        private void RefreshPrimaryCurrency()
        {
            SetPrimaryCurrency(PrimaryCurrency);

            var userCurrency = GameScene.Game.User.GetCurrency(PrimaryCurrency);

            PrimaryCurrencyTitle.Text = Assist.CurrencyName(userCurrency.Info);
            PrimaryCurrencyLabel.Text = userCurrency.Amount.ToString("#,##0");
        }

        private void SetSecondaryCurrency(CurrencyInfo currency)
        {
            SecondaryCurrency = currency ?? Globals.CurrencyInfoList.Binding.First(x => x.Type == CurrencyType.GameGold);
        }

        private void RefreshSecondaryCurrency()
        {
            SetSecondaryCurrency(SecondaryCurrency);

            if (InvMode == InventoryMode.Sell) return;

            var userCurrency = GameScene.Game.User.GetCurrency(SecondaryCurrency);

            SecondaryCurrencyTitle.Text = Assist.CurrencyName(userCurrency.Info);
            SecondaryCurrencyTitle.ForeColour = Color.DarkOrange;
            SecondaryCurrencyLabel.Text = userCurrency.Amount.ToString("#,##0");
        }

        public void SellMode(CurrencyInfo currency, List<ItemType> sellableItemTypes)
        {
            SetPrimaryCurrency(currency);

            SellableItemTypes = sellableItemTypes;

            InvMode = InventoryMode.Sell;
        }

        public void NormalMode()
        {
            foreach (DXItemCell cell in SelectedItems.ToArray())
                cell.Selected = false;

            SelectedItems.Clear();

            SetPrimaryCurrency(null);

            SellableItemTypes.Clear();

            InvMode = InventoryMode.Normal;
        }

        #region InventoryMode

        public InventoryMode InvMode
        {
            get => _InvMode;
            set
            {
                if (_InvMode == value) return;

                InventoryMode oldValue = _InvMode;
                _InvMode = value;

                OnInventoryModeChanged(oldValue, value);
            }
        }
        private InventoryMode _InvMode;
        public event EventHandler<EventArgs> InventoryModeChanged;
        public void OnInventoryModeChanged(InventoryMode oValue, InventoryMode nValue)
        {
            TrashButton.Visible = false;
            SellButton.Visible = false;

            DXItemCell.SelectedCell = null;

            switch (nValue)
            {
                case InventoryMode.Normal:
                    {
                        RefreshCurrency();

                        TrashButton.Visible = true;

                        TitleLabel.Text = CEnvir.Language.InventoryDialogTitle;
                    }
                    break;
                case InventoryMode.Sell:
                    {
                        SecondaryCurrencyTitle.Text = CEnvir.Language.ViewsUiInventoryTotal;
                        SecondaryCurrencyTitle.ForeColour = Color.CornflowerBlue;
                        SecondaryCurrencyLabel.Text = 0.ToString("#,##0");

                        SellButton.Visible = true;

                        TitleLabel.Text = CEnvir.Language.InventoryDialogTitle + Assist.Text(" [出售]", " [Sell]");
                    }
                    break;
            }

            InventoryModeChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                if (Grid != null)
                {
                    if (!Grid.IsDisposed)
                        Grid.Dispose();

                    Grid = null;
                }

                if (TitleLabel != null)
                {
                    if (!TitleLabel.IsDisposed)
                        TitleLabel.Dispose();

                    TitleLabel = null;
                }

                if (PrimaryCurrencyLabel != null)
                {
                    if (!PrimaryCurrencyLabel.IsDisposed)
                        PrimaryCurrencyLabel.Dispose();

                    PrimaryCurrencyLabel = null;
                }

                if (SecondaryCurrencyLabel != null)
                {
                    if (!SecondaryCurrencyLabel.IsDisposed)
                        SecondaryCurrencyLabel.Dispose();

                    SecondaryCurrencyLabel = null;
                }

                if (PrimaryCurrencyTitle != null)
                {
                    if (!PrimaryCurrencyTitle.IsDisposed)
                        PrimaryCurrencyTitle.Dispose();

                    PrimaryCurrencyTitle = null;
                }

                if (SecondaryCurrencyTitle != null)
                {
                    if (!SecondaryCurrencyTitle.IsDisposed)
                        SecondaryCurrencyTitle.Dispose();

                    SecondaryCurrencyTitle = null;
                }

                if (WeightLabel != null)
                {
                    if (!WeightLabel.IsDisposed)
                        WeightLabel.Dispose();

                    WeightLabel = null;
                }

                if (WalletLabel != null)
                {
                    WalletLabel.MouseClick -= WalletLabel_MouseClick;

                    if (!WalletLabel.IsDisposed)
                        WalletLabel.Dispose();

                    WalletLabel = null;
                }

                if (CloseButton != null)
                {
                    if (!CloseButton.IsDisposed)
                        CloseButton.Dispose();

                    CloseButton = null;
                }

                if (SortButton != null)
                {
                    if (!SortButton.IsDisposed)
                        SortButton.Dispose();

                    SortButton = null;
                }

                if (TrashButton != null)
                {
                    if (!TrashButton.IsDisposed)
                        TrashButton.Dispose();

                    TrashButton = null;
                }

                if (SellButton != null)
                {
                    if (!SellButton.IsDisposed)
                        SellButton.Dispose();

                    SellButton = null;
                }

                if (PrimaryCurrencyTitle != null)
                {
                    if (!PrimaryCurrencyTitle.IsDisposed)
                        PrimaryCurrencyTitle.Dispose();

                    SecondaryCurrencyTitle = null;
                }

                if (SecondaryCurrencyTitle != null)
                {
                    if (!SecondaryCurrencyTitle.IsDisposed)
                        SecondaryCurrencyTitle.Dispose();

                    SecondaryCurrencyTitle = null;
                }
            }
        }

        #endregion
    }
}
