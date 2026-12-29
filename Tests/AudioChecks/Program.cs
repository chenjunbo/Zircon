// T-AUDIO (ROADMAP P4-4): the client's sound through OpenAL. OpenAL Soft is told (ALSOFT_CONF) to mix into a WAV file
// instead of a sound card, so the test hears what a player would: pitch, loudness, looping, stopping, background muting,
// and every WAV format the game's sound folder holds, through DXSound as the game plays them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Client.Envir;
using Client.Platform;
using NAudio.Wave;

int checks = 0, failures = 0;
void Check(bool ok, string what)
{
    checks++;
    if (!ok) failures++;
    Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
}

string work = Path.Combine(Path.GetTempPath(), "zircon-audio-checks-" + Environment.ProcessId);
Directory.CreateDirectory(work);
string output = Path.Combine(work, "mix.wav");
// OpenAL Soft reads alsoft.ini next to the program (environment variables set in-process do not reach its C runtime).
string conf = Path.Combine(AppContext.BaseDirectory, "alsoft.ini");
File.WriteAllText(conf, $"[general]\ndrivers = wave\nfrequency = 44100\nchannels = stereo\nsample-type = int16\n\n[wave]\nfile = {output.Replace('\\', '/')}\n");
AppDomain.CurrentDomain.ProcessExit += (o, e) => File.Delete(conf);

// Volume scale and settings.
Check(AudioSettings.Gain(-10000) == 0F && AudioSettings.Gain(0) == 1F && Math.Abs(AudioSettings.Gain(-602) - 0.5F) < 0.01F, "DirectSound volume converts to OpenAL gain (-10000 silent, 0 full, -6 dB half)");
Check(AudioSettings.Parse("OpenAL") == AudioEngine.OpenAL && AudioSettings.Parse("") == AudioEngine.DirectSound && AudioSettings.Parse("directsound") == AudioEngine.DirectSound, "Config AudioEngine: OpenAL or DirectSound (default) on Windows");

byte[] Sine(int rate, int channels, double seconds, double frequency = 440, double amplitude = 0.5)
{
    int frames = (int)(rate * seconds);
    var data = new byte[frames * channels * 2];
    for (int i = 0; i < frames; i++)
    {
        short v = (short)(Math.Sin(2 * Math.PI * frequency * i / rate) * amplitude * short.MaxValue);
        for (int c = 0; c < channels; c++) BitConverter.TryWriteBytes(data.AsSpan((i * channels + c) * 2), v);
    }
    return data;
}

// Runs one scenario on a fresh device and returns the left channel of what it mixed (as -1..1 samples).
float[] Record(Action<OpenALAudio> scenario)
{
    var audio = new OpenALAudio();
    try { scenario(audio); }
    finally { audio.Dispose(); }
    // OpenAL Soft writes 16-bit stereo (as configured) in a WAVE_FORMAT_EXTENSIBLE header: read the samples directly.
    using var reader = new WaveFileReader(output);
    if (reader.WaveFormat.BitsPerSample != 16) throw new Exception("Unexpected mix format " + reader.WaveFormat);
    int channels = reader.WaveFormat.Channels;
    byte[] bytes = new byte[reader.Length];
    int total = 0, read;
    while ((read = reader.Read(bytes, total, bytes.Length - total)) > 0) total += read;
    var samples = new float[total / 2 / channels];
    for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(bytes, i * channels * 2) / 32768F;
    return samples;
}

double Rms(float[] s) => s.Length == 0 ? 0 : Math.Sqrt(s.Average(x => (double)x * x));
// Seconds of sound: 10 ms windows louder than a threshold.
double Heard(float[] s, double threshold = 0.02)
{
    int window = 441, loud = 0;
    for (int i = 0; i + window <= s.Length; i += window)
        if (Rms(s.Skip(i).Take(window).ToArray()) > threshold) loud++;
    return loud * 0.01;
}
// The samples from the first to the last loud 10 ms window (one piece, so the pitch count has no joins).
float[] Loud(float[] s, double threshold = 0.02)
{
    int window = 441, first = -1, last = -1;
    for (int i = 0; i + window <= s.Length; i += window)
        if (Rms(s.Skip(i).Take(window).ToArray()) > threshold) { if (first < 0) first = i; last = i + window; }
    // Leave out the first and last window: the sound starts and ends inside them.
    if (first < 0 || last - first <= 2 * window) return Array.Empty<float>();
    return s.Skip(first + window).Take(last - first - 2 * window).ToArray();
}
double Pitch(float[] s)
{
    int crossings = 0;
    for (int i = 1; i < s.Length; i++) if (s[i - 1] < 0 && s[i] >= 0) crossings++;
    return s.Length == 0 ? 0 : crossings / (s.Length / 44100.0);
}

