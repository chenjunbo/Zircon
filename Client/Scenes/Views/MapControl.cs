using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.Models.Particles;
using Library;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using C = Library.Network.ClientPackets;

//Cleaned
namespace Client.Scenes.Views
{
    public sealed partial class MapControl : DXControl
    {
        #region Properties

        public static UserObject User => GameScene.Game.User;

        #region MapInformation

        public MapInfo MapInfo
        {
            get => _MapInfo;
            set
            {
                if (_MapInfo == value) return;

                MapInfo oldValue = _MapInfo;
                _MapInfo = value;

                OnMapInfoChanged(oldValue, value);
            }
        }
        private MapInfo _MapInfo;

        public InstanceInfo InstanceInfo
        {
            get => _InstanceInfo;
            set
            {
                if (_InstanceInfo == value) return;

                InstanceInfo oldValue = _InstanceInfo;
                _InstanceInfo = value;
                OnInstanceInfoChanged(oldValue, value);
            }
        }
        private InstanceInfo _InstanceInfo;
        public void OnInstanceInfoChanged(InstanceInfo oValue, InstanceInfo nValue)
        {
            MapInfoChanged?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler<EventArgs> MapInfoChanged;
        public void OnMapInfoChanged(MapInfo oValue, MapInfo nValue)
        {
            TextureValid = false;
            FLayer.TextureValid = false; // the ground too: it was only drawn again when the character moved (user 2026-12-29: black after a town recall)
            _mapChangedAt = CEnvir.Now;
            _groundRedraws = 0;
            LoadMap();

            if (oValue != null)
            {
                if (nValue == null || nValue.Music != oValue.Music)
                    DXSoundManager.Stop(oValue.Music);
            }

            if (nValue != null)
                DXSoundManager.Play(nValue.Music);

            UpdateWeather();
            LLayer.UpdateLights();
            MapInfoChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region Animation

        public int Animation
        {
            get => _Animation;
            set
            {
                if (_Animation == value) return;

                int oldValue = _Animation;
                _Animation = value;

                OnAnimationChanged(oldValue, value);
            }
        }
        private int _Animation;
        public event EventHandler<EventArgs> AnimationChanged;
        public void OnAnimationChanged(int oValue, int nValue)
        {
            AnimationChanged?.Invoke(this, EventArgs.Empty);
            TextureValid = false;
        }



        #endregion


        #region MouseLocation

        public Point MouseLocation
        {
            get => _MouseLocation;
            set
            {
                if (_MouseLocation == value) return;

                Point oldValue = _MouseLocation;
                _MouseLocation = value;

                OnMouseLocationChanged(oldValue, value);
            }
        }
        private Point _MouseLocation;
        public event EventHandler<EventArgs> MouseLocationChanged;
        public void OnMouseLocationChanged(Point oValue, Point nValue)
        {
            MouseLocationChanged?.Invoke(this, EventArgs.Empty);
            UpdateMapLocation();
        }

        #endregion

        public override void OnSizeChanged(Size oValue, Size nValue)
        {
            base.OnSizeChanged(oValue, nValue);

            if (FLayer != null)
                FLayer.Size = Size;

            if (LLayer != null)
                LLayer.Size = Size;


            OffSetX = Size.Width / 2 / CellWidth;
            OffSetY = Size.Height / 2 / CellHeight;
            PixelOffsetX = (Size.Width - CellWidth) / 2 - OffSetX * CellWidth;
            PixelOffsetY = (Size.Height - CellHeight) / 2 - OffSetY * CellHeight - ManualHeightOffset;
        }

        public MouseButtons MapButtons;
        public Point MapLocation;

        public bool Mining;
        public Point MiningPoint;
        public MirDirection MiningDirection;

        public FishingState FishingState;
        public Point FloatLocation;
        public MirDirection FishingDirection;
        public bool AutoCast;

        public TamingState TamingState;
        public MonsterObject TamingObject;
        public uint TamingObjectID;

        public Floor FLayer;
        public Light LLayer;

        public bool ShadowPixelShaderEnabled { get; set; } = true;

        public MapCells Cells;
        public int Width, Height;

        public List<DXControl> MapInfoObjects = new List<DXControl>();
        public List<MapObject> Objects = new List<MapObject>();
        public List<MirEffect> Effects = new List<MirEffect>();
        public List<Models.Particles.ParticleEmitter> ParticleEffects = new List<Models.Particles.ParticleEmitter>();

        public const int CellWidth = 48, CellHeight = 32;
        public const int ManualHeightOffset = 34;

        public int ViewRangeX = 12, ViewRangeY = 24;

        public static int OffSetX;
        public static int OffSetY;
        public static int PixelOffsetX;
        public static int PixelOffsetY;


        #endregion

        public MapControl()
        {
            DrawTexture = true;

            BackColour = Color.Empty;

            FLayer = new Floor { Parent = this, Size = Size };
            LLayer = new Light { Parent = this, Location = new Point(-GameScene.Game.Location.X, -GameScene.Game.Location.Y), Size = Size };
        }

        #region Methods

        /// <summary>P8-5: set at start-up when the optional hd-world pack (2x art of the world, Data\HD) is installed.</summary>
        public static bool WorldHdInstalled { get; set; }

        /// <summary>
        /// P8-5: with HD art on (and a window big enough for it, see MirLibrary.GetUseHd) the world is drawn at twice its
        /// logical size, so the 2x HD art keeps its detail when the map texture is stretched to the window. Any theme.
        /// </summary>
        protected override int TextureScale => WorldTextureScale;

        /// <summary>The map's and the floor's texels per logical pixel: 2 while the world's HD art is shown, else 1.</summary>
        public static int WorldTextureScale => WorldHdInstalled && MirLibrary.GetUseHd()
            && (Config.HdCharacters || Config.HdMagic || Config.HdMonsters || Config.HdMap) ? 2 : 1;

        protected override void OnClearTexture()
        {
            worldNamesValid = false;
            base.OnClearTexture();

            if (!Visible) return;

            int scale = TextureSize.Width > DisplayArea.Width ? TextureSize.Width / Math.Max(1, DisplayArea.Width) : 1;
            using (RenderingPipelineManager.PushWorldScale(RenderingPipelineManager.GetCurrentSurface(), scale))
                DrawWorld();
        }

        private void DrawWorld()
        {
            DrawBackground();

            if (FLayer.TextureValid)
            {
                RenderTexture floorTexture = FLayer.ControlTexture;
                Rectangle floorSource = new Rectangle(0, 0, FLayer.TextureSize.Width, FLayer.TextureSize.Height);
                // Logical size: the floor texture may hold 2x texels (HD), and the map's world scale maps it like any draw.
                RectangleF floorDestination = new RectangleF(0F, 0F, FLayer.DisplayArea.Width, FLayer.DisplayArea.Height);
                RenderingPipelineManager.DrawTexture(floorTexture, floorSource, floorDestination, Color.White);
            }

            if (Config.DrawEffects)
            {
                foreach (MirEffect ob in Effects)
                {
                    if (ob.DrawType != DrawType.Floor) continue;

                    ob.Draw();
                }
            }

            DrawObjects();

            // Draw only the hover border above all foreground map tiles.
            if (MapObject.MouseObject != null && !MapObject.MouseObject.Dead)
                MapObject.MouseObject.DrawOutline();

            if (MapObject.MouseObject != null && !MapObject.MouseObject.Dead) // && MapObject.MouseObject != MapObject.TargetObject)
                MapObject.MouseObject.DrawBlend();

            if (Config.DrawEffects)
            {
                foreach (MirEffect ob in Effects)
                {
                    if (ob.DrawType != DrawType.Final) continue;

                    ob.Draw();
                }
            }

            RenderingPipelineManager.FlushSprite();

            bool previousBlendEnabled = RenderingPipelineManager.IsBlending();
            float previousBlendRate = RenderingPipelineManager.GetBlendRate();
            BlendMode previousBlendMode = RenderingPipelineManager.GetBlendMode();

            RenderingPipelineManager.SetBlend(true, 1F, BlendMode.LIGHTMAP);

            if (LLayer.TextureValid)
            {
                RenderTexture lightLayerTexture = LLayer.ControlTexture;
                Rectangle lightLayerSource = new Rectangle(0, 0, LLayer.TextureSize.Width, LLayer.TextureSize.Height);
                RectangleF lightLayerDestination = new RectangleF(0F, 0F, LLayer.TextureSize.Width, LLayer.TextureSize.Height);
                RenderingPipelineManager.DrawTexture(lightLayerTexture, lightLayerSource, lightLayerDestination, Color.White);
            }

            RenderingPipelineManager.SetBlend(previousBlendEnabled, previousBlendRate, previousBlendMode);
        }

        private void DrawWorldOverlays()
        {
            RenderingPipelineManager.PushUIScale(GameScene.Game.UIScale);
            try
            {
                DrawWorldNames();

                if (MapObject.MouseObject != null && MapObject.MouseObject.Race != ObjectType.Item && !Assist.HideCorpse(MapObject.MouseObject))
                {
                    SetWorldOverlayScaleOrigin(MapObject.MouseObject);
                    MapObject.MouseObject.DrawName();
                }

                foreach (MapObject ob in HasGroundItems ? statusOverlayObjects : Objects)
                {
                    SetWorldOverlayScaleOrigin(ob);
                    ob.DrawChat();
                    ob.DrawPoison();
                    ob.DrawHealth();
                }

                if (Config.ShowDamageNumbers)
                    foreach (MapObject ob in HasGroundItems ? statusOverlayObjects : Objects)
                    {
                        SetWorldOverlayScaleOrigin(ob);
                        ob.DrawDamage();
                    }
            }
            finally
            {
                RenderingPipelineManager.PopUIScale();
            }

            if (HasGroundItems && MapLocation.X >= 0 && MapLocation.X < Width && MapLocation.Y >= 0 && MapLocation.Y < Height)
            {
                Cell cell = Cells[MapLocation.X, MapLocation.Y];
                DrawLootFocus(cell);
            }
        }

        private static void SetWorldOverlayScaleOrigin(MapObject ob)
        {
            RenderingPipelineManager.SetUIScaleOrigin(new PointF(ob.DrawX + CellWidth / 2F, ob.DrawY + CellHeight / 2F));
        }

        protected override void DrawControl()
        {
            if (!TextureValid)
                CreateTexture();

            // Only reconstruct the completed world. Names and UI render separately.
            SizeF pixel = RenderingPipelineManager.GetBackBufferPixelSize();
            TextureUpscaleMode mode = pixel.Width < 1F && pixel.Height < 1F && Config.TextureUpscaling is >= 1 and <= 3
                ? (TextureUpscaleMode)Config.TextureUpscaling
                : TextureUpscaleMode.Original;
            bool gradeEnabled = Config.ColourGrading && MapInfo != null;
            if (!TextureValid || (!gradeEnabled && mode == TextureUpscaleMode.Original))
            {
                DrawMapTexture();
                return;
            }

            ColourGradePreset grade = gradeEnabled ? GetColourGradePreset() : new ColourGradePreset(0F, 1F, 1F, Color.White, 0F);
            RenderingPipelineManager.EnableColourGradeEffect(grade.Exposure, grade.Contrast, grade.Saturation, grade.Tint, grade.TintStrength, mode);

            try
            {
                DrawMapTexture();
            }
            finally
            {
                RenderingPipelineManager.DisableSpriteShaderEffect();
            }
        }

        private void DrawMapTexture()
        {
            if (!ControlTexture.IsValid || TextureSize.Width <= 0 || TextureSize.Height <= 0)
                return;

            RenderingPipelineManager.DrawTexture(
                ControlTexture,
                new Rectangle(Point.Empty, TextureSize),
                new RectangleF(DisplayArea.X, DisplayArea.Y, DisplayArea.Width, DisplayArea.Height),
                IsEnabled ? Color.White : Color.FromArgb(75, 75, 75));
        }

        private ColourGradePreset GetColourGradePreset()
        {
            switch (MapInfo.Light)
            {
                case LightSetting.Night:
                    return new ColourGradePreset(0.04F, 1.025F, 0.94F, Color.FromArgb(226, 238, 255), 0.11F);
                case LightSetting.Twilight:
                    return new ColourGradePreset(0.02F, 1.035F, 0.98F, Color.FromArgb(255, 242, 228), 0.06F);
                case LightSetting.Light:
                    return new ColourGradePreset(0.015F, 1.035F, 1.02F, Color.White, 0F);
            }

            switch (GameScene.Game.TimeOfDay)
            {
                case TimeOfDay.Dawn:
                    return new ColourGradePreset(0.025F, 1.03F, 1F, Color.FromArgb(255, 241, 224), 0.07F);
                case TimeOfDay.Dusk:
                    return new ColourGradePreset(0.015F, 1.04F, 0.98F, Color.FromArgb(255, 235, 218), 0.08F);
                case TimeOfDay.Night:
                    return new ColourGradePreset(0.04F, 1.025F, 0.94F, Color.FromArgb(226, 238, 255), 0.11F);
                default:
                    return new ColourGradePreset(0.015F, 1.035F, 1.02F, Color.White, 0F);
            }
        }

        private readonly struct ColourGradePreset
        {
            public float Exposure { get; }
            public float Contrast { get; }
            public float Saturation { get; }
            public Color Tint { get; }
            public float TintStrength { get; }

            public ColourGradePreset(float exposure, float contrast, float saturation, Color tint, float tintStrength)
            {
                Exposure = exposure;
                Contrast = contrast;
                Saturation = saturation;
                Tint = tint;
                TintStrength = tintStrength;
            }
        }

        private DateTime _mapChangedAt;
        private int _groundRedraws = 2;

        public override void Draw()
        {
            if (!IsVisible || Size.Width == 0 || Size.Height == 0) return;

            // The ground is drawn once and kept while the character stands: twice more after a map change, in case the first
            // drawing came before the new place or its pictures were there.
            if (_groundRedraws < 2 && CEnvir.Now >= _mapChangedAt.AddMilliseconds(_groundRedraws == 0 ? 300 : 1500))
            {
                _groundRedraws++;
                FLayer.TextureValid = false;
                TextureValid = false;
            }

            FLayer.CheckTexture();
            LLayer.CheckTexture();

            OnBeforeDraw();

            DrawControl();

            DrawWorldOverlays();

            DrawBorder();
            OnAfterDraw();
        }

        private void DrawBackground()
        {
            if (MapInfo.Background <= 0) return;

            if (!CEnvir.LibraryList.TryGetValue(LibraryFile.Background, out MirLibrary library)) return;

            if (!library.TryGetTexture(MapInfo.Background, ImageType.Image, out _, out var texture, out var sourceRectangle)) return;

            PresentTexture(texture, sourceRectangle, Parent, DisplayArea, Color.White, this, 0, 0, 1F);
        }

        private readonly List<(MirLibrary Library, int Index, float X, float Y, float Opacity)> playerOccluders = new();
        private bool capturePlayerOccluders;

        private void DrawMapImage(MirLibrary library, int index, float x, float y, float opacity = 1F)
        {
            // Only tiles drawn after the user's row can obscure the normal player image.
            if (capturePlayerOccluders)
                playerOccluders.Add((library, index, x, y, opacity));

            if (!ShadowPixelShaderEnabled)
            {
                library.Draw(index, x, y, Color.White, false, opacity, ImageType.Image);
                return;
            }

            RenderingPipelineManager.EnableSolidShadowFillEffect(GameScene.ShadowOpacity);
            library.Draw(index, x, y, Color.White, false, opacity, ImageType.Image);
        }

        private void DrawMapImageBlend(MirLibrary library, int index, float x, float y, float rate)
        {
            if (!ShadowPixelShaderEnabled)
            {
                library.DrawBlend(index, x, y, Color.White, false, rate, ImageType.Image);
                return;
            }

            RenderingPipelineManager.EnableSolidShadowFillEffect(GameScene.ShadowOpacity);
            library.DrawBlend(index, x, y, Color.White, false, rate, ImageType.Image);
        }

        private void DrawOccludedPlayer()
        {
            if (User.Dead || User.Opacity != 1F || playerOccluders.Count == 0)
                return;

            try
            {
                // Preserve wing screen blending as well as the body's rear-layer occlusion.
                RenderingPipelineManager.DrawOccludedComposite(DisplayArea.Size, // logical: scaled to the 2x world inside
                    () => User.DrawPlayer(false, false), DrawPlayerOccluders, 0.65F);
            }
            finally
            {
                playerOccluders.Clear();
            }
        }

        private void DrawPlayerOccluders()
        {
            // Cast shadows shade the normal player and must not trigger another glow pass.
            RenderingPipelineManager.EnableSolidShadowFillEffect(0F);
            foreach (var tile in playerOccluders)
                tile.Library.Draw(tile.Index, tile.X, tile.Y, Color.White, false, tile.Opacity, ImageType.Image);
        }

        private void DrawObjects()
        {
            playerOccluders.Clear();
            capturePlayerOccluders = false;
            int minX = Math.Max(0, User.CurrentLocation.X - OffSetX - 4), maxX = Math.Min(Width - 1, User.CurrentLocation.X + OffSetX + 4);
            int minY = Math.Max(0, User.CurrentLocation.Y - OffSetY - 4), maxY = Math.Min(Height - 1, User.CurrentLocation.Y + OffSetY + 25);

            bool useLootRows = HasGroundItems;
            if (useLootRows)
            {
                objectRows.Reset(minY, maxY);
                effectRows.Reset(minY, maxY);
                foreach (MapObject ob in Objects)
                {
                    if (ob is ItemObject item && !item.IsPileRepresentative) continue;
                    objectRows.Add(ob.RenderY, ob);
                }
                if (Config.DrawEffects)
                    foreach (MirEffect effect in Effects)
                    {
                        if (effect.DrawType != DrawType.Object) continue;
                        if (effect is LootEffect loot && !loot.Representative) continue;
                        if (effect.MapTarget.IsEmpty && effect.Target != null)
                        {
                            if (effect.Target != User) effectRows.Add(effect.Target.RenderY, effect);
                        }
                        else effectRows.Add(effect.MapTarget.Y, effect);
                    }
            }

            // Corpses form a ground layer so large sprites cannot cover living actors in earlier rows.
            RenderingPipelineManager.DisableSpriteShaderEffect();
            for (int y = minY; y <= maxY; y++)
            {
                if (useLootRows)
                {
                    foreach (MapObject ob in objectRows[y])
                        if (ob.Dead && !Assist.HideCorpse(ob))
                            ob.Draw();
                }
                else
                {
                    foreach (MapObject ob in Objects)
                        if (ob.Dead && ob.RenderY == y && !Assist.HideCorpse(ob))
                            ob.Draw();
                }
            }

            for (int y = minY; y <= maxY; y++)
            {
                int drawY = (y - User.CurrentLocation.Y + OffSetY + 1) * CellHeight + PixelOffsetY - User.MovingOffSet.Y - User.ShakeScreenOffset.Y;

                capturePlayerOccluders = !User.Dead && User.Opacity == 1F && y > User.RenderY;

                for (int x = minX; x <= maxX; x++)
                {
                    int drawX = (x - User.CurrentLocation.X + OffSetX) * CellWidth + PixelOffsetX - User.MovingOffSet.X - User.ShakeScreenOffset.X;

                    Cell cell = Cells[x, y];

                    if (!cell.LibrariesLoaded)
                    {
                        if (Libraries.KROrder.TryGetValue(cell.MiddleFile, out LibraryFile file) && file != LibraryFile.Tilesc)
                            CEnvir.LibraryList.TryGetValue(file, out cell.MiddleLibrary);

                        if (Libraries.KROrder.TryGetValue(cell.FrontFile, out file) && file != LibraryFile.Tilesc)
                            CEnvir.LibraryList.TryGetValue(file, out cell.FrontLibrary);

                        cell.LibrariesLoaded = true;
                    }

                    if (cell.MiddleLibrary != null)
                    {
                        int index = cell.MiddleImage - 1;

                        bool blend = false;
                        bool animated = cell.MiddleAnimationFrame > 1 && cell.MiddleAnimationFrame < 255;
                        if (animated)
                        {
                            blend = cell.MiddleAnimationBlend;
                            index += Animation % cell.MiddleAnimationCount;
                        }

                        Size s = cell.MiddleLibrary.GetSize(index);
                        bool cellSized = IsCellSized(s);

                        if (!cellSized)
                        {
                            if (!blend)
                                DrawMapImage(cell.MiddleLibrary, index, drawX, drawY - s.Height);
                            else
                                DrawMapImageBlend(cell.MiddleLibrary, index, drawX, drawY - s.Height, 0.5F);
                        }
                        else if (animated)
                        {
                            if (!blend)
                                DrawMapImage(cell.MiddleLibrary, index, drawX, drawY - CellHeight);
                            else
                                DrawMapImageBlend(cell.MiddleLibrary, index, drawX, drawY - CellHeight, 0.5F);
                        }
                    }

                    if (cell.FrontLibrary != null)
                    {
                        int index = cell.FrontImage - 1;

                        bool blend = false;
                        bool animated = cell.FrontAnimationFrame > 1 && cell.FrontAnimationFrame < 255;
                        if (animated)
                        {
                            blend = cell.FrontAnimationBlend;
                            int frameCount = cell.FrontAnimationCount;
                            if (frameCount > 0)
                            {
                                index += Animation % frameCount;
                            }
                        }

                        Size s = cell.FrontLibrary.GetSize(index);
                        bool cellSized = IsCellSized(s);

                        if (!cellSized)
                        {
                            if (!blend)
                                DrawMapImage(cell.FrontLibrary, index, drawX, drawY - s.Height);
                            else
                                DrawMapImageBlend(cell.FrontLibrary, index, drawX, drawY - s.Height, 0.5F);
                        }
                        else if (animated)
                        {
                            if (!blend)
                                DrawMapImage(cell.FrontLibrary, index, drawX, drawY - CellHeight);
                            else
                                DrawMapImageBlend(cell.FrontLibrary, index, drawX, drawY - CellHeight, 0.5F);
                        }
                    }
                }

                RenderingPipelineManager.DisableSpriteShaderEffect();

                if (useLootRows)
                {
                    foreach (MapObject ob in objectRows[y])
                        if (!ob.Dead)
                            ob.Draw();
                    if (Config.DrawEffects)
                        foreach (MirEffect ob in effectRows[y])
                            ob.Draw();
                }
                else
                {
                    // Keep the original small-scene path free of loot preparation.
                    foreach (MapObject ob in Objects)
                        if (!ob.Dead && ob.RenderY == y)
                            ob.Draw();
                    if (Config.DrawEffects)
                        foreach (MirEffect ob in Effects)
                        {
                            if (ob.DrawType != DrawType.Object) continue;
                            if (ob.MapTarget.IsEmpty && ob.Target != null)
                            {
                                if (ob.Target.RenderY == y && ob.Target != User)
                                    ob.Draw();
                            }
                            else if (ob.MapTarget.Y == y)
                                ob.Draw();
                        }
                }

            }

            capturePlayerOccluders = false;
            DrawOccludedPlayer();

            if (Config.DrawEffects)
            {
                if (Config.DrawParticles)
                {
                    foreach (var ob in ParticleEffects)
                    {
                        ob.Draw();
                    }
                }

                foreach (MirEffect ob in Effects)
                {
                    if (ob.DrawType != DrawType.Object || !ob.MapTarget.IsEmpty || ob.Target != User) continue;

                    ob.Draw();
                }
            }
        }

        private static bool IsCellSized(Size size)
        {
            return (size.Width == CellWidth && size.Height == CellHeight) ||
                   (size.Width == CellWidth * 2 && size.Height == CellHeight * 2);
        }

        private void LoadMap()
        {
            try
            {
                var path = Library.PathUtil.Existing(Path.Combine(Config.MapPath, MapInfo.FileName + ".map"));

                if (!File.Exists(path)) return;

                Cells = new MapCells(File.ReadAllBytes(path));
                Width = Cells.Width;
                Height = Cells.Height;
            }
            catch (Exception ex)
            {
                CEnvir.SaveException(ex);
            }

            foreach (MapObject ob in Objects)
                if (ob.CurrentLocation.X < Width && ob.CurrentLocation.Y < Height)
                    Cells[ob.CurrentLocation.X, ob.CurrentLocation.Y].AddObject(ob);
        }

        /// <summary>What <see cref="UpdateWeather"/> drew last: the map, the weather and whether weather is drawn at all.</summary>
        public (MapInfo Map, Weather Weather, bool Draw) DrawnWeather;

        /// <summary>Also called by the assist when its weather choice changes (P6-5).</summary>
        public void UpdateWeather()
        {
            if (ParticleEffects == null) return;
            // Only the weather: spell trails share the list.
            for (int i = ParticleEffects.Count - 1; i >= 0; i--)
                if (ParticleEffects[i] is Rain or Snow or Fog or Lightning)
                {
                    ParticleEffects[i].Dispose();
                    ParticleEffects.RemoveAt(i);
                }
            if (MapInfo == null) { DrawnWeather = default; return; }
            Weather weather = Assist.WeatherFor(MapInfo.Weather);
            DrawnWeather = (MapInfo, weather, Config.DrawWeather);

            if (Config.DrawWeather)
            {
                var point = new Point((Size.Width) / 2, (Size.Height) / 2);

                if (weather.HasFlag(Weather.Rain))
                {
                    var emitter = (ParticleEmitter)Activator.CreateInstance(typeof(Rain), point);
                    GameScene.Game.MapControl.ParticleEffects.Add(emitter);
                }

                if (weather.HasFlag(Weather.Snow))
                {
                    var emitter = (ParticleEmitter)Activator.CreateInstance(typeof(Snow), point);
                    GameScene.Game.MapControl.ParticleEffects.Add(emitter);
                }

                if (weather.HasFlag(Weather.Fog))
                {
                    var emitter = (ParticleEmitter)Activator.CreateInstance(typeof(Fog), point);
                    GameScene.Game.MapControl.ParticleEffects.Add(emitter);
                }

                if (weather.HasFlag(Weather.Lightning))
                {
                    var emitter = (ParticleEmitter)Activator.CreateInstance(typeof(Lightning), point);
                    GameScene.Game.MapControl.ParticleEffects.Add(emitter);
                }
            }
        }

        public override void OnMouseMove(MouseEventArgs e)
        {
            e = GameScene.Game.ToWorldMouseEventArgs(e);
            base.OnMouseMove(e);
            MouseLocation = e.Location;
        }
        public override void OnMouseDown(MouseEventArgs e)
        {
            e = GameScene.Game.ToWorldMouseEventArgs(e);
            base.OnMouseDown(e);

            if (GameScene.Game.Observer) return;

            _phoneBody = null; // a touch on the ground ends the cutting

            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
                GameScene.Game.CancelAutoPath();

            // P6-13 鼠标中键 (大补帖): mount, or a spell key.
            if (e.Button == MouseButtons.Middle) { Assist.MiddleClick(); return; }

            MapButtons |= e.Button;

            // P6-8 锁人: a click on empty ground lets go of a locked player.
            if (e.Button == MouseButtons.Left && MapObject.MouseObject == null && MapObject.MagicObject?.Race == ObjectType.Player)
                MapObject.MagicObject = null;

            if (e.Button == MouseButtons.Right)
            {
                if (Config.RightClickDeTarget && MapObject.TargetObject?.Race == ObjectType.Monster)
                    MapObject.TargetObject = null;
            }

            if (e.Button != MouseButtons.Left) return;

            DXItemCell cell = DXItemCell.SelectedCell;
            if (cell != null)
            {
                MapButtons &= ~e.Button;

                if (cell.GridType == GridType.Belt)
                {
                    cell.QuickInfo = null;
                    cell.QuickItem = null;
                    DXItemCell.SelectedCell = null;

                    ClientBeltLink link = GameScene.Game.BeltBox.Links[cell.Slot];
                    CEnvir.Enqueue(new C.BeltLinkChanged { Slot = link.Slot, LinkIndex = link.LinkInfoIndex, LinkItemIndex = link.LinkItemIndex }); //Update serve
                    return;
                }

                if (cell.GridType == GridType.AutoPotion)
                {
                    cell.QuickInfo = null;
                    cell.QuickItem = null;
                    DXItemCell.SelectedCell = null;

                    GameScene.Game.AutoPotionBox.Rows[cell.Slot].SendUpdate();
                    return;
                }

                if (cell.Item == null || (cell.Item.Flags & UserItemFlags.Locked) == UserItemFlags.Locked || (cell.GridType != GridType.Inventory && cell.GridType != GridType.CompanionInventory))
                {
                    DXItemCell.SelectedCell = null;
                    return;
                }

                DXItemAmountWindow window = new DXItemAmountWindow(Assist.Text("丢弃物品", "Drop Item"), cell.Item);

                window.ConfirmButton.MouseClick += (o, a) =>
                {
                    if (window.Amount <= 0) return;

                    CEnvir.Enqueue(new C.ItemDrop
                    {
                        Link = new CellLinkInfo { GridType = cell.GridType, Slot = cell.Slot, Count = window.Amount }
                    });

                    cell.Locked = true;
                };

                DXItemCell.SelectedCell = null;
                return;
            }

            if (GameScene.Game.CurrencyPickedUp != null)
            {
                MapButtons &= ~e.Button;

                int index = GameScene.Game.CurrencyPickedUp.Info.Index;

                DXItemAmountWindow window = new DXItemAmountWindow(Assist.Text("丢弃物品", "Drop Item"), new ClientUserItem(GameScene.Game.CurrencyPickedUp.Info.DropItem, GameScene.Game.CurrencyPickedUp.Amount));

                window.ConfirmButton.MouseClick += (o, a) =>
                {
                    if (window.Amount <= 0) return;

                    CEnvir.Enqueue(new C.CurrencyDrop
                    {
                        CurrencyIndex = index,
                        Amount = window.Amount
                    });
                };

                GameScene.Game.CurrencyPickedUp = null;
                return;
            }

            if (TryPickUpSelectedLoot()) return;

            if (CanAttack(MapObject.MouseObject))
            {
                MapObject.TargetObject = MapObject.MouseObject;

                #region Shuriken
                if (!Functions.InRange(MapObject.TargetObject.CurrentLocation, User.CurrentLocation, Globals.MagicRange) && User.LibraryWeaponShape == Globals.ShurikenLibraryWeaponShape)
                {

                    GameScene.Game.OutputTime = CEnvir.Now.AddSeconds(1);
                    GameScene.Game.ReceiveChat(string.Format(CEnvir.Language.GameSceneThrowTooFar, Assist.Text("手里剑", "Shuriken")), MessageType.Hint);

                    Stop();

                    return;
                }

                if (User.Horse == HorseType.None && User.LibraryWeaponShape == Globals.ShurikenLibraryWeaponShape && MapObject.TargetObject != null &&
                    (MapObject.TargetObject.Race == ObjectType.Monster || MapObject.TargetObject.Race == ObjectType.Player))
                {

                    if (CEnvir.Now < User.AttackTime)
                    {
                        Stop();

                        return;
                    }


                    if (CEnvir.Now >= User.AttackTime)
                    {
                        MapObject.User.AttemptAction(
                            new ObjectAction
                            (
                                      MirAction.RangeAttack,
                                      Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation),
                                      MapObject.User.CurrentLocation,
                                      MapObject.TargetObject.ObjectID, //Ranged Attack Target ID;
                                      MagicType.Shuriken
                            ));

                        Stop();

                        return;
                    }


                }

                #endregion Shukiran

                if (MapObject.MouseObject.Race == ObjectType.Monster && ((MonsterObject)MapObject.MouseObject).MonsterInfo.AI >= 0) //Check if AI is guard
                {
                    MapObject.MagicObject = MapObject.TargetObject;
                    GameScene.Game.FocusObject = MapObject.MouseObject;
                }
                return;
            }

            MapObject.TargetObject = null;
            GameScene.Game.FocusObject = null;
            //GameScene.Game.OldTargetObjectID = 0;
        }

        /// <summary>A phone's "cut up the corpse" (Alt and a click on a computer): the nearest one beside the player, else ahead.</summary>
        public void PhoneHarvest()
        {
            if (User.Horse != HorseType.None || FishingState != FishingState.None || TamingState != TamingState.None) return;
            if (CEnvir.Now < User.NextActionTime || CEnvir.Now < User.ServerTime || User.ActionQueue.Count != 0) return;
            MapObject body = Objects.Where(ob => ob.Race == ObjectType.Monster && ob.Dead && !ob.Skeleton && Functions.InRange(ob.CurrentLocation, User.CurrentLocation, 1))
                .OrderBy(ob => !_phoneCutBodies.Contains(ob.ObjectID)).ThenBy(ob => Functions.Distance(ob.CurrentLocation, User.CurrentLocation)).LastOrDefault();
            if (body == null)
            {
                GameScene.Game.ReceiveChat(Assist.Text("旁边没有可以挖的尸体，先走到尸体旁边。", "No corpse beside you."), MessageType.Hint);
                return;
            }
            _phoneBody = body;
            _phoneCuts = 0;
            CutPhoneBody();
        }

        // A body gives its meat after three or four cuts: on a computer the key is held, on a phone one touch goes on until it is done.
        private const int PhoneCuts = 8; // a body that keeps its items (the bag is full) must not be cut for ever
        private readonly HashSet<uint> _phoneCutBodies = new(); // gave nothing (most monsters have nothing to cut): the others go first
        private MapObject _phoneBody;
        private int _phoneCuts;

        private void CutPhoneBody()
        {
            MirDirection direction = _phoneBody.CurrentLocation == User.CurrentLocation ? User.Direction : Functions.DirectionFromPoint(User.CurrentLocation, _phoneBody.CurrentLocation);
            _phoneCuts++;
            User.AttemptAction(new ObjectAction(MirAction.Harvest, direction, User.CurrentLocation));
        }

        /// <summary>True while the character is busy with the body a phone's player chose.</summary>
        private bool PhoneCutting(bool stop)
        {
            if (_phoneBody == null) return false;
            if (stop || _phoneCuts >= PhoneCuts || _phoneBody.Skeleton || !_phoneBody.Dead || !Objects.Contains(_phoneBody) || User.Horse != HorseType.None
                || GameScene.Game.AutoHuntActive || !Functions.InRange(_phoneBody.CurrentLocation, User.CurrentLocation, 1))
            {
                if (_phoneCuts >= PhoneCuts) _phoneCutBodies.Add(_phoneBody.ObjectID);
                _phoneBody = null;
                return false;
            }
            if (CEnvir.Now >= User.NextActionTime && CEnvir.Now >= User.ServerTime && User.ActionQueue.Count == 0) CutPhoneBody();
            return true;
        }

        /// <summary>A phone's cast of the rod at the water ahead, or of the lasso at the horse touched; again: stops. True when it began.</summary>
        public bool PhoneFishOrTame()
        {
            if (FishingState != FishingState.None) { FishingState = FishingState.Cancel; return false; }
            if (TamingState != TamingState.None) { TamingState = TamingState.Cancel; return false; }
            if (User.Horse != HorseType.None) return false;
            ItemEffect? weapon = GameScene.Game.Equipment[(int)EquipmentSlot.Weapon]?.Info.ItemEffect;
            if (weapon == ItemEffect.TamingLasso)
            {
                if (MapObject.TargetObject is MonsterObject horse && !horse.Dead && horse.MonsterInfo.AI == 135 && Functions.Distance(User.CurrentLocation, horse.CurrentLocation) <= Globals.TamingDistance)
                {
                    TamingObject = horse;
                    TamingState = TamingState.Cast;
                    return true;
                }
                GameScene.Game.ReceiveChat(Assist.Text("先点一下要套的野马，再靠近一些。", "Tap the wild horse and go nearer."), MessageType.Hint);
                return false;
            }
            if (weapon != ItemEffect.FishingRod || GameScene.Game.Equipment[(int)EquipmentSlot.Armour]?.Info.ItemEffect != ItemEffect.FishingRobe)
            {
                GameScene.Game.ReceiveChat(Assist.Text("钓鱼要拿着鱼竿、穿着钓鱼服；套野马要拿着套马索。", "Hold a rod and wear the robe, or hold a lasso."), MessageType.Hint);
                return false;
            }
            for (int turn = 0; turn < 8; turn++) // where the player looks first
            {
                MirDirection direction = Functions.ShiftDirection(User.Direction, turn);
                for (int far = Globals.MagicRange; far > 0; far--)
                {
                    Point place = Functions.Move(User.CurrentLocation, direction, far);
                    if (!Functions.ValidFishingDistance(Functions.Distance(User.CurrentLocation, place), User.Stats[Stat.ThrowDistance])
                        || Functions.FishingZone(Globals.FishingInfoList, MapInfo, Width, Height, place) == null) continue;
                    FloatLocation = place;
                    FishingDirection = direction;
                    FishingState = FishingState.Cast;
                    return true;
                }
            }
            GameScene.Game.ReceiveChat(Assist.Text("附近没有能钓鱼的水面。", "No water to fish in here."), MessageType.Hint);
            return false;
        }

        private void Stop()
        {
            Functions.Move(Location, MapObject.TargetObject.Direction, 0);
            GameScene.Game.FocusObject = null;
            MapObject.TargetObject = null;
        }
        public override void OnMouseClick(MouseEventArgs e)
        {
            e = GameScene.Game.ToWorldMouseEventArgs(e);
            base.OnMouseClick(e);
            switch (e.Button)
            {
                case MouseButtons.Left:
                    if (GameScene.Game.Observer) return;

                    GameScene.Game.AutoRun = false;
                    if (MapObject.MouseObject == null) return;
                    NPCObject npc = MapObject.MouseObject as NPCObject;
                    if (npc != null)
                    {
                        if (CEnvir.Now <= GameScene.Game.NPCTime) return;

                        GameScene.Game.NPCTime = CEnvir.Now.AddSeconds(1);

                        CEnvir.Enqueue(new C.NPCCall { ObjectID = npc.ObjectID });
                    }
                    break;
                case MouseButtons.Right:
                    GameScene.Game.AutoRun = false;

                    if (User.CurrentAction == MirAction.Standing)
                        GameScene.Game.CanRun = false;

                    if (!CEnvir.Ctrl) return;

                    PlayerObject player = MapObject.MouseObject as PlayerObject;

                    if (player == null || player == MapObject.User) return;
                    if (CEnvir.Now <= GameScene.Game.InspectTime && player.ObjectID == GameScene.Game.InspectID) return;

                    GameScene.Game.InspectTime = CEnvir.Now.AddMilliseconds(2500);
                    GameScene.Game.InspectID = player.ObjectID;
                    CEnvir.Enqueue(new C.Inspect { Index = player.CharacterIndex });
                    break;
            }
        }

        public void CheckCursor()
        {
            MapObject deadObject = null, itemObject = null;

            for (int d = 0; d < 4; d++)
            {
                for (int y = MapLocation.Y - d; y <= MapLocation.Y + d; y++)
                {
                    if (y >= Height) continue;
                    if (y < 0) break;
                    for (int x = MapLocation.X - d; x <= MapLocation.X + d; x++)
                    {
                        if (x >= Width) continue;
                        if (x < 0) break;

                        List<MapObject> list = Cells[x, y].Objects;
                        if (list == null) continue;

                        MapObject cellSelect = null;
                        for (int i = list.Count - 1; i >= 0; i--)
                        {
                            MapObject ob = list[i];

                            if (ob == MapObject.User || ob.Race == ObjectType.Spell || ((x != MapLocation.X || y != MapLocation.Y) && !ob.MouseOver(MouseLocation))) continue;
                            if (Assist.HideCorpse(ob)) continue; // P6-5: a corpse not drawn cannot be pointed at either

                            if (ob.Dead || (ob.Race == ObjectType.Monster && ((MonsterObject)ob).CompanionObject != null))
                            {
                                if (deadObject == null)
                                    deadObject = ob;
                                continue;
                            }
                            if (ob.Race == ObjectType.Item)
                            {
                                if (itemObject == null)
                                    itemObject = ob;
                                continue;
                            }
                            if (x == MapLocation.X && y == MapLocation.Y && !ob.MouseOver(MouseLocation))
                            {
                                if (cellSelect == null)
                                    cellSelect = ob;
                            }
                            else
                            {
                                MapObject.MouseObject = ob;
                                return;
                            }
                        }

                        if (cellSelect != null)
                        {
                            MapObject.MouseObject = cellSelect;
                            return;
                        }
                    }
                }
            }

            if (itemObject is ItemObject item)
                itemObject = GetSelectedLoot(item);

            MapObject mouseOb = deadObject ?? itemObject;

            if (mouseOb == null)
            {
                if ((User.CurrentLocation.X == MapLocation.X && User.CurrentLocation.Y == MapLocation.Y) || User.MouseOver(MouseLocation))
                    mouseOb = User;
            }


            MapObject.MouseObject = mouseOb;
        }

        public void ProcessInput()
        {
            if (GameScene.Game.Observer) return;

            if (User.Dead) User.MagicAction = null; // not cast after the revival
            if (User.Dead || (User.Poison & PoisonType.Paralysis) == PoisonType.Paralysis || (User.Poison & PoisonType.Containment) == PoisonType.Containment || User.Buffs.Any(x => x.Type == BuffType.DragonRepulse)) return; //Para or Frozen??

            if (User.MagicAction != null)
            {
                if (CEnvir.Now < MapObject.User.NextActionTime || MapObject.User.ActionQueue.Count != 0) return;
                if (GameScene.Game.AutoPathMovePending) return; // the last step of the walk first
                if (CEnvir.Now < MapObject.User.ServerTime) return; // still waiting for an answer: AttemptAction would lose the spell

                User.MagicAction.Location = User.CurrentLocation; // it may have waited for a step
                MapObject.User.AttemptAction(User.MagicAction);
                User.MagicAction = null;
                Mining = false;
            }

            bool haselementalhurricane = MapObject.User.VisibleBuffs.ContainsKey(BuffType.ElementalHurricane);

            // Not while the server hunts: it strikes itself.
            // Phase 10: a phone's joystick; while it is pushed the character goes there, whatever it was striking.
            var stick = GameScene.Game.PhoneButtons?.Pushed;

            if (PhoneCutting(stick != null || MapObject.TargetObject != null && !MapObject.TargetObject.Dead)) return;

            if (stick == null && !haselementalhurricane && !GameScene.Game.AutoHuntActive && MapObject.TargetObject != null && !MapObject.TargetObject.Dead && ((MapObject.TargetObject.Race == ObjectType.Monster && string.IsNullOrEmpty(MapObject.TargetObject.PetOwner)) || CEnvir.Shift || Assist.NoShiftAttack(MapButtons) || PhoneButtons.Strikes(MapObject.TargetObject)))
            {
                if (Functions.Distance(MapObject.TargetObject.CurrentLocation, MapObject.User.CurrentLocation) == 1 && CEnvir.Now > User.AttackTime && User.Horse == HorseType.None)
                {
                    MapObject.User.AttemptAction(new ObjectAction(
                        MirAction.Attack,
                        Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation),
                        MapObject.User.CurrentLocation,
                        0, //Ranged Attack Target ID
                        MagicType.None,
                        Element.None));
                    return;
                }
            }

            if (!haselementalhurricane && CEnvir.Now > User.AttackTime && !GameScene.Game.AutoHuntActive && Assist.StabDirection(User) is MirDirection stab)
            {
                User.AttemptAction(new ObjectAction(MirAction.Attack, stab, User.CurrentLocation, 0, MagicType.None, Element.None));
                return;
            }

            //If  auto run

            MirDirection direction = MouseDirection(), best;

            if (GameScene.Game.AutoRun && !haselementalhurricane)
            {
                if (!GameScene.Game.MoveFrame || (User.Poison & PoisonType.WraithGrip) == PoisonType.WraithGrip) return;
                Run(direction);
                return;
            }

            if (stick != null)
            {
                Mining = false;
                AutoCast = false;
                if (FishingState != FishingState.None) FishingState = FishingState.Cancel;
                else if (TamingState != TamingState.None) TamingState = TamingState.Cancel;
                else
                {
                    if (!GameScene.Game.MoveFrame || (User.Poison & PoisonType.WraithGrip) == PoisonType.WraithGrip) return;
                    if (haselementalhurricane)
                    {
                        if (direction != User.Direction)
                            MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, direction, MapObject.User.CurrentLocation));
                    }
                    else Run(direction, !stick.Value.Run);
                    return;
                }
            }
            else if (MouseControl == this)
            {
                switch (MapButtons)
                {
                    case MouseButtons.Left:
                        Mining = false;

                        if (CEnvir.Shift && MapObject.TargetObject == null)
                        {
                            if (FishingState != FishingState.None) return;
                            if (TamingState != TamingState.None) return;

                            if (CEnvir.Now > User.AttackTime && User.Horse == HorseType.None && !haselementalhurricane)
                                MapObject.User.AttemptAction(new ObjectAction(MirAction.Attack, direction, MapObject.User.CurrentLocation, 0, MagicType.None, Element.None));

                            return;
                        }

                        ClientUserItem weap = GameScene.Game.Equipment[(int)EquipmentSlot.Weapon];
                        ClientUserItem armour = GameScene.Game.Equipment[(int)EquipmentSlot.Armour];

                        if (CEnvir.Alt)
                        {
                            if (haselementalhurricane) return;
                            if (User.Horse != HorseType.None) return;
                            if (FishingState != FishingState.None) return;
                            if (TamingState != TamingState.None) return;

                            if (weap?.Info.ItemEffect == ItemEffect.FishingRod && armour?.Info.ItemEffect == ItemEffect.FishingRobe)
                            {
                                FloatLocation = MapLocation;
                                FishingDirection = Functions.DirectionFromPoint(MapObject.User.CurrentLocation, FloatLocation);

                                var distance = Functions.Distance(MapObject.User.CurrentLocation, FloatLocation);

                                if (Functions.FishingZone(Globals.FishingInfoList, MapInfo, Width, Height, FloatLocation) != null && Functions.ValidFishingDistance(distance, User.Stats[Stat.ThrowDistance]))
                                {
                                    FishingState = FishingState.Cast;
                                    break;
                                }
                            }
                            else if (weap?.Info.ItemEffect == ItemEffect.TamingLasso && MapObject.TargetObject is MonsterObject target && !target.Dead && target.MonsterInfo.AI == 135)
                            {
                                var distance = Functions.Distance(MapObject.User.CurrentLocation, target.CurrentLocation);

                                if (distance <= Globals.TamingDistance)
                                {
                                    TamingObject = target;
                                    TamingState = TamingState.Cast;
                                    break;
                                }
                            }
                            else
                            {
                                MapObject.User.AttemptAction(new ObjectAction(MirAction.Harvest, direction, MapObject.User.CurrentLocation));
                                return;
                            }
                        }

                        if (FishingState != FishingState.None)
                        {
                            FishingState = FishingState.Cancel;
                            break;
                        }

                        if (TamingState != TamingState.None)
                        {
                            TamingState = TamingState.Cancel;
                            break;
                        }

                        if (MapLocation == MapObject.User.CurrentLocation)
                        {
                            if (CEnvir.Now <= GameScene.Game.PickUpTime) return;

                            CEnvir.Enqueue(new C.PickUp());
                            GameScene.Game.PickUpTime = CEnvir.Now.AddMilliseconds(250);

                            return;
                        }

                        if (MapObject.MouseObject != null && MapObject.MouseObject.Race != ObjectType.Item && !MapObject.MouseObject.Dead) break;

                        if (!haselementalhurricane && MapInfo.CanMine && weap != null && weap.Info.ItemEffect == ItemEffect.PickAxe)
                        {
                            MiningPoint = Functions.Move(User.CurrentLocation, direction);

                            if (MiningPoint.X >= 0 && MiningPoint.Y >= 0 && MiningPoint.X < Width && MiningPoint.Y < Height && Cells[MiningPoint.X, MiningPoint.Y].Flag)
                            {
                                Mining = true;
                                break;
                            }
                        }

                        if (!CanMove(direction, 1) || haselementalhurricane)
                        {
                            best = MouseDirectionBest(direction, 1);

                            if (best == direction)
                            {
                                if (direction != User.Direction)
                                    MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, direction, MapObject.User.CurrentLocation));
                                return;
                            }

                            direction = best;
                        }

