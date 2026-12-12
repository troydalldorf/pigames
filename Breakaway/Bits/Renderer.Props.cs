using static Breakaway.Bits.K;

namespace Breakaway.Bits;

public sealed partial class Renderer
{
    private static readonly double[] Black = { 0, 0, 0 };

    /// <summary>Text into the lit scene (a car's name label), with the prototype's drop shadow.</summary>
    private void TextFb(string str, int x, int y, double[] col)
    {
        for (var pass = 0; pass < 2; pass++)
        {
            var cx = x;
            foreach (var ch in str)
            {
                var g = Frame.Glyph(ch);
                for (var i = 0; i < 15; i++)
                {
                    if (g[i] != '1') continue;
                    int px = cx + i % 3, py = y + i / 3;
                    if (pass == 0)
                    {
                        Put(px + 1, py + 1, Black);
                        Put(px + 1, py, Black);
                    }
                    else Put(px, py, col);
                }
                cx += 4;
            }
        }
    }

    // ---------------------------------------------------------------- cars

    private void DrawCar(Car c, double z, double xz, int hy, bool own)
    {
        var k = V.F / z;
        var sx = W / 2.0 + (xz + CX(c) - V.CamX) * k;
        var sy = hy - (c.Y + (c.Hovering ? 0.7 : 0) - (V.CamY ?? 0)) * k;
        var pxw = 2.2 * k;
        var fog = Math.Pow(Clamp((z - 24) / (DRAW * SEG - 24), 0, 1), 1.2) * 0.85;
        if (own)
        {
            V.OwnX = sx;
            V.OwnY = sy;
            V.OwnW = pxw;
        }
        if (TH.Island && c.Y < R.T.SeaY) return; // gone under
        if (c.Inv > 0 && ((R.Frame >> 2) & 1) != 0) return;
        if (c.Crash > 0 || c.Falling > 0)
        {
            if (!(c.Boom && c.Crash > 0)) Tumble(c, sx, sy, pxw, fog);
            return;
        }
        var top = LitCar(c, sx, sy, pxw, fog, c.Spr, c.Lean, c.Brake, c.BoostT, c.Pa, c.Pw, c.Color);
        if (!own && c.Player >= 0 && z < 60 && top - 6 >= 0 && top - 1 <= h) TextFb(c.Name, Rnd(sx) - 3, top - 6, c.Color);
    }

    private static readonly string[] SPR2 = { "....gwwwwwwg....", "...gggggggggg...", "..HHHHHHHHHHHH..", ".bBBBBBBBBBBBBb.", "brrrBBBBBBBBrrrb", "bBBBBDDDDDDBBBBb", ".DDDDDDDDDDDDDD.", ".KKk........kKK." };

    // Rear view, 16x8: glass with a sky reflection, a lit shoulder line, flanks in shade, glowing tail
    // lights, a dark diffuser and tyres. Lit by the sky and by the nearest street lamp.
    private int LitCar(Car c, double sx, double sy, double pxw, double fog, string[] spr, double lean, bool brake, double boostT, double pa, PowerDef pw, double[] b)
    {
        var lamp = LampAt(R.T, c.D + 2, CX(c)) * 0.7;
        double l0 = AMB[0] + KEY[0] * 0.85 + lamp * LAMP[0], l1 = AMB[1] + KEY[1] * 0.85 + lamp * LAMP[1], l2 = AMB[2] + KEY[2] * 0.85 + lamp * LAMP[2];
        var tail = brake ? TailBrake : TailOn;
        if (pxw < 3)
        {
            int y = Rnd(sy) - 1, x = Rnd(sx);
            if (y >= 0 && y < h)
            {
                Put(x - 1, y, tail, 1, fog);
                Put(x + 1, y, tail, 1, fog);
                Put(x, y, b[0] * l0, b[1] * l1, b[2] * l2, 1, fog);
            }
            return y;
        }
        int dw = Math.Max(5, Rnd(pxw * 1.05)), dh = Math.Max(3, Rnd(pxw / 2));
        int x0 = Rnd(sx - dw / 2.0), y0 = Rnd(sy - dh);
        for (var yy = 0; yy < dh; yy++)
        {
            var y = y0 + yy;
            if (y < 0 || y >= h) continue;
            var sr = Math.Min(7, yy * 8 / dh);
            var shift = sr < 3 ? Rnd(lean * dw / 14) : 0;
            for (var xx = 0; xx < dw; xx++)
            {
                var sc = Math.Min(15, xx * 16 / dw);
                var ch = spr[sr][sc];
                if (ch == '.') continue;
                var m = true;
                double r, g, bl;
                switch (ch)
                {
                    case 'w':
                    {
                        var st = (sc + sr * 2) % 7 < 2 ? 1.5 : 1;
                        r = 120 * st; g = 135 * st; bl = 190 * st; m = false;
                        break;
                    }
                    case 'g': r = 22; g = 26; bl = 46; break;
                    case 'H': r = b[0] * 1.15 + 40; g = b[1] * 1.15 + 40; bl = b[2] * 1.15 + 45; break;
                    case 'B':
                    {
                        var f = 0.98 - (sr - 3) * 0.1 - Math.Abs(sc - 7.5) / 7.5 * 0.12;
                        r = b[0] * f; g = b[1] * f; bl = b[2] * f;
                        break;
                    }
                    case 'b': r = b[0] * 0.45; g = b[1] * 0.45; bl = b[2] * 0.45; break;
                    case 'r': r = tail[0]; g = tail[1]; bl = tail[2]; m = false; break;
                    case 'D': r = 16; g = 14; bl = 22; break;
                    case 'K': r = 8; g = 8; bl = 11; break;
                    default: r = 70; g = 70; bl = 84; break;
                }
                if (m)
                {
                    r *= l0; g *= l1; bl *= l2;
                }
                Put(x0 + xx + shift, y, r, g, bl, 1, fog);
            }
        }
        if (pa > 0 && (pw.Key == "shield" || pw.Key == "hover"))
        {
            var col = pw.Key == "shield" ? ShieldCol : HoverCol;
            var pulse = 0.6 + 0.4 * Math.Sin(R.Frame * 0.5);
            double cr = col[0] * 1.8 * pulse, cg = col[1] * 1.8 * pulse, cb = col[2] * 1.8 * pulse;
            if (pw.Key == "shield")
            {
                double rx = dw * 0.68, ry = dh * 0.95, cx = sx, cy = y0 + dh / 2.0;
                for (var a = 0; a < 48; a++)
                {
                    var t = a / 48.0 * Math.PI * 2;
                    var y = Rnd(cy + Math.Sin(t) * ry);
                    if (y >= 0 && y < h) Put(Rnd(cx + Math.Cos(t) * rx), y, cr, cg, cb, 1, fog * 0.5);
                }
            }
            else
                for (var x = x0 + 1; x < x0 + dw - 1; x++)
                    if ((x + R.Frame) % 3 != 0)
                    {
                        var y = y0 + dh;
                        if (y >= 0 && y < h) Put(x, y, cr, cg, cb, 1, fog * 0.5);
                    }
        }
        if (emOn && pxw > 4)
        {
            var tl = Rnd(dw * 2.5 / 16);
            em.Add(new Emit { X = x0 + tl, Y = y0 + dh, Len = Rnd(dh * 1.3), C = tail, I = 0.35 * (1 - fog) });
            em.Add(new Emit { X = x0 + dw - 1 - tl, Y = y0 + dh, Len = Rnd(dh * 1.3), C = tail, I = 0.35 * (1 - fog) });
        }
        if (boostT > 0 && pxw > 6)
        {
            int fy = y0 + dh - 2, fl = (R.Frame >> 1) & 1;
            Put(Rnd(sx) - 2, fy, fl != 0 ? FlameA : FlameB);
            Put(Rnd(sx) + 1, fy, fl != 0 ? FlameB : FlameA);
            Put(Rnd(sx) - 1 + fl, fy + 1, FlameC);
        }
        return y0;
    }

