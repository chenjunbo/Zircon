using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.Platform;
using Client.UserModels;
using Library;
using Library.SystemModels;
using Shared.Rendering;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using C = Library.Network.ClientPackets;

namespace Client.Scenes.Views
{
    public enum PhoneButtonKind { Attack, PickUp, Skill, SkillSet, Belt, Chat, Stick, Actions }

    /// <summary>
    /// Phase 10: a phone's controls, as phone games have them: a joystick on the left to walk (pushed a little) and run (pushed
    /// far); on the right a big attack button with the current set's first eight spells in two arcs around it, and small round
    /// ones for the belt, picking up, the next set and the chat. Fingers reach them directly (<see cref="Press"/>), not as the
    /// mouse, so one thumb keeps running while the other casts. They lie under every window.
    /// </summary>
    public sealed class PhoneButtons : DXControl
    {
        public const int Skills = 8, BeltSlots = 4;

        private readonly List<Button> _buttons = new();
        private Size _laidOut;
        private int _bottom, _edge;
        private DateTime _typed;
        private long? _stickFinger;
        private Point _stickAt;
        private DateTime _stickUsed;

        public PhoneButtons()
        {
            IsControl = false; // never the mouse's
            foreach ((PhoneButtonKind kind, int index, Rectangle _) in Layout(new Size(1024, 768), 768))
                _buttons.Add(new Button(kind, index) { Parent = this });
        }

        /// <summary>
        /// Where each button goes on a screen of <paramref name="ui"/>, above <paramref name="bottom"/>: the
        /// joystick in the left corner, the attack button in the right one with three spells in the arc next to it and five in the
        /// outer one, to their left the belt, over them menu / chat / pick up / spell set. Each area is the square around a circle.
        /// </summary>
        /// <param name="edge">How much of the right edge a notch takes.</param>
        public static List<(PhoneButtonKind Kind, int Index, Rectangle Area)> Layout(Size ui, int bottom, int edge = 0)
        {
            float unit = Math.Clamp(ui.Height, 480, 1600) / 768F;
            // About 6 mm across on a 6-inch phone (its glass is about 68 mm high); a finger beside one still means it (Pick).
            int big = (int)(52 * unit), skill = (int)(34 * unit), stick = (int)(92 * unit), gap = Math.Max(4, (int)(9 * unit));
            var list = new List<(PhoneButtonKind, int, Rectangle)>();
            Rectangle Circle(double x, double y, int radius) => new((int)Math.Round(x) - radius, (int)Math.Round(y) - radius, radius * 2, radius * 2);
            int right = ui.Width - edge, cx = right - gap - big, cy = bottom - gap - big;
            list.Add((PhoneButtonKind.Attack, 0, Circle(cx, cy, big)));
            // 0 degrees is left of the attack button, 90 above it.
            int inner = big + gap + skill, outer = Math.Max(inner + skill * 2 + gap, (int)Math.Ceiling((skill * 2 + gap) / (2 * Math.Sin(Math.PI / 16)))); // five side by side in a quarter
            void Arc(int first, int count, int radius)
            {
                for (int i = 0; i < count; i++)
                {
                    double angle = Math.PI / 2 * i / (count - 1);
                    list.Add((PhoneButtonKind.Skill, first + i, Circle(cx - radius * Math.Cos(angle), cy - radius * Math.Sin(angle), skill)));
                }
            }
            Arc(0, 3, inner);
            Arc(3, 5, outer);
            // Four in a row up to the screen's left third (the joystick's); smaller on a nearly square screen, whose glass is bigger.
            int small = Math.Clamp(((cx - outer - skill - gap - ui.Width / 3 - 1) / 4 - gap) / 2, (int)(26 * unit), (int)(32 * unit));
            int left = cx - outer - skill - gap - small, step = small * 2 + gap;
            // Over the spells, in the middle of the right side.
            // Pictures, smaller than what is hit in a fight; a finger beside one still means it (Pick).
            int tiny = Math.Max((int)(26 * unit), small * 3 / 4), apart = tiny * 2 + gap * 2, row = cy - outer - skill - gap * 2 - tiny, last = right - gap - tiny;
            list.Add((PhoneButtonKind.SkillSet, 0, Circle(last, row, tiny)));
            list.Add((PhoneButtonKind.PickUp, 0, Circle(last - apart, row, tiny)));
            list.Add((PhoneButtonKind.Chat, 0, Circle(last - apart * 2, row, tiny)));
            list.Add((PhoneButtonKind.Actions, 0, Circle(last - apart * 3, row, tiny)));
            for (int i = 0; i < BeltSlots; i++) list.Add((PhoneButtonKind.Belt, i, Circle(left - (BeltSlots - 1 - i) * step, bottom - gap - small, small)));
            list.Add((PhoneButtonKind.Stick, 0, Circle(gap * 3 + stick, bottom - gap * 2 - stick, stick)));
            return list;
        }

