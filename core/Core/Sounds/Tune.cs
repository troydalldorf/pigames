namespace Core.Sounds;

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

    public static double Hz(int midi) => 440 * Math.Pow(2, (midi - 69) / 12.0);

    /// <summary>The finished track. Like any sound it's rendered on first use, in the cabinet's style.</summary>
    public Sound ToSound(string name)
    {
        var placed = events.Select(e => (Start: Math.Max(0, (int)Math.Round((e.Beat + leadInBeats) * SecondsPerBeat * Sound.Rate)), e.Sound, e.Gain)).ToArray();
        return Sound.Rendered(name, style =>
        {
            var length = placed.Length == 0 ? 1 : placed.Max(e => e.Start + e.Sound.Render(style).Length);
            var track = new float[length];
            foreach (var (start, sound, gain) in placed)
            {
                var samples = sound.Render(style);
                for (var i = 0; i < samples.Length; i++) track[start + i] += samples[i] * gain;
            }
            return track;
        });
    }
}
