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
    }

    // P1-23: client game data updates over the game connection (see Library.ClientDataReceiver).
    /// <summary>Client → server: the hashes of the client's System.db (SystemDbFile.Fingerprint), empty when it has none.</summary>
    public sealed class ClientDataRequest : Packet
    {
        public ClientDataRequest() { ObserverPacket = false; }
        public string Fingerprint { get; set; }
    }
    /// <summary>Server → client: one piece of the changed tables (Delta) or of the whole file. Total 0: not available.</summary>
    public sealed class ClientDataPart : Packet
    {
        public ClientDataPart() { ObserverPacket = false; }
        public string DataVersion { get; set; }
        public bool Delta { get; set; }
        public string ContentSha256 { get; set; }
        public int Offset { get; set; }
        public int Total { get; set; }
        public byte[] Data { get; set; }
    }
    /// <summary>Server → online clients: the game data was saved with a new version.</summary>
    public sealed class ClientDataAvailable : Packet
    {
        public ClientDataAvailable() { ObserverPacket = false; }
        public string DataVersion { get; set; }
    }
}
