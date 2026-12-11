using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace MetroRush.Bits;

/// <summary>
/// Draws a run as a lit 3D scene: one ray per LED into a bending tunnel, an elevated line over a
/// night city, or a tiled station. Wall lamps light what they reach, distance fades to fog (lamps,
/// headlights and hazards cut through it), bright pixels bloom, and the result is tone-mapped to the
/// panel. Effects live in screen space; text is drawn after tone mapping so it stays crisp.
/// </summary>
public sealed class View
{
    public const int W = 64, H = 64;
    private const float F = 30, Hor = 14, CamH = 3.0f, Back = 4.0f, ZMax = 72, Lane = Run.LaneWidth;
    private const int Floor = 1, Wall = 2, Ceil = 3, Para = 4, Ground = 5, Plat = 6, Pillar = 7, Portal = 8, Post = 9;

    private static readonly float[][] Amb = { new[] { 0.09f, 0.095f, 0.11f }, new[] { 0.14f, 0.16f, 0.2f }, new[] { 0.42f, 0.43f, 0.42f } };
    private static readonly float[][] LampCol = { new[] { 1.0f, 0.78f, 0.5f }, new[] { 1.0f, 0.6f, 0.25f } };
    private static readonly float[][] FogCol = { new[] { 0.02f, 0.024f, 0.034f }, new[] { 0.05f, 0.07f, 0.09f }, new[] { 0.08f, 0.08f, 0.08f } };
    private static readonly float[] FogDensity = { 0.04f, 0.017f, 0.024f };
    private static readonly float[] Weights = { 1 / 28f, 3 / 28f, 6 / 28f, 8 / 28f, 6 / 28f, 3 / 28f, 1 / 28f };

    private readonly float[] buf = new float[W * H * 3], tmp = new float[W * H * 3], blur = new float[W * H * 3];
    private readonly float[] outBuf = new float[W * H * 3];
    private readonly Random random = new(11);
    private readonly List<Particle> particles = new();
    private readonly List<(string Text, Color Color, float Y, float Life)> pops = new();
    private readonly List<Thing> haz = new(), oncoming = new(), trains = new();
    private Vis[] vis = new Vis[64];
    private int visCount;
    private readonly float[] lt = new float[3];
    private readonly float[] flash = new float[3];
    private Run run = null!;
    private float time, camX, shake, red, white;
    private float sr, sg, sb; // the last shading result

    /// <summary>Draws text into the finished frame.</summary>
    public IDisplay Display { get; }

    public View() => Display = new TextLayer(this);

    private struct Particle
    {
        public float X, Y, Vx, Vy, G, Life, Max, R, Gr, B;
        public bool Streak;
    }

    private struct Vis
    {
        public Thing O;
        public float Cx, Cy, X0, X1, Y0, Y1, Za, Zb, Sx0, Sx1, Sy0, Sy1, Spin;
    }

    // ---------- effects ----------

    public (float X, float Y) RunnerScreen(Run r) => (32 + F * (r.X - camX) / Back, Hor + F * (CamH - r.Lift) / Back);

    private void Spark(float x, float y, float vx, float vy, float r, float g, float b, float life, float grav = 0.08f) =>
        particles.Add(new Particle { X = x, Y = y, Vx = vx, Vy = vy, R = r, Gr = g, B = b, Life = life, Max = life, G = grav });

    private float Rnd() => random.NextSingle();

    public void Pop(string text, Color color, float y = 26) => pops.Add((text, color, y, 0.9f));

    /// <summary>Turns a tick's events into effects.</summary>
    public void React(Run r)
    {
        var (x, y) = RunnerScreen(r);
        foreach (var e in r.Events)
            switch (e)
            {
                case RunEvent.Lane:
                    for (var i = 0; i < 4; i++) Spark(x, y, (r.Lane > r.LastLane ? -1 : 1) * (0.3f + Rnd() * 0.5f), -Rnd() * 0.6f, 1.4f, 0.7f, 0.25f, 0.35f);
                    break;
                case RunEvent.Land:
                    for (var i = 0; i < 6; i++) Spark(x + (Rnd() - 0.5f) * 4, y, (Rnd() - 0.5f) * 0.8f, -Rnd() * 0.4f, 0.5f, 0.48f, 0.45f, 0.3f, 0.04f);
                    break;
                case RunEvent.Coin:
                    flash[r.CoinLane + 1] = 1;
                    for (var i = 0; i < 3; i++)
                    {
                        var a = Rnd() * MathF.Tau;
                        Spark(x + MathF.Cos(a) * 2, y - 7 * r.CoinY, MathF.Cos(a) * 0.6f, MathF.Sin(a) * 0.4f + 0.2f, 1.4f, 1.0f, 0.25f, 0.18f, 0.02f);
                    }
                    break;
                case RunEvent.Near:
                    Pop("+" + Run.NearBonus, Color.FromArgb(220, 235, 255), 30);
                    for (var i = 0; i < 8; i++)
                        Spark(32 + r.NearSide * (14 + Rnd() * 16), 12 + Rnd() * 36, r.NearSide * (1.5f + Rnd()), 0, 1.3f, 1.4f, 1.6f, 0.22f, 0);
                    break;
                case RunEvent.Crash:
                case RunEvent.Out:
                    shake = 0.45f;
                    red = 1;
                    white = 0.6f;
                    for (var i = 0; i < 26; i++)
                    {
                        float a = Rnd() * MathF.Tau, v = 0.4f + Rnd() * 1.6f;
                        var hot = Rnd() < 0.5f;
                        Spark(x, y - 8, MathF.Cos(a) * v, MathF.Sin(a) * v - 0.6f, 2, hot ? 0.9f : 0.35f, hot ? 0.3f : 0.2f, 0.5f + Rnd() * 0.4f);
                    }
                    break;
                case RunEvent.Section:
                    Pop(Track.Names[r.Section], Color.FromArgb(255, 205, 80), 20);
                    break;
            }
    }

