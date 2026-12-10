using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Brinkrun.Bits;

/// <summary>A colour with float channels, so glows can add up before the frame is clamped.</summary>
public readonly record struct Rgb(float R, float G, float B)
{
    public static Rgb operator *(Rgb a, float k) => new(a.R * k, a.G * k, a.B * k);
    public Rgb Mix(Rgb b, float t) => new(R + (b.R - R) * t, G + (b.G - G) * t, B + (b.B - B) * t);
    public static Rgb Hex(int rgb) => new(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);
}

/// <summary>
/// Draws one runner's view into its own frame buffer, Width wide and 64 tall: a software 3D
/// renderer with a camera behind the runner. Decks are filled polygons clipped at the near plane,
/// rails are lines, boxes show the faces turned towards the camera, and everything fades into the
/// dark with distance. The skyline is a panorama that swings round with the camera at each corner,
/// and more of its windows light up with every district cleared. Effects live in screen space.
/// </summary>
public sealed class Scene
{
    public const int Horizon = 20;
    private const float Fy = 40, Near = 0.35f, CamH = 4.6f;

    public static readonly (string Name, Rgb Color)[] Districts =
    {
        ("ROOFTOPS", new Rgb(60, 220, 255)),
        ("WIRE WALK", new Rgb(255, 80, 200)),
        ("STEAMWORKS", new Rgb(255, 150, 40)),
        ("STORMLINE", new Rgb(170, 120, 255)),
    };
    public static readonly Rgb Spark = new(255, 214, 90), Lamp = new(255, 160, 50), White = new(255, 255, 255), Red = new(255, 60, 40), Black = new(0, 0, 0);

    public readonly int Width;
    private readonly float fx;
    private readonly int cx;
    private readonly float[] fb;
    private readonly Random random = new(7);
    private readonly List<Particle> particles = new();
    private readonly List<(string Text, Rgb Color, float Y, int Life)> pops = new();
    private readonly List<(float X, float Y, float R, int Life, Rgb Color)> rings = new();
    private readonly List<(float Depth, V3 A, V3 B, V3 C, V3 D, Rgb Color)> decks = new();
    private readonly List<(float Depth, Segment? Seg, Item? Item)> things = new();
    private readonly List<Segment> segs = new();
    private readonly V3[] clipA = new V3[12];
    private readonly float[] px = new float[12], py = new float[12];
    private Run run = null!;
    private int tick;
    private float litShown;
    private Rgb voidColor = new(10, 7, 22);

    /// <summary>Draws text and the HUD straight into the frame buffer.</summary>
    public IDisplay Display { get; }
    public int Shake, Flash;
    /// <summary>Ticks left of a rival's brownout: everything but the edges goes dim.</summary>
    public int Brownout;

    private struct Particle
    {
        public float X, Y, Vx, Vy, G;
        public Rgb C;
        public int Life, Max;
    }

    public readonly record struct V3(float X, float Y, float Z);

    public Scene(int width)
    {
        Width = width;
        cx = width / 2;
        fx = width == 64 ? 40 : 22;
        fb = new float[width * 64 * 3];
        Display = new BufferDisplay(this);
    }

    public static Rgb DistrictColor(int district) => Districts[district % 4].Color;

    // ---------- effects ----------

    public void Pop(string text, Rgb color, float y = 30) => pops.Add((text, color, y, 50));

    public void Burst(float x, float y, Rgb c, int n, float speed = 1.2f, int life = 26)
    {
        for (var i = 0; i < n; i++)
        {
            var a = random.NextSingle() * MathF.Tau;
            var v = random.NextSingle() * speed;
            particles.Add(new Particle { X = x, Y = y, Vx = MathF.Cos(a) * v, Vy = MathF.Sin(a) * v - 0.4f, C = c, Life = life, Max = life, G = 0.05f });
        }
    }

    public void Ring(float x, float y, Rgb c) => rings.Add((x, y, 2, 22, c));

    /// <summary>Where the runner's feet are on screen.</summary>
    public (float X, float Y) RunnerScreen(Run r)
    {
        var (wx, wz) = r.Seg.World(r.S, r.U);
        var c = ToCam(r, wx, r.Y, wz);
        return c.Z > Near ? Project(c) : (cx, 56);
    }