        /// <summary>
        /// Where the chat's lines go: at the bottom between the joystick and the belt, or over the belt where that is too narrow.
        /// </summary>
        public static Rectangle ChatArea(Size ui, IReadOnlyList<(PhoneButtonKind Kind, int Index, Rectangle Area)> buttons)
        {
            Rectangle stick = buttons.First(b => b.Kind == PhoneButtonKind.Stick).Area;
            List<Rectangle> belt = buttons.Where(b => b.Kind == PhoneButtonKind.Belt).Select(b => b.Area).ToList();
            int gap = 8, left = stick.Right + gap, high = Math.Clamp(ui.Height / 6, 84, 170), beside = belt.Min(b => b.Left) - gap - left;
            return beside >= 260 ? new Rectangle(left, belt[0].Bottom - high, Math.Min(beside, 460), high)
                : new Rectangle(left, belt[0].Top - gap - high, Math.Min(belt.Max(b => b.Right) - left, 460), high);
        }

        /// <summary>The chat's windows, the player's own talk first: in their place, the others (system messages) one over the other above it.</summary>
        public static List<Rectangle> ChatPlaces(Rectangle area, int count)
        {
            var places = new List<Rectangle>();
            for (int i = 0, top = area.Y; i < count; i++)
            {
                int high = i == 0 ? area.Height : area.Height * 2 / 3;
                if (i > 0) top = Math.Max(0, top - high);
                places.Add(new Rectangle(area.X, top, area.Width, high));
            }
            return places;
        }

        /// <summary>The chat's windows and its typing line have their places on a phone, wherever they were saved.</summary>
        private void PlaceChat(GameScene game)
        {
            Rectangle area = ChatArea(_laidOut, _buttons.Select(b => (b.Kind, b.Index, b.DisplayArea)).ToList());
            List<DXTabControl> chats = game.Controls.OfType<DXTabControl>().Where(c => c.Controls.Any(t => t is ChatTab))
                .OrderBy(c => c.Controls.OfType<ChatTab>().Any(t => t.Panel?.LocalCheckBox.Checked == true) ? 0 : 1).ThenBy(c => ChatTab.Tabs.FindIndex(t => t.Parent == c)).ToList();
            List<Rectangle> places = ChatPlaces(area, chats.Count);
            for (int i = 0; i < chats.Count; i++)
            {
                if (chats[i].Size != places[i].Size) chats[i].Size = places[i].Size;
                if (chats[i].Location != places[i].Location) chats[i].Location = places[i].Location;
            }
            // Over the chat; higher when the phone's keyboard covers the lower half.
            ChatTextBox line = game.ChatTextBox;
            // Not left lying over the map: it goes some seconds after the last use.
            if (!line.Visible || DXTextBox.ActiveTextBox == line.TextBox || !string.IsNullOrEmpty(line.TextBox.TextBox.Text)) _typed = CEnvir.Now;
            else if (CEnvir.Now > _typed.AddSeconds(5)) line.Visible = false;
            bool typing = line.Visible && Client.Platform.PlatformServices.KeyboardShown?.Invoke() == true;
            var at = new Point(Math.Clamp(area.X, 0, Math.Max(0, _laidOut.Width - line.Size.Width)), typing ? _laidOut.Height / 4 : Math.Max(0, area.Y - line.Size.Height));
            if (line.Location != at) line.Location = at;
        }

