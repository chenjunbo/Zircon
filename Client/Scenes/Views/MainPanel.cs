using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using System;
using System.Linq;
using System.Drawing;
using C = Library.Network.ClientPackets;

//Cleaned
namespace Client.Scenes.Views
{
    public sealed class MainPanel : DXImageControl
    {
        #region Properties

        public DXControl HealthBar, ManaBar, FocusBar;
        public DXImageControl ExperienceBar, NewMailIcon, CompletedQuestIcon, AvailableQuestIcon;

        public DXImageControl ClassImage, LevelImage, ACImage, MACImage, DCImage, MCImage, SCImage, FPImage, CPImage;
        public DXLabel ClassLabel, LevelLabel, FPLabel, CPLabel, ACLabel, DCLabel, SCLabel, MACLabel, MCLabel, HealthLabel, ManaLabel, FocusLabel, AttackModeLabel, PetModeLabel;

        DXButton CharacterButton, InventoryButton, SpellButton, QuestButton, MailButton, BeltButton, GroupButton, MenuButton, CashShopButton;
        #endregion

        public MainPanel()
        {
            LibraryFile = LibraryFile.GameInter;
            Index = 50;

            CEnvir.LibraryList.TryGetValue(LibraryFile, out MirLibrary barLibrary);

            ExperienceBar = new DXImageControl
            {
                Parent = this,
                LibraryFile = LibraryFile.GameInter,
                Index = 51,
                HintPosition = HintPosition.FixedY
            };
            ExperienceBar.Location = new Point((Size.Width - ExperienceBar.Size.Width) / 2 + 1, 2 + 1);
            ExperienceBar.BeforeDraw += (o, e) =>
            {
                if (barLibrary == null) return;

                decimal maxExperience = MapObject.User.MaxExperience;
                if (maxExperience <= 0) return;

                //Get percent.
                if (!barLibrary.TryGetTexture(56, ImageType.Image, out MirImage image, out var texture, out var sourceRectangle)) return;

                int x = (ExperienceBar.Size.Width - image.Width) / 2;
                int y = (ExperienceBar.Size.Height - image.Height) / 2;


                float percent = (float)Math.Min(1, Math.Max(0, MapObject.User.Experience / maxExperience));

                if (percent == 0) return;



                PresentTexture(texture, sourceRectangle, this, new Rectangle(ExperienceBar.DisplayArea.X + x, ExperienceBar.DisplayArea.Y + y - 1, (int)(image.Width * percent), image.Height), Color.White, ExperienceBar);
            };

            HealthBar = new DXControl
            {
                Parent = this,
                Location = new Point(35, 22),
                Size = barLibrary.GetSize(52),
            };
            HealthBar.BeforeDraw += (o, e) =>
            {
                if (barLibrary == null) return;

                if (MapObject.User.Stats[Stat.Health] == 0) return;

                float percent = Math.Min(1, Math.Max(0, MapObject.User.CurrentHP / (float)MapObject.User.Stats[Stat.Health]));

                if (percent == 0) return;

                if (!barLibrary.TryGetTexture(52, ImageType.Image, out MirImage image, out var texture, out var sourceRectangle)) return;

                PresentTexture(texture, sourceRectangle, this, new Rectangle(HealthBar.DisplayArea.X, HealthBar.DisplayArea.Y, (int)(image.Width * percent), image.Height), Color.White, HealthBar);
            };
            ManaBar = new DXControl
            {
                Parent = this,
                Location = new Point(35, 36),
                Size = barLibrary.GetSize(52),
            };
            ManaBar.BeforeDraw += (o, e) =>
            {
                if (barLibrary == null) return;

                if (MapObject.User.Stats[Stat.Mana] == 0) return;

                float percent = Math.Min(1, Math.Max(0, MapObject.User.CurrentMP / (float)MapObject.User.Stats[Stat.Mana]));

                if (percent == 0) return;

                if (!barLibrary.TryGetTexture(54, ImageType.Image, out MirImage image, out var texture, out var sourceRectangle)) return;

                PresentTexture(texture, sourceRectangle, this, new Rectangle(ManaBar.DisplayArea.X, ManaBar.DisplayArea.Y, (int)(image.Width * percent), image.Height), Color.White, ManaBar);
            };

            FocusBar = new DXImageControl
            {
                Parent = this,
                Location = new Point(35, 50),
                LibraryFile = LibraryFile.GameInter,
                Size = barLibrary.GetSize(58),
            };
            FocusBar.BeforeDraw += (o, e) =>
            {
                if (barLibrary == null) return;

                if (MapObject.User.Stats[Stat.Focus] == 0) return;

                float percent = Math.Min(1, Math.Max(0, MapObject.User.CurrentFP / (float)MapObject.User.Stats[Stat.Focus]));

                if (percent == 0) return;

                var glow = CEnvir.Now.Second % 2 == 0 && percent == 1;

                if (!barLibrary.TryGetTexture(glow ? 59 : 58, ImageType.Image, out MirImage image, out var texture, out var sourceRectangle)) return;

                PresentTexture(texture, sourceRectangle, this, new Rectangle(FocusBar.DisplayArea.X, FocusBar.DisplayArea.Y, (int)(image.Width * percent), image.Height), Color.White, FocusBar);
            };

            CharacterButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 82,
                Parent = this,
                Location = new Point(650, 23),
                Hint = string.Format(CEnvir.Language.MainPanelCharacterButtonHint, CEnvir.GetKeyBindLabel(UserModels.KeyBindAction.CharacterWindow)),
                HintPosition = HintPosition.TopLeft
            };
            CharacterButton.MouseClick += (o, e) =>
            {
                GameScene.Game.CharacterBox.Visible = !GameScene.Game.CharacterBox.Visible;
            };

            InventoryButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 87,
                Parent = this,
                Location = new Point(689, 23),
                Hint = string.Format(CEnvir.Language.MainPanelInventoryButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.InventoryWindow)) + "\r\n" + string.Format(CEnvir.Language.MainPanelCompanionButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.CompanionWindow)),
                HintPosition = HintPosition.TopLeft
            };
            InventoryButton.MouseClick += (o, e) => GameScene.Game.InventoryBox.Visible = !GameScene.Game.InventoryBox.Visible;

            SpellButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 92,
                Parent = this,
                Location = new Point(728, 23),
                Hint = string.Format(CEnvir.Language.MainPanelSpellButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.MagicWindow)),
                HintPosition = HintPosition.TopLeft
            };
            SpellButton.MouseClick += (o, e) => GameScene.Game.MagicBox.Visible = !GameScene.Game.MagicBox.Visible;

            QuestButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 112,
                Parent = this,
                Location = new Point(767, 23),
                Hint = string.Format(CEnvir.Language.MainPanelQuestButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.QuestLogWindow)),
                HintPosition = HintPosition.TopLeft
            };
            QuestButton.MouseClick += (o, e) => GameScene.Game.QuestBox.Visible = !GameScene.Game.QuestBox.Visible;

            MailButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 97,
                Parent = this,
                Location = new Point(806, 23),
                Hint = string.Format(CEnvir.Language.MainPanelMailButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.MailBoxWindow)),
                HintPosition = HintPosition.TopLeft
            };
            MailButton.MouseClick += (o, e) =>
            {
                GameScene.Game.CommunicationBox.Visible = !GameScene.Game.CommunicationBox.Visible;
            };

            NewMailIcon = new DXImageControl
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 240,
                Parent = MailButton,
                IsControl = false,
                Location = new Point(2, 2),
                Visible = false,
            };

            AvailableQuestIcon = new DXImageControl
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 240,
                Parent = QuestButton,
                IsControl = false,
                Location = new Point(2, 2),
                Visible = false,
            };
            AvailableQuestIcon.VisibleChanged += (o, e) =>
            {
                if (AvailableQuestIcon.Visible)
                    CompletedQuestIcon.Location = new Point(2, QuestButton.Size.Height - CompletedQuestIcon.Size.Height);
                else
                    CompletedQuestIcon.Location = new Point(2, 2);
            };

            CompletedQuestIcon = new DXImageControl
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 241,
                Parent = QuestButton,
                IsControl = false,
                Location = new Point(2, 2),
                Visible = false,
            };

            BeltButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 107,
                Parent = this,
                Location = new Point(845, 23),
                Hint = string.Format(CEnvir.Language.MainPanelBeltButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.BeltWindow)),
                HintPosition = HintPosition.TopLeft
            };
            BeltButton.MouseClick += (o, e) => GameScene.Game.BeltBox.Visible = !GameScene.Game.BeltBox.Visible;

            GroupButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 102,
                Parent = this,
                Location = new Point(884, 23),
                Hint = string.Format(CEnvir.Language.MainPanelGroupButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.GroupWindow)),
                HintPosition = HintPosition.TopLeft
            };
            GroupButton.MouseClick += (o, e) => GameScene.Game.GroupBox.Visible = !GameScene.Game.GroupBox.Visible;

            MenuButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 117,
                Parent = this,
                Location = new Point(923, 23),
                Hint = string.Format(CEnvir.Language.MainPanelMenuButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.MenuWindow)),
                HintPosition = HintPosition.TopLeft
            };
            MenuButton.MouseClick += (o, e) => GameScene.Game.ToggleMenu();

            CashShopButton = new DXButton
            {
                LibraryFile = LibraryFile.GameInter,
                Index = 122,
                Parent = this,
                Location = new Point(972, 16),
                Hint = string.Format(CEnvir.Language.MainPanelCashShopButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.GameStoreWindow)),
                HintPosition = HintPosition.TopLeft
            };
            CashShopButton.MouseClick += (o, e) =>
            {
                GameScene.Game.GameStoreBox.Visible = !GameScene.Game.GameStoreBox.Visible;
            };

            #region Image Stat Labels
            ClassImage = new DXImageControl
            {
                Parent = this,
                Index = 70,
                LibraryFile = LibraryFile.GameInter,
                Location = new Point(277, 25),
                Hint = CEnvir.Language.MainPanelClassHint
            };
            LevelImage = new DXImageControl
            {
                Parent = this,
                Index = 71,
                LibraryFile = LibraryFile.GameInter,
                Location = new Point(277, 45),
                Hint = CEnvir.Language.MainPanelLevelHint
            };

            FPImage = new DXImageControl
            {
                Parent = this,
                Index = 72,
                LibraryFile = LibraryFile.GameInter,
                Location = new Point(362, 25)
            };
            CPImage = new DXImageControl
            {
                Parent = this,
                Index = 73,
                LibraryFile = LibraryFile.GameInter,
                Location = new Point(362, 45)
            };

            ACImage = new DXImageControl
            {
                Parent = this,
                Index = 66,
                LibraryFile = LibraryFile.GameInter,
                Location = new Point(445, 25)
            };
            DCImage = new DXImageControl
            {
                Parent = this,
                Index = 65,
                LibraryFile = LibraryFile.GameInter,
                Location = new Point(445, 45)
            };

            MACImage = new DXImageControl
            {
                Parent = this,
                Index = 63,
                LibraryFile = LibraryFile.GameInter,
                Location = new Point(531, 25)
            };
            MCImage = new DXImageControl
            {
                Parent = this,
                Index = 62,
                LibraryFile = LibraryFile.GameInter,
                Location = new Point(541, 45)
            };
            SCImage = new DXImageControl
            {
                Parent = this,
                Index = 64,
                LibraryFile = LibraryFile.GameInter,
                Location = new Point(547, 45)
            };

            #endregion

            ClassLabel = new DXLabel
            {
                AutoSize = false,
                Parent = this,
                Font = new Font(Config.FontName, CEnvir.FontSize(8F)),
                Location = new Point(300, 20),
                Size = new Size(60, 16),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                ForeColour = Color.White
            };

            LevelLabel = new DXLabel
            {
                AutoSize = false,
                Parent = this,
                Font = new Font(Config.FontName, CEnvir.FontSize(8F)),
                Location = new Point(300, 40),
                Size = new Size(60, 16),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                ForeColour = Color.White
            };

            //FP
            FPLabel = new DXLabel
            {
                AutoSize = false,
                Parent = this,
                Font = new Font(Config.FontName, CEnvir.FontSize(8F)),
                Location = new Point(385, 20),
                Size = new Size(60, 16),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                ForeColour = Color.White
            };

            CPLabel = new DXLabel
            {
                AutoSize = false,
                Parent = this,
                Font = new Font(Config.FontName, CEnvir.FontSize(8F)),

                Location = new Point(385, 40),
                Size = new Size(60, 16),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                ForeColour = Color.White
            };

            ACLabel = new DXLabel
            {
                AutoSize = false,
                Parent = this,
                Font = new Font(Config.FontName, CEnvir.FontSize(8F)),
                Location = new Point(470, 20),
                Size = new Size(60, 16),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                ForeColour = Color.White
            };

            DCLabel = new DXLabel
            {
                AutoSize = false,
                Parent = this,
                Font = new Font(Config.FontName, CEnvir.FontSize(8F)),
                Location = new Point(470, 40),
                Size = new Size(60, 16),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                ForeColour = Color.White
            };

            MACLabel = new DXLabel
            {
                AutoSize = false,
                Parent = this,
                Font = new Font(Config.FontName, CEnvir.FontSize(8F)),
                Location = new Point(567, 20),
                Size = new Size(60, 16),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                ForeColour = Color.White
            };

            MCLabel = new DXLabel
            {
                AutoSize = false,
                Parent = this,
                Font = new Font(Config.FontName, CEnvir.FontSize(8F)),
                Location = new Point(567, 40),
                Size = new Size(60, 16),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                ForeColour = Color.White
            };
            MCLabel.VisibleChanged += (o, e) => MCImage.Visible = MCLabel.Visible;

            SCLabel = new DXLabel
            {
                AutoSize = false,
                Parent = this,
                Font = new Font(Config.FontName, CEnvir.FontSize(8F)),
                Location = new Point(567, 40),
                Size = new Size(60, 16),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                ForeColour = Color.White
            };
            SCLabel.VisibleChanged += (o, e) => SCImage.Visible = SCLabel.Visible;

            HealthLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter
            };
            HealthLabel.SizeChanged += (o, e) =>
            {
                HealthLabel.Location = new Point(HealthBar.Location.X + (HealthBar.Size.Width - HealthLabel.Size.Width) / 2, HealthBar.Location.Y + (HealthBar.Size.Height - HealthLabel.Size.Height) / 2);
            };

            ManaLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter
            };
            ManaLabel.SizeChanged += (o, e) =>
            {
                ManaLabel.Location = new Point(ManaBar.Location.X + (ManaBar.Size.Width - ManaLabel.Size.Width) / 2, ManaBar.Location.Y + (ManaBar.Size.Height - ManaLabel.Size.Height) / 2);
            };

            FocusLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.White,
                Outline = true,
                OutlineColour = Color.Black,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                Visible = false
            };
            FocusLabel.SizeChanged += (o, e) =>
            {
                FocusLabel.Location = new Point(FocusBar.Location.X + (FocusBar.Size.Width - FocusLabel.Size.Width) / 2, FocusBar.Location.Y + (FocusBar.Size.Height - FocusLabel.Size.Height) / 2);
            };

            AttackModeLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.Cyan,
                Outline = true,
                OutlineColour = Color.Black,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                Visible = false
            };
            AttackModeLabel.SizeChanged += (o, e) =>
            {
                AttackModeLabel.Location = new Point(FocusBar.Location.X, FocusBar.Location.Y + (FocusBar.Size.Height - AttackModeLabel.Size.Height) / 2 - 2);
            };

            PetModeLabel = new DXLabel
            {
                Parent = this,
                ForeColour = Color.Cyan,
                Outline = true,
                OutlineColour = Color.Black,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                Visible = false
            };
            PetModeLabel.SizeChanged += (o, e) =>
            {
                PetModeLabel.Location = new Point(FocusBar.Location.X + FocusBar.Size.Width - PetModeLabel.Size.Width, FocusBar.Location.Y + (FocusBar.Size.Height - PetModeLabel.Size.Height) / 2 - 2);
            };

            // P7: everything above is the Zircon bar. It moves onto one layer so a theme can swap the whole bar.
            ZirconLayer = new DXControl { Parent = this, Size = Size, PassThrough = true, CacheChildControls = true };
            foreach (DXControl control in Controls.ToArray())
                if (control != ZirconLayer) control.Parent = ZirconLayer;

            ApplyTheme();
        }

        #region P7 themes

        private DXControl ZirconLayer, ClassicLayer;
        private static UserObject ClassicUser => GameScene.Game?.User;
        private DXLabel[] ClassicPortraitButtons;

        /// <summary>
        /// The portrait's shortcut buttons (chat box coordinates): the bar grows with the screen, they and their text stay the
        /// size of other windows' text (user 2026-12-29: far too big at 1920x1080). In one row above the health bar when four
        /// fit side by side, else two by two.
        /// </summary>
        public static Rectangle[] ClassicPortraitButtonPlaces(float scale, int width = 40)
        {
            int w = Math.Min(40, (int)Math.Ceiling(width / scale)), h = Math.Min(15, (int)Math.Ceiling(16 / scale));
            int columns = (w + 1) * 4 - 1 <= ClassicPortraitArea.Width - 2 ? 4 : 2, rows = 4 / columns;
            int left = ClassicPortraitArea.X + (ClassicPortraitArea.Width - ((w + 1) * columns - 1)) / 2, top = ClassicPortraitArea.Bottom - 8 - (h + 1) * rows;
            return Enumerable.Range(0, 4).Select(i => new Rectangle(left + i % columns * (w + 1), top + i / columns * (h + 1), w, h)).ToArray();
        }

        private void LayoutPortraitButtons()
        {
            if (ClassicPortraitButtons == null) return;
            Rectangle[] places = ClassicPortraitButtonPlaces(BarScale, GameText.Chinese ? 40 : 50);
            for (int i = 0; i < places.Length; i++)
            {
                ClassicPortraitButtons[i].Font = new Font(Config.FontName, CEnvir.FontSize(8F / BarScale));
                ClassicPortraitButtons[i].Location = places[i].Location;
                ClassicPortraitButtons[i].Size = places[i].Size;
            }
        }

        private static void ConfirmClassic(string question, string caption, DXButton action)
        {
            DXMessageBox box = new DXMessageBox(question, caption, DXMessageBoxButtons.YesNo);
            box.YesButton.MouseClick += (o, e) => action.InvokeMouseClick();
        }
        private DXLabel ClassicVitalsLabel, ClassicACLabel, ClassicDCLabel, ClassicModeLabel, ClassicLevelLabel;
        private DXControl ClassicMailButton, ClassicQuestButton, ClassicChatFrame, ClassicPaneFill, ClassicPortrait;
        /// <summary>The portrait in the chat box's right pane (chat box coordinates): 1.45's faces are 84x94, a health bar under them.</summary>
        public static readonly Rectangle ClassicPortraitArea = new Rectangle(355, 32, 84, 102);

        /// <summary>1.45's portraits (ProgUse 650-655): warrior, wizard, taoist, each male then female. None for the assassin.</summary>
        public static int ClassicPortraitIndex(MirClass job, MirGender gender) => job switch
        {
            MirClass.Warrior => 650,
            MirClass.Wizard => 652,
            MirClass.Taoist => 654,
            _ => -1,
        } is int i && i >= 0 ? i + (gender == MirGender.Female ? 1 : 0) : -1;
        /// <summary>
        /// 1.45: how much bigger the bar is drawn, so it spans the screen as it did at 800x600 (1 under the Zircon style).
        /// Its controls keep their 800-wide layout; drawing and the mouse are scaled around <see cref="DXControl.Location"/>.
        /// </summary>
        public float BarScale { get; private set; } = 1F;

        /// <summary>
        /// The scale that makes the 1.45 bar as wide as the screen, kept to a third of its height (a very wide, low
        /// screen would otherwise lose half the game to it); never smaller than the art.
        /// </summary>
        public static float ClassicBarScale(Size ui) =>
            Math.Max(1F, Math.Min(ui.Width / 800F, ui.Height / 3F / (ClassicChatRise + 134)));

        /// <summary>Where the bar is on screen (UI coordinates): its size times <see cref="BarScale"/>.</summary>
        public Rectangle VisualBounds => new Rectangle(Location, new Size((int)Math.Round(Size.Width * BarScale), (int)Math.Round(Size.Height * BarScale)));

        /// <summary>A part of the bar (its own coordinates) on screen.</summary>
        public Rectangle FromBar(Rectangle part) => new Rectangle(
            Location.X + (int)Math.Round(part.X * BarScale), Location.Y + (int)Math.Round(part.Y * BarScale),
            (int)Math.Round(part.Width * BarScale), (int)Math.Round(part.Height * BarScale));

        /// <summary>A screen point (UI coordinates) in the bar's unscaled layout.</summary>
        public Point ToBar(Point p) => BarScale == 1F ? p : new Point(
            Location.X + (int)Math.Floor((p.X - Location.X) / BarScale), Location.Y + (int)Math.Floor((p.Y - Location.Y) / BarScale));

        public void SetBarScale(float scale)
        {
            scale = ClassicLayer?.Visible == true ? Math.Max(1F, scale) : 1F;
            if (Math.Abs(scale - BarScale) < 0.0001F) return;
            BarScale = scale;
            LayoutPortraitButtons();
            InvalidateChildCache();
        }

        public override bool IsMouseOver(Point p) => base.IsMouseOver(ToBar(p));
        public override DXControl ControlAt(Point p) => base.ControlAt(ToBar(p));

        public override float ContentScale => BarScale;

        protected override Rectangle MapFromContent(Rectangle area)
        {
            if (BarScale == 1F) return area;
            Point corner = DisplayArea.Location;
            return new Rectangle(corner.X + (int)Math.Round((area.X - corner.X) * BarScale), corner.Y + (int)Math.Round((area.Y - corner.Y) * BarScale),
                (int)Math.Round(area.Width * BarScale), (int)Math.Round(area.Height * BarScale));
        }


        public override void OnMouseMove(MouseEventArgs e)
        {
            if (BarScale != 1F)
            {
                Point at = ToBar(e.Location);
                e = new MouseEventArgs(e.Button, e.Clicks, at.X, at.Y, e.Delta);
            }
            base.OnMouseMove(e);
        }

        /// <summary>How far the 1.45 chat box rises above the bar (1161 is 152 high, the bar 134).</summary>
        public const int ClassicChatRise = 18;

        /// <summary>The black line under the chat log (bar coordinates; rows 126-141 of GameInter 1161, which stands at 172).</summary>
        public static readonly Rectangle ClassicTypingLine = new Rectangle(172 + 6, 126, 344, 16);

        /// <summary>The chat box's black area (bar coordinates; rows 36-119, columns 7-350 of GameInter 1161).</summary>
        public static readonly Rectangle ClassicChatArea = new Rectangle(172 + 7, 36, 344, 84);

        /// <summary>Where a chat window goes so that its text page fills the area: its row of tab buttons above it, on the frame.</summary>
        public static Rectangle ChatPlace(Rectangle area) => new Rectangle(area.X, area.Y - (TabHeight - 1), area.Width, area.Height + TabHeight - 1);

        private DXControl _dockedChat;
        private Rectangle? _chatBefore;
        private Point? _chatBoxBefore, _chatDockedAt, _chatBoxDockedAt;
        private Size? _chatBoxSizeBefore;

        /// <summary>The typing bar's own place and size while it is held in the 1.45 chat box (what its settings keep).</summary>
        public Rectangle? ChatBoxOwnBounds(DXControl box) =>
            box == GameScene.Game?.ChatTextBox && _chatBoxDockedAt != null && _chatBoxBefore is Point at
                ? new Rectangle(at, _chatBoxSizeBefore ?? box.Size) : null;

        /// <summary>The chat window or typing bar is held in the 1.45 chat box (the bar does not move it, saving keeps its own place).</summary>
        public bool IsDocked(DXControl control) => control != null && (control == _dockedChat || control == GameScene.Game?.ChatTextBox && _chatBoxDockedAt != null);

        /// <summary>Where a docked chat window really belongs (saved instead of its docked place); its own place otherwise.</summary>
        public Rectangle SavedBounds(DXControl control) =>
            control == _dockedChat && _chatBefore is Rectangle before ? before : new Rectangle(control.Location, control.Size);

        /// <summary>
        /// 1.45: the chat log (the chat window showing local chat) sits in the chat box's black area and the typing bar in
        /// the black line under it (user 2026-12-29). Their own places are kept, taken again whenever something else moved them (settings loaded
        /// after a resolution change, chat windows rebuilt), and given back by <see cref="UndockClassicChat"/>.
        /// </summary>
        public void DockClassicChat()
        {
            GameScene game = GameScene.Game;
            if (game == null || ClassicLayer?.Visible != true) return;

            DXControl chat = (ChatTab.Tabs.FirstOrDefault(t => t.Panel?.LocalCheckBox.Checked == true) ?? ChatTab.Tabs.FirstOrDefault())?.CurrentTabControl;
            Rectangle area = ChatPlace(FromBar(ClassicChatArea));
            if (chat != null && !chat.IsDisposed)
            {
                if (_dockedChat != chat || _chatBefore == null || _chatDockedAt is Point at && chat.Location != at)
                    _chatBefore = new Rectangle(chat.Location, chat.Size);
                if (_dockedChat != null && _dockedChat != chat && !_dockedChat.IsDisposed) // another window took its place
                    foreach (ChatTab tab in _dockedChat.Controls.OfType<ChatTab>().ToList()) tab.Held = false;
                _dockedChat = chat;
                chat.Size = area.Size;
                chat.Location = area.Location;
                _chatDockedAt = chat.Location;
                foreach (ChatTab tab in chat.Controls.OfType<ChatTab>().ToList()) tab.Held = true;
            }

            if (game.ChatTextBox != null)
            {
                if (_chatBoxBefore == null || _chatBoxDockedAt is Point at && game.ChatTextBox.Location != at)
                {
                    _chatBoxBefore = game.ChatTextBox.Location;
                    _chatBoxSizeBefore = game.ChatTextBox.Size;
                }
                game.ChatTextBox.HoldInStrip(FromBar(ClassicTypingLine));
                _chatBoxDockedAt = game.ChatTextBox.Location;
            }
        }

        /// <summary>Back on the Zircon bar: the chat window and typing bar go back where they were.</summary>
        public void UndockClassicChat()
        {
            GameScene game = GameScene.Game;
            if (_dockedChat != null && _chatBefore is Rectangle before && !_dockedChat.IsDisposed)
            {
                foreach (ChatTab tab in _dockedChat.Controls.OfType<ChatTab>().ToList()) tab.Held = false;
                _dockedChat.Size = before.Size;
                _dockedChat.Location = before.Location;
            }
            if (game?.ChatTextBox != null && _chatBoxDockedAt != null)
            {
                game.ChatTextBox.LeaveStrip(_chatBoxSizeBefore ?? game.ChatTextBox.Size);
                if (_chatBoxBefore is Point box) game.ChatTextBox.Location = box;
            }
            _dockedChat = null;
            _chatBefore = null;
            _chatBoxBefore = _chatDockedAt = _chatBoxDockedAt = null;
            _chatBoxSizeBefore = null;
        }

        /// <summary>The 1.45 libraries' files are there (made from the player's own 1.45 client; cheap: does not read them).</summary>
        public static bool ClassicInstalled => CEnvir.LibraryList.ContainsKey(LibraryFile.Classic145GameInter);

        public static bool ClassicAvailable => Client.Platform.PlatformServices.Touch == null && // a phone shows no bar
            CEnvir.LibraryList.TryGetValue(LibraryFile.Classic145GameInter, out MirLibrary library) && library.HasImage(1160);

        /// <summary>Shows the bar of <see cref="Config.UITheme"/>: 0 Zircon, 1 the classic 1.45 bar (when its art is installed).</summary>
        public void ApplyTheme()
        {
            bool classic = Config.UITheme == 1 && ClassicAvailable;
            if (classic && ClassicLayer == null) CreateClassicLayer();
            // Back to Zircon: the chat goes back to its own place first, so the bar's move below does not shift it twice.
            if (!classic) UndockClassicChat();

            LibraryFile = classic ? LibraryFile.Classic145GameInter : LibraryFile.GameInter;
            // 1.45: the bar (800x134) with the chat box over its opening, 18 higher (drawn by the classic layer): 800x152.
            Index = classic ? -1 : 50;
            if (classic) Size = new Size(800, ClassicChatRise + 134);
            // The 1.45 bar is open in the middle (the game shows through): only its two ends take the mouse.
            PassThrough = classic;

            ZirconLayer.Visible = !classic;
            ZirconLayer.Size = Size;

            // Alerts and modes the 1.45 bar must show too: mail and quest icons sit on its mail and quest buttons.
            NewMailIcon.Parent = classic ? ClassicMailButton : MailButton;
            AvailableQuestIcon.Parent = classic ? ClassicQuestButton : QuestButton;
            CompletedQuestIcon.Parent = classic ? ClassicQuestButton : QuestButton;
            if (ClassicLayer != null)
            {
                ClassicLayer.Visible = classic;
                ClassicChatFrame.Visible = classic;
                ClassicPaneFill.Visible = classic;
                if (!classic) ClassicModeLabel.Visible = false; // it sits on the bar itself, not in the classic layer
                if (!classic) SetBarScale(1F);
            }

            if (classic && GameScene.Game?.ChatTextBox != null && _chatBoxBefore == null)
            {
                // Their own places, taken before the bar moves (the typing bar stands on the Zircon bar and would follow it).
                _chatBoxBefore = GameScene.Game.ChatTextBox.Location;
                _chatBoxSizeBefore = GameScene.Game.ChatTextBox.Size;
                DXControl chat = (ChatTab.Tabs.FirstOrDefault(t => t.Panel?.LocalCheckBox.Checked == true) ?? ChatTab.Tabs.FirstOrDefault())?.CurrentTabControl;
                if (chat != null) { _dockedChat = chat; _chatBefore = new Rectangle(chat.Location, chat.Size); }
            }
            GameScene.Game?.PlaceMainPanel();
            GameScene.Game?.BeltBox?.ApplyTheme(); // after the bar has its place: the 1.45 belt stands on its right end
            GameScene.Game?.CharacterBox?.ApplyTheme();
            GameScene.Game?.InventoryBox?.ApplyTheme();
            GameScene.Game?.MagicBox?.ApplyTheme();
            GameScene.Game?.NPCBox?.ApplyTheme();
            DockClassicChat();
            DXWindow.InvalidateFrames(); // windows draw the 1.45 frame or Zircon's
        }

        private void CreateClassicLayer()
        {
            CEnvir.LibraryList.TryGetValue(LibraryFile.Classic145GameInter, out MirLibrary library);
            // The chat box's right pane is see-through in the art (the map showed through it): dark under it, like the log (made first: under the bar's mode text).
            ClassicPaneFill = new DXControl
            {
                Parent = this, Location = new Point(172 + 354, 30), Size = new Size(86, 108), BackColour = Color.FromArgb(12, 10, 8),
                DrawTexture = true, PassThrough = true, IsControl = false, Visible = false,
            };

            ClassicLayer = new DXControl { Parent = this, Location = new Point(0, ClassicChatRise), Size = new Size(800, 134), PassThrough = true, Visible = false, CacheChildControls = true };
            ClassicLayer.BeforeDraw += (o, e) =>
            {
                if (!library.TryGetTexture(1160, ImageType.Image, out MirImage bar, out var texture, out var source)) return;
                PresentTexture(texture, source, this, new Rectangle(ClassicLayer.DisplayArea.Location, new Size(bar.Width, bar.Height)), Color.White, ClassicLayer);
            };

            // The bar's two solid ends: clicks there must not walk the character.
            new DXControl { Parent = ClassicLayer, Location = new Point(0, 0), Size = new Size(178, 134) };
            new DXControl { Parent = ClassicLayer, Location = new Point(614, 0), Size = new Size(186, 134) };

            // Health (left half of the globe) and mana (right half), filled from the bottom.
            ClassicFill(library, 1163, new Point(33, 8), () => ClassicUser.Stats[Stat.Health] <= 0 ? 0 : ClassicUser.CurrentHP / (float)ClassicUser.Stats[Stat.Health],
                () => HealthLabel.Text);
            ClassicFill(library, 1164, new Point(73, 8), () => ClassicUser.Stats[Stat.Mana] <= 0 ? 0 : ClassicUser.CurrentMP / (float)ClassicUser.Stats[Stat.Mana],
                () => ManaLabel.Text);
            // Experience and bag weight tubes.
            ClassicFill(library, 1166, new Point(151, 24), () => ClassicUser.MaxExperience <= 0 ? 0 : (float)(ClassicUser.Experience / ClassicUser.MaxExperience),
                () => ClassicUser.MaxExperience <= 0 ? null : string.Format("{0:0.##%}", ClassicUser.Experience / ClassicUser.MaxExperience));
            ClassicFill(library, 1167, new Point(163, 24), () => ClassicUser.Stats[Stat.BagWeight] <= 0 ? 0 : ClassicUser.BagWeight / (float)ClassicUser.Stats[Stat.BagWeight],
                () => $"{ClassicUser.BagWeight} / {ClassicUser.Stats[Stat.BagWeight]}");

            // The oval of nine and the three round buttons: the bar has their normal look, these are the hover and pressed looks.
            ClassicButton(library, 1196, new Point(711, 31), CharacterButton);
            ClassicButton(library, 1194, new Point(682, 33), InventoryButton);
            ClassicButton(library, 1184, new Point(739, 33), SpellButton);
            ClassicButton(library, 1182, new Point(674, 11), null, () => GameScene.Game.GuildBox.Visible = !GameScene.Game.GuildBox.Visible,
                string.Format(CEnvir.Language.MainPanelGuildButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.GuildWindow)));
            ClassicButton(library, 1180, new Point(706, 8), GroupButton);
            ClassicQuestButton = ClassicButton(library, 1186, new Point(742, 11), QuestButton);
            ClassicButton(library, 1192, new Point(674, 61), null, () => GameScene.Game.CompanionBox.Visible = !GameScene.Game.CompanionBox.Visible,
                string.Format(CEnvir.Language.MainPanelCompanionButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.CompanionWindow)));
            // The horse: on or off the mount (the menu is the swirl, 1170).
            ClassicButton(library, 1188, new Point(706, 72), null, () => GameScene.Game.ToggleMount(),
                string.Format(CEnvir.Language.MainPanelMountButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.MountToggle)));
            ClassicMailButton = ClassicButton(library, 1190, new Point(742, 61), MailButton);
            // Trade with the player in front (1.45's trade button); the Zircon menu is on the portrait (ClassicPortraitButtons).
            ClassicButton(library, 1170, new Point(637, 7), null, () => { if (!GameScene.Game.Observer) CEnvir.Enqueue(new C.TradeRequest()); },
                Assist.Text("交易 [{0}]", "Trade [{0}]").Replace("{0}", CEnvir.GetKeyBindLabel(KeyBindAction.TradeRequest)));
            ClassicButton(library, 1172, new Point(637, 39), null, () => GameScene.Game.BigMapBox.Visible = !GameScene.Game.BigMapBox.Visible,
                string.Format(CEnvir.Language.MainPanelBigMapButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.MapBigWindow)));
            ClassicButton(library, 1174, new Point(637, 74), CashShopButton);

            // The two round buttons beside the globe, as in 1.45: leave the game (left) and back to character select (right).
            // They go through the exit window's buttons (no leaving within 10 seconds of a fight). Modes keep their keys.
            // Asked first: they sit by the globe, a slip of the mouse must not end the game.
            ClassicButton(library, 1176, new Point(7, 72), null, () => ConfirmClassic(Assist.Text("确定要退出游戏吗？", "Leave the game?"), CEnvir.Language.ExitDialogExitButtonLabel, GameScene.Game.ExitBox.ExitButton),
                CEnvir.Language.ExitDialogExitButtonLabel);
            ClassicButton(library, 1178, new Point(107, 72), null, () => ConfirmClassic(Assist.Text("确定要返回角色选择吗？", "Back to character select?"), CEnvir.Language.ExitDialogToSelectButtonLabel, GameScene.Game.ExitBox.ToSelectButton),
                CEnvir.Language.ExitDialogToSelectButtonLabel);

            // The chat box (GameInter 1161) over the bar's opening: the chat log goes into its black area (DockClassicChat).
            ClassicChatFrame = new DXControl { Parent = this, Location = new Point(172, 0), Size = new Size(456, 152), PassThrough = true, Visible = false };
            ClassicChatFrame.BeforeDraw += (o, e) =>
            {
                if (!library.TryGetTexture(1161, ImageType.Image, out MirImage frame, out var texture, out var source)) return;
                PresentTexture(texture, source, this, new Rectangle(ClassicChatFrame.DisplayArea.Location, new Size(frame.Width, frame.Height)), Color.White, ClassicChatFrame);
            };
            // Its frame takes the mouse; its log (where the chat window sits) and its open right pane do not.
            foreach (Rectangle solid in new[] { new Rectangle(0, 0, 456, 38), new Rectangle(0, 38, 6, 114), new Rectangle(350, 38, 6, 114), new Rectangle(438, 38, 18, 114), new Rectangle(0, 120, 356, 32), new Rectangle(356, 136, 82, 16) })
                new DXControl { Parent = ClassicChatFrame, Location = solid.Location, Size = solid.Size };

            // Text fields: health and mana under the globe, defence and attack bottom right.
            ClassicVitalsLabel = ClassicText(new Rectangle(4, 106, 136, 16));
            // Attack and pet mode: green, over the bar's right end (where 1.45 showed the attack mode; the pane has the portrait).
            ClassicModeLabel = new DXLabel
            {
                Parent = this, AutoSize = false, Location = new Point(614, 0), Size = new Size(186, ClassicChatRise),
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter, IsControl = false, Visible = false,
            };
            ClassicModeLabel.ForeColour = Color.FromArgb(120, 255, 120);
            ClassicModeLabel.Outline = true;
            ClassicModeLabel.OutlineColour = Color.Black;
            ClassicACLabel = ClassicText(new Rectangle(663, 106, 48, 16));
            ClassicDCLabel = ClassicText(new Rectangle(745, 106, 48, 16));
            // 1.45 shows the character's portrait in the chat box's right pane, with a health bar under it.
            CEnvir.LibraryList.TryGetValue(LibraryFile.Classic145ProgUse, out MirLibrary progUse);
            ClassicPortrait = new DXControl { Parent = ClassicChatFrame, Location = new Point(ClassicPortraitArea.X, ClassicPortraitArea.Y), Size = ClassicPortraitArea.Size, IsControl = false };
            // Shortcuts over the portrait's lower half (the menu's place is taken by 1.45's trade button): 大补帖, settings,
            // storage and the Zircon menu, above the health bar.
            ClassicPortraitButtons = new[]
            {
                (Assist.Text("大补帖", "Assist"), (Action)(() => GameScene.Game.AssistBox.Visible = !GameScene.Game.AssistBox.Visible)),
                (CEnvir.Language.MenuDialogSettingsButtonLabel, () => GameScene.Game.ConfigBox.Visible = !GameScene.Game.ConfigBox.Visible),
                (CEnvir.Language.MenuDialogStorageButtonLabel, () => GameScene.Game.StorageBox.Visible = !GameScene.Game.StorageBox.Visible),
                (Assist.Text("菜单", "Menu"), () => GameScene.Game.ToggleMenu()),
            }.Select((b, i) =>
            {
                var button = new DXLabel
                {
                    Parent = ClassicChatFrame, AutoSize = false, Text = b.Item1, Hint = b.Item1,
                    DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                    ForeColour = Color.FromArgb(230, 210, 160), BackColour = Color.FromArgb(45, 28, 16),
                    Border = true, BorderColour = Color.FromArgb(120, 90, 50), Sound = SoundIndex.ButtonA,
                };
                button.MouseEnter += (o, e) => { button.ForeColour = Color.White; button.BackColour = Color.FromArgb(90, 58, 30); };
                button.MouseLeave += (o, e) => { button.ForeColour = Color.FromArgb(230, 210, 160); button.BackColour = Color.FromArgb(45, 28, 16); };
                button.MouseClick += (o, e) => b.Item2();
                return button;
            }).ToArray();
            LayoutPortraitButtons();
            ClassicPortrait.BeforeDraw += (o, e) =>
            {
                if (ClassicUser == null || progUse == null) return;
                int index = ClassicPortraitIndex(ClassicUser.Class, ClassicUser.Gender);
                Rectangle area = ClassicPortrait.DisplayArea;
                if (index >= 0 && progUse.TryGetTexture(index, ImageType.Image, out MirImage face, out var faceTexture, out var faceSource))
                    PresentTexture(faceTexture, faceSource, ClassicChatFrame, new Rectangle(area.X, area.Y, face.Width, face.Height), Color.White, ClassicPortrait);
                // Health bar: its dark track (660) and the red fill (661) as long as the health left.
                if (progUse.TryGetTexture(660, ImageType.Image, out MirImage track, out var trackTexture, out var trackSource))
                    PresentTexture(trackTexture, trackSource, ClassicChatFrame, new Rectangle(area.X, area.Bottom - track.Height, track.Width, track.Height), Color.White, ClassicPortrait);
                float health = ClassicUser.Stats[Stat.Health] <= 0 ? 0 : Math.Clamp(ClassicUser.CurrentHP / (float)ClassicUser.Stats[Stat.Health], 0F, 1F);
                if (track != null && progUse.TryGetTexture(661, ImageType.Image, out MirImage fill, out var fillTexture, out var fillSource))
                {
                    Rectangle full = fillSource ?? new Rectangle(0, 0, fill.Width, fill.Height);
                    int shown = (int)Math.Round(fill.Width * health);
                    if (shown > 0)
                        PresentTexture(fillTexture, new Rectangle(full.X, full.Y, shown, full.Height), ClassicChatFrame,
                            new Rectangle(area.X, area.Bottom - track.Height + 1, shown, fill.Height), Color.White, ClassicPortrait);
                }
            };

            // The black orb between the two dragons on top of the chat box shows the level (as in 1.45).
            ClassicLevelLabel = new DXLabel
            {
                Parent = ClassicChatFrame,
                AutoSize = false,
                Location = new Point(206, 13), // the black ball inside the gold ring (GameInter 1161) is centred at about (223.5, 25.5)
                Size = new Size(35, 25),
                ForeColour = Color.FromArgb(255, 220, 120),
                Outline = true,
                OutlineColour = Color.Black,
                DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
                IsControl = false,
            };
            ClassicLayer.BeforeDraw += (o, e) =>
            {
                if (ClassicUser == null) return;
                ClassicVitalsLabel.Text = $"{HealthLabel.Text}   {ManaLabel.Text}";
                ClassicACLabel.Text = ACLabel.Text;
                ClassicLevelLabel.Text = ClassicUser.Level.ToString();
                string modes = string.Join("  ", new[] { AttackModeLabel, PetModeLabel }.Where(l => l.Visible && !string.IsNullOrEmpty(l.Text)).Select(l => l.Text));
                ClassicModeLabel.Text = modes;
                ClassicModeLabel.Visible = modes.Length > 0;
                ClassicDCLabel.Text = ClassicUser.Class switch
                {
                    MirClass.Wizard => MCLabel.Text,
                    MirClass.Taoist => SCLabel.Text,
                    _ => DCLabel.Text,
                };
            };
        }

        private DXLabel ClassicText(Rectangle area) => new DXLabel
        {
            Parent = ClassicLayer,
            AutoSize = false,
            Location = area.Location,
            Size = area.Size,
            ForeColour = Color.FromArgb(230, 210, 160),
            DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
            IsControl = false,
        };

        /// <summary>A bar image shown from the bottom up to <paramref name="percent"/> of its height.</summary>
        private void ClassicFill(MirLibrary library, int index, Point location, Func<float> percent, Func<string> hint)
        {
            Size size = library.GetSize(index);
            DXControl fill = new DXControl { Parent = ClassicLayer, Location = location, Size = size };
            fill.MouseEnter += (o, e) => { if (ClassicUser != null) fill.Hint = hint(); };
            fill.BeforeDraw += (o, e) =>
            {
                if (ClassicUser == null) return;
                if (MouseControl == fill) fill.Hint = hint(); // live numbers while hovering
                float p = Math.Clamp(percent(), 0F, 1F);
                int shown = (int)Math.Round(size.Height * p);
                if (shown <= 0) return;
                if (!library.TryGetTexture(index, ImageType.Image, out MirImage image, out var texture, out var source)) return;
                Rectangle full = source ?? new Rectangle(0, 0, image.Width, image.Height);
                int top = size.Height - shown;
                PresentTexture(texture, new Rectangle(full.X, full.Y + top, full.Width, shown), this,
                    new Rectangle(fill.DisplayArea.X, fill.DisplayArea.Y + top, size.Width, shown), Color.White, fill);
            };
        }

        /// <summary>A 1.45 button: draws its hover look (index) and pressed look (index + 1) over the bar; does what the Zircon button does.</summary>
        private DXControl ClassicButton(MirLibrary library, int index, Point location, DXButton same, Action click = null, string hint = null)
        {
            DXControl button = new DXControl { Parent = ClassicLayer, Location = location, Size = library.GetSize(index), Hint = same?.Hint ?? hint };
            button.MouseEnter += (o, e) => button.Hint = same?.Hint ?? hint; // the Zircon button's hint can change (key binds)
            bool pressed = false;
            button.MouseDown += (o, e) => { if (e.Button == MouseButtons.Left) pressed = true; };
            button.MouseUp += (o, e) => pressed = false;
            button.MouseLeave += (o, e) => pressed = false;
            button.MouseClick += (o, e) =>
            {
                DXSoundManager.Play(SoundIndex.ButtonA);
                if (same != null) same.InvokeMouseClick();
                else click?.Invoke();
            };
            button.BeforeDraw += (o, e) =>
            {
                if (MouseControl != button) return;
                int shown = pressed && library.HasImage(index + 1) ? index + 1 : index;
                if (!library.TryGetTexture(shown, ImageType.Image, out MirImage image, out var texture, out var source)) return;
                PresentTexture(texture, source, this, new Rectangle(button.DisplayArea.Location, new Size(image.Width, image.Height)), Color.White, button);
            };
            return button;
        }

        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                if (CharacterButton != null)
                {
                    if (!CharacterButton.IsDisposed)
                        CharacterButton.Dispose();

                    CharacterButton = null;
                }

                if (InventoryButton != null)
                {
                    if (!InventoryButton.IsDisposed)
                        InventoryButton.Dispose();

                    InventoryButton = null;
                }

                if (SpellButton != null)
                {
                    if (!SpellButton.IsDisposed)
                        SpellButton.Dispose();

                    SpellButton = null;
                }

                if (QuestButton != null)
                {
                    if (!QuestButton.IsDisposed)
                        QuestButton.Dispose();

                    QuestButton = null;
                }

                if (MailButton != null)
                {
                    if (!MailButton.IsDisposed)
                        MailButton.Dispose();

                    MailButton = null;
                }

                if (BeltButton != null)
                {
                    if (!BeltButton.IsDisposed)
                        BeltButton.Dispose();

                    BeltButton = null;
                }

                if (GroupButton != null)
                {
                    if (!GroupButton.IsDisposed)
                        GroupButton.Dispose();

                    GroupButton = null;
                }

                if (MenuButton != null)
                {
                    if (!MenuButton.IsDisposed)
                        MenuButton.Dispose();

                    MenuButton = null;
                }

                if (CashShopButton != null)
                {
                    if (!CashShopButton.IsDisposed)
                        CashShopButton.Dispose();

                    CashShopButton = null;
                }

                if (HealthBar != null)
                {
                    if (!HealthBar.IsDisposed)
                        HealthBar.Dispose();

                    HealthBar = null;
                }

                if (ManaBar != null)
                {
                    if (!ManaBar.IsDisposed)
                        ManaBar.Dispose();

                    ManaBar = null;
                }

                if (ExperienceBar != null)
                {
                    if (!ExperienceBar.IsDisposed)
                        ExperienceBar.Dispose();

                    ExperienceBar = null;
                }

                if (NewMailIcon != null)
                {
                    if (!NewMailIcon.IsDisposed)
                        NewMailIcon.Dispose();

                    NewMailIcon = null;
                }

                if (ClassLabel != null)
                {
                    if (!ClassLabel.IsDisposed)
                        ClassLabel.Dispose();

                    ClassLabel = null;
                }

                if (LevelLabel != null)
                {
                    if (!LevelLabel.IsDisposed)
                        LevelLabel.Dispose();

                    LevelLabel = null;
                }

                if (FPLabel != null)
                {
                    if (!FPLabel.IsDisposed)
                        FPLabel.Dispose();

                    FPLabel = null;
                }

                if (CPLabel != null)
                {
                    if (!CPLabel.IsDisposed)
                        CPLabel.Dispose();

                    CPLabel = null;
                }

                if (ACLabel != null)
                {
                    if (!ACLabel.IsDisposed)
                        ACLabel.Dispose();

                    ACLabel = null;
                }

                if (DCLabel != null)
                {
                    if (!DCLabel.IsDisposed)
                        DCLabel.Dispose();

                    DCLabel = null;
                }

                if (SCLabel != null)
                {
                    if (!SCLabel.IsDisposed)
                        SCLabel.Dispose();

                    SCLabel = null;
                }

                if (MACLabel != null)
                {
                    if (!MACLabel.IsDisposed)
                        MACLabel.Dispose();

                    MACLabel = null;
                }

                if (MCLabel != null)
                {
                    if (!MCLabel.IsDisposed)
                        MCLabel.Dispose();

                    MCLabel = null;
                }

                if (ClassImage != null)
                {
                    if (!ClassImage.IsDisposed)
                        ClassImage.Dispose();

                    ClassImage = null;
                }

                if (LevelImage != null)
                {
                    if (!LevelImage.IsDisposed)
                        LevelImage.Dispose();

                    LevelImage = null;
                }

                if (FPImage != null)
                {
                    if (!FPImage.IsDisposed)
                        FPImage.Dispose();

                    FPImage = null;
                }

                if (CPImage != null)
                {
                    if (!CPImage.IsDisposed)
                        CPImage.Dispose();

                    CPImage = null;
                }

                if (ACImage != null)
                {
                    if (!ACImage.IsDisposed)
                        ACImage.Dispose();

                    ACImage = null;
                }

                if (DCImage != null)
                {
                    if (!DCImage.IsDisposed)
                        DCImage.Dispose();

                    DCImage = null;
                }

                if (SCImage != null)
                {
                    if (!SCImage.IsDisposed)
                        SCImage.Dispose();

                    SCImage = null;
                }

                if (MACImage != null)
                {
                    if (!MACImage.IsDisposed)
                        MACImage.Dispose();

                    MACImage = null;
                }

                if (MCImage != null)
                {
                    if (!MCImage.IsDisposed)
                        MCImage.Dispose();

                    MCImage = null;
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

                if (FocusLabel != null)
                {
                    if (!FocusLabel.IsDisposed)
                        FocusLabel.Dispose();

                    FocusLabel = null;
                }

                if (AttackModeLabel != null)
                {
                    if (!AttackModeLabel.IsDisposed)
                        AttackModeLabel.Dispose();

                    AttackModeLabel = null;
                }

                if (PetModeLabel != null)
                {
                    if (!PetModeLabel.IsDisposed)
                        PetModeLabel.Dispose();

                    PetModeLabel = null;
                }
            }

        }

        #endregion
    }
}