    /// <summary>Turns a tick's events into effects. Sound, if any, belongs to the game.</summary>
    public void React(Run r)
    {
        var (x, y) = RunnerScreen(r);
        var dc = DistrictColor(r.District);
        foreach (var e in r.Events)
            switch (e)
            {
                case RunEvent.Spark: Burst(x, y - 8, Spark, 3, 0.8f, 14); break;
                case RunEvent.Gem:
                    Burst(x, y - 8, new Rgb(120, 240, 255), 10, 1.2f, 24);
                    Pop("+10", new Rgb(120, 240, 255));
                    break;
                case RunEvent.Perfect:
                    Pop("PERFECT", dc, 26);
                    Ring(cx, 44, dc);
                    break;
                case RunEvent.Stumble:
                    Pop(r.Cause, Red, 34);
                    Shake = 8;
                    break;
                case RunEvent.Crash:
                    Pop(r.Cause, Red, 26);
                    Shake = 14;
                    Flash = 6;
                    Burst(x, y - 6, Lamp, 26, 1.8f, 40);
                    Burst(x, y - 6, White, 10, 1.2f, 30);
                    break;
                case RunEvent.Smash:
                    Shake = Math.Max(Shake, 5);
                    Burst(x, y - 10, new Rgb(200, 150, 90), 14, 1.6f, 30);
                    break;
                case RunEvent.Bolt:
                    Flash = 3;
                    Shake = Math.Max(Shake, 4);
                    break;
                case RunEvent.Flare: Flash = 5; break;
                case RunEvent.OneUp: Pop("1UP", new Rgb(120, 255, 140), 22); break;
            }
    }

    /// <summary>Moves the effects on by one tick.</summary>
    public void Step(Run r)
    {
        if (Shake > 0) Shake--;
        if (Flash > 0) Flash--;
        if (Brownout > 0) Brownout--;
        for (var i = particles.Count - 1; i >= 0; i--)
        {
            var p = particles[i];
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vy += p.G;
            if (--p.Life <= 0) particles.RemoveAt(i);
            else particles[i] = p;
        }
        for (var i = pops.Count - 1; i >= 0; i--)
        {
            var p = pops[i];
            if (--p.Life <= 0) pops.RemoveAt(i);
            else pops[i] = p with { Y = p.Y - 0.15f };
        }
        for (var i = rings.Count - 1; i >= 0; i--)
        {
            var g = rings[i];
            if (--g.Life <= 0) rings.RemoveAt(i);
            else rings[i] = g with { R = g.R + 1.1f };
        }
        if (r.Heat > 0 && random.Next(3) == 0)
            particles.Add(new Particle { X = random.NextSingle() * Width, Y = 63, Vy = -0.3f - random.NextSingle() * 0.4f, C = new Rgb(255, 50, 20), Life = 30, Max = 30 });
        if (r.SlideLeft > 0 && r.Y <= 0)
        {
            var (x, y) = RunnerScreen(r);
            particles.Add(new Particle { X = x + random.NextSingle() * 6 - 3, Y = y, Vx = random.NextSingle() - 0.5f, Vy = 0.2f, C = new Rgb(120, 120, 150), Life = 8, Max = 8 });
        }
        litShown += (r.Relit - litShown) * 0.02f;
    }

    // ---------- the frame ----------

    public void Draw(Run r, int t)
    {
        run = r;
        tick = t;
        DrawSky();
        CollectSegments();
        DrawDecks();
        DrawRails();
        DrawThings();
        DrawEffects();
    }