        private static SpellKey KeyOf(int index) => (SpellKey)((int)SpellKey.Spell01 + index);

        /// <summary>Puts the buttons where they belong on a screen of <paramref name="ui"/> above <paramref name="bottom"/>.</summary>
        public void Arrange(Size ui, int bottom, int edge = 0)
        {
            if (_laidOut == ui && _bottom == bottom && _edge == edge) return;
            _laidOut = ui; _bottom = bottom; _edge = edge;
            Location = Point.Empty;
            Size = ui;
            var places = Layout(ui, bottom, edge);
            for (int i = 0; i < _buttons.Count; i++) _buttons[i].Place(places[i].Area);
        }

        public override void Process()
        {
            base.Process();
            GameScene game = GameScene.Game;
            if (game?.User == null) return;

            Size ui = game.UISize;
            int bottom = ui.Height - ui.Height / 60; // the main bar is not shown on a phone
            float notch = Client.Platform.PlatformServices.RightEdge?.Invoke() ?? 0F;
            Arrange(ui, bottom, (int)(ui.Width * Math.Clamp(notch, 0F, 0.15F)));
            foreach (Button button in _buttons) button.Refresh(game);
            PlaceChat(game);
            HoldBelt(game);
            // The tasks being followed stand under the minimap on a computer, where the phone has its buttons: here under the portrait.
            if (game.QuestTrackerBox is { IsVisible: true, IsMoving: false } tasks && game.PhoneStatus != null
                && _buttons.Any(b => b.DisplayArea.IntersectsWith(new Rectangle(tasks.Location, tasks.Size))))
                tasks.Location = new Point(game.PhoneStatus.Location.X, game.PhoneStatus.DisplayArea.Bottom + 4);
            // The belt is its four round buttons; its own window is not needed.
            if (game.BeltBox is { } own) { own.Visible = false; own.AtLeast(BeltSlots); }
            // The joystick is the right button held down (the game's running), with its own direction: see MapControl.MouseDirection.
            if (Pushed != null) game.MapControl.MapButtons |= MirMouseButtons.Right;
            else if (_stickFinger != null) Stop(game);
        }

        /// <summary>A window over the buttons takes the finger: the bag, the shops and others are pictures, not all are DXWindows.</summary>
        public static bool Covered(DXControl scene, DXControl buttons, Point at) =>
            scene.Controls.Any(c => c != buttons && c is not MapControl && !IsChat(c) && c.IsMouseOver(at));

        /// <summary>The chat's text lies see-through over the map: a finger goes through it to the buttons.</summary>
        private static bool IsChat(DXControl control) => control is DXTabControl tabs && tabs.Controls.Any(c => c is ChatTab);

        /// <summary>Whether <paramref name="at"/> is on the circle in <paramref name="area"/>; a finger is not exact, so a little more.</summary>
        public static bool Hits(Rectangle area, Point at, float more = 1.08F)
        {
            float radius = area.Width / 2F, x = at.X - area.X - radius, y = at.Y - area.Y - radius;
            return x * x + y * y <= radius * radius * more * more;
        }

        /// <summary>Where a window goes so that it lies on none of the buttons on the right: left of them, or over them when it is too wide.</summary>
        public static Point Beside(Rectangle window, IReadOnlyList<Rectangle> buttons)
        {
            if (!buttons.Any(b => b.IntersectsWith(window))) return window.Location;
            int left = buttons.Min(b => b.Left) - 4 - window.Width;
            return left >= 0 ? new Point(left, window.Y) : new Point(window.X, Math.Max(0, buttons.Min(b => b.Top) - 4 - window.Height));
        }

