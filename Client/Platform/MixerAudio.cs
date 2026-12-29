using System;
using System.Collections.Generic;

namespace Client.Platform
{
    /// <summary>
    /// Phase 10: sound for phones. The clips are mixed here into one 16-bit stereo stream, which the phone's own player takes
    /// (<see cref="Render"/>, called on its sound thread), so no native sound library is needed.
    /// </summary>
    public class MixerAudio : IAudioDevice, IMusicStreaming
    {
        public const int SampleRate = 44100;
        /// <summary>More sounds than this at once are not heard apart: further ones are skipped.</summary>
        private const int MaxPlaying = 48;

        private readonly object _lock = new();
        private readonly List<Voice> _playing = new();
        private float[] _mix = Array.Empty<float>();
        private bool _focused = true;

        public AudioEngine Engine => AudioEngine.Mixer;
        public bool RecreateVoicesForBackground => false;
        public bool PlayInBackground { get; set; } = true;
        public virtual void SetWindowFocused(bool focused) => _focused = focused;

        public bool Supports(PcmFormat format) =>
            format.Encoding == PcmFormat.Pcm && format.BitsPerSample is 8 or 16 && format.Channels is 1 or 2 && format.SampleRate > 0;

        public IAudioClip CreateClip(PcmFormat format, byte[] data)
        {
            if (!Supports(format)) throw new NotSupportedException($"The mixer plays 8/16-bit PCM, mono or stereo; this is encoding {format.Encoding}, {format.BitsPerSample}-bit, {format.Channels} channels.");
            return new Clip(this, format, data);
        }

        /// <summary>
        /// Music: a .wav file played from the file, a piece at a time, instead of being held in memory whole (30 to 40 MB).
        /// Null when the file is not a plain 8/16-bit PCM .wav: it must be decoded then.
        /// </summary>
        public IAudioClip CreateStream(string fileName)
        {
            return WavFile.Open(fileName, Supports) is { } file ? new Clip(this, file) : null;
        }

        /// <summary>For the checks: how many pieces a clip of <see cref="CreateStream"/> has read from its file.</summary>
        public static int PiecesRead(IAudioClip clip) => (clip as Clip)?.PiecesRead ?? 0;

        /// <summary>Fills <paramref name="output"/> (left, right, left...) with the next piece of sound; silence when nothing plays.</summary>
        public void Render(Span<short> output)
        {
            int frames = output.Length / 2;
            if (_mix.Length < frames * 2) _mix = new float[frames * 2];
            Span<float> mix = _mix.AsSpan(0, frames * 2);
            mix.Clear();
            lock (_lock)
            {
                bool silent = !_focused && !PlayInBackground; // sounds go on unheard, as with the other engines
                for (int i = _playing.Count - 1; i >= 0; i--)
                    if (!_playing[i].MixInto(mix, silent)) _playing.RemoveAt(i);
            }
            for (int i = 0; i < mix.Length; i++)
                output[i] = (short)Math.Clamp(mix[i], short.MinValue, short.MaxValue);
        }

        public virtual void Dispose()
        {
            lock (_lock) _playing.Clear();
        }

        private sealed class Clip : IAudioClip
        {
            public readonly MixerAudio Owner;
            public readonly PcmFormat Format;
            public readonly int Frames;
            private byte[] _data;                // all samples, or the piece of the file used last
            private byte[] _otherData;           // the piece used before it: a frame and the next one may lie in two pieces
            private readonly WavFile _file;
            private int _pieceAt = -1, _otherAt = -1;
            /// <summary>For the checks: pieces read from the file so far.</summary>
            public int PiecesRead { get; private set; }
            private const int PieceSize = 64 * 1024; // about 0.4 s of music
            private readonly List<Voice> _voices = new();

            public Clip(MixerAudio owner, PcmFormat format, byte[] data)
            {
                Owner = owner; Format = format; _data = data;
                Frames = data.Length / (format.Channels * format.BitsPerSample / 8);
            }

            public Clip(MixerAudio owner, WavFile file)
            {
                Owner = owner; Format = file.Format; _file = file; _data = new byte[PieceSize]; _otherData = new byte[PieceSize];
                Frames = file.Length / Format.BlockAlign;
            }

