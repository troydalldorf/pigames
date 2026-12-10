using System.Drawing;
using Core.Display;

namespace Core.Effects;

/// <summary>
/// Lightning that bursts outward from one point: several jagged, branching bolts with white cores
/// and a blue glow, radiating from (X, Y). Nothing is drawn at the centre itself; the bolts meet there.
/// Sustained, each bolt strikes, flickers, goes dark now and then and re-strikes at a fresh angle,
/// so it crackles without ever settling. <see cref="Burst"/> instead flashes every bolt at once,
/// flickers, re-strikes and fades over <see cref="Life"/> steps, like a single discharge.
/// <see cref="Touch"/> pulls one bolt onto a point (an enemy, a brick) and holds it there;
/// <see cref="Hits"/> says what a bolt is touching. Call <see cref="Update"/> once per game step and
/// <see cref="Draw"/> once per frame.
/// </summary>
public class RadialLightning : IGameElement
{
    // Burst brightness for its first steps: flash, flicker out, re-strike, then the fade.
    private static readonly float[] StrikeFlicker = { 1f, 1f, 0.3f, 1f, 0.9f };
    private const int RestrikeStep = 3;

    private readonly Random random;
    private readonly List<Bolt> bolts = new();
    private readonly HashSet<(int X, int Y)> lit = new();
    private float spin;
    private int age;
    private bool stopped;
    private PointF? touch;

    private sealed class Bolt
    {
        public int Slot;
        public int Dark;
        public float Bright = 1f;
        public bool Touching;
        public readonly List<(int X, int Y, float T)> Core = new();
        public readonly List<(int X, int Y)> Forks = new();
    }

    /// <summary>Lightning crackling out from (x, y), up to <paramref name="radius"/> pixels long.</summary>
    public RadialLightning(float x, float y, float radius = 20f, int bolts = 6, int? seed = null)
    {
        X = x;
        Y = y;
        Radius = radius;
        random = seed is { } s ? new Random(s) : new Random();
        spin = (float)(random.NextDouble() * Math.PI * 2);
        for (var i = 0; i < Math.Max(1, bolts); i++)
        {
            var bolt = new Bolt { Slot = i };
            this.bolts.Add(bolt);
            Strike(bolt);
        }
    }

    /// <summary>A single discharge from (x, y): every bolt flashes, flickers, re-strikes and fades.</summary>
    public static RadialLightning Burst(float x, float y, float radius = 24f, int bolts = 8, int? seed = null) =>
        new(x, y, radius, bolts, seed) { Sustain = false };

    /// <summary>Where the bolts come from. Move it to carry the lightning around.</summary>
    public float X { get; set; }

    /// <summary>Where the bolts come from. Move it to carry the lightning around.</summary>
    public float Y { get; set; }

    /// <summary>The longest a bolt reaches; most fall a little short.</summary>
    public float Radius { get; set; }

    /// <summary>The hot centre of each bolt.</summary>
    public Color CoreColor { get; set; } = Color.White;

    /// <summary>The halo round the bolts, the forks, and the colour a bolt cools to at its tip.</summary>
    public Color GlowColor { get; set; } = Color.FromArgb(60, 110, 255);

    /// <summary>Draw the halo beside each bolt's core. Turn off for thin bolts in busy scenes.</summary>
    public bool Glow { get; set; } = true;

    /// <summary>Only draw inside this rectangle (a board, a panel); null draws anywhere on screen.</summary>
    public Rectangle? Clip { get; set; }

    /// <summary>Crackle on until <see cref="Stop"/>; false makes it a one-off <see cref="Burst"/>.</summary>
    public bool Sustain { get; set; } = true;

    /// <summary>Steps a burst lasts, flicker and fade included.</summary>
    public int Life { get; set; } = 14;

    /// <summary>How far the bolts stray sideways, as a share of their length.</summary>
    public float Roughness { get; set; } = 0.3f;

    /// <summary>Forks grown off each bolt each time it strikes.</summary>
    public int Forks { get; set; } = 2;

    /// <summary>True until a burst has faded, or until a sustained one is stopped.</summary>
    public bool Active => !stopped && (Sustain || age < Life);