                        if (!haselementalhurricane && GameScene.Game.MoveFrame && (User.Poison & PoisonType.WraithGrip) != PoisonType.WraithGrip)
                            MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, direction, Functions.Move(MapObject.User.CurrentLocation, direction), 1, MagicType.None));
                        return;
                    case MouseButtons.Right:
                        Mining = false;

                        if (FishingState != FishingState.None)
                        {
                            FishingState = FishingState.Cancel;
                            break;
                        }

                        if (TamingState != TamingState.None)
                        {
                            TamingState = TamingState.Cancel;
                            break;
                        }

                        if (MapObject.MouseObject is PlayerObject && MapObject.MouseObject != MapObject.User && CEnvir.Ctrl) break;

                        if (!GameScene.Game.MoveFrame || (User.Poison & PoisonType.WraithGrip) == PoisonType.WraithGrip) break;

                        if (Functions.InRange(MapLocation, MapObject.User.CurrentLocation, 2) || haselementalhurricane)
                        {
                            if (direction != User.Direction)
                                MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, direction, MapObject.User.CurrentLocation));
                            return;
                        }

                        Run(direction);

                        return;
                }
            }

            if (Mining)
            {
                ClientUserItem weap = GameScene.Game.Equipment[(int)EquipmentSlot.Weapon];

                if (MapInfo.CanMine && weap != null && (weap.CurrentDurability > 0 || weap.Info.Durability == 0) && weap.Info.ItemEffect == ItemEffect.PickAxe &&
                    MiningPoint.X >= 0 && MiningPoint.Y >= 0 && MiningPoint.X < Width && MiningPoint.Y < Height && Cells[MiningPoint.X, MiningPoint.Y].Flag &&
                    Functions.Distance(MiningPoint, MapObject.User.CurrentLocation) == 1 && User.Horse == HorseType.None)
                {
                    if (CEnvir.Now > User.AttackTime)
                    {
                        MapObject.User.AttemptAction(new ObjectAction(
                            MirAction.Mining,
                            Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MiningPoint),
                            MapObject.User.CurrentLocation,
                            false));
                    }
                }
                else
                {
                    Mining = false;
                }
            }

            if (FishingState != FishingState.None || AutoCast)
            {
                if (GameScene.Game.Equipment[(int)EquipmentSlot.Costume] != null)
                {
                    FishingState = FishingState.None;
                    AutoCast = false;
                    MapButtons &= ~MouseButtons.Left;
                    GameScene.Game.ReceiveChat(CEnvir.Language.FishingRemoveCostume, MessageType.System);
                    return;
                }

                if (CEnvir.Now > User.AttackTime)
                {
                    if (FishingState == FishingState.Reel)
                    {
                        FishingState = FishingState.None;
                    }
                    else
                    {
                        if (AutoCast)
                        {
                            if (FishingState != FishingState.Cancel) FishingState = FishingState.Cast; // the player has stopped it
                            AutoCast = false;
                        }

                        MapObject.User.AttemptAction(new ObjectAction(MirAction.Fishing, FishingDirection, MapObject.User.CurrentLocation, FishingState, FloatLocation, MapObject.User.FishFound));
                    }
                }

                return;
            }

            if (TamingState != TamingState.None)
            {
                if (MapObject.TargetObject != null)
                {
                    TamingObjectID = MapObject.TargetObject.ObjectID;
                    direction = Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation);
                }

                if (CEnvir.Now > User.AttackTime)
                {
                    MapObject.User.AttemptAction(new ObjectAction(MirAction.Taming, direction, MapObject.User.CurrentLocation, TamingState, TamingObjectID));
                }

                return;
            }

            if (MapObject.TargetObject == null || MapObject.TargetObject.Dead) return;
            // Decision 18: while the server hunts it walks the player; a step of ours would read as "you moved" and stop it.
            if (GameScene.Game.AutoHuntActive) return;
            if ((MapObject.TargetObject.Race == ObjectType.Player || !string.IsNullOrEmpty(MapObject.TargetObject.PetOwner)) && !CEnvir.Shift && !PhoneButtons.Strikes(MapObject.TargetObject)) return;
            if (Functions.InRange(MapObject.TargetObject.CurrentLocation, MapObject.User.CurrentLocation, 1)) return;
            if (Assist.StabPosition(User) != null) return; // 隔位刺杀: stays two cells away between the blows

            direction = Functions.DirectionFromPoint(MapObject.User.CurrentLocation, MapObject.TargetObject.CurrentLocation);

            if (!CanMove(direction, 1) || haselementalhurricane)
            {
                best = DirectionBest(direction, 1, MapObject.TargetObject.CurrentLocation);

                if (best == direction)
                {
                    if (direction != User.Direction)
                        MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, direction, MapObject.User.CurrentLocation));
                    return;
                }
                direction = best;
            }

            if (!haselementalhurricane && GameScene.Game.MoveFrame && (User.Poison & PoisonType.WraithGrip) != PoisonType.WraithGrip)
                MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, direction, Functions.Move(MapObject.User.CurrentLocation, direction), 1, MagicType.None));
        }

        public void Run(MirDirection direction, bool walk = false)
        {
            int steps = 1;

            if (!walk && (GameScene.Game.CanRun || Assist.NoRunUp) && CEnvir.Now >= User.NextRunTime && User.BagWeight <= User.Stats[Stat.BagWeight] && User.WearWeight <= User.Stats[Stat.WearWeight])
            {
                steps++;
                if (User.Horse != HorseType.None)
                    steps++;
            }

            for (int i = 1; i <= steps; i++)
            {
                if (CanMove(direction, i)) continue;

                MirDirection best = MouseDirectionBest(direction, 1);

                if (best == direction)
                {
                    if (i == 1)
                    {
                        if (direction != User.Direction)
                            MapObject.User.AttemptAction(new ObjectAction(MirAction.Standing, direction, MapObject.User.CurrentLocation));
                        return;
                    }

                    steps = i - 1;
                }
                else
                {
                    steps = 1;
                }

                direction = best;
                break;
            }

            MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, direction, Functions.Move(MapObject.User.CurrentLocation, direction, steps), steps, MagicType.None));
        }

        public MirDirection MouseDirectionBest(MirDirection dir, int distance) //22.5 = 16
        {
            Point loc = Functions.Move(MapObject.User.CurrentLocation, dir, distance);

            if (loc.X >= 0 && loc.Y >= 0 && loc.X < Width && loc.Y < Height && !Cells[loc.X, loc.Y].Blocking()) return dir;

            Point localMouse = new Point(MouseLocation.X - GameScene.Game.Location.X, MouseLocation.Y - GameScene.Game.Location.Y);

            PointF c = new PointF(OffSetX * CellWidth + PixelOffsetX + CellWidth / 2F, OffSetY * CellHeight + PixelOffsetY + CellHeight / 2F);
            PointF a = new PointF(c.X, 0);
            PointF b = localMouse;
            float bc = (float)Functions.Distance(c, b);
            float ac = bc;
            b.Y -= c.Y;
            c.Y += bc;
            b.Y += bc;
            double ab = (float)Functions.Distance(b, a);
            double x = (ac * ac + bc * bc - ab * ab) / (2 * ac * bc);
            double angle = Math.Acos(x);

            angle *= 180 / Math.PI;

            if (localMouse.X < c.X) angle = 360 - angle;
            if (GameScene.Game.PhoneButtons?.Pushed is { } stick) angle = stick.Angle;

            MirDirection best = (MirDirection)(angle / 45F);

            if (best == dir)
                best = Functions.ShiftDirection(dir, 1);

            MirDirection next = Functions.ShiftDirection(dir, -((int)best - (int)dir));

            if (CanMove(best, distance))
                return best;

            if (CanMove(next, distance))
                return next;

            return dir;
        }
        public MirDirection DirectionBest(MirDirection dir, int distance, Point targetLocation) //22.5 = 16
        {
            Point loc = Functions.Move(MapObject.User.CurrentLocation, dir, distance);

            if (loc.X >= 0 && loc.Y >= 0 && loc.X < Width && loc.Y < Height && !Cells[loc.X, loc.Y].Blocking()) return dir;


            PointF c = new PointF(MapObject.OffSetX * MapObject.CellWidth + PixelOffsetX + MapObject.CellWidth / 2F, MapObject.OffSetY * MapObject.CellHeight + PixelOffsetY + MapObject.CellHeight / 2F);
            PointF a = new PointF(c.X, 0);
            PointF b = new PointF((targetLocation.X - MapObject.User.CurrentLocation.X + MapObject.OffSetX) * MapObject.CellWidth + PixelOffsetX + MapObject.CellWidth / 2F,
                (targetLocation.Y - MapObject.User.CurrentLocation.Y + MapObject.OffSetY) * MapObject.CellHeight + PixelOffsetY + MapObject.CellHeight / 2F);
            float bc = (float)Functions.Distance(c, b);
            float ac = bc;
            b.Y -= c.Y;
            c.Y += bc;
            b.Y += bc;
            double ab = (float)Functions.Distance(b, a);
            double x = (ac * ac + bc * bc - ab * ab) / (2 * ac * bc);
            double angle = Math.Acos(x);

            angle *= 180 / Math.PI;

            if (b.X < c.X) angle = 360 - angle;

            MirDirection best = (MirDirection)(angle / 45F);

            if (best == dir)
                best = Functions.ShiftDirection(dir, 1);

            MirDirection next = Functions.ShiftDirection(dir, -((int)best - (int)dir));

            if (CanMove(best, distance))
                return best;

            return CanMove(next, distance) ? next : dir;
        }

        /// <summary>P6-8 自动躲避: one step that way, when the cell is free (the usual movement checks apply).</summary>
        public bool StepAway(MirDirection dir)
        {
            if (!CanStep(dir) || !GameScene.Game.MoveFrame) return false;
            if ((User.Poison & (PoisonType.WraithGrip | PoisonType.Paralysis | PoisonType.Containment)) != 0) return false;
            if (User.Buffs.Any(x => x.Type == BuffType.DragonRepulse || x.Type == BuffType.ElementalHurricane)) return false;
            MapObject.User.AttemptAction(new ObjectAction(MirAction.Moving, dir, Functions.Move(MapObject.User.CurrentLocation, dir), 1, MagicType.None));
            return true;
        }

        /// <summary>The next cell that way is free (walls, players, monsters and NPCs block).</summary>
        public bool CanStep(MirDirection dir) => CanMove(dir, 1);

        private bool CanMove(MirDirection dir, int distance)
        {
            for (int i = 1; i <= distance; i++)
            {
                Point loc = Functions.Move(User.CurrentLocation, dir, i);

                if (loc.X < 0 || loc.Y < 0 || loc.X >= Width || loc.Y >= Height) return false;

                if (Cells[loc.X, loc.Y].Blocking())
                    return false;
            }
            return true;
        }

        public MirDirection MouseDirection() //22.5 = 16
        {
            if (GameScene.Game.PhoneButtons?.Pushed is { } stick) return PhoneButtons.DirectionOf(stick.Angle);

            Point localMouse = new Point(MouseLocation.X - GameScene.Game.Location.X, MouseLocation.Y - GameScene.Game.Location.Y);
            PointF p = new PointF((localMouse.X - PixelOffsetX) / (float)CellWidth, (localMouse.Y - PixelOffsetY) / (float)CellHeight);

            //If close proximity then co by co ords 
            if (Functions.InRange(new Point(OffSetX, OffSetY), Point.Truncate(p), 2))
                return Functions.DirectionFromPoint(new Point(OffSetX, OffSetY), Point.Truncate(p));

            PointF c = new PointF(OffSetX * CellWidth + PixelOffsetX + CellWidth / 2F, OffSetY * CellHeight + PixelOffsetY + CellHeight / 2F);
            PointF a = new PointF(c.X, 0);
            PointF b = new PointF(localMouse.X, localMouse.Y);
            float bc = (float)Functions.Distance(c, b);
            float ac = bc;
            b.Y -= c.Y;
            c.Y += bc;
            b.Y += bc;
            float ab = (float)Functions.Distance(b, a);
            double x = (ac * ac + bc * bc - ab * ab) / (2 * ac * bc);
            double angle = Math.Acos(x);

            angle *= 180 / Math.PI;

            if (localMouse.X < c.X) angle = 360 - angle;
            angle += 22.5F;
            if (angle > 360) angle -= 360;


            return (MirDirection)(angle / 45F);
        }

        public void AddObject(MapObject ob)
        {
            TextureValid = false;
            Objects.Add(ob);
            if (ob is ItemObject) groundItemCount++;

            if (ob.CurrentLocation.X < Width && ob.CurrentLocation.Y < Height)
                Cells[ob.CurrentLocation.X, ob.CurrentLocation.Y].AddObject(ob);
        }

        public void RemoveObject(MapObject ob)
        {
            if (!Objects.Remove(ob)) return;

            TextureValid = false;
            if (ob is ItemObject item)
            {
                groundItemCount--;
                focusedLoot.Remove(item);
                if (!HasGroundItems)
                    ClearLootCaches();
            }

            nameOverlayObjects.Remove(ob);
            statusOverlayObjects.Remove(ob);

            if (ob.CurrentLocation.X < Width && ob.CurrentLocation.Y < Height)
                Cells[ob.CurrentLocation.X, ob.CurrentLocation.Y].RemoveObject(ob);
        }

        public bool CanAttack(MapObject ob)
        {
            if (ob == null || ob == User) return false;

            switch (ob.Race)
            {
                case ObjectType.Player:
                    break;
                case ObjectType.Monster:
                    MonsterObject mob = (MonsterObject)ob;

                    if (mob.MonsterInfo.AI < 0) return false;

                    break;
                default:
                    return false;
            }

            return !ob.Dead;
        }

        public void UpdateMapLocation()
        {
            if (User == null) return;

            GameScene.Game.MapControl.MapLocation = new Point((GameScene.Game.MapControl.MouseLocation.X - GameScene.Game.Location.X - PixelOffsetX) / CellWidth - OffSetX + User.CurrentLocation.X,
                                                              (GameScene.Game.MapControl.MouseLocation.Y - GameScene.Game.Location.Y - PixelOffsetY) / CellHeight - OffSetY + User.CurrentLocation.Y);
        }

        public bool HasTarget(Point loc)
        {
            if (loc.X < 0 || loc.Y < 0 || loc.X >= Width || loc.Y >= Height) return false;

            Cell cell = Cells[loc.X, loc.Y];

            if (cell.Objects == null) return false;

            foreach (MapObject ob in cell.Objects)
                if (ob.Blocking) return true;

            return false;
        }

        public bool CanEnergyBlast(MirDirection direction)
        {
            return HasTarget(Functions.Move(MapObject.User.CurrentLocation, direction, 2));
        }

        public bool CanHalfMoon(MirDirection direction)
        {
            if (HasTarget(Functions.Move(MapObject.User.CurrentLocation, Functions.ShiftDirection(direction, -1)))) return true;
            if (HasTarget(Functions.Move(MapObject.User.CurrentLocation, Functions.ShiftDirection(direction, 1)))) return true;
            if (HasTarget(Functions.Move(MapObject.User.CurrentLocation, Functions.ShiftDirection(direction, 2)))) return true;

            return false;
        }

        public bool CanDestructiveSurge(MirDirection direction)
        {
            for (int i = 1; i < 8; i++)
                if (HasTarget(Functions.Move(MapObject.User.CurrentLocation, Functions.ShiftDirection(direction, i)))) return true;

            return false;
        }

        public bool ValidCell(Point location)
        {
            if (location.X < 0 || location.Y < 0 || location.X >= Width || location.Y >= Height) return false;

            return !Cells.Blocked(location.X, location.Y);
        }
        #endregion

        #region IDisposable

        protected override void Dispose(bool disposing)
        {
            ReleaseWorldNames();
            base.Dispose(disposing);

            if (disposing)
            {
                DisposeLoot();
                foreach (MapObject ob in Objects)
                {
                    if (ob is ItemObject item) item.ReleaseLabels();
                    ob.ReleaseOwnLabels();
                }
                _MapInfo = null;
                MapInfoChanged = null;

                _InstanceInfo = null;

                _Animation = 0;
                AnimationChanged = null;

                MapButtons = 0;
                MapLocation = Point.Empty;
                Mining = false;
                MiningPoint = Point.Empty;
                MiningDirection = 0;

                FishingState = FishingState.None;
                FloatLocation = Point.Empty;
                FishingDirection = 0;
                AutoCast = false;

                if (FLayer != null)
                {
                    if (!FLayer.IsDisposed)
                        FLayer.Dispose();

                    FLayer = null;
                }

                if (LLayer != null)
                {
                    if (!LLayer.IsDisposed)
                        LLayer.Dispose();

                    LLayer = null;
                }

                Cells = null;

                Width = 0;
                Height = 0;

                MapInfoObjects.Clear();
                MapInfoObjects = null;

                Objects.Clear();
                Objects = null;

                Effects.Clear();
                Effects = null;
                ViewRangeX = 0;
                ViewRangeY = 0;
                OffSetX = 0;
                OffSetY = 0;

                if (ParticleEffects != null)
                {
                    foreach (var effect in ParticleEffects)
                    {
                        effect.Dispose();
                    }

                    ParticleEffects.Clear();
                    ParticleEffects = null;
                }
            }
        }

        #endregion

        public sealed class Floor : DXControl
        {
            public Floor()
            {
                IsControl = false;
            }

            #region Methods
            public void CheckTexture()
            {
                if (!TextureValid)
                    CreateTexture();
            }

            /// <summary>P8-5: the floor is drawn at the map's scale too, so HD floor tiles keep their detail.</summary>
            protected override int TextureScale => WorldTextureScale;

            protected override void OnClearTexture()
            {
                base.OnClearTexture();

                int scale = TextureSize.Width > DisplayArea.Width ? TextureSize.Width / Math.Max(1, DisplayArea.Width) : 1;
                using (RenderingPipelineManager.PushWorldScale(RenderingPipelineManager.GetCurrentSurface(), scale))
                    DrawTiles();
            }

            private void DrawTiles()
            {
                int minX = Math.Max(0, User.CurrentLocation.X - OffSetX - 4), maxX = Math.Min(GameScene.Game.MapControl.Width - 1, User.CurrentLocation.X + OffSetX + 4);
                int minY = Math.Max(0, User.CurrentLocation.Y - OffSetY - 4), maxY = Math.Min(GameScene.Game.MapControl.Height - 1, User.CurrentLocation.Y + OffSetY + 4);

                for (int y = minY; y <= maxY; y++)
                {
                    if (y < 0) continue;
                    if (y >= GameScene.Game.MapControl.Height) break;

                    int drawY = (y - User.CurrentLocation.Y + OffSetY) * CellHeight + PixelOffsetY - User.MovingOffSet.Y - User.ShakeScreenOffset.Y;

                    for (int x = minX; x <= maxX; x++)
                    {
                        if (x < 0) continue;
                        if (x >= GameScene.Game.MapControl.Width) break;

                        int drawX = (x - User.CurrentLocation.X + OffSetX) * CellWidth + PixelOffsetX - User.MovingOffSet.X - User.ShakeScreenOffset.X;

                        Cell tile = GameScene.Game.MapControl.Cells[x, y];

                        if (y % 2 == 0 && x % 2 == 0)
                        {
                            MirLibrary library;
                            LibraryFile file;

                            if (!Libraries.KROrder.TryGetValue(tile.BackFile, out file)) continue;

                            if (!CEnvir.LibraryList.TryGetValue(file, out library)) continue;

                            library.Draw(tile.BackImage, drawX, drawY, Color.White, false, 1F, ImageType.Image);
                        }
                    }
                }

                for (int y = minY; y <= maxY; y++)
                {
                    int drawY = (y - User.CurrentLocation.Y + OffSetY + 1) * CellHeight + PixelOffsetY - User.MovingOffSet.Y - User.ShakeScreenOffset.Y;

                    for (int x = minX; x <= maxX; x++)
                    {
                        int drawX = (x - User.CurrentLocation.X + OffSetX) * CellWidth + PixelOffsetX - User.MovingOffSet.X - User.ShakeScreenOffset.X;
                        Cell cell = GameScene.Game.MapControl.Cells[x, y];

                        if (!(cell.MiddleAnimationFrame > 1 && cell.MiddleAnimationFrame < 255) &&
                            Libraries.KROrder.TryGetValue(cell.MiddleFile, out LibraryFile file) &&
                            file != LibraryFile.Tilesc &&
                            CEnvir.LibraryList.TryGetValue(file, out MirLibrary library))
                        {
                            int index = cell.MiddleImage - 1;
                            Size size = library.GetSize(index);

                            if (IsCellSized(size))
                                library.Draw(index, drawX, drawY - CellHeight, Color.White, false, 1F, ImageType.Image);
                        }

                        if (!(cell.FrontAnimationFrame > 1 && cell.FrontAnimationFrame < 255) &&
                            Libraries.KROrder.TryGetValue(cell.FrontFile, out file) &&
                            file != LibraryFile.Tilesc &&
                            CEnvir.LibraryList.TryGetValue(file, out library))
                        {
                            int index = cell.FrontImage - 1;
                            Size size = library.GetSize(index);

                            if (IsCellSized(size))
                                library.Draw(index, drawX, drawY - CellHeight, Color.White, false, 1F, ImageType.Image);
                        }
                    }
                }
            }

            public override void Draw()
            {
            }
            protected override void DrawControl()
            {
            }

            #endregion
        }

        public sealed class Light : DXControl
        {
            private const float LightScale = 0.02F;
            private const float BaseLightSize = 0.1F;
            private const float TileLightScaleMultiplier = 30F;
            private const float EffectLightScaleDivisor = 5F;
            private const int TileLightSearchPadding = 15;

            private int _lastLightSignature;

            public Light()
            {
                IsControl = false;
                BackColour = Color.FromArgb(15, 15, 15);
            }

            #region Methods

            public void CheckTexture()
            {
                UpdateAmbientLight();

                if (!ShouldRenderLightLayer())
                {
                    _lastLightSignature = 0;

                    if (TextureValid)
                        DisposeTexture();

                    return;
                }

                // A pipeline reset can briefly leave the shared light texture unavailable.
                // Do not create and cache an incomplete light layer during that window.
                try
                {
                    if (!RenderingPipelineManager.GetLightTexture().IsValid ||
                        RenderingPipelineManager.GetLightTextureSize().IsEmpty)
                        return;
                }
                catch (InvalidOperationException)
                {
                    return;
                }

                int signature = GetLightSignature();

                if (TextureValid && signature == _lastLightSignature)
                    return;

                CreateTexture();
                _lastLightSignature = signature;
            }

            protected override void OnClearTexture()
            {
                base.OnClearTexture();

                MapControl map = GameScene.Game.MapControl;
                UserObject user = MapObject.User;

                if (user.Dead)
                {
                    RenderingPipelineManager.Clear(RenderClearFlags.Target, Color.IndianRed, 0, 0);
                    return;
                }

                bool previousBlendEnabled = RenderingPipelineManager.IsBlending();
                float previousBlendRate = RenderingPipelineManager.GetBlendRate();
                BlendMode previousBlendMode = RenderingPipelineManager.GetBlendMode();

                RenderingPipelineManager.SetBlend(true, 1F, BlendMode.COLORFY);

                RenderTexture lightTexture;
                Size lightSize;

                try
                {
                    lightTexture = RenderingPipelineManager.GetLightTexture();
                    lightSize = RenderingPipelineManager.GetLightTextureSize();
                }
                catch (InvalidOperationException)
                {
                    RenderingPipelineManager.SetBlend(previousBlendEnabled, previousBlendRate, previousBlendMode);
                    return;
                }

                Rectangle lightSource = new Rectangle(0, 0, lightSize.Width, lightSize.Height);

                if ((user.Poison & PoisonType.Abyss) == PoisonType.Abyss)
                {
                    RenderingPipelineManager.Clear(RenderClearFlags.Target, Color.Black, 0, 0);

                    float scale = BaseLightSize + 4 * LightScale;
                    float abyssX = OffSetX * CellWidth + PixelOffsetX + CellWidth / 2F - (lightSize.Width * scale) / 2F;
                    float abyssY = OffSetY * CellHeight + PixelOffsetY - (lightSize.Height * scale) / 2F;

                    DrawLight(lightTexture, lightSource, lightSize, abyssX, abyssY, scale, Color.White);

                    RenderingPipelineManager.SetBlend(previousBlendEnabled, previousBlendRate, previousBlendMode);

                    var abyssEffects = user.CreateMagicEffect(MagicEffect.Abyss);

                    foreach (var effect in abyssEffects)
                    {
                        effect.Draw();
                    }
                    return;
                }

                foreach (MapObject ob in map.Objects)
                {
                    if (!ShouldDrawObjectLight(ob, user))
                        continue;

                    float scale = BaseLightSize + ob.Light * 2 * LightScale;
                    float objectX = (OffSetX + ob.CurrentLocation.X - user.CurrentLocation.X) * CellWidth + PixelOffsetX + ob.MovingOffSet.X - user.MovingOffSet.X + CellWidth / 2F - (lightSize.Width * scale) / 2F;
                    float objectY = (OffSetY + ob.CurrentLocation.Y - user.CurrentLocation.Y) * CellHeight + PixelOffsetY + ob.MovingOffSet.Y - user.MovingOffSet.Y - (lightSize.Height * scale) / 2F;

                    DrawLight(lightTexture, lightSource, lightSize, objectX, objectY, scale, ob.LightColour);
                }

                foreach (MirEffect ob in map.Effects)
                {
                    if (!EffectLightOn(ob)) continue;
                    float frameLight = ob.FrameLight;
                    if (ob is LootEffect && !LootLightVisible(ob, frameLight, lightSize)) continue;

                    if (frameLight > 0)
                    {
                        float scale = BaseLightSize + frameLight * 2 * LightScale / EffectLightScaleDivisor;
                        float effectX = ob.DrawX + CellWidth / 2F - (lightSize.Width * scale) / 2F;
                        float effectY = ob.DrawY + CellHeight / 2F - (lightSize.Height * scale) / 2F;

                        DrawLight(lightTexture, lightSource, lightSize, effectX, effectY, scale, ob.FrameLightColour);
                    }
                }

                int minX = Math.Max(0, user.CurrentLocation.X - OffSetX - TileLightSearchPadding);
                int maxX = Math.Min(map.Width - 1, user.CurrentLocation.X + OffSetX + TileLightSearchPadding);
                int minY = Math.Max(0, user.CurrentLocation.Y - OffSetY - TileLightSearchPadding);
                int maxY = Math.Min(map.Height - 1, user.CurrentLocation.Y + OffSetY + TileLightSearchPadding);

                for (int y = minY; y <= maxY; y++)
                {
                    if (y < 0) continue;
                    if (y >= map.Height) break;

                    int drawY = (y - user.CurrentLocation.Y + OffSetY) * CellHeight + PixelOffsetY - user.MovingOffSet.Y - user.ShakeScreenOffset.Y;

                    for (int x = minX; x <= maxX; x++)
                    {
                        if (x < 0) continue;
                        if (x >= map.Width) break;

                        int drawX = (x - user.CurrentLocation.X + OffSetX) * CellWidth + PixelOffsetX - user.MovingOffSet.X - user.ShakeScreenOffset.X;

                        Cell tile = map.Cells[x, y];

                        if (tile.Light == 0) continue;

                        float scale = BaseLightSize + tile.Light * TileLightScaleMultiplier * LightScale;
                        float tileX = drawX + CellWidth / 2F - (lightSize.Width * scale) / 2F;
                        float tileY = drawY + CellHeight / 2F - (lightSize.Height * scale) / 2F;

                        DrawLight(lightTexture, lightSource, lightSize, tileX, tileY, scale, Color.White);
                    }
                }

                RenderingPipelineManager.SetBlend(previousBlendEnabled, previousBlendRate, previousBlendMode);
            }

            private void DrawLight(RenderTexture lightTexture, Rectangle sourceRectangle, Size lightSize, float topLeftX, float topLeftY, float scale, Color colour)
            {
                float width = lightSize.Width * scale;
                float height = lightSize.Height * scale;

                if (width <= 0 || height <= 0)
                {
                    return;
                }

                RectangleF destination = new RectangleF(topLeftX, topLeftY, width, height);
                RenderingPipelineManager.DrawTexture(lightTexture, sourceRectangle, destination, colour);
            }

            private static bool ShouldDrawObjectLight(MapObject ob, UserObject user)
            {
                if (ob.Race == ObjectType.Spell && !EffectQuality.LastingLight) return false; // settings 技能光效
                return ob.Light > 0 && (!ob.Dead || ob == user || ob.Race == ObjectType.Spell);
            }

            private static bool EffectLightOn(MirEffect effect) => effect is LootEffect || EffectQuality.CastLight;

            private static bool LootLightVisible(MirEffect effect, float frameLight, Size lightSize)
            {
                if (frameLight <= 0) return false;
                float scale = BaseLightSize + frameLight * 2 * LightScale / EffectLightScaleDivisor;
                float width = lightSize.Width * scale, height = lightSize.Height * scale;
                return new RectangleF(effect.DrawX + CellWidth / 2F - width / 2,
                    effect.DrawY + CellHeight / 2F - height / 2, width, height)
                    .IntersectsWith(new RectangleF(PointF.Empty, GameScene.Game.MapControl.Size));
            }

            public void UpdateLights()
            {
                UpdateAmbientLight();
                TextureValid = false;
            }

            private void UpdateAmbientLight()
            {
                switch (GameScene.Game.MapControl.MapInfo.Light)
                {
                    case LightSetting.Default:
                        byte shading = (byte)(255 * GameScene.Game.DayTime);
                        BackColour = Color.FromArgb(shading, shading, shading);
                        Visible = true;
                        break;
                    case LightSetting.Night:
                        BackColour = Color.FromArgb(15, 15, 15);
                        Visible = true;
                        break;
                    case LightSetting.Twilight:
                        BackColour = Color.FromArgb(100, 100, 100);
                        Visible = true;
                        break;
                    case LightSetting.Light:
                        BackColour = Color.FromArgb(255, 255, 255);
                        Visible = true;
                        break;
                }

                if (Assist.Bright) // P6-1 大补帖 免蜡烛: always as light as day
                    BackColour = Color.FromArgb(255, 255, 255);

                if (MapObject.User != null && (MapObject.User.Poison & PoisonType.Abyss) == PoisonType.Abyss)
                {
                    BackColour = Color.FromArgb(15, 15, 15);
                    Visible = false;
                }
            }

            private static bool ShouldRenderLightLayer()
            {
                MapControl map = GameScene.Game.MapControl;
                UserObject user = MapObject.User;

                if (user != null && (user.Dead || (user.Poison & PoisonType.Abyss) == PoisonType.Abyss))
                    return true;

                Light lightLayer = map.LLayer;

                if (map.MapInfo.Light == LightSetting.Light)
                    return false;

                return lightLayer.BackColour.R < 255 || lightLayer.BackColour.G < 255 || lightLayer.BackColour.B < 255;
            }

            private static int GetLightSignature()
            {
                unchecked
                {
                    int hash = 17;
                    MapControl map = GameScene.Game.MapControl;
                    UserObject user = MapObject.User;

                    hash = hash * 31 + map.Size.Width;
                    hash = hash * 31 + map.Size.Height;
                    hash = hash * 31 + (int)map.MapInfo.Light;
                    hash = hash * 31 + map.LLayer.BackColour.ToArgb();
                    hash = hash * 31 + user.CurrentLocation.X;
                    hash = hash * 31 + user.CurrentLocation.Y;
                    hash = hash * 31 + user.MovingOffSet.X;
                    hash = hash * 31 + user.MovingOffSet.Y;
                    hash = hash * 31 + user.ShakeScreenOffset.X;
                    hash = hash * 31 + user.ShakeScreenOffset.Y;
                    hash = hash * 31 + user.Light;
                    hash = hash * 31 + user.LightColour.ToArgb();
                    hash = hash * 31 + (int)user.Poison;

                    foreach (MapObject ob in map.Objects)
                    {
                        if (!ShouldDrawObjectLight(ob, user))
                            continue;

                        hash = hash * 31 + ob.ObjectID.GetHashCode();
                        hash = hash * 31 + ob.CurrentLocation.X;
                        hash = hash * 31 + ob.CurrentLocation.Y;
                        hash = hash * 31 + ob.MovingOffSet.X;
                        hash = hash * 31 + ob.MovingOffSet.Y;
                        hash = hash * 31 + ob.Light;
                        hash = hash * 31 + ob.LightColour.ToArgb();
                        hash = hash * 31 + (ob.Dead ? 1 : 0);
                    }

                    foreach (MirEffect effect in map.Effects)
                    {
                        if (!EffectLightOn(effect)) continue;
                        float frameLight = effect.FrameLight;
                        if (frameLight <= 0)
                            continue;
                        if (effect is LootEffect && !LootLightVisible(effect, frameLight, RenderingPipelineManager.GetLightTextureSize())) continue;

                        hash = hash * 31 + effect.DrawX;
                        hash = hash * 31 + effect.DrawY;
                        hash = hash * 31 + (int)(frameLight * 100);
                        hash = hash * 31 + effect.FrameLightColour.ToArgb();
                    }

                    return hash;
                }
            }
            protected override void DrawControl()
            {
            }

            public override void Draw()
            {
            }
            #endregion
        }
    }

    public sealed class Cell
    {
        public int BackFile;
        public int BackImage;

        public int MiddleFile;
        public int MiddleImage;

        public int FrontFile;
        public int FrontImage;

        public int FrontAnimationFrame { get; set; }
        public int FrontAnimationTick { get; set; }
        public int FrontAnimationCount => FrontAnimationFrame & FrontFrameMask;
        public bool FrontAnimationBlend => (FrontAnimationFrame & FrontBlendBit) != 0;

        public int MiddleAnimationFrame { get; set; }
        public int MiddleAnimationTick { get; set; }
        public int MiddleAnimationCount => MiddleAnimationFrame & MiddleFrameMask;
        public bool MiddleAnimationBlend => (MiddleAnimationFrame & MiddleBlendBit) != 0;

        public int Light;

        public bool Flag;

        // --- FRONT ANIMATION ENCODING ---
        public const int FrontFrameMask = 0x0F; // lower 4 bits = frame count
        public const int FrontBlendBit = 0x80;  // bit 7 = blend flag

        // --- MIDDLE ANIMATION ENCODING ---
        public const int MiddleFrameMask = 0x0F; // lower 4 bits = frame count
        public const int MiddleBlendBit = 0x80;  // bit 7 = blend flag

        public MirLibrary MiddleLibrary;
        public MirLibrary FrontLibrary;
        public bool LibrariesLoaded;

        public List<MapObject> Objects;
        public int ObjectVersion { get; private set; }

        public bool Blocking()
        {
            if (Objects != null)
            {
                foreach (MapObject ob in Objects)
                    if (ob.Blocking) return true;
            }

            return Flag;
        }

        public void AddObject(MapObject ob)
        {
            if (Objects == null)
                Objects = new List<MapObject>();
            ObjectVersion++;

            if (ob.Race == ObjectType.Spell)
                Objects.Insert(0, ob);
            else
                Objects.Add(ob);

            ob.CurrentCell = this;
        }

        public void RemoveObject(MapObject ob)
        {
            Objects.Remove(ob);
            ObjectVersion++;

            if (Objects.Count == 0)
                Objects = null;

            ob.CurrentCell = null;
        }
    }

}