    private static readonly double[] TailBrake = { 820, 150, 150 }, TailOn = { 560, 50, 70 }, ShieldCol = { 90, 220, 255 }, HoverCol = { 80, 255, 160 };
    private static readonly double[] FlameA = { 700, 420, 120 }, FlameB = { 260, 380, 700 }, FlameC = { 600, 200, 60 };

    // A wrecked or falling car, rolling: the rear-view sprite turned about its centre.
    private void Tumble(Car c, double sx, double sy, double pxw, double fog)
    {
        int dw = Math.Max(4, Rnd(pxw * 1.05)), dh = Math.Max(2, Rnd(pxw / 2));
        double s = dw / 16.0, cx = sx, cy = sy - dh / 2.0, ca = Math.Cos(-c.Spin), sa = Math.Sin(-c.Spin);
        var rad = (int)Math.Ceiling(dw / 2.0) + 1;
        var b = c.Color;
        var spr = c.Spr;
        for (var dy = -rad; dy <= rad; dy++)
        {
            var y = Rnd(cy + dy);
            if (y < 0 || y >= h) continue;
            for (var dx = -rad; dx <= rad; dx++)
            {
                double u = (dx * ca - dy * sa) / s + 8, v = (dx * sa + dy * ca) / (dh / 8.0) + 4;
                if (u < 0 || u >= 16 || v < 0 || v >= 8) continue;
                var ch = spr[(int)v][(int)u];
                if (ch == '.') continue;
                double r, g, bl;
                if (ch == 'r') { r = 560; g = 40; bl = 60; }
                else if (ch is 'w' or 'g') { r = 60; g = 70; bl = 100; }
                else if (ch is 'K' or 'D') { r = 12; g = 12; bl = 16; }
                else
                {
                    var f = (ch == 'H' ? 1.2 : ch == 'b' ? 0.5 : 0.9) * 0.75;
                    r = b[0] * f; g = b[1] * f; bl = b[2] * f;
                }
                Put(Rnd(cx + dx), y, r, g, bl, 1, fog);
            }
        }
        if (c.Crash > 0 && (R.Frame & 1) != 0) Put(Rnd(cx), Rnd(cy) - Rnd(dh / 2.0) - 1, 700, 300, 80, 1, fog);
    }

    // A jet seen from below and behind, 20x7 over a 16 m wingspan, with engine glow and nav lights.
    private static readonly string[] JET = { ".........FF.........", ".........FF.........", "....HHHHHBBHHHHH....", ".........BB.........", "WWWWWWWWBBBBWWWWWWWW", "G.....EE.BB.EE.....R", "......ee....ee......" };
    private static readonly double[] JetGlow = { 900, 420, 140 };

