using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Reflection;
using C = Library.Network.ClientPackets;

namespace Client.Scenes.Views
{
    public sealed class MagicDialog : DXWindow
    {
        #region Properties

        private DXImageControl HeaderImage, BackgroundImage;

        private DXTabControl TabControl;
        public SortedDictionary<MagicSchool, MagicTab> SchoolTabs = new SortedDictionary<MagicSchool, MagicTab>();

        public Dictionary<MagicInfo, MagicCell> Magics = new Dictionary<MagicInfo, MagicCell>();

        public override void OnIsVisibleChanged(bool oValue, bool nValue)
        {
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
                    if (_classic)
                    {
                        Visible = false;
                        if (!Config.EscapeCloseAll)
                            e.Handled = true;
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

        public override WindowType Type => WindowType.MagicBox;

        public override bool CustomSize => false;

        public override bool AutomaticVisibility => false;
        
        #endregion

        public MagicDialog()
        {
            Size = new Size(419, 511);
            Movable = true;
            Sort = true;
            HasFooter = false;
            DropShadow = true;

            HeaderImage = new DXImageControl
            {
                Parent = this,
                LibraryFile = LibraryFile.Interface,
                Location = new Point(0, 0),
                IsControl = false
            };

            BackgroundImage = new DXImageControl
            {
                Parent = this,
                Index = 164,
                LibraryFile = LibraryFile.Interface,
                Location = new Point(0, 66),
                IsControl = false
            };

            TitleLabel.Text = CEnvir.Language.MagicDialogTitle;

            TabControl = new DXTabControl
            {
                Parent = this,
                Size = new Size(420, 448),
                Location = new Point(0, 40),
                MarginLeft = 56,
                Padding = 2,
                BackColour = Color.Empty
            };

            ApplyTheme();
        }

        #region 1.45 look

        // GameInter 1620 is 1.45's skill window: a 360x448 picture at (76,32) of its texture. Eight school buttons of 34 along
        // the top (their coloured pictures are 1640, 1642...; the pressed ones the odd numbers after them), the list inside a
        // gold frame with a scroll track on its right, a box below it and the close button bottom right.
        // Left out: 1.45's skill trees (1622-1636). They are drawn for 1.45's own skills; Zircon has more, so it is a list.
        public static readonly Rectangle ClassicPage = new Rectangle(76, 32, 360, 448);
        public static readonly Rectangle ClassicListArea = new Rectangle(20, 45, 298, 326);
        public static Point ClassicSchoolAt(int button) => new Point(45 + button * 34, 10);
        private static readonly MagicSchool[] ClassicSchools =
            { MagicSchool.Fire, MagicSchool.Ice, MagicSchool.Lightning, MagicSchool.Wind, MagicSchool.Holy, MagicSchool.Dark, MagicSchool.Phantom, MagicSchool.Physical };

        /// <summary>The 1.45 button a school is under: its own, or the claw (1.45's fighting skills) for a school 1.45 did not have.</summary>
        public static int ClassicSchoolButton(MagicSchool school)
        {
            int at = Array.IndexOf(ClassicSchools, school);
            return at < 0 ? ClassicSchools.Length - 1 : at;
        }

        private bool _classic;
        private int _classicButton = -1;
        private DXControl ClassicLayer, ClassicList;
        private DXVScrollBar ClassicScroll;
        private DXLabel ClassicText;
        private readonly DXImageControl[] ClassicButtons = new DXImageControl[8];
        private readonly List<MagicCell>[] ClassicCells = Enumerable.Range(0, 8).Select(_ => new List<MagicCell>()).ToArray();

        public bool IsClassic => _classic;

        public void ApplyTheme()
        {
            bool classic = Views.ClassicPage.Available(1620, 1640, 1655, 1428);
            if (classic == _classic) return;
            _classic = classic;

            if (classic && ClassicLayer == null) BuildClassic();
            Frameless = classic;
            DrawTexture = !classic;
            HeaderImage.Visible = BackgroundImage.Visible = TabControl.Visible = TitleLabel.Visible = CloseButton.Visible = !classic;
            if (ClassicLayer != null) ClassicLayer.Visible = classic;

            // The right edge stays: the window opens at the right of the screen and the two looks are not equally wide.
            int right = Location.X + Size.Width;
            Size = classic ? ClassicPage.Size : new Size(419, 511);
            Location = new Point(Math.Max(0, right - Size.Width), Location.Y);
            if (Settings != null) Settings.Location = Location;

            if (GameScene.Game?.User != null) CreateTabs();
        }

        private void BuildClassic()
        {
            BeforeDraw += (o, e) => { if (_classic) Views.ClassicPage.Draw(this, 1620, ClassicPage, Point.Empty); };
            ClassicLayer = new DXControl { Parent = this, Size = ClassicPage.Size, PassThrough = true, Visible = false };
            for (int i = 0; i < ClassicButtons.Length; i++)
            {
                int button = i;
                ClassicButtons[i] = new DXImageControl
                {
                    Parent = ClassicLayer,
                    LibraryFile = LibraryFile.Classic145GameInter,
                    Index = 1640 + i * 2,
                    Location = ClassicSchoolAt(i),
                    Visible = false,
                };
                ClassicButtons[i].MouseClick += (o, e) => ShowClassicSchool(button);
            }
            ClassicList = new DXControl { Parent = ClassicLayer, Location = ClassicListArea.Location, Size = ClassicListArea.Size };
            ClassicScroll = new DXVScrollBar
            {
                Parent = ClassicLayer,
                Location = new Point(320, 63),
                Size = new Size(18, 281),
                VisibleSize = ClassicListArea.Height,
                Change = 25,
                BackColour = Color.Empty,
                Border = false,
                UpButton = { LibraryFile = LibraryFile.Classic145GameInter, Index = 1428 },
                DownButton = { LibraryFile = LibraryFile.Classic145GameInter, Index = 1428 },
                PositionBar = { LibraryFile = LibraryFile.Classic145GameInter, Index = 1428 },
            };
            ClassicScroll.ValueChanged += (o, e) => PlaceClassicCells();
            ClassicList.MouseWheel += ClassicScroll.DoMouseWheel;
            ClassicText = new DXLabel
            {
                Parent = ClassicLayer,
                AutoSize = false,
                Location = new Point(26, 388),
                Size = new Size(268, 38),
                ForeColour = Color.FromArgb(230, 220, 190),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis,
                IsControl = false,
            };
            ClassicText.BeforeDraw += (o, e) => UpdateClassicText();
            Views.ClassicPage.Spot(ClassicLayer, new Rectangle(316, 401, 30, 30), CEnvir.Language.CommonControlClose, () => Visible = false);
        }

        private void CreateClassicCells(List<MagicInfo> magics)
        {
            foreach (MagicInfo magic in magics)
            {
                var cell = new MagicCell(true) { Parent = ClassicList, Info = magic, Visible = false };
                cell.MouseWheel += ClassicScroll.DoMouseWheel;
                Magics[magic] = cell;
                ClassicCells[ClassicSchoolButton(magic.School)].Add(cell);
            }
            for (int i = 0; i < ClassicButtons.Length; i++)
            {
                ClassicButtons[i].Visible = ClassicCells[i].Count > 0;
                ClassicButtons[i].Hint = ClassicSchoolNames(i);
            }
            // The school that was open stays open (a skill learnt remakes the list).
            int show = _classicButton >= 0 && ClassicCells[_classicButton].Count > 0 ? _classicButton : Array.FindIndex(ClassicCells, x => x.Count > 0);
            int scrolled = show == _classicButton ? ClassicScroll.Value : 0;
            ShowClassicSchool(show);
            ClassicScroll.Value = scrolled;
        }

        private string ClassicSchoolNames(int button) =>
            string.Join(" / ", ClassicCells[button].Select(x => x.Info.School).Where(x => x != MagicSchool.None).Distinct().OrderBy(x => x).Select(x => GameText.EnumText(x)));

        private void ShowClassicSchool(int button)
        {
            _classicButton = button;
            for (int i = 0; i < ClassicButtons.Length; i++)
            {
                ClassicButtons[i].Index = 1640 + i * 2 + (i == button ? 1 : 0);
                foreach (MagicCell cell in ClassicCells[i]) cell.Visible = i == button;
            }
            ClassicScroll.MaxValue = button < 0 ? 0 : ClassicCells[button].Count * MagicCell.ClassicPitch;
            ClassicScroll.Value = 0;
            PlaceClassicCells();
        }

        private void PlaceClassicCells()
        {
            if (_classicButton < 0) return;
            for (int i = 0; i < ClassicCells[_classicButton].Count; i++)
                ClassicCells[_classicButton][i].Location = new Point(0, i * MagicCell.ClassicPitch - ClassicScroll.Value);
        }

        private void UpdateClassicText()
        {
            if (_classicButton < 0 || MapObject.User?.Magics == null) { ClassicText.Text = string.Empty; return; }
            List<MagicCell> cells = ClassicCells[_classicButton];
            int learnt = cells.Count(x => MapObject.User.Magics.ContainsKey(x.Info));
            ClassicText.Text = $"{ClassicSchoolNames(_classicButton)}   {Assist.Text("已学", "Learnt")} {learnt} / {cells.Count}";
        }

        #endregion

        #region Methods

        public void CreateTabs()
        {
            var selectedSchool = SchoolTabs.FirstOrDefault(x => x.Value.Selected).Key;

            foreach (KeyValuePair<MagicSchool, MagicTab> pair in SchoolTabs)
                pair.Value.Dispose();

            SchoolTabs.Clear();
            foreach (List<MagicCell> cells in ClassicCells)
            {
                foreach (MagicCell cell in cells) cell.Dispose();
                cells.Clear();
            }
            Magics.Clear();

            List<MagicInfo> magics = Globals.MagicInfoList.Binding.ToList();
            magics.Sort((x1, x2) => x1.NeedLevel1.CompareTo(x2.NeedLevel1));

            switch (MapObject.User.Class)
            {
                case MirClass.Warrior:
                    HeaderImage.Index = 160;
                    break;
                case MirClass.Wizard:
                    HeaderImage.Index = 161;
                    break;
                case MirClass.Taoist:
                    HeaderImage.Index = 162;
                    break;
                case MirClass.Assassin:
                    HeaderImage.Index = 163;
                    break;
            }

            var classicMagics = new List<MagicInfo>();
            foreach (MagicInfo magic in magics)
            {
                var hasMagic = MapObject.User.Magics.TryGetValue(magic, out ClientUserMagic userMagic);

                if (!hasMagic && (!magic.MatchesClass(MapObject.User.Class) || magic.School == MagicSchool.None || magic.School == MagicSchool.Discipline)) continue;

                if (hasMagic && userMagic.ItemRequired)
                {
                    var magicItem = GameScene.Game.Equipment.FirstOrDefault(x => x != null && x.Info.ItemEffect == ItemEffect.MagicRing && x.Info.Shape == magic.Index);

                    if (magicItem == null) continue;
                }

                if (_classic)
                {
                    if (magic.School != MagicSchool.Discipline) classicMagics.Add(magic);
                    continue;
                }

                if (!SchoolTabs.TryGetValue(magic.School, out MagicTab tab))
                {
                    if (magic.School == MagicSchool.Discipline) continue;

                    SchoolTabs[magic.School] = tab = new MagicTab(magic.School);
                    tab.MouseWheel += tab.ScrollBar.DoMouseWheel;
                    tab.PassThrough = false;
                }

                MagicCell cell = new MagicCell
                {
                    Parent = tab,
                    Info = magic,
                    BackColour = Color.Empty
                };
                Magics[magic] = cell;
                cell.MouseWheel += tab.ScrollBar.DoMouseWheel;
            }

            if (_classic)
            {
                CreateClassicCells(classicMagics);
                return;
            }

            foreach (KeyValuePair<MagicSchool, MagicTab> dxTab in SchoolTabs)
            {
                dxTab.Value.Parent = TabControl;

                if (dxTab.Key == selectedSchool)
                {
                    dxTab.Value.Selected = true;
                }
            }
        }

        public void RefreshMagic(MagicInfo info)
        {
            if (Magics.ContainsKey(info))
                Magics[info].Refresh();
        }

        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                if (TabControl != null)
                {
                    if (!TabControl.IsDisposed)
                        TabControl.Dispose();

                    TabControl = null;
                }

                if (HeaderImage != null)
                {
                    if (!HeaderImage.IsDisposed)
                        HeaderImage.Dispose();

                    HeaderImage = null;
                }

                if (BackgroundImage != null)
                {
                    if (!BackgroundImage.IsDisposed)
                        BackgroundImage.Dispose();

                    BackgroundImage = null;
                }

                if (SchoolTabs != null)
                {
                    foreach (KeyValuePair<MagicSchool, MagicTab> pair in SchoolTabs)
                    {
                        if (pair.Value == null) continue;
                        if (pair.Value.IsDisposed) continue;

                        pair.Value.Dispose();
                    }
                    SchoolTabs.Clear();
                    SchoolTabs = null;
                }

                if (Magics != null)
                {
                    foreach (KeyValuePair<MagicInfo, MagicCell> pair in Magics)
                    {
                        if (pair.Value == null) continue;
                        if (pair.Value.IsDisposed) continue;

                        pair.Value.Dispose();
                    }
                    Magics.Clear();
                    Magics = null;
                }

            }

        }

