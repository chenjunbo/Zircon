using System;
using System.Drawing;
using System.Numerics;

namespace Shared.Rendering
{
    public static partial class RenderingPipelineManager
    {
        // P8-5: the world (map, characters, monsters, skills) is drawn into one map texture that is then stretched to the
        // window. At its logical size the 2x HD art would be shrunk back to the old detail, so while HD art is shown the map
        // texture is made Scale times bigger and every draw into it (or into the scratch surface players are built on) is
        // scaled by the same amount. Callers keep drawing in logical pixels.
        // The scratch texture gets the same texel scale meanwhile, so the players composited on it are read back at it.
        private static object _worldSurface, _worldScratch;
        private static RenderTexture _worldScratchTexture;
        private static int _worldScale = 1;
        // Other targets the world is drawn into meanwhile (the see-through player behind tiles: OccludedComposite).
        private static readonly System.Collections.Generic.List<object> _worldExtra = new();

        /// <summary>While the world is drawn at <see cref="WorldScale"/>, draws into <paramref name="surface"/> are scaled too.</summary>
        internal static void AddWorldSurface(RenderSurface surface) { if (_worldSurface != null && surface.IsValid) _worldExtra.Add(surface.NativeHandle); }
        internal static void RemoveWorldSurface(RenderSurface surface) { if (surface.IsValid) _worldExtra.Remove(surface.NativeHandle); }

        /// <summary>The scale of the world surfaces while the world is being drawn, otherwise 1.</summary>
        public static int WorldScale => _worldSurface != null ? _worldScale : 1;

        private static bool IsWorldScaledSurface
        {
            get
            {
                if (_worldSurface == null || _activePipeline == null) return false;
                object current = _activePipeline.GetCurrentSurface().NativeHandle;
                if (ReferenceEquals(current, _worldSurface) || ReferenceEquals(current, _worldScratch)) return true;
                foreach (object extra in _worldExtra)
                    if (ReferenceEquals(current, extra)) return true;
                return false;
            }
        }

        /// <summary>
        /// Scales draws into <paramref name="world"/> and the scratch surface by <paramref name="scale"/> until disposed.
        /// Call it with <paramref name="world"/> bound, so the scratch surface is sized for it.
        /// </summary>
        public static IDisposable PushWorldScale(RenderSurface world, int scale)
        {
            if (_activePipeline == null || !world.IsValid || scale <= 1 || _worldSurface != null) return null;
            _worldScratch = _activePipeline.GetScratchSurface().NativeHandle;
            _worldScratchTexture = _activePipeline.GetScratchTexture();
            SetTexelScale(_worldScratchTexture, scale);
            _worldSurface = world.NativeHandle;
            _worldScale = scale;
            return new WorldScaleScope();
        }

        private sealed class WorldScaleScope : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                FlushSprite();
                if (_worldScratchTexture.IsValid) _texelScales.Remove(_worldScratchTexture.NativeHandle);
                _worldScratchTexture = default;
                _worldSurface = null;
                _worldScratch = null;
                _worldExtra.Clear();
                _worldScale = 1;
            }
        }

        /// <summary>The world scale of the surface being drawn into (1 outside the world or off HD).</summary>
        internal static int CurrentWorldScale => IsWorldScaledSurface ? _worldScale : 1;

        /// <summary>
        /// An outline <paramref name="thickness"/> (logical pixels) as the pipelines need it: in the texture's texels (for
        /// the shader and the UV padding) and in the units of the quad before its transform (the target's pixels for a
        /// destination-rectangle draw, the source's texels for a transformed one).
        /// </summary>
        internal static (float Texels, float Geometry) OutlineThickness(float thickness, object texture, bool transformed)
        {
            int texelScale = texture != null && _texelScales.TryGetValue(texture, out var box) ? box.Value : 1;
            float texels = thickness * texelScale;
            return (texels, transformed ? texels : thickness * CurrentWorldScale);
        }

        private static bool TryMapWorld(ref RectangleF destination)
        {
            if (!IsWorldScaledSurface) return false;
            int s = _worldScale;
            destination = new RectangleF(destination.X * s, destination.Y * s, destination.Width * s, destination.Height * s);
            return true;
        }

        private static bool TryMapWorld(ref Matrix3x2 transform)
        {
            if (!IsWorldScaledSurface) return false;
            transform *= Matrix3x2.CreateScale(_worldScale);
            return true;
        }
    }
}
