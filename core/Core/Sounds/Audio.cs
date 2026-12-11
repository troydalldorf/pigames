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

    /// <summary>Stops everything playing (a game quitting mid-explosion, say).</summary>
    public static void StopAll() => Starts.Enqueue(Voice.StopAllMarker);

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

            if (voices.Count > 0) quietSince = now;
            if (!streaming && voices.Count > 0)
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
                // After a stall (a GC pause, a busy CPU), skip the missed time instead of writing
                // it all at once: the player would queue it, and every later sound would be late.
                var lead = (long)(Lead * Sound.Rate);
                if (target - written > 2 * lead) written = target - lead;
                while (written < target)
                {
                    MixBlock(voices, mix);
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
                if (voices.Count == 0 && now - quietSince > IdleAfter) streaming = false;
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
