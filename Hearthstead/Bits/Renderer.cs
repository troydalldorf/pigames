namespace Hearthstead.Bits;

/// <summary>
/// Draws the island as one player sees it: a ray per LED steps from block to block, picks the copy of
/// the block's texture that fits its distance, and lights it from the block-by-block light map.
/// </summary>
public sealed partial class Renderer
{
    private const float Lens = .75f, Reach = 36, FogFrom = 18;
    /// <summary>A bright scene is turned down to this mean before the HUD goes on, so the HUD stays crisp.</summary>
    private const double SceneBrightness = .17;

    private readonly float[] depth = new float[64 * 64];
    private static readonly float[] Fade = Enumerable.Range(0, 16).Select(l => l == 0 ? 0 : (float)Math.Pow(.8, 15 - l)).ToArray();

    // The light and sky this frame.
    private Rgb horizon, zenith, nadir;
    private float skyR, skyG, skyB, sun, underSun, day, sunX, sunY, sunZ;
    private float outR, outG, outB;
    private World world = null!;
    private Player me = null!;
    private Round round = null!;
    private bool outline;

    private static double Smooth(double a, double b, double x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Time of day, 0 sunrise, 0.25 noon, 0.5 sunset, 0.75 midnight.</summary>
    private static double DayTime(Round r) => r.Kind switch
    {
        GameKind.NightRaid => r.Phase == RoundPhase.Intro ? .4 : r.Time < Round.BuildSeconds && r.Phase == RoundPhase.Play ? .4 + r.Time / Round.BuildSeconds * .12
            : r.Phase == RoundPhase.Done ? r.Held ? .98 : .7 : .56 + (r.Time - Round.BuildSeconds) / Round.RaidSeconds * .36,
        GameKind.HideAndSeek => .4,
        _ => .12 + .2 * (r.Phase == RoundPhase.Play ? Math.Min(1, r.Time / r.Length) : 0),
    };

    private void SetLight(double time, bool under)
    {
        var a = Math.Tau * time;
        var n = Math.Sqrt(1 + .35 * .35);
        (sunX, sunY, sunZ) = ((float)(Math.Cos(a) / n), (float)(Math.Sin(a) / n), (float)(.35 / n));
        day = (float)Smooth(-.12, .28, sunY);
        var below = Smooth(-.12, .28, -sunY);
        var dusk = Math.Max(0, 1 - Math.Abs(sunY) / .25);
        horizon = new Rgb(12, 18, 44).Mix(under ? new Rgb(40, 30, 80) : new Rgb(110, 168, 216), day).Mix(new Rgb(70, 44, 120), below * (under ? .8 : .15)).Mix(new Rgb(255, 130, 80), dusk * .5);
        zenith = new Rgb(4, 7, 22).Mix(new Rgb(36, 96, 184), day);
        nadir = new Rgb(10, 5, 26).Mix(new Rgb(46, 24, 92), below);
        var c = new Rgb(.42, .52, .88).Mix(new Rgb(1, .98, .92), day).Mix(new Rgb(1, .7, .5), dusk * .5);
        sun = .2f + .8f * day;
        (skyR, skyG, skyB) = (c.R * sun, c.G * sun, c.B * sun);
        underSun = (float)(.28 + .4 * below);
    }

    private static int Floor(float v)
    {
        var i = (int)v;
        return v < i ? i - 1 : i;
    }

    /// <summary>One ray. Leaves its colour in outR/G/B and returns how far it went.</summary>
    private float Trace(float ox, float oy, float oz, float dx, float dy, float dz)
    {
        const int w = World.W, d = World.D, h = World.H;
        var cells = world.Cells;
        var light = world.Lit;
        int x = Floor(ox), y = Floor(oy), z = Floor(oz);
        int sx = dx > 0 ? 1 : -1, sy = dy > 0 ? 1 : -1, sz = dz > 0 ? 1 : -1;
        float tdx = Math.Abs(1 / dx), tdy = Math.Abs(1 / dy), tdz = Math.Abs(1 / dz);
        float tx = dx == 0 ? 1e9f : (dx > 0 ? x + 1 - ox : ox - x) * tdx, ty = dy == 0 ? 1e9f : (dy > 0 ? y + 1 - oy : oy - y) * tdy, tz = dz == 0 ? 1e9f : (dz > 0 ? z + 1 - oz : oz - z) * tdz;
        while (true)
        {
            float t;
            int axis;
            if (tx < ty && tx < tz) { t = tx; x += sx; tx += tdx; axis = 0; }
            else if (ty < tz) { t = ty; y += sy; ty += tdy; axis = 1; }
            else { t = tz; z += sz; tz += tdz; axis = 2; }
            if (t > Reach) break;
            if ((uint)x >= w || (uint)z >= d || (uint)y >= h)
            {
                if (x < 0 && sx < 0 || x >= w && sx > 0 || z < 0 && sz < 0 || z >= d && sz > 0 || y < 0 && sy < 0 || y >= h && sy > 0) break;
                continue;
            }
            var cell = (y * d + z) * w + x;
            var b = cells[cell];
            if (b == 0) continue;

            float hx = ox + dx * t - x, hy = oy + dy * t - y, hz = oz + dz * t - z;
            var under = y < World.Core;
            float u, v, shade;
            int face = 1, nx = 0, ny = 0, nz = 0, side;
            if (axis == 1)
            {
                (u, v, ny) = (hx, hz, -sy);
                face = sy < 0 ? 0 : 2;
                shade = sy < 0 != under ? 1 : .52f;
                side = ny > 0 ? 2 : 3;
            }
            else
            {
                v = under ? hy : 1 - hy;
                if (axis == 0) { u = hz; shade = .8f; nx = -sx; side = nx > 0 ? 0 : 1; }
                else { u = hx; shade = .66f; nz = -sz; side = nz > 0 ? 4 : 5; }
            }
            u = u < 0 ? 0 : u > .9999f ? .9999f : u;
            v = v < 0 ? 0 : v > .9999f ? .9999f : v;
            // Texels per LED at this distance decides which copy of the texture to read.
            var scale = t * (Lens * 2 / 64 * 16 * .85f);
            var level = scale < 2 ? 0 : scale < 4 ? 1 : scale < 8 ? 2 : scale < 16 ? 3 : 4;
            var size = 16 >> level;
            var tex = Blocks.Tex[Blocks.Face[b * 3 + face]][level];
            var k = ((int)(v * size) * size + (int)(u * size)) * Blocks.Stride;
            if (tex[k + 3] < .5f) continue; // A gap in the leaves.

            int qx = x + nx, qy = y + ny, qz = z + nz, l1 = 15, l2 = 0, l3 = 0;
            if ((uint)qx < w && (uint)qz < d && (uint)qy < h)
            {
                var q = (qy * d + qz) * w + qx;
                (l1, l2, l3) = (light.Sky[q], light.Under[q], light.Glow[q]);
            }
            float f1 = Fade[l1], f2 = Fade[l2] * underSun, f3 = Fade[l3] * 1.1f, glow = tex[k + 4] * .95f;
            float r, g, bl;
            if (under)
            {
                r = tex[k] * (shade * (skyR * f1 + .72f * f2 + .62f * f3 + .05f) + glow);
                g = tex[k + 1] * (shade * (skyG * f1 + .62f * f2 + .9f * f3 + .05f) + glow);
                bl = tex[k + 2] * (shade * (skyB * f1 + f2 + f3 + .06f) + glow);
            }
            else
            {
                r = tex[k] * (shade * (skyR * f1 + .72f * f2 + f3 + .05f) + glow);
                g = tex[k + 1] * (shade * (skyG * f1 + .62f * f2 + .74f * f3 + .05f) + glow);
                bl = tex[k + 2] * (shade * (skyB * f1 + f2 + .46f * f3 + .06f) + glow);
            }
            var paint = world.Paint[cell * 6 + side];
            if (paint != 0)
            {
                var c = Round.Colors[(paint & 3) - 1];
                var a = level < 2 ? Blocks.Splats[paint >> 2 & 3][(int)(v * 16) * 16 + (int)(u * 16)] ? 1f : 0 : (paint & 16) != 0 ? .85f : .5f;
                var lit = Math.Min(1, .3f + shade * (f1 * sun + f2 * .7f + f3)) / 255 * a;
                (r, g, bl) = (r * (1 - a) + c.R * lit, g * (1 - a) + c.G * lit, bl * (1 - a) + c.B * lit);
            }
            if (me.DigCell == cell && Blocks.Cracks[Math.Min(4, (int)(me.DigTime / Blocks.Hard[b] * 5))][(int)(v * 16) * 16 + (int)(u * 16)]) (r, g, bl) = (r * .3f, g * .3f, bl * .3f);
            if (outline && me.Target is { } aim && aim.X == x && aim.Y == y && aim.Z == z)
            {
                var edge = Math.Max(.06f, t * .021f);
                if (u < edge || u > 1 - edge || v < edge || v > 1 - edge) (r, g, bl) = (r * .45f + .55f, g * .45f + .55f, bl * .45f + .55f);
            }
            var fog = t <= FogFrom ? 0 : (t - FogFrom) / (Reach - FogFrom);
            fog = fog * fog * (3 - 2 * fog);
            outR = Math.Min(1, r) * 255 * (1 - fog) + horizon.R * fog;
            outG = Math.Min(1, g) * 255 * (1 - fog) + horizon.G * fog;
            outB = Math.Min(1, bl) * 255 * (1 - fog) + horizon.B * fog;
            return t;
        }
        Sky(dx, dy, dz);
        return 1e9f;
    }

    private void Sky(float dx, float dy, float dz)
    {
        var far = dy >= 0 ? zenith : nadir;
        var k = Math.Min(1, Math.Abs(dy) * 1.7f);
        (outR, outG, outB) = (horizon.R + (far.R - horizon.R) * k, horizon.G + (far.G - horizon.G) * k, horizon.B + (far.B - horizon.B) * k);
        var s = dx * sunX + dy * sunY + dz * sunZ;
        if (s > .9965f) (outR, outG, outB) = (255, 240, 190);
        else if (-s > .998f) (outR, outG, outB) = (214, 220, 240);
        else if (dy < 0 || day < .6f)
        {
            uint n = (uint)(Floor(dx * 60) * 73856093 ^ Floor(dy * 60) * 19349663 ^ Floor(dz * 60) * 83492791);
            n = (n ^ n >> 13) * 1274126177;
            if ((n ^ n >> 16) % 1000 >= 13) return;
            var a = dy < 0 ? .75f : (1 - day) * .9f;
            (outR, outG, outB) = (outR + (225 - outR) * a, outG + (230 - outG) * a, outB + (255 - outB) * a);
        }
    }

    // Legs, body and head: half width, bottom, top, half depth.
    private static readonly (float Hx, float Y0, float Y1, float Hz)[] Body = { (.2f, -.87f, -.3f, .14f), (.28f, -.3f, .36f, .17f), (.25f, .36f, .87f, .25f) };

    /// <summary>The other player as a blocky figure. Sets outR/G/B and returns the distance if the ray hits it before max.</summary>
    private float Figure(Player q, float cos, float sin, float ox, float oy, float oz, float dx, float dy, float dz, float max)
    {
        float a = ox - (float)q.X, b = (oy - (float)q.Y) * q.Side, c = oz - (float)q.Z, vy = dy * q.Side;
        var m = -(a * dx + b * vy + c * dz);
        if (m < 0 || m > max + 1) return max;
        float px = a + dx * m, py = b + vy * m, pz = c + dz * m;
        if (px * px + py * py + pz * pz > 1.2f) return max;
        float lx = a * cos - c * sin, lz = a * sin + c * cos, ex = dx * cos - dz * sin, ez = dx * sin + dz * cos;
        var best = max;
        for (var i = 0; i < 3; i++)
        {
            var (hx, y0, y1, hz) = Body[i];
            float t0 = 0, t1 = best;
            var axis = 0;
            if (!Slab(-hx, hx, lx, ex, 0, ref t0, ref t1, ref axis) || !Slab(y0, y1, b, vy, 1, ref t0, ref t1, ref axis) || !Slab(-hz, hz, lz, ez, 2, ref t0, ref t1, ref axis) || t0 <= 0) continue;
            best = t0;
            float u = lx + ex * t0, v = b + vy * t0;
            var shirt = Round.Colors[q.Id];
            var col = i == 0 ? new Rgb(60, 52, 78) : i == 1 ? Math.Abs(v - .05f) < .09f ? new Rgb(250, 250, 240) : shirt : v > .7f ? shirt.Times(.6) : new Rgb(244, 196, 150);
            if (i == 2 && axis == 2 && ez < 0 && v is < .7f and > .54f && Math.Abs(Math.Abs(u) - .11f) < .055f) col = new Rgb(20, 16, 30);
            var lit = (axis == 1 ? 1 : axis == 0 ? .75f : .9f) * (.8f + .25f * (q.Side > 0 ? day : underSun));
            (outR, outG, outB) = (col.R * lit, col.G * lit, col.B * lit);
        }
        return best;
    }

    private static bool Slab(float lo, float hi, float o, float d, int which, ref float t0, ref float t1, ref int axis)
    {
        if (Math.Abs(d) < 1e-7f) return o > lo && o < hi;
        float u = (lo - o) / d, v = (hi - o) / d;
        if (u > v) (u, v) = (v, u);
        if (u > t0) { t0 = u; axis = which; }
        if (v < t1) t1 = v;
        return t0 <= t1;
    }

    /// <summary>The island from p's eyes, with players, Gloamers, paintballs and sparks, but no HUD.</summary>
    public void Scene(Round r, Player p, Canvas to, bool people = true)
    {
        (round, me, world) = (r, p, r.World);
        outline = r.Phase == RoundPhase.Play && r.Kind != GameKind.Paintball;
        SetLight(DayTime(r), p.Side < 0);
        var v = p.See();
        float ox = (float)v.X, oy = (float)v.Y, oz = (float)v.Z;
        float fx = (float)v.Fx, fy = (float)v.Fy, fz = (float)v.Fz, rx = (float)v.Rx, ry = (float)v.Ry, rz = (float)v.Rz, ux = (float)v.Ux, uy = (float)v.Uy, uz = (float)v.Uz;
        var q = people ? r.Rival(p) : null;
        if (q != null && (q.Masked || q.Dead > 0 || q.Safe > 0 && r.Clock * 8 % 2 < 1)) q = null;
        float qc = q == null ? 0 : (float)Math.Cos(q.Yaw), qs = q == null ? 0 : (float)Math.Sin(q.Yaw);
        float hx = 24.5f - ox, hz = 24.5f - oz, beam = (float)(.5 + .15 * Math.Sin(r.Clock * 4));
        var h = to.H;
        for (var py = 0; py < h; py++)
        {
            var sv = (h / 2f - py - .5f) / 32 * Lens;
            for (var px = 0; px < 64; px++)
            {
                var su = ((px + .5f) / 32 - 1) * Lens;
                float dx = fx + rx * su + ux * sv, dy = fy + ry * su + uy * sv, dz = fz + rz * su + uz * sv;
                var n = 1 / MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                dx *= n; dy *= n; dz *= n;
                var t = Trace(ox, oy, oz, dx, dy, dz);
                if (q != null) t = Figure(q, qc, qs, ox, oy, oz, dx, dy, dz, Math.Min(t, 60)) is var f && f < Math.Min(t, 60) ? f : t;
                depth[py * 64 + px] = t;
                if (world.HasHearth)
                {
                    // The light over the hearth, so home shows from anywhere on top.
                    var flat = dx * dx + dz * dz;
                    var near = (hx * dx + hz * dz) / flat;
                    if (near > 0 && near < t && oy + dy * near > world.HearthY + 2)
                    {
                        float ex = dx * near - hx, ez = dz * near - hz, w = Math.Max(.2f, near * .014f);
                        if (ex * ex + ez * ez < w * w) (outR, outG, outB) = (outR + (255 - outR) * beam, outG + (170 - outG) * beam, outB + (70 - outB) * beam);
                    }
                }
                to.Put(px, py, new Rgb(outR, outG, outB));
            }
        }
        Sprites(v, to);
        if (r.Flash > 0) to.Tint(new Rgb(255, 50, 20), Math.Min(.45, r.Flash));
        to.Cap(SceneBrightness);
    }

    private void Sprites(in View v, Canvas to)
    {
        var view = v;
        var h = to.H;
        bool Project(double x, double y, double z, out double d, out double sx, out double sy)
        {
            double dx = x - view.X, dy = y - view.Y, dz = z - view.Z;
            d = dx * view.Fx + dy * view.Fy + dz * view.Fz;
            sx = sy = 0;
            if (d < .15) return false;
            sx = 32 + (dx * view.Rx + dy * view.Ry + dz * view.Rz) / d / Lens * 32;
            sy = h / 2.0 - (dx * view.Ux + dy * view.Uy + dz * view.Uz) / d / Lens * 32;
            return sx is > -64 and < 128 && sy is > -64 and < 128;
        }
        void Dot(int x, int y, double d, Rgb c)
        {
            if ((uint)x < 64 && (uint)y < (uint)h && depth[y * 64 + x] >= d) to.Put(x, y, c);
        }
        foreach (var g in round.Gloamers.OrderByDescending(g => Round.Far(g.X - view.X, g.Z - view.Z)))
        {
            if (!Project(g.X, g.Y + .65 + .1 * Math.Sin(round.Clock * 5 + g.Phase), g.Z, out var d, out var sx, out var sy)) continue;
            double r = .6 / d / Lens * 32;
            var n = (int)Math.Ceiling(Math.Min(48, r * 1.3));
            for (var j = -n; j <= n; j++)
            for (var i = -n; i <= n; i++)
            {
                double e = Math.Sqrt(i * i / (r * r) + j * j / (r * r * 1.32)), ragged = j > 0 ? .12 * Math.Sin(i / r * 9 + round.Clock * 7) : 0;
                if (e <= 1 + ragged)
                    Dot((int)Math.Round(sx + i), (int)Math.Round(sy + j), d - .2, g.Flash > 0 ? Round.White : e > .78 ? g.Lit ? new Rgb(190, 110, 60) : new Rgb(120, 56, 184) : new Rgb(20, 9, 34));
            }
            var eye = Math.Max(0, (int)Math.Round(r * .14));
            foreach (var s in new[] { -1, 1 })
                for (var j = 0; j <= eye; j++)
                for (var i = 0; i <= eye; i++)
                    Dot((int)Math.Round(sx + s * Math.Max(1, r * .36) + i - eye / 2.0), (int)Math.Round(sy - r * .15 + j - eye / 2.0), d - .2, new Rgb(255, g.Lit ? 220 : 70, 90));
        }
        foreach (var s in round.Shots)
        {
            if (!Project(s.X, s.Y, s.Z, out var d, out var sx, out var sy)) continue;
            var n = Math.Clamp((int)Math.Round(5 / d), 1, 5);
            for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++) Dot((int)Math.Floor(sx - n / 2.0 + i + .5), (int)Math.Floor(sy - n / 2.0 + j + .5), d - .3, Round.Colors[s.Owner]);
        }
        foreach (var b in round.Bits)
        {
            if (!Project(b.X, b.Y, b.Z, out var d, out var sx, out var sy)) continue;
            var n = d < 3 ? 2 : 1;
            for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++) Dot((int)Math.Floor(sx + i), (int)Math.Floor(sy + j), d - .6, b.Color);
        }
    }
}