float[] full;
try
{
    full = Record(audio =>
    {
        IAudioVoice voice = audio.CreateClip(PcmFormat.Pcm16(44100, 1), Sine(44100, 1, 0.4)).CreateVoice();
        voice.Volume = 0;
        voice.Play(false);
        Thread.Sleep(100);
        Check(voice.IsPlaying, "a voice is playing while its sound lasts");
        Thread.Sleep(550);
        Check(!voice.IsPlaying, "and stops by itself at the end");
    });
}
catch (Exception ex)
{
    Console.WriteLine("  FAIL OpenAL could not start: " + ex.Message);
    return 1;
}
double fullRms = Rms(Loud(full));
Check(Math.Abs(Heard(full) - 0.4) <= 0.05, $"a 0.4 s sound is heard for 0.4 s ({Heard(full):F2} s)");
Check(Math.Abs(Pitch(Loud(full)) - 440) < 8, $"at its pitch ({Pitch(Loud(full)):F0} Hz for 440 Hz)");

float[] half = Record(audio =>
{
    IAudioVoice voice = audio.CreateClip(PcmFormat.Pcm16(44100, 1), Sine(44100, 1, 0.4)).CreateVoice();
    voice.Volume = -602;
    voice.Play(false);
    Thread.Sleep(600);
});
double ratio = Rms(Loud(half, 0.01)) / fullRms;
Check(Math.Abs(ratio - 0.5) < 0.06, $"volume -6 dB plays at half amplitude ({ratio:F2})");

float[] muted = Record(audio =>
{
    IAudioVoice voice = audio.CreateClip(PcmFormat.Pcm16(44100, 1), Sine(44100, 1, 0.3)).CreateVoice();
    voice.Volume = -10000;
    voice.Play(false);
    Thread.Sleep(450);
});
Check(Heard(muted, 0.005) == 0, "volume -10000 (muted in the options) is silent");

float[] slow = Record(audio =>
{
    IAudioVoice voice = audio.CreateClip(PcmFormat.Pcm16(22050, 2), Sine(22050, 2, 0.3)).CreateVoice();
    voice.Play(false);
    Thread.Sleep(500);
});
Check(Math.Abs(Pitch(Loud(slow)) - 440) < 8 && Math.Abs(Heard(slow) - 0.3) <= 0.05, $"22050 Hz stereo plays at the right pitch and length ({Pitch(Loud(slow)):F0} Hz, {Heard(slow):F2} s)");

float[] looped = Record(audio =>
{
    IAudioVoice voice = audio.CreateClip(PcmFormat.Pcm16(44100, 1), Sine(44100, 1, 0.15)).CreateVoice();
    voice.Play(true);
    Thread.Sleep(700);
    Check(voice.IsPlaying, "a looping voice keeps playing");
    voice.Stop();
    Check(!voice.IsPlaying && voice.Position == 0, "Stop stops it and goes back to the start");
    Thread.Sleep(300);
});
Check(Heard(looped) >= 0.55 && Heard(looped) <= 0.8, $"a 0.15 s loop is heard until stopped ({Heard(looped):F2} s)");

float[] stopped = Record(audio =>
{
    IAudioVoice voice = audio.CreateClip(PcmFormat.Pcm16(44100, 1), Sine(44100, 1, 1.0)).CreateVoice();
    voice.Play(false);
    Thread.Sleep(200);
    voice.Stop();
    Thread.Sleep(400);
    voice.Play(false);
    Thread.Sleep(150);
    Check(voice.Position > 0, "Position advances while playing");
    voice.Stop();
    Thread.Sleep(200);
});
Check(Heard(stopped) < 0.55, $"stopping cuts a long sound short, and it plays again from the start ({Heard(stopped):F2} s of 1 s)");

