using static Breakaway.Bits.K;

namespace Breakaway.Bits;

public sealed partial class Renderer
{
    private static readonly double[] ROAD_A = { 58, 52, 80 }, ROAD_B = { 48, 43, 68 }, DASH = { 150, 150, 175 };
    private static readonly double[] RAMP_A = { 190, 145, 30 }, RAMP_B = { 40, 30, 12 }, WARN_A = { 255, 120, 20 };
    private static readonly double[] BOOST = { 70, 235, 255 }, RED = { 230, 25, 40 }, CRACK = { 255, 120, 40 }, CRACK_DIM = { 150, 60, 25 };
    private static readonly double[] SLAB = { 48, 22, 64 }, WHITE_RAIL = { 235, 235, 245 };

    private struct Item
    {
        public Car? C;
        public Debris? B;
        public Jet? J;
        public double Z;
    }

    private struct SkyItem
    {
        public SkyObj O;
        public double Z, Vz;
        public int N;
    }

    private struct Emit
    {
        public int X, Y, Len;
        public double[] C;
        public double I;
    }

    private sealed class Beam
    {
        public double X0, Y0, X1, Y1, W0, W1;
    }

    private readonly double[] X = new double[DRAW + 2];
    private readonly List<Item>[] bk = Enumerable.Range(0, DRAW + 1).Select(_ => new List<Item>()).ToArray();
    private readonly List<SkyItem>[] skyBk = Enumerable.Range(0, DRAW + 1).Select(_ => new List<SkyItem>()).ToArray();
    private readonly List<Emit> em = new();
    private bool emOn;
    private Beam? beam;
    private static readonly Comparison<Item> ByFar = (a, b) => b.Z.CompareTo(a.Z);

    // Sodium lamps stand every 12 segments, alternating sides, wherever the deck is solid.
    private static bool LampOk(TrackData T, Seg s) => s.Grp < 0 && !s.Ramp && !s.Edge && s.Tun == 0 && !s.IsCork && s.Split == 0 && s.I < T.N - 8;

    private static double LampAt(TrackData T, double pd, double wx)
    {
        double zt = Wrap(pd, T.Len), sp = 12 * SEG;
        var k = Rnd((zt - 6 * SEG) / sp);
        var i = k * 12 + 6;
        if (i < 0 || i >= T.N || !LampOk(T, T.Segs[i])) return 0;
        double dz = zt - i * SEG, dx = wx - ((k & 1) != 0 ? 1 : -1) * 1.15 * ROADW;
        return 3.0 / (1 + (dx * dx + dz * dz + 30) / 18);
    }

    private static double Frac1(double v) => (v % 1 + 1) % 1;