        /// <summary>
        /// Which button a finger at <paramref name="at"/> means (-1: none). Between two it is the nearer one; the joystick may be
        /// missed by more, as a thumb comes back to it without looking.
        /// </summary>
        public static int Pick(IReadOnlyList<(PhoneButtonKind Kind, Rectangle Area)> buttons, Point at)
        {
            int best = -1;
            double nearest = double.MaxValue;
            for (int i = 0; i < buttons.Count; i++)
            {
                (PhoneButtonKind kind, Rectangle area) = buttons[i];
                double radius = area.Width / 2.0, x = at.X - area.X - radius, y = at.Y - area.Y - radius, beside = Math.Sqrt(x * x + y * y) - radius;
                if (beside > radius * (kind == PhoneButtonKind.Attack ? 0.15 : kind is PhoneButtonKind.Actions or PhoneButtonKind.Chat or PhoneButtonKind.PickUp or PhoneButtonKind.SkillSet ? 0.5 : 0.3) || beside >= nearest) continue;
                nearest = beside;
                best = i;
            }
            return best;
        }

        /// <summary>Where the joystick points (degrees, clockwise from up) and whether far enough to run; null while it rests.</summary>
        public static (float Angle, bool Run)? StickPush(Rectangle area, Point at)
        {
            float radius = area.Width / 2F, x = at.X - area.X - radius, y = at.Y - area.Y - radius;
            double far = Math.Sqrt(x * x + y * y) / radius;
            if (far < 0.2) return null;
            return ((float)((Math.Atan2(x, -y) * 180 / Math.PI + 360) % 360), far >= 0.55);
        }

        public static MirDirection DirectionOf(float angle) => (MirDirection)((int)((angle + 22.5F) / 45F) % 8);

        private Button Stick => _buttons.Find(b => b.Kind == PhoneButtonKind.Stick);

        /// <summary>The joystick's push now; null when nobody holds it or it rests in the middle.</summary>
        public (float Angle, bool Run)? Pushed => _stickFinger == null ? null : StickPush(Stick.DisplayArea, _stickAt);

        /// <summary>The player steers with the joystick, so a spell without a target goes where the character looks, not to the
        /// place on the map touched some time ago.</summary>
        public bool Steering => _stickFinger != null || _stickUsed > MapTouched;
        public DateTime MapTouched;

        /// <summary>The finger that pressed a button moved: only the joystick follows it.</summary>
        public void Drag(long finger, Point at) { if (_stickFinger == finger) _stickAt = at; }

        /// <summary>A quick item is used when the finger leaves it; held for a moment it is taken off its circle.</summary>
        private long? _beltFinger;
        private DXItemCell _belt;
        private DateTime _beltSince;
        private static readonly TimeSpan BeltHold = TimeSpan.FromMilliseconds(700);

        private void HoldBelt(GameScene game)
        {
            if (_beltFinger == null || CEnvir.Now < _beltSince + BeltHold) return;
            DXItemCell slot = _belt;
            _beltFinger = null; _belt = null;
            slot.QuickInfo = null;
            slot.QuickItem = null;
            ClientBeltLink link = game.BeltBox.Links[slot.Slot];
            CEnvir.Enqueue(new C.BeltLinkChanged { Slot = link.Slot, LinkIndex = link.LinkInfoIndex, LinkItemIndex = link.LinkItemIndex });
            game.ReceiveChat(Assist.Text("已从快捷圈拿下，物品还在背包里。", "Taken off; the item is still in the bag."), MessageType.Hint);
        }

