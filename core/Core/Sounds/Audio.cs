using System.Collections.Concurrent;
using System.Diagnostics;

namespace Core.Sounds;

/// <summary>
/// The arcade's speaker. <see cref="Play"/> is safe and cheap to call from a game's Update: it only
/// queues the sound. A mixer thread adds up everything playing, scales it by the master volume,
/// softly limits it so a pile of explosions doesn't clip, and streams it as raw 16-bit mono PCM into
/// a player process: <c>pacat</c> (PulseAudio, the Pi's default) or <c>aplay</c>, or <c>play</c> (SoX)
/// on a Mac. One long-lived stream means no per-sound startup lag and no decoding.
/// Without a player, or with <c>ARCADE_AUDIO=off</c>, sounds are just counted, so the sims run silent.
/// </summary>
public static class Audio
{
    // Mixing in small blocks, kept a little ahead of real time.
    private const int Block = 256;              // About 12 ms.
    private const double Lead = 0.05;           // Seconds of sound handed to the player ahead of now.
    private const double IdleAfter = 0.25;      // Stop streaming this long after the last sound ends.
    private const int MaxVoices = 14, MaxSameSound = 3;
    private const double SameSoundGap = 0.03;   // A sound restarted sooner than this is ignored.

    private static readonly ConcurrentQueue<Voice> Starts = new();
    private static readonly ConcurrentDictionary<string, int> Counts = new();
    private static readonly object Gate = new();
    private static Thread? thread;
    private static volatile bool stopping;
    private static volatile MusicCue? music;

    // Music. Mixed sound is heard about this long after its place in the stream (the player's buffer).
    private const double OutputDelay = 0.045;
    private const double MusicHeldFor = 0.25;   // Music stops this long after the game last asked for it.
    private const double MusicJump = 0.06;      // Further off than this, jump; nearer, ease back.

    /// <summary>Where a game last said its music should be, and when it said so.</summary>
    private sealed record MusicCue(Sound Track, Task<float[]> Samples, double Seconds, float Gain, bool Loop, long At)
    {
        public bool Live => Samples.IsCompletedSuccessfully && Stopwatch.GetElapsedTime(At).TotalSeconds < MusicHeldFor;
    }
    private static float volume = 0.7f;

    /// <summary>Master volume, 0 (silent) to 1.</summary>
    public static float Volume
    {
        get => volume;
        set => volume = Math.Clamp(value, 0, 1);
    }

    /// <summary>Which player the sound goes to ("pacat", "aplay", "play"), or null while silent.</summary>
    public static string? Player { get; private set; }

    /// <summary>How many times a sound with this name has been played, for sims and tests.</summary>
    public static int PlayCount(string name) => Counts.TryGetValue(name, out var n) ? n : 0;

    /// <summary>Every sound played so far, by name, for sims and tests.</summary>
    public static IReadOnlyDictionary<string, int> PlayCounts => Counts;

    /// <summary>False when sound is switched off altogether (ARCADE_AUDIO=off), as in most sims.</summary>
    public static bool Enabled => !Disabled;

    private static bool Disabled => Environment.GetEnvironmentVariable("ARCADE_AUDIO") is "off" or "0";

    /// <summary>Plays a sound.</summary>
    /// <param name="gain">Its volume, relative to how it was made.</param>
    /// <param name="pitch">1 as made; 2 an octave up (and half as long), 0.5 an octave down.</param>
    public static void Play(Sound? sound, float gain = 1, float pitch = 1)
    {
        if (sound == null) return;
        Counts.AddOrUpdate(sound.Name, 1, (_, n) => n + 1);
        if (Disabled || volume <= 0) return;
        EnsureStarted();
        Starts.Enqueue(new Voice(sound, gain, Math.Clamp(pitch, 0.25f, 4f)));
    }