    /// <summary>Moves effects on by dt seconds (game time, so slow motion slows them too).</summary>
    public void Step(Run r, float dt)
    {
        time += dt;
        camX += (r.X * 0.6f - camX) * MathF.Min(1, dt * 7);
        var k = dt * 60;
        for (var i = particles.Count - 1; i >= 0; i--)
        {
            var p = particles[i];
            p.X += p.Vx * k;
            p.Y += p.Vy * k;
            p.Vy += p.G * k;
            p.Life -= dt;
            if (p.Life <= 0) particles.RemoveAt(i);
            else particles[i] = p;
        }
        for (var i = pops.Count - 1; i >= 0; i--)
        {
            var p = pops[i];
            p.Y -= dt * 14;
            p.Life -= dt;
            if (p.Life <= 0) pops.RemoveAt(i);
            else pops[i] = p;
        }
        red = MathF.Max(0, red - dt * 2.2f);
        white = MathF.Max(0, white - dt * 3);
        shake = MathF.Max(0, shake - dt);
        for (var i = 0; i < 3; i++) flash[i] = MathF.Max(0, flash[i] - dt * 2.2f);
        if (r.Out) return;
        if (r.Sliding && Rnd() < 0.25f)
        {
            var (x, y) = RunnerScreen(r);
            Spark(x + (Rnd() - 0.5f) * 3, y, (Rnd() - 0.5f) * 0.8f, -0.1f - Rnd() * 0.25f, 1.2f, 0.6f, 0.2f, 0.18f);
        }
        if (r.Speed > 14 && Rnd() < (r.Speed - 13) / 9)
        {
            float a = Rnd() * MathF.Tau, rad = 22 + Rnd() * 8;
            particles.Add(new Particle
            {
                X = 32 + MathF.Cos(a) * rad, Y = Hor + MathF.Sin(a) * rad * 0.8f, Vx = MathF.Cos(a) * 1.6f, Vy = MathF.Sin(a) * 1.3f,
                R = 0.16f, Gr = 0.18f, B = 0.22f, Life = 0.2f, Max = 0.25f, Streak = true,
            });
        }
    }

    // ---------- the scene ----------

    private static int Solid(float u, float y, float s, int t)
    {
        var au = MathF.Abs(u);
        if (t == Track.Tunnel)
        {
            if (y < 0) return Floor;
            if (y > 9) return 0;
            if (au > 3.2f) return Wall;
            var q = u / 3.2f;
            return y > 2.3f + 1.6f * MathF.Sqrt(1 - q * q) ? Ceil : 0;
        }
        if (t == Track.Elevated)
        {
            if (au < 3.0f) return y < 0 ? Floor : 0;
            if (au < 3.25f)
            {
                if (y < 0.55f) return Para;
                if (y < 3.0f && au > 3.08f && Track.Fr(s / 16) < 0.012f) return Post;
                return 0;
            }
            return y < -9 ? Ground : 0;
        }
        if (y > 9) return 0;
        if (y > 4.4f) return Ceil;
        if (au > 5.6f) return Wall;
        if (au < 2.3f) return y < 0 ? Floor : 0;
        if (y < 1.0f) return Plat;
        if (au > 3.7f && au < 4.1f && Track.Fr(s / 6) < 0.075f) return Pillar;
        return 0;
    }

    /// <summary>A lower bound on how far (u, y) is from any surface of the section's cross-section.</summary>
    private static float Clear(float u, float y, int t)
    {
        var au = MathF.Abs(u);
        if (t == Track.Tunnel)
        {
            var q = MathF.Min(1, au / 3.2f);
            return MathF.Min(MathF.Min(y, 3.2f - au), 0.55f * (2.3f + 1.6f * MathF.Sqrt(1 - q * q) - y));
        }
        if (t == Track.Elevated)
        {
            if (au < 2.6f) return MathF.Min(y, 2.6f - au + 0.05f);
            if (au > 3.4f) return MathF.Min(y + 9, au - 3.3f);
            return 0.05f;
        }
        if (au < 2.3f && y < 1) return MathF.Min(MathF.Min(y, 2.3f - au), 4.4f - y);
        if (au < 3.5f && y >= 1) return MathF.Min(MathF.Min(y - 1, 3.6f - au), MathF.Min(4.4f - y, y < 1.1f ? 0.05f : 9));
        return 0.06f;
    }

    private float Flicker(int k, int t)
    {
        if (t != Track.Tunnel || Track.Hash(k, 3) > 0.12f) return 1;
        return Track.Hash(k, (int)MathF.Floor(time * 9)) > 0.35f ? 1 : 0.06f;
    }

    private void LampLight(float u, float y, float s, float nx, float ny, float nz, int t)
    {
        var a = Amb[t];
        float r = a[0], g = a[1], b = a[2];
        if (t != Track.Station)
        {
            float sp = t == Track.Elevated ? 16 : 9, intensity = t == Track.Elevated ? 3.8f : 3.1f;
            var c = LampCol[t];
            var k0 = (int)MathF.Floor(s / sp);
            for (var k = k0 - 1; k <= k0 + 2; k++)
            {
                var side = (k & 1) != 0 ? 1 : -1;
                float lu = side * (t == Track.Elevated ? 2.7f : 2.95f), ly = t == Track.Elevated ? 3.0f : 2.6f, ls = k * sp;
                float du = lu - u, dy = ly - y, ds = ls - s, d2 = du * du + dy * dy + ds * ds;
                var nl = (du * nx + dy * ny + ds * nz) / MathF.Sqrt(d2 + 1e-4f);
                if (nl <= 0) continue;
                var f = Flicker(k, t) * intensity * (0.3f + 0.7f * nl) / (1 + d2 * 0.32f);
                r += f * c[0];
                g += f * c[1];
                b += f * c[2];
            }
        }
        foreach (var o in oncoming)
        {
            var ahead = o.S0 - s;
            if (ahead < 0 || ahead > 45) continue;
            var lat = u - o.Lane * Lane;
            var w = MathF.Exp(-lat * lat * 1.6f) * 2.2f / (1 + ahead * ahead * 0.012f) * (ny > 0.5f ? 1 : 0.45f);
            r += w * 0.95f;
            g += w * 0.95f;
            b += w;
        }
        lt[0] = r;
        lt[1] = g;
        lt[2] = b;
    }