        /// <summary>The finger that pressed a button left the screen (null: all of them).</summary>
        public void Release(long? finger)
        {
            if (_beltFinger != null && (finger == null || finger == _beltFinger))
            {
                DXItemCell slot = _belt;
                _beltFinger = null; _belt = null;
                if (finger != null && slot.Item != null && GameScene.Game is { User: not null, Observer: false }) slot.UseItem();
            }
            if (_stickFinger == null || finger != null && _stickFinger != finger) return;
            _stickFinger = null;
            _stickUsed = CEnvir.Now;
            GameScene game = GameScene.Game;
            if (game?.MapControl == null) return;
            Stop(game);
            if (game.User?.CurrentAction == MirAction.Standing) game.CanRun = false;
        }

        /// <summary>The joystick no longer moves the character; another finger held on the map still does.</summary>
        private static void Stop(GameScene game)
        {
            if (Client.Platform.PlatformServices.Touch?.Running != true) game.MapControl.MapButtons &= ~MirMouseButtons.Right;
        }

        /// <summary>Where a spell for a place on the ground goes when nobody is aimed at: some steps ahead of a player who
        /// steers with the joystick; null: the place on the map touched last.</summary>
        public Point? Ahead(MagicType type) =>
            Steering && !ForTouched(type) && GameScene.Game?.User is { } user ? Functions.Move(user.CurrentLocation, user.Direction, 4) : null;

        /// <summary>A finger came down at <paramref name="at"/> (interface coordinates): true when it was a button's.</summary>
        public bool Press(long finger, Point at)
        {
            GameScene game = GameScene.Game;
            if (!IsVisible || game?.User == null) return false;
            int picked = Pick(_buttons.Select(b => (b.Kind, b.DisplayArea)).ToList(), at);
            if (picked < 0) return false;
            Button button = _buttons[picked];
            if (game.Observer && button.Kind != PhoneButtonKind.Actions) return false; // who watches another still needs the menu, to leave
            if (Covered(game, this, at) || MessageBoxList.Any(b => b.IsVisible)) return false;

            button.PressedAt = CEnvir.Now;
            switch (button.Kind)
            {
                case PhoneButtonKind.Attack:
                    // A player (or somebody's pet) touched on the map is struck when the attack mode allows it; else the nearest monster.
                    Striking = Chosen(game);
                    if ((Striking ?? Nearest(game, Globals.MagicRange)) is MapObject near) MapObject.TargetObject = MapObject.MagicObject = near;
                    break;
                case PhoneButtonKind.Stick:
                    if (_stickFinger != null) break;
                    _stickFinger = finger;
                    _stickAt = at;
                    game.CancelAutoPath();
                    game.AutoRun = false;
                    // Walking away from a monster is leaving it, as with the right mouse button's setting.
                    if (MapObject.TargetObject?.Race == ObjectType.Monster) MapObject.TargetObject = null;
                    Striking = null;
                    break;
                case PhoneButtonKind.Actions:
                    game.ToggleMenu();
                    break;
                case PhoneButtonKind.Chat:
                    if (game.ChatTextBox.Visible) { game.ChatTextBox.Visible = false; break; } // the line has no close button of its own
                    game.ChatTextBox.Visible = true;
                    game.ChatTextBox.OpenChat();
                    break;
                case PhoneButtonKind.PickUp:
                    if (CEnvir.Now <= game.PickUpTime) break;
                    CEnvir.Enqueue(new C.PickUp());
                    game.PickUpTime = CEnvir.Now.AddMilliseconds(250);
                    break;
                case PhoneButtonKind.SkillSet:
                    game.MagicBarBox.SpellSet = game.MagicBarBox.SpellSet % 4 + 1;
                    break;
                case PhoneButtonKind.Belt:
                    if (button.Index >= game.BeltBox.Grid.Grid.Length) break;
                    DXItemCell slot = game.BeltBox.Grid.Grid[button.Index];
                    if (game.SelectedCell is { Item: null }) game.SelectedCell = null; // used up since it was tapped
                    if (game.SelectedCell != null) // the item tapped in the bag goes here
                    {
                        game.SelectedCell.MoveItem(slot);
                        game.ReceiveChat(Assist.Text("放好了。点一下使用，按住不放可以拿下来。", "Done. Tap to use it, hold to take it off."), MessageType.Hint);
                    }
                    else if (slot.Item != null || slot.QuickInfo != null) (_beltFinger, _belt, _beltSince) = (finger, slot, CEnvir.Now); // used when the finger leaves
                    else
                    {
                        game.InventoryBox.Visible = true;
                        game.ReceiveChat(Assist.Text("先点背包里的药，再点这个圈，就放进来了。", "Tap a potion in the bag, then this circle."), MessageType.Hint);
                    }
                    break;
                case PhoneButtonKind.Skill:
                    SpellKey key = KeyOf(button.Index);
                    // The spell last touched in an open magic window goes on this button (the keyboard's "hover and press F1").
                    if (game.MouseMagic != null && (Holds(game.MagicBox, MouseControl) || Holds(game.CharacterBox, MouseControl))
                        && game.User.Magics.TryGetValue(game.MouseMagic, out ClientUserMagic chosen))
                    {
                        game.SetMagicKey(chosen, key);
                        break;
                    }
                    if (game.MagicForKey(key) is ClientUserMagic magic) game.CastByHand(magic, Target(game, magic));
                    break;
            }
            return true;
        }

