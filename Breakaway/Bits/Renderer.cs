using static Breakaway.Bits.K;

namespace Breakaway.Bits;

/// <summary>
/// Draws one seat's view of a race the way the prototype's lit mode did: into a float buffer
/// (1.0 = full LED) so lights add up past white, then the camera roll, then bloom over the knee,
/// a soft-knee tone map and a Bayer dither into a <see cref="Frame"/>. HUD text goes on after.
/// </summary>
public sealed partial class Renderer
{
    private readonly float[] fb = new float[W * 64 * 3], bl = new float[W * 64 * 3], bt = new float[W * 64 * 3], rollp = new float[W * 64 * 3];
    private readonly byte[] mask = new byte[W * 64]; // 1 where the last write was wet road (for reflections)
    private readonly Random rnd = new(5);
    private int h;
    private Race R = null!;
    private RaceView V = null!;
    private Theme TH = Theme.Neon;
    private double LF; // lightning flash, 0..1
    private readonly double[] AMB = { 0.26, 0.2, 0.36 };
    private static readonly double[] AMB0 = { 0.26, 0.2, 0.36 }, KEY = { 0.44, 0.46, 0.56 }, LAMP = { 1.0, 0.72, 0.45 };
    private static readonly int[] BAYER = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    private readonly double[] T3 = new double[3];

    private double[] FOG => TH.Fog;
    private double[] EDGE_A => TH.EdgeA;
    private double[] EDGE_B => TH.EdgeB;

    /// <summary>Renders seat <paramref name="seat"/>'s view into <paramref name="f"/>; with <paramref name="hud"/> the race HUD too.</summary>
    public void Render(Race race, int seat, Frame f, bool hud = true)
    {
        R = race;
        V = race.Views[seat];
        h = V.H;
        TH = race.Theme;
        var car = race.Cars[seat];
        LF = 0;
        if (race.Bolt != null)
        {
            var t = race.Bolt.T;
            LF = t > 0.22 ? 1 : t > 0.16 ? 0.25 : t > 0.1 ? 0.8 : t > 0.04 ? 0.15 : 0;
        }
        AMB[0] = AMB0[0] + LF * 1.3;
        AMB[1] = AMB0[1] + LF * 1.4;
        AMB[2] = AMB0[2] + LF * 1.8;
        Array.Clear(fb, 0, W * h * 3);
        Array.Clear(mask, 0, W * h);
        RenderView(car);
        RollView();
        var pk = race.Phase == RacePhase.Pick && seat < race.Pick.Length ? race.Pick[seat] : null;
        if (pk != null) PickScene(car, pk);
        Post(f);
        if (V.Flash > 0)
        {
            var a = V.Flash / 0.22;
            for (var y = 0; y < h; y++)
            for (var x = 0; x < W; x++)
            {
                var edge = Math.Max(Math.Abs(x - 31.5) / 32, Math.Abs(y - h / 2.0) / (h / 2.0));
                f.Add(x, y, 255 * a * 0.55 + 120 * a * edge, 230 * a * 0.55, 200 * a * 0.55);
            }
        }
        if (hud) DrawHud(f, car);
    }

    // ---------------------------------------------------------------- the float buffer

    private void Put(int x, int y, double r, double g, double b, double a = 1, double fog = 0)
    {
        if ((uint)x >= W || (uint)y >= (uint)h) return;
        var j = (y * W + x) * 3;
        mask[y * W + x] = 0;
        var fg = FOG;
        fb[j] = (float)((r * a * (1 - fog) + fg[0] * fog) / 255);
        fb[j + 1] = (float)((g * a * (1 - fog) + fg[1] * fog) / 255);
        fb[j + 2] = (float)((b * a * (1 - fog) + fg[2] * fog) / 255);
    }

    private void Put(int x, int y, double[] c, double a = 1, double fog = 0) => Put(x, y, c[0], c[1], c[2], a, fog);

    private void Add(int x, int y, double[] c, double a)
    {
        if ((uint)x >= W || (uint)y >= (uint)h) return;
        var j = (y * W + x) * 3;
        fb[j] += (float)(c[0] * a / 255);
        fb[j + 1] += (float)(c[1] * a / 255);
        fb[j + 2] += (float)(c[2] * a / 255);
    }

