using Core.Effects;

namespace Skyburst.Bits;

/// <summary>Which control fires a rocket: the three coloured buttons, or a flick of the stick up.</summary>
public enum Lane { Red = 0, Green = 1, Blue = 2, Up = 3 }

/// <summary>The parts of a show, each with its own rhythms.</summary>
public enum Section { Opening, Verse, Build, Chorus, Finale }

public enum Grade { None, Perfect, Good, Ok, Miss }

/// <summary>
/// One rocket in a show: launched <see cref="Chart.FlightMs"/> before its time, it reaches its burst
/// point (X as a fraction of the sky's width, Y in pixels from the top) exactly at <see cref="TimeMs"/>.
/// A hold note keeps going until <see cref="EndMs"/>.
/// </summary>
public class Note
{
    public double TimeMs, EndMs;
    public Lane Lane;
    public FireworkShell Shell;
    public float X, Y;
    /// <summary>Its lead note in the show's music, in Hz.</summary>
    public double Pitch;
    public bool Hold => EndMs > TimeMs;

    // Play state.
    public Grade Grade;
    public bool Holding, HoldDone;
    public double LastHoldTickMs;
    public bool Judged => Grade != Grade.None;
}

/// <summary>A show: its name, tempo and how hard it gets. Rockets, lights and music all key off the beat.</summary>
public record ShowSpec(string Name, int Bpm, int Bars, int Level);

/// <summary>
/// Builds a show's rockets from a seed. Bars come in sections (opening, verse, build, chorus, finale),
/// each with its own rhythms, written on an eighth-note grid. Lanes walk mostly to a neighbour so runs
/// feel like phrases, chords pair two buttons, hold notes take a lane for two to four beats, and
/// stick-up bangs land alone on strong beats.
/// </summary>
public class Chart
{
    public static readonly ShowSpec[] Shows =
    {
        new("HARBOUR", 96, 24, 0),
        new("CARNIVAL", 112, 28, 1),
        new("NEW YEAR", 126, 32, 2),
    };

    /// <summary>Beats of visible count-in before the first rocket's moment.</summary>
    public const int CountInBeats = 8;

    public Chart(ShowSpec spec, int seed)
    {
        Spec = spec;
        BeatMs = 60000.0 / spec.Bpm;
        // Rockets are in the air for two beats, a touch less as the tempo climbs.
        FlightMs = Math.Clamp(BeatMs * 2, 850, 1250);
        StartMs = CountInBeats * BeatMs;
        Build(new Random(seed));
        EndMs = StartMs + spec.Bars * 4 * BeatMs;
    }

    public ShowSpec Spec { get; }
    public double BeatMs { get; }
    public double FlightMs { get; }
    /// <summary>Show time of bar 1, beat 1.</summary>
    public double StartMs { get; }
    /// <summary>Show time of the end of the last bar.</summary>
    public double EndMs { get; }
    public List<Note> Notes { get; } = new();

    /// <summary>Beat number at a show time; negative during the count-in.</summary>
    public double BeatAt(double ms) => (ms - StartMs) / BeatMs;

    private static readonly string[] Opening = { "x...x...", "x...x...", "x.x.x...", "x...x.x." };
    private static readonly string[] Verse = { "x.x.x.x.", "x.x.x...", "x...x.x.", "x.x...x." };
    private static readonly string[] VerseHard = { "x.x.x.xx", "x.xx.x.x", "xx.x.x..", "x.x.xx.." };
    private static readonly string[] Rising = { "x.x.x.x.", "xxx.xxx.", "x.xxx.xx", "xxxxx.x." };
    private static readonly string[] BuildHard = { "xxxxxxxx", "x.xxxxxx", "xxx.xxxx" };
    private static readonly string[] Chorus = { "C.x.C.x.", "H.......", "C...x.x.", "U.x.x.x.", "x.x.H..." };
    private static readonly string[] ChorusHard = { "C.xxC.x.", "H...x.x.", "C.x.Cxx.", "U.xxx.x.", "x.xxH..." };
    private static readonly string[] Finale = { "C.C.C.C.", "U.x.U.x.", "xxxxC.C.", "C.xxC.xx", "H...C.C." };

    /// <summary>Which part of the show a bar is in; the music follows it too.</summary>
    public Section SectionOf(int bar)
    {
        var bars = Spec.Bars;
        if (bar < 2) return Section.Opening;
        if (bar >= bars - 2) return Section.Finale;
        // The middle cycles verse, build, chorus in eight-bar phrases.
        var phrase = (bar - 2) % 8;
        return phrase < 3 ? Section.Verse : phrase < 5 ? Section.Build : Section.Chorus;
    }