    private float ShadeWorld(int m, float u, float y, float s, int t)
    {
        float ar = 0.2f, ag = 0.2f, ab = 0.2f, er = 0, eg = 0, eb = 0, nx = 0, ny = 1, nz = 0;
        var au = MathF.Abs(u);
        switch (m)
        {
            case Floor:
            {
                var n = Track.Hash((int)MathF.Floor(u * 9), (int)MathF.Floor(s * 9)) * 0.06f;
                if (t == Track.Elevated) (ar, ag, ab) = (0.17f + n, 0.17f + n, 0.18f + n);
                else if (t == Track.Station) (ar, ag, ab) = (0.08f + n, 0.08f + n, 0.085f + n);
                else (ar, ag, ab) = (0.13f + n, 0.11f + n, 0.1f + n);
                var li = (int)MathF.Round(u / Lane);
                var lu = u - li * Lane;
                if (Math.Abs(li) <= 1)
                {
                    if (MathF.Abs(lu) < 0.62f && Track.Fr(s / 0.7f) < 0.32f) (ar, ag, ab) = (0.2f, 0.15f, 0.11f);
                    if (MathF.Abs(MathF.Abs(lu) - 0.38f) < 0.055f)
                    {
                        (ar, ag, ab) = (0.34f, 0.36f, 0.4f);
                        var sh = run.Speed / Run.MaxSpeed * 0.25f;
                        er += sh * 0.4f;
                        eg += sh * 0.45f;
                        eb += sh * 0.55f;
                        // The rails of a lane with a train coming down it pulse blue.
                        foreach (var o in oncoming)
                        {
                            if (o.Lane != li) continue;
                            var d = o.S0 - run.Dist;
                            if (d <= 0 || d >= 110) continue;
                            var p = (1 - d / 110) * (0.6f + 0.4f * MathF.Sin(time * 18)) * 0.9f;
                            er += p * 0.55f;
                            eg += p * 0.7f;
                            eb += p * 1.2f;
                        }
                    }
                    var fl = flash[li + 1];
                    if (fl > 0 && MathF.Abs(lu) < 0.42f)
                    {
                        var k = s - run.Dist;
                        if (k > -2 && k < 35)
                        {
                            var p = fl * fl * (1 - MathF.Max(0, k) / 35) * 0.08f;
                            er += p * 1.2f;
                            eg += p * 0.85f;
                            eb += p * 0.2f;
                        }
                    }
                }
                // Warning strips just before hurdles (red: jump) and gates (amber: slide).
                foreach (var h in haz)
                {
                    float hl = u - h.Lane * Lane, before = h.S0 - s;
                    if (MathF.Abs(hl) >= 0.55f || before <= 0.3f || before >= 4 || Track.Fr((before + MathF.Abs(hl) * 0.8f) / 0.9f) >= 0.45f) continue;
                    var p = 0.55f + 0.45f * MathF.Sin(time * 12);
                    if (h.K == Kind.Hurdle) { er += 0.9f * p; eg += 0.12f * p; eb += 0.08f * p; }
                    else { er += 0.85f * p; eg += 0.6f * p; eb += 0.05f * p; }
                }
                float du = u - run.X, dz = s - run.Dist, lift = run.Lift, sz = 1 + lift * 0.4f;
                if (du * du / (0.2f * sz) + dz * dz / (0.12f * sz) < 1)
                {
                    var k = 0.35f + 0.35f * lift / 1.3f;
                    ar *= k; ag *= k; ab *= k;
                }
                foreach (var o in trains)
                {
                    var lat = MathF.Abs(u - o.Lane * Lane);
                    if (lat >= 0.9f || s <= o.S0 - 0.5f || s >= o.S0 + o.Len + 0.5f) continue;
                    var k = 0.25f + 0.75f * MathF.Min(1, (lat - 0.58f) / 0.32f + 0.2f);
                    ar *= k; ag *= k; ab *= k;
                }
                if (t == Track.Tunnel)
                {
                    var k = MathF.Min(1, (3.2f - au) / 0.9f + 0.35f);
                    ar *= k; ag *= k; ab *= k;
                }
                break;
            }
            case Wall:
                nx = -MathF.Sign(u);
                ny = 0;
                if (t == Track.Tunnel)
                {
                    var grout = Track.Fr(s / 0.55f) < 0.1f || Track.Fr(y / 0.3f) < 0.12f;
                    var soot = MathF.Min(1, 0.35f + y / 2.4f);
                    (ar, ag, ab) = (0.36f * soot, 0.35f * soot, 0.31f * soot);
                    if (grout) { ar *= 0.45f; ag *= 0.45f; ab *= 0.45f; }
                    if (y > 1.15f && y < 1.42f) (ar, ag, ab) = (0.06f, 0.33f, 0.3f);
                    if (MathF.Abs(y - 1.78f) < 0.035f || MathF.Abs(y - 1.9f) < 0.03f) (ar, ag, ab) = (0.04f, 0.04f, 0.04f);
                    var k = (int)MathF.Round(s / 9);
                    var side = (k & 1) != 0 ? 1 : -1;
                    if (MathF.Sign(u) == side && MathF.Abs(s - k * 9) < 0.32f && MathF.Abs(y - 2.6f) < 0.16f)
                    {
                        var f = Flicker(k, Track.Tunnel) * 3;
                        er += f; eg += f * 0.8f; eb += f * 0.52f;
                    }
                }
                else
                {
                    var grout = Track.Fr(s / 0.4f) < 0.08f || Track.Fr(y / 0.25f) < 0.1f;
                    (ar, ag, ab) = (0.62f, 0.6f, 0.55f);
                    if (grout) { ar *= 0.6f; ag *= 0.6f; ab *= 0.6f; }
                    if (y > 2.0f && y < 2.7f)
                    {
                        (ar, ag, ab) = (0.72f, 0.56f, 0.12f);
                        if (Track.Fr(s / 30) < 0.35f && y > 2.15f && y < 2.55f)
                        {
                            (ar, ag, ab) = (0.08f, 0.08f, 0.08f);
                            if (Track.Hash((int)MathF.Floor(s * 3), (int)MathF.Floor(y * 12)) < 0.45f) { er += 0.9f; eg += 0.9f; eb += 0.85f; }
                        }
                    }
                }
                break;
            case Ceil:
                ny = -1;
                nx = -u * 0.25f;
                if (t == Track.Station)
                {
                    (ar, ag, ab) = (0.25f, 0.25f, 0.26f);
                    if (MathF.Abs(au - 3.6f) < 0.12f && Track.Fr(s / 5) < 0.75f) { er += 2.4f; eg += 2.5f; eb += 2.6f; }
                }
                else
                {
                    var rib = Track.Fr(s / 3) < 0.09f;
                    ar = ag = rib ? 0.2f : 0.12f;
                    ab = ar * 1.08f;
                }
                break;
            case Para:
                nx = -MathF.Sign(u) * 0.6f;
                ny = 0.8f;
                (ar, ag, ab) = (0.3f, 0.3f, 0.31f);
                if (Track.Fr(s / 4) < 0.04f) { ar *= 0.5f; ag *= 0.5f; ab *= 0.5f; }
                break;
            case Post:
                nx = -MathF.Sign(u);
                ny = 0;
                (ar, ag, ab) = (0.2f, 0.2f, 0.22f);
                if (y > 2.7f) { er += 3; eg += 1.9f; eb += 0.7f; }
                break;
            case Ground:
            {
                ar = ag = ab = 0.03f;
                float gx = Track.Fr(u / 9), gz = Track.Fr(s / 13);
                if (gx < 0.1f || gz < 0.08f)
                {
                    ar = 0.06f;
                    er += 0.32f; eg += 0.18f; eb += 0.05f;
                    if (Track.Hash((int)MathF.Floor(u * 2), (int)MathF.Floor(s * 2 - time * 6)) > 0.93f) { er += 1.2f; eg += 1.0f; eb += 0.8f; }
                }
                else if (Track.Hash((int)MathF.Floor(u / 1.5f), (int)MathF.Floor(s / 1.5f)) > 0.8f) { er += 0.25f; eg += 0.18f; eb += 0.08f; }
                break;
            }
            case Plat:
                (ar, ag, ab) = (0.34f, 0.33f, 0.31f);
                if (y > 0.95f)
                {
                    if (au < 2.55f) (ar, ag, ab) = (0.9f, 0.7f, 0.1f);
                }
                else
                {
                    nx = -MathF.Sign(u);
                    ny = 0;
                    (ar, ag, ab) = (0.18f, 0.18f, 0.18f);
                }
                break;
            case Pillar:
                nx = 0; ny = 0; nz = -1;
                (ar, ag, ab) = (0.12f, 0.38f, 0.34f);
                if (Track.Fr(y / 0.3f) < 0.1f) { ar *= 0.5f; ag *= 0.5f; ab *= 0.5f; }
                break;
            case Portal:
            {
                nx = 0; ny = 0; nz = -1;
                var brick = Track.Fr(y / 0.35f) < 0.1f || Track.Fr(u / 0.8f + ((int)MathF.Floor(y / 0.35f) & 1) * 0.5f) < 0.06f;
                (ar, ag, ab) = (0.22f, 0.2f, 0.19f);
                if (brick) { ar *= 0.5f; ag *= 0.5f; ab *= 0.5f; }
                break;
            }
        }
        LampLight(u, y, s, nx, ny, nz, t);
        sr = ar * lt[0] + er;
        sg = ag * lt[1] + eg;
        sb = ab * lt[2] + eb;
        return er + eg + eb;
    }

