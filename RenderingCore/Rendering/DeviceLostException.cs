using System;

namespace Shared.Rendering
{
    /// <summary>The graphics card was reset (driver update, a hang): everything made on it is gone and must be made again.</summary>
    public sealed class DeviceLostException : InvalidOperationException
    {
        public DeviceLostException(string message) : base(message) { }
    }
}