    /// <summary>Copies the frame to the screen at offset x0, turned 180° if <paramref name="rotated"/> (player 2 in a race).</summary>
    public void Blit(IDisplay display, int x0, bool rotated)
    {
        var sx = Shake > 0 ? random.Next(-1, 2) * (Shake > 6 ? 2 : 1) : 0;
        var sy = Shake > 0 ? random.Next(-1, 2) : 0;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < Width; x++)
        {
            var fxp = Math.Clamp(x - sx, 0, Width - 1);
            var fyp = Math.Clamp(y - sy, 0, 63);
            var i = (fyp * Width + fxp) * 3;
            var c = Color.FromArgb((int)Math.Clamp(fb[i], 0, 255), (int)Math.Clamp(fb[i + 1], 0, 255), (int)Math.Clamp(fb[i + 2], 0, 255));
            if (rotated) display.SetPixel(63 - (x0 + x), 63 - y, c);
            else display.SetPixel(x0 + x, y, c);
        }
    }

    /// <summary>The average brightness of the frame, 0 to 1 (for the sim's power check).</summary>
    public double Brightness()
    {
        double sum = 0;
        foreach (var v in fb) sum += Math.Clamp(v, 0, 255);
        return sum / (fb.Length * 255.0);
    }

    // ---------- pixels ----------

    public void Set(int x, int y, Rgb c)
    {
        if ((uint)x >= Width || (uint)y >= 64) return;
        var i = (y * Width + x) * 3;
        fb[i] = c.R;
        fb[i + 1] = c.G;
        fb[i + 2] = c.B;
    }

    public void Add(float xf, float yf, Rgb c, float a = 1)
    {
        var x = (int)MathF.Floor(xf);
        var y = (int)MathF.Floor(yf);
        if ((uint)x >= Width || (uint)y >= 64) return;
        var i = (y * Width + x) * 3;
        fb[i] += c.R * a;
        fb[i + 1] += c.G * a;
        fb[i + 2] += c.B * a;
    }

    public void Blend(int x, int y, Rgb c, float a)
    {
        if ((uint)x >= Width || (uint)y >= 64) return;
        var i = (y * Width + x) * 3;
        fb[i] += (c.R - fb[i]) * a;
        fb[i + 1] += (c.G - fb[i + 1]) * a;
        fb[i + 2] += (c.B - fb[i + 2]) * a;
    }

    public void Rect(int x, int y, int w, int h, Rgb c)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++)
            Set(x + i, y + j, c);
    }

    /// <summary>Darkens a band behind overlay text.</summary>
    public void Panel(int y0, int y1)
    {
        for (var y = y0; y < y1; y++)
        for (var x = 2; x < Width - 2; x++)
            Blend(x, y, new Rgb(4, 3, 12), 0.82f);
    }

    public void Dim(float k)
    {
        for (var i = 0; i < fb.Length; i++) fb[i] *= k;
    }

    public void Text(int x, int y, string s, Rgb c, int scale = 1)
    {
        TinyFont.Draw(Display, x + 1, y + 1, Color.Black, s, scale);
        TinyFont.Draw(Display, x, y, ToColor(c), s, scale);
    }

    public void TextCentered(int y, string s, Rgb c, int scale = 1) => Text(cx - TinyFont.Width(s, scale) / 2, y, s, c, scale);

    public void TextRight(int y, string s, Rgb c) => Text(Width - 1 - TinyFont.Width(s), y, s, c);

    private static Color ToColor(Rgb c) => Color.FromArgb((int)Math.Clamp(c.R, 0, 255), (int)Math.Clamp(c.G, 0, 255), (int)Math.Clamp(c.B, 0, 255));

    private void Line(float x0, float y0, float x1, float y1, Rgb c, float a = 1)
    {
        // Clip to the view first, so lines reaching far off-screen still draw their visible part.
        float t0 = 0, t1 = 1, dx = x1 - x0, dy = y1 - y0;
        if (!Clip(-dx, x0 + 1, ref t0, ref t1) || !Clip(dx, Width - x0, ref t0, ref t1) ||
            !Clip(-dy, y0 + 1, ref t0, ref t1) || !Clip(dy, 64 - y0, ref t0, ref t1)) return;
        float ax = x0 + dx * t0, ay = y0 + dy * t0, bx = x0 + dx * t1, by = y0 + dy * t1;
        var n = Math.Max(1, (int)MathF.Ceiling(MathF.Max(MathF.Abs(bx - ax), MathF.Abs(by - ay))));
        for (var i = 0; i <= n; i++) Add(MathF.Round(ax + (bx - ax) * i / n), MathF.Round(ay + (by - ay) * i / n), c, a);
    }

    private static bool Clip(float p, float q, ref float t0, ref float t1)
    {
        if (p == 0) return q >= 0;
        var r = q / p;
        if (p < 0)
        {
            if (r > t1) return false;
            if (r > t0) t0 = r;
        }
        else
        {
            if (r < t0) return false;
            if (r < t1) t1 = r;
        }
        return true;
    }

    // ---------- 3D ----------

    private static V3 ToCam(Run r, float x, float y, float z)
    {
        var dx = x - r.CamX;
        var dz = z - r.CamZ;
        return new V3(dx * r.CamCos - dz * r.CamSin, y - CamH, dx * r.CamSin + dz * r.CamCos);
    }

    private V3 At(Segment g, float s, float u, float y)
    {
        var (wx, wz) = g.World(s, u);
        return ToCam(run, wx, y, wz);
    }

    private (float X, float Y) Project(V3 c) => (cx + c.X * fx / c.Z, Horizon - c.Y * Fy / c.Z);

    private static float FogK(float d) => 1 - Math.Clamp((d - 16) / 60, 0, 0.88f);
    private Rgb Fog(Rgb c, float d) => voidColor.Mix(c, FogK(d));

    private void FillPoly(ReadOnlySpan<V3> poly, Rgb c, float alpha = 1)
    {
        var n = 0;
        for (var i = 0; i < poly.Length; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Length];
            bool ain = a.Z >= Near, bin = b.Z >= Near;
            if (ain) clipA[n++] = a;
            if (ain != bin)
            {
                var t = (Near - a.Z) / (b.Z - a.Z);
                clipA[n++] = new V3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, Near);
            }
        }
        if (n < 3) return;
        float y0 = 64, y1 = -1;
        for (var i = 0; i < n; i++)
        {
            (px[i], py[i]) = Project(clipA[i]);
            y0 = MathF.Min(y0, py[i]);
            y1 = MathF.Max(y1, py[i]);
        }
        var ys = Math.Max(0, (int)MathF.Ceiling(y0 - 0.5f));
        var ye = Math.Min(63, (int)MathF.Floor(y1 - 0.5f));
        for (var y = ys; y <= ye; y++)
        {
            var yc = y + 0.5f;
            float xa = 1e9f, xb = -1e9f;
            for (var i = 0; i < n; i++)
            {
                var j = (i + 1) % n;
                if ((py[i] <= yc && py[j] > yc) || (py[j] <= yc && py[i] > yc))
                {
                    var x = px[i] + (yc - py[i]) / (py[j] - py[i]) * (px[j] - px[i]);
                    xa = MathF.Min(xa, x);
                    xb = MathF.Max(xb, x);
                }
            }
            var xs = Math.Max(0, (int)MathF.Ceiling(xa - 0.5f));
            var xe = Math.Min(Width - 1, (int)MathF.Floor(xb - 0.5f));
            for (var x = xs; x <= xe; x++)
                if (alpha >= 1) Set(x, y, c);
                else Blend(x, y, c, alpha);
        }
    }

    private void Line3(V3 a, V3 b, Rgb c, float alpha = 1)
    {
        if (a.Z < Near && b.Z < Near) return;
        if (a.Z < Near) a = Cut(a, b);
        if (b.Z < Near) b = Cut(b, a);
        var (ax, ay) = Project(a);
        var (bx, by) = Project(b);
        Line(ax, ay, bx, by, c * FogK((a.Z + b.Z) / 2), alpha);
    }

    private static V3 Cut(V3 behind, V3 front)
    {
        var t = (Near - behind.Z) / (front.Z - behind.Z);
        return new V3(behind.X + (front.X - behind.X) * t, behind.Y + (front.Y - behind.Y) * t, Near);
    }

    // ---------- the world ----------

    private void DrawSky()
    {
        var dc = DistrictColor(run.District);
        voidColor = new Rgb(10, 7, 22).Mix(dc, 0.05f);
        var lit = 10 + litShown * 18;
        var skyLow = new Rgb(22, 12, 40).Mix(dc, 0.12f);
        for (var x = 0; x < Width; x++)
        {
            var ang = run.CamYaw + MathF.Atan((x + 0.5f - cx) / fx);
            var bi = (int)MathF.Floor(ang / 0.17f);
            var h = 3 + (int)(Rng.Hash((uint)bi, 11) % 8) + (Rng.Hash((uint)bi, 5) % 5 == 0 ? 4 : 0);
            var col = (int)MathF.Floor(ang * fx);
            for (var y = 0; y < Horizon; y++)
            {
                var c = new Rgb(3, 2, 10).Mix(skyLow, (float)(y * y) / (Horizon * Horizon));
                if (y < 12 && Rng.Hash((uint)col, (uint)y, 3) % 160 == 0) c = new Rgb(70, 70, 90);
                if (y >= Horizon - h)
                {
                    c = new Rgb(9, 8, 20);
                    if (y % 2 == 0 && (col & 1) == 0 && y < Horizon - 1 && Rng.Hash((uint)bi, (uint)y, (uint)col) % 100 < lit) c = new Rgb(150, 105, 50);
                }
                Set(x, y, c);
            }
            for (var y = Horizon; y < 64; y++)
            {
                var c = voidColor.Mix(new Rgb(2, 2, 6), (y - Horizon) / 44f);
                if (y < Horizon + 12 && Rng.Hash((uint)col, (uint)y, 9) % 70 == 0) c = (tick >> 4) % 7 != 0 ? new Rgb(70, 45, 25) : new Rgb(40, 26, 15);
                Set(x, y, c);
            }
        }
    }

    private void CollectSegments()
    {
        segs.Clear();
        if (run.Seg.Parent != null) segs.Add(run.Seg.Parent);
        Walk(run.Seg, -run.S);
    }

    private void Walk(Segment g, float d)
    {
        segs.Add(g);
        if (g.Kids == null || d >= 110) return;
        foreach (var (_, k) in g.Kids) Walk(k, d + k.Len);
    }

    private void DrawDecks()
    {
        decks.Clear();
        Span<(float A, float B)> cuts = stackalloc (float, float)[8];
        foreach (var g in segs)
        {
            var dc = DistrictColor(g.District);
            var end = g.Len + Segment.Half;
            for (var s = MathF.Floor(g.SStart / 2) * 2; s < end; s += 2)
            {
                var n = 1;
                cuts[0] = (MathF.Max(s, g.SStart), MathF.Min(s + 2, end));
                foreach (var (ga, gb) in g.Gaps)
                    for (var i = n - 1; i >= 0; i--)
                    {
                        var (ca, cb) = cuts[i];
                        if (gb <= ca || ga >= cb) continue;
                        cuts[i] = cuts[--n];
                        if (ca < ga) cuts[n++] = (ca, ga);
                        if (gb < cb) cuts[n++] = (gb, cb);
                    }
                for (var i = 0; i < n; i++)
                {
                    var (ca, cb) = cuts[i];
                    var h = g.HalfAt((ca + cb) / 2);
                    V3 a = At(g, ca, -h, 0), b = At(g, cb, -h, 0), c = At(g, cb, h, 0), d = At(g, ca, h, 0);
                    var depth = (a.Z + c.Z) / 2;
                    if (depth < -4) continue;
                    var col = ((int)MathF.Floor(s / 2) & 1) != 0 ? new Rgb(24, 28, 44) : new Rgb(18, 21, 34);
                    // The run-up to a corner glows; the perfect zone glows brightest and pulses.
                    if (g.Opts.Length > 0 && ca >= g.Len - Segment.Window && cb <= g.Len + 0.1f)
                        col = col.Mix(dc, ca >= g.Len - Segment.Perfect - 0.1f ? 0.32f + 0.12f * MathF.Sin(tick * 0.3f) : 0.1f);
                    if (h < Segment.Half) col = col.Mix(dc, 0.08f);
                    decks.Add((depth, a, b, c, d, Fog(col, depth)));
                }
            }
        }
        decks.Sort((p, q) => q.Depth.CompareTo(p.Depth));
        Span<V3> quad = stackalloc V3[4];
        foreach (var (_, a, b, c, d, col) in decks)
        {
            quad[0] = a;
            quad[1] = b;
            quad[2] = c;
            quad[3] = d;
            FillPoly(quad, col);
        }
    }

    private void DrawRails()
    {
        var stops = new List<float>();
        Span<V3> tri = stackalloc V3[3];
        foreach (var g in segs)
        {
            var dc = DistrictColor(g.District);
            var end = g.Len + Segment.Half;
            foreach (var side in new[] { -1, 1 })
            {
                // A side rail breaks at gaps, narrows on beams, and opens where a corner turns that way.
                stops.Clear();
                stops.Add(g.SStart);
                stops.Add(end);
                foreach (var (a, b) in g.Gaps) { stops.Add(a); stops.Add(b); }
                foreach (var (a, b) in g.Beams) { stops.Add(a); stops.Add(b); }
                var opens = g.Opts.Contains(side);
                if (opens) stops.Add(g.Len - Segment.Half);
                stops.Sort();
                for (var i = 0; i < stops.Count - 1; i++)
                {
                    var a = stops[i];
                    var b = stops[i + 1];
                    if (b <= a) continue;
                    var m = (a + b) / 2;
                    if (g.InGap(m) || opens && m > g.Len - Segment.Half) continue;
                    var u = side * g.HalfAt(m);
                    Line3(At(g, a, u, 0), At(g, b, u, 0), dc, 0.9f);
                    Line3(At(g, a, u, 0.7f), At(g, b, u, 0.7f), dc, 0.3f);
                    for (var s = MathF.Ceiling(a / 4) * 4; s <= b; s += 4) Line3(At(g, s, u, 0), At(g, s, u, 0.7f), dc, 0.35f);
                }
            }
            // The far edge of the corner tile, with arrows painted where it turns.
            Line3(At(g, end, -Segment.Half, 0), At(g, end, Segment.Half, 0), dc, 0.9f);
            Line3(At(g, end, -Segment.Half, 0.7f), At(g, end, Segment.Half, 0.7f), dc, 0.3f);
            var on = ((tick >> 3) & 1) != 0;
            foreach (var o in g.Opts)
            {
                var b0 = g.Len + Segment.Half - 1.1f;
                tri[0] = At(g, b0 - 0.7f, o * 0.2f, 0.01f);
                tri[1] = At(g, b0, o * 1.6f, 0.01f);
                tri[2] = At(g, b0 + 0.7f, o * 0.2f, 0.01f);
                FillPoly(tri, Fog(on ? new Rgb(255, 190, 60) : new Rgb(150, 100, 30), tri[1].Z));
            }
            foreach (var (a, b) in g.Gaps)
            {
                Line3(At(g, a, -Segment.Half, 0), At(g, a, Segment.Half, 0), new Rgb(255, 120, 40), 0.9f);
                Line3(At(g, b, -Segment.Half, 0), At(g, b, Segment.Half, 0), new Rgb(255, 120, 40), 0.6f);
            }
        }
    }

    private void Box(Segment g, float s0, float s1, float u0, float u1, float y0, float y1, Rgb front, Rgb side, Rgb top, Rgb? edge = null)
    {
        // Only the faces turned towards the camera are drawn; for a box they never overlap.
        Span<V3> q = stackalloc V3[4];
        var cy = (y0 + y1) / 2;
        for (var f = 0; f < 5; f++)
        {
            float fs, fu, fyv;
            (float S, float U, float Y) n;
            switch (f)
            {
                case 0: q[0] = At(g, s0, u0, y0); q[1] = At(g, s0, u1, y0); q[2] = At(g, s0, u1, y1); q[3] = At(g, s0, u0, y1); n = (-1, 0, 0); (fs, fu, fyv) = (s0, (u0 + u1) / 2, cy); break;
                case 1: q[0] = At(g, s1, u0, y0); q[1] = At(g, s1, u1, y0); q[2] = At(g, s1, u1, y1); q[3] = At(g, s1, u0, y1); n = (1, 0, 0); (fs, fu, fyv) = (s1, (u0 + u1) / 2, cy); break;
                case 2: q[0] = At(g, s0, u0, y0); q[1] = At(g, s1, u0, y0); q[2] = At(g, s1, u0, y1); q[3] = At(g, s0, u0, y1); n = (0, -1, 0); (fs, fu, fyv) = ((s0 + s1) / 2, u0, cy); break;
                case 3: q[0] = At(g, s0, u1, y0); q[1] = At(g, s1, u1, y0); q[2] = At(g, s1, u1, y1); q[3] = At(g, s0, u1, y1); n = (0, 1, 0); (fs, fu, fyv) = ((s0 + s1) / 2, u1, cy); break;
                default: q[0] = At(g, s0, u0, y1); q[1] = At(g, s1, u0, y1); q[2] = At(g, s1, u1, y1); q[3] = At(g, s0, u1, y1); n = (0, 0, 1); (fs, fu, fyv) = ((s0 + s1) / 2, (u0 + u1) / 2, y1); break;
            }
            // Facing test in world space: the face's outward normal against the line from the camera.
            var (wx, wz) = g.World(fs, fu);
            var nx = g.Fx * n.S + g.Rx * n.U;
            var nz = g.Fz * n.S + g.Rz * n.U;
            var dot = nx * (wx - run.CamX) + n.Y * (fyv - CamH) + nz * (wz - run.CamZ);
            if (dot >= 0) continue;
            var depth = (q[0].Z + q[2].Z) / 2;
            var col = f == 4 ? top : f >= 2 ? side : front;
            FillPoly(q, Fog(col, depth));
            if (edge is { } e)
                for (var i = 0; i < 4; i++) Line3(q[i], q[(i + 1) % 4], e, 0.5f);
        }
    }

    private void DrawThings()
    {
        things.Clear();
        foreach (var g in segs)
        foreach (var it in g.Items)
        {
            if (it.Got || it.Smashed) continue;
            var (wx, wz) = g.World(it.S, it.Lane * Segment.Lane);
            var c = ToCam(run, wx, 0, wz);
            if (c.Z < -3 || c.Z > 95) continue;
            things.Add((c.Z, g, it));
        }
        var (rx, rz) = run.Seg.World(run.S, run.U);
        var rc = ToCam(run, rx, run.Y, rz);
        things.Add((rc.Z, null, null));
        things.Sort((p, q) => q.Depth.CompareTo(p.Depth));
        Span<V3> quad = stackalloc V3[4];
        foreach (var (d, g, it) in things)
        {
            if (it == null || g == null)
            {
                DrawRunner(rc);
                continue;
            }
            var dc = DistrictColor(g.District);
            var lane = it.Lane * Segment.Lane;
            switch (it.Kind)
            {
                case ItemKind.Block:
                {
                    Box(g, it.S, it.S + it.Len, lane - 0.7f, lane + 0.7f, 0, 1.3f, new Rgb(52, 56, 82), new Rgb(40, 44, 66), new Rgb(88, 96, 130), dc * 0.6f);
                    var f = At(g, it.S, lane, 0.85f);
                    if (f.Z > Near)
                    {
                        var (lx, ly) = Project(f);
                        Add(lx, ly, new Rgb(255, 80, 50), FogK(d));
                    }
                    break;
                }
                case ItemKind.Pipe:
                {
                    var post = new Rgb(70, 70, 90);
                    Box(g, it.S - 0.1f, it.S + 0.1f, -Segment.Half - 0.3f, -Segment.Half - 0.1f, 0, 1.15f, post, post * 0.7f, post);
                    Box(g, it.S - 0.1f, it.S + 0.1f, Segment.Half + 0.1f, Segment.Half + 0.3f, 0, 1.15f, post, post * 0.7f, post);
                    Box(g, it.S, it.S + 0.45f, -Segment.Half - 0.3f, Segment.Half + 0.3f, 1.15f, 1.55f, new Rgb(235, 120, 30), new Rgb(170, 80, 20), new Rgb(255, 170, 70));
                    break;
                }
                case ItemKind.Vent:
                {
                    var st = Segment.VentState(it, tick);
                    var grate = st == 0 ? new Rgb(70, 25, 18) : st == 1 ? (((tick >> 2) & 1) != 0 ? new Rgb(255, 90, 30) : new Rgb(120, 40, 20)) : new Rgb(255, 200, 160);
                    quad[0] = At(g, it.S, lane - 0.65f, 0.01f);
                    quad[1] = At(g, it.S + 1.4f, lane - 0.65f, 0.01f);
                    quad[2] = At(g, it.S + 1.4f, lane + 0.65f, 0.01f);
                    quad[3] = At(g, it.S, lane + 0.65f, 0.01f);
                    FillPoly(quad, Fog(grate, d));
                    if (st == 2)
                    {
                        var hgt = 2.6f + MathF.Sin(tick * 0.7f) * 0.3f;
                        quad[0] = At(g, it.S + 0.7f, lane - 0.6f, 0);
                        quad[1] = At(g, it.S + 0.7f, lane + 0.6f, 0);
                        quad[2] = At(g, it.S + 0.7f, lane + 0.9f, hgt);
                        quad[3] = At(g, it.S + 0.7f, lane - 0.9f, hgt);
                        FillPoly(quad, new Rgb(230, 225, 235), 0.45f * FogK(d));
                    }
                    break;
                }
                case ItemKind.Bolt:
                {
                    var age = it.Struck < 0 ? -1 : tick - it.Struck;
                    quad[0] = At(g, it.S - 0.7f, lane - 0.7f, 0.01f);
                    quad[1] = At(g, it.S + 0.7f, lane - 0.7f, 0.01f);
                    quad[2] = At(g, it.S + 0.7f, lane + 0.7f, 0.01f);
                    quad[3] = At(g, it.S - 0.7f, lane + 0.7f, 0.01f);
                    if (age < 0)
                    {
                        if (((tick >> 2) & 1) != 0) FillPoly(quad, Fog(new Rgb(150, 90, 255), d));
                    }
                    else
                    {
                        FillPoly(quad, Fog(((tick >> 1) & 1) != 0 ? new Rgb(200, 160, 255) : new Rgb(90, 50, 180), d));
                        var b = At(g, it.S, lane, 0);
                        if (age < 10 && b.Z > Near)
                        {
                            var (bx, by) = Project(b);
                            float x = bx + random.NextSingle() * 8 - 4, y = -2;
                            for (var i = 0; i < 6; i++)
                            {
                                var nx = i == 5 ? bx : x + random.NextSingle() * 6 - 3;
                                var ny = y + (by - y) / (6 - i);
                                Line(x, y, nx, ny, White);
                                Line(x + 1, y, nx + 1, ny, new Rgb(150, 100, 255), 0.6f);
                                x = nx;
                                y = ny;
                            }
                        }
                    }
                    break;
                }
                case ItemKind.Spark or ItemKind.Gem:
                {
                    var c = At(g, it.S, lane, it.H + MathF.Sin(tick * 0.15f + it.S) * 0.08f);
                    if (c.Z < Near) break;
                    var (sx, sy) = Project(c);
                    var k = fx / c.Z;
                    var f = FogK(c.Z);
                    var col = it.Kind == ItemKind.Gem ? (((tick >> 3) & 1) != 0 ? new Rgb(120, 240, 255) : new Rgb(220, 255, 255)) : Spark;
                    if (it.Kind == ItemKind.Gem || k > 5.5f)
                    {
                        Add(sx, sy - 1, col, f);
                        Add(sx - 1, sy, col, f);
                        Add(sx + 1, sy, col, f);
                        Add(sx, sy + 1, col, f);
                        Add(sx, sy, White, f);
                    }
                    else if (k > 2.2f)
                    {
                        Add(sx, sy, col, f);
                        Add(sx, sy - 1, col, f * 0.5f);
                    }
                    else Add(sx, sy, col, f * 0.8f);
                    break;
                }
                case ItemKind.Gate:
                {
                    var bar = ((tick >> 3) & 1) != 0 ? dc : dc.Mix(White, 0.4f);
                    Box(g, it.S, it.S + 0.4f, -Segment.Half - 0.6f, -Segment.Half - 0.2f, 0, 3.4f, dc * 0.5f, dc * 0.35f, dc);
                    Box(g, it.S, it.S + 0.4f, Segment.Half + 0.2f, Segment.Half + 0.6f, 0, 3.4f, dc * 0.5f, dc * 0.35f, dc);
                    Box(g, it.S, it.S + 0.4f, -Segment.Half - 0.6f, Segment.Half + 0.6f, 3.0f, 3.5f, bar, dc * 0.4f, dc);
                    break;
                }
            }
        }
    }

    private void DrawRunner(V3 rc)
    {
        if (rc.Z < Near) return;
        var r = run;
        var (fxp, fyp) = Project(rc);
        var sx = (int)MathF.Round(fxp);
        var sy = (int)MathF.Round(fyp);
        if (!r.Falling && r.Seg.HasGround(r.S, r.U))
        {
            var (wx, wz) = r.Seg.World(r.S, r.U);
            var (gx, gy) = Project(ToCam(r, wx, 0, wz));
            for (var i = -2; i <= 2; i++) Blend((int)MathF.Round(gx) + i, (int)MathF.Round(gy), Black, 0.6f);
        }
        if (r.Dying || r.Cover > 0 && ((tick >> 2) & 1) != 0) return;
        var hot = r.FlareLeft > 0;
        var hood = hot ? new Rgb(255, 240, 200) : new Rgb(40, 215, 190);
        var jacket = hot ? new Rgb(255, 200, 120) : new Rgb(22, 140, 130);
        Rgb pants = new(44, 50, 86), shoe = new(225, 228, 240);
        var fade = r.Falling ? Math.Clamp(1 + r.Y / 3, 0.2f, 1) : 1;
        void R(int x, int y, int w, int h, Rgb c) => Rect(x, y, w, h, c * fade);
        int lampY;
        if (r.SlideLeft > 0 && r.Y <= 0)
        {
            R(sx - 1, sy - 6, 3, 2, hood);
            R(sx - 2, sy - 4, 5, 2, jacket);
            R(sx - 1, sy - 4, 3, 1, Lamp);
            R(sx - 3, sy - 2, 2, 2, pants);
            R(sx + 2, sy - 2, 2, 2, pants);
            R(sx - 3, sy - 1, 1, 1, shoe);
            R(sx + 3, sy - 1, 1, 1, shoe);
            lampY = sy - 4;
        }
        else
        {
            var p = (int)(r.Dist / 0.95f) % 4;
            var air = r.Y > 0.05f;
            R(sx - 1, sy - 13, 3, 3, hood);
            R(sx, sy - 13, 1, 1, hood * 0.7f);
            R(sx - 2, sy - 10, 5, 5, jacket);
            R(sx - 1, sy - 9, 3, 3, new Rgb(120, 70, 20));
            R(sx, sy - 8, 1, 1, new Rgb(255, 230, 160));
            var arm = air ? -1 : p < 2 ? 0 : 1;
            R(sx - 3, sy - 9 + arm, 1, 3, jacket);
            R(sx + 3, sy - 9 - arm, 1, 3, jacket);
            if (air)
            {
                R(sx - 2, sy - 5, 2, 3, pants);
                R(sx + 1, sy - 5, 2, 3, pants);
                R(sx - 2, sy - 3, 2, 1, shoe);
                R(sx + 1, sy - 3, 2, 1, shoe);
            }
            else
            {
                int a = p % 2 == 1 ? 5 : 4, b = p % 2 == 1 ? 4 : 5;
                R(sx - 2, sy - 5, 2, a, pants);
                R(sx + 1, sy - 5, 2, b, pants);
                R(sx - 2, sy - 6 + a, 2, 1, shoe);
                R(sx + 1, sy - 6 + b, 2, 1, shoe);
            }
            lampY = sy - 8;
        }
        // The lamp on their back glows.
        for (var dy = -3; dy <= 3; dy++)
        for (var dx = -3; dx <= 3; dx++)
        {
            var dd = MathF.Sqrt(dx * dx + dy * dy);
            if (dd > 3.5f) continue;
            Add(sx + dx, lampY + dy, hot ? new Rgb(255, 200, 120) : Lamp, (hot ? 0.35f : 0.16f) * (1 - dd / 3.6f) * fade);
        }
    }

    private void DrawEffects()
    {
        foreach (var p in particles) Add(p.X, p.Y, p.C, (float)p.Life / p.Max);
        foreach (var g in rings)
            for (var a = 0f; a < MathF.Tau; a += 0.12f)
                Add(g.X + MathF.Cos(a) * g.R, g.Y + MathF.Sin(a) * g.R * 0.5f, g.Color, g.Life / 22f);
        if (run.FlareLeft > 0)
            for (uint i = 0; i < 10; i++)
            {
                var a = Rng.Hash((uint)tick >> 1, i) / 4294967296f * MathF.Tau;
                var r0 = 6 + Rng.Hash(i, (uint)tick) % 20;
                var len = 6 + Rng.Hash((uint)tick, i, 4) % 10;
                Line(cx + MathF.Cos(a) * r0, Horizon + 8 + MathF.Sin(a) * r0, cx + MathF.Cos(a) * (r0 + len), Horizon + 8 + MathF.Sin(a) * (r0 + len), new Rgb(255, 190, 110), 0.35f);
            }
        if (run.Heat > 0)
        {
            // The blackout behind you: the bottom of the screen goes dark and the edges burn.
            var k = run.Heat * (0.75f + 0.25f * MathF.Sin(tick * 0.25f));
            for (var y = 46; y < 64; y++)
            {
                var t = (y - 46) / 18f * k;
                for (var x = 0; x < Width; x++) Blend(x, y, new Rgb(6, 0, 0), t * 0.85f);
            }
            for (var y = 0; y < 64; y++)
            {
                Add(0, y, new Rgb(255, 30, 10), 0.5f * k);
                Add(Width - 1, y, new Rgb(255, 30, 10), 0.5f * k);
            }
        }
        if (Brownout > 0)
            for (var i = 0; i < fb.Length; i++) fb[i] *= 0.35f;
        if (Flash > 0)
            for (var i = 0; i < fb.Length; i++) fb[i] += Flash * 9;
    }

    /// <summary>Floating words (PERFECT, CRASH...), drawn by the game after its HUD.</summary>
    public void DrawPops()
    {
        foreach (var p in pops) TextCentered((int)MathF.Round(p.Y), p.Text, p.Life < 12 ? p.Color * (p.Life / 12f) : p.Color);
    }

    private sealed class BufferDisplay : IDisplay
    {
        private readonly Scene scene;

        public BufferDisplay(Scene scene)
        {
            this.scene = scene;
        }

        public int Width => scene.Width;
        public int Height => 64;
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void SetPixel(int x, int y, Color color) => scene.Set(x, y, new Rgb(color.R, color.G, color.B));
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) => scene.Line(x0, y0, x1, y1, new Rgb(color.R, color.G, color.B));

        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
        {
            for (var j = 0; j < height; j++)
            for (var i = 0; i < width; i++)
            {
                var edge = i == 0 || j == 0 || i == width - 1 || j == height - 1;
                if (edge) SetPixel(x + i, y + j, color);
                else if (fillColor is { } f) SetPixel(x + i, y + j, f);
            }
        }
    }
}
