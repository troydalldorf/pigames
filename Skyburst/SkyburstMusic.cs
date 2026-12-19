using Core.Sounds;
using Skyburst.Bits;

namespace Skyburst;

/// <summary>
/// Writes each show's music from its chart, so the rockets carry the tune: every rocket's moment is a
/// lead note, low for red, middle for green and high for blue, and a willow is a long one. Under it go drums,
/// bass and chords that follow the chart's sections. Harbour is easygoing, Carnival bounces,
/// and New Year drives, then closes on Auld Lang Syne (a traditional tune) while the year hangs in the sky.
/// Track time 0 is show time 0, so it plays at <see cref="SkyburstGame.ShowMs"/>.
/// </summary>
internal static class SkyburstMusic
{
    private static readonly Sound Kick = Sound.Tone(Wave.Sine, 150, 45, 0.14, 0.3f, 0.001, 1.2).Named("kick");
    private static readonly Sound Snare = Sound.Noise(0.13, 7000, 2500, 0.15f, 0.001, 1.8)
        .With(Sound.Tone(Wave.Triangle, 210, 150, 0.07, 0.1f, 0.001, 1.5)).Named("snare");
    private static readonly Sound Hat = Sound.Noise(0.035, 11000, 9000, 0.06f, 0.001, 1.5).Named("hat");
    private static readonly Sound OpenHat = Sound.Noise(0.11, 11000, 8000, 0.06f, 0.001, 1.2).Named("open hat");
    private static readonly Sound Crash = Sound.Noise(0.9, 10000, 5000, 0.13f, 0.001, 2.2).Named("crash");

    /// <summary>A chord: its bass note (MIDI), and whether it's minor.</summary>
    private readonly record struct Chord(int Root, bool Minor = false)
    {
        public int[] Tones => new[] { Root, Root + (Minor ? 3 : 4), Root + 7 };
    }

    // Drums are 16 steps to the bar: K kick, S snare, h hat, o open hat, B kick + hat, X snare + hat.
    /// <param name="Key">The scale's tonic, any octave; all three shows are in major keys.</param>
    /// <param name="Phrase">A chord for each bar of the eight-bar verse (3), build (2), chorus (3) cycle.</param>
    /// <param name="Bass">Eight steps to the bar: r root, f fifth, o octave.</param>
    /// <param name="Comp">Sixteen steps to the bar: digits pick a chord tone, # plays the whole chord.</param>
    private record Style(int Key, Chord[] Phrase, Chord[] Finale, string Verse, string Chorus, string Bass, string Comp, Wave Lead);

    private static readonly Style[] Styles =
    {
        // Harbour, D major: a slow sway with a rolling harp.
        new(62, new Chord[] { new(38), new(35, true), new(43), new(40, true), new(45), new(38), new(43), new(45) },
            new Chord[] { new(43), new(45) },
            "K...h...S...h...", "B...h.h.X...h.K.", "r..rf...", "0.1.2.1.0.1.2.1.", Wave.Pulse25),
        // Carnival, G major: oom-pah bass, chords on the off-beats, shuffling hats.
        new(67, new Chord[] { new(43), new(36), new(43), new(45, true), new(38), new(43), new(36), new(38) },
            new Chord[] { new(36), new(38) },
            "B.hhXhh.B.hKXhh.", "B.hKXhhKB.hKXhoh", "r.f.r.f.", "..#...#...#..##.", Wave.Square),
        // New Year, F major by way of D minor: four on the floor, octave bass, running arpeggios.
        new(65, new Chord[] { new(38, true), new(34), new(41), new(43, true), new(36), new(41), new(34), new(36) },
            new Chord[] { new(34), new(36) },
            "B.o.X.o.B.o.X.o.", "BhohXhohBhohXhoX", "rororoRo", "0120120120120121", Wave.Pulse25),
    };

