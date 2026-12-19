using System.Globalization;

namespace Core.Sounds;

/// <summary>A major or minor chord: its bass note (MIDI), and whether it's minor.</summary>
public readonly record struct Chord(int Root, bool Minor = false)
{
    public int[] Tones => new[] { Root, Root + (Minor ? 3 : 4), Root + 7 };

    /// <summary>From a name such as "C", "F#m" or "Bb", with its root in the bass octave A1 to G#2.</summary>
    public static Chord Parse(string name, int transpose = 0)
    {
        var minor = name.EndsWith('m');
        var root = Tune.Midi((minor ? name[..^1] : name) + "2") + transpose;
        return new Chord(Tune.Near(root, 33), minor);
    }
}

/// <summary>The music's drum kit.</summary>
public static class Kit
{
    public static readonly Sound Kick = Sound.Tone(Wave.Sine, 150, 45, 0.14, 0.3f, 0.001, 1.2).Named("kick");
    public static readonly Sound Snare = Sound.Noise(0.13, 7000, 2500, 0.15f, 0.001, 1.8)
        .With(Sound.Tone(Wave.Triangle, 210, 150, 0.07, 0.1f, 0.001, 1.5)).Named("snare");
    public static readonly Sound Hat = Sound.Noise(0.035, 11000, 9000, 0.06f, 0.001, 1.5).Named("hat");
    public static readonly Sound OpenHat = Sound.Noise(0.11, 11000, 8000, 0.06f, 0.001, 1.2).Named("open hat");
    public static readonly Sound Crash = Sound.Noise(0.9, 10000, 5000, 0.13f, 0.001, 2.2).Named("crash");
}

/// <summary>
/// A piece of music, written as sounds placed on a beat grid and rendered into one long
/// <see cref="Sound"/> for <see cref="Audio.Music"/>. Rendering it whole keeps every note exactly on the
/// beat, which playing notes one by one from a game's Update can't. Repeated notes are only made once.
/// </summary>
/// <param name="bpm">Beats a minute.</param>
/// <param name="leadInBeats">Beats of track before beat 0, so a count-in can sit on negative beats.</param>
public sealed class Tune(double bpm, double leadInBeats = 0)
{
    private readonly List<(double Beat, Sound Sound, float Gain)> events = new();
    private readonly Dictionary<(Wave, int, double, float, double, double), Sound> made = new();

    public double SecondsPerBeat { get; } = 60 / bpm;

    /// <summary>Places a sound (a drum, say) at a beat.</summary>
    public void Add(double beat, Sound sound, float gain = 1) => events.Add((beat, sound, gain));

    /// <summary>Places a note by MIDI number (60 is middle C, 69 is A 440), lasting some beats.</summary>
    public void Note(double beat, int midi, double beats, Wave wave, float volume, double fade = 0.8, double vibrato = 0)
    {
        var key = (wave, midi, beats, volume, fade, vibrato);
        if (!made.TryGetValue(key, out var sound))
            made[key] = sound = Sound.Tone(wave, Hz(midi), Hz(midi), beats * SecondsPerBeat, volume, 0.004, fade, vibrato, 6);
        Add(beat, sound);
    }

    /// <summary>
    /// A bar of drums, one character a step of a sixteenth: K kick, S snare, h hat, o open hat,
    /// B kick + hat, X snare + hat, anything else a rest.
    /// </summary>
    public void Drums(double beat, string steps)
    {
        for (var i = 0; i < steps.Length; i++)
        {
            var at = beat + i / 4.0;
            var c = steps[i];
            if (c is 'K' or 'B') Add(at, Kit.Kick);
            if (c is 'S' or 'X') Add(at, Kit.Snare);
            if (c is 'h' or 'B' or 'X') Add(at, Kit.Hat);
            if (c == 'o') Add(at, Kit.OpenHat);
        }
    }