    private void DrawJet(Jet j, double z, double xz, int hy, double fog)
    {
        var k = V.F / z;
        double sx = W / 2.0 + (xz + j.X - V.CamX) * k, sy = hy - (j.Y - (V.CamY ?? 0)) * k, pxw = 16 * k;
        bool blink = ((R.Frame >> 4) & 1) != 0, strobe = R.Frame % 50 < 3;
        if (pxw < 4)
        {
            int y = Rnd(sy), x = Rnd(sx);
            if (y >= 0 && y < h)
            {
                Put(x, y, JetGlow, 1, fog * 0.5);
                if (blink)
                {
                    Put(x - 1, y, 255, 40, 40);
                    Put(x + 1, y, 40, 255, 80);
                }
            }
            return;
        }
        int dw = Rnd(pxw), dh = Math.Max(3, Rnd(pxw * 7 / 20));
        int x0 = Rnd(sx - dw / 2.0), y0 = Rnd(sy - dh / 2.0);
        for (var yy = 0; yy < dh; yy++)
        {
            var y = y0 + yy;
            if (y < 0 || y >= h) continue;
            var sr = Math.Min(6, yy * 7 / dh);
            for (var xx = 0; xx < dw; xx++)
            {
                var sc = Math.Min(19, xx * 20 / dw);
                var ch = JET[sr][sc];
                double[]? c = ch switch
                {
                    'W' => new double[] { 82, 86, 104 },
                    'B' => new double[] { 118, 122, 140 },
                    'H' or 'F' => new double[] { 96, 100, 120 },
                    'E' => new double[] { 50, 50, 60 },
                    'e' => JetGlow,
                    'G' => blink ? new double[] { 60, 255, 110 } : new double[] { 20, 50, 30 },
                    'R' => blink ? new double[] { 255, 50, 50 } : new double[] { 60, 15, 15 },
                    _ => null,
                };
                if (c == null) continue;
                if (ch == 'F' && strobe) c = new double[] { 900, 900, 900 };
                Put(x0 + xx, y, c, ch is 'e' or 'G' or 'R' ? 1 : 0.9, fog);
            }
        }
    }

    // ---------------------------------------------------------------- towers

    private void FillPoly(ReadOnlySpan<(double X, double Y)> pts, Action<int, int> fn)
    {
        double y0 = double.PositiveInfinity, y1 = double.NegativeInfinity;
        foreach (var p in pts)
        {
            if (p.Y < y0) y0 = p.Y;
            if (p.Y > y1) y1 = p.Y;
        }
        int r0 = Math.Max(0, (int)Math.Ceiling(y0 - 0.5)), r1 = Math.Min(h - 1, (int)Math.Floor(y1 - 0.5));
        for (var r = r0; r <= r1; r++)
        {
            var yc = r + 0.5;
            double xa = double.PositiveInfinity, xb = double.NegativeInfinity;
            for (var i = 0; i < pts.Length; i++)
            {
                var a = pts[i];
                var b = pts[(i + 1) % pts.Length];
                if ((a.Y <= yc && b.Y > yc) || (b.Y <= yc && a.Y > yc))
                {
                    var x = a.X + (yc - a.Y) * (b.X - a.X) / (b.Y - a.Y);
                    if (x < xa) xa = x;
                    if (x > xb) xb = x;
                }
            }
            if (xa > xb) continue;
            for (var px = Math.Max(0, (int)Math.Ceiling(xa - 0.5)); px <= Math.Min(W - 1, (int)Math.Floor(xb - 0.5)); px++) fn(px, r);
        }
    }

