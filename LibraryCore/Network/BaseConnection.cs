using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using G = Library.Network.GeneralPackets;

namespace Library.Network
{
    public abstract class BaseConnection
    {
        public static Dictionary<string, DiagnosticValue> Diagnostics = new Dictionary<string, DiagnosticValue>();
        public static Dictionary<(Type ConnectionType, Type PacketType), MethodInfo> PacketMethods = new Dictionary<(Type ConnectionType, Type PacketType), MethodInfo>();
        private static readonly object PacketMethodsLock = new object();
        public static bool Monitor;

        public bool Connected { get; set; }
        protected bool Sending { get; set; }

        public int TotalBytesSent { get; set; }
        public int TotalBytesReceived { get; set; }
        public int TotalPacketsProcessed { get; set; }

        public bool AdditionalLogging;

        protected TcpClient Client;

        public DateTime TimeConnected { get; set; }
        public TimeSpan Duration => Time.Now - TimeConnected;

        protected abstract TimeSpan TimeOutDelay { get; }
        public DateTime TimeOutTime { get; set; }

        private readonly object _timeLock = new object();
        private volatile bool _disconnecting;
        public bool Disconnecting
        {
            get { return _disconnecting; }
            set
            {
                lock (_timeLock) // or a receive that ends now could give it the long time again
                {
                    if (_disconnecting == value) return;
                    _disconnecting = value;
                    TimeOutTime = Time.Now.AddSeconds(2);
                }
            }
        }

        public ConcurrentQueue<Packet> ReceiveList = new ConcurrentQueue<Packet>();
        public ConcurrentQueue<Packet> SendList = new ConcurrentQueue<Packet>();
        private byte[] _rawData = new byte[8 * 1024];
        private readonly byte[] _received = new byte[8 * 1024];
        private int _rawCount;

        public EventHandler<Exception> OnException;

        protected BaseConnection(TcpClient client)
        {
            Client = client;
            Client.NoDelay = true;

            Connected = true;
            TimeConnected = Time.Now;

            TotalPacketsProcessed = 0;
        }

        /// <summary>The longest packet the other side may send; a longer one (or a nonsense length) ends the connection.</summary>
        protected virtual int MaxPacketLength => 256 * 1024 * 1024;
        /// <summary>Whether this side ever reads such a packet; another kind ends the connection before anything of it is read.</summary>
        protected virtual bool Takes(Type packet) => true;

        // On a thread of its own: with data always waiting, the first round would hold up whoever made the connection.
        protected void BeginReceive() => ThreadPool.QueueUserWorkItem(_ => ReceiveNext());

        /// <summary>
        /// Receives until there is nothing waiting. A receive that finds data waiting ends at once and calls back on this same
        /// stack: starting the next one from there would go deeper with each, until the program dies (it cannot be caught).
        /// </summary>
        private void ReceiveNext()
        {
            try
            {
                while (true)
                {
                    TcpClient client = Client;
                    if (!Connected || Disconnecting || client is not { Connected: true }) return;
                    IAsyncResult result = client.Client.BeginReceive(_received, 0, _received.Length, SocketFlags.None, ReceiveData, null);
                    if (!result.CompletedSynchronously || !Received(result)) return;
                }
            }
            catch (Exception ex)
            {
                if (AdditionalLogging)
                    Report(ex);
                Disconnecting = true;
            }
        }
        private void ReceiveData(IAsyncResult result)
        {
            if (!result.CompletedSynchronously && Received(result)) ReceiveNext();
        }

