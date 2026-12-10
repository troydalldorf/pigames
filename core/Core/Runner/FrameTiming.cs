using System.Diagnostics;

namespace Core.Runner;

/// <summary>
/// Measures where each frame's time goes (controller input, game update, drawing, showing the
/// frame, the runner's own checks) and logs the averages every 10 seconds. Only measures; it
/// doesn't change how long anything takes.
/// </summary>
internal sealed class FrameTiming
{
    public const int Input = 0, Update = 1, Draw = 2, Show = 3, Transitions = 4;
    private static readonly string[] Names = { "input", "update", "draw", "show", "checks" };
    private const long ReportEveryMs = 10_000;

    private readonly string game;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly double[] totals = new double[Names.Length];
    private double frameStart, lastMark, longest;
    private long reportedAt;
    private int frames;

    public FrameTiming(string game)
    {
        this.game = game;
    }

    private double Now => clock.Elapsed.TotalMilliseconds;

    public void Begin() => frameStart = lastMark = Now;

    public void Mark(int part)
    {
        var now = Now;
        totals[part] += now - lastMark;
        lastMark = now;
    }

    public void End()
    {
        frames++;
        longest = Math.Max(longest, Now - frameStart);
        if (clock.ElapsedMilliseconds - reportedAt < ReportEveryMs) return;

        var elapsed = clock.ElapsedMilliseconds - reportedAt;
        var parts = string.Join(", ", Names.Select((n, i) => $"{n} {totals[i] / frames:0.0}"));
        Console.WriteLine($"Frames in {game}: {frames * 1000.0 / elapsed:0.0}/s, {elapsed / (double)frames:0.0} ms each " +
                          $"(longest {longest:0}); ms per frame: {parts}");
        Array.Clear(totals);
        frames = 0;
        longest = 0;
        reportedAt = clock.ElapsedMilliseconds;
    }
}