    /// <summary>
    /// Plays a long track in time with a game. Call it every Update with how far into the track the game
    /// is now: the mixer keeps the music there, easing out small drift and jumping if it's far off. When
    /// the calls stop (the game is paused, quits or ends) the music stops by itself, and it picks up at the
    /// right place when they resume. A new track is rendered in the background and joins in when it's ready.
    /// </summary>
    /// <param name="seconds">The game's place in the track, as it should be heard now; negative is before the start.</param>
    /// <param name="loop">Wrap round at the track's end, for as long as the seconds keep rising.</param>
    public static void Music(Sound track, double seconds, float gain = 1, bool loop = false)
    {
        var before = music;
        if (before?.Track != track) Counts.AddOrUpdate(track.Name, 1, (_, n) => n + 1);
        if (Disabled)
        {
            music = new MusicCue(track, Task.FromResult(Array.Empty<float>()), seconds, gain, loop, Stopwatch.GetTimestamp());
            return;
        }
        EnsureStarted();
        var samples = before?.Track == track ? before.Samples : track.IsRendered ? Task.FromResult(track.Samples) : Task.Run(() => track.Samples);
        music = new MusicCue(track, samples, seconds, gain, loop, Stopwatch.GetTimestamp());
    }

    /// <summary>Stops everything playing (a game quitting mid-explosion, say).</summary>
    public static void StopAll()
    {
        music = null;
        Starts.Enqueue(Voice.StopAllMarker);
    }

    private static void EnsureStarted()
    {
        if (thread != null) return;
        lock (Gate)
        {
            if (thread != null) return;
            thread = new Thread(Run) { IsBackground = true, Name = "audio mixer", Priority = ThreadPriority.AboveNormal };
            thread.Start();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => stopping = true;
        }
    }

    // ---- The mixer thread

    private static void Run()
    {
        var voices = new List<Voice>();
        var last = new Dictionary<string, long>();
        var mix = new float[Block];
        var pcm = new byte[Block * 2];
        Output? output = null;
        var failures = 0;
        var nextTry = 0L;
        var clock = Stopwatch.StartNew();
        var streaming = false;
        long written = 0; // Samples written since streaming (re)started.
        double startedAt = 0, quietSince = 0;
        var band = new MusicVoice();

        while (!stopping)
        {
            var now = clock.Elapsed.TotalSeconds;
            while (Starts.TryDequeue(out var v))
            {
                if (v == Voice.StopAllMarker)
                {
                    voices.Clear();
                    continue;
                }
                // Rendered here, off the game's thread, the first time a sound plays in this style.
                v.Samples = v.Sound.Samples;
                var ticks = clock.ElapsedTicks;
                if (last.TryGetValue(v.Sound.Name, out var t) && (ticks - t) / (double)Stopwatch.Frequency < SameSoundGap) continue;
                last[v.Sound.Name] = ticks;
                // Too many of one sound, or too many in all: the oldest gives way.
                var same = voices.Where(x => x.Sound == v.Sound).ToList();
                if (same.Count >= MaxSameSound) voices.Remove(same[0]);
                if (voices.Count >= MaxVoices) voices.RemoveAt(0);
                voices.Add(v);
            }

            var cue = music is { Live: true } m && volume > 0 ? m : null;
            var sounding = voices.Count > 0 || cue != null || band.Playing;
            if (sounding) quietSince = now;
            if (!streaming && sounding)
            {
                if (output == null && clock.ElapsedMilliseconds >= nextTry)
                {
                    output = Output.Open();
                    if (output == null)
                    {
                        // No player: try again later (PulseAudio may still be starting at boot).
                        nextTry = clock.ElapsedMilliseconds + Math.Min(60000, 2000L << Math.Min(failures++, 5));
                    }
                    else failures = 0;
                }
                if (output == null)
                {
                    voices.Clear();
                    Thread.Sleep(5);
                    continue;
                }
                // Start (or restart after a quiet spell) on a fresh clock, so the stream never drifts far from now.
                streaming = true;
                startedAt = now;
                written = 0;
            }

            if (streaming)
            {
                var target = (long)((now - startedAt + Lead) * Sound.Rate);
                // Both as of now: the cue's age, and (below) how far ahead of now each block is heard.
                var sinceCue = cue == null ? 0 : Stopwatch.GetElapsedTime(cue.At).TotalSeconds - (clock.Elapsed.TotalSeconds - now);
                // After a stall (a GC pause, a busy CPU), skip the missed time instead of writing
                // it all at once: the player would queue it, and every later sound would be late.
                var lead = (long)(Lead * Sound.Rate);
                if (target - written > 2 * lead) written = target - lead;
                while (written < target)
                {
                    MixBlock(voices, mix);
                    // Where the track should be when this block is heard.
                    var ahead = startedAt + written / (double)Sound.Rate + OutputDelay - now;
                    band.Mix(mix, cue, cue == null ? 0 : cue.Seconds + sinceCue + ahead);
                    for (var i = 0; i < Block; i++)
                    {
                        var s = (short)Math.Clamp(Limit(mix[i] * volume) * 32767f, -32767f, 32767f);
                        pcm[i * 2] = (byte)s;
                        pcm[i * 2 + 1] = (byte)(s >> 8);
                    }
                    if (!output!.Write(pcm))
                    {
                        output.Dispose();
                        output = null;
                        streaming = false;
                        voices.Clear();
                        nextTry = clock.ElapsedMilliseconds + 2000;
                        break;
                    }
                    written += Block;
                }
                // Quiet for a while: stop feeding the player. It falls silent, and the next sound
                // starts a fresh stream right away instead of queuing behind minutes of silence.
                if (!sounding && now - quietSince > IdleAfter) streaming = false;
            }
            Thread.Sleep(4);
        }
        output?.Dispose();
    }

