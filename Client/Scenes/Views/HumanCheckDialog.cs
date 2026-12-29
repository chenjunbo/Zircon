using Client.Controls;
using Client.Envir;
using Client.UserModels;
using Library;
using Shared.Rendering;
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

namespace Client.Scenes.Views
{
    /// <summary>
    /// P9-17: the server's picture of five digits to type in: before an account is made, or in the game. In the game it stays
    /// until it is answered, does not take the keyboard by itself (a fight may be going on) and can be moved aside.
    /// </summary>
    public sealed class HumanCheckDialog : DXWindow
    {
        public static HumanCheckDialog Current { get; private set; }

        private readonly DigitPicture Picture;
        private readonly DXLabel Hint, TimeLabel;
        private readonly DXTextBox AnswerBox;
        private readonly DXButton ConfirmButton, OtherButton;
        private bool _registering;
        private DateTime _until;
        private int _number;
        private bool _sent;

        public override WindowType Type => WindowType.None;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        /// <summary>What the server says: a picture to answer, or how it ended.</summary>
        public static void Handle(S.ZZZZZZZZHumanCheck p)
        {
            HumanCheckDialog open = Current is { IsDisposed: false } ? Current : null;
            if (p.State == S.HumanCheckState.Ask)
            {
                if (open == null || open.Parent != ActiveScene) { open?.Dispose(); open = new HumanCheckDialog(p.Registering); }
                open.Show(p);
                return;
            }

            open?.Dispose();
            if (p.State != S.HumanCheckState.Failed || !p.Registering) return; // failed in the game: the server closes the connection
            if (ActiveScene is LoginScene login) login.AccountBox.CreateAttempted = false;
            DXMessageBox.Show(Assist.Text("验证没有通过，账号没有注册。可以再试一次。", "The check was not passed and no account was made. You can try again."), Caption);
        }

        private static string Caption => Assist.Text("真人验证", "Are you a person?");

        public HumanCheckDialog(bool registering)
        {
            Current = this;
            _registering = registering;
            HasFooter = true;
            DropShadow = true;
            Movable = true;
            TitleLabel.Text = Caption;
            Parent = ActiveScene;
            SetClientSize(new Size(340, 200));
            CloseButton.Visible = registering;
            CloseButton.MouseClick += (o, e) => GiveUp();

            Point at = ClientArea.Location;
            Hint = new DXLabel
            {
                Parent = this, AutoSize = false, Location = at, Size = new Size(340, 34), IsControl = false,
                DrawFormat = TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter,
            };
            Picture = new DigitPicture { Parent = this, Location = new Point(at.X + 10, at.Y + 38), Size = new Size(320, 112), Border = true, BorderColour = Constants.PrimaryColour, IsControl = false };
            AnswerBox = new DXTextBox { Parent = this, Location = new Point(at.X + 10, at.Y + 164), Size = new Size(150, 20), MaxLength = 10 };
            AnswerBox.InputKeyPress += (o, e) =>
            {
                if (e.KeyChar != (char)Keys.Enter) return;
                e.Handled = true;
                Send();
            };
            TimeLabel = new DXLabel { Parent = this, Location = new Point(at.X + 172, at.Y + 166), IsControl = false };

            ConfirmButton = new DXButton { Parent = this, Location = new Point(Size.Width / 2 - 110, Size.Height - 43), Size = new Size(100, DefaultHeight), LabelStyle = ButtonLabelStyle.Gold, Label = { Text = CEnvir.Language.CommonControlConfirm } };
            ConfirmButton.MouseClick += (o, e) => Send();
            OtherButton = new DXButton { Parent = this, Location = new Point(Size.Width / 2 + 10, Size.Height - 43), Size = new Size(100, DefaultHeight), LabelStyle = ButtonLabelStyle.Gold, Label = { Text = Assist.Text("看不清，换一张", "Another picture") } };
            OtherButton.MouseClick += (o, e) => Send("");
            Location = new Point((SceneLayoutSize.Width - Size.Width) / 2, registering ? (SceneLayoutSize.Height - Size.Height) / 2 : 60);
        }

