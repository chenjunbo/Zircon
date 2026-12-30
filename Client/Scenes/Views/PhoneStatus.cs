using Client.Controls;
using Client.Envir;
using Client.Models;
using Library;
using System;
using System.Drawing;

namespace Client.Scenes.Views
{
    /// <summary>
    /// Phase 10: who the player is, in the phone's upper left corner as phone games have it (the bottom bar is not shown there):
    /// a round portrait with the level on it, beside it the health and mana bars, focus when there is any, the experience and
    /// the attack mode. A tap opens the character's window.
    /// </summary>
    public sealed class PhoneStatus : DXControl
    {
        private readonly DXLabel _level, _health, _mana, _mode;
        private Size _laidOut;
        private int _edge = -1;
        private Places _places;

        /// <summary>Where the parts go, from the control's corner.</summary>
        public readonly record struct Places(Size Size, Rectangle Face, Rectangle Level, Rectangle Health, Rectangle Mana, Rectangle Focus, Rectangle Experience, Rectangle Mode);

        /// <param name="ui">The screen in interface units.</param>
        public static Places Layout(Size ui)
        {
            float unit = Math.Clamp(ui.Height, 480, 1600) / 768F;
            int U(float n) => (int)Math.Round(n * unit);
            int face = U(92), badge = U(36), bar = U(24), wide = U(218), x = face - U(4);
            Rectangle Row(int y, int height) => new(x, y, wide, height);
            return new Places(new Size(x + wide + 2, face + U(8)), new Rectangle(0, 0, face, face), new Rectangle((face - badge) / 2, face - badge + U(8), badge, badge),
                Row(U(6), bar), Row(U(34), bar), Row(U(62), U(7)), Row(U(72), U(7)), Row(U(80), U(20)));
        }

        /// <summary>The portrait's place in ProgUse: man and woman of each class.</summary>
        public static int Portrait(MirClass job, MirGender gender) => 650 + job switch { MirClass.Wizard => 2, MirClass.Taoist => 4, MirClass.Assassin => 6, _ => 0 } + (gender == MirGender.Female ? 1 : 0);

        public PhoneStatus()
        {
            Sort = false; // it stays under every window
            DXLabel Words() => new()
            {
                Parent = this, IsControl = false, AutoSize = false, Outline = true, OutlineColour = Color.Black, ForeColour = Color.White,
                DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter,
            };
            _level = Words(); _health = Words(); _mana = Words(); _mode = Words();
            _level.ForeColour = Color.FromArgb(255, 235, 170);
            _mode.DrawFormat = TextFormatFlags.Left | TextFormatFlags.VerticalCenter;
            MouseClick += (o, e) =>
            {
                if (GameScene.Game?.User == null) return;
                GameScene.Game.CharacterBox.Visible = !GameScene.Game.CharacterBox.Visible;
            };
        }

        /// <param name="edge">How much of the left edge a notch takes.</param>
        public void Arrange(Size ui, int edge = 0)
        {
            if (_laidOut == ui && _edge == edge) return;
            _laidOut = ui; _edge = edge;
            _places = Layout(ui);
            Location = new Point(edge + 6, 6);
            Size = _places.Size;
            void Put(DXLabel label, Rectangle area, float size)
            {
                label.Location = area.Location;
                label.Size = area.Size;
                label.Font = new Font(Config.FontName, CEnvir.FontSize(Math.Clamp(size, 8F, 20F)), FontStyle.Bold);
            }
            Put(_level, _places.Level, _places.Level.Height / 2.6F);
            Put(_health, _places.Health, _places.Health.Height / 2.1F);
            Put(_mana, _places.Mana, _places.Mana.Height / 2.1F);
            Put(_mode, _places.Mode, _places.Mode.Height / 2F);
        }

        public override void Process()
        {
            base.Process();
            GameScene game = GameScene.Game;
            if (game?.User is not { } user || user.Stats == null) return;
            Size ui = game.UISize;
            Arrange(ui, (int)(ui.Width * Math.Clamp(Client.Platform.PlatformServices.LeftEdge?.Invoke() ?? 0F, 0F, 0.15F)));
            void Say(DXLabel label, string text) { if (label.Text != text) label.Text = text; }
            Say(_level, user.Level.ToString());
            Say(_health, $"{Math.Max(0, user.CurrentHP)}/{user.Stats[Stat.Health]}");
            Say(_mana, $"{Math.Max(0, user.CurrentMP)}/{user.Stats[Stat.Mana]}");
            decimal most = user.MaxExperience;
            Say(_mode, GameText.EnumText(user.AttackMode) + (most > 0 ? $"  {Assist.Text("经验", "Exp")} {user.Experience / most:0.0%}" : ""));
        }

        protected override void DrawControl()
        {
            base.DrawControl();
            if (GameScene.Game?.User is not { } user || user.Stats == null) return;
            Draw(Portrait(user.Class, user.Gender), Part(user.CurrentHP, user.Stats[Stat.Health]), Part(user.CurrentMP, user.Stats[Stat.Mana]),
                user.Stats[Stat.Focus] > 0 ? Part(user.CurrentFP, user.Stats[Stat.Focus]) : null, user.MaxExperience > 0 ? (float)Math.Min(1M, user.Experience / user.MaxExperience) : 1F);
        }

        private static float Part(int now, int most) => most <= 0 ? 0F : Math.Clamp(now / (float)most, 0F, 1F);

        private void Draw(int portrait, float health, float mana, float? focus, float experience)
        {
            RectangleF At(Rectangle area) => new(DisplayArea.X + area.X, DisplayArea.Y + area.Y, area.Width, area.Height);
            void Bar(Rectangle place, Color colour, float part)
            {
                RectangleF area = At(place), inside = RectangleF.Inflate(area, -1.5F, -1.5F);
                PhoneArt.Bar(area, PhoneArt.Gold);
                PhoneArt.Bar(inside, Color.FromArgb(255, 22, 16, 14));
                PhoneArt.Bar(inside, colour, part);
                if (place.Height > 12) PhoneArt.Bar(new RectangleF(inside.X + 3, inside.Y + 1.5F, inside.Width - 6, inside.Height * 0.36F), Color.FromArgb(46, 255, 255, 255), part);
            }
            Bar(_places.Health, health < 0.3F ? Color.FromArgb(255, 235, 45, 30) : Color.FromArgb(255, 185, 28, 24), health);
            Bar(_places.Mana, Color.FromArgb(255, 32, 88, 200), mana);
            if (focus is float power) Bar(_places.Focus, Color.FromArgb(255, 170, 90, 210), power);
            Bar(_places.Experience, Color.FromArgb(255, 235, 165, 45), experience);

            RectangleF face = At(_places.Face), picture = RectangleF.Inflate(face, -face.Width * 0.04F, -face.Width * 0.04F);
            PhoneArt.Circle(face, Color.FromArgb(255, 25, 20, 18), Color.Empty);
            // 84 wide and 94 high with a dark rim; the head is in the upper part.
            PhoneArt.Picture(LibraryFile.ProgUse, portrait, new RectangleF(0.03F, 0.03F, 0.94F, 0.84F), picture, Color.White);
            PhoneArt.Circle(face, Color.Empty, Color.FromArgb(255, 214, 178, 105));
            PhoneArt.Circle(At(_places.Level), Color.FromArgb(255, 70, 24, 16), Color.FromArgb(255, 214, 178, 105));
        }
    }
}