        /// <summary>The player or pet the attack button goes on striking, as holding Shift does on a computer.</summary>
        public static MapObject Striking;
        public static bool Strikes(MapObject target) => target != null && target == Striking && !target.Dead;

        /// <summary>The other player touched last who is still in sight.</summary>
        public static PlayerObject TouchedPlayer => MapObject.MouseObject is PlayerObject player && player != MapObject.User ? player
            : MapObject.TargetObject is PlayerObject target && target != MapObject.User ? target : null;

        private static MapObject Chosen(GameScene game)
        {
            if (game.User.AttackMode == AttackMode.Peace || game.User.InSafeZone) return null;
            foreach (MapObject ob in new[] { MapObject.MouseObject, MapObject.TargetObject })
                if (ob != null && ob != game.User && game.CanAttackTarget(ob) && Functions.InRange(ob.CurrentLocation, game.User.CurrentLocation, Globals.MagicRange)
                    && (ob is PlayerObject ? !game.IsAlly(ob.ObjectID) : !string.IsNullOrEmpty(ob.PetOwner) && ob.PetOwner != game.User.Name))
                    return ob;
            return null;
        }

        /// <summary>
        /// Who a spell is cast at, as there is no mouse to point with: spells for oneself at oneself (or at the player touched last);
        /// others at the selected monster, else the nearest one. null: at the place touched last.
        /// </summary>
        private static MapObject Target(GameScene game, ClientUserMagic magic)
        {
            if (ForTouched(magic.Info.Magic)) return null;
            if (ForFriends(magic.Info.Magic))
                return MapObject.MouseObject is PlayerObject player && !player.Dead && game.IsAlly(player.ObjectID) ? player : game.User;
            foreach (MapObject ob in new[] { MapObject.MagicObject, MapObject.TargetObject })
                if (ob != null && !ob.Dead && game.CanAttackTarget(ob) && Functions.InRange(ob.CurrentLocation, game.User.CurrentLocation, Globals.MagicRange))
                    return ob;
            return Nearest(game, Globals.MagicRange);
        }

        /// <summary>Spells for oneself and friends: never at a monster, and at another player only when that is a friend.</summary>
        public static bool ForFriends(MagicType type) => Assist.PractisedOnSelf(type)
            || type is MagicType.Purification or MagicType.MassHeal or MagicType.BloodLust or MagicType.MassInvisibility or MagicType.MagicResistance
                or MagicType.Resilience or MagicType.LifeSteal or MagicType.ElementalSuperiority or MagicType.Transparency;

        /// <summary>Spells for a corpse or a chosen friend: only the one touched last will do, never the nearest monster.</summary>
        public static bool ForTouched(MagicType type) => type is MagicType.Resurrection or MagicType.SoulResonance or MagicType.CorpseExploder or MagicType.SummonDead;

