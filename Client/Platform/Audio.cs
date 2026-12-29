using System;
using System.Collections.Generic;
using Silk.NET.OpenAL;

namespace Client.Platform
{
    /// <summary>P4-4: which library plays the game's sounds.</summary>
    public enum AudioEngine
    {
        /// <summary>DirectSound (Vortice): the original, Windows only.</summary>
        DirectSound,
        /// <summary>OpenAL Soft (Silk.NET): Windows, macOS and Linux.</summary>
        OpenAL,
        /// <summary>Phase 10: the game's own mixer into the phone's player (Android).</summary>
        Mixer,
    }

    /// <summary>The layout of decoded sound data (as a WAV file's format chunk).</summary>
    public readonly record struct PcmFormat(int Encoding, int SampleRate, int Channels, int BitsPerSample, int BlockAlign, int AverageBytesPerSecond)
    {
        public const int Pcm = 1, IeeeFloat = 3;

        public static PcmFormat Pcm16(int sampleRate, int channels) =>
            new(Pcm, sampleRate, channels, 16, channels * 2, sampleRate * channels * 2);
    }

    /// <summary>
    /// P4-4: the sound output. A clip is one decoded sound; a voice plays it (a sound can overlap itself, one voice each).
    /// </summary>
    public interface IAudioDevice : IDisposable
    {
        AudioEngine Engine { get; }
        IAudioClip CreateClip(PcmFormat format, byte[] data);
        /// <summary>Formats this device plays as they are; others must be converted to 16-bit PCM first.</summary>
        bool Supports(PcmFormat format);
        /// <summary>Keep playing while the game window is in the background (Config.SoundInBackground).</summary>
        bool PlayInBackground { get; set; }
        /// <summary>DirectSound sets background play per voice: voices must be made again when it changes.</summary>
        bool RecreateVoicesForBackground { get; }
        /// <summary>The game window got or lost focus.</summary>
        void SetWindowFocused(bool focused);
    }

    public interface IAudioClip : IDisposable
    {
        IAudioVoice CreateVoice();
    }

    public interface IAudioVoice : IDisposable
    {
        bool IsDisposed { get; }
        bool IsPlaying { get; }
        /// <summary>Plays from the current position (from the start after it finished or was stopped).</summary>
        void Play(bool loop);
        /// <summary>Stops and goes back to the start.</summary>
        void Stop();
        /// <summary>The play position, in bytes of the clip's data.</summary>
        int Position { get; set; }
        /// <summary>Hundredths of a decibel: -10000 is silent, 0 is full (DirectSound's scale, as DXSoundManager.GetVolume gives).</summary>
        int Volume { get; set; }
    }

    public static class AudioSettings
    {
        /// <summary>Phase 10: makes the phone's sound output; null on computers.</summary>
        public static Func<IAudioDevice> PhoneDevice { get; set; }

        public static AudioEngine Default => OperatingSystem.IsWindows() ? AudioEngine.DirectSound : AudioEngine.OpenAL;

        /// <summary>Config [Sound] AudioEngine: "DirectSound" or "OpenAL"; off Windows always OpenAL.</summary>
        public static AudioEngine Parse(string value)
        {
            if (!OperatingSystem.IsWindows()) return AudioEngine.OpenAL;
            return string.Equals(value?.Trim(), "OpenAL", StringComparison.OrdinalIgnoreCase) ? AudioEngine.OpenAL : AudioEngine.DirectSound;
        }

        /// <summary>DirectSound volume (hundredths of a decibel) as a linear gain.</summary>
        public static float Gain(int volume) => volume <= -10000 ? 0F : (float)Math.Pow(10, volume / 2000D);
    }

