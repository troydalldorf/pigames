namespace Core.Sounds;

/// <summary>
/// A model of the General Instrument AY-3-8910, the three-voice sound chip in a great many early-80s
/// arcade boards. <see cref="Sound.Tone"/> renders through it when <see cref="Sound.Style"/> is
/// <see cref="SoundStyle.Chip"/>. What makes it sound like 1982 rather than like a clean synth:
/// <list type="bullet">
/// <item>Pitch is a 12-bit divider of the chip's clock, so notes land a little sharp or flat, and high
/// notes jump between the few periods available.</item>
/// <item>Volume is 4 bits through the chip's logarithmic DAC: fades are 16 audible stairs.</item>
/// <item>The only wave is a square. Noise is a 17-bit shift register with a 5-bit period: gritty, not
/// smooth hiss. Saws and triangles come from the hardware envelope run at audio speed (the "buzzer"
/// trick), so they're as coarse as its period allows.</item>
/// <item>A game's sound driver wrote the registers once a video frame, so slides, vibrato and fades
/// move in 60 Hz steps.</item>
/// </list>
/// The chip is stepped at its own tick rate and averaged down to <see cref="Sound.Rate"/>, then
/// rounded off by a gentle filter like the RC network on an arcade board.
/// </summary>
public static class Ay8910
{
    /// <summary>The usual arcade clock: half the NTSC colour-burst crystal.</summary>
    public const double Clock = 1_789_772.5;

    /// <summary>How often the "driver" rewrites the registers, as a game's vblank interrupt did.</summary>
    public const double DriverHz = 60;

    /// <summary>The tone counters tick at clock / 8; noise and envelope counters at half that.</summary>
    private const double TicksPerSample = Clock / 8 / Sound.Rate;

    /// <summary>The chip's 16 output levels, measured, normalized (0 is silent, 15 is full).</summary>
    private static readonly float[] Levels =
    {
        0f, 0.0128f, 0.0185f, 0.0271f, 0.0400f, 0.0591f, 0.0824f, 0.1346f,
        0.1586f, 0.2549f, 0.3561f, 0.4470f, 0.5641f, 0.7083f, 0.8422f, 1f,
    };

    /// <summary>Lowest tone the 12-bit period allows (about 27 Hz) and the noise's lowest rate.</summary>
    public static readonly double LowestTone = Clock / (16 * 4095);

    // Above these, the envelope period is too coarse to hold a pitch, so the wave falls back to a square.
    private const double MaxBuzzSaw = 440, MaxBuzzTriangle = 220;

    // Loudness matching: a clean wave's RMS over the chip square's, so switching style keeps the balance.
    private const double TriangleRms = 0.57735, SineRms = 0.70711, NoiseRms = 0.57735;

    private enum Mode { Square, Noise, Saw, Triangle }

    private static readonly double SawMean, SawRms, TriangleMean, TriangleRmsEnv;

    static Ay8910()
    {
        // The buzzer's waves are the DAC levels swept up and down; centre them and measure them once.
        (SawMean, SawRms) = Measure(Enumerable.Range(0, 16).Select(i => Levels[15 - i]));
        (TriangleMean, TriangleRmsEnv) = Measure(Enumerable.Range(0, 32).Select(i => Levels[i < 16 ? i : 31 - i]));
    }

    private static (double Mean, double Rms) Measure(IEnumerable<float> values)
    {
        var v = values.ToArray();
        var mean = v.Average();
        return (mean, Math.Sqrt(v.Average(x => (x - mean) * (x - mean))));
    }

    /// <summary>The frequency the chip really plays when asked for <paramref name="hz"/>.</summary>
    public static double TonePlayed(double hz) => Clock / (16 * TonePeriod(hz));

    private static int TonePeriod(double hz) => Math.Clamp((int)Math.Round(Clock / (16 * Math.Max(1, hz))), 1, 4095);

    /// <summary>The nearest of the 16 DAC levels to a wanted peak-to-peak level (0 to 1).</summary>
    public static int Level(double wanted)
    {
        if (wanted < Levels[1] * 0.6) return 0;
        var best = 1;
        var err = double.MaxValue;
        for (var i = 1; i < 16; i++)
        {
            var e = Math.Abs(Math.Log(Levels[i] / wanted));
            if (e < err) { err = e; best = i; }
        }
        return best;
    }

