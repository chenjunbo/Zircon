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
        private AudioTrack _track;
        private readonly Thread _thread;
        private volatile bool _closing;

        public AndroidAudio()
        {
            _track = Open();
            _thread = new Thread(Run) { IsBackground = true, Name = "Sound", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }

        private static AudioTrack Open()
        {
            int bytes = Math.Max(AudioTrack.GetMinBufferSize(SampleRate, ChannelOut.Stereo, Encoding.Pcm16bit), Frames * 4 * 2);
            AudioTrack track = new AudioTrack.Builder()
                .SetAudioAttributes(new AudioAttributes.Builder().SetUsage(AudioUsageKind.Game).SetContentType(AudioContentType.Sonification).Build())
                .SetAudioFormat(new AudioFormat.Builder().SetSampleRate(SampleRate).SetChannelMask(ChannelOut.Stereo).SetEncoding(Encoding.Pcm16bit).Build())
                .SetBufferSizeInBytes(bytes).SetTransferMode(AudioTrackMode.Stream).Build();
            track.Play();
            return track;
        }

        private void Run()
        {
            var piece = new short[Frames * 2];
            while (!_closing)
            {
                Render(piece);
                if (_track.Write(piece, 0, piece.Length) >= 0) continue; // waits until the phone has room for it
                // The phone took the player away (headphones pulled out, its sound service restarted): a new one.
                Thread.Sleep(500);
                if (_closing) return;
                try { AudioTrack old = _track; _track = Open(); old.Release(); }
                catch (Exception ex) { Android.Util.Log.Warn("Zircon", ex.ToString()); }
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
