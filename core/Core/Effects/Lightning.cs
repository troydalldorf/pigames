using System.Drawing;
using Core.Display;

namespace Core.Effects;

/// <summary>
/// A jagged electric bolt through two or more points: a strike from the sky, a zap between two
/// posts, or chain lightning hopping between targets. It has a white core and a coloured glow, and
/// it forks a few times. A strike flashes, flickers, re-strikes on a new path, then fades over
/// <see cref="Life"/> steps. With <see cref="Sustain"/> it instead crackles on until <see cref="Stop"/>:
/// a held beam, an electric fence. Its path changes in <see cref="Update"/>, so call that once per
/// game step and <see cref="Draw"/> once per frame. <see cref="Hits"/> tells the game what it touched.
/// For a big strike, pair it with <see cref="ScreenFlash"/> (a frame or two of dim blue) and
/// <see cref="ScreenShake"/>.
/// </summary>
public class Lightning : IGameElement
{
    // Brightness for the first steps of a strike: flash, flicker out, re-strike, then the fade.
    private static readonly float[] StrikeFlicker = { 1f, 1f, 0.3f, 1f, 0.9f };
    private const int RestrikeStep = 3;

    private readonly PointF[] waypoints;
    private readonly Random random;
    private readonly List<(int X, int Y)> core = new();
    private readonly List<(int X, int Y)> forks = new();
    private readonly HashSet<(int X, int Y)> coreSet = new();
    private int age;
    private bool stopped;
    private float flicker = 1f;

    /// <summary>A bolt from (x0, y0) to (x1, y1).</summary>
    public Lightning(float x0, float y0, float x1, float y1, int? seed = null)
        : this(new[] { new PointF(x0, y0), new PointF(x1, y1) }, seed)
    {
    }

    /// <summary>A bolt that runs through each point in turn: chain lightning.</summary>
    public Lightning(IReadOnlyList<PointF> points, int? seed = null)
    {
        if (points.Count < 2) throw new ArgumentException("Lightning needs at least two points.", nameof(points));
        waypoints = points.ToArray();
        random = seed is { } s ? new Random(s) : new Random();
        Generate();
    }

    /// <summary>
    /// A strike from the top of the screen down to (x, y). It starts a little to one side, so it
    /// slants the way real lightning does.
    /// </summary>
    public static Lightning FromSky(float x, float y, int? seed = null)
    {
        var r = seed is { } s ? new Random(s) : new Random();
        var startX = x + r.Next(-12, 13);
        return new Lightning(startX, 0, x, y, seed);
    }

    /// <summary>The hot centre of the bolt.</summary>
    public Color CoreColor { get; set; } = Color.White;

    /// <summary>The halo around the core and the colour of the forks.</summary>
    public Color GlowColor { get; set; } = Color.FromArgb(90, 130, 255);

    /// <summary>Only draw inside this rectangle (a board, a panel); null draws anywhere on screen.</summary>
    public Rectangle? Clip { get; set; }

    /// <summary>Draw the halo beside the core. Turn off for thin bolts in busy scenes.</summary>
    public bool Glow { get; set; } = true;

    /// <summary>Steps a strike lasts, flicker and fade included.</summary>
    public int Life { get; set; } = 12;

    /// <summary>Crackle on, re-drawing the path every few steps, until <see cref="Stop"/>.</summary>
    public bool Sustain { get; set; }

    /// <summary>Steps between new paths while sustained.</summary>
    public int CrackleEvery { get; set; } = 2;

    /// <summary>How far the path strays sideways, as a share of each segment's length.</summary>
    public float Roughness { get; set; } = 0.22f;

    /// <summary>How many side forks to grow each time the path is drawn.</summary>
    public int Forks { get; set; } = 3;

    /// <summary>True until the strike has faded out, or until a sustained bolt is stopped.</summary>
    public bool Active => Sustain ? !stopped : !stopped && age < Life;

    /// <summary>0 (off) to 1 (full strength) this step.</summary>
    public float Brightness
    {
        get
        {
            if (!Active) return 0f;
            if (Sustain) return flicker;
            if (age < StrikeFlicker.Length) return StrikeFlicker[age];
            var fadeSteps = Math.Max(1, Life - StrikeFlicker.Length);
            return 0.85f * (1f - (float)(age - StrikeFlicker.Length + 1) / (fadeSteps + 1));
        }
    }

    /// <summary>Where the bolt ends: the last point it was given.</summary>
    public PointF End => waypoints[^1];

    /// <summary>Ends the bolt now.</summary>
    public void Stop() => stopped = true;

    /// <summary>
    /// True if (x, y) is within <paramref name="reach"/> pixels of the bolt's core while it is
    /// active. Forks are for show and don't count.
    /// </summary>
    public bool Hits(float x, float y, float reach = 1.5f)
    {
        if (!Active) return false;
        var r2 = reach * reach;
        foreach (var (px, py) in core)
        {
            var dx = px - x;
            var dy = py - y;
            if (dx * dx + dy * dy <= r2) return true;
        }
        return false;
    }

