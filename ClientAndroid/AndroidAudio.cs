using Android.Media;
using Client.Platform;
using System;
using System.Threading;

namespace Client.Phone
{
    /// <summary>Phase 10: plays what <see cref="MixerAudio"/> mixes through Android's AudioTrack.</summary>
    public sealed class AndroidAudio : MixerAudio
    {
        private const int Frames = 1024; // about 23 ms a piece
        private readonly AudioTrack _track;
        private readonly Thread _thread;
        private volatile bool _closing;

        public AndroidAudio()
        {
            int bytes = Math.Max(AudioTrack.GetMinBufferSize(SampleRate, ChannelOut.Stereo, Encoding.Pcm16bit), Frames * 4 * 2);
            _track = new AudioTrack.Builder()
                .SetAudioAttributes(new AudioAttributes.Builder().SetUsage(AudioUsageKind.Game).SetContentType(AudioContentType.Sonification).Build())
                .SetAudioFormat(new AudioFormat.Builder().SetSampleRate(SampleRate).SetChannelMask(ChannelOut.Stereo).SetEncoding(Encoding.Pcm16bit).Build())
                .SetBufferSizeInBytes(bytes).SetTransferMode(AudioTrackMode.Stream).Build();
            _track.Play();
            _thread = new Thread(Run) { IsBackground = true, Name = "Sound", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }

        private void Run()
        {
            var piece = new short[Frames * 2];
            while (!_closing)
            {
                Render(piece);
                if (_track.Write(piece, 0, piece.Length) < 0) return; // waits until the phone has room for it
            }
        }

        public override void Dispose()
        {
            if (_closing) return;
            _closing = true;
            _thread.Join(500);
            _track.Release();
            base.Dispose();
        }
    }
}