    private void Build(Random random)
    {
        var level = Spec.Level;
        var lane = random.Next(3);
        var laneFree = new double[4];
        var shells = new[] { FireworkShell.Peony, FireworkShell.Chrysanthemum, FireworkShell.Ring, FireworkShell.Crossette, FireworkShell.Palm, FireworkShell.Strobe, FireworkShell.Pistil };
        var shellsUsable = Math.Min(shells.Length, 4 + level);

        for (var bar = 0; bar < Spec.Bars; bar++)
        {
            var section = SectionOf(bar);
            var pool = section switch
            {
                Section.Opening => Opening,
                Section.Verse => level >= 1 && random.Next(3) > 0 ? VerseHard : Verse,
                Section.Build => level >= 2 && random.Next(2) == 0 ? BuildHard : Rising,
                Section.Chorus => level >= 1 ? ChorusHard : Chorus,
                _ => Finale,
            };
            var pattern = pool[random.Next(pool.Length)];
            // The very first bar is always the gentlest.
            if (bar == 0) pattern = "x...x...";
            // Level 0 never gets eighth-note runs.
            if (level == 0) pattern = string.Concat(pattern.Select((c, i) => i % 2 == 1 && c == 'x' ? '.' : c));

            for (var step = 0; step < 8; step++)
            {
                var c = pattern[step];
                if (c == '.') continue;
                var time = StartMs + (bar * 4 + step / 2.0) * BeatMs;

                if (c == 'U')
                {
                    if (laneFree.Take(3).Any(f => f > time)) c = 'x';
                    else
                    {
                        Add(time, Lane.Up, FireworkShell.Salute, random, 0);
                        continue;
                    }
                }

                if (c == 'H')
                {
                    var holdLane = PickLane(random, ref lane, laneFree, time);
                    if (holdLane < 0) continue;
                    var beats = 2 + random.Next(level >= 1 ? 3 : 2);
                    var end = Math.Min(time + beats * BeatMs, StartMs + (Spec.Bars * 4 - 1) * BeatMs);
                    var n = Add(time, (Lane)holdLane, FireworkShell.Willow, random, end - time);
                    laneFree[holdLane] = n.EndMs + BeatMs / 2;
                    continue;
                }

                var first = PickLane(random, ref lane, laneFree, time);
                if (first < 0) continue;
                var kind = shells[random.Next(shellsUsable)];
                Add(time, (Lane)first, kind, random, 0);
                laneFree[first] = time + BeatMs * 0.49;
                if (c != 'C') continue;
                // A chord: a second button at once, with a different shell.
                var second = Enumerable.Range(0, 3).Where(l => l != first && laneFree[l] <= time).OrderBy(_ => random.Next()).FirstOrDefault(-1);
                if (second < 0) continue;
                Add(time, (Lane)second, shells[random.Next(shellsUsable)], random, 0);
                laneFree[second] = time + BeatMs * 0.49;
            }
        }
        Notes.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
    }


    /// <summary>Steps the lane walk: mostly to a neighbour, sometimes the same button again, avoiding busy lanes.</summary>
    private static int PickLane(Random random, ref int lane, double[] laneFree, double time)
    {
        var roll = random.Next(10);
        var next = roll < 6 ? lane + (random.Next(2) == 0 ? -1 : 1) : roll < 8 ? lane : random.Next(3);
        next = (next + 3) % 3;
        for (var i = 0; i < 3; i++)
        {
            var l = (next + i) % 3;
            if (laneFree[l] <= time)
            {
                lane = l;
                return l;
            }
        }
        return -1;
    }

    private Note Add(double time, Lane lane, FireworkShell shell, Random random, double holdMs)
    {
        // Burst points sit above each lane's mortar, spread a little, higher for bigger shells.
        var centre = lane switch { Lane.Red => 0.2f, Lane.Green => 0.5f, Lane.Blue => 0.8f, _ => 0.5f };
        var x = Math.Clamp(centre + ((float)random.NextDouble() - 0.5f) * 0.2f, 0.15f, 0.85f);
        var y = lane == Lane.Up ? 10 + random.Next(6) : shell == FireworkShell.Willow ? 13 + random.Next(6) : 14 + random.Next(12);
        var note = new Note { TimeMs = time, EndMs = time + holdMs, Lane = lane, Shell = shell, X = x, Y = y };
        Notes.Add(note);
        return note;
    }
}
