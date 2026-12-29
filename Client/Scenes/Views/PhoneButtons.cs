using Client.Controls;
using Client.Envir;
using Client.Models;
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
    public enum PhoneButtonKind { Attack, PickUp, Skill, SkillSet, Belt }

    /// <summary>
    /// Phase 10: the round-the-thumb buttons of a phone: attack, pick up, the current set's first eight spells and the first four
    /// belt slots. Fingers reach them directly (<see cref="Press"/>), not as the mouse, so one thumb keeps running while the
    /// other casts. They lie under every window.
    /// </summary>
    public sealed class PhoneButtons : DXControl
    {
        public const int Skills = 8, BeltSlots = 4;

        private readonly List<Button> _buttons = new();
        private Size _laidOut;
        private int _bottom, _edge;

        public PhoneButtons()
        {
            IsControl = false; // never the mouse's
            foreach ((PhoneButtonKind kind, int index, Rectangle _) in Layout(new Size(1024, 768), 768))
                _buttons.Add(new Button(kind, index) { Parent = this });
        }

        /// <summary>
        /// Where each button goes on a screen of <paramref name="ui"/>, above <paramref name="bottom"/> (the main bar's top): the
        /// attack button in the corner, spells around it, the belt on top. A button is a tenth of the screen's height.
        /// </summary>
        /// <param name="edge">How much of the right edge a notch takes.</param>
        public static List<(PhoneButtonKind Kind, int Index, Rectangle Area)> Layout(Size ui, int bottom, int edge = 0)
        {
            int side = Math.Clamp(ui.Height / 10, 44, 160), gap = Math.Max(4, side / 8), step = side + gap;
            var list = new List<(PhoneButtonKind, int, Rectangle)>();
            // Column 0 is the right edge, row 0 the lowest.
            Rectangle Cell(int column, int row) => new(ui.Width - edge - gap - side - column * step, bottom - gap - side - row * step, side, side);
            Rectangle corner = Cell(1, 1);
            list.Add((PhoneButtonKind.Attack, 0, new Rectangle(corner.X, corner.Y, side * 2 + gap, side * 2 + gap)));
            for (int i = 0; i < 3; i++) list.Add((PhoneButtonKind.Skill, i, Cell(2 + i, 0)));
            for (int i = 0; i < 3; i++) list.Add((PhoneButtonKind.Skill, 3 + i, Cell(2 + i, 1)));
            list.Add((PhoneButtonKind.PickUp, 0, Cell(0, 2)));
            list.Add((PhoneButtonKind.SkillSet, 0, Cell(1, 2)));
            for (int i = 0; i < 2; i++) list.Add((PhoneButtonKind.Skill, 6 + i, Cell(2 + i, 2)));
            for (int i = 0; i < BeltSlots; i++) list.Add((PhoneButtonKind.Belt, i, Cell(BeltSlots - 1 - i, 3)));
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
        }

        /// <summary>A window over the buttons takes the finger: the bag, the shops and others are pictures, not all are DXWindows.</summary>
        public static bool Covered(DXControl scene, DXControl buttons, Point at) =>
            scene.Controls.Any(c => c != buttons && c is not MapControl && c.IsMouseOver(at));

        /// <summary>A finger came down at <paramref name="at"/> (interface coordinates): true when it was a button's.</summary>
        public bool Press(Point at)
        {
            GameScene game = GameScene.Game;
            if (!IsVisible || game?.User == null || game.Observer) return false;
            Button button = _buttons.FirstOrDefault(b => b.DisplayArea.Contains(at));
            if (button == null) return false;
            if (Covered(game, this, at) || MessageBoxList.Any(b => b.IsVisible)) return false;

            button.PressedAt = CEnvir.Now;
            switch (button.Kind)
            {
                case PhoneButtonKind.Attack:
                    if (Nearest(game, Globals.MagicRange) is MapObject near) MapObject.TargetObject = MapObject.MagicObject = near;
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
                    if (game.MagicForKey(key) is ClientUserMagic magic) game.CastMagic(magic, Target(game, magic));
                    break;
            }
            return true;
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
                DrawTexture = true;
                BackColour = Color.FromArgb(20, 20, 20);
                Border = true;
                BorderColour = Constants.PrimaryColour;
                Opacity = 0.55F;
                _text = new DXLabel
                {
                    Parent = this, IsControl = false, AutoSize = false, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White,
                    DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter,
                    Text = kind switch
                    {
                        PhoneButtonKind.Attack => Assist.Text("攻击", "Attack"),
                        PhoneButtonKind.PickUp => Assist.Text("拾取", "Pick up"),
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
                _text.Font = new Font(Config.FontName, CEnvir.FontSize(Math.Clamp(area.Height / 6F, 9F, 24F)), FontStyle.Bold);
            }

            public void Refresh(GameScene game)
            {
                if (Kind is PhoneButtonKind.Attack or PhoneButtonKind.PickUp) { Light(); return; }
                string text = "";
                int image = -1;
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
                        ClientUserItem item = game.BeltBox.Grid.Grid[Index].Item;
                        if (item == null) break;
                        image = item.Info.Image;
                        text = item.Count > 1 || item.Count == 0 ? item.Count.ToString() : "";
                        dim = item.Count == 0;
                        break;
                }
                _image = image; _dim = dim;
                if (_text.Text != text) _text.Text = text;
                Light();
            }

            /// <summary>A short white edge shows the press was taken.</summary>
            private void Light()
            {
                Color border = CEnvir.Now < PressedAt.AddMilliseconds(150) ? Color.White : Constants.PrimaryColour;
                if (BorderColour != border) BorderColour = border;
            }

            protected override void DrawControl()
            {
                base.DrawControl();
                if (_image < 0 || !CEnvir.LibraryList.TryGetValue(_file, out MirLibrary library)) return;
                if (!library.TryGetTexture(_image, ImageType.Image, out MirImage image, out RenderTexture texture, out Rectangle? source) || image.Width <= 0 || image.Height <= 0) return;
                float scale = Math.Min((DisplayArea.Width - 6F) / image.Width, (DisplayArea.Height - 6F) / image.Height);
                var place = new RectangleF(DisplayArea.X + (DisplayArea.Width - image.Width * scale) / 2, DisplayArea.Y + (DisplayArea.Height - image.Height * scale) / 2,
                    image.Width * scale, image.Height * scale);
                RenderingPipelineManager.DrawTexture(texture, source ?? new Rectangle(0, 0, image.Width, image.Height), place, _dim ? Color.Gray : Color.White);
            }
        }
    }
}