    /// <summary>P4-4: sound through OpenAL Soft (the native library comes with Silk.NET.OpenAL.Soft.Native for every OS).</summary>
    public sealed unsafe class OpenALAudio : IAudioDevice, IMusicStreaming
    {
        private readonly ALContext _alc;
        private readonly AL _al;
        private Device* _device;
        private Context* _context;
        private readonly List<Clip> _clips = new();
        private readonly List<MusicClip> _music = new();
        /// <summary>Sources alive now. OpenAL Soft gives about 256; idle ones are freed before that runs out.</summary>
        private int _sources;
        private const int SourceBudget = 200;
        private bool _focused = true;
        private bool _playInBackground = true;

        public AudioEngine Engine => AudioEngine.OpenAL;
        public bool RecreateVoicesForBackground => false;

        /// <param name="deviceName">null: the system's default output.</param>
        public OpenALAudio(string deviceName = null)
        {
            _alc = ALContext.GetApi(true);
            _al = AL.GetApi(true);
            _device = _alc.OpenDevice(deviceName);
            if (_device == null) throw new InvalidOperationException("OpenAL: no audio output device.");
            _context = _alc.CreateContext(_device, null);
            if (_context == null || !_alc.MakeContextCurrent(_context))
            {
                if (_context != null) _alc.DestroyContext(_context);
                _alc.CloseDevice(_device);
                throw new InvalidOperationException("OpenAL: the audio context could not be made.");
            }
        }

        public bool PlayInBackground
        {
            get => _playInBackground;
            set { _playInBackground = value; ApplyListenerGain(); }
        }

        public void SetWindowFocused(bool focused)
        {
            _focused = focused;
            ApplyListenerGain();
        }

        private void ApplyListenerGain()
        {
            if (_context == null) return;
            _al.SetListenerProperty(ListenerFloat.Gain, _focused || _playInBackground ? 1F : 0F);
        }

        public bool Supports(PcmFormat format) =>
            format.Encoding == PcmFormat.Pcm && format.BitsPerSample is 8 or 16 && format.Channels is 1 or 2;

        private static BufferFormat FormatOf(PcmFormat format) => (format.Channels, format.BitsPerSample) switch
        {
            (1, 8) => BufferFormat.Mono8,
            (1, _) => BufferFormat.Mono16,
            (_, 8) => BufferFormat.Stereo8,
            _ => BufferFormat.Stereo16,
        };

        public IAudioClip CreateStream(string fileName)
        {
            using WavFile file = WavFile.Open(fileName, Supports); // each voice opens its own; this only looks whether it can
            if (file == null) return null;
            var clip = new MusicClip(this, fileName);
            _music.Add(clip);
            return clip;
        }

        public IAudioClip CreateClip(PcmFormat format, byte[] data)
        {
            if (!Supports(format)) throw new NotSupportedException($"OpenAL plays 8/16-bit PCM, mono or stereo; this is encoding {format.Encoding}, {format.BitsPerSample}-bit, {format.Channels} channels.");
            BufferFormat bufferFormat = FormatOf(format);
            int length = data.Length - data.Length % format.BlockAlign;
            uint buffer = _al.GenBuffer();
            fixed (byte* pointer = data)
                _al.BufferData(buffer, bufferFormat, pointer, length, format.SampleRate);
            AudioError error = _al.GetError();
            if (error != AudioError.NoError)
            {
                _al.DeleteBuffer(buffer);
                throw new InvalidOperationException("OpenAL: the sound could not be loaded (" + error + ").");
            }
            var clip = new Clip(this, buffer);
            _clips.Add(clip);
            return clip;
        }

        public void Dispose()
        {
            if (_context == null) return;
            foreach (Clip clip in _clips.ToArray()) clip.Dispose();
            foreach (MusicClip clip in _music.ToArray()) clip.Dispose(); // before the context: their timers use it
            _alc.MakeContextCurrent(null);
            _alc.DestroyContext(_context);
            _alc.CloseDevice(_device);
            _context = null;
            _device = null;
        }

        private sealed class MusicClip : IAudioClip
        {
            private readonly OpenALAudio _owner;
            private readonly string _fileName;
            private readonly List<MusicVoice> _voices = new();