    private float Sky(float dx, float dy, float heading, int t)
    {
        if (t != Track.Elevated)
        {
            (sr, sg, sb) = (FogCol[t][0], FogCol[t][1], FogCol[t][2]);
            return 0;
        }
        float a = MathF.Atan(dx) + heading, e = MathF.Atan(dy);
        var col = (int)MathF.Floor(a * 26);
        var bh = -0.03f + Track.Hash(col, 7) * Track.Hash(col, 9) * 0.3f;
        if (e < bh)
        {
            (sr, sg, sb) = (0.018f, 0.022f, 0.03f);
            int wx = (int)MathF.Floor(a * 150), wy = (int)MathF.Floor(e * 95);
            if ((wx & 1) != 0 && (wy & 1) != 0 && Track.Hash(wx, wy) < 0.22f)
            {
                var w = Track.Hash(wx + 3, wy);
                sr += 0.45f * w + 0.1f; sg += 0.3f * w + 0.07f; sb += 0.12f;
                return 1;
            }
            if (e > bh - 0.012f && Track.Hash(col, 2) < 0.3f && (int)MathF.Floor(a * 300) % 6 == 0)
            {
                sr += 1.4f; sg += 0.1f; sb += 0.1f;
                return 1;
            }
            return 0;
        }
        var g = MathF.Max(0, 1 - e * 5);
        (sr, sg, sb) = (0.008f + 0.16f * g * g, 0.022f + 0.08f * g * g, 0.05f + 0.04f * g * g);
        if (Track.Hash((int)MathF.Floor(a * 220), (int)MathF.Floor(e * 220)) > 0.996f) { sr += 0.6f; sg += 0.6f; sb += 0.7f; }
        var md = MathF.Sqrt((a - 0.5f) * (a - 0.5f) + (e - 0.32f) * (e - 0.32f));
        if (md < 0.045f) { sr += 1.2f; sg += 1.15f; sb += 1.0f; }
        else if (md < 0.12f)
        {
            var k = (0.12f - md) * 1.2f;
            sr += k * 0.5f; sg += k * 0.55f; sb += k * 0.6f;
        }
        return 0;
    }

