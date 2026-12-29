using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Library;
using Library.Network;
using G = Library.Network.GeneralPackets;
using S = Library.Network.ServerPackets;

/// <summary>Two ends of the game's own connection code, talking to each other without a game: for much data at once and for ends that misbehave.</summary>
sealed class PipeConnection : BaseConnection
{
    public readonly IncrementalHash Hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    public int Parts;
    public bool GotFarewell;
    public Exception? Error;

    public PipeConnection(TcpClient client) : base(client) { OnException += (o, e) => Error = e; UpdateTimeOut(); BeginReceive(); }

    protected override TimeSpan TimeOutDelay => TimeSpan.FromSeconds(20);
    protected override void ReceiveFailed(Exception ex) { if (ex is not (SocketException or ObjectDisposedException)) Error = ex; }
    public override void TryDisconnect() => Disconnect();
    public override void TrySendDisconnect(Packet p) => SendDisconnect(p);
    public void Process(S.ZClientDataPart p) { Hash.AppendData(p.Data); Parts++; }
    public void Process(G.Disconnect p) => GotFarewell = true;

    public static async Task<(PipeConnection A, PipeConnection B)> PairAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var client = new TcpClient();
            var accept = listener.AcceptTcpClientAsync();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            return (new PipeConnection(await accept), new PipeConnection(client));
        }
        finally { listener.Stop(); }
    }
}