        #endregion
    }

    public sealed class MagicTab : DXTab
    {
        #region Properties
        public DXVScrollBar ScrollBar;

        public override void OnSizeChanged(Size oValue, Size nValue)
        {
            base.OnSizeChanged(oValue, nValue);

            ScrollBar.Size = new Size(20, Size.Height + 6);
            ScrollBar.Location = new Point(Size.Width - 30, -2);

            int height = 9;

            foreach (DXControl control in Controls)
            {
                if (control is not MagicCell) continue;

                height += control.Size.Height + 5;
            }

            ScrollBar.MaxValue = height;

            ScrollBar.VisibleSize = Size.Height;
            UpdateLocations();
        }

        #endregion

        public MagicTab(MagicSchool school)
        {
            TabButton.LibraryFile = LibraryFile.Interface;
            TabButton.Hint = GameText.EnumText(school);

            BackColour = Color.Empty;
            Border = false;
            BorderColour = Color.Red;
            Location = new Point(10, 30);

            switch (school)
            {
                case MagicSchool.Active:
                    TabButton.Index = 166;
                    TabButton.HoverIndex = 167;
                    TabButton.PressedIndex = 167;
                    break;
                case MagicSchool.Passive:
                    TabButton.Index = 168;
                    TabButton.HoverIndex = 169;
                    TabButton.PressedIndex = 169;
                    break;
                case MagicSchool.Toggle:
                    TabButton.Index = 170;
                    TabButton.HoverIndex = 171;
                    TabButton.PressedIndex = 171;
                    break;
                case MagicSchool.Horse:
                    TabButton.ImageOffset = new Point(0, -4);
                    TabButton.IntersectParent = false;
                    TabButton.Index = 172;
                    TabButton.HoverIndex = 173;
                    TabButton.PressedIndex = 173;
                    break;
                case MagicSchool.Fire:
                    TabButton.Index = 174;
                    TabButton.HoverIndex = 175;
                    TabButton.PressedIndex = 175;
                    break;
                case MagicSchool.Ice:
                    TabButton.Index = 176;
                    TabButton.HoverIndex = 177;
                    TabButton.PressedIndex = 177;
                    break;
                case MagicSchool.Lightning:
                    TabButton.Index = 178;
                    TabButton.HoverIndex = 179;
                    TabButton.PressedIndex = 179;
                    break;
                case MagicSchool.Wind:
                    TabButton.Index = 180;
                    TabButton.HoverIndex = 181;
                    TabButton.PressedIndex = 181;
                    break;
                case MagicSchool.Phantom:
                    TabButton.Index = 182;
                    TabButton.HoverIndex = 183;
                    TabButton.PressedIndex = 183;
                    break;
                case MagicSchool.Holy:
                    TabButton.Index = 184;
                    TabButton.HoverIndex = 185;
                    TabButton.PressedIndex = 185;
                    break;
                case MagicSchool.Dark:
                    TabButton.Index = 186;
                    TabButton.HoverIndex = 187;
                    TabButton.PressedIndex = 187;
                    break;
                case MagicSchool.Physical:
                    TabButton.Index = 188;
                    TabButton.HoverIndex = 189;
                    TabButton.PressedIndex = 189;
                    break;
                case MagicSchool.Atrocity:
                    TabButton.Index = 190;
                    TabButton.HoverIndex = 191;
                    TabButton.PressedIndex = 191;
                    break;
                case MagicSchool.Kill:
                    TabButton.Index = 192;
                    TabButton.HoverIndex = 193;
                    TabButton.PressedIndex = 193;
                    break;
                case MagicSchool.Assassination:
                    TabButton.Index = 194;
                    TabButton.HoverIndex = 195;
                    TabButton.PressedIndex = 195;
                    break;
                case MagicSchool.None:
                    TabButton.Index = 170;
                    TabButton.HoverIndex = 171;
                    TabButton.PressedIndex = 171;
                    break;
            }

            ScrollBar = new DXVScrollBar
            {
                Parent = this,
                BackColour = Color.Empty,
                Border = false,
                UpButton = { Index = 61, LibraryFile = LibraryFile.Interface },
                DownButton = { Index = 62, LibraryFile = LibraryFile.Interface },
                PositionBar = { Index = 60, LibraryFile = LibraryFile.Interface },
                ShowBackgroundSlider = true,
            };
            ScrollBar.ValueChanged += (o, e) => UpdateLocations();
        }

