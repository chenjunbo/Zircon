using Client.Controls;
using Client.Envir;
using Client.UserModels;
using Library;
using Shared.Rendering;
using System;
using System.Drawing;
using System.Linq;

//Cleaned
namespace Client.Scenes.Views
{
    public sealed class BeltDialog : DXWindow
    {
        #region Properties

        public ClientBeltLink[] Links;

        public DXItemGrid Grid;
        public override void OnClientAreaChanged(Rectangle oValue, Rectangle nValue)
        {
            base.OnClientAreaChanged(oValue, nValue);

            if (Links == null || Grid == null) return;

            Grid?.Dispose();

            int cols = Math.Max(1, (ClientArea.Width) / (DXItemCell.CellWidth - 1));
            int rows = Math.Max(1, (ClientArea.Height) / (DXItemCell.CellHeight - 1));
            // One row or one column, never more cells than the belt has links (a size saved by mistake made 12 and crashed).
            if (cols >= rows) { cols = Math.Min(cols, Globals.MaxBeltCount); rows = 1; }
            else { rows = Math.Min(rows, Globals.MaxBeltCount); cols = 1; }
            if (_classic) { cols = Globals.MaxBeltCount; rows = 1; }

            Grid = new DXItemGrid
            {
                Parent = this,
                Location = ClientArea.Location,
                GridSize = new Size(cols, rows),
                GridType = GridType.Belt,
                AllowLink = false,
            };

            for (int i = 0; i < Grid.Grid.Length; i++)
            {
                new DXLabel
                {
                    Parent = Grid.Grid[i],
                    Text = ((i + 1) % 10).ToString(),
                    Font = new Font(Config.FontName, CEnvir.FontSize(8F), FontStyle.Italic),
                    IsControl = false,
                    Location = new Point(-2, -1)
                };
            }

            if (_classic)
            {
                // The cells sit in the 1.45 strip's slots (42 apart, not the Zircon grid's 35).
                Grid.Location = Point.Empty;
                Grid.Size = Size;
                Grid.DrawTexture = false; // no dark fill or border over the strip: only the cells
                Grid.Border = false;
                for (int i = 0; i < Grid.Grid.Length; i++)
                    Grid.Grid[i].Location = ClassicCell(i);
            }

            Grid.BringToFront();
            Grid.Visible = true;

            UpdateLinks();
        }

        #region 1.45 belt

        // P7: under the 1.45 style the belt is 1.45's quick item strip (GameInter 1210: the strip is its 280x48 part at
        // 116,8 with six 36x36 slots 42 apart, a 14 wide end on each side, the right one with a round button). Our belt has
        // ten slots (keys 1-0), so the slot part repeats. It stands at the right end of the bar.
        public const int ClassicStripIndex = 1210, ClassicStripX = 116, ClassicStripY = 8, ClassicStripHeight = 48;
        public const int ClassicEnd = 14, ClassicSlot = 42;
        private bool _classic;
        private Size? _zirconSize;
        private Point? _zirconLocation;
        private bool _placing;
        private Size _zirconDefault;
        private Color _zirconBack;

        protected override Size SavedSize => _classic ? _zirconSize ?? _zirconDefault : Size;
        protected override Point SavedLocation => _classic ? _zirconLocation ?? Settings?.Location ?? Location : Location;

        public override void OnLocationChanged(Point oValue, Point nValue)
        {
            base.OnLocationChanged(oValue, nValue);
            // Dragged: remember how far from its place on the bar (kept across restarts and screen sizes).
            if (_classic && IsMoving && !_placing && ClassicHome() is Point home)
                Config.ClassicBeltOffset = new Size(nValue.X - home.X, nValue.Y - home.Y);
        }

        public override void ApplySettings()
        {
            base.ApplySettings();
            if (!_classic) return;
            // The saved size and place are the Zircon belt's (SavedSize, SavedLocation): keep them for later.
            _zirconSize = Size;
            _zirconLocation = Location;
            Size = ClassicSize(Globals.MaxBeltCount);
            PlaceOnBar();
        }

        public static Size ClassicSize(int slots) => new Size(ClassicEnd * 2 + ClassicSlot * slots, ClassicStripHeight);
        public static Point ClassicCell(int slot) => new Point(ClassicEnd + 3 + ClassicSlot * slot, 6);

        public static bool ClassicStyleAvailable => Config.UITheme == 1 && MainPanel.ClassicAvailable
            && CEnvir.LibraryList.TryGetValue(LibraryFile.Classic145GameInter, out MirLibrary library) && library.HasImage(ClassicStripIndex);

        public bool IsClassic => _classic;

        /// <summary>Switches the belt between the Zircon look (resizable grid) and the 1.45 strip (ten slots, right end of the bar).</summary>
        public void ApplyTheme()
        {
            bool classic = ClassicStyleAvailable;
            if (classic == _classic) return;
            _classic = classic;
            if (classic)
            {
                _zirconSize = Size;
                _zirconLocation = Location;
                AllowResize = false;
                _zirconBack = BackColour;
                BackColour = Color.FromArgb(0); // no window fill under the strip's see-through bits
                Size = ClassicSize(Globals.MaxBeltCount);
                PlaceOnBar();
            }
            else
            {
                AllowResize = true;
                BackColour = _zirconBack;
                Size = _zirconSize ?? _zirconDefault;
                if (_zirconLocation is Point back) Location = back;
                _zirconSize = null;
                _zirconLocation = null;
            }
            OnClientAreaChanged(ClientArea, ClientArea); // rebuild the cells for the new layout
            DXWindow.InvalidateFrames();
        }

