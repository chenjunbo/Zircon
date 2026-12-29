using System;
using System.Collections.Generic;
using Vortice.DirectSound;
using Multimedia = Vortice.Multimedia;

namespace Client.Platform
{
    /// <summary>P4-4: the original DirectSound output (Windows only), behind the audio interfaces. Vortice, as upstream (SharpDX retired).</summary>
    public sealed class DirectSoundAudio : IAudioDevice, IMusicStreaming
    {
        private IDirectSound _device;

        public DirectSoundAudio(IntPtr windowHandle)
        {
            _device = DSound.DirectSoundCreate();
            _device.SetCooperativeLevel(windowHandle, CooperativeLevel.Normal).CheckError();
        }

        public AudioEngine Engine => AudioEngine.DirectSound;
        public bool PlayInBackground { get; set; } = true;
        public bool RecreateVoicesForBackground => true;
        public void SetWindowFocused(bool focused) { } // DirectSound mutes unfocused windows itself, unless a buffer has GlobalFocus.
        public bool Supports(PcmFormat format) => true;

        public IAudioClip CreateClip(PcmFormat format, byte[] data) => new Clip(this, format, data);

        public IAudioClip CreateStream(string fileName)
        {
            using WavFile file = WavFile.Open(fileName, Supports); // each voice opens its own; this only looks whether it can
            return file == null ? null : new MusicClip(this, fileName);
        }

        private readonly List<MusicVoice> _music = new();

        public void Dispose()
        {
            foreach (MusicVoice voice in _music) voice.Dispose();
            _music.Clear();
            if (_device != null && _device.NativePointer != IntPtr.Zero) _device.Dispose();
            _device = null;
        }

        private static Multimedia.WaveFormat FormatOf(PcmFormat format)
        {
            if (!Enum.IsDefined(typeof(Multimedia.WaveFormatEncoding), (Multimedia.WaveFormatEncoding)format.Encoding))
                format = format with { Encoding = PcmFormat.Pcm };
            return Multimedia.WaveFormat.CreateCustomFormat((Multimedia.WaveFormatEncoding)format.Encoding,
                format.SampleRate, format.Channels, format.AverageBytesPerSecond, format.BlockAlign, format.BitsPerSample);
        }

        private sealed class MusicClip : IAudioClip
        {
            private readonly DirectSoundAudio _owner;
            private readonly string _fileName;

            public MusicClip(DirectSoundAudio owner, string fileName) { _owner = owner; _fileName = fileName; }

            public IAudioVoice CreateVoice()
            {
                WavFile file = WavFile.Open(_fileName, _owner.Supports) ?? throw new System.IO.IOException("The music file can no longer be read: " + _fileName);
                MusicVoice voice;
                try { voice = new Stream(_owner, file); }
                catch { file.Dispose(); throw; }
                _owner._music.RemoveAll(v => v.IsDisposed);
                _owner._music.Add(voice);
                return voice;
            }

            public void Dispose() { } // the voices have all they need
        }

        /// <summary>Music: a buffer of two seconds that plays round and round, refilled behind the place it plays.</summary>
        private sealed class Stream : MusicVoice
        {
            private const int Pieces = 8;
            private readonly IDirectSoundBuffer _buffer;
            private readonly byte[] _piece;
            private int _next; // the piece of the buffer written next: the oldest one
            private int _volume;

            public Stream(DirectSoundAudio owner, WavFile file) : base(file)
            {
                _piece = new byte[PieceSize];
                BufferFlags flags = BufferFlags.ControlVolume | BufferFlags.GetCurrentPosition2;
                if (owner.PlayInBackground) flags |= BufferFlags.GlobalFocus;
                _buffer = owner._device.CreateSoundBuffer(new SoundBufferDescription
                {
                    Format = FormatOf(file.Format),
                    BufferBytes = _piece.Length * Pieces,
                    Flags = flags,
                }, null);
            }

            private void WriteNext()
            {
                int from = File.Position;
                File.ReadLooped(_piece);
                try { _buffer.Write(_piece, _next * _piece.Length, LockFlags.None); }
                catch { File.Position = from; throw; } // tried again: nothing is left out
                _next = (_next + 1) % Pieces;
            }

            protected override void Start()
            {
                if (((BufferStatus)_buffer.Status).HasFlag(BufferStatus.BufferLost)) _buffer.Restore();
                _buffer.SetCurrentPosition(0);
                _next = 0;
                for (int i = 0; i < Pieces; i++) WriteNext();
                _buffer.Play(0, PlayFlags.Looping);
            }

            protected override void Feed()
            {
                if (!((BufferStatus)_buffer.Status).HasFlag(BufferStatus.Playing)) throw new InvalidOperationException("the buffer stopped.");
                _buffer.GetCurrentPosition(out int play, out _);
                int playing = play / _piece.Length;
                for (int i = 0; i < Pieces && _next != playing; i++) WriteNext(); // every piece already played
            }

            protected override void Halt() => _buffer.Stop();

            protected override int Ahead
            {
                get
                {
                    _buffer.GetCurrentPosition(out int play, out _);
                    int ahead = _next * _piece.Length - play;
                    return ahead <= 0 ? ahead + _piece.Length * Pieces : ahead;
                }
            }

            public override int Volume
            {
                get => _volume;
                set { _volume = value; lock (Lock) if (!IsDisposed) _buffer.SetVolume(value); }
            }

            protected override void Release() => _buffer.Dispose();
        }

        private sealed class Clip : IAudioClip
        {
            private readonly DirectSoundAudio _owner;
            private readonly Multimedia.WaveFormat _format;
            private byte[] _data;

            public Clip(DirectSoundAudio owner, PcmFormat format, byte[] data)
            {
                _owner = owner;
                _data = data;
                _format = FormatOf(format);
            }

            public IAudioVoice CreateVoice()
            {
                BufferFlags flags = BufferFlags.ControlVolume;
                if (_owner.PlayInBackground) flags |= BufferFlags.GlobalFocus;

                IDirectSoundBuffer buffer = _owner._device.CreateSoundBuffer(new SoundBufferDescription
                {
                    Format = _format,
                    BufferBytes = _data.Length,
                    Flags = flags,
                }, null);
                try { buffer.Write(_data, 0, LockFlags.EntireBuffer); }
                catch { buffer.Dispose(); throw; }
                return new Voice(buffer);
            }

            public void Dispose() => _data = null;
        }

        private sealed class Voice : IAudioVoice
        {
            private readonly IDirectSoundBuffer _buffer;
            private int _volume;
            public Voice(IDirectSoundBuffer buffer) { _buffer = buffer; }

            public bool IsDisposed => _buffer.NativePointer == IntPtr.Zero;
            public bool IsPlaying => ((BufferStatus)_buffer.Status).HasFlag(BufferStatus.Playing);
            public void Play(bool loop) => _buffer.Play(0, loop ? PlayFlags.Looping : PlayFlags.None);

            public void Stop()
            {
                // Stop first: set before stopping, the position moves on a little until the buffer stops.
                _buffer.Stop();
                _buffer.SetCurrentPosition(0);
            }

            public int Position
            {
                get { _buffer.GetCurrentPosition(out int play, out _); return play; }
                set => _buffer.SetCurrentPosition(value);
            }

            public int Volume
            {
                get => _volume;
                set { _volume = value; _buffer.SetVolume(value); }
            }

            public void Dispose()
            {
                if (_buffer.NativePointer != IntPtr.Zero) _buffer.Dispose();
            }
        }
    }
}
