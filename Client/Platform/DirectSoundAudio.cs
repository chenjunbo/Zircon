using System;
using SharpDX.DirectSound;
using SharpDXMultimedia = SharpDX.Multimedia;

namespace Client.Platform
{
    /// <summary>P4-4: the original DirectSound output (Windows only), behind the audio interfaces.</summary>
    public sealed class DirectSoundAudio : IAudioDevice
    {
        private DirectSound _device;

        public DirectSoundAudio(IntPtr windowHandle)
        {
            _device = new DirectSound();
            _device.SetCooperativeLevel(windowHandle, CooperativeLevel.Normal);
        }

        public AudioEngine Engine => AudioEngine.DirectSound;
        public bool PlayInBackground { get; set; } = true;
        public bool RecreateVoicesForBackground => true;
        public void SetWindowFocused(bool focused) { } // DirectSound mutes unfocused windows itself, unless a buffer has GlobalFocus.
        public bool Supports(PcmFormat format) => true;

        public IAudioClip CreateClip(PcmFormat format, byte[] data) => new Clip(this, format, data);

        public void Dispose()
        {
            if (_device != null && !_device.IsDisposed) _device.Dispose();
            _device = null;
        }

        private sealed class Clip : IAudioClip
        {
            private readonly DirectSoundAudio _owner;
            private readonly SharpDXMultimedia.WaveFormat _format;
            private byte[] _data;

            public Clip(DirectSoundAudio owner, PcmFormat format, byte[] data)
            {
                _owner = owner;
                _data = data;
                if (!Enum.IsDefined(typeof(SharpDXMultimedia.WaveFormatEncoding), (SharpDXMultimedia.WaveFormatEncoding)format.Encoding))
                    format = format with { Encoding = PcmFormat.Pcm };
                _format = SharpDXMultimedia.WaveFormat.CreateCustomFormat((SharpDXMultimedia.WaveFormatEncoding)format.Encoding,
                    format.SampleRate, format.Channels, format.AverageBytesPerSecond, format.BlockAlign, format.BitsPerSample);
            }

            public IAudioVoice CreateVoice()
            {
                BufferFlags flags = BufferFlags.ControlVolume;
                if (_owner.PlayInBackground) flags |= BufferFlags.GlobalFocus;

                var buffer = new SecondarySoundBuffer(_owner._device, new SoundBufferDescription
                {
                    Format = _format,
                    BufferBytes = _data.Length,
                    Flags = flags,
                });
                buffer.Write(_data, 0, LockFlags.EntireBuffer);
                return new Voice(buffer);
            }

            public void Dispose() => _data = null;
        }

        private sealed class Voice : IAudioVoice
        {
            private readonly SecondarySoundBuffer _buffer;
            public Voice(SecondarySoundBuffer buffer) { _buffer = buffer; }

            public bool IsDisposed => _buffer.IsDisposed;
            public bool IsPlaying => ((BufferStatus)_buffer.Status).HasFlag(BufferStatus.Playing);
            public void Play(bool loop) => _buffer.Play(0, loop ? PlayFlags.Looping : PlayFlags.None);

            public void Stop()
            {
                // Stop first: set before stopping, the position moves on a little until the buffer stops.
                _buffer.Stop();
                _buffer.CurrentPosition = 0;
            }

            public int Position
            {
                get { _buffer.GetCurrentPosition(out int play, out _); return play; }
                set => _buffer.CurrentPosition = value;
            }

            public int Volume { get => _buffer.Volume; set => _buffer.Volume = value; }

            public void Dispose()
            {
                if (!_buffer.IsDisposed) _buffer.Dispose();
            }
        }
    }
}