    public void Update()
    {
        if (!Active) return;
        age++;
        if (Sustain)
        {
            if (age % Math.Max(1, CrackleEvery) == 0)
            {
                Generate();
                // Mostly bright, with the odd dip, so it buzzes rather than pulses.
                flicker = random.Next(5) == 0 ? 0.45f : 0.8f + 0.2f * (float)random.NextDouble();
            }
        }
        else if (age == RestrikeStep)
        {
            Generate();
        }
    }

    public void Draw(IDisplay display)
    {
        var b = Brightness;
        if (b <= 0f) return;

        // Forks fade faster than the main channel and never show white.
        var forkColor = ColorFx.Dim(GlowColor, b * b);
        foreach (var (x, y) in forks) Plot(display, x, y, forkColor);

        if (Glow)
        {
            var haloColor = ColorFx.Dim(GlowColor, 0.6f * b);
            foreach (var (x, y) in core)
            {
                PlotHalo(display, x + 1, y, haloColor);
                PlotHalo(display, x - 1, y, haloColor);
                PlotHalo(display, x, y + 1, haloColor);
                PlotHalo(display, x, y - 1, haloColor);
            }
        }

        // White when fresh, cooling to the glow colour as it fades.
        var coreColor = ColorFx.Dim(Lerp(GlowColor, CoreColor, b), Math.Max(b, 0.2f));
        foreach (var (x, y) in core) Plot(display, x, y, coreColor);
    }

    private void PlotHalo(IDisplay display, int x, int y, Color color)
    {
        if (!coreSet.Contains((x, y))) Plot(display, x, y, color);
    }

    private void Plot(IDisplay display, int x, int y, Color color)
    {
        if (x < 0 || y < 0 || x >= display.Width || y >= display.Height) return;
        if (Clip is { } c && !c.Contains(x, y)) return;
        display.SetPixel(x, y, color);
    }

    private static Color Lerp(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }

    // Builds a new jagged path through the waypoints, and new forks off it.
    private void Generate()
    {
        var path = new List<PointF> { waypoints[0] };
        for (var i = 1; i < waypoints.Length; i++)
        {
            var a = waypoints[i - 1];
            var b = waypoints[i];
            Displace(a, b, Distance(a, b) * Roughness, path);
        }

        core.Clear();
        coreSet.Clear();
        Rasterize(path, core);
        foreach (var p in core) coreSet.Add(p);

        forks.Clear();
        if (path.Count < 4) return;
        for (var f = 0; f < Forks; f++)
        {
            // Grow from somewhere in the middle of the bolt, angled off the way it was heading.
            var at = random.Next(path.Count / 5, path.Count * 4 / 5);
            var from = path[at];
            var ahead = path[Math.Min(path.Count - 1, at + 2)];
            var heading = MathF.Atan2(ahead.Y - from.Y, ahead.X - from.X);
            var turn = (0.4f + 0.5f * (float)random.NextDouble()) * (random.Next(2) == 0 ? -1 : 1);
            var length = (6f + 10f * (float)random.NextDouble()) * MathF.Min(1f, path.Count / 12f);
            var to = new PointF(from.X + MathF.Cos(heading + turn) * length, from.Y + MathF.Sin(heading + turn) * length);
            var fork = new List<PointF> { from };
            Displace(from, to, length * Roughness * 1.4f, fork);
            Rasterize(fork, forks);
        }
    }

    // Midpoint displacement: split the segment, push the middle sideways, and repeat with half the push.
    private void Displace(PointF a, PointF b, float offset, List<PointF> into)
    {
        var length = Distance(a, b);
        if (length < 3f)
        {
            into.Add(b);
            return;
        }
        var nx = -(b.Y - a.Y) / length;
        var ny = (b.X - a.X) / length;
        var push = ((float)random.NextDouble() * 2f - 1f) * offset;
        var mid = new PointF((a.X + b.X) / 2f + nx * push, (a.Y + b.Y) / 2f + ny * push);
        Displace(a, mid, offset / 2f, into);
        Displace(mid, b, offset / 2f, into);
    }

    private static float Distance(PointF a, PointF b) => MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

    // Joins the points with one-pixel lines (Bresenham), skipping repeats.
    private static void Rasterize(List<PointF> path, List<(int X, int Y)> into)
    {
        for (var i = 1; i < path.Count; i++)
        {
            int x0 = (int)MathF.Round(path[i - 1].X), y0 = (int)MathF.Round(path[i - 1].Y);
            int x1 = (int)MathF.Round(path[i].X), y1 = (int)MathF.Round(path[i].Y);
            int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
            var err = dx + dy;
            while (true)
            {
                if (into.Count == 0 || into[^1] != (x0, y0)) into.Add((x0, y0));
                if (x0 == x1 && y0 == y1) break;
                var e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }
    }
}
