using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Cinderdeep.Bits;

/// <summary>
/// One seat's window on the screen. Solo it is the whole 64×64 panel. In the race seat 0 is the bottom
/// half and seat 1 the top half, turned round to face the far side. Clipped to its own rows.
/// </summary>
public sealed class SeatView : IDisplay
{
    private readonly IDisplay inner;
    private readonly int seat;
    private readonly bool split;

    public SeatView(IDisplay inner, int seat, bool split)
    {
        this.inner = inner;
        this.seat = seat;
        this.split = split;
    }

    public int Width => 64;
    public int Height => split ? 32 : 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color)
    {
        if (x < 0 || x > 63 || y < 0 || y >= Height) return;
        if (!split) inner.SetPixel(x, y, color);
        else if (seat == 0) inner.SetPixel(x, y + 32, color);
        else inner.SetPixel(63 - x, 31 - y, color);
    }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
        {
            var edge = i == 0 || j == 0 || i == width - 1 || j == height - 1;
            if (edge) SetPixel(x + i, y + j, color);
            else if (fillColor != null) SetPixel(x + i, y + j, fillColor.Value);
        }
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (var i = 0; i <= steps; i++)
        {
            var t = steps == 0 ? 0 : i / (float)steps;
            SetPixel((int)MathF.Round(x0 + (x1 - x0) * t), (int)MathF.Round(y0 + (y1 - y0) * t), color);
        }
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => SetPixel(x, y, color);
}

/// <summary>
/// Draws a world through a camera that follows the tinker: the grains with their own shade, a soft
/// light around the tinker, warm glow cast by lava and fire, then the portal, mites, flying pixels,
/// sparks, the tinker and the HUD. The whole frame is built in a buffer first, so it can be dimmed if
/// it would be too bright for the panel's power supply.
/// </summary>
public sealed class CaveView
{
    /// <summary>Average channel brightness (0-255) a frame may reach before it's scaled down.</summary>
    public const float BrightnessCeiling = 70;
    private const int Gw = 20, Margin = 8;

    private readonly int viewH;
    private readonly float[] light = new float[Gw * Gw], light2 = new float[Gw * Gw];
    private readonly byte[] buf;
    private readonly Random flicker = new();
    private float camX, camY;
    private int builds = -1;

    public CaveView(int viewHeight)
    {
        viewH = viewHeight;
        buf = new byte[64 * viewH * 3];
    }

    public int CamX => (int)MathF.Round(camX);
    public int CamY => (int)MathF.Round(camY);
    /// <summary>Average brightness of the last frame before the ceiling, for tests.</summary>
    public float LastBrightness { get; private set; }

    private static float ClampX(float v) => Math.Clamp(v, 0, Grid.W - 64);
    private float ClampY(float v) => Math.Clamp(v, 0, Grid.H - viewH);

    /// <summary>Moves the camera toward the tinker, a little ahead of where it faces. Call once per tick.</summary>
    public void Follow(World w)
    {
        var p = w.P;
        var tx = p.CenterX - 32 + p.Face * 5;
        var ty = p.CenterY - viewH * 0.56f;
        if (w.Builds != builds)
        {
            builds = w.Builds;
            camX = ClampX(tx);
            camY = ClampY(ty);
            return;
        }
        camX = ClampX(camX + (tx - camX) * .18f);
        camY = ClampY(camY + (ty - camY) * .18f);
    }