    /// <summary>One <see cref="Sound.Tone"/>, as the chip would play it from a 60 Hz driver.</summary>
    internal static float[] Tone(Wave wave, double from, double to, double seconds, float volume,
        double attack, double fade, double vibrato, double vibratoHz)
    {
        var n = Math.Max(1, (int)(seconds * Sound.Rate));
        var output = new float[n];

        // Fast vibrato needs the driver to run faster than vblank, as games did with a timer interrupt.
        var driverHz = vibrato > 0 ? Math.Max(DriverHz, vibratoHz * 4) : DriverHz;
        var frame = Math.Max(1, (int)Math.Round(Sound.Rate / driverHz));

        // Chip state.
        int toneCount = 0, noiseCount = 0, envCount = 0, envStep = 0;
        var toneBit = false;
        uint lfsr = 1;
        double tickDebt = 0;

        // Registers, rewritten by the driver each frame.
        var mode = Mode.Square;
        int tonePeriod = 1, noisePeriod = 1, envPeriod = 1, level = 0;
        var gateNoise = false;
        double gain = 0;

        var lowPass = 0.0;
        var smoothing = 1 - Math.Exp(-2 * Math.PI * 9000 / Sound.Rate);

        for (var i = 0; i < n; i++)
        {
            if (i % frame == 0)
            {
                // The driver: where the slide, vibrato and fade have got to, rounded to what the chip can do.
                var p = i / (double)n;
                var f = from * Math.Pow(to / from, p);
                if (vibrato > 0) f *= 1 + vibrato * Math.Sin(2 * Math.PI * vibratoHz * i / Sound.Rate);
                // The frame's level is its average loudness, so a blip a frame or two long keeps its weight.
                var amplitude = volume * FrameShape(i, Math.Min(n, i + frame), n, attack, fade);
                (mode, var rms) = wave switch
                {
                    Wave.Noise => (Mode.Noise, NoiseRms),
                    Wave.Saw when f <= MaxBuzzSaw => (Mode.Saw, TriangleRms),
                    Wave.Triangle when f <= MaxBuzzTriangle => (Mode.Triangle, TriangleRms),
                    Wave.Sine when f <= MaxBuzzTriangle => (Mode.Triangle, SineRms),
                    Wave.Triangle or Wave.Saw => (Mode.Square, TriangleRms),
                    Wave.Sine => (Mode.Square, SineRms),
                    _ => (Mode.Square, 1.0),
                };
                // A square of peak-to-peak L has RMS L/2: pick the level that keeps the clean wave's RMS.
                level = Level(2 * amplitude * rms);
                switch (mode)
                {
                    case Mode.Square:
                        tonePeriod = TonePeriod(f);
                        break;
                    case Mode.Noise:
                        // Noise slower than the shift register can go: gate it with a low tone in the
                        // same channel (the chip ANDs them), which turns hiss into a rumble.
                        noisePeriod = Math.Clamp((int)Math.Round(Clock / (16 * f)), 1, 31);
                        gateNoise = f < 1200;
                        if (gateNoise) tonePeriod = TonePeriod(f);
                        break;
                    case Mode.Saw:
                        envPeriod = Math.Clamp((int)Math.Round(Clock / (256 * f)), 1, 65535);
                        gain = Levels[level] / 2 / SawRms;
                        break;
                    case Mode.Triangle:
                        envPeriod = Math.Clamp((int)Math.Round(Clock / (512 * f)), 1, 65535);
                        gain = Levels[level] / 2 / TriangleRmsEnv;
                        break;
                }
            }

            // The chip, ticked at its own rate and averaged over this output sample.
            tickDebt += TicksPerSample;
            var ticks = (int)tickDebt;
            tickDebt -= ticks;
            double sum = 0;
            var l = Levels[level];
            for (var t = 0; t < ticks; t++)
            {
                if (++toneCount >= tonePeriod)
                {
                    toneCount = 0;
                    toneBit = !toneBit;
                }
                // Noise and envelope count at half the tone rate.
                if ((t & 1) == 0)
                {
                    if (++noiseCount >= noisePeriod)
                    {
                        noiseCount = 0;
                        var bit = (lfsr ^ (lfsr >> 3)) & 1;
                        lfsr = (lfsr >> 1) | (bit << 16);
                    }
                    if (++envCount >= envPeriod)
                    {
                        envCount = 0;
                        envStep = (envStep + 1) & 31;
                    }
                }
                sum += mode switch
                {
                    Mode.Square => toneBit ? l * 0.5 : -l * 0.5,
                    Mode.Noise when gateNoise => (lfsr & 1) == 1 && toneBit ? l * 0.75 : -l * 0.25,
                    Mode.Noise => (lfsr & 1) == 1 ? l * 0.5 : -l * 0.5,
                    // Shape 8: a falling saw, repeating. Shape 10: a triangle.
                    Mode.Saw => (Levels[15 - (envStep & 15)] - SawMean) * gain,
                    _ => (Levels[envStep < 16 ? envStep : 31 - envStep] - TriangleMean) * gain,
                };
            }
            var v = ticks > 0 ? sum / ticks : 0;
            lowPass += (v - lowPass) * smoothing;
            output[i] = (float)lowPass;
        }

        // The chip stops dead; only the last millisecond and a half is eased, so mixing doesn't crackle.
        var tail = Math.Min(n, (int)(Sound.Rate * 0.0015));
        for (var i = 0; i < tail; i++) output[n - 1 - i] *= i / (float)tail;
        return output;
    }

    private static double FrameShape(int start, int end, int n, double attack, double fade)
    {
        const int points = 8;
        double energy = 0;
        for (var k = 0; k < points; k++)
        {
            var a = Shape(start + (end - start) * (k + 0.5) / points, n, attack, fade);
            energy += a * a;
        }
        return Math.Sqrt(energy / points);
    }

    /// <summary>The same attack and fade as a clean tone, minus its click-guard tail.</summary>
    private static double Shape(double i, int n, double attack, double fade)
    {
        var t = i / Sound.Rate;
        var a = attack > 0 ? Math.Min(1, t / attack) : 1;
        var d = fade <= 0 ? 1 : Math.Pow(1 - i / (double)n, fade);
        return a * d;
    }
}