    /// <summary>0 (off) to 1 (full strength) this step, before each bolt's own flicker.</summary>
    public float Brightness
    {
        get
        {
            if (!Active) return 0f;
            if (Sustain) return 1f;
            if (age < StrikeFlicker.Length) return StrikeFlicker[age];
            var fadeSteps = Math.Max(1, Life - StrikeFlicker.Length);
            return 0.85f * (1f - (float)(age - StrikeFlicker.Length + 1) / (fadeSteps + 1));
        }
    }

    /// <summary>
    /// Pulls the nearest bolt onto (x, y), even beyond <see cref="Radius"/>, and keeps it there,
    /// crackling, until <see cref="Release"/>. Call again as the point moves.
    /// </summary>
    public void Touch(float x, float y)
    {
        touch = new PointF(x, y);
        var toward = MathF.Atan2(y - Y, x - X);
        var nearest = bolts.MinBy(b => MathF.Abs(Wrap(SlotAngle(b.Slot) - toward)))!;
        foreach (var b in bolts) b.Touching = b == nearest;
        nearest.Dark = 0;
        Strike(nearest);
    }

    /// <summary>Lets go of the touched point.</summary>
    public void Release()
    {
        touch = null;
        foreach (var b in bolts)
            if (b.Touching)
            {
                b.Touching = false;
                Strike(b);
            }
    }

    /// <summary>Ends it now.</summary>
    public void Stop() => stopped = true;

    /// <summary>True if (x, y) is within <paramref name="reach"/> pixels of a lit bolt's core.</summary>
    public bool Hits(float x, float y, float reach = 1.5f)
    {
        if (Brightness <= 0f) return false;
        var r2 = reach * reach;
        foreach (var b in bolts)
        {
            if (b.Dark > 0) continue;
            foreach (var (px, py, _) in b.Core)
            {
                var dx = px - x;
                var dy = py - y;
                if (dx * dx + dy * dy <= r2) return true;
            }
        }
        return false;
    }

    public void Update()
    {
        if (!Active) return;
        age++;
        spin += (float)(random.NextDouble() - 0.5) * 0.3f;
        if (!Sustain)
        {
            if (age == RestrikeStep)
                foreach (var b in bolts) Strike(b);
            return;
        }
        foreach (var b in bolts)
        {
            if (b.Touching)
            {
                // A held bolt never goes dark; it just re-jags every step.
                Strike(b);
                b.Bright = random.Next(6) == 0 ? 0.6f : 1f;
                continue;
            }
            if (b.Dark > 0)
            {
                if (--b.Dark == 0) Strike(b);
                continue;
            }
            var roll = random.Next(10);
            if (roll < 1) b.Dark = 1 + random.Next(3);                // flicker out
            else if (roll < 5) Strike(b);                            // re-strike somewhere new
            b.Bright = random.Next(5) == 0 ? 0.45f : 0.75f + 0.25f * (float)random.NextDouble();
        }
    }

    public void Draw(IDisplay display)
    {
        var b = Brightness;
        if (b <= 0f) return;
        lit.Clear();

        foreach (var bolt in bolts)
        {
            if (bolt.Dark > 0) continue;
            var s = b * bolt.Bright;
            // Forks fade faster than the main channel and never show white.
            var forkColor = ColorFx.Dim(GlowColor, s * s * 0.9f);
            foreach (var (x, y) in bolt.Forks) Plot(display, x, y, forkColor, soft: true);
        }

        if (Glow)
            foreach (var bolt in bolts)
            {
                if (bolt.Dark > 0) continue;
                var s = b * bolt.Bright;
                foreach (var (x, y, t) in bolt.Core)
                {
                    if (t > 0.8f && !bolt.Touching) continue;
                    var halo = ColorFx.Dim(GlowColor, s * 0.55f * (1f - 0.5f * t));
                    Plot(display, x + 1, y, halo, soft: true);
                    Plot(display, x - 1, y, halo, soft: true);
                    Plot(display, x, y + 1, halo, soft: true);
                    Plot(display, x, y - 1, halo, soft: true);
                }
            }

        foreach (var bolt in bolts)
        {
            if (bolt.Dark > 0) continue;
            var s = b * bolt.Bright;
            foreach (var (x, y, t) in bolt.Core)
            {
                // White at the root and while fresh, cooling to blue towards the tip and as it fades.
                var cool = Math.Clamp(t * 0.8f + (1f - s) * 0.6f, 0f, 1f);
                var color = Lerp(CoreColor, Lerp(CoreColor, GlowColor, 0.65f), cool);
                Plot(display, x, y, ColorFx.Dim(color, Math.Max(0.2f, s * (1f - 0.3f * t))), soft: false);
            }
        }
    }

