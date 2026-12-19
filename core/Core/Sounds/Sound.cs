namespace Core.Sounds;

/// <summary>The shape of a synthesized tone. The pulses are thinner squares: brighter and buzzier.</summary>
public enum Wave
{
    Square,
    Pulse25,
    Pulse12,
    Triangle,
    Saw,
    Sine,
    /// <summary>Random levels held for one cycle of the tone's frequency: hiss when high, rumble when low.</summary>
    Noise,
}

/// <summary>How sounds are rendered: by the clean synth, or through a model of a 1982 arcade sound chip.</summary>
public enum SoundStyle
{
    Clean,
    /// <summary>Through <see cref="Ay8910"/>: stepped volume, divider pitch, shift-register noise, 60 Hz driver.</summary>
    Chip,
}

/// <summary>
/// A short sound, synthesized in code the way old arcade sound chips made them. Build one from
/// <see cref="Tone"/>, <see cref="Noise"/> and <see cref="Notes"/>, then chain with <see cref="Then"/>
/// (one after the other) and <see cref="With"/> (at the same time). Sounds are immutable, so make them
/// once (as static fields) and play them with <see cref="Audio.Play"/> as often as you like.
/// A sound keeps its recipe and is rendered to samples at <see cref="Rate"/> the first time it's
/// needed in each <see cref="SoundStyle"/>, so the cabinet's style setting changes every game's sounds.
/// </summary>
public sealed class Sound
{
    public const int Rate = 22050;

    /// <summary>The style sounds render in; the cabinet's settings set it.</summary>
    public static SoundStyle Style { get; set; } = SoundStyle.Chip;

    public string Name { get; }
    private readonly Recipe recipe;

    /// <summary>The sound in the current <see cref="Style"/>.</summary>
    public float[] Samples => recipe.Get(Style);
    /// <summary>Whether it's been rendered in the current style, so playing it costs nothing.</summary>
    public bool IsRendered => recipe.Has(Style);
    /// <summary>The sound in a given style.</summary>
    public float[] Render(SoundStyle style) => recipe.Get(style);
    public double Seconds => Samples.Length / (double)Rate;

    private Sound(string name, Func<SoundStyle, float[]> render) : this(name, new Recipe(render))
    {
    }

    private Sound(string name, Recipe recipe)
    {
        Name = name;
        this.recipe = recipe;
    }

    /// <summary>Rendered once per style, on first use; anyone else who asks meanwhile waits for it.</summary>
    private sealed class Recipe(Func<SoundStyle, float[]> render)
    {
        private float[]? clean, chip;

        public bool Has(SoundStyle style) => (style == SoundStyle.Chip ? Volatile.Read(ref chip) : Volatile.Read(ref clean)) != null;

        public float[] Get(SoundStyle style)
        {
            ref var made = ref style == SoundStyle.Chip ? ref chip : ref clean;
            if (Volatile.Read(ref made) is { } ready) return ready;
            lock (this)
            {
                if (made == null) Volatile.Write(ref made, render(style));
                return made!;
            }
        }
    }

    /// <summary>A sound from samples made some other way; it plays the same in every style.</summary>
    public static Sound FromSamples(string name, float[] samples) => new(name, _ => samples);

    /// <summary>A sound rendered by a function of the style, the first time each style is needed.</summary>
    public static Sound Rendered(string name, Func<SoundStyle, float[]> render) => new(name, render);

    /// <summary>
    /// A tone sliding from <paramref name="from"/> to <paramref name="to"/> Hz over <paramref name="seconds"/>.
    /// </summary>
    /// <param name="volume">Peak level, 0 to 1. Around 0.3 is a normal effect; several play at once.</param>
    /// <param name="attack">Seconds to rise to full volume; a few milliseconds avoids a click.</param>
    /// <param name="fade">How it dies away: 0 holds full volume to the end, 1 fades evenly, 3 drops fast then tails off.</param>
    /// <param name="vibrato">Pitch wobble as a fraction of the frequency (0.03 is a gentle warble).</param>
    /// <param name="vibratoHz">How fast the wobble goes.</param>
    public static Sound Tone(Wave wave, double from, double to, double seconds, float volume = 0.3f,
        double attack = 0.003, double fade = 1, double vibrato = 0, double vibratoHz = 8)
    {
        return new Sound($"tone {from:0}-{to:0}", style => style == SoundStyle.Chip
            ? Ay8910.Tone(wave, from, to, seconds, volume, attack, fade, vibrato, vibratoHz)
            : CleanTone(wave, from, to, seconds, volume, attack, fade, vibrato, vibratoHz));
    }

    private static float[] CleanTone(Wave wave, double from, double to, double seconds, float volume,
        double attack, double fade, double vibrato, double vibratoHz)
    {
        var n = Math.Max(1, (int)(seconds * Rate));
        var samples = new float[n];
        var phase = 0.0;
        var held = 0f;
        var random = new Random(unchecked((int)(from * 131 + to * 17 + seconds * 1000)));
        for (var i = 0; i < n; i++)
        {
            var p = i / (double)n;
            // Slide in pitch (exponentially, so it sounds even), plus any vibrato.
            var f = from * Math.Pow(to / from, p);
            if (vibrato > 0) f *= 1 + vibrato * Math.Sin(2 * Math.PI * vibratoHz * i / Rate);
            var last = phase;
            phase += f / Rate;
            if (phase >= 1) phase -= Math.Floor(phase);
            if (wave == Wave.Noise && phase < last) held = (float)(random.NextDouble() * 2 - 1);
            var v = wave switch
            {
                Wave.Square => phase < 0.5 ? 1f : -1f,
                Wave.Pulse25 => phase < 0.25 ? 1f : -1f,
                Wave.Pulse12 => phase < 0.125 ? 1f : -1f,
                Wave.Triangle => (float)(phase < 0.5 ? phase * 4 - 1 : 3 - phase * 4),
                Wave.Saw => (float)(phase * 2 - 1),
                Wave.Sine => (float)Math.Sin(2 * Math.PI * phase),
                _ => held,
            };
            samples[i] = v * volume * Envelope(i, n, attack, fade);
        }
        return samples;
    }