        private static bool Holds(DXControl window, DXControl control)
        {
            for (; control != null; control = control.Parent)
                if (control == window) return window.IsVisible;
            return false;
        }

        private static MapObject Nearest(GameScene game, int range) => game.MapControl.Objects
            .Where(ob => Assist.Hostile(ob) && Functions.InRange(ob.CurrentLocation, game.User.CurrentLocation, range))
            .OrderBy(ob => Functions.Distance(ob.CurrentLocation, game.User.CurrentLocation)).FirstOrDefault();

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            PhoneArt.Release();
        }

        private sealed class Button : DXControl
        {
            public readonly PhoneButtonKind Kind;
            public readonly int Index;
            public DateTime PressedAt;
            private readonly DXLabel _text;
            /// <summary>A picture with its name on the lower rim.</summary>
            private bool Named => Kind is PhoneButtonKind.Actions or PhoneButtonKind.Chat or PhoneButtonKind.PickUp or PhoneButtonKind.SkillSet;
            private LibraryFile _file;
            private int _image = -1;
            private bool _dim, _alert;

            public Button(PhoneButtonKind kind, int index)
            {
                Kind = kind; Index = index;
                IsControl = false;
                _text = new DXLabel
                {
                    Parent = this, IsControl = false, AutoSize = false, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White,
                    DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter,
                    Text = kind switch
                    {
                        PhoneButtonKind.Attack => Assist.Text("攻击", "Attack"),
                        PhoneButtonKind.PickUp => Assist.Text("拾取", "Take"),
                        PhoneButtonKind.Chat => Assist.Text("聊天", "Chat"),
                        PhoneButtonKind.Actions => Assist.Text("菜单", "Menu"),
                        PhoneButtonKind.Skill => (index + 1).ToString(),
                        _ => "",
                    },
                };
            }

            public void Place(Rectangle area)
            {
                Location = area.Location;
                Size = area.Size;
                _text.Size = area.Size;
                if (Named)
                {
                    _text.Size = new Size(area.Width, area.Height * 2 / 5); // inside: what is out of the button is cut off
                    _text.Location = new Point(0, area.Height - _text.Size.Height + 1);
                    _text.Font = new Font(Config.FontName, CEnvir.FontSize(Math.Clamp(area.Height / 5F, 8F, 16F)), FontStyle.Bold);
                    return;
                }
                _text.Font = new Font(Config.FontName, CEnvir.FontSize(Kind == PhoneButtonKind.Attack ? Math.Clamp(area.Height / 6F, 9F, 26F) : Math.Clamp(area.Height / 5.5F, 8F, 20F)), FontStyle.Bold);
            }

            public void Refresh(GameScene game)
            {
                if (Kind == PhoneButtonKind.Actions) _alert = PhoneActionsDialog.News(game);
                if (Named) (_file, _image) = Kind switch
                {
                    PhoneButtonKind.Actions => (LibraryFile.GameInter, 117),
                    PhoneButtonKind.Chat => (LibraryFile.StoreItem, 1712),
                    PhoneButtonKind.PickUp => (LibraryFile.StoreItem, 124),
                    _ => (LibraryFile.GameInter, 92),
                };
                if (Kind is PhoneButtonKind.Attack or PhoneButtonKind.PickUp or PhoneButtonKind.Chat or PhoneButtonKind.Stick or PhoneButtonKind.Actions) return;
                string text = "";
                int image = Named ? _image : -1;
                bool dim = false;
                switch (Kind)
                {
                    case PhoneButtonKind.SkillSet: text = Assist.Text("技能", "Set ") + game.MagicBarBox.SpellSet; break;
                    case PhoneButtonKind.Skill:
                        _file = LibraryFile.MagicIcon;
                        if (game.MagicForKey(KeyOf(Index)) is not ClientUserMagic magic) { text = (Index + 1).ToString(); dim = true; break; }
                        image = magic.Info.Icon;
                        TimeSpan wait = magic.NextCast - CEnvir.Now;
                        if (wait > TimeSpan.Zero) { text = $"{Math.Ceiling(wait.TotalSeconds)}"; dim = true; }
                        break;
                    case PhoneButtonKind.Belt:
                        _file = LibraryFile.StoreItem;
                        if (Index >= game.BeltBox.Grid.Grid.Length) break;
                        text = "+";
                        ClientUserItem item = game.BeltBox.Grid.Grid[Index].Item;
                        if (item == null) break;
                        image = item.Info.Image;
                        text = item.Count > 1 || item.Count == 0 ? item.Count.ToString() : "";
                        dim = item.Count == 0;
                        break;
                }
                _image = image; _dim = dim;
                if (Kind == PhoneButtonKind.Belt) // the count at the foot of the picture
                {
                    var foot = new Point(0, image < 0 ? 0 : Size.Height * 3 / 10);
                    if (_text.Location != foot) _text.Location = foot;
                }
                if (_text.Text != text) _text.Text = text;
            }

