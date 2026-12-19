namespace Core.Sounds;

/// <summary>
/// The parts of a looping tune, as text. Chords has one chord a bar ("Em Em C D"); Lead has the same
/// number of bars, split by "|", each four beats ("E5:1.5 G5:.5 B5:1 -:1"). The rest are one-bar
/// patterns that follow the chords.
/// </summary>
/// <param name="Bass">Eight steps: r root, f fifth, o octave, . rest.</param>
/// <param name="Comp">Sixteen steps: 0 1 2 a chord tone, # the whole chord, . rest.</param>
/// <param name="Drums">Sixteen steps, see <see cref="Tune.Drums"/>, for the calmest version.</param>
/// <param name="FullDrums">The same, for every version above it.</param>
/// <param name="Harmony">Adds a second voice under the lead, on the nearest chord note at least a third below.</param>
/// <param name="Echo">Beats until the lead is heard again, softer, and once more softer still; 0 for none.</param>
public record Arrangement(string Chords, string Lead, string Bass, string Comp, string Drums, string FullDrums, Wave Voice = Wave.Pulse25, bool Harmony = false, double Echo = 0);

/// <summary>
/// A looping tune in one or more versions, each faster and fuller than the last, so the music can rise
/// with the game: from the second version the full drums come in, and the top one doubles the lead.
/// Play it with a <see cref="MusicLoop"/>.
/// </summary>
public sealed class Song
{
    public const int BeatsPerBar = 4;
    private readonly Sound[] versions;
    private readonly double[] bpms;
    private Task? rendering;

    /// <param name="bpms">A tempo for each version, calmest first.</param>
    /// <param name="transpose">Semitones up or down, so one tune can serve several worlds.</param>
    public Song(string name, Arrangement parts, double[] bpms, int transpose = 0)
    {
        Name = name;
        this.bpms = bpms;
        var chords = parts.Chords.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(c => Chord.Parse(c, transpose)).ToArray();
        Chords = chords;
        Bars = chords.Length;
        Lead = Tune.Parse(parts.Lead, BeatsPerBar, transpose);
        if (Lead.Count == 0 || parts.Lead.Split('|').Length != Bars) throw new ArgumentException($"{name}: the lead needs {Bars} bars, one for each chord");
        versions = bpms.Select((bpm, i) => Write(parts, bpm, i, top: i > 0 && i == bpms.Length - 1)).ToArray();
    }

    public string Name { get; }
    public int Bars { get; }
    public int Versions => versions.Length;
    public IReadOnlyList<Chord> Chords { get; }
    public IReadOnlyList<(double Beat, int Midi, double Beats)> Lead { get; }
    public double Bpm(int version) => bpms[version];
    public Sound Track(int version) => versions[version];

    /// <summary>Whether a version can start without a wait.</summary>
    public bool Ready(int version) => !Audio.Enabled || versions[version].IsRendered;

    /// <summary>Renders every version in the background, calmest first. Safe to call every frame.</summary>
    public void Prepare()
    {
        if (!Audio.Enabled) return;
        rendering ??= Task.Run(() => { foreach (var v in versions) _ = v.Samples; });
    }

    private Sound Write(Arrangement parts, double bpm, int version, bool top)
    {
        var tune = new Tune(bpm);
        for (var bar = 0; bar < Bars; bar++)
        {
            var at = bar * (double)BeatsPerBar;
            var chord = Chords[bar];
            tune.Drums(at, version == 0 ? parts.Drums : parts.FullDrums);
            tune.Bass(at, parts.Bass, chord);
            tune.Comp(at, parts.Comp, chord, top ? 0.055f : 0.045f);
            // A fill into each eight bars, and a crash as the next begins.
            if (version > 0 && bar % 8 == 7)
                for (var i = 0; i < 4; i++) tune.Add(at + 3 + i / 4.0, Kit.Snare, 0.4f + i * 0.15f);
            if (version > 0 && bar % 8 == 0) tune.Add(at, Kit.Crash, 0.7f);
        }
        foreach (var (beat, midi, beats) in Lead)
        {
            tune.Note(beat, midi, beats * 0.94, parts.Voice, 0.14f, 0.6, beats >= 2 ? 0.01 : 0);
            for (var e = 1; e <= 2 && parts.Echo > 0; e++)
                tune.Note(beat + parts.Echo * e, midi, beats * 0.94, parts.Voice, e == 1 ? 0.05f : 0.02f, 0.6);
            if (parts.Harmony)
            {
                var below = Chords[(int)beat / BeatsPerBar].Tones.Max(t => Tune.Near(t, midi - 14));
                tune.Note(beat, below, beats * 0.94, Wave.Pulse25, 0.07f, 0.6);
            }
            if (top) tune.Note(beat, midi - 12, beats * 0.94, Wave.Square, 0.05f, 0.6);
        }
        return tune.ToLoop(Name, Bars * BeatsPerBar);
    }
}

/// <summary>
/// Plays <see cref="Song"/>s behind a game. Call <see cref="Play"/> from Update for as long as there
/// should be music; when the calls stop (paused, between rounds, game over) so does the music, and it
/// carries on from the same place when they start again. A change of song is immediate. A change of
/// version waits for a bar line, or the end of a four-bar phrase to calm down, so it sounds meant.
/// </summary>
public sealed class MusicLoop
{
    private Song? song;
    private int version;
    private double beat;
    private long last;

    // For tests and tools.
    public Song? Playing => song;
    public int Version => version;
    public double Beat => beat;

    /// <param name="intensity">Which version the game wants now; past the song's last, the last.</param>
    /// <param name="seconds">Time since the last call; tests pass it, games leave it to the clock.</param>
    public void Play(Song next, int intensity = 0, float gain = 0.6f, double? seconds = null)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var dt = seconds ?? (last == 0 ? 0 : Math.Min(0.2, System.Diagnostics.Stopwatch.GetElapsedTime(last, now).TotalSeconds));
        last = now;
        next.Prepare();
        intensity = Math.Clamp(intensity, 0, next.Versions - 1);
        if (next != song)
        {
            song = next;
            version = next.Ready(intensity) ? intensity : 0;
            beat = 0;
        }
        else
        {
            var before = beat;
            beat += dt * song.Bpm(version) / 60;
            if (intensity != version && song.Ready(intensity))
            {
                var every = intensity > version ? Song.BeatsPerBar : Song.BeatsPerBar * 4;
                var line = (Math.Floor(before / every) + 1) * every;
                if (beat >= line)
                {
                    beat = line + (beat - line) * song.Bpm(intensity) / song.Bpm(version);
                    version = intensity;
                }
            }
        }
        Audio.Music(song.Track(version), beat * 60 / song.Bpm(version), gain, loop: true);
    }
}