float[] overlap = Record(audio =>
{
    IAudioClip clip = audio.CreateClip(PcmFormat.Pcm16(44100, 1), Sine(44100, 1, 0.4, amplitude: 0.25));
    IAudioVoice a = clip.CreateVoice(), b = clip.CreateVoice();
    a.Play(false); b.Play(false);
    Thread.Sleep(600);
});
double overlapRatio = Rms(Loud(overlap)) / fullRms;
Check(overlapRatio > 0.8 && overlapRatio < 1.2, $"two voices of one clip play together (mix {overlapRatio:F2} of one at double amplitude)");

float[] background = Record(audio =>
{
    IAudioVoice voice = audio.CreateClip(PcmFormat.Pcm16(44100, 1), Sine(44100, 1, 1.2)).CreateVoice();
    audio.PlayInBackground = false;
    voice.Play(false);
    Thread.Sleep(300);
    audio.SetWindowFocused(false);
    Thread.Sleep(400);
    audio.SetWindowFocused(true);
    Thread.Sleep(700);
});
Check(Heard(background) > 0.6 && Heard(background) < 0.95, $"with background sound off, losing focus mutes the game ({Heard(background):F2} s of 1.2 s heard)");
float[] backgroundOn = Record(audio =>
{
    IAudioVoice voice = audio.CreateClip(PcmFormat.Pcm16(44100, 1), Sine(44100, 1, 0.6)).CreateVoice();
    audio.PlayInBackground = true;
    audio.SetWindowFocused(false);
    voice.Play(false);
    Thread.Sleep(800);
});
Check(Math.Abs(Heard(backgroundOn) - 0.6) <= 0.05, "with background sound on (the default), it keeps playing");

Library.ConfigReader.ConfigObjects[typeof(Client.Envir.Translations.EnglishMessages)] = new Client.Envir.Translations.EnglishMessages();
Library.ConfigReader.ConfigObjects[typeof(Client.Envir.Translations.ChineseMessages)] = new Client.Envir.Translations.ChineseMessages();

// Every WAV format in the game's Sound folder, written as files and played through DXSound like the game does.
string WriteWav(string name, WaveFormat format, Func<int, float> sample, double seconds)
{
    string path = Path.Combine(work, name);
    using var writer = new WaveFileWriter(path, format);
    int frames = (int)(format.SampleRate * seconds);
    for (int i = 0; i < frames; i++)
        for (int c = 0; c < format.Channels; c++)
            if (format.BitsPerSample == 8) writer.WriteByte((byte)(128 + Math.Round(sample(i) * 127)));
            else writer.WriteSample(sample(i));
    return path;
}
float Tone(int i, int rate) => (float)(Math.Sin(2 * Math.PI * 440 * i / rate) * 0.5);
var files = new List<(string Name, string Path)>
{
    ("16-bit mono 44100", WriteWav("pcm16.wav", new WaveFormat(44100, 16, 1), i => Tone(i, 44100), 0.3)),
    ("16-bit mono 22050", WriteWav("pcm16-22k.wav", new WaveFormat(22050, 16, 1), i => Tone(i, 22050), 0.3)),
    ("16-bit stereo 44100", WriteWav("pcm16-st.wav", new WaveFormat(44100, 16, 2), i => Tone(i, 44100), 0.3)),
    ("32-bit float mono", WriteWav("float.wav", WaveFormat.CreateIeeeFloatWaveFormat(44100, 1), i => Tone(i, 44100), 0.3)),
    ("24-bit mono", WriteWav("pcm24.wav", new WaveFormat(44100, 24, 1), i => Tone(i, 44100), 0.3)),
    ("8-bit mono", WriteWav("pcm8.wav", new WaveFormat(22050, 8, 1), i => Tone(i, 22050), 0.3)),
};
string gameSound = @"D:\code\ZirconTestData\client-2019\Sound\3844.wav"; // has a 'bext' chunk before 'fmt '
if (File.Exists(gameSound)) files.Add(("a game sound with a bext chunk", gameSound));

foreach (var (name, path) in files)
{
    float[] heard = Record(audio =>
    {
        DXSoundManager.Audio = audio;
        Config.SystemVolume = 100; Config.SystemVolumeMuted = false;
        var sound = new DXSound(path, SoundType.System);
        sound.Play();
        Thread.Sleep(80);
        Check(sound.BufferList.Count == 1 && sound.BufferList[0].IsPlaying, $"{name}: DXSound plays it");
        Thread.Sleep(Path.GetDirectoryName(path) == work ? 350 : 200);
        sound.DisposeSoundBuffer();
        DXSoundManager.Audio = null;
    });
    if (Path.GetDirectoryName(path) == work)
        Check(Math.Abs(Pitch(Loud(heard)) - 440) < 10 && Math.Abs(Heard(heard) - 0.3) <= 0.06, $"{name}: heard at the right pitch and length ({Pitch(Loud(heard)):F0} Hz, {Heard(heard):F2} s)");
    else
        Check(Heard(heard, 0.005) > 0.05, $"{name}: heard ({Heard(heard, 0.005):F2} s)");
}

