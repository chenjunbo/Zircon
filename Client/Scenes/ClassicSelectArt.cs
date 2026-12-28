using Client.Controls;
using Client.Envir;
using Library;
using Shared.Rendering;
using System;
using System.Drawing;

namespace Client.Scenes
{
    /// <summary>
    /// P7: 1.45's characters on its select and create screens (Interface1c 200-1700 of the 1.45 client). Each of the five
    /// characters 1.45 draws there has four small animations in the cave (standing; stepping forward when chosen; ready while
    /// chosen; stepping back) and one large one in the temple, each with its shadow (and some with a glow) under the same
    /// numbers further on. The female taoist has a single standing picture and no large one.
    /// </summary>
    public static class ClassicSelectArt
    {
        public readonly struct Anim
        {
            public readonly int Start, Count, Shadow, Glow;
            public Anim(int start, int count, int shadow, int glow = -1) { Start = start; Count = count; Shadow = shadow; Glow = glow; }
            public bool IsEmpty => Count == 0;
        }

        public sealed class Set
        {
            public Anim Idle, Step, Ready, Back, Large;
        }

        /// <summary>The 1.45 pictures of a class and gender, null when 1.45 has none (the assassin).</summary>
        public static Set For(MirClass mirClass, MirGender gender)
        {
            switch (mirClass)
            {
                case MirClass.Warrior when gender == MirGender.Male:
                    return new Set { Idle = new Anim(200, 11, 220), Step = new Anim(260, 20, 280), Ready = new Anim(320, 12, 340), Back = new Anim(380, 8, 400), Large = new Anim(440, 18, 460) };
                case MirClass.Warrior:
                    return new Set { Idle = new Anim(500, 11, 520), Step = new Anim(560, 11, 580, 600), Ready = new Anim(620, 11, 640), Back = new Anim(680, 12, 700), Large = new Anim(740, 16, 760) };
                case MirClass.Wizard when gender == MirGender.Male:
                    return new Set { Idle = new Anim(800, 11, 820, 840), Step = new Anim(860, 12, 880, 900), Ready = new Anim(920, 11, 940), Back = new Anim(980, 11, 1000), Large = new Anim(1040, 15, 1060, 1080) };
                case MirClass.Wizard:
                    return new Set { Idle = new Anim(1100, 11, 1120), Step = new Anim(1160, 18, 1180), Ready = new Anim(1220, 11, 1240, 1260), Back = new Anim(1280, 9, 1300, 1320), Large = new Anim(1340, 17, 1360) };
                case MirClass.Taoist when gender == MirGender.Male:
                    return new Set { Idle = new Anim(1400, 11, 1420), Step = new Anim(1460, 17, 1480), Ready = new Anim(1520, 20, 1540), Back = new Anim(1580, 12, 1600), Large = new Anim(1640, 17, 1660) };
                case MirClass.Taoist:
                    Anim stand = new Anim(1700, 1, -1);
                    return new Set { Idle = stand, Step = stand, Ready = stand, Back = stand };
                default:
                    return null;
            }
        }

        public static bool Available => SelectScene.ClassicAvailable
            && CEnvir.LibraryList.TryGetValue(LibraryFile.Classic145Interface1c, out MirLibrary library) && library.HasImage(200) && library.HasImage(1640);

        /// <summary>The small characters' feet are this far below the point their pictures are placed from, the large ones' further.</summary>
        public const int SmallFeet = 155, LargeFeet = 330, SmallMiddle = 50, LargeMiddle = 55;

        /// <summary>Draws one frame (its shadow first, its glow last and bright) with its feet at <paramref name="feet"/>.</summary>
        public static void Draw(Anim anim, int frame, Point feet, bool large, float scale)
        {
            if (anim.IsEmpty || !CEnvir.LibraryList.TryGetValue(LibraryFile.Classic145Interface1c, out MirLibrary library)) return;
            frame = Math.Clamp(frame, 0, anim.Count - 1);
            float x = feet.X - (large ? LargeMiddle : SmallMiddle) * scale;
            float y = feet.Y - (large ? LargeFeet : SmallFeet) * scale;

            void One(int index, bool glow)
            {
                if (index < 0 || !library.HasImage(index)) return;
                MirImage image = library.GetImage(index);
                if (image == null) return;
                float px = x + image.OffSetX * scale, py = y + image.OffSetY * scale;
                if (!glow)
                {
                    library.Draw(index, px, py, Color.White, false, 1F, ImageType.Image, scale);
                    return;
                }
                bool oldBlend = RenderingPipelineManager.IsBlending();
                float oldRate = RenderingPipelineManager.GetBlendRate();
                RenderingPipelineManager.SetBlend(true, 1F);
                library.Draw(index, px, py, Color.White, false, 1F, ImageType.Image, scale);
                RenderingPipelineManager.SetBlend(oldBlend, oldRate);
            }

            if (anim.Shadow >= 0) One(anim.Shadow + frame, false);
            One(anim.Start + frame, false);
            if (anim.Glow >= 0) One(anim.Glow + frame, true);
        }