    /// <summary>A bar of bass in eighths: r root, f fifth, o octave, anything else a rest.</summary>
    public void Bass(double beat, string steps, Chord chord)
    {
        for (var i = 0; i < steps.Length; i++)
            if (steps[i] is 'r' or 'f' or 'o')
                Note(beat + i / 2.0, chord.Root + steps[i] switch { 'f' => 7, 'o' => 12, _ => 0 }, 0.48, Wave.Triangle, 0.2f, 0.5);
    }

    /// <summary>A bar of accompaniment in sixteenths: 0 1 2 a chord tone, # the whole chord, anything else a rest.</summary>
    public void Comp(double beat, string steps, Chord chord, float volume)
    {
        for (var i = 0; i < steps.Length; i++)
        {
            if (steps[i] == '#') Strum(beat + i / 4.0, chord, 0.24, volume * 0.8f);
            else if (steps[i] is >= '0' and <= '2') Note(beat + i / 4.0, Near(chord.Tones[steps[i] - '0'], 60), 0.3, Wave.Pulse12, volume);
        }
    }

    /// <summary>A whole chord at once.</summary>
    public void Strum(double beat, Chord chord, double beats, float volume)
    {
        foreach (var t in chord.Tones) Note(beat, Near(t, 60), beats, Wave.Pulse25, volume);
    }

    /// <summary>The same note name in the octave starting at <paramref name="low"/>.</summary>
    public static int Near(int midi, int low) => low + ((midi - low) % 12 + 12) % 12;

    /// <summary>The MIDI number of a note such as "A4", "C#5" or "Eb3".</summary>
    public static int Midi(string note) => (int)Math.Round(69 + 12 * Math.Log2(Sound.Frequency(note) / 440));

    /// <summary>
    /// Reads a melody: notes with lengths in beats ("E5:1.5 G5:.5 -:2"; no length means 1), bars split
    /// by "|". Throws when a bar isn't <paramref name="beatsPerBar"/> long, which is how typos show up.
    /// </summary>
    public static List<(double Beat, int Midi, double Beats)> Parse(string melody, int beatsPerBar, int transpose = 0)
    {
        var notes = new List<(double, int, double)>();
        var bars = melody.Split('|');
        for (var bar = 0; bar < bars.Length; bar++)
        {
            double at = 0;
            foreach (var token in bars[bar].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var bits = token.Split(':');
                var beats = bits.Length > 1 ? double.Parse(bits[1], CultureInfo.InvariantCulture) : 1;
                if (bits[0] != "-") notes.Add((bar * beatsPerBar + at, Midi(bits[0]) + transpose, beats));
                at += beats;
            }
            if (Math.Abs(at - beatsPerBar) > 1e-6) throw new ArgumentException($"bar {bar + 1} is {at} beats long: {bars[bar].Trim()}");
        }
        return notes;
    }

    public static double Hz(int midi) => 440 * Math.Pow(2, (midi - 69) / 12.0);

    /// <summary>The finished track. Like any sound it's rendered on first use, in the cabinet's style.</summary>
    public Sound ToSound(string name) => Render(name, null);

    /// <summary>
    /// The track as a loop of exactly some beats, for <see cref="Audio.Music"/> with loop on: whatever
    /// rings past the end is carried round to the start, so there's no seam.
    /// </summary>
    public Sound ToLoop(string name, double beats) => Render(name, (int)Math.Round(beats * SecondsPerBeat * Sound.Rate));

    private Sound Render(string name, int? loop)
    {
        var placed = events.Select(e => (Start: Math.Max(0, (int)Math.Round((e.Beat + leadInBeats) * SecondsPerBeat * Sound.Rate)), e.Sound, e.Gain)).ToArray();
        return Sound.Rendered(name, style =>
        {
            var length = loop ?? (placed.Length == 0 ? 1 : placed.Max(e => e.Start + e.Sound.Render(style).Length));
            var track = new float[length];
            foreach (var (start, sound, gain) in placed)
            {
                var samples = sound.Render(style);
                for (var i = 0; i < samples.Length; i++) track[loop is { } l ? (start + i) % l : start + i] += samples[i] * gain;
            }
            return track;
        });
    }
}