    private float ShadeThing(Thing o, float lx, float ly, float lz, int face, float u, float yw, float s, int t)
    {
        float ar, ag, ab, er = 0, eg = 0, eb = 0, nx = 0, ny = 0, nz = -1;
        if (face == 0) { nx = lx < 0 ? -1 : 1; nz = 0; }
        else if (face == 1) { ny = 1; nz = 0; }
        switch (o.K)
        {
            case Kind.Train:
            {
                var onc = o.Oncoming;
                (ar, ag, ab) = onc ? (0.46f, 0.48f, 0.5f) : (0.32f, 0.35f, 0.4f);
                if (ly > 0.85f && ly < 1.0f) (ar, ag, ab) = onc ? (0.1f, 0.62f, 0.5f) : (0.75f, 0.22f, 0.15f);
                if (face == 2)
                {
                    if (ly > 1.35f && ly < 2.2f && MathF.Abs(lx) < 0.45f)
                    {
                        (ar, ag, ab) = (0.04f, 0.05f, 0.07f);
                        if (onc) { er += 0.2f; eg += 0.25f; eb += 0.3f; }
                    }
                    if (ly > 2.3f && ly < 2.5f && MathF.Abs(lx) < 0.35f) { er += 0.9f; eg += 0.55f; eb += 0.1f; }
                    float lxa = MathF.Abs(lx) - 0.36f, lyd = ly - 0.55f;
                    if (lxa * lxa + lyd * lyd < (onc ? 0.02f : 0.03f))
                    {
                        if (onc) { er += 4; eg += 3.8f; eb += 3.4f; }
                        else { er += 3.2f; eg += 0.2f; eb += 0.12f; }
                    }
                    if (!onc && ly > 2.55f && ly < 2.65f) { er += 0.9f; eg += 0.08f; eb += 0.05f; }
                    if (MathF.Abs(lx) > 0.5f)
                    {
                        er += onc ? 0.12f : 0.18f; eg += onc ? 0.14f : 0.06f; eb += onc ? 0.16f : 0.04f;
                    }
                }
                else if (face == 0)
                {
                    var wz = Track.Fr(lz / 2.4f);
                    if (ly > 1.4f && ly < 2.0f && wz > 0.3f && wz < 0.75f)
                    {
                        (ar, ag, ab) = (0.05f, 0.06f, 0.07f);
                        er += onc ? 0.26f : 0.22f; eg += onc ? 0.3f : 0.17f; eb += onc ? 0.34f : 0.09f;
                    }
                    if (Track.Fr(lz / 6) < 0.03f) { ar *= 0.5f; ag *= 0.5f; ab *= 0.5f; }
                }
                else { ar *= 0.7f; ag *= 0.7f; ab *= 0.7f; }
                break;
            }
            case Kind.Hurdle:
            {
                var stripe = Track.Fr((lx + ly) / 0.35f) < 0.5f;
                (ar, ag, ab) = stripe ? (0.85f, 0.18f, 0.12f) : (0.8f, 0.78f, 0.74f);
                if (face == 2)
                {
                    er += stripe ? 0.75f : 0.55f; eg += stripe ? 0.12f : 0.52f; eb += stripe ? 0.08f : 0.48f;
                }
                if (ly > 0.72f) { er += 1.4f; eg += 0.9f; eb += 0.2f; }
                if (face == 1) (ar, ag, ab) = (0.3f, 0.3f, 0.3f);
                if (ly > 0.78f && MathF.Abs(lx) < 0.09f && MathF.Sin(time * 10) > 0) { er += 3; eg += 0.4f; eb += 0.2f; }
                break;
            }
            case Kind.Gate:
            {
                var chev = Track.Fr((MathF.Abs(lx) + ly) / 0.3f) < 0.5f;
                (ar, ag, ab) = chev ? (0.9f, 0.7f, 0.08f) : (0.05f, 0.05f, 0.05f);
                if (face == 2 && chev) { er += 0.8f; eg += 0.6f; eb += 0.05f; }
                if (face != 2) (ar, ag, ab) = (0.25f, 0.25f, 0.25f);
                if (ly > 1.38f && MathF.Abs(lx) < 0.12f && MathF.Sin(time * 8 + 1.5f) > 0) { er += 2.6f; eg += 1.6f; eb += 0.2f; }
                break;
            }
            default:
                (ar, ag, ab) = (0.3f, 0.3f, 0.32f);
                break;
        }
        LampLight(u, yw, s, nx, ny, nz, t);
        sr = ar * lt[0] + er;
        sg = ag * lt[1] + eg;
        sb = ab * lt[2] + eb;
        return er + eg + eb;
    }

    // ---------- the frame ----------