    // The toppling tower: a box hinged on its inner base edge, rotating about the track direction.
    // Faces are filled far to near; the front face carries the windows, found by undoing the rotation.
    private void DrawFallingTower(Tower tw, double zn, double zf, double xn, double xf, int hy, double roadY)
    {
        double bse = roadY - 2, c = Math.Cos(tw.Th), sn = Math.Sin(tw.Th), F = V.F, camX = V.CamX, camY = V.CamY ?? 0;
        DrawTower(new Bld { Id = 900 + tw.Seg, Side = tw.Side, X0 = tw.X0, W = tw.W, Top = bse, Warm = true }, zn, zf, xn, xf, hy, roadY);
        (double Sx, double Sy, double Z, double X, double Y) Pt(double u, double v, bool far)
        {
            double uu = u * c - v * sn, vv = u * sn + v * c, z = far ? zf : zn, k = F / z;
            double x = (far ? xf : xn) + tw.Side * (tw.X0 + uu), y = bse + vv - tw.Drop;
            return (W / 2.0 + (x - camX) * k, hy - (y - camY) * k, z, x, y);
        }
        (double U, double V)[] q = { (0, 0), (tw.W, 0), (tw.W, tw.Hgt), (0, tw.Hgt) };
        var nr = q.Select(p => Pt(p.U, p.V, false)).ToArray();
        var fr = q.Select(p => Pt(p.U, p.V, true)).ToArray();
        var faces = new List<(List<(double Sx, double Sy, double Z, double X, double Y)> P, double Up, bool Front, double Dist)>
        {
            (new() { nr[0], nr[3], fr[3], fr[0] }, -sn, false, 0), // inner face
            (new() { nr[1], nr[2], fr[2], fr[1] }, sn, false, 0), // outer face
            (new() { nr[3], nr[2], fr[2], fr[3] }, c, false, 0), // roof
            (new() { nr[0], nr[1], fr[1], fr[0] }, -c, false, 0), // underside
            (nr.ToList(), 0.3, true, 0),
        };
        for (var i = 0; i < faces.Count; i++)
        {
            var f = faces[i];
            f.Dist = f.P.Sum(p => p.Z * p.Z + (p.X - camX) * (p.X - camX) + (p.Y - camY) * (p.Y - camY));
            faces[i] = f;
        }
        var sorted = faces.OrderByDescending(f => f.Dist).ToList();
        double fog = FogAt(zn), k1 = F / zn;
        foreach (var f in sorted)
        {
            var shd = 0.4 + 0.75 * Clamp(f.Up * 0.8 + 0.25, 0, 1);
            double r = 84 * shd * (AMB[0] + KEY[0] * 0.5) * 1.7, g = 78 * shd * (AMB[1] + KEY[1] * 0.5) * 1.7, b = 104 * shd * (AMB[2] + KEY[2] * 0.5) * 1.7;
            var pts = f.P.Select(p => (p.Sx, p.Sy)).ToArray();
            var front = f.Front;
            FillPoly(pts, (px, row) =>
            {
                double tr = r, tg = g, tb = b;
                if (front)
                {
                    double x = camX + (px + 0.5 - W / 2.0) / k1 - xn, y = camY + (hy - row - 0.5) / k1;
                    double uu = tw.Side * x - tw.X0, vv = y - bse + tw.Drop;
                    double u = uu * c + vv * sn, v = -uu * sn + vv * c;
                    double cx = Math.Floor(u / 1.8), cy = Math.Floor(v / 2.4), fx = u / 1.8 - cx, fy = v / 2.4 - cy;
                    const double em = 1.2;
                    if (k1 <= 1.3)
                    {
                        var a = 0.22 + 0.12 * Hash(tw.Seg + cy);
                        tr = Lerp(r, 255 * em, a); tg = Lerp(g, 185 * em, a); tb = Lerp(b, 110 * em, a);
                    }
                    else if (fx > 0.25 && fx < 0.8 && fy > 0.2 && fy < 0.75 && Hash(tw.Seg * 7.7 + cx * 7.3 + cy * 13.1) > 0.5)
                    {
                        tr = 255 * em * 0.85; tg = 185 * em * 0.85; tb = 110 * em * 0.85;
                    }
                    if (v > tw.Hgt - 1.2) { tr *= 1.4; tg *= 1.4; tb *= 1.4; }
                }
                Put(px, row, tr, tg, tb, 1, fog);
            });
        }
        var top = Pt(tw.W / 2, tw.Hgt + 0.8, false);
        if (((R.Frame >> 3) & 1) != 0 && top.Sy >= 0 && top.Sy < h) Put(Rnd(top.Sx), Rnd(top.Sy), 900, 70, 70);
    }

    // A tower beside the deck: its face towards the road, then its front face, windows lit at random.
    private void DrawTower(Bld b, double zn, double zf, double xn, double xf, int hy, double roadY)
    {
        double F = V.F, camX = V.CamX, camY = V.CamY ?? 0;
        var sg = b.Side;
        double inner = sg * b.X0, outer = sg * (b.X0 + b.W);
        double k1 = F / zn, k2 = F / zf;
        var winC = b.Warm ? WarmWin : CoolWin;
        const double em = 1.25;
        var ab = TH.Abyss1;
        void Shade(double wy, double lx, bool side, double z, int px, int row, double fog)
        {
            // lx: metres along the face; wy: world height
            var below = Clamp((roadY - wy) / 45, 0, 1);
            var f = side ? 0.55 : 0.95;
            double r = 38 * (AMB[0] + KEY[0] * 0.5) * f * 1.6, g = 34 * (AMB[1] + KEY[1] * 0.5) * f * 1.6, bl = 56 * (AMB[2] + KEY[2] * 0.5) * f * 1.6;
            var cell = F / z;
            double cx = Math.Floor(lx / 1.8), cy = Math.Floor((b.Top - wy) / 2.4);
            var on = Hash(b.Id * 31.7 + cx * 7.3 + cy * 13.1) > 0.58;
            if (cell < 1.3)
            {
                var a = 0.16 * (Hash(b.Id * 3.1 + cy) * 0.6 + 0.4);
                r = Lerp(r, winC[0] * em, a); g = Lerp(g, winC[1] * em, a); bl = Lerp(bl, winC[2] * em, a);
            }
            else
            {
                double fx = lx / 1.8 - cx, fy = (b.Top - wy) / 2.4 - cy;
                if (on && fx > 0.25 && fx < 0.8 && fy > 0.3 && fy < 0.85) { r = winC[0] * em * 0.85; g = winC[1] * em * 0.85; bl = winC[2] * em * 0.85; }
            }
            if (b.Sign && !side && lx > 0.4 && lx < 1.3 && wy < b.Top - 2 && wy > b.Top - 14) { r = 520; g = 60; bl = 300; }
            if (wy > b.Top - 0.6) { r *= 1.35; g *= 1.35; bl *= 1.35; }
            var d = below * 0.85;
            Put(px, row, Lerp(r, ab[0], d), Lerp(g, ab[1], d), Lerp(bl, ab[2], d), 1, fog);
        }
        // side face: columns between the near and far inner edges
        double sxN = W / 2.0 + (xn + inner - camX) * k1, sxF = W / 2.0 + (xf + inner - camX) * k2;
        if (Math.Abs(sxN - sxF) >= 0.5)
        {
            double a = Math.Min(sxN, sxF), c2 = Math.Max(sxN, sxF);
            for (var px = Math.Max(0, (int)Math.Ceiling(a - 0.5)); px <= Math.Min(W - 1, (int)Math.Floor(c2 - 0.5)); px++)
            {
                var t = Clamp((px + 0.5 - sxN) / (sxF - sxN), 0, 1);
                double z = 1 / Lerp(1 / zn, 1 / zf, t), k = F / z, fog = FogAt(z);
                var top = Math.Max(0, (int)Math.Ceiling(hy - (b.Top - camY) * k));
                for (var row = top; row < h; row++) Shade(camY + (hy - row - 0.5) / k, z - zn, true, z, px, row, fog);
            }
        }
        // front face
        double fa = W / 2.0 + (xn + Math.Min(inner, outer) - camX) * k1, fbx = W / 2.0 + (xn + Math.Max(inner, outer) - camX) * k1;
        var top2 = Math.Max(0, (int)Math.Ceiling(hy - (b.Top - camY) * k1));
        var fog2 = FogAt(zn);
        for (var px = Math.Max(0, (int)Math.Ceiling(fa - 0.5)); px <= Math.Min(W - 1, (int)Math.Floor(fbx - 0.5)); px++)
        {
            var wx = camX + (px + 0.5 - W / 2.0) / k1 - xn;
            var lx = sg * wx - b.X0;
            for (var row = top2; row < h; row++) Shade(camY + (hy - row - 0.5) / k1, lx, false, zn, px, row, fog2);
        }
        // rooftop beacon
        if (((R.Frame >> 5) & 1) != 0)
        {
            int bx = Rnd((fa + fbx) / 2), by = Rnd(hy - (b.Top + 0.6 - camY) * k1);
            if (by >= 0 && by < h) Put(bx, by, 800, 60, 60, 1, fog2 * 0.6);
        }
    }