            public MusicClip(OpenALAudio owner, string fileName) { _owner = owner; _fileName = fileName; }

            public IAudioVoice CreateVoice()
            {
                WavFile file = WavFile.Open(_fileName, _owner.Supports) ?? throw new System.IO.IOException("The music file can no longer be read: " + _fileName);
                var voice = new Stream(_owner, file);
                _voices.RemoveAll(v => v.IsDisposed);
                _voices.Add(voice);
                return voice;
            }

            public void Dispose()
            {
                foreach (MusicVoice voice in _voices) voice.Dispose();
                _voices.Clear();
                _owner._music.Remove(this);
            }
        }

        /// <summary>Music: six buffers of a quarter of a second in turn.</summary>
        private sealed class Stream : MusicVoice
        {
            private const int Buffers = 6;
            private readonly OpenALAudio _owner;
            private readonly uint _source;
            private readonly uint[] _buffers = new uint[Buffers];
            private readonly byte[] _piece;
            private int _queued, _starved;
            private int _volume;

            public Stream(OpenALAudio owner, WavFile file) : base(file)
            {
                _owner = owner;
                _piece = new byte[PieceSize];
                AL al = owner._al;
                al.GetError();
                _source = al.GenSource();
                if (al.GetError() != AudioError.NoError || _source == 0)
                {
                    IsDisposed = true; // no source: silent this time, the dead voice is dropped
                    file.Dispose();
                    return;
                }
                owner._sources++;
                fixed (uint* buffers = _buffers) al.GenBuffers(Buffers, buffers);
                al.SetSourceProperty(_source, SourceBoolean.SourceRelative, true);
                al.SetSourceProperty(_source, SourceVector3.Position, 0F, 0F, 0F);
            }

            private void Queue(uint buffer)
            {
                File.ReadLooped(_piece);
                fixed (byte* data = _piece)
                    _owner._al.BufferData(buffer, FormatOf(File.Format), data, _piece.Length, File.Format.SampleRate);
                _owner._al.SourceQueueBuffers(_source, 1, &buffer);
                _queued++;
            }

            protected override void Start()
            {
                _starved = 0;
                foreach (uint buffer in _buffers) Queue(buffer);
                _owner._al.SourcePlay(_source);
            }

            protected override void Feed()
            {
                AL al = _owner._al;
                al.GetSourceProperty(_source, GetSourceInteger.BuffersProcessed, out int done);
                // All of them played once in a while: this thread was held up. Every time: the output device is gone, and
                // reading the file on for it would go on for ever.
                _starved = done == Buffers ? _starved + 1 : 0;
                if (_starved > 3) throw new InvalidOperationException("the output device plays nothing.");
                for (; done > 0; done--)
                {
                    uint buffer;
                    al.SourceUnqueueBuffers(_source, 1, &buffer);
                    _queued--;
                    Queue(buffer);
                }
                al.GetSourceProperty(_source, GetSourceInteger.SourceState, out int state);
                if (state != (int)SourceState.Playing) al.SourcePlay(_source); // it had played all it had
            }

            protected override void Halt()
            {
                _owner._al.SourceStop(_source);
                _owner._al.SetSourceProperty(_source, SourceInteger.Buffer, 0); // takes every buffer off
                _queued = 0;
            }

            protected override int Ahead
            {
                get
                {
                    _owner._al.GetSourceProperty(_source, GetSourceInteger.ByteOffset, out int offset);
                    return Math.Max(0, _queued * _piece.Length - offset);
                }
            }

            public override int Volume
            {
                get => _volume;
                set
                {
                    _volume = value;
                    lock (Lock) if (!IsDisposed) _owner._al.SetSourceProperty(_source, SourceFloat.Gain, AudioSettings.Gain(value));
                }
            }

            protected override void Release()
            {
                if (_owner._context == null) return;
                _owner._al.DeleteSource(_source);
                fixed (uint* buffers = _buffers) _owner._al.DeleteBuffers(Buffers, buffers);
                _owner._sources--;
            }
        }

