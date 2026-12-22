using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

/// <summary>
/// A minimal HTTP receiver on 127.0.0.1 for the webhook checks (P2-9): records each POST and answers with Status.
/// Plain TcpListener, so it needs no URL reservation or admin rights.
/// </summary>
sealed class HookReceiver : IAsyncDisposable
{
    public sealed record Event(string Type, string Body, string ContentType, JsonElement Json, DateTime At);

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<Event> _events = new();
    private Task _loop = Task.CompletedTask;

    public string Url { get; }
    public int Status { get; set; } = 200;
    public IReadOnlyList<Event> Events => _events.ToArray();

    private HookReceiver()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/hook";
    }

    public static Task<HookReceiver> StartAsync()
    {
        var r = new HookReceiver();
        r._loop = Task.Run(r.AcceptLoop);
        return Task.FromResult(r);
    }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch { return; }
            _ = Task.Run(() => Handle(client));
        }
    }

    private async Task Handle(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var buffer = new List<byte>();
                var one = new byte[4096];
                int headerEnd = -1;
                while (headerEnd < 0)
                {
                    int n = await stream.ReadAsync(one, _stop.Token);
                    if (n == 0) return;
                    buffer.AddRange(one.AsSpan(0, n).ToArray());
                    headerEnd = IndexOf(buffer, "\r\n\r\n"u8.ToArray());
                }
                string head = Encoding.ASCII.GetString(buffer.GetRange(0, headerEnd).ToArray());
                var headers = head.Split("\r\n").Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2)
                    .ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
                int length = headers.TryGetValue("Content-Length", out var cl) ? int.Parse(cl) : 0;
                while (buffer.Count - headerEnd - 4 < length)
                {
                    int n = await stream.ReadAsync(one, _stop.Token);
                    if (n == 0) break;
                    buffer.AddRange(one.AsSpan(0, n).ToArray());
                }
                string body = Encoding.UTF8.GetString(buffer.GetRange(headerEnd + 4, Math.Min(length, buffer.Count - headerEnd - 4)).ToArray());
                if (head.StartsWith("POST "))
                {
                    var json = JsonDocument.Parse(body).RootElement.Clone();
                    _events.Enqueue(new Event(json.GetProperty("eventType").GetString() ?? "", body,
                        headers.TryGetValue("Content-Type", out var ct) ? ct : "", json, DateTime.UtcNow));
                }
                string reply = $"HTTP/1.1 {Status} {(Status == 200 ? "OK" : "Error")}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(reply), _stop.Token);
            }
            catch { }
        }
    }

    private static int IndexOf(List<byte> data, byte[] pattern)
    {
        for (int i = 0; i + pattern.Length <= data.Count; i++)
        {
            int j = 0;
            while (j < pattern.Length && data[i + j] == pattern[j]) j++;
            if (j == pattern.Length) return i;
        }
        return -1;
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        try { await _loop; } catch { }
    }
}