        /// <summary>
        /// Where a point of 1.45's 640x480 picture is on a screen the picture is fitted to (as
        /// <see cref="LoginScene.ClassicPictureCrop"/> cuts it), and how much bigger it is drawn.
        /// </summary>
        public static Point OnScreen(Point picture, Rectangle screen, out float scale)
        {
            Rectangle crop = LoginScene.ClassicPictureCrop(new Rectangle(0, 0, 640, 480), screen.Size);
            scale = screen.Width / (float)crop.Width;
            return new Point(screen.X + (int)((picture.X - crop.X) * scale), screen.Y + (int)((picture.Y - crop.Y) * scale));
        }
    }

    /// <summary>
    /// One of the characters standing in 1.45's cave: stands, steps forward when chosen and stays ready, steps back when
    /// another is chosen. Its name and level are written under its feet.
    /// </summary>
    public sealed class ClassicCaveCharacter : DXControl
    {
        private enum Phase { Idle, Step, Ready, Back }

        public static readonly TimeSpan FrameTime = TimeSpan.FromMilliseconds(110);

        public Point Feet;
        public float Scale = 1F;
        public SelectInfo Info;
        private ClassicSelectArt.Set _set;
        private Phase _phase;
        private DateTime _phaseStart;
        private bool _chosen;
        private readonly DXLabel _name;

        public ClassicCaveCharacter()
        {
            Sound = SoundIndex.ButtonA;
            _name = new DXLabel
            {
                Parent = this,
                AutoSize = false,
                ForeColour = Color.FromArgb(230, 210, 160),
                Outline = true,
                OutlineColour = Color.Black,
                DrawFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.Top,
                IsControl = false,
            };
        }

        public void SetCharacter(SelectInfo info)
        {
            if (ReferenceEquals(Info, info)) return;
            Info = info;
            _set = info == null ? null : ClassicSelectArt.For(info.Class, info.Gender);
            IsControl = _set != null;
            _name.Visible = _set != null;
            _phase = Phase.Idle;
            _phaseStart = CEnvir.Now;
            _chosen = false;
            if (info == null) return;
            _name.Text = $"{info.CharacterName}\n{CEnvir.Language.SelectLevelLabel} {info.Level}  {GameText.EnumText(info.Class)}";
            Place();
        }

        public void Place()
        {
            int w = (int)(70 * Scale), h = (int)(110 * Scale);
            Location = new Point(Feet.X - w / 2, Feet.Y - h);
            Size = new Size(w, h + 40);
            _name.Location = new Point(0, h + 2);
            _name.Size = new Size(w, 38);
        }

        public bool Chosen
        {
            get => _chosen;
            set
            {
                if (_chosen == value) return;
                _chosen = value;
                _phase = value ? Phase.Step : Phase.Back;
                _phaseStart = CEnvir.Now;
                _name.ForeColour = value ? Color.Gold : Color.FromArgb(230, 210, 160);
            }
        }

        private ClassicSelectArt.Anim Current => _phase switch
        {
            Phase.Step => _set.Step,
            Phase.Ready => _set.Ready,
            Phase.Back => _set.Back,
            _ => _set.Idle,
        };

        protected override void OnBeforeChildrenDraw()
        {
            base.OnBeforeChildrenDraw();
            if (_set == null) return;

            int frame = (int)((CEnvir.Now - _phaseStart).Ticks / FrameTime.Ticks);
            ClassicSelectArt.Anim anim = Current;
            if (frame >= anim.Count && (_phase == Phase.Step || _phase == Phase.Back))
            {
                // Stepping forward ends ready, stepping back ends standing.
                _phase = _phase == Phase.Step ? Phase.Ready : Phase.Idle;
                _phaseStart = CEnvir.Now;
                frame = 0;
                anim = Current;
            }
            ClassicSelectArt.Draw(anim, frame % anim.Count, new Point(Feet.X - Location.X + DisplayArea.X, Feet.Y - Location.Y + DisplayArea.Y), false, Scale);
        }
    }
}
