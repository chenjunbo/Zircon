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
    /// <summary>What the next tap on an item does (<see cref="PhoneActionsDialog"/>).</summary>
    public enum PhoneItemTap { Normal, Split, Lock, Chat }

    /// <summary>
    /// Phase 10: what a computer does with a key, Shift, Alt, Ctrl or the middle button and a phone could not do at all: attack
    /// and pet mode, horse, trade, looking at a player, cutting up a corpse, fishing, taming, going to the partner, and
    /// splitting, locking or showing an item in the chat (then the next item tapped). Also opens every window, as a phone
    /// has no main bar. Opened by the round button beside the chat.
    /// </summary>
    public sealed class PhoneActionsDialog : DXWindow
    {
        public static PhoneItemTap ItemTap;

        public override WindowType Type => WindowType.None;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        private readonly List<(Tile Tile, Func<string> Text)> _tiles = new();
        public IReadOnlyList<Tile> Tiles => _tiles.Select(x => x.Tile).ToList();

        public PhoneActionsDialog()
        {
            TitleLabel.Text = Assist.Text("菜单", "Menu");
            Movable = true;
            GameScene game = GameScene.Game;
            void Open(DXControl box) => box.Visible = !box.Visible;
            (LibraryFile File, int Icon, Func<string> Text, Action Do)[] windows =
            {
                (LibraryFile.GameInter, 82, () => Assist.Text("人物", "Character"), () => Open(game.CharacterBox)),
                (LibraryFile.GameInter, 87, () => Assist.Text("背包", "Bag"), () => Open(game.InventoryBox)),
                (LibraryFile.GameInter, 92, () => Assist.Text("技能", "Magic"), () => Open(game.MagicBox)),
                (LibraryFile.GameInter, 112, () => Assist.Text("任务", "Quests"), () => Open(game.QuestBox)),
                (LibraryFile.GameInter, 97, () => Assist.Text("好友邮件", "Mail"), () => Open(game.CommunicationBox)),
                (LibraryFile.GameInter, 102, () => Assist.Text("组队", "Group"), () => Open(game.GroupBox)),
                (LibraryFile.StoreItem, 1056, () => Assist.Text("行会", "Guild"), () => Open(game.GuildBox)),
                (LibraryFile.StoreItem, 1667, () => Assist.Text("仓库", "Storage"), () => Open(game.StorageBox)),
                (LibraryFile.StoreItem, 1434, () => Assist.Text("宠物", "Companion"), () => Open(game.CompanionBox)),
                (LibraryFile.StoreItem, 74, () => Assist.Text("大地图", "Map"), () => game.BigMapBox.ToggleOpen(!game.BigMapBox.Visible)),
                (LibraryFile.StoreItem, 1776, () => Assist.Text("大补帖", "Assist"), () => Open(game.AssistBox)),
                (LibraryFile.StoreItem, 4, () => Assist.Text("自动喝药", "Potions"), () => Open(game.AutoPotionBox)),
                (LibraryFile.GameInter, 122, () => Assist.Text("商城", "Shop"), () => Open(game.GameStoreBox)),
                (LibraryFile.StoreItem, 1426, () => Assist.Text("排行榜", "Ranking"), () => game.RankingBox.Visible = !game.RankingBox.Visible && CEnvir.Connection != null),
                (LibraryFile.StoreItem, 1712, () => Assist.Text("聊天设置", "Chat setup"), () => Open(game.ChatOptionsBox)),
                (LibraryFile.GameInter, 117, () => Assist.Text("设置", "Settings"), () => Open(game.ConfigBox)),
                (LibraryFile.StoreItem, 1458, () => Assist.Text("帮助", "Help"), () => Open(game.HelpBox)),
                (LibraryFile.Interface, 15, () => Assist.Text("退出游戏", "Leave"), () => { game.ExitBox.Visible = true; game.ExitBox.BringToFront(); }),
            };
            (LibraryFile File, int Icon, Func<string> Text, Action Do)[] actions =
            {
                (LibraryFile.Interface, 27, () => Assist.Text("攻击模式\n", "Attack\n") + GameText.EnumText(MapObject.User?.AttackMode ?? AttackMode.Peace), () => GameScene.Game.NextAttackMode()),
                (LibraryFile.StoreItem, 1455, () => Assist.Text("宠物模式\n", "Pet\n") + GameText.EnumText(MapObject.User?.PetMode ?? PetMode.Both), () => GameScene.Game.NextPetMode()),
                (LibraryFile.StoreItem, 1805, () => Assist.Text("上马下马", "Mount"), () => GameScene.Game.ToggleMount()),
                (LibraryFile.StoreItem, 124, () => Assist.Text("和面前的\n人交易", "Trade"), () => CEnvir.Enqueue(new C.TradeRequest())),
                (LibraryFile.Interface, 244, () => Assist.Text("查看点过\n的玩家", "Inspect"), Inspect),
                (LibraryFile.StoreItem, 1507, () => Assist.Text("传送到\n伴侣", "Partner"), () => CEnvir.Enqueue(new C.MarriageTeleport())),
                (LibraryFile.StoreItem, 300, () => Assist.Text("挖取尸体", "Harvest"), () => { GameScene.Game.MapControl.PhoneHarvest(); Visible = false; }),
                (LibraryFile.StoreItem, 105, () => Assist.Text("钓鱼套马", "Fish, tame"), () => { if (GameScene.Game.MapControl.PhoneFishOrTame()) Visible = false; }),
                (LibraryFile.GameInter, 363, () => TapText(PhoneItemTap.Split, Assist.Text("拆分物品", "Split item")), () => Toggle(PhoneItemTap.Split)),
                (LibraryFile.GameInter, 370, () => TapText(PhoneItemTap.Lock, Assist.Text("锁定\n解锁物品", "Lock item")), () => Toggle(PhoneItemTap.Lock)),
                (LibraryFile.StoreItem, 1427, () => TapText(PhoneItemTap.Chat, Assist.Text("把物品\n发到聊天", "Item to\nchat")), () => Toggle(PhoneItemTap.Chat)),
            };
            const int gap = 4, between = 13;
            int width = Tile.Wide, low = Tile.Icon + 17, high = Tile.Icon + 34; // a tile is 7 mm on a 6-inch phone and more; the lower ones have two lines
            int Rows(int count) => (count + Columns - 1) / Columns;
            int second = gap + Rows(windows.Length) * (low + gap) + between;
            SetClientSize(new Size(Columns * (width + gap) + gap, second + Rows(actions.Length) * (high + gap)));
            _ = new DXControl
            {
                Parent = this, IsControl = false, DrawTexture = true, BackColour = Color.FromArgb(110, 90, 55),
                Location = new Point(ClientArea.X + gap * 2, ClientArea.Y + second - between / 2 - gap / 2), Size = new Size(ClientArea.Width - gap * 4, 1),
            };
            void Add((LibraryFile File, int Icon, Func<string> Text, Action Do)[] items, int top, int height, bool closes)
            {
                for (int i = 0; i < items.Length; i++)
                {
                    Action act = items[i].Do;
                    var tile = new Tile(items[i].File, items[i].Icon)
                    {
                        Parent = this, Size = new Size(width, height),
                        Location = new Point(ClientArea.X + gap + i % Columns * (width + gap), ClientArea.Y + top + i / Columns * (height + gap)),
                    };
                    tile.Say(items[i].Text());
                    tile.MouseClick += (o, e) =>
                    {
                        if (GameScene.Game?.User == null || GameScene.Game.Observer && !closes) return; // who watches another may open windows, and leave
                        if (closes) Visible = false; // first: the window that opens comes to the front
                        act();
                    };
                    _tiles.Add((tile, items[i].Text));
                }
            }
            Add(windows, gap, low, true);
            Add(actions, second, high, false);
            _quests = _tiles[3].Tile;
            _mail = _tiles[4].Tile;
            _taps = _tiles.TakeLast(3).Select(x => x.Tile).ToArray();
        }

        private const int Columns = 6;
        private readonly Tile _quests, _mail;
        private readonly Tile[] _taps;

        /// <summary>Something waits behind the menu: new mail, or a quest to hand in.</summary>
        public static bool News(GameScene game) => game.MainPanel is { } bar && (bar.NewMailIcon.Visible || bar.CompletedQuestIcon.Visible);

        /// <summary>A button of the menu: a picture of the game's in a gold frame with its name under it; it lights up under the finger.</summary>
        public sealed class Tile : DXControl
        {
            public const int Wide = 62, Icon = 42;
            private readonly DXLabel _text;
            private readonly LibraryFile _file;
            private readonly int _icon;
            private DateTime _pressed;

            /// <summary>The red "!" on it; chosen: it waits for something (an item to be tapped).</summary>
            public bool New, Chosen;

            public Tile(LibraryFile file, int icon)
            {
                _file = file; _icon = icon;
                _text = new DXLabel
                {
                    Parent = this, IsControl = false, AutoSize = false, Outline = true, OutlineColour = Color.Black, ForeColour = Color.FromArgb(240, 225, 190),
                    Font = new Font(Config.FontName, CEnvir.FontSize(8.5F)), Location = new Point(-2, Icon + 1),
                    DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak,
                };
            }

            public string Words => _text.Text;
            public void Say(string text)
            {
                if (_text.Text != text) _text.Text = text;
                var size = new Size(Size.Width + 4, Size.Height - Icon - 1);
                if (_text.Size != size) _text.Size = size;
            }

            public override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                _pressed = CEnvir.Now;
            }

            protected override void DrawControl()
            {
                base.DrawControl();
                bool lit = Chosen || CEnvir.Now < _pressed.AddMilliseconds(180) || FocusControl == this && MouseControl == this && CEnvir.Now < _pressed.AddSeconds(2);
                float sink = lit && !Chosen ? 1.5F : 0F; // it gives under the finger
                var frame = new RectangleF(DisplayArea.X + (Size.Width - Icon) / 2F, DisplayArea.Y + sink, Icon, Icon);
                PhoneArt.Circle(frame, lit ? Color.FromArgb(255, 112, 74, 30) : Color.FromArgb(255, 38, 30, 24), lit ? Color.FromArgb(255, 255, 240, 190) : PhoneArt.Gold);
                // The bar's own icons have a square frame, which goes.
                bool framed = _file == LibraryFile.GameInter && _icon is not PhoneArt.NewSign and not 370 || _file == LibraryFile.Interface && _icon is 27 or 244;
                float around = framed ? 0.19F : 0.16F;
                PhoneArt.Fit(_file, _icon, RectangleF.Inflate(frame, -Icon * around, -Icon * around), Color.White, framed ? _file == LibraryFile.GameInter && _icon == 122 ? 0.2F : 0.16F : 0F);
                if (New) PhoneArt.Fit(LibraryFile.GameInter, PhoneArt.NewSign, new RectangleF(frame.Right - 14, frame.Y - 1, 15, 15), Color.White);
            }
        }

        private static string TapText(PhoneItemTap tap, string text) => ItemTap == tap ? Assist.Text("请点一件物品…", "Tap an item...") : text;

        private static void Toggle(PhoneItemTap tap)
        {
            ItemTap = ItemTap == tap ? PhoneItemTap.Normal : tap;
            if (ItemTap != PhoneItemTap.Normal) GameScene.Game.InventoryBox.Visible = true;
        }

        private static void Inspect()
        {
            GameScene game = GameScene.Game;
            if (PhoneButtons.TouchedPlayer is not { } player)
            {
                game.ReceiveChat(Assist.Text("先点一下要查看的玩家。", "Tap the player first."), MessageType.Hint);
                return;
            }
            if (CEnvir.Now <= game.InspectTime && player.ObjectID == game.InspectID) return;
            game.InspectTime = CEnvir.Now.AddMilliseconds(2500);
            game.InspectID = player.ObjectID;
            CEnvir.Enqueue(new C.Inspect { Index = player.CharacterIndex });
        }

        public override void Process()
        {
            base.Process();
            if (!IsVisible) return;
            foreach (var (tile, text) in _tiles) tile.Say(text());
            for (int i = 0; i < _taps.Length; i++) _taps[i].Chosen = ItemTap == PhoneItemTap.Split + i;
            if (GameScene.Game.MainPanel is not { } bar) return;
            _mail.New = bar.NewMailIcon.Visible;
            _quests.New = bar.CompletedQuestIcon.Visible || bar.AvailableQuestIcon.Visible;
        }

        public override void OnVisibleChanged(bool oValue, bool nValue)
        {
            base.OnVisibleChanged(oValue, nValue);
            if (nValue) BringToFront();
            else if (!IsDisposed) ItemTap = PhoneItemTap.Normal;
        }
    }
}
