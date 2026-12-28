using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using System;
using System.Linq;
using System.Drawing;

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
            MenuButton.MouseClick += (o, e) => GameScene.Game.MenuBox.Visible = !GameScene.Game.MenuBox.Visible;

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
        private DXLabel ClassicVitalsLabel, ClassicACLabel, ClassicDCLabel, ClassicModeLabel;
        private DXControl ClassicMailButton, ClassicQuestButton, ClassicChatFrame, ClassicPaneFill;
        /// <summary>How far the 1.45 chat box rises above the bar (1161 is 152 high, the bar 134).</summary>
        public const int ClassicChatRise = 18;

        private DXControl _dockedChat;
        private Rectangle? _chatBefore;
        private Point? _chatBoxBefore, _chatDockedAt, _chatBoxDockedAt;

        /// <summary>The chat window or typing bar is held in the 1.45 chat box (the bar does not move it, saving keeps its own place).</summary>
        public bool IsDocked(DXControl control) => control != null && (control == _dockedChat || control == GameScene.Game?.ChatTextBox && _chatBoxDockedAt != null);

        /// <summary>Where a docked chat window really belongs (saved instead of its docked place); its own place otherwise.</summary>
        public Rectangle SavedBounds(DXControl control) =>
            control == _dockedChat && _chatBefore is Rectangle before ? before : new Rectangle(control.Location, control.Size);

        /// <summary>
        /// 1.45: the chat log (the chat window showing local chat) sits in the chat box's black area and the typing bar just
        /// above it, as in 1.45. Their own places are kept, taken again whenever something else moved them (settings loaded
        /// after a resolution change, chat windows rebuilt), and given back by <see cref="UndockClassicChat"/>.
        /// </summary>
        public void DockClassicChat()
        {
            GameScene game = GameScene.Game;
            if (game == null || ClassicLayer?.Visible != true) return;

            DXControl chat = (ChatTab.Tabs.FirstOrDefault(t => t.Panel?.LocalCheckBox.Checked == true) ?? ChatTab.Tabs.FirstOrDefault())?.CurrentTabControl;
            if (chat != null && !chat.IsDisposed)
            {
                if (_dockedChat != chat || _chatBefore == null || _chatDockedAt is Point at && chat.Location != at)
                    _chatBefore = new Rectangle(chat.Location, chat.Size);
                _dockedChat = chat;
                chat.Size = new Size(344, 82);
                chat.Location = new Point(Location.X + 172 + 6, Location.Y + 38);
                _chatDockedAt = chat.Location;
            }

            if (game.ChatTextBox != null)
            {
                if (_chatBoxBefore == null || _chatBoxDockedAt is Point at && game.ChatTextBox.Location != at)
                    _chatBoxBefore = game.ChatTextBox.Location;
                game.ChatTextBox.Movable = false;
                game.ChatTextBox.AllowResize = false; // held in place: moving or resizing it would save the docked place
                game.ChatTextBox.Location = new Point(Location.X + 172 + 6, Location.Y - game.ChatTextBox.Size.Height);
                _chatBoxDockedAt = game.ChatTextBox.Location;
            }
        }

        /// <summary>Back on the Zircon bar: the chat window and typing bar go back where they were.</summary>
        public void UndockClassicChat()
        {
            GameScene game = GameScene.Game;
            if (_dockedChat != null && _chatBefore is Rectangle before && !_dockedChat.IsDisposed)
            {
                _dockedChat.Size = before.Size;
                _dockedChat.Location = before.Location;
            }
            if (game?.ChatTextBox != null && _chatBoxDockedAt != null)
            {
                game.ChatTextBox.Movable = true;
                game.ChatTextBox.AllowResize = true;
                if (_chatBoxBefore is Point box) game.ChatTextBox.Location = box;
            }
            _dockedChat = null;
            _chatBefore = null;
            _chatBoxBefore = _chatDockedAt = _chatBoxDockedAt = null;
        }

        /// <summary>The 1.45 libraries' files are there (made from the player's own 1.45 client; cheap: does not read them).</summary>
        public static bool ClassicInstalled => CEnvir.LibraryList.ContainsKey(LibraryFile.Classic145GameInter);

        public static bool ClassicAvailable =>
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
            }
            PlaceClassicWings();

            if (classic && GameScene.Game?.ChatTextBox != null && _chatBoxBefore == null)
            {
                // Their own places, taken before the bar moves (the typing bar stands on the Zircon bar and would follow it).
                _chatBoxBefore = GameScene.Game.ChatTextBox.Location;
                DXControl chat = (ChatTab.Tabs.FirstOrDefault(t => t.Panel?.LocalCheckBox.Checked == true) ?? ChatTab.Tabs.FirstOrDefault())?.CurrentTabControl;
                if (chat != null) { _dockedChat = chat; _chatBefore = new Rectangle(chat.Location, chat.Size); }
            }
            GameScene.Game?.PlaceMainPanel();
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
            ClassicButton(library, 1170, new Point(637, 7), MenuButton);
            ClassicButton(library, 1172, new Point(637, 39), null, () => GameScene.Game.BigMapBox.Visible = !GameScene.Game.BigMapBox.Visible,
                string.Format(CEnvir.Language.MainPanelBigMapButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.MapBigWindow)));
            ClassicButton(library, 1174, new Point(637, 74), CashShopButton);

            // The two round buttons beside the globe: attack mode (left) and pet mode (right), as in 1.45.
            ClassicButton(library, 1176, new Point(7, 72), null, () => GameScene.Game.NextAttackMode(),
                string.Format(CEnvir.Language.MainPanelAttackModeButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.ChangeAttackMode)));
            ClassicButton(library, 1178, new Point(107, 72), null, () => GameScene.Game.NextPetMode(),
                string.Format(CEnvir.Language.MainPanelPetModeButtonHint, CEnvir.GetKeyBindLabel(KeyBindAction.ChangePetMode)));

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
            // Attack and pet mode: in the chat box's open right pane (one per line).
            ClassicModeLabel = ClassicText(new Rectangle(528, 40, 82, 40));
            ClassicModeLabel.DrawFormat = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak;
            ClassicModeLabel.ForeColour = Color.Cyan;
            ClassicModeLabel.Outline = true;
            ClassicModeLabel.OutlineColour = Color.Black;
            ClassicACLabel = ClassicText(new Rectangle(663, 106, 48, 16));
            ClassicDCLabel = ClassicText(new Rectangle(745, 106, 48, 16));
            ClassicLayer.BeforeDraw += (o, e) =>
            {
                if (ClassicUser == null) return;
                ClassicVitalsLabel.Text = $"{HealthLabel.Text}   {ManaLabel.Text}";
                ClassicACLabel.Text = ACLabel.Text;
                string modes = string.Join("\n", new[] { AttackModeLabel, PetModeLabel }.Where(l => l.Visible && !string.IsNullOrEmpty(l.Text)).Select(l => l.Text));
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

        #region 1.45 wings

        // The 1.45 bar was drawn for an 800-wide screen: its two ends are cut off mid-pattern. On a wider screen the bar alone
        // looked like a cropped picture pasted in the middle, so the space beside it is filled with 1.45 panels (the window
        // art, GameInter 1248, cut into nine parts) up to the screen's edges.
        private DXControl ClassicWingLeft, ClassicWingRight;
        /// <summary>Rows of the bar that are solid at its ends (2-132; 0-1 and 133 are see-through): the wings take the same height.</summary>
        public const int ClassicWingTop = 2, ClassicWingHeight = 131;
        private const int ClassicWingSlice = 40;

        public bool IsClassicWing(DXControl control) => control != null && (control == ClassicWingLeft || control == ClassicWingRight);

        /// <summary>The wings shown now (screen areas), for keeping windows off them.</summary>
        public Rectangle[] ClassicWingAreas => new[] { ClassicWingLeft, ClassicWingRight }
            .Where(w => w != null && w.Visible).Select(w => new Rectangle(w.Location, w.Size)).ToArray();

        /// <summary>
        /// Where the wings go for a bar at <paramref name="bar"/> on a screen <paramref name="screenWidth"/> wide: from each
        /// screen edge to the bar, as high as the bar's solid rows. Empty when the bar reaches the edge.
        /// </summary>
        public static (Rectangle Left, Rectangle Right) ClassicWingPlaces(Rectangle bar, int screenWidth)
        {
            int top = bar.Bottom - 134 + ClassicWingTop;
            Rectangle left = bar.X > 0 ? new Rectangle(0, top, bar.X, ClassicWingHeight) : Rectangle.Empty;
            Rectangle right = bar.Right < screenWidth ? new Rectangle(bar.Right, top, screenWidth - bar.Right, ClassicWingHeight) : Rectangle.Empty;
            return (left, right);
        }

        /// <summary>Shows and places the wings beside the 1.45 bar (hides them under the Zircon style).</summary>
        public void PlaceClassicWings()
        {
            DXControl scene = Parent;
            if (scene == null) return;
            bool classic = ClassicLayer?.Visible == true;
            if (classic && ClassicWingLeft == null)
            {
                ClassicWingLeft = CreateClassicWing(scene);
                ClassicWingRight = CreateClassicWing(scene);
            }
            if (ClassicWingLeft == null) return;

            int width = scene is GameScene game ? game.UISize.Width : scene.Size.Width;
            (Rectangle left, Rectangle right) = ClassicWingPlaces(new Rectangle(Location, Size), width);
            foreach ((DXControl wing, Rectangle place) in new[] { (ClassicWingLeft, left), (ClassicWingRight, right) })
            {
                wing.Visible = classic && place.Width > 0;
                if (place.Width <= 0) continue;
                wing.Location = place.Location;
                wing.Size = place.Size;
            }
        }

        public override void OnLocationChanged(Point oValue, Point nValue)
        {
            base.OnLocationChanged(oValue, nValue);
            PlaceClassicWings();
        }

        private DXControl CreateClassicWing(DXControl scene)
        {
            // Not a control: the mouse goes through to the map (a wide screen's wings are hundreds of pixels; blocking them
            // stopped running, attacking and picking up near the bottom corners). Windows are still kept off them.
            DXControl wing = new DXControl { Parent = scene, Visible = false, IsControl = false };
            // Drawn just before the bar: under every window, over the map.
            scene.Controls.Remove(wing);
            scene.Controls.Insert(Math.Max(0, scene.Controls.IndexOf(this)), wing);
            wing.BeforeDraw += (o, e) => DrawClassicWing(wing);
            return wing;
        }

        private static void DrawClassicWing(DXControl wing)
        {
            if (!CEnvir.LibraryList.TryGetValue(LibraryFile.Classic145GameInter, out MirLibrary library)) return;
            if (!library.TryGetTexture(DXWindow.ClassicFrameIndex, ImageType.Image, out MirImage image, out var texture, out var source)) return;
            Rectangle full = source ?? new Rectangle(0, 0, image.Width, image.Height);
            Rectangle area = wing.DisplayArea;
            int W = image.Width, H = image.Height, w = area.Width, h = area.Height;
            int c = ClassicWingSlice, cw = Math.Min(c, w / 2), ch = Math.Min(c, h / 2);
            int midW = W - 2 * c, midH = H - 2 * c;
            if (midW <= 0 || midH <= 0) return;

            void Part(int sx, int sy, int sw, int sh, int dx, int dy)
            {
                if (sw <= 0 || sh <= 0) return;
                PresentTexture(texture, new Rectangle(full.X + sx, full.Y + sy, sw, sh), wing.Parent,
                    new Rectangle(area.X + dx, area.Y + dy, sw, sh), Color.White, wing);
            }

            for (int y = ch; y < h - ch; y += midH)
                for (int x = cw; x < w - cw; x += midW)
                    Part(c, c, Math.Min(midW, w - cw - x), Math.Min(midH, h - ch - y), x, y);
            for (int x = cw; x < w - cw; x += midW)
            {
                int n = Math.Min(midW, w - cw - x);
                Part(c, 0, n, ch, x, 0);
                Part(c, H - ch, n, ch, x, h - ch);
            }
            for (int y = ch; y < h - ch; y += midH)
            {
                int n = Math.Min(midH, h - ch - y);
                Part(0, c, cw, n, 0, y);
                Part(W - cw, c, cw, n, w - cw, y);
            }
            Part(0, 0, cw, ch, 0, 0);
            Part(W - cw, 0, cw, ch, w - cw, 0);
            Part(0, H - ch, cw, ch, 0, h - ch);
            Part(W - cw, H - ch, cw, ch, w - cw, h - ch);
        }

        #endregion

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
                // The wings belong to the scene, not to the bar.
                if (ClassicWingLeft?.IsDisposed == false) ClassicWingLeft.Dispose();
                if (ClassicWingRight?.IsDisposed == false) ClassicWingRight.Dispose();
                ClassicWingLeft = ClassicWingRight = null;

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