    private static void MixBlock(List<Voice> voices, float[] mix)
    {
        Array.Clear(mix);
        for (var v = voices.Count - 1; v >= 0; v--)
        {
            var voice = voices[v];
            var samples = voice.Samples;
            for (var i = 0; i < Block; i++)
            {
                var p = voice.Position;
                var j = (int)p;
                if (j >= samples.Length - 1)
                {
                    voice.Position = samples.Length;
                    break;
                }
                var f = (float)(p - j);
                mix[i] += (samples[j] + (samples[j + 1] - samples[j]) * f) * voice.Gain;
                voice.Position = p + voice.Pitch;
            }
            if (voice.Position >= samples.Length - 1) voices.RemoveAt(v);
        }
    }

    // Leaves normal levels alone and bends loud peaks down smoothly instead of clipping them.
    private static float Limit(float x)
    {
        const float knee = 0.6f;
        var a = Math.Abs(x);
        if (a <= knee) return x;
        var over = a - knee;
        var bent = knee + (1 - knee) * (float)Math.Tanh(over / (1 - knee));
        return x < 0 ? -bent : bent;
    }

    /// <summary>The one music voice: follows the game's cue and fades over a block when it starts, stops or jumps.</summary>
    private sealed class MusicVoice
    {
        private float[] samples = Array.Empty<float>();
        private double position;
        private float level, dip = 1;
        private bool loop;

        public bool Playing => level > 0;

        public void Mix(float[] mix, MusicCue? cue, double wantedSeconds)
        {
            var wanted = wantedSeconds * Sound.Rate;
            // Loud effects push the music down by up to half at once, and it comes back over about a third of a second.
            var peak = 0f;
            foreach (var s in mix) peak = Math.Max(peak, Math.Abs(s));
            var room = 1 - Math.Clamp((peak - 0.2f) * 1.2f, 0, 0.5f);
            dip = room < dip ? room : dip + (room - dip) * 0.08f;
            if (cue != null && Playing && cue.Samples.Result == samples && Math.Abs(wanted - position) < MusicJump * Sound.Rate)
            {
                // On track: run up to half a percent fast or slow (too little to hear) to stay there.
                Add(mix, cue.Gain * dip, 1 + Math.Clamp((wanted - position) / Sound.Rate * 0.5, -0.005, 0.005));
                return;
            }
            if (Playing) Add(mix, 0, 1);
            if (cue == null) return;
            samples = cue.Samples.Result;
            loop = cue.Loop;
            position = wanted;
            Add(mix, cue.Gain * dip, 1);
        }

