using System;
using Vortice.DirectSound;
using Multimedia = Vortice.Multimedia;

namespace Client.Platform
{
    /// <summary>P4-4: the original DirectSound output (Windows only), behind the audio interfaces. Vortice, as upstream (SharpDX retired).</summary>
    public sealed class DirectSoundAudio : IAudioDevice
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

        public void Dispose()
        {
            if (_device != null && _device.NativePointer != IntPtr.Zero) _device.Dispose();
            _device = null;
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
                if (!Enum.IsDefined(typeof(Multimedia.WaveFormatEncoding), (Multimedia.WaveFormatEncoding)format.Encoding))
                    format = format with { Encoding = PcmFormat.Pcm };
                _format = Multimedia.WaveFormat.CreateCustomFormat((Multimedia.WaveFormatEncoding)format.Encoding,
                    format.SampleRate, format.Channels, format.AverageBytesPerSecond, format.BlockAlign, format.BitsPerSample);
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