    /// <summary>Renders the run, its effects and the runner into the frame, ready for text and Blit.</summary>
    public void Render(Run r, bool showRunner = true)
    {
        run = r;
        float camS = r.Dist - Back, kc = Track.Curve(camS), kv = Track.Hill(camS), heading = Track.Heading(camS);
        var camH = CamH + MathF.Sin(r.Dist * 1.9f) * 0.03f;
        var t0 = Track.TypeAt(r.Dist);
        var fogC = FogCol[t0];
        var fogD = FogDensity[t0];
        float shx = shake > 0 ? (Rnd() - 0.5f) * shake * 7 : 0, shy = shake > 0 ? (Rnd() - 0.5f) * shake * 5 : 0;
        haz.Clear();
        oncoming.Clear();
        trains.Clear();
        foreach (var o in r.Things)
        {
            if (o.K == Kind.Train && o.Oncoming && o.S0 > r.Dist - 15) oncoming.Add(o);
            if (o.K == Kind.Train && o.S0 - r.Dist < ZMax) trains.Add(o);
            if (o.K is Kind.Hurdle or Kind.Gate && !o.Hit && o.S0 > r.Dist - 1 && o.S0 - r.Dist < ZMax) haz.Add(o);
        }
        CollectVisible(r, camS, kc, kv, camH, shx, shy);

        var cX = camX;
        float akc = MathF.Abs(kc), akv = MathF.Abs(kv);
        for (var j = 0; j < H; j++)
        for (var i = 0; i < W; i++)
        {
            float dx = (i + 0.5f + shx - 32) / F, dy = (Hor - (j + 0.5f + shy)) / F;
            float adx = MathF.Abs(dx), ady = MathF.Abs(dy);
            float z = 0.4f, pz = z;
            var m = 0;
            while (z < ZMax)
            {
                var s = camS + z;
                var t = Track.TypeAt(s);
                float u = cX + dx * z - 0.5f * kc * z * z, y = camH + dy * z - 0.5f * kv * z * z;
                m = Solid(u, y, s, t);
                if (m != 0 || y > 9.5f) break;
                var stp = Clear(u, y, t) / (adx + ady + (akc + akv) * z + 1e-3f);
                stp = MathF.Min(MathF.Min(MathF.Max(stp, 0.04f + z * 0.012f), 2.5f), Track.NextBoundary(s) - s + 0.01f);
                pz = z;
                z += stp;
            }
            float tw = 1e9f, emis;
            var hitKind = 0; // 0 world or sky, 2 coin, 3 obstacle
            if (m != 0)
            {
                float lo = pz, hi = z;
                for (var k = 0; k < 6; k++)
                {
                    var mid = (lo + hi) / 2;
                    var s = camS + mid;
                    if (Solid(cX + dx * mid - 0.5f * kc * mid * mid, camH + dy * mid - 0.5f * kv * mid * mid, s, Track.TypeAt(s)) != 0) hi = mid;
                    else lo = mid;
                }
                z = hi;
                tw = z;
                var sh = camS + z;
                var tm = Track.TypeAt(sh);
                float u = cX + dx * z - 0.5f * kc * z * z, y = camH + dy * z - 0.5f * kv * z * z;
                m = Solid(u, y, sh, tm);
                // A surface met right at a section change is the face of the next section: a tunnel mouth.
                if (Track.TypeAt(camS + lo) != tm && m != Floor) m = Portal;
                emis = ShadeWorld(m == 0 ? Wall : m, u, y, sh, tm);
            }
            else emis = Sky(dx, dy, heading, Track.TypeAt(camS + MathF.Min(z, ZMax)));

            for (var v = 0; v < visCount; v++)
            {
                ref var vo = ref vis[v];
                if (i < vo.Sx0 || i > vo.Sx1 || j < vo.Sy0 || j > vo.Sy1) continue;
                if (vo.O.K == Kind.Coin)
                {
                    var sc = MathF.Max(0.25f, vo.Spin);
                    float ox = (cX - vo.Cx) / sc, oy = camH - (vo.O.Y + vo.Cy), oz = -vo.Za - 0.32f, ddx = dx / sc;
                    float a = ddx * ddx + dy * dy + 1, b = 2 * (ox * ddx + oy * dy + oz), c = ox * ox + oy * oy + oz * oz - 0.1024f;
                    var disc = b * b - 4 * a * c;
                    if (disc < 0) continue;
                    var tc = (-b - MathF.Sqrt(disc)) / (2 * a);
                    if (tc < 0.4f || tc >= tw) continue;
                    tw = tc;
                    float hx = ox + ddx * tc, hy = oy + dy * tc, hz = oz + tc;
                    var n = MathF.Max(0, (-hx * 0.5f + hy * 0.7f - hz * 0.5f) / 0.32f);
                    (sr, sg, sb) = (0.42f + 0.5f * n, 0.28f + 0.34f * n, 0.04f + 0.06f * n);
                    if (n > 0.9f) { sr += 0.25f; sg += 0.22f; sb += 0.12f; }
                    emis = 1;
                    hitKind = 2;
                    continue;
                }
                float tmin = vo.Za, tmax = MathF.Min(tw, vo.Zb);
                var face = 2;
                if (tmin < 0.4f) { tmin = 0.4f; face = -1; }
                if (tmin > tmax) continue;
                {
                    float t1 = (vo.X0 - cX) / dx, t2 = (vo.X1 - cX) / dx;
                    if (t1 > t2) (t1, t2) = (t2, t1);
                    if (t1 > tmin) { tmin = t1; face = 0; }
                    if (t2 < tmax) tmax = t2;
                }
                if (tmin > tmax) continue;
                if (MathF.Abs(dy) < 1e-6f)
                {
                    if (camH < vo.Y0 || camH > vo.Y1) continue;
                }
                else
                {
                    float t1 = (vo.Y0 - camH) / dy, t2 = (vo.Y1 - camH) / dy;
                    if (t1 > t2) (t1, t2) = (t2, t1);
                    if (t1 > tmin) { tmin = t1; face = 1; }
                    if (t2 < tmax) tmax = t2;
                }
                if (tmin > tmax || face < 0) continue;
                tw = tmin;
                float px = cX + dx * tmin, py = camH + dy * tmin, so = camS + tmin;
                emis = ShadeThing(vo.O, px - vo.Cx, py - vo.Cy, tmin - vo.Za, face, px - 0.5f * kc * tmin * tmin, py, so, Track.TypeAt(so));
                hitKind = 3;
            }

            // Fog: lit surfaces fade fully, while lights, hazards and coins cut through it.
            var ix = (j * W + i) * 3;
            if (tw > 1e8f && m == 0 && hitKind == 0)
            {
                buf[ix] = sr; buf[ix + 1] = sg; buf[ix + 2] = sb;
                continue;
            }
            var zf = MathF.Min(tw, ZMax);
            if (hitKind == 3)
            {
                var cf = MathF.Exp(-zf * fogD * 0.4f);
                buf[ix] = sr * cf + fogC[0] * (1 - cf);
                buf[ix + 1] = sg * cf + fogC[1] * (1 - cf);
                buf[ix + 2] = sb * cf + fogC[2] * (1 - cf);
                continue;
            }
            if (hitKind == 2)
            {
                var cf = MathF.Exp(-zf * fogD * 0.5f);
                buf[ix] = sr * cf; buf[ix + 1] = sg * cf; buf[ix + 2] = sb * cf;
                continue;
            }
            float f = MathF.Exp(-zf * fogD), fe = MathF.Exp(-zf * fogD * 0.35f);
            buf[ix] = sr * f + fogC[0] * (1 - f);
            buf[ix + 1] = sg * f + fogC[1] * (1 - f);
            buf[ix + 2] = sb * f + fogC[2] * (1 - f);
            if (emis > 0)
            {
                var g = (fe - f) * 0.5f;
                buf[ix] += sr * g; buf[ix + 1] += sg * g; buf[ix + 2] += sb * g;
            }
        }

        // A faint glint at each distant coin, so a coin line reads from far away.
        for (var v = 0; v < visCount; v++)
        {
            ref var vo = ref vis[v];
            if (vo.O.K != Kind.Coin) continue;
            var z = vo.Za + 0.32f;
            if (z < 6) continue;
            float px = 32 + F * (vo.Cx - cX) / z - shx, py = Hor - F * (vo.O.Y + vo.Cy - camH) / z - shy;
            var a = MathF.Min(1, 14 / z) * (0.55f + 0.45f * MathF.Sin(time * 9 + vo.O.S0 * 1.7f));
            Add(px, py, 0.5f, 0.34f, 0.06f, 0.5f * a + 0.2f);
        }
        if (showRunner) DrawRunner(r, cX);
        foreach (var p in particles)
        {
            var a = p.Life / p.Max;
            if (p.Streak)
                for (var q = 0; q < 3; q++) Add(p.X - p.Vx * q, p.Y - p.Vy * q, p.R, p.Gr, p.B, a * (1 - q / 3f));
            else Add(p.X, p.Y, p.R, p.Gr, p.B, a);
        }
        Bloom();
        if (red > 0 || white > 0)
            for (var j = 0; j < H; j++)
            for (var i = 0; i < W; i++)
            {
                var e = MathF.Max(MathF.Abs(i - 31.5f), MathF.Abs(j - 31.5f)) / 32;
                var ix = (j * W + i) * 3;
                buf[ix] += red * e * e * e * 0.45f + white * 0.18f;
                buf[ix + 1] += white * 0.16f;
                buf[ix + 2] += white * 0.14f;
            }
        for (var k = 0; k < buf.Length; k++) outBuf[k] = 255 * (1 - MathF.Exp(-2.1f * MathF.Max(0, buf[k])));
    }