    private void RenderView(Car car)
    {
        var T = R.T;
        var N = T.N;
        var segs = T.Segs;
        var F = V.F;
        var sh = V.Shake > 0 ? Rnd(Math.Sin(R.Frame * 1.9) * Math.Min(2, V.Shake * 8)) : V.Rumble > 0 ? (R.Frame >> 1) & 1 : 0;
        var hy = (int)V.Hy + sh;
        DrawSky(hy);
        double camD = V.CamD, camX = V.CamX, camY = V.CamY ?? 0, len = T.Len;
        var z0 = Wrap(camD, len);
        var bi = (int)Math.Floor(z0 / SEG) % N;
        var frac = (z0 - bi * SEG) / SEG;
        X[0] = 0;
        var dx0 = -segs[bi].Curve * CURVE * frac;
        for (var n = 0; n <= DRAW; n++)
        {
            X[n + 1] = X[n] + dx0;
            dx0 += segs[(bi + n) % N].Curve * CURVE;
        }
        foreach (var b in bk) b.Clear();
        foreach (var b in skyBk) b.Clear();
        double Rel(double d)
        {
            var r = (d - camD) % len;
            if (r < -len / 2) r += len;
            if (r > len / 2) r -= len;
            return r;
        }
        int Slot(double zr) => (int)Math.Floor((zr + frac * SEG) / SEG);
        foreach (var c in R.Cars)
        {
            var zr = Rel(c.D);
            if (zr > V.Back * 0.55 && zr < DRAW * SEG - SEG) bk[Slot(zr)].Add(new Item { C = c, Z = zr });
        }
        foreach (var rk in R.Rockets)
        {
            var zr = Rel(rk.D);
            if (zr > 1 && zr < DRAW * SEG - SEG)
                bk[Slot(zr)].Add(new Item { B = new Debris { X = rk.X, Y = rk.Y, Size = 1.1, C = RocketCol, E = 2.6, Life = 1, Max = 1 }, Z = zr });
        }
        foreach (var b in R.Debris)
        {
            var zr = Rel(b.D);
            if (zr > 1 && zr < DRAW * SEG - SEG) bk[Slot(zr)].Add(new Item { B = b, Z = zr });
        }
        em.Clear();
        emOn = true;
        var jet = R.Jet;
        if (jet != null)
        {
            var zr = Rel(jet.D);
            if (zr > 2.5 && zr < DRAW * SEG - SEG) bk[Slot(zr)].Add(new Item { J = jet, Z = zr });
        }
        var lc = R.Cars.Where(c => c.Falling <= 0).ToArray();
        beam = null;
        if (R.SkyObjs != null)
            foreach (var o in R.SkyObjs)
            {
                var zr = Rel(o.D);
                if (zr > 3 && zr < DRAW * SEG - SEG)
                {
                    var n = Slot(zr);
                    skyBk[n].Add(new SkyItem { O = o, Z = zr, N = n, Vz = (zr + frac * SEG - n * SEG) / SEG });
                }
            }
        var island = TH.Island;
        var seaY = T.SeaY;

        for (var n = DRAW - 1; n >= 0; n--)
        {
            var s = segs[(bi + n) % N];
            var zn = n * SEG - frac * SEG;
            var zf = zn + SEG;
            if (zf <= 0.7) continue;
            double xn = X[n], yn = s.Y0;
            double xf = X[n + 1], yf = s.Y1;
            if (zn < 0.7)
            {
                var t = (0.7 - zn) / SEG;
                xn = Lerp(xn, xf, t);
                yn = Lerp(yn, yf, t);
                zn = 0.7;
            }
            var prev = n > 0 ? segs[(bi + n - 1) % N] : null;
            // pylons under the deck
            if (s.I % 8 == 4 && zn > 2 && s.Split == 0)
            {
                var k = F / zn;
                var top = Math.Max(0, Rnd(hy - (s.Y0 - THICK - camY) * k));
                var bottom = island ? Math.Min(h, (int)Math.Ceiling(hy - (seaY - camY) * k)) : h;
                var fog = FogAt(zn);
                for (var side = -1; side <= 1; side += 2)
                {
                    if ((side < 0 ? s.FallL : s.FallR) > 0.5) continue;
                    double cx = W / 2.0 + (xn + side * 0.55 * ROADW - camX) * k, hw = Math.Max(0.5, 0.45 * k);
                    for (var r = top; r < bottom; r++)
                    for (var x = (int)Math.Ceiling(cx - hw - 0.5); x <= (int)Math.Floor(cx + hw - 0.5); x++)
                    {
                        double t = Clamp((x + 0.5 - cx) / hw, -1, 1), f = (0.35 + 1.1 * Clamp(0.55 - t * 0.5, 0, 1)) * (1 - 0.8 * Clamp((r - top) / (double)(h - top + 1), 0, 1));
                        if (island) Put(x, r, 70 * f, 52 * f, 66 * f, 1, fog);
                        else Put(x, r, 40 * f, 24 * f, 60 * f, 1, fog);
                    }
                }
            }
            // towers (or islets) that start at this slice
            var tw = T.Blds[s.I];
            if (tw.Count > 0 && n + 4 <= DRAW && zn > 1)
                foreach (var b in tw)
                {
                    var n2 = Math.Min(DRAW, n + b.N);
                    var zf2 = n2 * SEG - frac * SEG;
                    if (island) DrawIslet(b, zn, zf2, xn, X[n2], hy);
                    else DrawTower(b, zn, zf2, xn, X[n2], hy, s.Y0);
                }
            double sl = (yf - yn) / SEG, ndl = Clamp((0.8 + 0.5 * sl) / Math.Sqrt(1 + sl * sl), 0, 1);
            double gN = s.Split != 0 ? Lerp(s.G0, s.G1, Clamp((zn - (n * SEG - frac * SEG)) / SEG, 0, 1)) : 0, gF = s.Split != 0 ? s.G1 : 0;

            void Quad(double u0, double u1, double fall, char side, double shN, double shF)
            {
                if (fall > 80) return;
                if (island && Math.Max(yn, yf) - fall < seaY) return; // under the sea
                var pf = prev == null ? 0 : side == 'L' ? prev.FallL : side == 'R' ? prev.FallR : Math.Max(prev.FallL, prev.FallR);
                var exposed = n > 0 && (pf > 1.2 || prev!.Y1 - pf < yn - fall - 0.3);
                double k1 = F / zn, k2 = F / zf;
                double sx1 = W / 2.0 + (xn + shN - camX) * k1, sy1 = hy - (yn - fall - camY) * k1, w1 = ROADW * k1;
                double sx2 = W / 2.0 + (xf + shF - camX) * k2, sy2 = hy - (yf - fall - camY) * k2, w2 = ROADW * k2;
                var fog1 = FogAt(zn);
                var bld = s.Grp >= 0 && T.Groups[s.Grp].Side == 'A' && fall > 0;
                var dark = bld ? 1 : fall > 0 ? Clamp(1 - fall / 14, 0.25, 1) : 1;
                if (exposed)
                {
                    int r0e = Math.Max(0, (int)Math.Ceiling(sy1)), r1e = Math.Min(h - 1, (int)Math.Ceiling(sy1 + THICK * k1) - 1);
                    int xa = Math.Max(0, (int)Math.Ceiling(sx1 + u0 * w1 - 0.5)), xb = Math.Min(W - 1, (int)Math.Floor(sx1 + u1 * w1 - 0.5));
                    for (var r = r0e; r <= r1e; r++)
                    for (var x = xa; x <= xb; x++)
                    {
                        var f = r == r0e ? 1.5 : 1.15 - 0.6 * (r - r0e) / (double)Math.Max(1, r1e - r0e);
                        Put(x, r, SLAB[0] * f, SLAB[1] * f, SLAB[2] * f, dark, fog1);
                    }
                }
                if (sy2 >= sy1) return;
                int r0 = Math.Max(0, (int)Math.Ceiling(sy2)), r1 = Math.Min(h - 1, (int)Math.Ceiling(sy1) - 1);
                if (r0 > r1) return;
                var g = s.Grp >= 0 ? T.Groups[s.Grp] : null;
                bool dL = g != null && (g.Side == 'B' || g.Side == 'L'), dR = g != null && (g.Side == 'B' || g.Side == 'R');
                var warn = g != null && (g.State == GState.Warn || (g.State == GState.Fall && fall == 0));
                var flash = warn && ((R.Frame >> 2) & 1) != 0;
                var alt = ((s.I >> 1) & 1) != 0;
                for (var r = r0; r <= r1; r++)
                {
                    var t = Clamp((r + 0.5 - sy1) / (sy2 - sy1), 0, 1);
                    double z = 1 / Lerp(1 / zn, 1 / zf, t), v = Clamp((z - zn) / (zf - zn), 0, 1);
                    double cx = Lerp(sx1, sx2, t), hw = Lerp(w1, w2, t);
                    int xa = Math.Max(0, (int)Math.Ceiling(cx + u0 * hw - 0.5)), xb = Math.Min(W - 1, (int)Math.Floor(cx + u1 * hw - 0.5));
                    double fog = FogAt(z), pd = camD + z, wy = Lerp(yn, yf, v) - fall;
                    for (var px = xa; px <= xb; px++)
                    {
                        double u = (px + 0.5 - cx) / hw, au = Math.Abs(u);
                        double[] c;
                        double e = 0;
                        if (au > 0.88) { c = s.NoRailL && u < 0 ? (alt ? RED : WHITE_RAIL) : alt ? EDGE_A : EDGE_B; e = 1.3; }
                        else if (s.Split == 2 && au < 0.1) { c = alt ? EDGE_B : EDGE_A; e = 1.3; }
                        else if (s.BoostL && u < -0.2 && u > -0.8 && Frac1(v * 2 + au * 1.6 - R.Frame * 0.07) < 0.45) { c = BOOST; e = 1.4; }
                        else if (s.Ramp) c = v < 0.5 ? RAMP_A : RAMP_B;
                        else if (s.Edge) c = ((s.I + (v < 0.5 ? 1 : 0)) & 1) != 0 ? WARN_A : ROAD_A;
                        else if (s.Boost && au < 0.6 && Frac1(v * 2 + au * 1.6 - R.Frame * 0.07) < 0.45) { c = BOOST; e = 1.4; }
                        else if (au > 0.31 && au < 0.37 && !alt) c = DASH;
                        else c = alt ? ROAD_A : ROAD_B;
                        double cr = c[0], cg = c[1], cb = c[2];
                        if (g != null && g.State == GState.Fall && fall == 0 && side != 'B' && au < 0.12) { cr = CRACK[0]; cg = CRACK[1]; cb = CRACK[2]; e = 1.6; }
                        else if (bld) { cr = Lerp(cr, 120, 0.5); cg = Lerp(cg, 220, 0.5); cb = Lerp(cb, 255, 0.5); e = 1 + Math.Min(1, fall / 20); }
                        else if (fall > 0) { cr = Lerp(cr, 255, 0.35); cg = Lerp(cg, 90, 0.35); cb = Lerp(cb, 30, 0.35); }
                        else if (g != null && au <= 0.88 && (u < 0 ? dL : dR))
                        {
                            if (flash) { cr = RED[0]; cg = RED[1]; cb = RED[2]; e = 1.7; }
                            else if (Hash(Math.Floor(u * 9) * 3.7 + s.I * 13.1 + Math.Floor(v * 3) * 7.3) > 0.8)
                            {
                                var cc = g.State == GState.Armed ? CRACK_DIM : CRACK;
                                cr = cc[0]; cg = cc[1]; cb = cc[2];
                                e = 1.4;
                            }
                        }
                        if (e != 0)
                        {
                            Put(px, r, cr * e, cg * e, cb * e, dark, fog);
                            continue;
                        }
                        // lit asphalt: sky + key light by slope, lamp pools, headlights, tail-light spill, soft shadows
                        var wx = u * ROADW + Lerp(shN, shF, v);
                        var tx = z < 30 && !s.Ramp ? Lerp(0.86 + 0.24 * Hash(Math.Floor(u * 10) * 17.3 + Math.Floor(pd * 1.3)), 1, z / 30) : 1;
                        double lr = AMB[0] + KEY[0] * ndl, lg = AMB[1] + KEY[1] * ndl, lb = AMB[2] + KEY[2] * ndl;
                        if (s.Tun != 0)
                        {
                            var q = Wrap(pd, 8) - 4;
                            var pool = Math.Exp(-q * q / 5) * (1 - wx * wx / 60) * 1.5;
                            lr = AMB0[0] * 0.5 + pool; lg = AMB0[1] * 0.5 + pool * 0.85; lb = AMB0[2] * 0.5 + pool * 0.6;
                        }
                        var ll = LampAt(T, pd, wx);
                        lr += ll * LAMP[0]; lg += ll * LAMP[1]; lb += ll * LAMP[2];
                        double shd = 1;
                        foreach (var o in lc)
                        {
                            var dd = pd - o.D;
                            if (dd < -3 || dd > 22) continue;
                            var adx = Math.Abs(wx - CX(o));
                            if (dd > 4)
                            {
                                var w = 0.9 + (dd - 4) * 0.2;
                                if (adx < w && !o.Air)
                                {
                                    var a = (1 - adx / w) * (1 - (dd - 4) / 18) * 1.4;
                                    lr += a; lg += a * 0.95; lb += a * 0.8;
                                }
                            }
                            else if (dd < 0.2 && adx < 1.3)
                            {
                                var a = (1 - adx / 1.3) * (1 + dd / 3) * (o.Brake ? 1.6 : 0.6);
                                lr += a; lg += a * 0.08; lb += a * 0.1;
                            }
                            double hg = Math.Max(0, o.Y - wy), spr = 1 + hg * 0.12, fd = 1 / (1 + hg * 0.3);
                            if (adx < 1.25 * spr && dd > -0.4 * spr && dd < 4.3 * spr)
                            {
                                var ex = Math.Min(Math.Min(1, (1.25 * spr - adx) * 1.5), Math.Min((dd + 0.4 * spr) * 1.2, (4.3 * spr - dd) * 1.2));
                                shd = Math.Min(shd, 1 - 0.78 * fd * ex);
                            }
                        }
                        foreach (var l in R.Lights)
                        {
                            double dd = pd - l.D, ldx = wx - l.X, dy = l.Y - wy;
                            var a = l.P * (l.Life / l.Max) / (1 + (dd * dd + ldx * ldx + dy * dy) / l.R);
                            var lc2 = l.C ?? DefaultLight;
                            lr += a * lc2[0]; lg += a * lc2[1]; lb += a * lc2[2];
                        }
                        if (jet != null && jet.T < 5)
                        {
                            double jd = Math.Abs(pd - jet.D - 2), jx = Math.Abs(wx - jet.X);
                            if (jd < 6 && jx < 8) shd *= 1 - 0.5 * (1 - jd / 6) * (1 - jx / 8);
                        }
                        var kk = tx * shd * dark / 255;
                        double rr = cr * kk * lr, gg = cg * kk * lg, bb = cb * kk * lb;
                        var st = s.Tun != 0 ? 0 : Math.Exp(-Math.Pow((px - V.SunX) / 2.6, 2)) * Clamp((z - 6) / 50, 0, 1) * 0.3 * shd;
                        rr += st; gg += st * 0.42; bb += st * 0.38;
                        if (au > 0.55)
                        {
                            var spl = Math.Pow((au - 0.55) / 0.33, 2) * 0.24;
                            var ec = alt ? EDGE_A : EDGE_B;
                            rr += ec[0] / 255 * spl; gg += ec[1] / 255 * spl; bb += ec[2] / 255 * spl;
                        }
                        if (TH.Storm)
                        {
                            var fr = Clamp(z / 60, 0.15, 1) * 0.35 * LF;
                            rr += fr * 0.8; gg += fr * 0.85; bb += fr;
                        }
                        Put(px, r, rr * 255, gg * 255, bb * 255, 1, fog);
                        mask[r * W + px] = 1;
                    }
                }
            }

            if (s.Split != 0)
            {
                Quad(-1, 0, s.FallL, 'L', -gN, -gF);
                Quad(0, 1, s.FallR, 'R', gN, gF);
                if (s.Split == 2) DrawForkTower(s, zn, zf, xn, xf, yn, yf, hy);
            }
            else if (s.FallL == s.FallR) Quad(-1, 1, s.FallL, 'B', 0, 0);
            else
            {
                Quad(-1, 0, s.FallL, 'L', 0, 0);
                Quad(0, 1, s.FallR, 'R', 0, 0);
            }
            foreach (var o in skyBk[n]) DrawSkyObj(o, hy);
            if (s.Tun != 0) DrawTunnel(s, zn, zf, xn, xf, yn, yf, hy);
            if (s.Ring && zn > 1.2) DrawRing(s, zn, xn, yn, hy);
            if (s.Mag != null && zn > 1.2) DrawMaglev(s.Mag, zn, xn, yn, hy);
            if (s.Crane != null && zn > 1.2) DrawCrane(s.Crane, zn, xn, yn, hy);
            if (s.Grp >= 0 && T.Groups[s.Grp].Tower is { } ft && ft.Seg == s.I && zn > 1.5 && n + 3 <= DRAW)
            {
                var n2 = n + ft.N;
                if (ft.Drop < 120) DrawFallingTower(ft, zn, n2 * SEG - frac * SEG, xn, X[n2], hy, s.Y0);
            }
            // gates
            if (s.I % 24 == 0 && s.Tun == 0 && !s.IsCork && s.Split == 0 && s.FallL < 1 && s.FallR < 1 && zn > 1.5)
            {
                double k = F / zn, fog = FogAt(zn);
                double by = hy - (s.Y0 - camY) * k, ty = hy - (s.Y0 + 5.2 - camY) * k;
                double cx = W / 2.0 + (xn - camX) * k, hw = ROADW * 1.12 * k;
                var th = Math.Max(1, Rnd(0.4 * k));
                var start = s.I == 0;
                var col = start ? WHITE_RAIL : ((s.I / 24) & 1) != 0 ? EDGE_A : EDGE_B;
                var bar = start ? Math.Max(2, Rnd(1.2 * k)) : th;
                for (var r = Math.Max(0, Rnd(ty)); r < Math.Min(h, Rnd(by)); r++)
                for (var q = 0; q < th; q++)
                {
                    Put(Rnd(cx - hw) + q, r, col, 0.9, fog);
                    Put(Rnd(cx + hw) - q, r, col, 0.9, fog);
                }
                for (var r = Math.Max(0, Rnd(ty)); r < Math.Min(h, Rnd(ty) + bar); r++)
                for (var x = Math.Max(0, Rnd(cx - hw)); x <= Math.Min(W - 1, Rnd(cx + hw)); x++)
                {
                    var chk = start && ((x + r) & 1) != 0;
                    if (chk) Put(x, r, 20, 20, 30, 0.9, fog);
                    else Put(x, r, col, 0.9, fog);
                }
            }
            // street lamp: pole on the outer edge, arm over the road, glowing head
            if (s.I % 12 == 6 && LampOk(T, s) && s.FallL < 0.5 && s.FallR < 0.5 && zn > 1.5)
            {
                double k = F / zn, fog = FogAt(zn);
                var sd = (((s.I - 6) / 12) & 1) != 0 ? 1 : -1;
                int bx = Rnd(W / 2.0 + (xn + sd * 1.2 * ROADW - camX) * k), hx = Rnd(W / 2.0 + (xn + sd * 0.8 * ROADW - camX) * k);
                int by = Rnd(hy - (s.Y0 - camY) * k), ty = Rnd(hy - (s.Y0 + 5.6 - camY) * k), th = Math.Max(1, Rnd(0.18 * k));
                for (var r = Math.Max(0, ty); r < Math.Min(h, by); r++)
                for (var q = 0; q < th; q++) Put(bx - sd * q, r, Pole, 1, fog);
                if (ty >= 0 && ty < h)
                    for (var x = Math.Min(bx, hx); x <= Math.Max(bx, hx); x++) Put(x, ty, Pole, 1, fog);
                if (ty + 1 >= 0 && ty + 1 < h)
                {
                    Put(hx, ty + 1, LampHead, 1, fog * 0.5);
                    em.Add(new Emit { X = hx, Y = by, Len = Rnd(5.6 * k * 0.9), C = LampHead, I = 0.4 * (1 - fog) });
                    if (k > 5) Put(hx - sd, ty + 1, LampHead, 1, fog * 0.5);
                }
            }
            // sprites in this slice
            var items = bk[n];
            if (items.Count > 0)
            {
                items.Sort(ByFar);
                foreach (var it in items)
                {
                    var vz = (it.Z + frac * SEG - n * SEG) / SEG;
                    var xz = Lerp(X[n], X[n + 1], vz);
                    if (it.C != null) DrawCar(it.C, it.Z, xz, hy, it.C == car);
                    else if (it.J != null) DrawJet(it.J, it.Z, xz, hy, FogAt(it.Z));
                    else
                    {
                        var b = it.B!;
                        double k = F / it.Z, sc = b.Shrink ? b.Life / b.Max : 1;
                        double sx = W / 2.0 + (xz + b.X - camX) * k, sy = hy - (b.Y - camY) * k;
                        var sz = Math.Max(1, Rnd(b.Size * k * 0.5 * (0.4 + 0.6 * sc)));
                        int bx = Rnd(sx), by = Rnd(sy);
                        if (b.E != 0)
                        {
                            var a = b.E * (0.3 + 0.7 * sc);
                            var fg = FogAt(it.Z) * 0.5;
                            for (var yy = 0; yy < sz; yy++)
                            for (var xx = 0; xx < sz; xx++) Put(bx + xx, by + yy, b.C, a, fg);
                            continue;
                        }
                        var hot = b.C[0] > 200 && b.C[2] < 100 ? 1.5 : 0.8;
                        var fo = FogAt(it.Z);
                        for (var yy = 0; yy < sz; yy++)
                        for (var xx = 0; xx < sz; xx++) Put(bx + xx, by + yy, b.C, hot * (yy == 0 ? 1.2 : 0.85), fo);
                    }
                }
            }
        }
        if (beam != null) DrawBeam();
        // wet road: streaked reflections of lamps and tail lights, only on road pixels
        if (TH.Storm)
            foreach (var e in em)
                for (var r = 1; r <= e.Len; r++)
                {
                    var y = e.Y + r;
                    if (y < 0 || y >= h) continue;
                    var rip = Hash(y * 1.7 + Math.Floor(R.Frame / 3.0)) > 0.75 ? (Hash(y * 3.1) > 0.5 ? 1 : -1) : 0;
                    var x = e.X + rip;
                    if (x < 0 || x >= W) continue;
                    var p = y * W + x;
                    if (mask[p] == 0) continue;
                    var a = e.I * Math.Pow(1 - r / (e.Len + 1.0), 1.3) / 255;
                    fb[p * 3] += (float)(e.C[0] * a);
                    fb[p * 3 + 1] += (float)(e.C[1] * a);
                    fb[p * 3 + 2] += (float)(e.C[2] * a);
                }
        emOn = false;
        // screen-space effects
        foreach (var p in V.Sparks)
        {
            var y = Rnd(p.Y);
            if (y >= 0 && y < h) Add(Rnd(p.X), y, p.C, Math.Min(1, p.Life * 4));
        }
        if (TH.Storm && !V.InTun)
        {
            var cnt = h > 40 ? 70 : 40;
            for (var i = 0; i < cnt; i++)
            {
                double sp = 2.2 + Hash(i * 1.3) * 1.4, y = (Hash(i * 3.1) * h * 3 + R.Frame * sp) % (h + 4) - 2;
                var x = Wrap(Hash(i * 5.7) * W * 2 - y * 0.35 - V.Bg * 20, W);
                for (var q = 0; q < 3; q++)
                {
                    var yy = Rnd(y + q);
                    if (yy >= 0 && yy < h) Add(Rnd(x - q * 0.35), yy, Rain, 0.22 + LF * 0.3);
                }
            }
        }
        if (car.BoostT > 0 && car.Falling <= 0)
        {
            for (var i = 0; i < 7; i++)
            {
                double a = rnd.NextDouble() * Math.PI * 2, r0 = (h > 40 ? 26 : 20) + rnd.NextDouble() * 8;
                for (var q = 0; q < 4; q++)
                {
                    int x = Rnd(W / 2.0 + Math.Cos(a) * (r0 + q)), y = Rnd(hy + 4 + Math.Sin(a) * (r0 + q) * 0.6);
                    if (y >= 0 && y < h) Add(x, y, Streak, 0.35);
                }
            }
        }
    }

    private static readonly double[] DefaultLight = { 1, 0.55, 0.2 }, RocketCol = { 255, 235, 170 }, Pole = { 50, 44, 66 }, LampHead = { 1000, 720, 420 };
    private static readonly double[] Rain = { 130, 140, 185 }, Streak = { 140, 200, 255 };
}
