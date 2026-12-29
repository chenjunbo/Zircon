using Client.Platform;
using Shared.Rendering;
using System;
using System.Collections.Generic;
using System.IO;
using NAudioWave = NAudio.Wave;
using NAudioVorbis = NAudio.Vorbis;

namespace Client.Envir
{
    /// <summary>One game sound. P4-4: plays through DXSoundManager.Audio (DirectSound or OpenAL), one voice per overlap.</summary>
    public sealed class DXSound : ISoundCacheItem
    {
        public string FileName { get; set; }

        public List<IAudioVoice> BufferList = new List<IAudioVoice>();

        private PcmFormat Format;
        private byte[] RawData;
        private IAudioClip Clip;


        public DateTime ExpireTime { get; set; }
        public bool Loop { get; set; }

        public SoundType SoundType { get; set; }

        public int Volume { get; set; }

        public DXSound(string fileName, SoundType type)
        {
            FileName = Library.PathUtil.Native(fileName);
            SoundType = type;

            Volume = DXSoundManager.GetVolume(SoundType);
        }
        public void Play()
        {
            IAudioDevice audio = DXSoundManager.Audio;
            if (audio == null) return;

            BufferList.RemoveAll(b => b.IsDisposed); // idle voices freed by the audio backend come back as new ones
            if (Clip == null && (BufferList.Count == 0 || !Loop) && !Load(audio)) return;
            if (BufferList.Count == 0)
            {
                if (CreateBuffer() == null) return;
                ReleaseMusicData(audio);
            }

            if (Loop)
            {
                if (!BufferList[0].IsPlaying)
                {
                    BufferList[0].Play(true);
                }

                ExpireTime = DateTime.MaxValue;
                return;
            }
            ExpireTime = CEnvir.Now + Config.CacheTime();

            for (int i = BufferList.Count - 1; i >= 0; i--)
            {
                if (BufferList[i].IsDisposed)
                {
                    BufferList.RemoveAt(i);
                    continue;
                }

                if (BufferList[i].IsPlaying)
                {
                    continue;
                }

                BufferList[i].Play(false);
                return;
            }

            if (BufferList.Count >= Config.SoundOverLap)
            {
                return;
            }

            IAudioVoice buff = CreateBuffer();
            buff?.Play(false);
        }

        /// <summary>
        /// Makes the clip. The music files are 28 to 41 MB of plain samples: a copy of our own next to the audio engine's
        /// doubled that. Music is read from its file as it plays; only what is no plain .wav is decoded whole, and our copy
        /// let go as soon as the engine has the sound.
        /// </summary>
        private bool Load(IAudioDevice audio)
        {
            if (RawData == null)
            {
                string soundFileName = GetResolvedFileName();
                if (soundFileName == null) return false;

                if (Loop && audio is IMusicStreaming music) Clip = music.CreateStream(soundFileName);
                _streamed = Clip != null;
                if (Clip == null) (Format, RawData) = Decode(soundFileName, audio);
                if (!_registered) RenderingPipelineManager.RegisterSoundCache(this);
                _registered = true;
            }

            if (Clip != null) return true;

            try
            {
                Clip = audio.CreateClip(Format, RawData);
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is InvalidOperationException)
            {
                CEnvir.SaveException(new Exception("Sound " + FileName + ": " + ex.Message, ex));
                return false; // RawData stays: it is not decoded again each time the sound is asked for
            }
            RawData = null; // a clip that still needs it (DirectSound, the mixer) holds it itself
            return true;
        }
        private bool _registered, _streamed;

        /// <summary>A DirectSound voice has its own copy of the samples; music plays in one voice, so its clip is not needed.</summary>
        private void ReleaseMusicData(IAudioDevice audio)
        {
            if (!Loop || _streamed || audio.Engine != AudioEngine.DirectSound) return;
            Clip?.Dispose();
            Clip = null;
        }

        /// <summary>How long stopped music stays. Streamed, there is next to nothing to keep or to load; decoded whole, it is big,
        /// but reading it again holds up the game, so walking to and fro over a border should not do that.</summary>
        private TimeSpan MusicKept => TimeSpan.FromSeconds(_streamed ? 30 : 120);

        public void Stop()
        {
            if (BufferList == null)
            {
                return;
            }

            if (Loop)
            {
                TimeSpan keep = Config.CacheTime(), music = MusicKept;
                ExpireTime = CEnvir.Now + (keep < music ? keep : music);
            }

            for (int i = BufferList.Count - 1; i >= 0; i--)
            {
                if (BufferList[i].IsDisposed)
                {
                    BufferList.RemoveAt(i);
                    continue;
                }
                BufferList[i].Stop();
            }
        }

        /// <summary>Null (and logged) when streamed music's file can no longer be read: the game goes on without it.</summary>
        private IAudioVoice CreateVoice()
        {
            try { return Clip.CreateVoice(); }
            catch (IOException ex)
            {
                CEnvir.SaveException(ex);
                return null;
            }
        }

        private IAudioVoice CreateBuffer()
        {
            IAudioVoice buff = CreateVoice();
            if (buff == null) return null;
            buff.Volume = Volume;
            BufferList.Add(buff);

            return buff;
        }
        public void DisposeSoundBuffer()
        {
            RawData = null;

            for (int i = BufferList.Count - 1; i >= 0; i--)
            {
                if (!BufferList[i].IsDisposed)
                {
                    BufferList[i].Dispose();
                }

                BufferList.RemoveAt(i);
            }

            Clip?.Dispose();
            Clip = null;

            RenderingPipelineManager.UnregisterSoundCache(this);
            _registered = false;
            ExpireTime = DateTime.MinValue;
        }