        private void Add(float[] mix, float to, double rate)
        {
            for (var i = 0; i < Block; i++, position += rate)
            {
                if (position < 0 || samples.Length == 0 || (!loop && position >= samples.Length - 1)) continue;
                var whole = (long)position;
                var f = (float)(position - whole);
                var j = (int)(whole % samples.Length);
                var k = j + 1 < samples.Length ? j + 1 : 0;
                mix[i] += (samples[j] + (samples[k] - samples[j]) * f) * (level + (to - level) * i / Block);
            }
            level = to;
        }
    }

    private sealed class Voice
    {
        public static readonly Voice StopAllMarker = new(Sound.Silence(0.001), 0, 1);
        public readonly Sound Sound;
        public readonly float Gain, Pitch;
        public float[] Samples = Array.Empty<float>();
        public double Position;

        public Voice(Sound sound, float gain, float pitch)
        {
            Sound = sound;
            Gain = gain;
            Pitch = pitch;
        }
    }

    /// <summary>A player process reading raw PCM on its standard input.</summary>
    private sealed class Output : IDisposable
    {
        private readonly Process process;
        private readonly Stream stdin;

        private Output(Process process)
        {
            this.process = process;
            stdin = process.StandardInput.BaseStream;
        }

        public static Output? Open()
        {
            var rate = Sound.Rate.ToString();
            var custom = Environment.GetEnvironmentVariable("ARCADE_AUDIO_CMD");
            var candidates = new List<(string File, string Args)>();
            if (!string.IsNullOrWhiteSpace(custom))
            {
                var parts = custom.Split(' ', 2);
                candidates.Add((parts[0], parts.Length > 1 ? parts[1] : ""));
            }
            candidates.Add(("pacat", $"--playback --raw --format=s16le --rate={rate} --channels=1 --latency-msec=40 --client-name=arcade"));
            candidates.Add(("aplay", $"-q -t raw -f S16_LE -r {rate} -c 1 --buffer-time=60000"));
            candidates.Add(("play", $"-q -t raw -r {rate} -e signed -b 16 -c 1 -"));
            foreach (var (file, args) in candidates)
            {
                if (!OnPath(file)) continue;
                try
                {
                    var process = Process.Start(new ProcessStartInfo(file, args)
                    {
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                    })!;
                    process.OutputDataReceived += (_, _) => { };
                    process.ErrorDataReceived += (_, e) =>
                    {
                        if (!string.IsNullOrWhiteSpace(e.Data) && !e.Data.Contains("underrun", StringComparison.OrdinalIgnoreCase))
                            Console.WriteLine($"Audio ({file}): {e.Data}");
                    };
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    if (process.WaitForExit(150))
                    {
                        Console.WriteLine($"Audio: {file} quit straight away (exit {process.ExitCode})");
                        continue;
                    }
                    Player = file;
                    Console.WriteLine($"Audio: playing through {file} {args}");
                    return new Output(process);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"Audio: couldn't start {file}: {e.Message}");
                }
            }
            Player = null;
            return null;
        }

        private static bool OnPath(string file) =>
            (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Any(dir => dir.Length > 0 && File.Exists(Path.Combine(dir, file)));

        public bool Write(byte[] pcm)
        {
            try
            {
                if (process.HasExited) throw new IOException($"exited with {process.ExitCode}");
                stdin.Write(pcm, 0, pcm.Length);
                stdin.Flush();
                return true;
            }
            catch (Exception e)
            {
                Console.WriteLine($"Audio: player stopped: {e.Message}");
                Player = null;
                return false;
            }
        }

        public void Dispose()
        {
            try
            {
                stdin.Dispose();
                if (!process.WaitForExit(500)) process.Kill();
            }
            catch
            {
                // Already gone.
            }
            process.Dispose();
        }
    }
}