            /// <summary>Where this byte of the samples is in <see cref="_data"/> (under the owner's lock, on the sound thread).</summary>
            private int Find(int index)
            {
                if (_file == null) return index;
                int piece = index - index % PieceSize;
                if (piece != _pieceAt)
                {
                    (_data, _otherData) = (_otherData, _data);
                    (_pieceAt, _otherAt) = (_otherAt, _pieceAt);
                }
                if (piece != _pieceAt)
                {
                    PiecesRead++;
                    _file.Read(_data.AsSpan(0, Math.Min(PieceSize, _file.Length - piece)), piece);
                    _pieceAt = piece;
                }
                return index - piece;
            }

            public IAudioVoice CreateVoice()
            {
                var voice = new Voice(this);
                _voices.Add(voice);
                return voice;
            }

            public void Dispose()
            {
                foreach (Voice voice in _voices) voice.Dispose();
                _voices.Clear();
                _file?.Dispose(); // no voice reads it any more: each was stopped under the lock
            }

            public float Sample(int frame, int channel)
            {
                int index = frame * Format.Channels + (Format.Channels == 1 ? 0 : channel);
                int at = Find(Format.BitsPerSample == 8 ? index : index * 2); // first: it may change _data
                if (Format.BitsPerSample == 8) return (_data[at] - 128) * 256F;
                // A piece is an even number of bytes: both are in it.
                return (short)(_data[at] | _data[at + 1] << 8);
            }
        }

        private sealed class Voice : IAudioVoice
        {
            private readonly Clip _clip;
            private double _frame;
            private bool _loop, _playing;
            private int _volume;
            private float _gain = 1F;

            public Voice(Clip clip) => _clip = clip;

            public bool IsDisposed { get; private set; }
            public bool IsPlaying { get { lock (_clip.Owner._lock) return _playing; } }

            public void Play(bool loop)
            {
                lock (_clip.Owner._lock)
                {
                    if (IsDisposed || _clip.Frames == 0) return;
                    _loop = loop;
                    if (_playing) return;
                    if (_clip.Owner._playing.Count >= MaxPlaying && !loop) return; // music (looping) always plays
                    _playing = true;
                    _clip.Owner._playing.Add(this);
                }
            }

            public void Stop()
            {
                lock (_clip.Owner._lock)
                {
                    _clip.Owner._playing.Remove(this);
                    _playing = false;
                    _frame = 0;
                }
            }

            public int Position
            {
                get { lock (_clip.Owner._lock) return (int)_frame * BlockSize; }
                set { lock (_clip.Owner._lock) _frame = Math.Clamp(value / BlockSize, 0, Math.Max(0, _clip.Frames - 1)); }
            }
            private int BlockSize => _clip.Format.Channels * _clip.Format.BitsPerSample / 8;

            public int Volume
            {
                get => _volume;
                set { _volume = value; _gain = AudioSettings.Gain(value); }
            }

            public void Dispose()
            {
                if (IsDisposed) return;
                Stop();
                IsDisposed = true;
            }

            /// <summary>Adds this voice's next frames (under the owner's lock); false when it has ended.</summary>
            public bool MixInto(Span<float> mix, bool silent)
            {
                double step = _clip.Format.SampleRate / (double)SampleRate;
                float gain = silent ? 0F : _gain;
                for (int i = 0; i < mix.Length; i += 2)
                {
                    if (_frame >= _clip.Frames)
                    {
                        if (!_loop) { _playing = false; _frame = 0; return false; }
                        _frame %= _clip.Frames;
                    }
                    int at = (int)_frame;
                    int next = at + 1 < _clip.Frames ? at + 1 : _loop ? 0 : at;
                    float part = (float)(_frame - at);
                    for (int channel = 0; channel < 2; channel++)
                    {
                        float a = _clip.Sample(at, channel);
                        mix[i + channel] += (a + (_clip.Sample(next, channel) - a) * part) * gain;
                    }
                    _frame += step;
                }
                return true;
            }
        }
    }
}
