using System.Drawing;
using Core.Display;

namespace Core.Effects;

/// <summary>
/// A plasma globe: a white-hot orb with blue filaments crackling out from it to the edge of the
/// glass. The filaments wander slowly round the orb and push each other apart, the way they do in
/// a real plasma ball, while their paths re-jag every few steps. <see cref="Touch"/> a point and
/// the nearest filament locks onto it, thick and bright, like a hand on the glass; <see cref="Hits"/>
/// says what a filament is touching. It crackles on until <see cref="Stop"/>, or, with
/// <see cref="Burst"/>, it flares out, holds and fades over <see cref="Life"/> steps: a charge going
/// off. Call <see cref="Update"/> once per game step and <see cref="Draw"/> once per frame.
/// </summary>
public class PlasmaBall : IGameElement
{
    private const int GrowSteps = 3;

    private readonly Random random;
    private readonly List<Tendril> tendrils = new();
    private readonly HashSet<(int X, int Y)> lit = new();
    private int age;
    private bool stopped;
    private PointF? touch;

    private sealed class Tendril
    {
        public float Angle;
        public float Spin;
        public float Reach = 1f;
        public float Flicker = 1f;
        public bool Touching;
        public readonly List<(int X, int Y, float T)> Pixels = new();
        public readonly List<(int X, int Y)> Forks = new();
        public (int X, int Y) Tip;
    }

    /// <summary>A plasma ball centred on (x, y), with filaments reaching <paramref name="radius"/> pixels out.</summary>
    public PlasmaBall(float x, float y, float radius = 14f, int filaments = 6, int? seed = null)
    {
        X = x;
        Y = y;
        Radius = radius;
        OrbRadius = Math.Clamp((int)MathF.Round(radius / 6f), 1, 4);
        random = seed is { } s ? new Random(s) : new Random();
        var offset = (float)(random.NextDouble() * Math.PI * 2);
        for (var i = 0; i < Math.Max(1, filaments); i++)
            tendrils.Add(new Tendril
            {
                Angle = offset + i * MathF.PI * 2 / filaments + (float)(random.NextDouble() - 0.5) * 0.5f,
                Spin = (float)(random.NextDouble() - 0.5) * 0.1f,
            });
        Generate();
    }

    /// <summary>A burst that flares out from (x, y), holds, then fades over <see cref="Life"/> steps.</summary>
    public static PlasmaBall Burst(float x, float y, float radius = 16f, int filaments = 8, int? seed = null) =>
        new(x, y, radius, filaments, seed) { Sustain = false };

    /// <summary>The centre of the orb. Move it to carry the ball around.</summary>
    public float X { get; set; }

    /// <summary>The centre of the orb. Move it to carry the ball around.</summary>
    public float Y { get; set; }

    /// <summary>How far the filaments reach: the inside of the glass.</summary>
    public float Radius { get; set; }

    /// <summary>Radius of the glowing orb in the middle; set from the ball's radius to begin with.</summary>
    public int OrbRadius { get; set; }

    /// <summary>The white-hot centre of the orb and the roots of the filaments.</summary>
    public Color CoreColor { get; set; } = Color.FromArgb(210, 235, 255);

    /// <summary>The filaments, blending from the core colour near the orb to this at their tips.</summary>
    public Color FilamentColor { get; set; } = Color.FromArgb(40, 100, 255);

    /// <summary>The deep halo round the filaments and the orb, and the glass.</summary>
    public Color GlowColor { get; set; } = Color.FromArgb(25, 45, 230);

    /// <summary>The spark where a filament meets the glass.</summary>
    public Color TipColor { get; set; } = Color.FromArgb(140, 200, 255);

    /// <summary>Draw a faint ring for the glass. Off for a bare burst of energy.</summary>
    public bool Glass { get; set; } = true;

    /// <summary>Only draw inside this rectangle (a board, a panel); null draws anywhere on screen.</summary>
    public Rectangle? Clip { get; set; }

    /// <summary>Crackle on until <see cref="Stop"/>; false makes it a one-off <see cref="Burst"/>.</summary>
    public bool Sustain { get; set; } = true;

    /// <summary>Steps a burst lasts, flare and fade included.</summary>
    public int Life { get; set; } = 18;

    /// <summary>Steps between new jagged paths.</summary>
    public int CrackleEvery { get; set; } = 2;

    /// <summary>How far the filaments stray sideways, as a share of their length.</summary>
    public float Roughness { get; set; } = 0.16f;

    /// <summary>How fast the filaments wander round the orb.</summary>
    public float Drift { get; set; } = 0.04f;

    /// <summary>True until a burst has faded, or until a sustained ball is stopped.</summary>
    public bool Active => !stopped && (Sustain || age < Life);