    private static readonly double[] WarmWin = { 255, 185, 110 }, CoolWin = { 120, 205, 255 };

    // ---------------------------------------------------------------- sky traffic

    private void DrawSkyObj(SkyItem it, int hy)
    {
        var o = it.O;
        double x = Lerp(X[it.N], X[it.N + 1], it.Vz), k = V.F / it.Z, fog = FogAt(it.Z) * 0.8, camY = V.CamY ?? 0;
        double sx = W / 2.0 + (x + o.X - V.CamX) * k, sy = hy - (o.Y - camY) * k;
        if (o.Kind == "blimp")
        {
            double rx = 13 * k, ry = 4.2 * k;
            for (var r = Math.Max(0, (int)Math.Floor(sy - ry * 1.3)); r <= Math.Min(h - 1, (int)Math.Ceiling(sy + ry * 1.3)); r++)
            for (var px = Math.Max(0, (int)Math.Floor(sx - rx)); px <= Math.Min(W - 1, (int)Math.Ceiling(sx + rx * 1.1)); px++)
            {
                double nx = (px + 0.5 - sx) / rx, ny = (r + 0.5 - sy) / ry, q = nx * nx + ny * ny;
                var fin = nx > 0.75 && nx < 1.1 && Math.Abs(ny) < 1.3 && Math.Abs(ny) > 0.5;
                if (q > 1 && !fin) continue;
                // LED sign along the flank, text scrolling from the right
                double wx = (px + 0.5 - sx) / k, wy = (sy - r - 0.5) / k;
                if (Math.Abs(wx) < 9 && wy < 1.6 && wy > -2.3)
                {
                    var gc = (int)Math.Floor((wx + 9 + R.Tm * 4) / 0.8);
                    var ch = o.Msg[(int)(Math.Floor(gc / 4.0) % o.Msg.Length + o.Msg.Length) % o.Msg.Length];
                    int col = ((gc % 4) + 4) % 4, row = (int)Math.Floor((1.6 - wy) / 0.78);
                    var g = Frame.Glyph(ch);
                    var on = col < 3 && row >= 0 && row < 5 && g[row * 3 + col] == '1';
                    if (on) Put(px, r, 700, 420, 120, 1, fog * 0.5);
                    else Put(px, r, 24, 16, 30, 1, fog * 0.5);
                    continue;
                }
                var lt = 0.45 + 0.6 * Clamp(-ny * 0.7 + 0.3, 0, 1);
                Put(px, r, 150, 140, 175, lt * 0.8, fog);
            }
            if (((R.Frame >> 4) & 1) != 0)
            {
                var y = Rnd(sy + ry);
                if (y >= 0 && y < h) Put(Rnd(sx), y, 900, 80, 80, 1, fog * 0.4);
            }
            return;
        }
        // helicopter: body, tail, rotor blur, blinking light; the beam is drawn after the road
        double bw = Math.Max(2, 2.2 * k), bh = Math.Max(1, 1.3 * k);
        for (var r = Math.Max(0, (int)Math.Floor(sy - bh / 2)); r <= Math.Min(h - 1, (int)Math.Ceiling(sy + bh / 2)); r++)
        for (var px = Math.Max(0, (int)Math.Floor(sx - bw / 2)); px <= Math.Min(W - 1, (int)Math.Ceiling(sx + bw / 2)); px++)
            if (r < sy) Put(px, r, 60, 56, 74, 1, fog);
            else Put(px, r, 34, 30, 44, 1, fog);
        int ry2 = Rnd(sy - bh / 2 - Math.Max(1, 0.4 * k));
        var rw = Math.Max(1, 4.5 * k * Math.Abs(Math.Cos(R.Frame * 0.9)));
        if (ry2 >= 0 && ry2 < h)
            for (var px = Rnd(sx - rw); px <= Rnd(sx + rw); px++) Put(px, ry2, 140, 140, 160, 0.7, fog);
        for (var q = 1; q < 2.4 * k; q++)
        {
            var y = Rnd(sy - q * 0.15);
            if (y >= 0 && y < h) Put(Rnd(sx + bw / 2 + q * 0.6), y, 50, 46, 62, 1, fog);
        }
        if (((R.Frame >> 3) & 1) != 0)
        {
            var y = Rnd(sy + bh / 2);
            if (y >= 0 && y < h) Put(Rnd(sx), y, 900, 80, 80, 1, fog * 0.4);
        }
        if (o.Spot != null)
        {
            var t = o.Spot;
            var zr = t.D + 2 - V.CamD;
            if (zr > 1)
            {
                var n = (int)Clamp(Math.Floor(zr / SEG), 0, DRAW - 1);
                var xt = X[n];
                beam = new Beam { X0 = sx, Y0 = sy + bh / 2, X1 = W / 2.0 + (xt + CX(t) - V.CamX) * V.F / zr, Y1 = hy - (t.Y - camY) * V.F / zr, W0 = 0.6, W1 = 2.4 * V.F / zr };
            }
        }
    }

