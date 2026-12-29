using System;
using System.IO;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Client.Platform
{
    /// <summary>
    /// P11-4/8: audio engines that play music from its .wav file, a piece at a time. The game's music files are 28 to 41 MB of
    /// plain samples, more than all pictures on the screen: they are never held in memory whole.
    /// </summary>
    public interface IMusicStreaming
    {
        /// <summary>Null when the file is not a plain 8/16-bit PCM .wav: it must be decoded then. Streamed music always loops.</summary>
        IAudioClip CreateStream(string fileName);
    }

    /// <summary>A plain PCM .wav file and where its samples are.</summary>
    public sealed class WavFile : IDisposable
    {
        public SafeFileHandle Handle { get; }
        public PcmFormat Format { get; }
        public long Start { get; }
        /// <summary>Bytes of samples, whole frames.</summary>
        public int Length { get; }

        /// <summary>Where <see cref="ReadLooped"/> reads next, in bytes of the samples.</summary>
        public int Position
        {
            get => _position;
            set => _position = Length == 0 ? 0 : (int)(Math.Max(0L, value) % Length / Format.BlockAlign * Format.BlockAlign);
        }
        private int _position;

        private WavFile(SafeFileHandle handle, PcmFormat format, long start, int length)
        {
            Handle = handle; Format = format; Start = start; Length = length;
        }

        public static WavFile Open(string fileName, Func<PcmFormat, bool> supports)
        {
            if (!string.Equals(Path.GetExtension(fileName), ".wav", StringComparison.OrdinalIgnoreCase)) return null;
            SafeFileHandle file = null;
            try
            {
                file = File.OpenHandle(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (FindSamples(file) is (PcmFormat format, long start, long length) && format.Encoding == PcmFormat.Pcm && format.BitsPerSample is 8 or 16
                    && format.Channels is 1 or 2 && format.SampleRate > 0 && format.BlockAlign == format.Channels * format.BitsPerSample / 8 && supports(format)
                    && length >= format.BlockAlign)
                {
                    int whole = (int)Math.Min(length, int.MaxValue / 2);
                    var wav = new WavFile(file, format, start, whole - whole % format.BlockAlign);
                    file = null;
                    return wav;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            finally { file?.Dispose(); }
            return null;
        }

        private static (PcmFormat Format, long Start, long Length)? FindSamples(SafeFileHandle file)
        {
            long size = RandomAccess.GetLength(file);
            Span<byte> head = stackalloc byte[16];
            if (RandomAccess.Read(file, head[..12], 0) < 12 || !head[..4].SequenceEqual("RIFF"u8) || !head.Slice(8, 4).SequenceEqual("WAVE"u8)) return null;

            PcmFormat? format = null;
            for (long at = 12; at + 8 <= size;)
            {
                if (RandomAccess.Read(file, head[..8], at) < 8) return null;
                long length = BitConverter.ToUInt32(head.Slice(4, 4));
                bool isFormat = head[..4].SequenceEqual("fmt "u8), isData = head[..4].SequenceEqual("data"u8);
                at += 8;
                if (isData) return format is { } found ? (found, at, Math.Min(length, size - at)) : null;
                if (isFormat)
                {
                    if (length < 16 || RandomAccess.Read(file, head, at) < 16) return null;
                    format = new PcmFormat(BitConverter.ToUInt16(head), BitConverter.ToInt32(head[4..]), BitConverter.ToUInt16(head[2..]),
                        BitConverter.ToUInt16(head[14..]), BitConverter.ToUInt16(head[12..]), BitConverter.ToInt32(head[8..]));
                }
                at += length + (length & 1);
            }
            return null;
        }

        /// <summary>Fills <paramref name="data"/> with the samples from this place on; silence when the file cannot be read.</summary>
        public void Read(Span<byte> data, int from)
        {
            int read = 0;
            try
            {
                while (read < data.Length && RandomAccess.Read(Handle, data[read..], Start + from + read) is > 0 and int got) read += got;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ObjectDisposedException) { }
            data[read..].Fill((byte)(Format.BitsPerSample == 8 ? 128 : 0));
        }

        /// <summary>Fills <paramref name="data"/> with the next samples, going round at the end, and moves on.</summary>
        public void ReadLooped(Span<byte> data)
        {
            while (data.Length > 0)
            {
                int part = Math.Min(data.Length, Length - _position);
                Read(data[..part], _position);
                _position = (_position + part) % Length;
                data = data[part..];
            }
        }

        public void Dispose() => Handle.Dispose();
    }

    /// <summary>One piece of music playing from its file: a timer thread gives the engine the next pieces, whatever the game does.</summary>
    public abstract class MusicVoice : IAudioVoice
    {
        /// <summary>How often the engine is given more. Each engine holds 1.5 to 2 seconds ahead.</summary>
        private const int FeedEvery = 100;

        protected readonly object Lock = new();
        protected readonly WavFile File;
        private readonly Timer _timer;
        private bool _playing;
        private int _failures;
        /// <summary>After this many failures in a row (a second) the voice counts as stopped: the next Play starts it again.</summary>
        private const int GiveUpAfter = 10;

        /// <summary>Bytes in one piece: a quarter of a second, whole frames.</summary>
        protected int PieceSize => Math.Max(1, File.Format.SampleRate / 4) * File.Format.BlockAlign;

        protected MusicVoice(WavFile file)
        {
            File = file;
            _timer = new Timer(_ => OnTimer());
        }

        /// <summary>Fills the engine from <see cref="WavFile.Position"/> and starts it.</summary>
        protected abstract void Start();
        /// <summary>Gives the engine what it has room for.</summary>
        protected abstract void Feed();
        protected abstract void Halt();
        protected abstract void Release();
        /// <summary>Bytes the engine was given and has not played yet.</summary>
        protected abstract int Ahead { get; }
        public abstract int Volume { get; set; }

        public bool IsDisposed { get; protected set; }
        public bool IsPlaying { get { lock (Lock) return _playing && !IsDisposed; } }

        private void OnTimer()
        {
            if (!Monitor.TryEnter(Lock)) return;
            try
            {
                if (!_playing || IsDisposed) return;
                Feed();
                _failures = 0;
            }
            catch (Exception ex) // the device went away; an exception that left this thread would end the game
            {
                if (++_failures < GiveUpAfter) return;
                GiveUp();
                Client.Envir.ClientLog.Write("Music stopped, the sound device does not take it: " + ex.Message);
            }
            finally { Monitor.Exit(Lock); }
        }

        private void GiveUp()
        {
            _playing = false;
            _failures = 0;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            try { Halt(); } catch (Exception) { }
        }

        public void Play(bool loop)
        {
            lock (Lock)
            {
                if (IsDisposed || _playing) return;
                _failures = 0;
                try { Start(); }
                catch (Exception ex) // no device now: silent, tried again when the music is next asked for
                {
                    GiveUp();
                    Client.Envir.ClientLog.Write("Music could not start: " + ex.Message);
                    return;
                }
                _playing = true;
                _timer.Change(FeedEvery, FeedEvery);
            }
        }

        public void Stop()
        {
            lock (Lock)
            {
                if (IsDisposed) return;
                if (_playing) Halt();
                _playing = false;
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
                File.Position = 0;
            }
        }

        public int Position
        {
            get
            {
                lock (Lock)
                {
                    if (IsDisposed || !_playing) return IsDisposed ? 0 : File.Position;
                    int at = (File.Position - Ahead) % File.Length;
                    return at < 0 ? at + File.Length : at;
                }
            }
            set
            {
                lock (Lock)
                {
                    if (IsDisposed) return;
                    if (_playing) Halt();
                    File.Position = value;
                    if (_playing) Start();
                }
            }
        }

        public void Dispose()
        {
            lock (Lock)
            {
                if (IsDisposed) return;
                if (_playing) Halt();
                _playing = false;
                IsDisposed = true;
                _timer.Dispose();
                Release();
                File.Dispose();
            }
        }
    }
}
