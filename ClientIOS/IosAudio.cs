using AudioToolbox;
using AVFoundation;
using Client.Platform;
using System;
using System.Runtime.InteropServices;

namespace Client.Phone
{
    /// <summary>Phase 10: plays what <see cref="MixerAudio"/> mixes through iOS's audio queue.</summary>
    public sealed class IosAudio : MixerAudio
    {
        private const int Frames = 1024, Buffers = 3; // about 23 ms a piece
        private readonly OutputAudioQueue _queue;
        private readonly short[] _piece = new short[Frames * 2];
        private volatile bool _closing;

        public IosAudio()
        {
            // Ambient: silent with the ring switch off, and the owner's own music goes on.
            AVAudioSession.SharedInstance().SetCategory(AVAudioSessionCategory.Ambient);
            AVAudioSession.SharedInstance().SetActive(true);
            _queue = new OutputAudioQueue(AudioStreamBasicDescription.CreateLinearPCM(SampleRate, 2, 16, false));
            _queue.BufferCompleted += (o, e) => { if (!_closing) Fill(e.IntPtrBuffer); };
            for (int i = 0; i < Buffers; i++)
            {
                _queue.AllocateBuffer(Frames * 4, out IntPtr buffer);
                Fill(buffer);
            }
            _queue.Start();
        }

        private unsafe void Fill(IntPtr pointer)
        {
            AudioQueueBuffer* buffer = (AudioQueueBuffer*)pointer;
            lock (_piece)
            {
                Render(_piece);
                Marshal.Copy(_piece, 0, buffer->AudioData, _piece.Length);
            }
            buffer->AudioDataByteSize = Frames * 4;
            _queue.EnqueueBuffer(pointer, null);
        }

        /// <summary>A phone call stops the queue: started again when the game is in front.</summary>
        public override void SetWindowFocused(bool focused)
        {
            base.SetWindowFocused(focused);
            if (focused && !_closing) _queue.Start();
        }

        public override void Dispose()
        {
            if (_closing) return;
            _closing = true;
            _queue.Stop(true);
            _queue.Dispose();
            base.Dispose();
        }
    }
}