    private static readonly double[] BeamCol = { 200, 215, 255 };

    private void DrawBeam()
    {
        var b = beam!;
        var n = (int)Math.Ceiling(Math.Sqrt((b.X1 - b.X0) * (b.X1 - b.X0) + (b.Y1 - b.Y0) * (b.Y1 - b.Y0)));
        for (var i = 0; i <= n; i++)
        {
            var t = i / (double)Math.Max(1, n);
            double x = Lerp(b.X0, b.X1, t), w = Lerp(b.W0, b.W1, t);
            var y = Rnd(Lerp(b.Y0, b.Y1, t));
            if (y < 0 || y >= h) continue;
            for (var q = Rnd(x - w); q <= Rnd(x + w); q++) Add(q, y, BeamCol, 0.05 * (1 - Math.Abs(q - x) / (w + 1)));
        }
    }

    // ---------------------------------------------------------------- set pieces

    private (double X, double Y) Proj(int hy, double z, double x, double y) => (W / 2.0 + (x - V.CamX) * V.F / z, hy - (y - (V.CamY ?? 0)) * V.F / z);

    // The tower between the fork's branches: its two inner faces, one slice at a time, and its nose at the first slice.
    // On Island Run it is a sea stack of warm rock, standing in the water.
    private const double GAP_T = 6.0;

    private void DrawForkTower(Seg s, double zn, double zf, double xn, double xf, double yn, double yf, int hy)
    {
        var fog = FogAt(zn);
        var gi = GAP_T;
        var island = TH.Island;
        var bottom = island ? R.T.SeaY : -1e9;
        double lo = island ? Math.Max(yn - 18, bottom) : yn - 18, lof = island ? Math.Max(yf - 18, bottom) : yf - 18;
        var camY = V.CamY ?? 0;
        for (var sd = -1; sd <= 1; sd += 2)
        {
            if ((V.CamX - (xn + sd * gi)) * sd > 0) continue; // only faces turned toward the camera
            var a = Proj(hy, zn, xn + sd * gi, lo);
            var b = Proj(hy, zn, xn + sd * gi, yn + 30);
            var c = Proj(hy, zf, xf + sd * gi, yf + 30);
            var d = Proj(hy, zf, xf + sd * gi, lof);
            var side = sd;
            FillPoly(new[] { a, b, c, d }, (x, r) =>
            {
                var wy = (hy - r - 0.5) * zn / V.F + camY - yn;
                if (island)
                {
                    var n = VNoise(wy * 0.6 + s.I * 0.3, x * 0.2 + side);
                    var m = (side < 0 ? 0.95 : 0.75) * (0.75 + 0.5 * n);
                    var foam = wy + yn < bottom + 0.9;
                    if (foam) Put(x, r, 200, 220, 225, 0.9, fog);
                    else Put(x, r, 120 * m, 82 * m, 70 * m, 0.8, fog);
                    return;
                }
                var fy = Wrap(wy, 3);
                var win = fy > 1 && fy < 2.2 && Hash(s.I * 3.1 + Math.Floor(wy / 3) * 7.7 + side) > 0.45;
                if (win)
                {
                    if (Hash(s.I + Math.Floor(wy / 3)) > 0.5) Put(x, r, 255, 190, 110, 1.1, fog);
                    else Put(x, r, 120, 200, 255, 1.1, fog);
                }
                else Put(x, r, 70, 64, 88, (side < 0 ? 0.95 : 0.75) * 0.8, fog);
            });
        }
        if (!s.Tw || zn < 1.5) return;
        var na = Proj(hy, zn, xn - gi, lo);
        var nb = Proj(hy, zn, xn + gi, yn + 30);
        for (var r = Math.Max(0, (int)Math.Floor(nb.Y)); r < Math.Min(h, (int)Math.Ceiling(na.Y)); r++)
        for (var x = Math.Max(0, (int)Math.Floor(na.X)); x <= Math.Min(W - 1, (int)Math.Ceiling(nb.X)); x++)
        {
            var wy = (hy - r - 0.5) * zn / V.F + camY - yn;
            var chev = Math.Abs(wy) < 1.6 && ((((int)Math.Floor((x - na.X) / 2) + (wy > 0 ? 0 : 1)) & 1) != 0);
            if (chev) Put(x, r, 255, 200, 40, 1.4, fog);
            else if (island) Put(x, r, 110, 76, 66, 0.85 * (0.8 + 0.4 * VNoise(wy * 0.5, x * 0.3)), fog);
            else Put(x, r, 84, 78, 104, 0.85, fog);
        }
    }

