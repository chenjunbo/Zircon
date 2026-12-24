namespace Library.Network.GeneralPackets
{
    public sealed class Connected : Packet { }
    public sealed class Ping : Packet { }
    public sealed class CheckVersion : Packet
    {
    }
    public sealed class Version : Packet
    {
        public byte[] ClientHash { get; set; }
    }
    public sealed class GoodVersion : Packet
    {
        public byte[] DatabaseKey { get; set; }
        public string SystemDatabaseVersion { get; set; }
    }
    public sealed class PingResponse : Packet
    {
        public int Ping { get; set; }
    }

    public sealed class Disconnect : Packet
    {
        public DisconnectReason Reason { get; set; }
        /// <summary>P2-16: with <see cref="DisconnectReason.WrongVersion"/>, where the Launcher downloads the patch (the
        /// Windows patch; other systems add their folder, e.g. osx-arm64/). Empty: the Launcher's own setting.
        /// Added last: older clients ignore it, and reading an older server's packet leaves it null.</summary>
        public string UpdateUrl { get; set; }
    }
}
