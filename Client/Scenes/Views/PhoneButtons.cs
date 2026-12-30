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
        private long? _stickFinger;
        private Point _stickAt;
        private DateTime _stickUsed;
        private RenderTexture _disc, _ring;
        private int _renderer;

        public PhoneButtons()
        {
            IsControl = false; // never the mouse's
            foreach ((PhoneButtonKind kind, int index, Rectangle _) in Layout(new Size(1024, 768), 768))
                _buttons.Add(new Button(kind, index) { Parent = this });
        }

        /// <summary>
        /// Where each button goes on a screen of <paramref name="ui"/>, above <paramref name="bottom"/> (the main bar's top): the
        /// joystick in the left corner, the attack button in the right one with three spells in the arc next to it and five in the
        /// outer one, to their left the belt and over it pick up / spell set / chat. Each area is the square around a circle.
        /// </summary>
        /// <param name="edge">How much of the right edge a notch takes.</param>
        public static List<(PhoneButtonKind Kind, int Index, Rectangle Area)> Layout(Size ui, int bottom, int edge = 0)
        {
            float unit = Math.Clamp(ui.Height, 480, 1600) / 768F;
            // 7 mm across and more on a 6-inch phone (its glass is about 68 mm high), which a thumb hits without looking.
            int big = (int)(62 * unit), skill = (int)(41 * unit), stick = (int)(92 * unit), gap = Math.Max(4, (int)(9 * unit));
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
            int small = Math.Clamp(((cx - outer - skill - gap - ui.Width / 3 - 1) / 4 - gap) / 2, (int)(27 * unit), (int)(40 * unit));
            int left = cx - outer - skill - gap - small, step = small * 2 + gap, second = bottom - gap - small - step;
            list.Add((PhoneButtonKind.PickUp, 0, Circle(left, second, small)));
            list.Add((PhoneButtonKind.SkillSet, 0, Circle(left - step, second, small)));
            list.Add((PhoneButtonKind.Chat, 0, Circle(left - step * 2, second, small)));
            list.Add((PhoneButtonKind.Actions, 0, Circle(left - step * 3, second, small)));
            for (int i = 0; i < BeltSlots; i++) list.Add((PhoneButtonKind.Belt, i, Circle(left - (BeltSlots - 1 - i) * step, bottom - gap - small, small)));
            list.Add((PhoneButtonKind.Stick, 0, Circle(gap * 3 + stick, bottom - gap * 2 - stick, stick)));
            return list;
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
            int bottom = game.MainPanel == null ? ui.Height : Math.Max(ui.Height / 2, ui.Height - game.MainPanel.VisualBounds.Height);
            float notch = Client.Platform.PlatformServices.RightEdge?.Invoke() ?? 0F;
            Arrange(ui, bottom, (int)(ui.Width * Math.Clamp(notch, 0F, 0.15F)));
            foreach (Button button in _buttons) button.Refresh(game);
            // The belt's own window (items are put on the belt there) stands beside the buttons: over them it would take their fingers. Nor on the bar with its icons.
            if (game.BeltBox is { IsVisible: true, IsClassic: false, IsMoving: false } belt)
                belt.Location = Beside(new Rectangle(belt.Location.X, Math.Max(0, Math.Min(belt.Location.Y, game.MainPanel.Location.Y - belt.Size.Height)), belt.Size.Width, belt.Size.Height), _buttons.Where(b => b.Kind != PhoneButtonKind.Stick).Select(b => b.DisplayArea).ToList());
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
                if (beside > radius * (kind == PhoneButtonKind.Attack ? 0.15 : 0.3) || beside >= nearest) continue;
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

        /// <summary>The finger that pressed a button left the screen (null: all of them).</summary>
        public void Release(long? finger)
        {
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
            if (!IsVisible || game?.User == null || game.Observer) return false;
            int picked = Pick(_buttons.Select(b => (b.Kind, b.DisplayArea)).ToList(), at);
            if (picked < 0) return false;
            Button button = _buttons[picked];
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
                    if (button.Index < game.BeltBox.Grid.Grid.Length) game.BeltBox.Grid.Grid[button.Index].UseItem();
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

        /// <summary>A filled circle with an edge.</summary>
        private void Circle(RectangleF area, Color fill, Color edge)
        {
            const int size = 256;
            if (_renderer != RenderingPipelineManager.Generation) _disc = _ring = default; // they went with the renderer they were made in
            _renderer = RenderingPipelineManager.Generation;
            if (!_disc.IsValid) _disc = Round(size, 0F);
            if (!_ring.IsValid) _ring = Round(size, 0.92F);
            var source = new Rectangle(0, 0, size, size);
            if (fill.A > 0) RenderingPipelineManager.DrawTexture(_disc, source, area, fill);
            if (edge.A > 0) RenderingPipelineManager.DrawTexture(_ring, source, area, edge);
        }

        /// <summary>A white circle, or from <paramref name="hole"/> of its radius on a ring, with soft edges.</summary>
        private static unsafe RenderTexture Round(int size, float hole)
        {
            RenderTexture texture = RenderingPipelineManager.CreateTexture(new Size(size, size), RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);
            using TextureLock pixels = RenderingPipelineManager.LockTexture(texture, TextureLockMode.Discard);
            float radius = size / 2F;
            for (int y = 0; y < size; y++)
            {
                uint* row = (uint*)((byte*)pixels.DataPointer + y * pixels.Pitch);
                for (int x = 0; x < size; x++)
                {
                    float far = (float)Math.Sqrt((x + 0.5F - radius) * (x + 0.5F - radius) + (y + 0.5F - radius) * (y + 0.5F - radius));
                    float solid = Math.Clamp((radius - far) / 2F, 0F, 1F);
                    if (hole > 0) solid *= Math.Clamp((far - radius * hole) / 2F, 0F, 1F);
                    row[x] = (uint)(solid * 255F + 0.5F) << 24 | 0xFFFFFF;
                }
            }
            return texture;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            if (_renderer == RenderingPipelineManager.Generation)
            {
                if (_disc.IsValid) RenderingPipelineManager.ReleaseTexture(_disc);
                if (_ring.IsValid) RenderingPipelineManager.ReleaseTexture(_ring);
            }
            _disc = _ring = default;
        }

        private sealed class Button : DXControl
        {
            public readonly PhoneButtonKind Kind;
            public readonly int Index;
            public DateTime PressedAt;
            private readonly DXLabel _text;
            private LibraryFile _file;
            private int _image = -1;
            private bool _dim;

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
                _text.Font = new Font(Config.FontName, CEnvir.FontSize(Kind == PhoneButtonKind.Attack ? Math.Clamp(area.Height / 6F, 9F, 26F) : Math.Clamp(area.Height / 5.5F, 8F, 20F)), FontStyle.Bold);
            }

            public void Refresh(GameScene game)
            {
                if (Kind is PhoneButtonKind.Attack or PhoneButtonKind.PickUp or PhoneButtonKind.Chat or PhoneButtonKind.Stick or PhoneButtonKind.Actions) return;
                string text = "";
                int image = -1;
                bool dim = false;
                switch (Kind)
                {
                    case PhoneButtonKind.SkillSet: text = Assist.Text("技", "S") + game.MagicBarBox.SpellSet; break;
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
                        ClientUserItem item = game.BeltBox.Grid.Grid[Index].Item;
                        if (item == null) break;
                        image = item.Info.Image;
                        text = item.Count > 1 || item.Count == 0 ? item.Count.ToString() : "";
                        dim = item.Count == 0;
                        break;
                }
                _image = image; _dim = dim;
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
                    all.Circle(area, Color.FromArgb(held ? 120 : 80, 10, 10, 12), Color.FromArgb(held ? 230 : 140, 200, 170, 110));
                    float radius = area.Width / 2, knob = radius * 0.42F, x = 0, y = 0;
                    if (held)
                    {
                        x = all._stickAt.X - area.X - radius; y = all._stickAt.Y - area.Y - radius;
                        float far = (float)Math.Sqrt(x * x + y * y), most = radius - knob * 0.6F;
                        if (far > most) { x *= most / far; y *= most / far; }
                    }
                    all.Circle(new RectangleF(area.X + radius + x - knob, area.Y + radius + y - knob, knob * 2, knob * 2),
                        Color.FromArgb(held ? 210 : 130, 150, 120, 70), Color.FromArgb(held ? 255 : 170, 240, 215, 150));
                    return;
                }
                bool lit = CEnvir.Now < PressedAt.AddMilliseconds(150); // a short white edge shows the press was taken
                all.Circle(area, Kind == PhoneButtonKind.Attack ? Color.FromArgb(170, 95, 25, 15) : Color.FromArgb(140, 15, 15, 20),
                    lit ? Color.White : Color.FromArgb(230, 200, 165, 100));
                if (_image < 0 || !CEnvir.LibraryList.TryGetValue(_file, out MirLibrary library)) return;
                if (!library.TryGetTexture(_image, ImageType.Image, out MirImage image, out RenderTexture texture, out Rectangle? source) || image.Width <= 0 || image.Height <= 0) return;
                // The picture is cut round: one strip for each of its lines, without its own square frame. The gold edge hides the steps.
                Rectangle whole = source ?? new Rectangle(0, 0, image.Width, image.Height);
                bool framed = _file == LibraryFile.MagicIcon;
                int cut = framed ? Math.Max(1, whole.Width / 12) : 0;
                Color tint = _dim ? Color.FromArgb(255, 110, 110, 110) : Color.White;
                if (!framed)
                {
                    float fit = Math.Min(area.Width * 0.68F / image.Width, area.Height * 0.68F / image.Height);
                    RenderingPipelineManager.DrawTexture(texture, whole, new RectangleF(area.X + (area.Width - image.Width * fit) / 2, area.Y + (area.Height - image.Height * fit) / 2, image.Width * fit, image.Height * fit), tint);
                    return;
                }
                float inside = area.Width / 2 * 0.93F, midX = area.X + area.Width / 2, midY = area.Y + area.Height / 2;
                int wide = whole.Width - cut * 2, high = whole.Height - cut * 2;
                for (int line = 0; line < high; line++)
                {
                    float up = (line + 0.5F) / high * 2 - 1;
                    int half = (int)Math.Round(Math.Sqrt(1 - up * up) * wide / 2);
                    if (half < 1) continue;
                    int from = Math.Max(0, wide / 2 - half), width = Math.Min(wide - from, half * 2);
                    RenderingPipelineManager.DrawTexture(texture, new Rectangle(whole.X + cut + from, whole.Y + cut + line, width, 1),
                        new RectangleF(midX + ((float)from / wide * 2 - 1) * inside, midY + ((float)line / high * 2 - 1) * inside, (float)width / wide * 2 * inside, 2 * inside / high), tint);
                }
                all.Circle(area, Color.Empty, lit ? Color.White : Color.FromArgb(230, 200, 165, 100));
            }
        }
    }
}