    // Tunnel: walls and ceiling for one slice; the first slice adds the tower's face around the portal.
    private const double TUN_W = ROADW + 0.5, TUN_H = 4.8;
    private static readonly double[] Wall = { 62, 58, 74 }, Ceil = { 44, 40, 56 }, Stone = { 70, 64, 88 };

    private void DrawTunnel(Seg s, double zn, double zf, double xn, double xf, double yn, double yf, int hy)
    {
        var fog = FogAt(zn);
        var lit = (s.I & 1) == 0;
        var nL = Proj(hy, zn, xn - TUN_W, yn);
        var nLt = Proj(hy, zn, xn - TUN_W, yn + TUN_H);
        var fL = Proj(hy, zf, xf - TUN_W, yf);
        var fLt = Proj(hy, zf, xf - TUN_W, yf + TUN_H);
        var nR = Proj(hy, zn, xn + TUN_W, yn);
        var nRt = Proj(hy, zn, xn + TUN_W, yn + TUN_H);
        var fR = Proj(hy, zf, xf + TUN_W, yf);
        var fRt = Proj(hy, zf, xf + TUN_W, yf + TUN_H);
        const double wf = 0.7;
        void Paint((double X, double Y)[] pts, double f)
        {
            FillPoly(pts, (x, r) =>
            {
                var t = (r - pts[1].Y) / Math.Max(1, pts[0].Y - pts[1].Y);
                if (t > 0.38 && t < 0.5)
                {
                    Put(x, r, 255 * 1.6, 150 * 1.6, 50 * 1.6, 1, fog);
                    return;
                }
                Put(x, r, Wall, f, fog);
            });
        }
        Paint(new[] { nL, nLt, fLt, fL }, wf * (lit ? 1.1 : 0.85));
        Paint(new[] { nR, nRt, fRt, fR }, wf * (lit ? 1 : 0.78));
        FillPoly(new[] { nLt, nRt, fRt, fLt }, (x, r) =>
        {
            var u = (x + 0.5 - (nLt.X + nRt.X) / 2) / Math.Max(1, (nRt.X - nLt.X) / 2);
            if (lit && Math.Abs(u) < 0.12) Put(x, r, 255 * 2.2, 225 * 2.2, 170 * 2.2, 1, fog * 0.5);
            else Put(x, r, Ceil, wf, fog);
        });
        if (s.Tun != 2 || zn < 2) return;
        // the tower around the portal: a wide lit face from the abyss up past the top of the view
        double k = V.F / zn, camY = V.CamY ?? 0, cx = W / 2.0 + (xn - V.CamX) * k;
        double yTop = hy - (yn + 46 - camY) * k, yBot = hy - (yn - 16 - camY) * k;
        double hx0 = cx - TUN_W * k, hx1 = cx + TUN_W * k, hTop = hy - (yn + TUN_H - camY) * k, hBot = hy - (yn - THICK - camY) * k;
        for (var r = Math.Max(0, (int)Math.Floor(yTop)); r < Math.Min(h, (int)Math.Ceiling(yBot)); r++)
        for (var x = Math.Max(0, (int)Math.Floor(cx - 26 * k)); x <= Math.Min(W - 1, (int)Math.Ceiling(cx + 26 * k)); x++)
        {
            if (x + 0.5 > hx0 && x + 0.5 < hx1 && r + 0.5 > hTop && r + 0.5 < hBot) continue;
            double wx = (x + 0.5 - cx) / k, wy = (hy - r - 0.5) / k + camY - yn;
            double fy = Wrap(wy, 3.2), fx = Wrap(wx, 2.6);
            var arch = Math.Abs(wx) < TUN_W + 0.9 && wy < TUN_H + 0.9 && wy > -THICK;
            if (arch) Put(x, r, EDGE_A, 1.6, fog);
            else if (fy > 1.0 && fy < 2.4 && fx > 0.7 && fx < 2.0 && Hash(Math.Floor(wx / 2.6) * 7.1 + Math.Floor(wy / 3.2) * 3.3) > 0.4)
                Put(x, r, Hash(Math.Floor(wx / 2.6) * 1.3 + Math.Floor(wy / 3.2) * 9.1) > 0.5 ? WarmWin2 : CoolWin2, 1.1, fog);
            else Put(x, r, Stone, 0.8, fog);
        }
    }

    private static readonly double[] WarmWin2 = { 255, 190, 110 }, CoolWin2 = { 120, 200, 255 };

    // Neon hoops around the corkscrew, one every few slices.
    private void DrawRing(Seg s, double zn, double xn, double yn, int hy)
    {
        double k = V.F / zn, fog = FogAt(zn), rad = ROADW + 1.3, cy = yn + 2.2, camY = V.CamY ?? 0;
        var col = ((s.I >> 1) & 1) != 0 ? EDGE_A : EDGE_B;
        int n = Math.Max(24, Rnd(rad * k * 7)), th = Math.Max(1, Rnd(0.25 * k));
        double cr = col[0] * 1.8, cg = col[1] * 1.8, cb = col[2] * 1.8;
        for (var i = 0; i < n; i++)
        {
            double a = i / (double)n * Math.PI * 2, sn = Math.Sin(a);
            if (sn < -0.32) continue;
            int x = Rnd(W / 2.0 + (xn + Math.Cos(a) * rad - V.CamX) * k), y = Rnd(hy - (cy + sn * rad - camY) * k);
            for (var q = 0; q < th; q++)
            for (var w = 0; w < th; w++)
                if (y + q >= 0 && y + q < h) Put(x + w, y + q, cr, cg, cb, 1, fog * 0.6);
        }
    }

