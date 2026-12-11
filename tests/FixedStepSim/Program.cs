using Core.Runner;

// Checks the pacing of fixed-step games: they get their step rate whatever the frame rate, frames
// with nothing due run no step, stalls catch up only a little, and a pause isn't caught up after.
var failed = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failed++;
}

int Run(double rate, Func<int, double> frameSeconds, double seconds)
{
    var s = new FixedStep(rate);
    var steps = 0;
    var t = 0.0;
    for (var f = 0; t < seconds; f++)
    {
        var dt = frameSeconds(f);
        t += dt;
        steps += s.Due(dt);
    }
    return steps;
}

// The cabinet's frame rates: ~22/s with background polling, and the old ~12/s and ~19/s.
foreach (var rate in new[] { 12.0, 12.5, 18.8, 20.8 })
foreach (var fps in new[] { 12.0, 19.0, 22.0, 30.0, 60.0 })
{
    var n = Run(rate, _ => 1 / fps, 60);
    Check(Math.Abs(n - rate * 60) <= 1, $"{rate}/s at {fps} frames/s: {n} steps in a minute (want {rate * 60:0})");
}

// Uneven frames (the panel's swap wait varies 30–80 ms) still average out.
var random = new Random(7);
var uneven = Run(12.1, _ => 0.03 + random.NextDouble() * 0.05, 60);
Check(Math.Abs(uneven - 12.1 * 60) <= 1, $"uneven frames still give 12.1/s ({uneven} in a minute)");

// Faster frames than steps: some frames run no step, none runs two.
var s2 = new FixedStep(12);
var counts = Enumerable.Range(0, 300).Select(_ => s2.Due(1 / 30.0)).ToList();
Check(counts.Max() == 1 && counts.Count(c => c == 0) > 100, $"at 30 frames/s a 12/s game steps at most once a frame ({counts.Count(c => c == 0)} frames with none)");

// A stall catches up at most four steps, and a pause isn't caught up.
var s3 = new FixedStep(20);
Check(s3.Due(2.0) == FixedStep.MaxCatchUp, "a 2 s stall catches up only four steps");
s3.Reset();
Check(s3.Due(0.01) == 0, "after a pause nothing is owed");

Console.WriteLine(failed == 0 ? "All fixed-step checks passed." : $"{failed} fixed-step check(s) FAILED.");
return failed == 0 ? 0 : 1;