    // Each bolt keeps a slot round the circle so they stay spread out, and strikes somewhere in it.
    private float SlotAngle(int slot) => spin + slot * MathF.PI * 2 / bolts.Count;

    private void Strike(Bolt bolt)
    {
        var start = new PointF(X, Y);
        PointF end;
        if (bolt.Touching && touch is { } p) end = p;
        else
        {
            var half = MathF.PI / bolts.Count;
            var angle = SlotAngle(bolt.Slot) + ((float)random.NextDouble() * 2 - 1) * half * 0.9f;
            var length = Radius * (0.55f + 0.45f * (float)random.NextDouble());
            end = new PointF(X + MathF.Cos(angle) * length, Y + MathF.Sin(angle) * length);
        }
        var span = Distance(start, end);
        var path = new List<PointF> { start };
        Displace(start, end, span * Roughness * (bolt.Touching ? 0.7f : 1f), path);

        var cells = new List<(int X, int Y)>();
        Rasterize(path, cells);
        bolt.Core.Clear();
        foreach (var (x, y) in cells)
            bolt.Core.Add((x, y, Math.Clamp(Distance(start, new PointF(x, y)) / Math.Max(1f, span), 0f, 1f)));

        bolt.Forks.Clear();
        if (path.Count >= 4)
            for (var f = 0; f < Forks; f++) Branch(path, span, depth: 0, bolt.Forks);
        if (!bolt.Touching)
        {
            var r2 = Radius * Radius + 1f;
            bolt.Forks.RemoveAll(c => (c.X - X) * (c.X - X) + (c.Y - Y) * (c.Y - Y) > r2);
        }
    }

    // A fork off the outer part of a path, angled away from the way it was heading; big ones fork again.
    private void Branch(List<PointF> path, float span, int depth, List<(int X, int Y)> into)
    {
        var at = random.Next(path.Count / 4, Math.Max(path.Count / 4 + 1, path.Count * 9 / 10));
        var from = path[at];
        var ahead = path[Math.Min(path.Count - 1, at + 2)];
        var heading = MathF.Atan2(ahead.Y - from.Y, ahead.X - from.X);
        var turn = (0.35f + 0.5f * (float)random.NextDouble()) * (random.Next(2) == 0 ? -1 : 1);
        var length = span * (0.25f + 0.3f * (float)random.NextDouble()) * (depth == 0 ? 1f : 0.6f);
        if (length < 2.5f) return;
        var to = new PointF(from.X + MathF.Cos(heading + turn) * length, from.Y + MathF.Sin(heading + turn) * length);
        var fork = new List<PointF> { from };
        Displace(from, to, length * Roughness * 1.3f, fork);
        Rasterize(fork, into);
        if (depth == 0 && length > 6f && random.Next(2) == 0) Branch(fork, length, depth + 1, into);
    }

    // Halo and forks never cover a bolt's core drawn this frame.
    private void Plot(IDisplay display, int x, int y, Color color, bool soft)
    {
        if (soft && lit.Contains((x, y))) return;
        if (!soft) lit.Add((x, y));
        if (x < 0 || y < 0 || x >= display.Width || y >= display.Height) return;
        if (Clip is { } c && !c.Contains(x, y)) return;
        display.SetPixel(x, y, color);
    }

    private static float Wrap(float a)
    {
        while (a > MathF.PI) a -= MathF.PI * 2;
        while (a < -MathF.PI) a += MathF.PI * 2;
        return a;
    }

    private static Color Lerp(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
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