    // Crane: a mast beside the road, an arm over it, a cable and a swinging girder in hazard stripes.
    private static readonly double[] Steel = { 70, 62, 90 }, Hazard = { 255, 190, 40 };

    private void DrawCrane(Crane cr, double zn, double xn, double yn, int hy)
    {
        double k = V.F / zn, fog = FogAt(zn), gx = R.CraneX(cr), camY = V.CamY ?? 0;
        double mast = W / 2.0 + (xn + ROADW + 3.5 - V.CamX) * k, top = hy - (yn + 14 - camY) * k;
        var foot = TH.Island ? Math.Max(yn - 20, R.T.SeaY) : yn - 20;
        var bot = hy - (foot - camY) * k;
        var mw = Math.Max(1, Rnd(0.8 * k));
        for (var r = Math.Max(0, Rnd(top)); r < Math.Min(h, Rnd(bot)); r++)
        for (var q = 0; q < mw; q++)
        {
            if (((r + q) & 3) != 0) Put(Rnd(mast) - q, r, Steel, 1, fog);
            else Put(Rnd(mast) - q, r, Hazard, 0.5, fog);
        }
        var armL = W / 2.0 + (xn - ROADW - 2 - V.CamX) * k;
        var ar = Rnd(top);
        if (ar >= 0 && ar < h)
            for (var x = Math.Max(0, Rnd(armL)); x <= Math.Min(W - 1, Rnd(mast)); x++)
            {
                Put(x, ar, Steel, 1, fog);
                if (k > 3 && ar + 1 < h) Put(x, ar + 1, Steel, 0.6, fog);
            }
        double cx = W / 2.0 + (xn + gx - V.CamX) * k, gt = hy - (yn + Race.CR_Y1 - camY) * k, gb = hy - (yn + Race.CR_Y0 - camY) * k;
        for (var r = Math.Max(0, ar); r < Math.Min(h, Rnd(gt)); r++) Put(Rnd(cx), r, 40, 36, 50, 1, fog);
        double x0 = cx - Race.CR_HALF * k, x1 = cx + Race.CR_HALF * k;
        for (var r = Math.Max(0, (int)Math.Floor(gt)); r < Math.Min(h, (int)Math.Ceiling(gb)); r++)
        for (var x = Math.Max(0, (int)Math.Floor(x0)); x <= Math.Min(W - 1, (int)Math.Ceiling(x1)); x++)
        {
            var st = ((int)Math.Floor((x - x0 + r) / Math.Max(1, 0.5 * k)) & 1) != 0;
            if (r == (int)Math.Floor(gt)) Put(x, r, 255, 220, 120, st ? 1.3 : 1, fog);
            else if (st) Put(x, r, 255, 170, 30, 1.3, fog);
            else Put(x, r, 30, 26, 34, 1, fog);
        }
        if (((R.Frame >> 3) & 1) != 0)
        {
            int lx = Rnd(cx), ly = Rnd(gt) - 1;
            if (ly >= 0 && ly < h) Put(lx, ly, 900, 300, 60, 1, fog * 0.5);
        }
    }

    // Maglev: a rail beam across the highway and a train that streaks along it.
    private static readonly double[] BeamSteel = { 64, 56, 84 };

    private void DrawMaglev(Maglev m, double zn, double xn, double yn, int hy)
    {
        double k = V.F / zn, fog = FogAt(zn), camY = V.CamY ?? 0;
        double by0 = hy - (yn + 7.8 - camY) * k, by1 = hy - (yn + 7 - camY) * k;
        for (var r = Math.Max(0, (int)Math.Floor(by0)); r < Math.Min(h, (int)Math.Ceiling(by1)); r++)
        for (var x = 0; x < W; x++) Put(x, r, BeamSteel, r == (int)Math.Floor(by0) ? 1.3 : 1, fog);
        for (var side = -1; side <= 1; side += 2)
        {
            int px = Rnd(W / 2.0 + (xn + side * (ROADW + 6) - V.CamX) * k), pw = Math.Max(1, Rnd(0.9 * k));
            for (var r = Math.Max(0, (int)Math.Ceiling(by1)); r < h; r++)
            for (var q = 0; q < pw; q++) Put(px + q, r, BeamSteel, 0.8, fog);
        }
        if (m.X > 180) return;
        var t0 = hy - (yn + 10.6 - camY) * k;
        double xa = W / 2.0 + (xn + m.X - 46 - V.CamX) * k, xb = W / 2.0 + (xn + m.X - V.CamX) * k;
        for (var r = Math.Max(0, (int)Math.Floor(t0)); r < Math.Min(h, (int)Math.Ceiling(by0)); r++)
        {
            var v = (r - t0) / Math.Max(1, by0 - t0);
            for (var x = Math.Max(0, (int)Math.Floor(xa)); x <= Math.Min(W - 1, (int)Math.Ceiling(xb)); x++)
            {
                var nose = (xb - x) / k;
                if (nose < 2.4 && v < 1 - nose / 2.4) continue;
                if (v > 0.3 && v < 0.55)
                {
                    if (((int)Math.Floor((x - xa) / Math.Max(1, k * 0.9)) & 1) != 0) Put(x, r, 120, 230, 255, 1.8, fog * 0.8);
                    else Put(x, r, 40, 60, 90, 1.8, fog * 0.8);
                }
                else if (v > 0.85) Put(x, r, 255, 60, 140, 0.9, fog * 0.8);
                else Put(x, r, 200, 205, 225, 0.9, fog * 0.8);
            }
        }
    }
}