// DXSound's own rules: overlap limit, loop, stop, volume from the options.
Record(audio =>
{
    DXSoundManager.Audio = audio;
    Config.SoundOverLap = 3;
    var sound = new DXSound(files[0].Path, SoundType.Magic);
    Config.MagicVolume = 100; Config.MagicVolumeMuted = false;
    sound.SetVolume();
    for (int i = 0; i < 5; i++) sound.Play();
    Check(sound.BufferList.Count == 3 && sound.BufferList.All(v => v.IsPlaying), "overlapping plays use up to SoundOverLap voices");
    Config.MagicVolumeMuted = true;
    sound.SetVolume();
    Check(sound.BufferList.All(v => v.Volume == -10000), "muting the sound type in the options mutes its voices");
    sound.Stop();
    Check(sound.BufferList.All(v => !v.IsPlaying), "Stop stops every voice");
    sound.DisposeSoundBuffer();

    var music = new DXSound(files[0].Path, SoundType.Music) { Loop = true };
    music.Play(); music.Play();
    Thread.Sleep(450);
    Check(music.BufferList.Count == 1 && music.BufferList[0].IsPlaying, "background music loops on one voice");
    music.Stop();
    Check(!music.BufferList[0].IsPlaying, "and stops");
    music.DisposeSoundBuffer();
    DXSoundManager.Audio = null;
});