            protected override void DrawControl()
            {
                base.DrawControl();
                var all = (PhoneButtons)Parent;
                RectangleF area = DisplayArea;
                if (Kind == PhoneButtonKind.Stick)
                {
                    bool held = all._stickFinger != null;
                    PhoneArt.Circle(area, Color.FromArgb(held ? 120 : 80, 10, 10, 12), Color.FromArgb(held ? 230 : 140, 200, 170, 110));
                    float radius = area.Width / 2, knob = radius * 0.42F, x = 0, y = 0;
                    if (held)
                    {
                        x = all._stickAt.X - area.X - radius; y = all._stickAt.Y - area.Y - radius;
                        float far = (float)Math.Sqrt(x * x + y * y), most = radius - knob * 0.6F;
                        if (far > most) { x *= most / far; y *= most / far; }
                    }
                    PhoneArt.Circle(new RectangleF(area.X + radius + x - knob, area.Y + radius + y - knob, knob * 2, knob * 2),
                        Color.FromArgb(held ? 210 : 130, 150, 120, 70), Color.FromArgb(held ? 255 : 170, 240, 215, 150));
                    return;
                }
                bool lit = CEnvir.Now < PressedAt.AddMilliseconds(150); // a short white edge shows the press was taken
                PhoneArt.Circle(area, Kind == PhoneButtonKind.Attack ? Color.FromArgb(170, 95, 25, 15) : Color.FromArgb(140, 15, 15, 20),
                    lit ? Color.White : Color.FromArgb(230, 200, 165, 100));
                Color tint = _dim ? Color.FromArgb(255, 110, 110, 110) : Color.White;
                bool bar = _file == LibraryFile.GameInter; // the main bar's own icons, without their square frame
                if (_alert) PhoneArt.Fit(LibraryFile.GameInter, PhoneArt.NewSign, new RectangleF(area.Right - area.Width * 0.36F, area.Y, area.Width * 0.32F, area.Height * 0.32F), Color.White);
                if (_file != LibraryFile.MagicIcon)
                {
                    PhoneArt.Fit(_file, _image, new RectangleF(area.X + area.Width * 0.17F, area.Y + area.Height * (Named ? 0.09F : 0.15F), area.Width * 0.66F, area.Height * 0.66F), tint, bar ? 0.16F : 0F);
                    return;
                }
                // Without its own square frame.
                if (!PhoneArt.Picture(_file, _image, new RectangleF(1 / 12F, 1 / 12F, 10 / 12F, 10 / 12F), RectangleF.Inflate(area, -area.Width * 0.035F, -area.Height * 0.035F), tint)) return;
                PhoneArt.Circle(area, Color.Empty, lit ? Color.White : Color.FromArgb(230, 200, 165, 100));
            }
        }
    }
}