    private double FogAt(double z) => Math.Pow(Clamp((z - TH.FogNear) / (TH.FogFar - TH.FogNear), 0, 1), 1.2) * 0.85;

    private static readonly double[] Wt = { 1, 4, 6, 4, 1 };

    private void Blur(float[] src, float[] dst, int dx, int dy)
    {
        for (var y = 0; y < h; y++)
        for (var x = 0; x < W; x++)
        {
            double r = 0, g = 0, b = 0;
            for (var t = -2; t <= 2; t++)
            {
                int xx = Math.Clamp(x + t * dx, 0, W - 1), yy = Math.Clamp(y + t * dy, 0, h - 1), j = (yy * W + xx) * 3;
                var wt = Wt[t + 2];
                r += src[j] * wt;
                g += src[j + 1] * wt;
                b += src[j + 2] * wt;
            }
            var o = (y * W + x) * 3;
            dst[o] = (float)(r / 16);
            dst[o + 1] = (float)(g / 16);
            dst[o + 2] = (float)(b / 16);
        }
    }

    private void Post(Frame f)
    {
        var n = W * h * 3;
        for (var i = 0; i < n; i++)
        {
            var v = fb[i] - 0.72f;
            bl[i] = v > 0 ? v : 0;
        }
        for (var k = 0; k < 2; k++)
        {
            Blur(bl, bt, 1, 0);
            Blur(bt, bl, 0, 1);
        }
        // A 2P half has no dark divider strip as the prototype's stacked views did: trim it to match.
        var exp = TH.Exp * (h > 40 ? 1 : 0.96);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < W; x++)
        {
            int p = y * W + x, j = p * 3;
            var dth = (BAYER[(y & 3) * 4 + (x & 3)] - 7.5) / 16 * 2.2;
            for (var ch = 0; ch < 3; ch++)
            {
                var v = (fb[j + ch] + bl[j + ch] * 0.9) * exp;
                if (v > 0.78) v = 0.78 + 0.22 * (1 - Math.Exp(-(v - 0.78) * 2.8));
                var o = v * 255 + dth;
                f.Px[j + ch] = o <= 0 ? (byte)0 : o >= 255 ? (byte)255 : (byte)Math.Round(o);
            }
        }
    }

    // The camera rolls with the banked road: turn the view about a point between horizon and car.
    private void RollView()
    {
        var a = V.Roll;
        if (Math.Abs(a) < 0.004) return;
        double cw = V.Cw, ca = Math.Cos(a), sa = Math.Sin(a);
        double px = Lerp(W / 2.0, V.OwnX, cw), py = Lerp(V.Hy + (V.H - V.Hy) * 0.45, V.OwnY - V.OwnW * 0.2, cw);
        int y0 = 0, y1 = h - 1;
        Array.Copy(fb, rollp, W * h * 3);
        var fg = FOG;
        for (var y = y0; y <= y1; y++)
        for (var x = 0; x < W; x++)
        {
            double dx = x + 0.5 - px, dy = y + 0.5 - py;
            double rx = px + dx * ca - dy * sa - 0.5, ry = py + dx * sa + dy * ca - 0.5;
            var o = (y * W + x) * 3;
            if (cw > 0.05 && (rx < -1.5 || rx > W + 0.5 || ry < y0 - 1.5 || ry > y1 + 1.5))
            {
                fb[o] = (float)(fg[0] / 600);
                fb[o + 1] = (float)(fg[1] / 600);
                fb[o + 2] = (float)(fg[2] / 600);
                continue;
            }
            double sx = Clamp(rx, 0, W - 1.001), sy = Clamp(ry, y0, y1 - 0.001);
            int ix = (int)Math.Floor(sx), iy = (int)Math.Floor(sy);
            double fx = sx - ix, fy = sy - iy;
            int ix1 = Math.Min(W - 1, ix + 1), iy1 = Math.Min(y1, iy + 1);
            for (var ch = 0; ch < 3; ch++)
            {
                double a00 = rollp[(iy * W + ix) * 3 + ch], a10 = rollp[(iy * W + ix1) * 3 + ch], a01 = rollp[(iy1 * W + ix) * 3 + ch], a11 = rollp[(iy1 * W + ix1) * 3 + ch];
                fb[o + ch] = (float)Lerp(Lerp(a00, a10, fx), Lerp(a01, a11, fx), fy);
            }
        }
    }

    // ---------------------------------------------------------------- skies

    private void DrawSky(int hy)
    {
        if (TH.Island)
        {
            IslandSky(hy);
            return;
        }
        double[] s0 = TH.Sky0, s1 = TH.Sky1, a0 = TH.Abyss0, a1 = TH.Abyss1;
        for (var r = 0; r < h; r++)
        {
            double cr, cg, cb;
            if (r <= hy)
            {
                var t = Clamp(r / (double)Math.Max(1, hy), 0, 1);
                cr = Lerp(s0[0], s1[0], t * t); cg = Lerp(s0[1], s1[1], t * t); cb = Lerp(s0[2], s1[2], t * t);
            }
            else
            {
                var t = Clamp((r - hy) / (double)(h - hy), 0, 1);
                var e = Math.Sqrt(t);
                cr = Lerp(a0[0], a1[0], e); cg = Lerp(a0[1], a1[1], e); cb = Lerp(a0[2], a1[2], e);
            }
            for (var x = 0; x < W; x++) Put(x, r, cr, cg, cb);
        }
        var bg = V.Bg;
        if (TH.Storm)
        {
            V.SunX = -999;
            StormSky(hy);
            return;
        }
        // stars
        for (var i = 0; i < 26; i++)
        {
            var y = (int)Math.Floor(Hash(i * 3.3) * (hy - 2));
            if (y < 0) continue;
            var x = (int)Math.Floor(Wrap(Hash(i * 7.1) * W * 2 - bg * 4, W));
            var tw = 0.35 + 0.4 * Hash(i + Math.Floor(R.Frame / 9.0));
            Put(x, y, 200, 200, 255, tw);
        }
        // sun with synthwave cuts
        var sx = Wrap(W / 2.0 - bg * 10, W * 2) - W / 2.0;
        var rad = V.H > 40 ? 9 : 6;
        V.SunX = sx;
        for (var dy = -rad; dy <= 0; dy++)
        {
            var yy = Rnd(hy + dy);
            if (yy < 0) continue;
            if (dy > -rad * 0.55 && (dy + 40) % 3 == 0) continue;
            var half = Math.Sqrt(rad * rad - dy * dy);
            var t = (dy + rad) / (double)rad;
            for (var x = (int)Math.Ceiling(sx - half); x <= sx + half; x++) Put(x, yy, 255, Lerp(170, 50, t), Lerp(90, 120, t), 1.5);
        }
        // skyline
        for (var x = 0; x < W; x++)
        {
            var n = Math.Floor(x + bg * 14);
            var bh = (int)Math.Floor(Hash(Math.Floor(n / 3)) * (V.H > 40 ? 5 : 3));
            for (var k = 0; k < bh; k++)
            {
                var yy = hy - k;
                if (yy < 0) continue;
                var lit = Hash(n * 5.3 + k * 1.7) > 0.86;
                if (lit) Put(x, yy, 160, 100, 50);
                else Put(x, yy, 20, 9, 30);
            }
        }
        // far city lights in the abyss
        for (var i = 0; i < 40; i++)
        {
            var y = Rnd(hy + 2 + Hash(i * 1.9) * (h - hy - 2));
            if (y >= h) continue;
            var x = (int)Math.Floor(Wrap(Hash(i * 4.7) * W * 3 - bg * 7, W));
            var a = 0.25 + 0.2 * Hash(i + Math.Floor(R.Frame / 14.0));
            if (Hash(i * 9.1) > 0.5) Put(x, y, 255, 170, 70, a);
            else Put(x, y, 70, 200, 255, a);
        }
    }

    // Storm: churning cloud deck overhead, a sea of cloud below rushing at the camera, lightning.
    private void StormSky(int hy)
    {
        double bg = V.Bg, f = R.Frame;
        double[] s0 = TH.Sky0, s1 = TH.Sky1, a0 = TH.Abyss0, a1 = TH.Abyss1;
        for (var r = 0; r < h; r++)
        for (var x = 0; x < W; x++)
        {
            double br, bgc, bb, n, ccr, ccg, ccb;
            if (r <= hy)
            {
                var t = Clamp(r / (double)Math.Max(1, hy), 0, 1);
                br = Lerp(s0[0], s1[0], t); bgc = Lerp(s0[1], s1[1], t); bb = Lerp(s0[2], s1[2], t);
                n = VNoise(x / 9.0 + bg * 2 + f * 0.006, r / 3.0) * 0.65 + VNoise(x / 4.0 - f * 0.01, r / 1.6) * 0.35;
                ccr = 44; ccg = 50; ccb = 74;
            }
            else
            {
                var dz = 40 / (r - hy + 0.7);
                var e = Math.Sqrt((r - hy) / (double)(h - hy));
                br = Lerp(a0[0], a1[0], e); bgc = Lerp(a0[1], a1[1], e); bb = Lerp(a0[2], a1[2], e);
                n = VNoise((x - W / 2.0) / (r - hy + 2) * 6 + bg * 3, dz + f * 0.05);
                ccr = 36; ccg = 40; ccb = 60;
            }
            double k = n * n, fl = LF * (0.6 + n);
            Put(x, r, Lerp(br, ccr, k) + 150 * fl * k, Lerp(bgc, ccg, k) + 160 * fl * k, Lerp(bb, ccb, k) + 210 * fl * k);
        }
        // distant skyline in silhouette
        for (var x = 0; x < W; x++)
        {
            var n = Math.Floor(x + bg * 14);
            var bh = (int)Math.Floor(Hash(Math.Floor(n / 3)) * (h > 40 ? 5 : 3));
            for (var k = 0; k < bh; k++)
            {
                var yy = hy - k;
                if (yy < 0) continue;
                if (Hash(n * 5.3 + k * 1.7) > 0.9) Put(x, yy, 120, 110, 80);
                else Put(x, yy, 10, 12, 20);
            }
        }
        // lightning bolt
        var b = R.Bolt;
        if (b != null && b.T > 0.1)
        {
            var x = b.X * W;
            var end = hy + 3;
            for (var y = 0; y <= end && y < h; y++)
            {
                x += (Hash(b.Seed + y * 1.7) - 0.5) * 3;
                Put(Rnd(x), y, 900, 950, 1300);
                if (Math.Abs(Hash(b.Seed * 3 + y) - 0.5) < 0.04)
                {
                    var bx = x;
                    var dir = Hash(b.Seed + y) > 0.5 ? 1 : -1;
                    for (var q = 1; q < 7 && y + q < h; q++)
                    {
                        bx += dir * (0.6 + Hash(b.Seed + q + y) * 0.9);
                        Put(Rnd(bx), y + q, 900, 950, 1300, 0.6);
                    }
                }
            }
        }
    }

    // Island Run: a violet-to-coral sunset, a big low sun, far islands on the horizon, and below the
    // horizon the sea itself: each pixel's view ray meets the sea plane, teal near and violet far,
    // with moving wave sparkle and a glitter path under the sun.
    private void IslandSky(int hy)
    {
        double bg = V.Bg, time = R.Frame / 60.0;
        double[] s0 = TH.Sky0, s1 = TH.Sky1, near = TH.Abyss1, far = TH.Abyss0;
        var big = V.H > 40;
        var sx = Wrap(W / 2.0 - bg * 10, W * 2) - W / 2.0;
        V.SunX = sx;
        var rad = big ? 11 : 7;
        var sy = hy + rad * 0.35;
        for (var r = 0; r <= hy && r < h; r++)
        {
            var t = Clamp(r / (double)Math.Max(1, hy), 0, 1);
            var e = Math.Pow(t, 1.7);
            double cr = Lerp(s0[0], s1[0], e), cg = Lerp(s0[1], s1[1], e), cb = Lerp(s0[2], s1[2], e);
            for (var x = 0; x < W; x++)
            {
                // warm halo round the sun
                double dx = x + 0.5 - sx, dy = (r + 0.5 - sy) * 1.3, d = Math.Sqrt(dx * dx + dy * dy) / (rad * 2.2);
                var gl = Math.Exp(-d * d) * 0.32;
                Put(x, r, cr + 255 * gl, cg + 150 * gl, cb + 70 * gl);
            }
        }
        // a few stars still out at the top
        for (var i = 0; i < 12; i++)
        {
            var y = (int)Math.Floor(Hash(i * 3.3) * (hy * 0.45));
            var x = (int)Math.Floor(Wrap(Hash(i * 7.1) * W * 2 - bg * 4, W));
            Put(x, y, 220, 200, 255, 0.3 + 0.3 * Hash(i + Math.Floor(R.Frame / 11.0)));
        }
        // the sun, sinking into the sea, with haze lines across its lower half
        for (var dy = -rad; dy <= rad; dy++)
        {
            var yy = Rnd(sy + dy);
            if (yy < 0 || yy > hy) continue;
            var half = Math.Sqrt(rad * rad - dy * dy);
            var t = (dy + rad) / (2.0 * rad);
            var haze = dy > -rad * 0.3 && (dy + 40) % 3 == 0 ? 0.7 : 1;
            for (var x = (int)Math.Ceiling(sx - half); x <= sx + half; x++) Put(x, yy, 255, Lerp(230, 120, t), Lerp(150, 70, t), 1.35 * haze);
        }
        // far islands on the horizon
        for (var x = 0; x < W; x++)
        {
            var n = x + bg * 14;
            var hill = VNoise(n / 7.0, 2.7) - 0.55;
            if (hill <= 0) continue;
            var bh = (int)Math.Floor(hill * (big ? 14 : 8));
            for (var k = 0; k <= bh; k++)
            {
                var yy = hy - k;
                if (yy >= 0) Put(x, yy, 54 + 20 * (k == bh ? 1 : 0), 22, 56);
            }
        }
        // the sea
        double camY = V.CamY ?? 0, depth = Math.Max(0.5, camY - R.T.SeaY), F = V.F, camX = V.CamX, camD = V.CamD;
        for (var r = hy + 1; r < h; r++)
        {
            double rr = r + 0.5 - hy, z = F * depth / rr;
            var t = Math.Pow(Clamp(z / 200, 0, 1), 0.75);
            double br = Lerp(near[0], far[0], t), bgc = Lerp(near[1], far[1], t), bb = Lerp(near[2], far[2], t);
            // the sky's glow reflected near the horizon
            var refl = Math.Pow(t, 3) * 0.25;
            br = Lerp(br, s1[0], refl); bgc = Lerp(bgc, s1[1], refl); bb = Lerp(bb, s1[2], refl);
            var wd = camD + z;
            var below = rr / (h - hy);
            var gw = 0.8 + rr * 0.28;
            var crestFade = (1 - t) * Clamp((150 - z) / 60, 0, 1);
            for (var x = 0; x < W; x++)
            {
                var wx = camX + (x + 0.5 - W / 2.0) * z / F + bg * 30;
                var wave = Math.Sin(wx * 0.7 + wd * 0.25 + time * 1.7) * Math.Sin(wx * 0.23 - wd * 0.6 + time * 1.1);
                var m = 1 + 0.22 * wave;
                double cr = br * m, cg = bgc * m, cb = bb * m;
                // swell crests rolling in toward the causeway
                var crest = Math.Sin(wd * 0.45 + Math.Sin(wx * 0.12) * 1.5 + time * 2.2);
                if (crest > 0.82 && crestFade > 0)
                {
                    var a = (crest - 0.82) * 5.5 * crestFade;
                    cr += 50 * a; cg += 150 * a; cb += 150 * a;
                }
                if (z < 140 && Hash(Math.Floor(wx * 1.3) * 7.1 + Math.Floor(wd * 0.7) * 3.3 + Math.Floor(time * 5 + Hash(Math.Floor(wx * 1.3)) * 3)) > 0.986)
                {
                    cr += 190; cg += 200; cb += 190;
                }
                // glitter path under the sun
                var gx = (x + 0.5 - sx) / gw;
                var g = Math.Exp(-gx * gx);
                if (g > 0.05 && Hash(Math.Floor(wd * 0.5) * 1.7 + Math.Floor(wx * 0.9) * 5.1 + Math.Floor(time * 8)) > 0.4)
                {
                    var a = g * (1.2 - below * 0.9);
                    cr += 255 * a; cg += 170 * a; cb += 95 * a;
                }
                Put(x, r, cr, cg, cb);
            }
        }
    }
}