    /// <summary>
    /// Noise whose grain slides from <paramref name="from"/> to <paramref name="to"/> Hz: high is a hiss
    /// (a shot, a splash), low is a rumble (an explosion).
    /// </summary>
    public static Sound Noise(double seconds, double from = 8000, double to = 2000, float volume = 0.3f,
        double attack = 0.002, double fade = 1.5) =>
        Tone(Wave.Noise, from, to, seconds, volume, attack, fade).Named($"noise {from:0}-{to:0}");

    public static Sound Silence(double seconds)
    {
        var n = Math.Max(1, (int)(seconds * Rate));
        return new("silence", _ => new float[n]);
    }

    /// <summary>
    /// A tune from note names, one per beat: "C5 E5 G5 C6". Add ":2" to hold a note two beats
    /// (":0.5" for half), "-" for a rest, and "#" or "b" for sharps and flats ("F#4", "Bb3").
    /// </summary>
    public static Sound Notes(string notes, double beat, Wave wave = Wave.Square, float volume = 0.22f,
        double fade = 0.7, double vibrato = 0)
    {
        var parts = new List<Sound>();
        foreach (var token in notes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var bits = token.Split(':');
            var beats = bits.Length > 1 ? double.Parse(bits[1], System.Globalization.CultureInfo.InvariantCulture) : 1;
            var seconds = beat * beats;
            if (bits[0] == "-") parts.Add(Silence(seconds));
            else
            {
                var f = Frequency(bits[0]);
                parts.Add(Tone(wave, f, f, seconds, volume, 0.004, fade, vibrato, 6));
            }
        }
        return new Sound($"notes {notes}", style => parts.SelectMany(p => p.Render(style)).ToArray());
    }

    /// <summary>The frequency of a note such as "A4" (440 Hz), "C#5" or "Eb3".</summary>
    public static double Frequency(string note)
    {
        var names = new Dictionary<char, int> { ['C'] = 0, ['D'] = 2, ['E'] = 4, ['F'] = 5, ['G'] = 7, ['A'] = 9, ['B'] = 11 };
        var semis = names[char.ToUpperInvariant(note[0])];
        var i = 1;
        if (i < note.Length && note[i] == '#') { semis++; i++; }
        else if (i < note.Length && note[i] == 'b') { semis--; i++; }
        var octave = int.Parse(note[i..]);
        var midi = (octave + 1) * 12 + semis;
        return 440 * Math.Pow(2, (midi - 69) / 12.0);
    }

    /// <summary>This sound, then <paramref name="next"/>.</summary>
    public Sound Then(Sound next) => new(Name, style => Render(style).Concat(next.Render(style)).ToArray());

    /// <summary>This sound and <paramref name="other"/> together, starting <paramref name="delay"/> seconds apart.</summary>
    public Sound With(Sound other, double delay = 0)
    {
        var offset = (int)(delay * Rate);
        return new Sound(Name, style =>
        {
            var a = Render(style);
            var b = other.Render(style);
            var mixed = new float[Math.Max(a.Length, offset + b.Length)];
            a.CopyTo(mixed, 0);
            for (var i = 0; i < b.Length; i++) mixed[offset + i] += b[i];
            return mixed;
        });
    }

    /// <summary>Repeats of this sound, each <paramref name="delay"/> later and <paramref name="feedback"/> as loud.</summary>
    public Sound Echo(double delay = 0.09, float feedback = 0.4f, int repeats = 2)
    {
        var result = this;
        var gain = 1f;
        for (var r = 1; r <= repeats; r++)
        {
            gain *= feedback;
            result = result.With(Louder(gain), delay * r);
        }
        return result;
    }

    /// <summary>The same sound at <paramref name="gain"/> times the volume.</summary>
    public Sound Louder(float gain) => new(Name, style => Render(style).Select(s => s * gain).ToArray());

    /// <summary>The same sound played <paramref name="times"/> times in a row.</summary>
    public Sound Repeat(int times, double gap = 0)
    {
        var result = this;
        for (var i = 1; i < times; i++) result = gap > 0 ? result.Then(Silence(gap)).Then(this) : result.Then(this);
        return result;
    }

    /// <summary>The same sound under a name, which is what the log and the mixer's repeat guard go by.</summary>
    public Sound Named(string name) => new(name, recipe);

    private static float Envelope(int i, int n, double attack, double fade)
    {
        var t = i / (double)Rate;
        var a = attack > 0 ? Math.Min(1, t / attack) : 1;
        var p = i / (double)n;
        // The last few milliseconds always ramp to zero, so nothing ends on a click.
        var tail = Math.Min(1, (n - i) / (Rate * 0.004));
        var d = fade <= 0 ? 1 : Math.Pow(1 - p, fade);
        return (float)(a * d * tail);
    }
}
