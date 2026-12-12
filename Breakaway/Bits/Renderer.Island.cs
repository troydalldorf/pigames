using static Breakaway.Bits.K;

namespace Breakaway.Bits;

public sealed partial class Renderer
{
    private static readonly double[] Sand = { 214, 172, 112 }, Rock = { 122, 80, 66 }, Grass = { 62, 112, 56 }, FoamCol = { 215, 235, 240 };
    private static readonly double[] Trunk = { 96, 66, 46 }, Frond = { 46, 118, 62 }, HutWall = { 128, 90, 62 }, Thatch = { 160, 116, 58 }, HutWin = { 255, 185, 110 };

    // Island Run: an islet where a city tower would stand. A rock-and-sand mound rising out of the sea,
    // lit from the sun's side, foam where it meets the water, one to three palms (curved trunk, drooping
    // fronds), and on some a little hut with a warm lit window. Drawn as a billboard at the islet's middle.
    private void DrawIslet(Bld b, double zn, double zf, double xn, double xf, int hy)
    {
        double F = V.F, camX = V.CamX, camY = V.CamY ?? 0, sea = R.T.SeaY;
        var zc = Lerp(zn, zf, 0.5);
        if (zc < 2) return;
        var xc = Lerp(xn, xf, 0.5) + b.Side * (b.X0 + b.W / 2);
        double k = F / zc, fog = FogAt(zc), hw = b.W / 2, hm = b.Mound;
        double cx = W / 2.0 + (xc - camX) * k, baseRow = hy - (sea - camY) * k;
        var sunSide = V.SunX > cx ? 1 : -1;
        double lr = (AMB[0] + KEY[0] * 0.6) * 1.8, lg = (AMB[1] + KEY[1] * 0.6) * 1.5, lb = (AMB[2] + KEY[2] * 0.6) * 1.15;
        var time = R.Frame / 60.0;
        double SurfaceH(double u) => hm * Math.Pow(Math.Max(0, 1 - u * u), 0.8) * (0.82 + 0.36 * VNoise(u * 3 + b.Id * 0.37, 1.7));
        double Lit(double u) => 0.6 + 0.7 * Clamp(0.5 + 0.6 * sunSide * u, 0, 1);

        // the mound
        int x0 = Math.Max(0, (int)Math.Ceiling(cx - hw * k - 0.5)), x1 = Math.Min(W - 1, (int)Math.Floor(cx + hw * k - 0.5));
        var bottom = Math.Min(h - 1, (int)Math.Floor(baseRow - 0.5));
        for (var px = x0; px <= x1; px++)
        {
            var u = (px + 0.5 - cx) / (hw * k);
            if (Math.Abs(u) >= 1) continue;
            var hgt = SurfaceH(u);
            var topRow = (int)Math.Ceiling(hy - (sea + hgt - camY) * k - 0.5);
            var lit = Lit(u);
            for (var row = Math.Max(0, topRow); row <= bottom; row++)
            {
                var wy = camY + (hy - row - 0.5) / k - sea;
                var c = wy < 0.7 ? Sand : hgt - wy < 0.9 && hgt > 2.6 ? Grass : Rock;
                var m = lit * (row == topRow ? 1.45 : 1);
                Put(px, row, c[0] * lr * m, c[1] * lg * m, c[2] * lb * m, 1, fog);
            }
            // foam where it meets the water
            var fr = Rnd(baseRow - 0.5);
            if (fr >= 0 && fr < h && Hash(px * 1.3 + Math.Floor(time * 4) + b.Id) > 0.25) Put(px, fr, FoamCol, 0.85, fog);
        }
        // a hut, now and then, with its window lit
        if (b.Hut && k > 0.9)
        {
            var hu = -0.3 * sunSide;
            var hx = xc + hu * hw;
            var hb = sea + SurfaceH(hu) * 0.9;
            double wl = hx - 1.2, wr = hx + 1.2;
            for (var px = Math.Max(0, (int)Math.Ceiling(W / 2.0 + (wl - camX) * k - 0.5)); px <= Math.Min(W - 1, (int)Math.Floor(W / 2.0 + (wr - camX) * k - 0.5)); px++)
            {
                var wx = camX + (px + 0.5 - W / 2.0) / k - hx; // -1.2..1.2
                var roofTop = 1.6 + 1.0 * (1 - Math.Abs(wx) / 1.5);
                var topRow = Math.Max(0, (int)Math.Ceiling(hy - (hb + roofTop - camY) * k - 0.5));
                var botRow = Math.Min(h - 1, (int)Math.Floor(hy - (hb - camY) * k - 0.5));
                for (var row = topRow; row <= botRow; row++)
                {
                    var wy = camY + (hy - row - 0.5) / k - hb;
                    if (wy > 1.6) Put(px, row, Thatch[0] * lr, Thatch[1] * lg, Thatch[2] * lb, 1, fog);
                    else if (Math.Abs(wx - 0.3) < 0.35 && wy > 0.55 && wy < 1.2) Put(px, row, HutWin, 1.5, fog * 0.6);
                    else Put(px, row, HutWall[0] * lr * 0.8, HutWall[1] * lg * 0.8, HutWall[2] * lb * 0.8, 1, fog);
                }
            }
        }
        // palms
        var th = Math.Max(1, Rnd(0.3 * k));
        for (var j = 0; j < b.Palms; j++)
        {
            var pu = (Hash(b.Id * 1.3 + j * 7.1) - 0.5) * 1.1;
            var bx = xc + pu * hw;
            var by = sea + SurfaceH(pu) * 0.92;
            var trunkH = 6 + Hash(b.Id * 2.7 + j) * 4;
            var lean = (Hash(b.Id * 5.1 + j) - 0.5) * 3.2;
            var steps = Math.Max(3, (int)Math.Ceiling(trunkH * k * 1.3));
            double tx = bx, ty = by;
            for (var i = 0; i <= steps; i++)
            {
                var t = i / (double)steps;
                tx = bx + lean * t * t;
                ty = by + trunkH * t;
                int sx = Rnd(W / 2.0 + (tx - camX) * k), sy = Rnd(hy - (ty - camY) * k);
                var ring = Math.Floor(trunkH * t / 0.6) % 2 == 0 ? 1 : 0.75;
                for (var q = 0; q < th; q++) Put(sx + q, sy, Trunk[0] * lr * ring, Trunk[1] * lg * ring, Trunk[2] * lb * ring, 1, fog);
            }
            // fronds: out, up a little, then drooping
            for (var f = 0; f < 6; f++)
            {
                var ang = f / 6.0 * Math.PI * 2 + Hash(b.Id + j * 3.3) * 1.2;
                double reach = 3 + Hash(b.Id * 0.7 + f + j) * 1.2, ca = Math.Cos(ang), lift = 0.7 + 0.5 * Math.Sin(ang);
                var fs = Math.Max(3, (int)Math.Ceiling(reach * k * 1.4));
                var m = Lit(Clamp(ca, -1, 1));
                for (var i = 1; i <= fs; i++)
                {
                    var t = i / (double)fs;
                    double fx = tx + ca * reach * t, fy = ty + lift * t * 1.2 - 2.1 * t * t;
                    int sx = Rnd(W / 2.0 + (fx - camX) * k), sy = Rnd(hy - (fy - camY) * k);
                    var tip = 1 - 0.35 * t;
                    Put(sx, sy, Frond[0] * lr * m * tip, Frond[1] * lg * m * tip, Frond[2] * lb * m * tip, 1, fog);
                    if (th > 1) Put(sx, sy + 1, Frond[0] * lr * m * tip * 0.7, Frond[1] * lg * m * tip * 0.7, Frond[2] * lb * m * tip * 0.7, 1, fog);
                }
            }
        }
    }
}