        #region Methods

        public void UpdateLocations()
        {
            int y = -ScrollBar.Value + 7;

            foreach (DXControl control in Controls)
            {
                if (control is not MagicCell) continue;

                control.Location = new Point(5, y);
                y += control.Size.Height + 5;
            }
        }

        public override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);

            UpdateLocations();
        }

        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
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

    public sealed class MagicCell : DXControl
    {
        #region Properties

        #region Info
        public MagicInfo Info
        {
            get => _Info;
            set
            {
                if (_Info == value) return;

                MagicInfo oldValue = _Info;
                _Info = value;

                OnInfoChanged(oldValue, value);
            }
        }
        private MagicInfo _Info;
        public event EventHandler<EventArgs> InfoChanged;
        public void OnInfoChanged(MagicInfo oValue, MagicInfo nValue)
        {
            Image.Index = Info.Icon;
            NameLabel.Text = Info.Name;
            Refresh();
            InfoChanged?.Invoke(this, EventArgs.Empty);
        }
        #endregion

        public DXImageControl Background, Image, Level4Border;
        public DXImageControl ExperienceBar;
        public DXLabel NameLabel, LevelLabel, ExperienceLabel, KeyLabel;

        /// <summary>The 1.45 list's row: narrower, on the stone itself instead of Zircon's row picture.</summary>
        public const int ClassicPitch = 58;
        private readonly bool _classic;

        #endregion

        public MagicCell() : this(false) { }

        public MagicCell(bool classic)
        {
            _classic = classic;
            Size = classic ? new Size(MagicDialog.ClassicListArea.Width, 54) : new Size(369, 54);
            DrawTexture = true;

            Background = new DXImageControl
            {
                Parent = this,
                Index = 165,
                LibraryFile = LibraryFile.Interface,
                Location = new Point(0, 0),
                IsControl = false
            };

            Level4Border = new DXImageControl
            {
                Parent = this,
                LibraryFile = LibraryFile.GameInter2,
                Location = new Point(4, 4),
                Visible = false
            };
            Level4Border.MouseEnter += (o, e) => OnMouseEnter();
            Level4Border.MouseLeave += (o, e) => OnMouseLeave();

            Image = new DXImageControl
            {
                Parent = this,
                LibraryFile = LibraryFile.MagicIcon,
                Location = new Point(9, 9)
            };
            Image.MouseClick += Image_MouseClick;
            Image.KeyDown += Image_KeyDown;
            Image.MouseEnter += (o, e) => OnMouseEnter();
            Image.MouseLeave += (o, e) => OnMouseLeave();

            ExperienceBar = new DXImageControl
            {
                Parent = this,
                LibraryFile = LibraryFile.GameInter2,
                Location = new Point(110, 36),
                IsControl = false
            };
            ExperienceBar.Size = ExperienceBar.Library.GetSize(812);
            ExperienceBar.AfterDraw += ExperienceBarAfterDraw;

            NameLabel = new DXLabel
            {
                Parent = this,
                Location = new Point(55, 1),
                ForeColour = Color.White,
                IsControl = false,
            };

            KeyLabel = new DXLabel
            {
                Parent = Image,
                Font = new Font(Config.FontName, CEnvir.FontSize(10F), FontStyle.Bold),
                IsControl = false,
                ForeColour = Color.Aquamarine,
                AutoSize = false,
                Size = new Size(36, 36),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter
            };
            KeyLabel.SizeChanged += (o, e) => KeyLabel.Location = new Point(Image.Size.Width - KeyLabel.Size.Width, Image.Size.Height - KeyLabel.Size.Height);
            KeyLabel.MouseEnter += (o, e) => OnMouseEnter();
            KeyLabel.MouseLeave += (o, e) => OnMouseLeave();

            LevelLabel = new DXLabel
            {
                Parent = this,
                Location = new Point(57, 30),
                IsControl = false
            };

            ExperienceLabel = new DXLabel
            {
                Parent = this,
                IsControl = false
            };
            ExperienceLabel.SizeChanged += (o, e) => ExperienceLabel.Location = new Point(Size.Width - ExperienceLabel.Size.Width - 6, 17);

            if (!classic) return;
            Background.Visible = false;
            BackColour = Color.FromArgb(120, 0, 0, 0);
            Border = true;
            BorderColour = Color.FromArgb(110, 95, 60);
            ExperienceBar.FixedSize = true;
            ExperienceBar.Size = new Size(Size.Width - 110 - 8, ExperienceBar.Size.Height);
            ExperienceBar.DrawTexture = true;
            ExperienceBar.BackColour = Color.FromArgb(160, 0, 0, 0);
        }

        #region Methods
        private void Image_MouseClick(object sender, MouseEventArgs e)
        {
            if (GameScene.Game.Observer) return;

            ClientUserMagic magic;

            if (!MapObject.User.Magics.TryGetValue(Info, out magic)) return;

            switch (GameScene.Game.MagicBarBox.SpellSet)
            {
                case 1:
                    magic.Set1Key = SpellKey.None;
                    break;
                case 2:
                    magic.Set2Key = SpellKey.None;
                    break;
                case 3:
                    magic.Set3Key = SpellKey.None;
                    break;
                case 4:
                    magic.Set4Key = SpellKey.None;
                    break;

            }

            CEnvir.Enqueue(new C.MagicKey { Magic = magic.Info.Magic, Set1Key = magic.Set1Key, Set2Key = magic.Set2Key, Set3Key = magic.Set3Key, Set4Key = magic.Set4Key });
            Refresh();
            GameScene.Game.MagicBarBox.UpdateIcons();
        }

        private void Image_KeyDown(object sender, KeyEventArgs e)
        {
            if (GameScene.Game.Observer) return;

            if (e.Handled) return;
            if (MouseControl != Image) return;

            SpellKey key = SpellKey.None;

            foreach (KeyBindAction action in CEnvir.GetKeyAction(e.KeyCode))
            {
                switch (action)
                {
                    case KeyBindAction.SpellUse01:
                        key = SpellKey.Spell01;
                        break;
                    case KeyBindAction.SpellUse02:
                        key = SpellKey.Spell02;
                        break;
                    case KeyBindAction.SpellUse03:
                        key = SpellKey.Spell03;
                        break;
                    case KeyBindAction.SpellUse04:
                        key = SpellKey.Spell04;
                        break;
                    case KeyBindAction.SpellUse05:
                        key = SpellKey.Spell05;
                        break;
                    case KeyBindAction.SpellUse06:
                        key = SpellKey.Spell06;
                        break;
                    case KeyBindAction.SpellUse07:
                        key = SpellKey.Spell07;
                        break;
                    case KeyBindAction.SpellUse08:
                        key = SpellKey.Spell08;
                        break;
                    case KeyBindAction.SpellUse09:
                        key = SpellKey.Spell09;
                        break;
                    case KeyBindAction.SpellUse10:
                        key = SpellKey.Spell10;
                        break;
                    case KeyBindAction.SpellUse11:
                        key = SpellKey.Spell11;
                        break;
                    case KeyBindAction.SpellUse12:
                        key = SpellKey.Spell12;
                        break;
                    case KeyBindAction.SpellUse13:
                        key = SpellKey.Spell13;
                        break;
                    case KeyBindAction.SpellUse14:
                        key = SpellKey.Spell14;
                        break;
                    case KeyBindAction.SpellUse15:
                        key = SpellKey.Spell15;
                        break;
                    case KeyBindAction.SpellUse16:
                        key = SpellKey.Spell16;
                        break;
                    case KeyBindAction.SpellUse17:
                        key = SpellKey.Spell17;
                        break;
                    case KeyBindAction.SpellUse18:
                        key = SpellKey.Spell18;
                        break;
                    case KeyBindAction.SpellUse19:
                        key = SpellKey.Spell19;
                        break;
                    case KeyBindAction.SpellUse20:
                        key = SpellKey.Spell20;
                        break;
                    case KeyBindAction.SpellUse21:
                        key = SpellKey.Spell21;
                        break;
                    case KeyBindAction.SpellUse22:
                        key = SpellKey.Spell22;
                        break;
                    case KeyBindAction.SpellUse23:
                        key = SpellKey.Spell23;
                        break;
                    case KeyBindAction.SpellUse24:
                        key = SpellKey.Spell24;
                        break;
                    default:
                        continue;
                }

                e.Handled = true;
            }

            if (key == SpellKey.None) return;

            ClientUserMagic magic;

            if (!MapObject.User.Magics.TryGetValue(Info, out magic)) return;

            switch (GameScene.Game.MagicBarBox.SpellSet)
            {
                case 1:
                    magic.Set1Key = key;
                    break;
                case 2:
                    magic.Set2Key = key;
                    break;
                case 3:
                    magic.Set3Key = key;
                    break;
                case 4:
                    magic.Set4Key = key;
                    break;

            }

            foreach (KeyValuePair<MagicInfo, ClientUserMagic> pair in MapObject.User.Magics)
            {
                if (pair.Key == magic.Info) continue;

                if (pair.Value.Set1Key == magic.Set1Key && magic.Set1Key != SpellKey.None)
                {
                    pair.Value.Set1Key = SpellKey.None;

                    GameScene.Game.MagicBox.RefreshMagic(pair.Key);
                    GameScene.Game.CharacterBox.RefreshDisciplineMagic(pair.Key);
                }

                if (pair.Value.Set2Key == magic.Set2Key && magic.Set2Key != SpellKey.None)
                {
                    pair.Value.Set2Key = SpellKey.None;

                    GameScene.Game.MagicBox.RefreshMagic(pair.Key);
                    GameScene.Game.CharacterBox.RefreshDisciplineMagic(pair.Key);
                }

                if (pair.Value.Set3Key == magic.Set3Key && magic.Set3Key != SpellKey.None)
                {
                    pair.Value.Set3Key = SpellKey.None;

                    GameScene.Game.MagicBox.RefreshMagic(pair.Key);
                    GameScene.Game.CharacterBox.RefreshDisciplineMagic(pair.Key);
                }

                if (pair.Value.Set4Key == magic.Set4Key && magic.Set4Key != SpellKey.None)
                {
                    pair.Value.Set4Key = SpellKey.None;

                    GameScene.Game.MagicBox.RefreshMagic(pair.Key);
                    GameScene.Game.CharacterBox.RefreshDisciplineMagic(pair.Key);
                }

            }

            CEnvir.Enqueue(new C.MagicKey { Magic = magic.Info.Magic, Set1Key = magic.Set1Key, Set2Key = magic.Set2Key, Set3Key = magic.Set3Key, Set4Key = magic.Set4Key });
            Refresh();
            GameScene.Game.MagicBarBox.UpdateIcons();
        }

        public override void OnMouseEnter()
        {
            GameScene.Game.MouseMagic = Info;
        }
        public override void OnMouseLeave()
        {
            GameScene.Game.MouseMagic = null;
        }

        private void ExperienceBarAfterDraw(object sender, EventArgs e)
        {
            ClientUserMagic magic;

            if (!MapObject.User.Magics.TryGetValue(Info, out magic)) return;

            //Get percent.
            if (!ExperienceBar.Library.TryGetTexture(812, ImageType.Image, out MirImage image, out var texture, out var sourceRectangle)) return;

            // The 1.45 row is narrower than the bar's picture: the picture is drawn as wide as the bar.
            int width = _classic ? ExperienceBar.Size.Width : image.Width;
            int x = (ExperienceBar.Size.Width - width) / 2;
            int y = (ExperienceBar.Size.Height - image.Height) / 2;

            float percent = 1F;

            if (magic.Level < CEnvir.MagicMaxLevel)
            {
                switch (magic.Level)
                {
                    case 0:
                        if (magic.Info.Experience1 == 0) return;
                        percent = (float)Math.Min(1, Math.Max(0, magic.Experience / (decimal)magic.Info.Experience1));
                        break;
                    case 1:
                        if (magic.Info.Experience2 == 0) return;
                        percent = (float)Math.Min(1, Math.Max(0, magic.Experience / (decimal)magic.Info.Experience2));
                        break;
                    case 2:
                        if (magic.Info.Experience3 == 0) return;
                        percent = (float)Math.Min(1, Math.Max(0, magic.Experience / (decimal)magic.Info.Experience3));
                        break;
                    default:
                        if (magic.Info.Experience3 == 0) return;
                        percent = (float)Math.Min(1, Math.Max(0, magic.Experience / (decimal)((magic.Level - 2) * 500)));
                        break;
                }
            }

            if (percent == 0) return;

            PresentTexture(texture, sourceRectangle, this, new Rectangle(ExperienceBar.DisplayArea.X + x, ExperienceBar.DisplayArea.Y + y, (int)(width * percent), image.Height), Color.White, ExperienceBar);
        }

        public void Refresh()
        {
            if (MapObject.User == null) return;

            if (MapObject.User.Magics.TryGetValue(Info, out ClientUserMagic magic))
            {
                float opacity = 1F;

                Background.ImageOpacity = opacity;
                Image.ImageOpacity = opacity;
                Level4Border.ImageOpacity = opacity;
                NameLabel.Opacity = opacity;
                LevelLabel.Opacity = opacity;
                ExperienceLabel.Opacity = opacity;

                Image.IsEnabled = true;
                LevelLabel.Text = string.Format(CEnvir.Language.ViewsUiMagicLevelFormat, magic.Level);
                LevelLabel.ForeColour = Constants.PrimaryColour;
                ExperienceBar.Visible = true;
                LevelLabel.Location = new Point(57, 30);

                SpellKey key = SpellKey.None;
                switch (GameScene.Game.MagicBarBox.SpellSet)
                {
                    case 1:
                        key = magic.Set1Key;
                        break;
                    case 2:
                        key = magic.Set2Key;
                        break;
                    case 3:
                        key = magic.Set3Key;
                        break;
                    case 4:
                        key = magic.Set4Key;
                        break;
                }

                Type type = typeof(SpellKey);

                MemberInfo[] infos = type.GetMember(key.ToString());

                DescriptionAttribute description = infos[0].GetCustomAttribute<DescriptionAttribute>();
                KeyLabel.Text = description?.Description;

                Level4Border.Visible = true;
                Level4Border.Index = UpdateBorder(magic.Info.School);

                if (Info.NeedLevel1 > MapObject.User.Level)
                {
                    ExperienceLabel.Text = string.Format(CEnvir.Language.ViewsUiMagicRequiredLevelFormat, Info.NeedLevel1);
                    ExperienceLabel.ForeColour = Color.Red;
                }
                else
                {
                    if (magic.Level < CEnvir.MagicMaxLevel)
                    {
                        switch (magic.Level)
                        {
                            case 0:
                                ExperienceLabel.Text = string.Format(CEnvir.Language.ViewsUiMagicExperienceFormat, magic.Experience, magic.Info.Experience1);
                                break;
                            case 1:
                                ExperienceLabel.Text = string.Format(CEnvir.Language.ViewsUiMagicExperienceFormat, magic.Experience, magic.Info.Experience2);
                                break;
                            case 2:
                                ExperienceLabel.Text = string.Format(CEnvir.Language.ViewsUiMagicExperienceFormat, magic.Experience, magic.Info.Experience3);
                                break;
                            default:
                                ExperienceLabel.Text = string.Format(CEnvir.Language.ViewsUiMagicExperienceFormat, magic.Experience, (magic.Level - 2) * 500);
                                break;
                        }
                    }
                    else
                    {
                        ExperienceLabel.Text = CEnvir.Language.ViewsUiMagicExperienceMaxLevel;
                    }
                    ExperienceLabel.ForeColour = Constants.PrimaryColour;
                }
            }
            else
            {
                float opacity = MapObject.User.Level >= Info.NeedLevel1 ? 1F : 0.3F;

                Background.ImageOpacity = opacity;
                Image.ImageOpacity = opacity;
                Level4Border.ImageOpacity = opacity;
                NameLabel.Opacity = opacity;
                LevelLabel.Opacity = opacity;
                ExperienceLabel.Opacity = opacity;

                Level4Border.Visible = false;
                ExperienceBar.Visible = !_classic; // its dark track would run through the text
                Image.IsEnabled = false;
                LevelLabel.Text = CEnvir.Language.ViewsUiMagicNotLearned;
                LevelLabel.ForeColour = Color.Red;
                LevelLabel.Location = new Point(57, 17);

                ExperienceLabel.Text = string.Format(CEnvir.Language.ViewsUiMagicRequiredLevelFormat, Info.NeedLevel1);
                ExperienceLabel.ForeColour = MapObject.User.Level >= Info.NeedLevel1 ? Color.LimeGreen : Color.Red;
            }

            if (this == MouseControl)
            {
                GameScene.Game.MouseMagic = null;
                GameScene.Game.MouseMagic = Info;
            }
        }

        public int UpdateBorder(MagicSchool school)
        {
            int index = 0;

            switch (school)
            {
                case MagicSchool.Passive:
                    index = 860;
                    break;
                case MagicSchool.Active:
                    index = 861;
                    break;
                case MagicSchool.Toggle:
                    index = 862;
                    break;
                case MagicSchool.Fire:
                    index = 870;
                    break;
                case MagicSchool.Ice:
                    index = 871;
                    break;
                case MagicSchool.Lightning:
                    index = 872;
                    break;
                case MagicSchool.Wind:
                    index = 873;
                    break;
                case MagicSchool.Phantom:
                    index = 874;
                    break;
                case MagicSchool.Holy:
                    index = 880;
                    break;
                case MagicSchool.Dark:
                    index = 881;
                    break;
                case MagicSchool.Physical:
                    index = 883;
                    break;
                case MagicSchool.Atrocity:
                    index = 890;
                    break;
                case MagicSchool.Kill:
                    index = 891;
                    break;
                case MagicSchool.Assassination:
                    index = 892;
                    break;
                case MagicSchool.Horse:
                    index = 815;
                    break;
                case MagicSchool.None:
                    break;
            }

            return index;
        }

        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                _Info = null;
                InfoChanged = null;

                if (Image != null)
                {
                    if (!Image.IsDisposed)
                        Image.Dispose();

                    Image = null;
                }

                if (ExperienceBar != null)
                {
                    if (!ExperienceBar.IsDisposed)
                        ExperienceBar.Dispose();

                    ExperienceBar = null;
                }

                if (NameLabel != null)
                {
                    if (!NameLabel.IsDisposed)
                        NameLabel.Dispose();

                    NameLabel = null;
                }

                if (LevelLabel != null)
                {
                    if (!LevelLabel.IsDisposed)
                        LevelLabel.Dispose();

                    LevelLabel = null;
                }

                if (ExperienceLabel != null)
                {
                    if (!ExperienceLabel.IsDisposed)
                        ExperienceLabel.Dispose();

                    ExperienceLabel = null;
                }

                if (KeyLabel != null)
                {
                    if (!KeyLabel.IsDisposed)
                        KeyLabel.Dispose();

                    KeyLabel = null;
                }
            }
        }

        #endregion
    }
}
