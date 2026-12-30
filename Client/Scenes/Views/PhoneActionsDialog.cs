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
    /// splitting, locking or showing an item in the chat (then the next item tapped). Also opens every window: the main bar's own icons are 3 mm wide
    /// on a phone. Opened by the round button beside the chat and the bar's menu button.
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
            (Func<string> Text, Action Do)[] windows =
            {
                (() => Assist.Text("人物", "Character"), () => Open(game.CharacterBox)),
                (() => Assist.Text("背包", "Bag"), () => Open(game.InventoryBox)),
                (() => Assist.Text("技能", "Magic"), () => Open(game.MagicBox)),
                (() => Assist.Text("任务", "Quests"), () => Open(game.QuestBox)),
                (() => Assist.Text("好友邮件", "Mail"), () => Open(game.CommunicationBox)),
                (() => Assist.Text("组队", "Group"), () => Open(game.GroupBox)),
                (() => Assist.Text("行会", "Guild"), () => Open(game.GuildBox)),
                (() => Assist.Text("仓库", "Storage"), () => Open(game.StorageBox)),
                (() => Assist.Text("宠物", "Companion"), () => Open(game.CompanionBox)),
                (() => Assist.Text("大地图", "Map"), () => game.BigMapBox.ToggleOpen(!game.BigMapBox.Visible)),
                (() => Assist.Text("大补帖", "Assist"), () => Open(game.AssistBox)),
                (() => Assist.Text("自动喝药", "Potions"), () => Open(game.AutoPotionBox)),
                (() => Assist.Text("商城", "Shop"), () => Open(game.GameStoreBox)),
                (() => Assist.Text("排行榜", "Ranking"), () => game.RankingBox.Visible = !game.RankingBox.Visible && CEnvir.Connection != null),
                (() => Assist.Text("聊天设置", "Chat setup"), () => Open(game.ChatOptionsBox)),
                (() => Assist.Text("设置", "Settings"), () => Open(game.ConfigBox)),
                (() => Assist.Text("帮助", "Help"), () => Open(game.HelpBox)),
                (() => Assist.Text("退出游戏", "Leave"), () => { game.ExitBox.Visible = true; game.ExitBox.BringToFront(); }),
            };
            (Func<string> Text, Action Do)[] actions =
            {
                (() => Assist.Text("攻击模式\n", "Attack mode\n") + GameText.EnumText(MapObject.User?.AttackMode ?? AttackMode.Peace), () => GameScene.Game.NextAttackMode()),
                (() => Assist.Text("宠物模式\n", "Pet mode\n") + GameText.EnumText(MapObject.User?.PetMode ?? PetMode.Both), () => GameScene.Game.NextPetMode()),
                (() => Assist.Text("上马\n下马", "Mount"), () => GameScene.Game.ToggleMount()),
                (() => Assist.Text("和面前的\n人交易", "Trade"), () => CEnvir.Enqueue(new C.TradeRequest())),
                (() => Assist.Text("查看点过\n的玩家", "Inspect"), Inspect),
                (() => Assist.Text("传送到\n伴侣", "To partner"), () => CEnvir.Enqueue(new C.MarriageTeleport())),
                (() => Assist.Text("挖取尸体", "Harvest"), () => { GameScene.Game.MapControl.PhoneHarvest(); Visible = false; }),
                (() => Assist.Text("钓鱼\n套马", "Fish\ntame"), () => { if (GameScene.Game.MapControl.PhoneFishOrTame()) Visible = false; }),
                (() => TapText(PhoneItemTap.Split, Assist.Text("拆分物品", "Split item")), () => Toggle(PhoneItemTap.Split)),
                (() => TapText(PhoneItemTap.Lock, Assist.Text("锁定\n解锁物品", "Lock item")), () => Toggle(PhoneItemTap.Lock)),
                (() => TapText(PhoneItemTap.Chat, Assist.Text("把物品\n发到聊天", "Item to\nchat")), () => Toggle(PhoneItemTap.Chat)),
            };
            const int width = 96, height = 54, gap = 7, between = 12; // 54 is 6.5 mm on a 6-inch phone
            int Rows(int count) => (count + Columns - 1) / Columns;
            SetClientSize(new Size(Columns * (width + gap) + gap, (Rows(windows.Length) + Rows(actions.Length)) * (height + gap) + gap + between));
            void Add((Func<string> Text, Action Do)[] items, int top, Color back, bool closes)
            {
                for (int i = 0; i < items.Length; i++)
                {
                    Action act = items[i].Do;
                    var tile = new Tile(back)
                    {
                        Parent = this, Size = new Size(width, height),
                        Location = new Point(ClientArea.X + gap + i % Columns * (width + gap), ClientArea.Y + top + i / Columns * (height + gap)),
                    };
                    tile.Say(items[i].Text());
                    tile.MouseClick += (o, e) =>
                    {
                        if (GameScene.Game?.User == null || GameScene.Game.Observer) return;
                        if (closes) Visible = false; // first: the window that opens comes to the front
                        act();
                    };
                    _tiles.Add((tile, items[i].Text));
                }
            }
            Add(windows, gap, Color.FromArgb(255, 45, 35, 22), true);
            Add(actions, gap + Rows(windows.Length) * (height + gap) + between, Color.FromArgb(255, 25, 35, 45), false);
        }

        private const int Columns = 6;

        /// <summary>A button as big as a finger: the game's own are 18 high.</summary>
        public sealed class Tile : DXControl
        {
            private readonly DXLabel _text;

            public Tile(Color back)
            {
                DrawTexture = true;
                BackColour = back;
                Border = true;
                BorderColour = Color.FromArgb(198, 166, 99);
                _text = new DXLabel
                {
                    Parent = this, IsControl = false, AutoSize = false, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White,
                    Font = new Font(Config.FontName, CEnvir.FontSize(9.5F), FontStyle.Bold),
                    DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak,
                };
            }

            public string Words => _text.Text;
            public void Say(string text)
            {
                if (_text.Text != text) _text.Text = text;
                if (_text.Size != Size) _text.Size = Size;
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
        }

        public override void OnVisibleChanged(bool oValue, bool nValue)
        {
            base.OnVisibleChanged(oValue, nValue);
            if (nValue) BringToFront();
            else if (!IsDisposed) ItemTap = PhoneItemTap.Normal;
        }
    }
}
