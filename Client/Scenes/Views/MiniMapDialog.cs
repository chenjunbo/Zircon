using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace Client.Scenes.Views
{
    public sealed class MiniMapDialog : DXWindow
    {
        #region Properties

        public Rectangle Area;
        private DXImageControl Image;
        public DXControl Panel;

        public DXImageControl TimeOfDayImage;
        public DXButton SizeButton, TransparencyButton, BigMapButton;

        private static readonly Size DefaultMiniMapSize = new Size(200, 200);
        private static readonly Size LargeMiniMapSize = new Size(300, 300);
        private const float TransparentOpacity = 0.5F;
        private bool IsLarge, IsTransparent;

        public Dictionary<object, DXControl> MapInfoObjects = new Dictionary<object, DXControl>();
        public List<AutoPathRouteControl> AutoPathRoutes = new List<AutoPathRouteControl>();

        public static float ScaleX, ScaleY;

        public override void OnOpacityChanged(float oValue, float nValue)
        {
            base.OnOpacityChanged(oValue, nValue);

            foreach (DXControl control in Controls)
                control.Opacity = Opacity;

            foreach (DXControl control in MapInfoObjects.Values)
                control.Opacity = Opacity;

            foreach (AutoPathRouteControl route in AutoPathRoutes)
                route.Opacity = Opacity;

            if (Image != null)
            {
                Image.Opacity = Opacity;
                Image.ImageOpacity = Opacity;
            }

            IsTransparent = nValue < 1F;

            if (TransparencyButton != null)
                TransparencyButton.Index = IsTransparent ? 131 : 130;

            if (Settings != null)
                Settings.Extra = IsTransparent ? 1 : 0;
        }
        public override void OnClientAreaChanged(Rectangle oValue, Rectangle nValue)
        {
            base.OnClientAreaChanged(oValue, nValue);

            LayoutArea();
        }

        /// <summary>1.45: the map fills the window up to a thin edge (user 2026-12-29: the frame's wood was a wide black border).</summary>
        public const int ClassicEdge = 5;
        protected override int? ClassicFrameEdge => ClassicEdge;
        private bool _classicArea;

        private void LayoutArea()
        {
            _classicArea = UseClassicFrame;
            if (_classicArea)
                Area = new Rectangle(ClassicEdge, ClassicEdge, Math.Max(0, Size.Width - ClassicEdge * 2), Math.Max(0, Size.Height - ClassicEdge * 2));
            else
            {
                Area = ClientArea;
                Area.Inflate(6, 6);
            }

            if (Panel == null) return;

            Panel.Location = Area.Location;
            Panel.Size = Area.Size;

            // A map picture smaller than the window is drawn bigger so it fills it (no black around it).
            FitImage();

            if (Size.Height < HeaderSize)
            {
                Size = new Size(Size.Width, HeaderSize);
            }

            UpdateButtonLocations();
            UpdateMapPosition();
        }

        public override WindowType Type => WindowType.MiniMapBox;
        public override bool CustomSize => true;
        public override bool AutomaticVisibility => true;

        public override void ApplySettings()
        {
            if (Settings == null) return;

            base.ApplySettings();

            IsLarge = Size == LargeMiniMapSize;
            IsTransparent = Settings.Extra == 1;
            Opacity = IsTransparent ? TransparentOpacity : 1F;
            TransparencyButton.Index = IsTransparent ? 131 : 130;
        }

        public override void OnSizeChanged(Size oValue, Size nValue)
        {
            base.OnSizeChanged(oValue, nValue);

            IsLarge = nValue == LargeMiniMapSize;
        }

        #endregion

        public MiniMapDialog()
        {
            BackColour = Color.Black;
            HasFooter = false;

            AllowResize = true;
            CloseButton.Visible = false;

            Size = DefaultMiniMapSize;

            Panel = new DXControl
            {
                Parent = this,
                Location = Area.Location,
                Size = Area.Size
            };

            Image = new DXImageControl
            {
                Parent = Panel,
                LibraryFile = LibraryFile.MiniMap,
                Movable = true,
                IgnoreMoveBounds = true,
            };

            TimeOfDayImage = new DXImageControl
            {
                Parent = this,
                LibraryFile = LibraryFile.GameInter,
                Index = 0,
                HintPosition = HintPosition.Fluid
            };

            SizeButton = new DXButton
            {
                Parent = this,
                LibraryFile = LibraryFile.GameInter,
                Index = 132,
                Hint = CEnvir.Language.CommonControlMiniMapSizeHint,
                HintPosition = HintPosition.TopLeft,
                Visible = false,
            };
            SizeButton.MouseClick += (o, e) => ToggleSize();

            TransparencyButton = new DXButton
            {
                Parent = this,
                LibraryFile = LibraryFile.GameInter,
                Index = 130,
                Hint = CEnvir.Language.CommonControlMiniMapTransparencyHint,
                HintPosition = HintPosition.TopLeft,
                Visible = false,
            };
            TransparencyButton.MouseClick += (o, e) => ToggleTransparency();

            BigMapButton = new DXButton
            {
                Parent = this,
                LibraryFile = LibraryFile.GameInter,
                Index = 137,
                Hint = CEnvir.Language.CommonControlMiniMapBigMapHint,
                HintPosition = HintPosition.TopLeft,
                Visible = false,
            };
            BigMapButton.MouseClick += (o, e) => GameScene.Game.BigMapBox.ToggleOpen(!GameScene.Game.BigMapBox.Visible);

            UpdateButtonLocations();

            GameScene.Game.MapControl.MapInfoChanged += MapControl_MapInfoChanged;
            Image.Moving += Image_Moving;
            Image.MouseDown += (o, e) => _pressedAt = e.Location;
            Image.MouseClick += (o, e) =>
            {
                // A click (not a drag) on the 1.45 minimap: small, large, large and see-through, small again.
                if (_classicArea && Math.Abs(e.Location.X - _pressedAt.X) <= 3 && Math.Abs(e.Location.Y - _pressedAt.Y) <= 3) NextMode();
            };
        }

        private Point _pressedAt;

        public void NextMode()
        {
            if (!AllowResize) return; // a map without a picture: only its name shows
            if (!IsLarge) { ToggleSize(); if (IsTransparent) ToggleTransparency(); }
            else if (!IsTransparent) ToggleTransparency();
            else { ToggleTransparency(); ToggleSize(); }
        }

        #region Methods

        public override void Process()
        {
            base.Process();

            if (_classicArea != UseClassicFrame) LayoutArea(); // the interface style changed

            bool visible = IsVisible && DisplayArea.Contains(CEnvir.MouseLocation);

            SizeButton.Visible = visible;
            TransparencyButton.Visible = visible;
            BigMapButton.Visible = visible;
        }

        private void ToggleSize()
        {
            if (!AllowResize) return; // folded: this map has no picture

            int right = Location.X + Size.Width;

            IsLarge = !IsLarge;
            Size = IsLarge ? LargeMiniMapSize : DefaultMiniMapSize;
            Location = new Point(right - Size.Width, Location.Y);

            if (Settings != null)
            {
                Settings.Size = Size;
                Settings.Location = Location;
            }
        }

        private void ToggleTransparency()
        {
            Opacity = IsTransparent ? 1F : TransparentOpacity;
        }

        private void UpdateButtonLocations()
        {
            if (SizeButton == null || TransparencyButton == null || BigMapButton == null) return;

            const int rightPadding = 3;
            const int spacing = 0;

            SizeButton.Location = new Point(Size.Width - SizeButton.Size.Width - rightPadding, Area.Top);
            TransparencyButton.Location = new Point(Size.Width - TransparencyButton.Size.Width - rightPadding, SizeButton.Location.Y + SizeButton.Size.Height + spacing);
            BigMapButton.Location = new Point(Size.Width - BigMapButton.Size.Width - rightPadding, TransparencyButton.Location.Y + TransparencyButton.Size.Height + spacing);
        }

        private void Image_Moving(object sender, MouseEventArgs e)
        {
            ClipMap();
        }

        private int originalMiniMapHeight = 0;

        /// <summary>
        /// After the window changes size: the picture grown to cover it again, and the marks moved to the new scale.
        /// Only the picture and the marks change (never the window), so it cannot set off another size change.
        /// </summary>
        private void FitImage()
        {
            if (Image == null || Panel == null || GameScene.Game?.MapControl?.MapInfo == null) return;
            Size natural = MiniMapImageSize();
            if (natural.IsEmpty) return;
            Size wanted = CoverSize(natural, Panel.Size);
            if (Image.Size == wanted) return;
            Image.Size = wanted;
            float oldX = ScaleX, oldY = ScaleY;
            ScaleX = Image.Size.Width / (float)GameScene.Game.MapControl.Width;
            ScaleY = Image.Size.Height / (float)GameScene.Game.MapControl.Height;
            if (oldX <= 0 || oldY <= 0) return;
            foreach (DXControl mark in MapInfoObjects.Values)
            {
                Point centre = new Point(mark.Location.X + mark.Size.Width / 2, mark.Location.Y + mark.Size.Height / 2);
                mark.Location = new Point((int)(centre.X / oldX * ScaleX) - mark.Size.Width / 2, (int)(centre.Y / oldY * ScaleY) - mark.Size.Height / 2);
            }
            RefreshAutoPathRoute();
        }

        private Size MiniMapImageSize() =>
            Image?.Library != null && Image.Index > 0 ? Image.Library.GetSize(Image.Index) : Size.Empty;

        /// <summary>The picture's size grown (keeping its shape) until it covers the area; a bigger picture stays as it is.</summary>
        public static Size CoverSize(Size image, Size area)
        {
            if (image.Width <= 0 || image.Height <= 0 || (image.Width >= area.Width && image.Height >= area.Height)) return image;
            float scale = Math.Max(area.Width / (float)image.Width, area.Height / (float)image.Height);
            return new Size((int)Math.Ceiling(image.Width * scale), (int)Math.Ceiling(image.Height * scale));
        }

        private void MapControl_MapInfoChanged(object sender, EventArgs e)
        {
            foreach (DXControl temp in MapInfoObjects.Values)
                temp.Dispose();

            MapInfoObjects.Clear();

            if (GameScene.Game.MapControl.MapInfo == null) return;

            TitleLabel.Text = GameScene.Game.MapControl.MapInfo.PlayerDescription;
            Image.Index = GameScene.Game.MapControl.MapInfo.MiniMap;
            Size natural = MiniMapImageSize();
            Image.FixedSize = !natural.IsEmpty;
            Image.Size = natural.IsEmpty ? Size.Empty : CoverSize(natural, Panel.Size);

            if (Image.Index <= 0)
            {
                if (Size.Height > 32) originalMiniMapHeight = Size.Height;
                Size = new Size(Size.Width, 32);
                AllowResize = false;
            }
            else if (originalMiniMapHeight > 0)
            {
                AllowResize = true;
                Size = new Size(Size.Width, originalMiniMapHeight);
                originalMiniMapHeight = 0; // the player may choose another height from now on
            }

            ScaleX = Image.Size.Width / (float)GameScene.Game.MapControl.Width;
            ScaleY = Image.Size.Height / (float)GameScene.Game.MapControl.Height;

            foreach (NPCInfo ob in Globals.NPCInfoList.Binding)
                Update(ob);

            foreach (MovementInfo ob in Globals.MovementInfoList.Binding)
                Update(ob);

            foreach (ClientObjectData ob in GameScene.Game.DataDictionary.Values)
                Update(ob);

            RefreshAutoPathRoute();
        }

        public void RefreshAutoPathRoute()
        {
            foreach (AutoPathRouteControl route in AutoPathRoutes)
            {
                if (!route.IsDisposed)
                    route.Dispose();
            }
            AutoPathRoutes.Clear();

            MapInfo map = GameScene.Game.MapControl.MapInfo;
            if (map == null || Image == null) return;

            for (int i = 0; i < GameScene.Game.AutoPathRoutes.Count; i++)
            {
                AutoPathRoute route = GameScene.Game.AutoPathRoutes[i];
                AutoPathRouteControl control = new AutoPathRouteControl
                {
                    Parent = Image,
                    Opacity = Opacity,
                };

                control.SetRoute(
                    route,
                    i == 0,
                    map,
                    map,
                    ScaleX,
                    ScaleY);
                AutoPathRoutes.Add(control);
            }

            UpdateAutoPathRouteProgress();
        }

        public void UpdateAutoPathRouteProgress()
        {
            if (AutoPathRoutes.Count == 0) return;

            AutoPathRoutes[0].SetProgress(
                GameScene.Game.AutoPathRouteProgressMapIndex,
                GameScene.Game.AutoPathRouteProgressIndex);
        }

        public void Update(NPCInfo ob)
        {
            if (GameScene.Game.MapControl.MapInfo == null) return;

            DXControl control;

            if (!MapInfoObjects.TryGetValue(ob, out control))
            {
                if (ob.Region?.Map != GameScene.Game.MapControl.MapInfo) return;

                control = GameScene.Game.GetNPCControl(ob);
                control.Parent = Image;
                control.Opacity = Opacity;
            }
            else if ((CurrentQuest)control.Tag == ob.CurrentQuest) return;

            control.Dispose();
            MapInfoObjects.Remove(ob);
            if (ob.Region?.Map != GameScene.Game.MapControl.MapInfo) return;

            control = GameScene.Game.GetNPCControl(ob);
            control.Parent = Image;
            control.Opacity = Opacity;
            MapInfoObjects[ob] = control;

            if (ob.Region.PointList == null)
                ob.Region.CreatePoints(GameScene.Game.MapControl.Width);

            int minX = GameScene.Game.MapControl.Width, maxX = 0, minY = GameScene.Game.MapControl.Height, maxY = 0;

            foreach (Point point in ob.Region.PointList)
            {
                if (point.X < minX)
                    minX = point.X;
                if (point.X > maxX)
                    maxX = point.X;

                if (point.Y < minY)
                    minY = point.Y;
                if (point.Y > maxY)
                    maxY = point.Y;
            }

            int x = (minX + maxX) / 2;
            int y = (minY + maxY) / 2;


            control.Location = new Point((int)(ScaleX * x) - control.Size.Width / 2, (int)(ScaleY * y) - control.Size.Height / 2);
        }
        public void Update(MovementInfo ob)
        {
            if (ob.SourceRegion == null || ob.SourceRegion.Map != GameScene.Game.MapControl.MapInfo) return;
            if (ob.DestinationRegion?.Map == null || ob.Icon == MapIcon.None) return;

            if (GameScene.Game.MapControl.InstanceInfo != null)
            {
                if (!GameScene.Game.MapControl.InstanceInfo.Maps.Any(m => m.Map == ob.SourceRegion.Map) && ob.NeedInstance == null) return;
                if (!GameScene.Game.MapControl.InstanceInfo.Maps.Any(m => m.Map == ob.DestinationRegion?.Map) && ob.NeedInstance == null) return;
            }

            if (ob.SourceRegion.PointList == null)
                ob.SourceRegion.CreatePoints(GameScene.Game.MapControl.Width);

            int minX = GameScene.Game.MapControl.Width, maxX = 0, minY = GameScene.Game.MapControl.Height, maxY = 0;

            foreach (Point point in ob.SourceRegion.PointList)
            {
                if (point.X < minX)
                    minX = point.X;
                if (point.X > maxX)
                    maxX = point.X;

                if (point.Y < minY)
                    minY = point.Y;
                if (point.Y > maxY)
                    maxY = point.Y;
            }

            int x = (minX + maxX) / 2;
            int y = (minY + maxY) / 2;


            DXImageControl control;
            MapInfoObjects[ob] = control = new DXImageControl
            {
                LibraryFile = LibraryFile.MiniMapIcon,
                Parent = Image,
                Opacity = Opacity,
                ImageOpacity = Opacity,
                Hint = ob.DestinationRegion.Map.PlayerDescription,
            };
            control.OpacityChanged += (o, e) => control.ImageOpacity = control.Opacity;

            GameScene.Game.UpdateMapIcon(control, ob.Icon);

            //control.MouseClick += (o, e) => SelectedInfo = ob.DestinationRegion.Map;
            control.Location = new Point((int)(ScaleX * x) - control.Size.Width / 2, (int)(ScaleY * y) - control.Size.Height / 2);
        }

        public void Update(ClientObjectData ob, bool playLocatorAnim = false)
        {
            if (GameScene.Game.MapControl.MapInfo == null) return;

            if (!MapInfoObjects.TryGetValue(ob, out DXControl control))
            {
                if (ob.MapIndex != GameScene.Game.MapControl.MapInfo.Index) return;
                if (ob.ItemInfo != null && ob.ItemInfo.Rarity == Rarity.Common) return;
                if (ob.MonsterInfo != null && (ob.Dead || ob.MonsterInfo.Image == MonsterImage.None)) return;

                DXMapInfoControl created = CreateMapInfoObject();
                MapInfoObjects[ob] = created;
                control = created;

            }
            else if (ob.MapIndex != GameScene.Game.MapControl.MapInfo.Index || (ob.MonsterInfo != null && ob.Dead) || (ob.ItemInfo != null && ob.ItemInfo.Rarity == Rarity.Common))
            {
                control.Dispose();
                MapInfoObjects.Remove(ob);
                return;
            }

            Size size = new Size(3, 3);
            Color colour = Color.White;
            string name = ob.Name;
            bool isGroupMember = GameScene.Game.GroupBox.Members.Any(x => x.ObjectID == ob.ObjectID);
            if (control is DXMapInfoControl mapInfoControl)
                mapInfoControl.Hollow = false;

            control.Visible = true;

            if (ob.MonsterInfo != null)
            {
                name = $"{ob.MonsterInfo.MonsterName}";

                if (ob.MonsterInfo.AI < 0)
                {
                    colour = Color.Red;
                }
                else
                {
                    colour = Color.Red;

                    if (GameScene.Game.HasQuest(ob.MonsterInfo, GameScene.Game.MapControl.MapInfo))
                        colour = Color.Orange;
                }

                if (ob.MonsterInfo.Flag == MonsterFlag.CastleObjective || ob.MonsterInfo.Flag == MonsterFlag.CastleDefense)
                {
                    control.Visible = false;
                }

                if (ob.MonsterInfo.IsBoss)
                {
                    size = new Size(5, 5);

                    if (control.Controls.Count == 0) // This is disgusting but its cheap
                    {
                        new DXMapInfoControl
                        {
                            Parent = control,
                            Location = new Point(1, 1),
                            BackColour = colour,
                            Size = new Size(3, 3)
                        };
                    }
                    else
                        control.Controls[0].BackColour = colour;

                    colour = Color.White;

                }

                if (!string.IsNullOrEmpty(ob.PetOwner))
                {
                    name += $" ({ob.PetOwner})";

                    if (ob.PetOwner == GameScene.Game.User.Name)
                    {
                        colour = Color.Orange;
                        size = new Size(4, 4);
                    }
                    else
                    {
                        colour = Color.Red;
                    }
                }
            }
            else if (ob.ItemInfo != null)
            {
                colour = Color.DarkBlue;
            }
            else
            {
                if (MapObject.User.ObjectID == ob.ObjectID)
                {
                    size = new Size(5, 5);
                    control.Border = false;
                    control.BorderSize = 1f;
                    control.BorderColour = Color.Transparent;
                    colour = Color.Lime;
                    if (control is DXMapInfoControl playerControl)
                        playerControl.Hollow = true;

                    if (control.ProcessAction == null)
                    {
                        var overlay = DXMapInfoControl.GetOverlay(control);

                        control.ProcessAction = () =>
                        {
                            if (overlay?.IsBorderAnimationActive == false)
                            {
                                bool isVisibleSecond = CEnvir.Now.Millisecond < 500;

                                control.Border = false;
                                control.BackColour = isVisibleSecond ? Color.Lime : Color.Transparent;
                                if (control is DXMapInfoControl playerControl)
                                    playerControl.Hollow = true;
                            }
                            else
                            {
                                control.Border = false;
                                control.BackColour = Color.Lime;
                                if (control is DXMapInfoControl playerControl)
                                    playerControl.Hollow = true;
                            }
                        };
                    }
                }
                else if (isGroupMember)
                {
                    colour = Color.Lime;
                    size = new Size(4, 4);
                }
                else if (GameScene.Game.Observer)
                {
                    control.Visible = false;
                }
                else if (GameScene.Game.Partner != null && GameScene.Game.Partner.ObjectID == ob.ObjectID)
                {
                    colour = Color.DeepPink;
                }
                else if (GameScene.Game.GuildBox.GuildInfo != null && GameScene.Game.GuildBox.GuildInfo.Members.Any(x => x.ObjectID == ob.ObjectID))
                {
                    colour = Color.DeepSkyBlue;
                }
            }

            control.Hint = name;
            control.BackColour = colour;
            control.Size = size;
            control.Location = new Point((int)(ScaleX * ob.Location.X) - size.Width / 2, (int)(ScaleY * ob.Location.Y) - size.Height / 2);

            if (MapObject.User.ObjectID != ob.ObjectID) return;

            Image.Location = new Point(-control.Location.X + Area.Width / 2, -control.Location.Y + Area.Height / 2);

            ClipMap();

            if (playLocatorAnim)
            {
                GameScene.Game.MiniMapBox.PlayLocatorAnim(ob.ObjectID);
            }
        }

        public void UpdateMapPosition()
        {
            if (MapObject.User == null) return;

            ClientObjectData data;

            if (!GameScene.Game.DataDictionary.TryGetValue(MapObject.User.ObjectID, out data)) return;

            DXControl control;
            if (!MapInfoObjects.TryGetValue(data, out control)) return;

            Image.Location = new Point(-control.Location.X + Area.Width / 2, -control.Location.Y + Area.Height / 2);

            ClipMap();
        }

        private void ClipMap()
        {
            int x = Image.Location.X;

            if (x + Image.Size.Width < Panel.Size.Width)
                x = Panel.Size.Width - Image.Size.Width;

            if (x > 0)
                x = 0;

            int y = Image.Location.Y;

            if (y + Image.Size.Height < Panel.Size.Height)
                y = Panel.Size.Height - Image.Size.Height;

            if (y > 0)
                y = 0;

            if (Image.Size.Width < Panel.Size.Width)
            {
                x = -((Image.Size.Width - Panel.Size.Width) / 2);
            }

            if (Image.Size.Height < Panel.Size.Height)
            {
                y = -((Image.Size.Height - Panel.Size.Height) / 2);
            }

            Image.Location = new Point(x, y);
        }

        public void PlayLocatorAnim(uint objectID)
        {
            if (MapInfoObjects.Keys
                .OfType<ClientObjectData>()
                .FirstOrDefault(info => info.ObjectID == objectID)
                is not { } ob)
                return;

            if (!MapInfoObjects.TryGetValue(ob, out var control))
                return;

            DXMapInfoControl.GetOverlay(control)?.PlayBorderAnimation(Color.Lime);
        }

        private DXMapInfoControl CreateMapInfoObject()
        {
            return new DXMapInfoControl
            {
                Parent = Image,
                Opacity = Opacity,
            };
        }

        public void Remove(object ob)
        {
            DXControl control;

            if (!MapInfoObjects.TryGetValue(ob, out control)) return;

            control.Dispose();
            MapInfoObjects.Remove(ob);
        }

        /// <summary>The frame is drawn over the map (see <see cref="Draw"/>): the 1.45 frame's wood must not cover it.</summary>
        protected override bool ClassicFrameFillsInside => false;

        public override void Draw()
        {
            if (!IsVisible || Size.Width == 0 || Size.Height == 0) return;

            OnBeforeDraw();
            DrawControl();
            OnBeforeChildrenDraw();
            DrawChildControls();
            DrawWindow();
            TitleLabel.Draw();
            SizeButton.Draw();
            TransparencyButton.Draw();
            BigMapButton.Draw();
            DrawTimeOfDay();
            DrawBorder();
            OnAfterDraw();
        }

        private void DrawTimeOfDay()
        {
            int index = 0;

            switch (GameScene.Game.TimeOfDay)
            {
                case TimeOfDay.Dawn:
                    index = 215;
                    break;
                case TimeOfDay.Day:
                    index = 216;
                    break;
                case TimeOfDay.Dusk:
                    index = 217;
                    break;
                case TimeOfDay.Night:
                    index = 218;
                    break;
            }

            TimeOfDayImage.Index = index;
            TimeOfDayImage.Location = new Point(3, Size.Height - 28 - 1);
            TimeOfDayImage.Hint = TimeOfDayLabel;
            TimeOfDayImage.Draw();
        }

        private static string TimeOfDayLabel => LocalDayCycle(GameScene.Game.TimeOfDayLabel, CEnvir.Now, TimeZoneInfo.Local.GetUtcOffset(CEnvir.Now), Assist.Chinese);

        /// <summary>
        /// The server's day cycle text for the player: it names the parts of the day in English with their start and end in
        /// UTC. All its times are moved to the player's clock together, so they still agree with the time shown above them.
        /// </summary>
        public static string LocalDayCycle(string label, DateTime utcNow, TimeSpan offset, bool chinese)
        {
            label = System.Text.RegularExpressions.Regex.Replace(label ?? "", @"\b(\d\d):(\d\d)\b", m =>
            {
                double minutes = (int.Parse(m.Groups[1].Value) * 60 + int.Parse(m.Groups[2].Value) + offset.TotalMinutes + 2880) % 1440;
                return $"{(int)minutes / 60:00}:{(int)minutes % 60:00}";
            });
            if (chinese)
                foreach (var (english, text) in new[] { ("Current: ", "现在："), ("Next: ", "接着："), ("After: ", "之后："), ("Dawn", "黎明"), ("Dusk", "黄昏"), ("Night", "夜晚"), ("Day", "白天") })
                    label = label.Replace(english, text);
            return label.Replace("##GAME_TIME##", (utcNow + offset).ToString("HH:mm"));
        }

        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                Area = Rectangle.Empty;
                ScaleX = 0;
                ScaleY = 0;
                IsLarge = false;
                IsTransparent = false;

                foreach (KeyValuePair<object, DXControl> pair in MapInfoObjects)
                {
                    if (pair.Value == null) continue;
                    if (pair.Value.IsDisposed) continue;

                    pair.Value.Dispose();
                }

                MapInfoObjects.Clear();
                MapInfoObjects = null;

                if (AutoPathRoutes != null)
                {
                    foreach (AutoPathRouteControl route in AutoPathRoutes)
                    {
                        if (!route.IsDisposed)
                            route.Dispose();
                    }

                    AutoPathRoutes.Clear();
                    AutoPathRoutes = null;
                }

                if (Image != null)
                {
                    if (!Image.IsDisposed)
                        Image.Dispose();

                    Image = null;
                }

                if (Panel != null)
                {
                    if (!Panel.IsDisposed)
                        Panel.Dispose();

                    Panel = null;
                }

                if (SizeButton != null)
                {
                    if (!SizeButton.IsDisposed)
                        SizeButton.Dispose();

                    SizeButton = null;
                }

                if (TransparencyButton != null)
                {
                    if (!TransparencyButton.IsDisposed)
                        TransparencyButton.Dispose();

                    TransparencyButton = null;
                }

                if (BigMapButton != null)
                {
                    if (!BigMapButton.IsDisposed)
                        BigMapButton.Dispose();

                    BigMapButton = null;
                }
            }
        }

        #endregion
    }
}