        private void Show(S.ZZZZZZZZHumanCheck p)
        {
            Picture.Set(p.Picture, p.Width, p.Height);
            _number = p.Number;
            _sent = false;
            ConfirmButton.Enabled = true;
            OtherButton.Enabled = p.PicturesLeft > 0;
            _until = CEnvir.Now.AddSeconds(p.Seconds);
            Hint.Text = (_registering ? Assist.Text("请输入图里的 5 个数字，然后完成注册。", "Type the 5 digits in the picture to finish registering.")
                : Assist.Text("请输入图里的 5 个数字，否则会离开游戏。", "Type the 5 digits in the picture, or you will leave the game."))
                + Assist.Text($"还可以试 {p.TriesLeft} 次", $" Tries left: {p.TriesLeft}");
            AnswerBox.TextBox.Text = string.Empty;
            Visible = true;
            BringToFront();
            if (_registering) AnswerBox.SetFocus();
        }

        private void Send()
        {
            string text = AnswerBox.TextBox.Text.Trim();
            if (text.Length > 0) Send(text);
        }

        /// <summary>One answer to each picture: pressing twice must not use up two tries.</summary>
        private void Send(string text)
        {
            if (_sent) return;
            _sent = true;
            ConfirmButton.Enabled = OtherButton.Enabled = false;
            CEnvir.Enqueue(new C.ZZZZZZZZHumanAnswer { Number = _number, Answer = text });
        }

        /// <summary>The window was closed (only when registering): the registration does not go on.</summary>
        private void GiveUp()
        {
            if (!_registering) { Visible = true; return; }
            CEnvir.Enqueue(new C.ZZZZZZZZHumanAnswer { Cancel = true });
            if (ActiveScene is LoginScene login) login.AccountBox.CreateAttempted = false;
            Dispose();
        }

        public override void Process()
        {
            base.Process();
            if (TimeLabel == null || IsDisposed) return;
            int left = Math.Max(0, (int)(_until - CEnvir.Now).TotalSeconds);
            TimeLabel.Text = Assist.Text($"剩余 {left} 秒", $"{left} seconds left");
            TimeLabel.ForeColour = left < 30 ? Color.Red : Color.White;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && Current == this) Current = null;
        }

        /// <summary>A picture that came as brightness values, drawn as large as the control.</summary>
        private sealed class DigitPicture : DXControl
        {
            private byte[] _points;
            private int _width, _height;

            public DigitPicture() { DrawTexture = true; }

            public void Set(byte[] points, int width, int height)
            {
                bool good = points != null && width is > 1 and <= 1024 && height is > 1 and <= 1024 && points.Length == width * height;
                (_points, _width, _height) = good ? (points, width, height) : (null, 0, 0);
                TextureValid = false;
            }

            protected override void CreateTexture()
            {
                if (_points == null || Size.Width <= 0 || Size.Height <= 0) return;
                if (!ControlTexture.IsValid || TextureSize != Size)
                {
                    DisposeTexture();
                    TextureSize = Size;
                    ControlTexture = RenderingPipelineManager.CreateTexture(TextureSize, RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);
                    RenderingPipelineManager.RegisterControlCache(this);
                }
                using (TextureLock locked = RenderingPipelineManager.LockTexture(ControlTexture, TextureLockMode.Discard))
                {
                    var row = new int[TextureSize.Width];
                    for (int y = 0; y < TextureSize.Height; y++)
                    {
                        float v = Math.Clamp((y + .5F) * _height / TextureSize.Height - .5F, 0, _height - 1);
                        int y0 = Math.Min((int)v, _height - 2);
                        for (int x = 0; x < row.Length; x++)
                        {
                            float u = Math.Clamp((x + .5F) * _width / row.Length - .5F, 0, _width - 1);
                            int x0 = Math.Min((int)u, _width - 2), at = y0 * _width + x0;
                            float fx = u - x0, fy = v - y0;
                            int g = (int)((_points[at] * (1 - fx) + _points[at + 1] * fx) * (1 - fy) + (_points[at + _width] * (1 - fx) + _points[at + _width + 1] * fx) * fy);
                            row[x] = unchecked((int)0xFF000000) | g << 16 | g << 8 | g;
                        }
                        Marshal.Copy(row, 0, locked.DataPointer + y * locked.Pitch, row.Length);
                    }
                }
                TextureValid = true;
                ExpireTime = CEnvir.Now + Config.CacheDuration;
            }

            public override void DisposeTexture()
            {
                if (ControlTexture.IsValid) RenderingPipelineManager.ReleaseTexture(ControlTexture);
                base.DisposeTexture();
            }
        }
    }
}