    private void CollectVisible(Run r, float camS, float kc, float kv, float camH, float shx, float shy)
    {
        visCount = 0;
        foreach (var o in r.Things)
        {
            if (o.K == Kind.Coin && o.Got) continue;
            var coin = o.K == Kind.Coin;
            float z0 = o.S0 - camS, z1 = z0 + (coin ? 0 : o.Len);
            if (z1 < 0.4f || z0 > ZMax) continue;
            var zc = MathF.Max(z0, 0.4f);
            float cx = o.Lane * Lane + o.Xo + 0.5f * kc * zc * zc, cy = -0.5f * kv * zc * zc;
            float x0, x1, y0, y1, za = zc, zb = MathF.Max(z1, zc);
            if (coin)
            {
                if (z0 < 0.6f) continue;
                const float rad = 0.32f;
                (x0, x1, y0, y1, za, zb) = (cx - rad, cx + rad, o.Y + cy - rad, o.Y + cy + rad, z0 - rad, z0 + rad);
            }
            else (x0, x1, y0, y1) = (cx - o.W / 2, cx + o.W / 2, o.Y0 + cy, o.Y1 + cy);
            float sx0 = 99, sx1 = -99, sy0 = 99, sy1 = -99;
            foreach (var z in stackalloc[] { MathF.Max(za, 0.4f), zb })
            foreach (var x in stackalloc[] { x0, x1 })
            foreach (var y in stackalloc[] { y0, y1 })
            {
                float px = 32 + F * (x - camX) / z, py = Hor - F * (y - camH) / z;
                sx0 = MathF.Min(sx0, px); sx1 = MathF.Max(sx1, px);
                sy0 = MathF.Min(sy0, py); sy1 = MathF.Max(sy1, py);
            }
            if (visCount == vis.Length) Array.Resize(ref vis, vis.Length * 2);
            vis[visCount++] = new Vis
            {
                O = o, Cx = cx, Cy = cy, X0 = x0, X1 = x1, Y0 = y0, Y1 = y1, Za = za, Zb = zb,
                Sx0 = sx0 - 1 - shx, Sx1 = sx1 + 1 - shx, Sy0 = sy0 - 1 - shy, Sy1 = sy1 + 1 - shy,
                Spin = MathF.Abs(MathF.Cos(time * 4 + o.S0)),
            };
        }
    }

    private void Bloom()
    {
        for (var k = 0; k < buf.Length; k += 3)
        {
            var l = MathF.Max(buf[k], MathF.Max(buf[k + 1], buf[k + 2]));
            var f = l > 0.55f ? (l - 0.55f) / l : 0;
            tmp[k] = buf[k] * f; tmp[k + 1] = buf[k + 1] * f; tmp[k + 2] = buf[k + 2] * f;
        }
        BlurPass(tmp, blur, 3, W * 3);
        BlurPass(blur, tmp, W * 3, 3);
        for (var k = 0; k < buf.Length; k++) buf[k] += tmp[k] * 1.1f;
    }

    private static void BlurPass(float[] src, float[] dst, int step, int line)
    {
        for (var a = 0; a < 64; a++)
        for (var c = 0; c < 3; c++)
        {
            var b = a * line + c;
            for (var i = 0; i < 64; i++)
            {
                float acc = 0;
                for (var q = -3; q <= 3; q++) acc += src[b + Math.Clamp(i + q, 0, 63) * step] * Weights[q + 3];
                dst[b + i * step] = acc;
            }
        }
    }

    private void Add(float x, float y, float r, float g, float b, float a)
    {
        int i = (int)MathF.Round(x), j = (int)MathF.Round(y);
        if ((uint)i >= W || (uint)j >= H) return;
        var k = (j * W + i) * 3;
        buf[k] += r * a; buf[k + 1] += g * a; buf[k + 2] += b * a;
    }