    /// <summary>The show's track. Also gives each rocket its lead note, so its hit can chime in tune.</summary>
    public static Sound For(Chart chart)
    {
        var style = Styles[chart.Spec.Level];
        var tune = new Tune(chart.Spec.Bpm, Chart.CountInBeats);

        // Count-in: a tick on every beat, louder and with a kick for the last four.
        for (var beat = -Chart.CountInBeats; beat < 0; beat++)
        {
            var near = beat >= -4;
            tune.Add(beat, near ? Snare : Hat, near ? 0.6f : 1.4f);
            if (near) tune.Add(beat, Kick, 0.7f);
            if (beat % 4 == 0) Strum(tune, beat, style.Phrase[0], 4, 0.035f);
        }

        for (var bar = 0; bar < chart.Spec.Bars; bar++) Bar(tune, style, chart, bar);
        Lead(tune, style, chart);

        var end = chart.Spec.Bars * 4;
        if (chart.Spec.Level == 2) AuldLangSyne(tune, end);
        else Outro(tune, style, end);
        return tune.ToSound($"skyburst {chart.Spec.Name.ToLowerInvariant()} music");
    }

    private static Chord ChordAt(Style style, Chart chart, int bar) =>
        bar < 2 ? style.Phrase[bar == 0 ? 0 : 7]
        : bar >= chart.Spec.Bars - 2 ? style.Finale[bar - (chart.Spec.Bars - 2)]
        : style.Phrase[(bar - 2) % 8];

    private static void Bar(Tune tune, Style style, Chart chart, int bar)
    {
        var section = chart.SectionOf(bar);
        var chord = ChordAt(style, chart, bar);
        var start = bar * 4.0;
        var big = section is Section.Chorus or Section.Finale;

        // A crash opens the first bar of a chorus and of the finale.
        if (big && chart.SectionOf(bar - 1) != section) tune.Add(start, Crash);

        if (section == Section.Build)
        {
            // Kick on the beat and a snare roll that fills in and swells over the build's two bars.
            var second = chart.SectionOf(bar - 1) == Section.Build;
            for (var i = 0; i < 4; i++) tune.Add(start + i, Kick, 0.8f);
            var step = second ? 1 : 2;
            for (var i = 0; i < 16; i += step) tune.Add(start + i / 4.0, Snare, 0.25f + (i + (second ? 16 : 0)) / 32f * 0.55f);
        }
        else
        {
            var drums = big ? style.Chorus : style.Verse;
            for (var i = 0; i < 16; i++)
            {
                var c = drums[i];
                // The opening keeps only the hats and kicks.
                if (c is 'K' or 'B') tune.Add(start + i / 4.0, Kick);
                if (c is 'S' or 'X' && section != Section.Opening) tune.Add(start + i / 4.0, Snare);
                if (c is 'h' or 'B' or 'X') tune.Add(start + i / 4.0, Hat);
                if (c == 'o') tune.Add(start + i / 4.0, OpenHat);
            }
        }

        for (var i = 0; i < 8; i++)
        {
            var c = style.Bass[i];
            if (c == '.') continue;
            var midi = chord.Root + char.ToLowerInvariant(c) switch { 'f' => 7, 'o' => 12, _ => 0 };
            tune.Note(start + i / 2.0, midi, 0.48, Wave.Triangle, 0.2f, 0.5);
        }

        var level = big ? 0.06f : 0.045f;
        for (var i = 0; i < 16; i++)
        {
            var c = style.Comp[i];
            if (c == '.') continue;
            if (c == '#') Strum(tune, start + i / 4.0, chord, 0.24, level * 0.8f);
            else tune.Note(start + i / 4.0, Near(chord.Tones[c - '0'], 60), 0.3, Wave.Pulse12, level);
        }
    }

    /// <summary>The rockets' own line.</summary>
    private static void Lead(Tune tune, Style style, Chart chart)
    {
        var last = -1;
        foreach (var n in chart.Notes)
        {
            var beat = chart.BeatAt(n.TimeMs);
            var tones = ChordAt(style, chart, (int)Math.Floor(beat / 4 + 1e-6)).Tones.Select(t => Near(t, 69)).OrderBy(t => t).ToArray();
            var midi = n.Lane == Lane.Up ? tones[0] + 12 : tones[(int)n.Lane];
            // Between beats, a repeated note steps up the scale instead, so runs move.
            var offBeat = Math.Abs(beat - Math.Round(beat)) > 0.25;
            if (offBeat && midi == last) midi = StepUp(midi, style.Key);
            last = midi;
            n.Pitch = Tune.Hz(midi);
            if (n.Hold) tune.Note(beat, midi, (n.EndMs - n.TimeMs) / chart.BeatMs, style.Lead, 0.13f, 0.4, 0.012);
            else tune.Note(beat, midi, 0.46, style.Lead, 0.15f, 0.9);
            if (n.Lane == Lane.Up) tune.Add(beat, Crash, 0.6f);
        }
    }

