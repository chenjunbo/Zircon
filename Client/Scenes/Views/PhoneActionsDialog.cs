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
    public enum PhoneItemTap { Normal, Split, Lock }

    /// <summary>
    /// Phase 10: what a computer does with a key, Shift, Alt, Ctrl or the middle button and a phone could not do at all: attack
    /// and pet mode, horse, trade, looking at a player, cutting up a corpse, fishing, taming, going to the partner, and
    /// splitting or locking an item (then the next item tapped). Opened by the round button beside the chat.
    /// </summary>
    public sealed class PhoneActionsDialog : DXWindow
    {
        public static PhoneItemTap ItemTap;

        public override WindowType Type => WindowType.None;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        private readonly List<(DXButton Button, Func<string> Text)> _buttons = new();
        public IReadOnlyList<DXButton> Buttons => _buttons.Select(x => x.Button).ToList();

        public PhoneActionsDialog()
        {
            TitleLabel.Text = Assist.Text("动作", "Actions");
            Movable = true;
            const int columns = 2, width = 150, height = 32;
            (Func<string> Text, Action Do)[] actions =
            {
                (() => GameText.EnumText(MapObject.User?.AttackMode ?? AttackMode.Peace), () => GameScene.Game.NextAttackMode()),
                (() => GameText.EnumText(MapObject.User?.PetMode ?? PetMode.Both), () => GameScene.Game.NextPetMode()),
                (() => Assist.Text("上马 / 下马", "Mount"), () => GameScene.Game.ToggleMount()),
                (() => Assist.Text("和面前的人交易", "Trade"), () => CEnvir.Enqueue(new C.TradeRequest())),
                (() => Assist.Text("查看点过的玩家", "Inspect"), Inspect),
                (() => Assist.Text("传送到伴侣", "To partner"), () => CEnvir.Enqueue(new C.MarriageTeleport())),
                (() => Assist.Text("挖取尸体", "Harvest"), () => GameScene.Game.MapControl.PhoneHarvest()),
                (() => Assist.Text("钓鱼 / 套马", "Fish / tame"), () => { if (GameScene.Game.MapControl.PhoneFishOrTame()) Visible = false; }),
                (() => TapText(PhoneItemTap.Split, Assist.Text("拆分物品", "Split item")), () => Toggle(PhoneItemTap.Split)),
                (() => TapText(PhoneItemTap.Lock, Assist.Text("锁定 / 解锁物品", "Lock item")), () => Toggle(PhoneItemTap.Lock)),
            };
            SetClientSize(new Size(columns * (width + 6) + 6, (actions.Length + columns - 1) / columns * (height + 6) + 6));
            for (int i = 0; i < actions.Length; i++)
            {
                Action act = actions[i].Do;
                DXButton button = new()
                {
                    Parent = this, Size = new Size(width, DefaultHeight), Label = { Text = actions[i].Text() },
                    Location = new Point(ClientArea.X + 6 + i % columns * (width + 6), ClientArea.Y + 6 + i / columns * (height + 6)),
                };
                button.MouseClick += (o, e) =>
                {
                    if (GameScene.Game?.User == null || GameScene.Game.Observer) return;
                    act();
                };
                _buttons.Add((button, actions[i].Text));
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
            foreach (var (button, text) in _buttons)
                if (text() is string now && button.Label.Text != now) button.Label.Text = now;
        }

        public override void OnVisibleChanged(bool oValue, bool nValue)
        {
            base.OnVisibleChanged(oValue, nValue);
            if (nValue) BringToFront();
            else if (!IsDisposed) ItemTap = PhoneItemTap.Normal;
        }
    }
}