    private void DrawRunner(Run r, float cX)
    {
        if (r.Invulnerable > 0 && (int)MathF.Floor(r.Time * 12) % 2 == 0) return;
        const float S = F / Back;
        float rx = 32 + F * (r.X - cX) / Back, feet = Hor + F * (CamH - r.Lift) / Back;
        LampLight(r.X, 1.2f, r.Dist, -0.3f, 0.6f, -0.7f, Track.TypeAt(r.Dist));
        float lr = MathF.Min(1.6f, 0.35f + lt[0] * 0.7f), lg = MathF.Min(1.6f, 0.35f + lt[1] * 0.7f), lb = MathF.Min(1.6f, 0.35f + lt[2] * 0.7f);
        // Half see-through while something is coming down its lane, so it never hides a train.
        var ahead = r.Things.Any(o => o.Blocks && !o.Hit && MathF.Abs(o.Lane * Lane - r.X) < 0.8f && o.S0 - r.Dist > 1.5f && o.S0 - r.Dist < 60);
        var ghost = ahead ? 0.5f : 1f;

        void Rect(float x0, float y0, float x1, float y1, float cr, float cg, float cb, bool rim = false)
        {
            int i0 = (int)MathF.Round(rx + x0 * S), i1 = (int)MathF.Round(rx + x1 * S), j0 = (int)MathF.Round(feet - y1 * S), j1 = (int)MathF.Round(feet - y0 * S);
            int iEnd = Math.Max(i1, i0 + 1), jEnd = Math.Max(j1, j0 + 1);
            for (var j = j0; j < jEnd; j++)
            for (var i = i0; i < iEnd; i++)
            {
                if ((uint)i >= W || (uint)j >= H) continue;
                var dark = i == iEnd - 1 && i1 - i0 > 1 ? 0.55f : 1;
                var edge = rim && (j == j0 || i == i0) ? 0.45f : 0;
                var k = (j * W + i) * 3;
                buf[k] += ((cr * dark + edge) * lr - buf[k]) * ghost;
                buf[k + 1] += ((cg * dark + edge) * lg - buf[k + 1]) * ghost;
                buf[k + 2] += ((cb * dark + edge) * lb - buf[k + 2]) * ghost;
            }
        }

        if (r.Sliding)
        {
            Rect(-0.42f, 0, -0.2f, 0.18f, 0.85f, 0.85f, 0.85f);
            Rect(0.22f, 0, 0.44f, 0.18f, 0.85f, 0.85f, 0.85f);
            Rect(-0.4f, 0.12f, 0.42f, 0.42f, 0.12f, 0.13f, 0.2f);
            Rect(-0.3f, 0.38f, 0.32f, 0.78f, 0.08f, 0.75f, 0.58f, true);
            Rect(-0.16f, 0.44f, 0.18f, 0.72f, 0.5f, 0.16f, 0.12f);
            Rect(-0.13f, 0.78f, 0.15f, 0.98f, 0.45f, 0.28f, 0.2f, true);
            Rect(-0.15f, 0.94f, 0.17f, 1.04f, 0.95f, 0.25f, 0.15f, true);
            return;
        }
        var ph = r.Jumping ? 0 : (int)MathF.Floor(r.Dist / 1.1f) % 4;
        float lu = ph == 1 ? 0.14f : ph == 3 ? -0.08f : 0, ru = ph == 1 ? -0.08f : ph == 3 ? 0.14f : 0;
        var tuck = r.Jumping ? 0.18f : 0;
        var arm = ph == 0 ? 0.1f : ph == 2 ? -0.1f : 0;
        Rect(-0.22f, lu + tuck, -0.04f, lu + tuck + 0.12f, 0.85f, 0.85f, 0.85f);
        Rect(0.06f, ru + tuck, 0.24f, ru + tuck + 0.12f, 0.85f, 0.85f, 0.85f);
        Rect(-0.22f, lu + tuck + 0.1f, -0.04f, 0.78f, 0.12f, 0.13f, 0.2f);
        Rect(0.06f, ru + tuck + 0.1f, 0.24f, 0.78f, 0.12f, 0.13f, 0.2f);
        Rect(-0.38f, 0.86f + arm, -0.26f, 1.28f, 0.04f, 0.4f, 0.32f);
        Rect(0.28f, 0.86f - arm, 0.4f, 1.28f, 0.04f, 0.4f, 0.32f);
        Rect(-0.27f, 0.76f, 0.29f, 1.34f, 0.08f, 0.75f, 0.58f, true);
        Rect(-0.17f, 0.86f, 0.19f, 1.22f, 0.5f, 0.16f, 0.12f);
        Rect(-0.17f, 1.17f, 0.19f, 1.22f, 0.8f, 0.3f, 0.2f);
        Rect(-0.13f, 1.34f, 0.15f, 1.58f, 0.45f, 0.28f, 0.2f, true);
        Rect(-0.16f, 1.52f, 0.18f, 1.66f, 0.95f, 0.25f, 0.15f, true);
    }

    // ---------- text and output ----------

    /// <summary>Floating words (+40, section names), drawn after the HUD.</summary>
    public void DrawPops()
    {
        foreach (var p in pops)
        {
            var k = MathF.Min(1, p.Life / 0.3f);
            var c = Color.FromArgb((int)(p.Color.R * k), (int)(p.Color.G * k), (int)(p.Color.B * k));
            TextCentered((int)MathF.Round(p.Y), p.Text, c);
        }
    }

    public void Text(int x, int y, string s, Color c, int scale = 1)
    {
        TinyFont.Draw(Display, x + 1, y + 1, Color.Black, s, scale);
        TinyFont.Draw(Display, x, y, c, s, scale);
    }

    public void TextCentered(int y, string s, Color c, int scale = 1) => Text(32 - TinyFont.Width(s, scale) / 2, y, s, c, scale);
    public void TextRight(int y, string s, Color c) => Text(W - 1 - TinyFont.Width(s), y, s, c);

    public void Set(int x, int y, Color c)
    {
        if ((uint)x >= W || (uint)y >= H) return;
        var k = (y * W + x) * 3;
        outBuf[k] = c.R; outBuf[k + 1] = c.G; outBuf[k + 2] = c.B;
    }

    /// <summary>Darkens a band behind overlay text.</summary>
    public void Panel(int y0, int y1)
    {
        for (var y = Math.Max(0, y0); y < Math.Min(H, y1); y++)
        for (var x = 2; x < W - 2; x++)
        {
            var k = (y * W + x) * 3;
            outBuf[k] *= 0.2f; outBuf[k + 1] *= 0.2f; outBuf[k + 2] *= 0.2f;
        }
    }

    public void Dim(float k)
    {
        for (var i = 0; i < outBuf.Length; i++) outBuf[i] *= k;
    }

    public void Blit(IDisplay display)
    {
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            var k = (y * W + x) * 3;
            display.SetPixel(x, y, Color.FromArgb((int)Math.Clamp(outBuf[k], 0, 255), (int)Math.Clamp(outBuf[k + 1], 0, 255), (int)Math.Clamp(outBuf[k + 2], 0, 255)));
        }
    }

    /// <summary>The average brightness of the finished frame, 0 to 1 (for the sim's power check).</summary>
    public double Brightness()
    {
        double sum = 0;
        foreach (var v in outBuf) sum += Math.Clamp(v, 0, 255);
        return sum / (outBuf.Length * 255.0);
    }

    /// <summary>The finished frame as RGB bytes (for the sim's snapshots).</summary>
    public byte[] Rgb()
    {
        var b = new byte[outBuf.Length];
        for (var i = 0; i < b.Length; i++) b[i] = (byte)Math.Clamp(outBuf[i], 0, 255);
        return b;
    }

    private sealed class TextLayer : IDisplay
    {
        private readonly View view;
        public TextLayer(View view) => this.view = view;
        public int Width => W;
        public int Height => H;
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void SetPixel(int x, int y, Color color) => view.Set(x, y, color);
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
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