        /// <summary>Takes what came in; false: no more is to be read.</summary>
        private bool Received(IAsyncResult result)
        {
            try
            {
                if (!Connected) return false;

                Socket socket = Client?.Client;
                if (socket == null) return false; // disconnected meanwhile
                int dataRead = socket.EndReceive(result);

                if (dataRead == 0)
                {
                    Disconnecting = true;
                    return false;
                }

                TotalBytesReceived += dataRead;

                UpdateTimeOut();

                byte[] raw = _rawData;
                ConcurrentQueue<Packet> list = ReceiveList;
                if (raw == null || list == null) return false;
                if (raw.Length - _rawCount < dataRead)
                {
                    byte[] larger = new byte[Math.Max(_rawCount + dataRead, raw.Length * 2)];
                    Buffer.BlockCopy(raw, 0, larger, 0, _rawCount);
                    _rawData = raw = larger;
                }
                Buffer.BlockCopy(_received, 0, raw, _rawCount, dataRead);
                _rawCount += dataRead;

                int at = 0;
                Packet p;
                while ((p = Packet.ReceivePacket(raw, at, _rawCount - at, MaxPacketLength, out int used, Takes)) != null)
                {
                    at += used;
                    list.Enqueue(p);
                    TotalPacketsProcessed++;
                }
                if (at > 0)
                {
                    _rawCount -= at;
                    Buffer.BlockCopy(raw, at, raw, 0, _rawCount);
                    if (raw.Length > 64 * 1024 && _rawCount < 4 * 1024) // a large one is over: give the memory back
                    {
                        byte[] smaller = new byte[8 * 1024];
                        Buffer.BlockCopy(raw, 0, smaller, 0, _rawCount);
                        _rawData = smaller;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                try { ReceiveFailed(ex); } catch { } // on a pool thread nothing may get out
                Disconnecting = true;
                return false;
            }
        }

        /// <summary>Tells about an error; writing it down (a full disk, say) must not become an error of its own.</summary>
        protected void Report(Exception ex)
        {
            try { OnException?.Invoke(this, ex); } catch { }
        }

        private DateTime _sendStarted;
        /// <summary>How long one piece (<see cref="PieceSize"/>) may take before the other side counts as not reading.</summary>
        private static readonly TimeSpan StuckSending = TimeSpan.FromMinutes(2);
        private const int PieceSize = 64 * 1024;
        private readonly object _sendLock = new object();
        private byte[] _outgoing, _farewell;
        private int _outgoingAt;
        private DateTime _farewellBy; // a good-bye waits behind other data: so long the connection stays open for it
        /// <summary>How much is made ready at once; the rest waits its turn, so one that reads slowly takes neither time nor memory.</summary>
        private const int SendAtOnce = 1024 * 1024;

        /// <summary>A packet could not be handled (an error in the program or a made-up packet). True: this connection was dealt with and the program goes on.</summary>
        protected virtual bool PacketFailed() => false;

        /// <summary>Receiving or reading a packet failed (the connection is then closed).</summary>
        protected virtual void ReceiveFailed(Exception ex)
        {
            if (AdditionalLogging)
                OnException(this, ex);
        }
        private void BeginSend(List<byte> data)
        {
            if (!Connected || data.Count == 0) return;

            lock (_sendLock)
            {
                _outgoing = data.ToArray();
                _outgoingAt = 0;
                Sending = true;
            }
            TotalBytesSent += data.Count;
            SendNext();
            UpdateTimeOut();
        }

        /// <summary>Sends piece after piece (so that a slow line shows progress), without going deeper on the stack: see <see cref="ReceiveNext"/>.</summary>
        private void SendNext()
        {
            try
            {
                while (true)
                {
                    _sendStarted = Time.Now;
                    IAsyncResult result = Client.Client.BeginSend(_outgoing, _outgoingAt, Math.Min(PieceSize, _outgoing.Length - _outgoingAt), SocketFlags.None, SendData, null);
                    if (!result.CompletedSynchronously || !Sent(result)) return;
                }
            }
            catch (Exception ex) { SendFailed(ex); }
        }
        private void SendData(IAsyncResult result)
        {
            if (!result.CompletedSynchronously && Sent(result)) SendNext();
        }

        /// <summary>One piece is out; false: that was the last.</summary>
        private bool Sent(IAsyncResult result)
        {
            try
            {
                int count = Client.Client.EndSend(result);
                UpdateTimeOut();
                lock (_sendLock)
                {
                    _outgoingAt += count;
                    if (_outgoingAt < _outgoing.Length) return true;
                    _outgoing = _farewell;
                    _outgoingAt = 0;
                    _farewell = null;
                    if (_outgoing != null) return true;
                    Sending = false;
                    return false;
                }
            }
            catch (Exception ex)
            {
                SendFailed(ex);
                return false;
            }
        }
        private void SendFailed(Exception ex)
        {
            if (AdditionalLogging)
                Report(ex);
            Disconnecting = true;
            Sending = false;
        }
        public virtual void Enqueue(Packet p)
        {
            if (!Connected || p == null) return;

            SendList.Enqueue(p);
        }

        public abstract void TryDisconnect();

        public virtual void Disconnect()
        {
            if (!Connected) return;

            Connected = false;

            SendList = null;
            ReceiveList = null;
            _rawData = null;

            Client.Client.Dispose();
            Client = null;
        }

        public abstract void TrySendDisconnect(Packet p);

        public virtual void SendDisconnect(Packet p)
        {
            if (!Connected || Disconnecting)
            {
                Disconnecting = true;
                return;
            }

            List<byte> data = new List<byte>();

            data.AddRange(p.GetPacketBytes());

            BeginSendDisconnect(data);
        }
        private void BeginSendDisconnect(List<byte> data)
        {
            if (!Connected || data.Count == 0) return;

            if (Disconnecting) return;

            Disconnecting = true;
            TotalBytesSent += data.Count;
            lock (_sendLock)
            {
                if (Sending) // never into the middle of a packet
                {
                    _farewell = data.ToArray();
                    _farewellBy = Time.Now.AddSeconds(15);
                    return;
                }
                _outgoing = data.ToArray();
                _outgoingAt = 0;
                Sending = true;
            }
            SendNext();
        }

        public virtual void Process()
        {
            // The other side closed right after saying why: the reason may still be waiting here.
            if (Disconnecting && Connected && ReceiveList is { IsEmpty: false })
            {
                Packet reason = null;
                while (ReceiveList.TryDequeue(out Packet waiting))
                    if (waiting is G.Disconnect) reason = waiting;
                if (reason != null) ProcessPacket(reason);
                if (!Connected) return;
            }

            if (Client == null || !Client.Connected)
            {
                TryDisconnect();
                return;
            }

            // Only what is there now: who sends faster than it is worked off must not hold up everybody else.
            int left = ReceiveList.Count;
            while (left-- > 0 && ReceiveList is { IsEmpty: false } && !Disconnecting) // a packet may end the connection, which clears the lists
            {
                try
                {
                    Packet p;
                    if (!ReceiveList.TryDequeue(out p)) continue;

                    ProcessPacket(p);
                }
                catch (NotImplementedException ex)
                {
                    Report(ex);
                    Disconnecting = true;
                }
                catch (Exception ex)
                {
                    Report(ex);
                    if (!PacketFailed()) throw;
                    if (!Connected) return;
                }
            }

            if (!Connected) return;

            if (Time.Now >= TimeOutTime)
            {
                if (!Disconnecting)
                    TrySendDisconnect(new G.Disconnect { Reason = DisconnectReason.TimedOut });
                else if (!Sending || Time.Now >= _farewellBy)
                    TryDisconnect();

                return;
            }

            if (!Disconnecting && Sending)
            {
                if (Time.Now >= _sendStarted + StuckSending) // the other side does not read, whatever it sends itself
                {
                    TryDisconnect();
                    return;
                }
                UpdateTimeOut();
            }

            if (SendList.IsEmpty || Sending) return;

            List<byte> data = new List<byte>();
            while (!SendList.IsEmpty && data.Count < SendAtOnce)
            {
                Packet p;

                if (!SendList.TryDequeue(out p)) continue;

                if (p == null) continue;

                try
                {
                    byte[] bytes = p.GetPacketBytes();

                    data.AddRange(bytes);
                }
                catch (Exception ex)
                {
                    Report(ex);
                    Disconnecting = true;
                    return;
                }


                if (!Monitor) continue;

                DiagnosticValue value;
                Type type = p.GetType();

                if (!Diagnostics.TryGetValue(type.FullName, out value))
                    Diagnostics[type.FullName] = value = new DiagnosticValue { Name = type.FullName };

                value.Count++;
                value.TotalSize += p.Length;

                if (p.Length > value.LargestSize)
                    value.LargestSize = p.Length;
            }

            BeginSend(data);
        }

        private void ProcessPacket(Packet p)
        {
            if (p == null || p is UnknownPacket) return;

            DateTime start = Time.Now;

            Type connectionType = GetType();
            (Type ConnectionType, Type PacketType) key = (connectionType, p.PacketType);

            MethodInfo info;
            lock (PacketMethodsLock)
            {
                if (!PacketMethods.TryGetValue(key, out info))
                {
                    info = connectionType.GetMethod("Process", new[] { p.PacketType });
                    if (info != null)
                        PacketMethods[key] = info;
                }
            }

            if (info == null)
            {
                ProcessUnhandledPacket(p);
                return;
            }

            info.Invoke(this, new object[] { p });

            if (!Monitor) return;

            TimeSpan execution = Time.Now - start;
            DiagnosticValue value;

            if (!Diagnostics.TryGetValue(p.PacketType.FullName, out value))
                Diagnostics[p.PacketType.FullName] = value = new DiagnosticValue { Name = p.PacketType.FullName };

            value.Count++;
            value.TotalTime += execution;
            value.TotalSize += p.Length;

            if (execution > value.LargestTime)
                value.LargestTime = execution;

            if (p.Length > value.LargestSize)
                value.LargestSize = p.Length;
        }

        protected virtual void ProcessUnhandledPacket(Packet p)
        {
            throw new NotImplementedException($"Not Implemented Exception: Method Process({p.PacketType}).");
        }

        public void UpdateTimeOut()
        {
            lock (_timeLock)
            {
                if (_disconnecting) return;

                TimeOutTime = Time.Now + TimeOutDelay;
            }
        }
    }


    public class DiagnosticValue
    {
        public string Name { get; set; }
        public TimeSpan TotalTime { get; set; }
        public TimeSpan LargestTime { get; set; }
        public int Count { get; set; }
        public long TotalSize { get; set; }
        public long LargestSize { get; set; }

        public long TotalTicks => TotalTime.Ticks;
        public long TotalMilliseconds => TotalTicks / TimeSpan.TicksPerMillisecond;

        public long LargestTicks => LargestTime.Ticks;
        public long LargestMilliseconds => LargestTicks / TimeSpan.TicksPerMillisecond;
    }
}