    public void Draw(IDisplay d, World w, string? corner = null)
    {
        var g = w.Grid;
        var shake = w.Shake;
        var cx = (int)ClampX(MathF.Round(camX + (shake > 0 ? (float)(flicker.NextDouble() - .5) * shake : 0)));
        var cy = (int)ClampY(MathF.Round(camY + (shake > 0 ? (float)(flicker.NextDouble() - .5) * shake : 0)));
        var t = g.T;

        // Coarse light map: what glows, gathered in 4×4 blocks around the window, blurred twice.
        Array.Clear(light);
        for (var y = Math.Max(0, cy - Margin); y < Math.Min(Grid.H, cy + viewH + Margin); y++)
        for (var x = Math.Max(0, cx - Margin); x < Math.Min(Grid.W, cx + 64 + Margin); x++)
        {
            var gq = Materials.Glow[(int)g.M[y * Grid.W + x]];
            if (gq <= 0) continue;
            var gx = (x - cx + Margin) >> 2;
            var gy = (y - cy + Margin) >> 2;
            if (gx < Gw && gy < Gw) light[gy * Gw + gx] += gq;
        }
        {
            var gx = (w.PortalX + 2 - cx + Margin) >> 2;
            var gy = (w.PortalY + 3 - cy + Margin) >> 2;
            if (gx >= 0 && gy >= 0 && gx < Gw && gy < Gw) light[gy * Gw + gx] += 10;
        }
        for (var pass = 0; pass < 2; pass++)
        {
            for (var y = 0; y < Gw; y++)
            for (var x = 0; x < Gw; x++)
            {
                var s = 0f;
                for (var v = -1; v <= 1; v++)
                for (var u = -1; u <= 1; u++)
                {
                    int a = x + u, b = y + v;
                    if (a >= 0 && b >= 0 && a < Gw && b < Gw) s += light[b * Gw + a];
                }
                light2[y * Gw + x] = s / 9;
            }
            Array.Copy(light2, light, light.Length);
        }

        var pcx = w.P.CenterX;
        var pcy = w.P.CenterY;
        var sum = 0L;
        for (var sy = 0; sy < viewH; sy++)
        {
            var y = cy + sy;
            for (var sx = 0; sx < 64; sx++)
            {
                var x = cx + sx;
                var j = y * Grid.W + x;
                var m = g.M[j];
                float gfx = (sx + Margin) / 4f - .5f, gfy = (sy + Margin) / 4f - .5f;
                int ix = Math.Clamp((int)gfx, 0, Gw - 2), iy = Math.Clamp((int)gfy, 0, Gw - 2);
                float ux = Math.Clamp(gfx - ix, 0, 1), uy = Math.Clamp(gfy - iy, 0, 1);
                var gl = MathF.Min(1.2f, ((light[iy * Gw + ix] * (1 - ux) + light[iy * Gw + ix + 1] * ux) * (1 - uy)
                                          + (light[(iy + 1) * Gw + ix] * (1 - ux) + light[(iy + 1) * Gw + ix + 1] * ux) * uy) * .16f);
                float dx = x - pcx, dy = y - pcy;
                var l = .48f + MathF.Max(0, 1 - MathF.Sqrt(dx * dx + dy * dy) / 32) * .6f + gl * .6f;
                float r, gg, b;
                var shade = g.Shade[j];
                switch (m)
                {
                    case Mat.Lava:
                    {
                        var k = .5f + .5f * MathF.Sin(t * .15f + shade * .05f + y * .3f);
                        r = 255; gg = 70 + k * 110; b = 10 + k * 40;
                        break;
                    }
                    case Mat.Fire:
                    {
                        var q = (float)flicker.NextDouble();
                        if (q < .22f) { r = 255; gg = 235; b = 150; }
                        else if (g.Life[j] > 14) { r = 255; gg = 100 + q * 50; b = 20; }
                        else { r = 255; gg = 170 + q * 50; b = 40; }
                        break;
                    }
                    case Mat.Acid:
                    {
                        var k = .5f + .5f * MathF.Sin(t * .2f + shade);
                        var a = MathF.Min(1, l + .3f);
                        r = (90 + k * 50) * a; gg = 255 * a; b = 60 * l;
                        break;
                    }
                    case Mat.Gold when ((shade + t * 3) & 255) < 5:
                        r = 255; gg = 255; b = 220;
                        break;
                    case Mat.Empty or Mat.Smoke or Mat.Steam:
                    {
                        var n = ((x * 73856093) ^ (y * 19349663)) & 7;
                        r = (9 + n) * l + gl * 110; gg = (6 + n * .6f) * l + gl * 44; b = (12 + n) * l + gl * 14;
                        if (m != Mat.Empty)
                        {
                            var a = MathF.Min(1, g.Life[j] / (m == Mat.Smoke ? 40f : 30f)) * (m == Mat.Smoke ? .75f : .85f);
                            var c = Materials.Colour[(int)m];
                            var lit = MathF.Max(.5f, l);
                            r = r * (1 - a) + c.R * a * lit; gg = gg * (1 - a) + c.G * a * lit; b = b * (1 - a) + c.B * a * lit;
                        }
                        break;
                    }
                    default:
                    {
                        var c = Materials.Colour[(int)m];
                        var k = l * (1 + (shade - 128) / 128f * Materials.Variation[(int)m]);
                        if ((m == Mat.Water || m == Mat.Oil) && g.M[j - Grid.W] == Mat.Empty) k *= 1.35f;
                        if (m == Mat.Water && ((shade + t * 2) & 63) < 2) k *= 1.4f;
                        r = c.R * k + gl * 90; gg = c.G * k + gl * 36; b = c.B * k + gl * 10;
                        break;
                    }
                }
                var o = (sy * 64 + sx) * 3;
                buf[o] = (byte)Math.Clamp(r, 0, 255);
                buf[o + 1] = (byte)Math.Clamp(gg, 0, 255);
                buf[o + 2] = (byte)Math.Clamp(b, 0, 255);
            }
        }

        void Px(float wx, float wy, (byte R, byte G, byte B) c)
        {
            var x = (int)MathF.Floor(wx) - cx;
            var y = (int)MathF.Floor(wy) - cy;
            if (x < 0 || y < 0 || x > 63 || y >= viewH) return;
            var o = (y * 64 + x) * 3;
            buf[o] = c.R;
            buf[o + 1] = c.G;
            buf[o + 2] = c.B;
        }

        // The portal: a ring of teal and violet turning round a dark middle.
        for (var v = 0; v < 7; v++)
        for (var u = 0; u < 5; u++)
        {
            float ddx = (u - 2) / 2.5f, ddy = (v - 3) / 3.5f, dd = ddx * ddx + ddy * ddy;
            if (dd > 1.15f) continue;
            if (dd > .5f)
            {
                var a = MathF.Atan2(ddy, ddx) + t * .25f;
                Px(w.PortalX + u, w.PortalY + v, MathF.Sin(a * 2) > 0 ? ((byte)90, (byte)240, (byte)220) : ((byte)190, (byte)110, (byte)255));
            }
            else Px(w.PortalX + u, w.PortalY + v, flicker.NextDouble() < .08 ? ((byte)255, (byte)255, (byte)255) : ((byte)50, (byte)14, (byte)70));
        }

        var legs = ((t >> 2) & 1) == 1;
        foreach (var mt in w.Mites)
        {
            (byte, byte, byte) body = (255, 79, 160), dark = (120, 30, 80);
            Px(mt.X, mt.Y, body);
            Px(mt.X + 1, mt.Y, (255, 230, 80));
            Px(mt.X + 2, mt.Y, body);
            Px(mt.X, mt.Y + 1, legs ? dark : body);
            Px(mt.X + 1, mt.Y + 1, body);
            Px(mt.X + 2, mt.Y + 1, legs ? body : dark);
        }

        foreach (var p in g.Particles)
        {
            (byte R, byte G, byte B) c;
            if (p.Tint is { } tint) c = tint;
            else if (p.Mat == Mat.Fire) c = flicker.NextDouble() < .4 ? ((byte)255, (byte)230, (byte)140) : ((byte)255, (byte)120, (byte)30);
            else
            {
                c = Materials.Colour[(int)p.Mat];
                if (p.Mode == ParticleMode.Spark)
                {
                    var k = MathF.Min(1, p.Life / 8f);
                    c = ((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
                }
            }
            Px(p.X, p.Y, c);
        }
        foreach (var bolt in w.Bolts) Px(bolt.X, bolt.Y, (255, 250, 215));

        var tk = w.P;
        if (!tk.Dead && w.Clearing == 0 && (tk.Invulnerable & 2) == 0)
        {
            float x = tk.X, y = tk.Y;
            (byte, byte, byte) hat = (150, 80, 220), brim = (110, 60, 180), skin = (245, 205, 165), eye = (20, 10, 30),
                robe = (71, 215, 255), robe2 = (36, 140, 205);
            Px(x + 1, y, hat);
            Px(x, y + 1, brim);
            Px(x + 1, y + 1, brim);
            Px(x + 2, y + 1, brim);
            Px(x, y + 2, tk.Face < 0 ? eye : skin);
            Px(x + 1, y + 2, skin);
            Px(x + 2, y + 2, tk.Face > 0 ? eye : skin);
            Px(x, y + 3, robe);
            Px(x + 1, y + 3, robe);
            Px(x + 2, y + 3, robe);
            var step = ((tk.Walk >> 2) & 1) == 1;
            Px(x, y + 4, step ? robe2 : robe);
            Px(x + 2, y + 4, step ? robe : robe2);
            if (tk.Burn > 0) Px(x + 1, y - 1, (255, 160, 40));
            if (tk.FlaskCount > 0) Px(x + 1 + tk.AimX * 2, y + 2 + tk.AimY * 2, Materials.Colour[(int)tk.FlaskMat]);
        }

        // Keep the frame under the power budget: scale the whole frame down if it's too bright.
        for (var i = 0; i < buf.Length; i++) sum += buf[i];
        LastBrightness = sum / (float)buf.Length;
        var scale = LastBrightness > BrightnessCeiling ? BrightnessCeiling / LastBrightness : 1f;
        for (var sy = 0; sy < viewH; sy++)
        for (var sx = 0; sx < 64; sx++)
        {
            var o = (sy * 64 + sx) * 3;
            d.SetPixel(sx, sy, Color.FromArgb((int)(buf[o] * scale), (int)(buf[o + 1] * scale), (int)(buf[o + 2] * scale)));
        }

        DrawHud(d, w, corner);
    }

    private static readonly Color HpOn = Color.FromArgb(255, 59, 48), HpOff = Color.FromArgb(60, 16, 22), HpLow = Color.FromArgb(255, 240, 240);
    private static readonly Color FuelOn = Color.FromArgb(71, 215, 255), FuelOff = Color.FromArgb(14, 30, 44);
    private static readonly Color Glass = Color.FromArgb(120, 110, 140), GlassEmpty = Color.FromArgb(20, 14, 26);
    private static readonly Color GoldInk = Color.FromArgb(255, 206, 60), Dim = Color.FromArgb(10, 6, 12);

    private void DrawHud(IDisplay d, World w, string? corner)
    {
        var p = w.P;
        var t = w.Grid.T;
        var hpw = (int)MathF.Ceiling(MathF.Max(0, p.Hp) / 100 * 16);
        for (var k = 0; k < 16; k++)
            d.SetPixel(1 + k, 1, k < hpw ? (p.Hp < 30 && (t & 4) != 0 ? HpLow : HpOn) : HpOff);
        if (p.Fuel < 1)
        {
            var fw = (int)MathF.Ceiling(p.Fuel * 16);
            for (var k = 0; k < 16; k++) d.SetPixel(1 + k, 2, k < fw ? FuelOn : FuelOff);
        }
        if (corner != null) TinyFont.Draw(d, 1, 4, Color.FromArgb(200, 190, 210), corner);

        // The flask: a little bottle in the corner, filled with what it holds.
        d.SetPixel(61, 1, Glass);
        for (var v = 2; v < 7; v++)
        {
            d.SetPixel(60, v, Glass);
            d.SetPixel(62, v, Glass);
        }
        d.SetPixel(60, 7, Glass);
        d.SetPixel(61, 7, Glass);
        d.SetPixel(62, 7, Glass);
        var level = (int)MathF.Ceiling(p.FlaskCount / (float)Tinker.FlaskSize * 5);
        var fc = p.FlaskCount > 0 ? Materials.Colour[(int)p.FlaskMat] : default;
        for (var k = 0; k < 5; k++)
            d.SetPixel(61, 6 - k, k < level ? Color.FromArgb(fc.R, fc.G, fc.B) : GlassEmpty);
        var gold = w.Gold.ToString();
        TinyFont.Draw(d, 58 - TinyFont.Width(gold), 2, GoldInk, gold);

        if (w.MessageTicks > 0 && w.Message.Length > 0)
        {
            var my = viewH / 2 - 7;
            Banner(d, w.Message, my, p.Dead ? Color.FromArgb(255, 120, 60) : Color.FromArgb(255, 230, 170));
        }
    }

    /// <summary>A line of text on a dark band across the window, centred.</summary>
    public void Banner(IDisplay d, string text, int y, Color color)
    {
        var width = TinyFont.Width(text);
        var x0 = 32 - width / 2;
        for (var v = y - 1; v < y + 6; v++)
        for (var u = x0 - 2; u < x0 + width + 2; u++)
            d.SetPixel(u, v, Dim);
        TinyFont.Draw(d, x0, y, color, text);
    }
}