    /// <summary>The point a filament is locked onto, or null.</summary>
    public PointF? Touching => touch;

    /// <summary>0 (off) to 1 (full strength) this step.</summary>
    public float Brightness
    {
        get
        {
            if (!Active) return 0f;
            if (Sustain || age < Life / 2) return 1f;
            var fade = Life - Life / 2;
            return 1f - (float)(age - Life / 2) / fade;
        }
    }

    /// <summary>
    /// Pulls the nearest filament onto (x, y), even past the glass, and bends the others towards
    /// it a little. Call again as the point moves; <see cref="Release"/> lets go.
    /// </summary>
    public void Touch(float x, float y)
    {
        touch = new PointF(x, y);
        Generate();
    }

    /// <summary>Lets go of the touched point.</summary>
    public void Release()
    {
        touch = null;
        foreach (var t in tendrils) t.Touching = false;
    }

    /// <summary>Ends it now.</summary>
    public void Stop() => stopped = true;

    /// <summary>True if (x, y) is within <paramref name="reach"/> pixels of a filament while it is active.</summary>
    public bool Hits(float x, float y, float reach = 1.5f)
    {
        if (!Active) return false;
        var r2 = reach * reach;
        foreach (var t in tendrils)
        foreach (var (px, py, _) in t.Pixels)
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
        Wander();
        if (age % Math.Max(1, CrackleEvery) == 0 || (!Sustain && age <= GrowSteps)) Generate();
    }

    public void Draw(IDisplay display)
    {
        var b = Brightness;
        if (b <= 0f) return;
        lit.Clear();
        int cx = (int)MathF.Round(X), cy = (int)MathF.Round(Y);

        if (Glass && Sustain) DrawRing(display, cx, cy, (int)MathF.Round(Radius) + 1, ColorFx.Dim(GlowColor, 0.25f * b));

        // A deep blue halo along each filament, strongest at the root, full strength on a touched one.
        foreach (var t in tendrils)
        {
            var tb = b * t.Flicker;
            foreach (var (x, y, f) in t.Pixels)
            {
                var halo = ColorFx.Dim(GlowColor, tb * (t.Touching ? 0.8f : 0.75f - 0.4f * f));
                Soft(display, x + 1, y, halo);
                Soft(display, x - 1, y, halo);
                Soft(display, x, y + 1, halo);
                Soft(display, x, y - 1, halo);
            }
            // A little bloom where the filament meets the glass.
            var bloom = ColorFx.Dim(FilamentColor, tb * 0.7f);
            Soft(display, t.Tip.X + 1, t.Tip.Y, bloom);
            Soft(display, t.Tip.X - 1, t.Tip.Y, bloom);
            Soft(display, t.Tip.X, t.Tip.Y + 1, bloom);
            Soft(display, t.Tip.X, t.Tip.Y - 1, bloom);
        }

        foreach (var t in tendrils)
        {
            var tb = b * t.Flicker;
            var forkColor = ColorFx.Dim(FilamentColor, tb * 0.6f);
            foreach (var (x, y) in t.Forks) Hard(display, x, y, forkColor);
            foreach (var (x, y, f) in t.Pixels)
            {
                // White-blue at the root, electric blue out at the tip.
                var color = Lerp(CoreColor, FilamentColor, MathF.Sqrt(f));
                Hard(display, x, y, ColorFx.Dim(color, tb * (t.Touching ? 1f : 1f - 0.25f * f)));
            }
            Hard(display, t.Tip.X, t.Tip.Y, ColorFx.Dim(t.Touching ? Color.White : TipColor, tb));
        }

        // The orb: a pulsing white heart fading to blue at its rim, with a ring of glow.
        var pulse = 0.85f + 0.15f * MathF.Sin(age * 0.7f);
        var orb = OrbRadius + (Sustain ? 0 : age < GrowSteps ? 1 : 0);
        for (var dx = -orb - 1; dx <= orb + 1; dx++)
        for (var dy = -orb - 1; dy <= orb + 1; dy++)
        {
            var d = MathF.Sqrt(dx * dx + dy * dy);
            if (d <= orb + 0.3f)
                Hard(display, cx + dx, cy + dy, ColorFx.Dim(Lerp(Color.White, CoreColor, d / (orb + 0.3f)), b * pulse));
            else if (d <= orb + 1.3f)
                Soft(display, cx + dx, cy + dy, ColorFx.Dim(FilamentColor, b * pulse * 0.6f));
        }
    }