        private sealed class Clip : IAudioClip
        {
            private readonly OpenALAudio _owner;
            private readonly uint _buffer;
            private readonly List<Voice> _voices = new();
            private bool _disposed;

            public Clip(OpenALAudio owner, uint buffer) { _owner = owner; _buffer = buffer; }

            public IAudioVoice CreateVoice()
            {
                if (_disposed) throw new ObjectDisposedException(nameof(Clip));
                AL al = _owner._al;
                // Long fights with many kinds of monsters kept up to 5 sources per sound for 30 minutes: once OpenAL ran
                // out, GenSource failed silently and that sound stayed mute. Free sources that are not playing first.
                if (_owner._sources >= SourceBudget)
                    foreach (Clip clip in _owner._clips.ToArray())
                        foreach (Voice idle in clip._voices.ToArray())
                            if (!idle.IsPlaying) idle.Dispose();
                al.GetError(); // an old error must not be taken for this one's
                uint source = al.GenSource();
                if (al.GetError() != AudioError.NoError || source == 0)
                {
                    Voice dead = new Voice(this, 0);
                    dead.MarkDead(); // no source: the sound is skipped this time and the dead voice is dropped
                    return dead;
                }
                _owner._sources++;
                al.SetSourceProperty(source, SourceInteger.Buffer, _buffer);
                // The game's sounds are not positioned: play them as they are, centred on the listener.
                al.SetSourceProperty(source, SourceBoolean.SourceRelative, true);
                al.SetSourceProperty(source, SourceVector3.Position, 0F, 0F, 0F);
                var voice = new Voice(this, source);
                _voices.Add(voice);
                return voice;
            }

            public void Dispose()
            {
                if (_disposed) return;
                foreach (Voice voice in _voices.ToArray()) voice.Dispose();
                if (_owner._context != null) _owner._al.DeleteBuffer(_buffer);
                _owner._clips.Remove(this);
                _disposed = true;
            }

            public sealed class Voice : IAudioVoice
            {
                private readonly Clip _clip;
                private readonly uint _source;
                private int _volume;
                private AL Al => _clip._owner._al;

                public Voice(Clip clip, uint source) { _clip = clip; _source = source; }

                public void MarkDead() => IsDisposed = true;

                public bool IsDisposed { get; private set; }

                public bool IsPlaying
                {
                    get
                    {
                        if (IsDisposed) return false;
                        Al.GetSourceProperty(_source, GetSourceInteger.SourceState, out int state);
                        return state == (int)SourceState.Playing;
                    }
                }

                public void Play(bool loop)
                {
                    if (IsDisposed) return;
                    Al.SetSourceProperty(_source, SourceBoolean.Looping, loop);
                    Al.SourcePlay(_source);
                }

                public void Stop()
                {
                    if (IsDisposed) return;
                    Al.SourceStop(_source);
                    Al.SourceRewind(_source);
                }

                public int Position
                {
                    get
                    {
                        if (IsDisposed) return 0;
                        Al.GetSourceProperty(_source, GetSourceInteger.ByteOffset, out int offset);
                        return offset;
                    }
                    set
                    {
                        if (!IsDisposed) Al.SetSourceProperty(_source, SourceInteger.ByteOffset, value);
                    }
                }

                public int Volume
                {
                    get => _volume;
                    set
                    {
                        _volume = value;
                        if (!IsDisposed) Al.SetSourceProperty(_source, SourceFloat.Gain, AudioSettings.Gain(value));
                    }
                }

                public void Dispose()
                {
                    if (IsDisposed) return;
                    if (_clip._owner._context != null)
                    {
                        Al.SourceStop(_source);
                        Al.DeleteSource(_source);
                        _clip._owner._sources--;
                    }
                    _clip._voices.Remove(this);
                    IsDisposed = true;
                }
            }
        }
    }
}