// Music read from its file as it plays: noise, so that every sample shows which part of the file it came from.
string noisePath = Path.Combine(work, "noise.wav");
var noise = new short[(int)(44100 * 2.3)];
var random = new Random(5);
for (int i = 0; i < noise.Length; i++) noise[i] = (short)random.Next(-9000, 9000);
using (var writer = new WaveFileWriter(noisePath, new WaveFormat(44100, 16, 1))) foreach (short v in noise) writer.WriteSample(v / 32768F);
{
    byte[] written = File.ReadAllBytes(noisePath); // WriteSample rounds: take what the file really holds
    int start = written.AsSpan().IndexOf("data"u8) + 8;
    Buffer.BlockCopy(written, start, noise, 0, noise.Length * 2);
}
(int From, int Length, int Wrong) Follow(float[] heard, int offset)
{
    // Finds the file's start in the mix, then follows it round the loop until it goes silent.
    int begin = Enumerable.Range(offset, Math.Max(0, heard.Length - offset)).FirstOrDefault(i => Math.Abs(heard[i]) > 0.0005F, -1);
    if (begin < 0) return (-1, 0, 0);
    int end = begin, quiet = 0;
    for (int i = begin; i < heard.Length && quiet < 200; i++) { if (Math.Abs(heard[i]) > 0.0005F) { end = i; quiet = 0; } else quiet++; }
    int best = 0; double bestScore = double.MinValue, gain = 1;
    for (int shift = -64; shift <= 64; shift++)
    {
        double both = 0, own = 0;
        for (int i = 2000; i < 6000; i++) { double s = noise[(i + shift) % noise.Length] / 32768.0; both += s * heard[begin + i]; own += s * s; }
        if (both > bestScore) { bestScore = both; best = shift; gain = both / own; }
    }
    int wrong = 0;
    for (int i = 500; i < end - begin - 500; i++)
        if (Math.Abs(heard[begin + i] - gain * noise[(i + best) % noise.Length] / 32768.0) > 0.02 * Math.Max(0.2, gain)) wrong++;
    return (begin, end - begin, wrong);
}
float[] streamed = Record(audio =>
{
    DXSoundManager.Audio = audio;
    Config.MusicVolume = 100; Config.MusicVolumeMuted = false;
    var music = new DXSound(noisePath, SoundType.Music) { Loop = true };
    music.Play();
    Thread.Sleep(5000);
    int at = music.BufferList[0].Position / 2;
    Check(music.BufferList[0].IsPlaying && Math.Abs(at - (int)(44100 * 0.4)) < 44100 * 0.25, $"OpenAL: streamed music knows its place after two rounds ({at / 44100.0:F2} s, about 0.40 expected)");
    music.Stop();
    bool silent = !music.BufferList[0].IsPlaying && music.BufferList[0].Position == 0;
    Thread.Sleep(300);
    music.Play(); // from the start again
    Thread.Sleep(700);
    Check(silent && music.BufferList[0].IsPlaying, "OpenAL: streamed music stops and plays again");
    music.DisposeSoundBuffer();
    DXSoundManager.Audio = null;
    using (File.Open(noisePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } // throws while the file is still held
});
var firstRun = Follow(streamed, 0);
var secondRun = Follow(streamed, firstRun.From + firstRun.Length + 1000);
Check(firstRun.Length > 44100 * 4.7 && firstRun.Wrong == 0, $"OpenAL: streamed music is heard sample for sample as in the file, round the loop, without a gap ({firstRun.Length / 44100.0:F2} s, {firstRun.Wrong} samples differ)");
Check(secondRun.Length > 44100 * 0.4 && secondRun.Wrong == 0, $"OpenAL: and from its start after a stop ({secondRun.Length / 44100.0:F2} s, {secondRun.Wrong} samples differ)");

// A header that claims 4 GB must not ask for that much memory.
{
    string claims = Path.Combine(work, "claims.wav");
    byte[] bytes = File.ReadAllBytes(files[0].Path);
    int at = bytes.AsSpan().IndexOf("data"u8) + 4;
    BitConverter.TryWriteBytes(bytes.AsSpan(at), 0xFFFFFFF0u);
    File.WriteAllBytes(claims, bytes);
    long before = GC.GetTotalAllocatedBytes();
    int decoded = 0;
    Record(audio => decoded = DXSound.Decode(claims, audio).Data.Length);
    long used = (GC.GetTotalAllocatedBytes() - before) / 1048576;
    Check(decoded == bytes.Length - at - 4 && used < 50, $"a .wav whose header claims 4 GB is read as what it holds ({decoded} bytes, {used} MB used)");
}

// An engine that stops taking music: the voice counts as stopped after a second, and Play starts it again.
using (var voice = new FailingVoice(WavFile.Open(noisePath, _ => true)))
{
    voice.Play(true);
    Thread.Sleep(300);
    bool plays = voice.IsPlaying;
    voice.Broken = true;
    Thread.Sleep(1600);
    bool gaveUp = !voice.IsPlaying;
    int feeds = voice.Feeds;
    Thread.Sleep(300);
    bool idle = voice.Feeds == feeds;
    voice.Play(true);
    bool still = !voice.IsPlaying; // still broken: no exception, still silent
    voice.Broken = false;
    voice.Play(true);
    Check(plays && gaveUp && idle && still && voice.IsPlaying, $"streamed music: a lost device stops it ({gaveUp}), nothing more is read ({idle}), and it starts again when asked ({voice.IsPlaying})");
}

// The default on Windows, DirectSound, behind the same interfaces (played at volume -10000: silent). Skipped without a sound card.
try
{
    using var window = new System.Windows.Forms.Form();
    using var direct = new DirectSoundAudio(window.Handle);
    IAudioVoice voice = direct.CreateClip(PcmFormat.Pcm16(44100, 1), Sine(44100, 1, 0.5)).CreateVoice();
    voice.Volume = -10000;
    voice.Play(false);
    Thread.Sleep(60);
    Check(voice.IsPlaying && voice.Volume == -10000, "DirectSound: a voice plays (silently)");
    voice.Stop();
    Check(!voice.IsPlaying && voice.Position == 0, "DirectSound: Stop stops and goes back to the start");
    DXSoundManager.Audio = direct;
    Config.SystemVolumeMuted = true;
    var sound = new DXSound(files[3].Path, SoundType.System); // 32-bit float, as DirectSound played it before
    sound.Play();
    Check(sound.BufferList.Count == 1 && sound.BufferList[0].IsPlaying, "DirectSound: DXSound plays a game sound as before");
    sound.DisposeSoundBuffer();

    // Music lets go of its samples once the voice has them: everything after that must still work.
    Config.MusicVolumeMuted = true;
    foreach (int which in new[] { 0, 3 }) // a plain .wav is streamed, a float one decoded whole
    {
    var music = new DXSound(files[which].Path, SoundType.Music) { Loop = true };
    music.Play();
    Thread.Sleep(100);
    direct.PlayInBackground = !direct.PlayInBackground;
    music.UpdateFlags();
    bool goesOn = music.BufferList.Count == 1 && music.BufferList[0].IsPlaying;
    music.Stop();
    bool silent = !music.BufferList[0].IsPlaying;
    music.Play();
    bool again = music.BufferList.Count == 1 && music.BufferList[0].IsPlaying;
    music.DisposeSoundBuffer();
    music.Play();
    bool afterRelease = music.BufferList.Count == 1 && music.BufferList[0].IsPlaying;
    music.DisposeSoundBuffer();
    Check(goesOn && silent && again && afterRelease, $"DirectSound: music ({files[which].Name}) goes on when background play is switched ({goesOn}), stops ({silent}), plays again ({again}), also after it was released ({afterRelease})");
    }

    // The file disappears while its music plays: switching background play keeps the old voice and raises nothing.
    {
        string gone = Path.Combine(work, "gone.wav");
        File.Copy(files[0].Path, gone);
        var music = new DXSound(gone, SoundType.Music) { Loop = true };
        music.Play();
        File.Move(gone, gone + ".old");
        bool quiet = true;
        try { music.UpdateFlags(); } catch (Exception) { quiet = false; }
        Check(quiet && music.BufferList.Count == 1 && music.BufferList[0].IsPlaying, "DirectSound: music whose file disappeared plays on when background play is switched");
        music.DisposeSoundBuffer();
    }

    // What the sound card is about to play must be the file's next samples, also after going round the loop.
    using (IAudioClip clip = direct.CreateStream(noisePath))
    using (IAudioVoice stream = clip.CreateVoice())
    {
        stream.Volume = -10000;
        stream.Play(true);
        object buffer = stream.GetType().GetField("_buffer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(stream);
        var ring = new short[44100 / 4 * 8];
        int wrong = 0, rounds = 0;
        for (int look = 0; look < 6; look++)
        {
            Thread.Sleep(650);
            int place = stream.Position / 2;
            ((Vortice.DirectSound.IDirectSoundBuffer)buffer).GetCurrentPosition(out int play, out _);
            using (var data = ((Vortice.DirectSound.IDirectSoundBuffer)buffer).Lock(0, ring.Length * 2, Vortice.DirectSound.LockFlags.None, out var rest))
            {
                System.Runtime.InteropServices.Marshal.Copy(data.BasePointer, ring, 0, ring.Length);
                ((Vortice.DirectSound.IDirectSoundBuffer)buffer).Unlock(data, rest);
            }
            // Position and play were read a moment apart: match within a few hundredths of a second, then compare 1.2 s ahead.
            int found = Enumerable.Range(-200, 6000).FirstOrDefault(d => Enumerable.Range(0, 50).All(i => ring[(play / 2 + i) % ring.Length] == noise[((place + d + i) % noise.Length + noise.Length) % noise.Length]), int.MinValue);
            if (found == int.MinValue) { wrong++; continue; }
            for (int i = 0; i < 44100 * 1.2; i++) if (ring[(play / 2 + i) % ring.Length] != noise[((place + found + i) % noise.Length + noise.Length) % noise.Length]) { wrong++; break; }
            rounds++;
        }
        Check(wrong == 0 && rounds == 6 && stream.IsPlaying, $"DirectSound: streamed music has the file's next samples ready, round the loop ({rounds} looks in 4 s, {wrong} wrong)");
    }
    DXSoundManager.Audio = null;
}
catch (SharpGen.Runtime.SharpGenException ex)
{
    Console.WriteLine("  skip DirectSound: no sound device here (" + ex.ResultCode + ")");
}

try { Directory.Delete(work, true); } catch (IOException) { }
Console.WriteLine(failures == 0 ? $"Passed {checks} audio checks." : $"{failures} of {checks} audio checks failed.");
return failures == 0 ? 0 : 1;

sealed class FailingVoice : MusicVoice
{
    public volatile bool Broken;
    public volatile int Feeds;
    public FailingVoice(WavFile file) : base(file) { }
    protected override void Start() { if (Broken) throw new InvalidOperationException("no device"); }
    protected override void Feed() { Feeds++; if (Broken) throw new InvalidOperationException("no device"); }
    protected override void Halt() { }
    protected override void Release() { }
    protected override int Ahead => 0;
    public override int Volume { get; set; }
}