        public void SetVolume()
        {
            Volume = DXSoundManager.GetVolume(SoundType);

            for (int i = BufferList.Count - 1; i >= 0; i--)
            {
                if (BufferList[i].IsDisposed)
                {
                    BufferList.RemoveAt(i);
                    continue;
                }

                BufferList[i].Volume = Volume;
            }
        }

        public void UpdateFlags()
        {
            if (DXSoundManager.Audio is not { RecreateVoicesForBackground: true } audio) return;
            BufferList.RemoveAll(b => b.IsDisposed);
            if (BufferList.Count == 0) return;
            if (Clip == null)
            {
                // Music whose samples were let go: read again only when it is being heard; else the next Play makes the voice.
                if (!BufferList[0].IsPlaying)
                {
                    DisposeSoundBuffer();
                    return;
                }
                try
                {
                    if (!Load(audio)) return;
                }
                catch (Exception ex) // the file cannot be read now: this one keeps its voice, the others still change
                {
                    CEnvir.SaveException(ex);
                    return;
                }
            }

            for (int i = BufferList.Count - 1; i >= 0; i--)
            {
                IAudioVoice buffer = CreateVoice();
                if (buffer == null) return; // keeps the voice it has
                buffer.Volume = Volume;
                BufferList.Add(buffer);

                buffer.Position = BufferList[0].Position;

                if (BufferList[0].IsPlaying)
                {
                    buffer.Play(Loop);
                }

                if (!BufferList[0].IsDisposed)
                {
                    BufferList[0].Dispose();
                }

                BufferList.RemoveAt(0);
            }

            ReleaseMusicData(audio);
        }

        /// <summary>
        /// Reads a .wav, .ogg or .mp3 file into sample data the device plays (formats it cannot play become 16-bit PCM).
        /// MP3 is decoded by NLayer (managed, any OS) unless DirectSound plays it, which keeps the Windows decoder.
        /// </summary>
        public static (PcmFormat Format, byte[] Data) Decode(string fileName, IAudioDevice audio)
        {
            string extension = Path.GetExtension(fileName);
            NAudioWave.WaveStream reader;
            if (string.Equals(extension, ".mp3", StringComparison.OrdinalIgnoreCase))
                reader =
#if !ANDROID && !IOS
                    audio.Engine == AudioEngine.DirectSound ? new NAudioWave.Mp3FileReader(fileName) :
#endif
                    new NAudioWave.Mp3FileReaderBase(fileName, wf => new NLayer.NAudioSupport.Mp3FrameDecompressor(wf));
            else if (string.Equals(extension, ".ogg", StringComparison.OrdinalIgnoreCase))
                reader = new NAudioVorbis.VorbisWaveReader(fileName);
            else
                reader = new NAudioWave.WaveFileReader(fileName);

            using (reader)
            {
                NAudioWave.WaveFormat source = reader.WaveFormat;
                var format = new PcmFormat((int)source.Encoding, source.SampleRate, source.Channels, source.BitsPerSample, source.BlockAlign, source.AverageBytesPerSecond);
                if (audio.Supports(format))
                    return (format, ReadAllBytes(reader, reader is NAudioWave.WaveFileReader ? new FileInfo(fileName).Length : long.MaxValue));

                // Float, 24/32-bit or extensible data, or more than two channels: 16-bit PCM, at most stereo.
                NAudioWave.ISampleProvider samples = NAudioWave.WaveExtensionMethods.ToSampleProvider(reader);
                if (samples.WaveFormat.Channels > 2)
                {
                    var stereo = new NAudioWave.SampleProviders.MultiplexingSampleProvider(new[] { samples }, 2);
                    stereo.ConnectInputToOutput(0, 0);
                    stereo.ConnectInputToOutput(1, 1);
                    samples = stereo;
                }
                var pcm = new NAudioWave.SampleProviders.SampleToWaveProvider16(samples);
                using var memory = new MemoryStream();
                byte[] chunk = new byte[16384];
                int read;
                while ((read = pcm.Read(chunk, 0, chunk.Length)) > 0)
                    memory.Write(chunk, 0, read);
                return (PcmFormat.Pcm16(pcm.WaveFormat.SampleRate, pcm.WaveFormat.Channels), memory.ToArray());
            }
        }

        /// <param name="limit">A .wav holds no more than its file, whatever its header says (0xFFFFFFFF from some encoders).</param>
        private static byte[] ReadAllBytes(NAudioWave.WaveStream stream, long limit)
        {
            stream.Position = 0;

            // Into one array of the right size: growing a stream to a music file's 28-41 MB left about 100 MB of garbage.
            int block = Math.Max(1, stream.BlockAlign);
            byte[] data = new byte[Math.Clamp(Math.Min(stream.Length, limit), 0, int.MaxValue / 2)];
            byte[] more = null;
            int total = 0;
            while (true)
            {
                int room = data.Length - total, read;
                room -= room % block; // a reader gives whole blocks only
                if (room > 0) read = stream.Read(data, total, room);
                else if ((read = stream.Read(more ??= new byte[block * 1024], 0, more.Length)) > 0) // longer than it said (.mp3 estimates)
                {
                    Array.Resize(ref data, total + Math.Max(read, total / 2));
                    Buffer.BlockCopy(more, 0, data, total, read);
                }
                if (read <= 0) break;
                total += read;
            }
            if (total != data.Length) Array.Resize(ref data, total);
            return data;
        }

        private string GetResolvedFileName()
        {
            string fileName = Library.PathUtil.Existing(FileName);
            if (File.Exists(fileName))
            {
                return fileName;
            }

            string oggFileName = Library.PathUtil.Existing(Path.ChangeExtension(FileName, ".ogg"));

            if (File.Exists(oggFileName))
            {
                return oggFileName;
            }

            return null;
        }
    }
}