    /// <summary>A climbing flourish under the closing barrage, and a last chord.</summary>
    private static void Outro(Tune tune, Style style, double at)
    {
        var home = style.Phrase[0];
        tune.Add(at, Crash);
        for (var i = 0; i < 16; i++)
        {
            tune.Note(at + i / 2.0, Near(home.Tones[i % 3], 60) + i / 6 * 12, 0.5, style.Lead, 0.1f);
            if (i % 2 == 0) tune.Add(at + i / 2.0, Kick, 0.8f);
            if (i >= 8) tune.Add(at + i / 2.0, Snare, 0.3f + (i - 8) * 0.07f);
            if (i % 4 == 0) tune.Note(at + i / 2.0, home.Root, 1.8, Wave.Triangle, 0.2f);
        }
        LastChord(tune, at + 8, home);
    }

    /// <summary>The first line and the last cadence, its pickup on the show's final beat.</summary>
    private static void AuldLangSyne(Tune tune, double at)
    {
        var melody = new (double Beat, int Midi, double Beats)[]
        {
            (-1, 72, 1),
            (0, 77, 1.5), (1.5, 77, 0.5), (2, 77, 1), (3, 81, 1),
            (4, 79, 1.5), (5.5, 77, 0.5), (6, 79, 1), (7, 81, 1),
            (8, 77, 1.5), (9.5, 74, 0.5), (10, 74, 1), (11, 72, 1),
        };
        foreach (var (beat, midi, beats) in melody)
        {
            tune.Note(at + beat, midi, beats * 0.96, Wave.Pulse25, 0.15f, 0.5, 0.008);
            if (beat >= 0) tune.Note(at + beat, midi - 12, beats * 0.96, Wave.Square, 0.05f, 0.5);
        }
        tune.Add(at, Crash);
        foreach (var (beat, chord) in new[] { (0, new Chord(41)), (4, new Chord(36)), (8, new Chord(34)), (10, new Chord(36)) })
        {
            tune.Note(at + beat, chord.Root, 1.9, Wave.Triangle, 0.2f);
            if (beat < 8) tune.Note(at + beat + 2, chord.Root + 7, 1.9, Wave.Triangle, 0.2f);
            Strum(tune, at + beat, chord, beat < 8 ? 4 : 2, 0.045f);
        }
        for (var i = 0; i < 12; i++) tune.Add(at + i, i % 2 == 0 ? Kick : Snare, 0.7f);
        tune.Note(at + 12, 77, 3, Wave.Pulse25, 0.15f, 0.9, 0.008);
        LastChord(tune, at + 12, new Chord(41));
    }

    private static void LastChord(Tune tune, double at, Chord chord)
    {
        tune.Add(at, Crash, 1.2f);
        tune.Add(at, Kick);
        tune.Note(at, chord.Root, 3, Wave.Triangle, 0.22f);
        Strum(tune, at, chord, 3, 0.07f);
    }

    private static void Strum(Tune tune, double beat, Chord chord, double beats, float volume)
    {
        foreach (var t in chord.Tones) tune.Note(beat, Near(t, 60), beats, Wave.Pulse25, volume);
    }

    /// <summary>The same note name in the octave starting at <paramref name="low"/>.</summary>
    private static int Near(int midi, int low) => low + ((midi - low) % 12 + 12) % 12;

    private static int StepUp(int midi, int key)
    {
        do midi++;
        while (!new[] { 0, 2, 4, 5, 7, 9, 11 }.Contains(((midi - key) % 12 + 12) % 12));
        return midi;
    }
}