    // Filaments drift round the orb on a slow random walk, pushed apart when they bunch up.
    private void Wander()
    {
        var n = tendrils.Count;
        foreach (var t in tendrils)
        {
            t.Spin += (float)(random.NextDouble() - 0.5) * Drift * 0.5f;
            t.Spin = Math.Clamp(t.Spin * 0.94f, -Drift, Drift);
        }
        for (var i = 0; i < n; i++)
        {
            var push = 0f;
            for (var j = 0; j < n; j++)
            {
                if (i == j) continue;
                var gap = Wrap(tendrils[i].Angle - tendrils[j].Angle);
                if (MathF.Abs(gap) < 0.9f) push += MathF.Sign(gap) * (0.9f - MathF.Abs(gap)) * 0.05f;
            }
            var t = tendrils[i];
            t.Angle = Wrap(t.Angle + t.Spin + push);
            t.Reach = Math.Clamp(t.Reach + (float)(random.NextDouble() - 0.5) * 0.12f, 0.72f, 1f);
            t.Flicker = random.Next(7) == 0 ? 0.5f : 0.8f + 0.2f * (float)random.NextDouble();
        }
    }

    // New jagged paths from the orb out to each filament's end.
    private void Generate()
    {
        var grow = Sustain ? 1f : Math.Min(1f, (age + 1f) / GrowSteps);
        Tendril? toucher = null;
        if (touch is { } p)
        {
            var toward = MathF.Atan2(p.Y - Y, p.X - X);
            toucher = tendrils.MinBy(t => MathF.Abs(Wrap(t.Angle - toward)))!;
            foreach (var t in tendrils)
            {
                t.Touching = t == toucher;
                // The rest lean a little towards the touch, as the charge gathers there.
                if (t != toucher) t.Angle = Wrap(t.Angle + Wrap(toward - t.Angle) * 0.04f);
            }
            toucher.Angle = toward;
            toucher.Flicker = 1f;
        }

        foreach (var t in tendrils)
        {
            var start = new PointF(X, Y);
            PointF end;
            if (t == toucher) end = touch!.Value;
            else
            {
                var length = Radius * t.Reach * grow;
                end = new PointF(X + MathF.Cos(t.Angle) * length, Y + MathF.Sin(t.Angle) * length);
            }
            var span = Distance(start, end);
            var path = new List<PointF> { start };
            Displace(start, end, span * Roughness * (t == toucher ? 0.7f : 1f), path);

            var cells = new List<(int X, int Y)>();
            Rasterize(path, cells);
            if (t != toucher) cells.RemoveAll(c => !InGlass(c));
            if (cells.Count == 0) cells.Add(((int)MathF.Round(X), (int)MathF.Round(Y)));
            t.Pixels.Clear();
            foreach (var (x, y) in cells)
                t.Pixels.Add((x, y, Math.Clamp(Distance(start, new PointF(x, y)) / Math.Max(1f, span), 0f, 1f)));
            t.Tip = cells[^1];

            // A short twig or two near the tip, as the filament splays against the glass.
            t.Forks.Clear();
            if (path.Count < 4 || span < 6f) continue;
            var twigs = random.Next(3);
            for (var k = 0; k < twigs; k++)
            {
                var at = random.Next(path.Count * 3 / 5, path.Count - 1);
                var from = path[at];
                var side = (0.5f + 0.5f * (float)random.NextDouble()) * (random.Next(2) == 0 ? -1 : 1);
                var heading = MathF.Atan2(end.Y - from.Y, end.X - from.X) + side;
                var len = 2f + 3f * (float)random.NextDouble();
                var to = new PointF(from.X + MathF.Cos(heading) * len, from.Y + MathF.Sin(heading) * len);
                var twig = new List<PointF> { from };
                Displace(from, to, len * 0.3f, twig);
                Rasterize(twig, t.Forks);
            }
            if (t != toucher) t.Forks.RemoveAll(c => !InGlass(c));
        }
    }

    private bool InGlass((int X, int Y) c) =>
        (c.X - X) * (c.X - X) + (c.Y - Y) * (c.Y - Y) <= Radius * Radius + 1f;

    private void DrawRing(IDisplay display, int cx, int cy, int r, Color color)
    {
        // Midpoint circle.
        int x = r, y = 0, err = 1 - r;
        while (x >= y)
        {
            foreach (var (px, py) in new[] { (x, y), (y, x), (-y, x), (-x, y), (-x, -y), (-y, -x), (y, -x), (x, -y) })
                Soft(display, cx + px, cy + py, color);
            y++;
            if (err < 0) err += 2 * y + 1;
            else { x--; err += 2 * (y - x) + 1; }
        }
    }

    // Soft pixels (halo, glass) never cover anything already drawn this frame by a hard one.
    private void Soft(IDisplay display, int x, int y, Color color)
    {
        if (!lit.Contains((x, y))) Plot(display, x, y, color);
    }

    private void Hard(IDisplay display, int x, int y, Color color)
    {
        lit.Add((x, y));
        Plot(display, x, y, color);
    }

    private void Plot(IDisplay display, int x, int y, Color color)
    {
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