        /// <summary>Sets where the Zircon belt goes (the default place); under 1.45 it is kept for later and the strip goes home.</summary>
        public void SetZirconLocation(Point place)
        {
            if (!_classic) { Location = place; return; }
            _zirconLocation = place;
            PlaceOnBar();
        }

        /// <summary>The Zircon belt's size, also while the 1.45 strip is shown.</summary>
        public Size ZirconSize => _classic ? _zirconSize ?? _zirconDefault : Size;

        /// <summary>The belt's 1.45 home: standing on the right panel's top edge at the bar's right end.</summary>
        public Point? ClassicHome()
        {
            MainPanel bar = GameScene.Game?.MainPanel;
            if (bar == null) return null;
            Rectangle top = bar.FromBar(new Rectangle(0, MainPanel.ClassicChatRise, 800, 1));
            return new Point(top.Right - Size.Width, top.Y - Size.Height);
        }

        /// <summary>Puts the belt at its home, moved by where it was last dragged to (kept on screen).</summary>
        public void PlaceOnBar()
        {
            if (ClassicHome() is not Point home) return;
            Point place = home + Config.ClassicBeltOffset;
            if (Parent != null)
            {
                place.X = Math.Clamp(place.X, 0, Math.Max(0, Parent.Size.Width - Size.Width));
                place.Y = Math.Clamp(place.Y, 0, Math.Max(0, Parent.Size.Height - Size.Height));
            }
            _placing = true;
            try { Location = place; }
            finally { _placing = false; }
        }

        protected override bool DrawOwnEdges()
        {
            if (!_classic || !CEnvir.LibraryList.TryGetValue(LibraryFile.Classic145GameInter, out MirLibrary library)) return false;
            if (!library.TryGetTexture(ClassicStripIndex, ImageType.Image, out MirImage image, out RenderTexture texture, out Rectangle? source)) return false;
            Rectangle full = source ?? new Rectangle(0, 0, image.Width, image.Height);

            void Part(int from, int width, int to) =>
                RenderingPipelineManager.DrawTexture(texture, new Rectangle(full.X + ClassicStripX + from, full.Y + ClassicStripY, width, ClassicStripHeight),
                    new RectangleF(to, 0, width, ClassicStripHeight), Color.White);

            int slots = Grid?.Grid?.Length ?? Globals.MaxBeltCount;
            Part(0, ClassicEnd, 0);
            for (int i = 0; i < slots; i++)
                Part(ClassicEnd + ClassicSlot * (i % 6), ClassicSlot, ClassicEnd + ClassicSlot * i);
            Part(ClassicEnd + ClassicSlot * 6, ClassicEnd, ClassicEnd + ClassicSlot * slots);
            return true;
        }

        #endregion

        public override WindowType Type => WindowType.BeltBox;
        public override bool CustomSize => true;
        public override bool AutomaticVisibility => true;

        #endregion

        public BeltDialog()
        {
            HasTitle = false;
            HasFooter = false;
            HasTopBorder = false;
            TitleLabel.Visible = false;
            CloseButton.Visible = false;
            AllowResize = true;

            Links = new ClientBeltLink[Globals.MaxBeltCount];
            for (int i = 0; i < Globals.MaxBeltCount; i++)
                Links[i] = new ClientBeltLink { Slot = i };

            Size = GetAcceptableResize(Size.Empty);
            _zirconDefault = Size;

            Grid = new DXItemGrid
            {
                Parent = this,
                Location = new Point(0, 0),
                GridSize = new Size(1, 1),
                GridType = GridType.Belt,
                AllowLink = false,
            };

            Grid.BringToFront();
            Grid.Visible = true;

            OnClientAreaChanged(ClientArea, ClientArea);
            ApplyTheme();
        }

        #region Methods
        /// <summary>A belt made shorter has at least this many places again.</summary>
        public void AtLeast(int slots)
        {
            if (_classic || Grid == null || Grid.Grid.Length >= slots) return;
            Size = GetSize(new Size(slots * (DXItemCell.CellWidth - 1) + 11, DXItemCell.CellHeight));
        }

        public void UpdateLinks()
        {
            foreach (ClientBeltLink link in Links)
            {
                if (link.Slot < 0 || link.Slot >= Grid.Grid.Length) continue;

                if (link.LinkInfoIndex > 0)
                    Grid.Grid[link.Slot].QuickInfo = Globals.ItemInfoList.Binding.FirstOrDefault(x => x.Index == link.LinkInfoIndex);
                else if (link.LinkItemIndex > 0)
                    Grid.Grid[link.Slot].QuickItem = GameScene.Game.Inventory.FirstOrDefault(x => x?.Index == link.LinkItemIndex);
            }
        }
        public override Size GetAcceptableResize(Size size)
        {
            if (_classic) return ClassicSize(Globals.MaxBeltCount);

            Rectangle area = GetClientArea(size);

            int x = (int)Math.Ceiling((area.Width - 10) / (float)DXItemCell.CellWidth);
            int y = (int)Math.Ceiling((area.Height - 10) / (float)DXItemCell.CellHeight);

            if (area.Height > area.Width)
                x = 0;
            else
                y = 0;

            x = Math.Max(1, Math.Min(Globals.MaxBeltCount, x)) * (DXItemCell.CellWidth - 1) + 1;
            y = Math.Max(1, Math.Min(Globals.MaxBeltCount, y)) * (DXItemCell.CellHeight - 1) + 1;

            if (x >= y)
                x += 10;
            else
                y += 10;

            return GetSize(new Size(x, y));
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

                if (Grid != null)
                {
                    if (!Grid.IsDisposed)
                        Grid.Dispose();

                    Grid = null;
                }
            }

        }

        #endregion
    }
}