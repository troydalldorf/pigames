using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using LunarLander.Bits;

namespace LunarLander;

public partial class LunarLanderGame
{
    private static readonly Color Silver = Color.FromArgb(190, 196, 208);
    private static readonly Color Window = Color.FromArgb(90, 200, 255);
    private static readonly Color Gold = Color.FromArgb(240, 190, 60);
    private static readonly Color GoldDark = Color.FromArgb(168, 116, 36);
    private static readonly Color Leg = Color.FromArgb(140, 144, 156);
    private static readonly Color Nozzle = Color.FromArgb(80, 80, 92);
    private static readonly Color Flame1 = Color.FromArgb(255, 170, 40);
    private static readonly Color Flame2 = Color.FromArgb(255, 90, 24);
    private static readonly Color Spark = Color.FromArgb(255, 220, 120);
    private static readonly Color LavaHot = Color.FromArgb(255, 110, 20);
    private static readonly Color Cyan = Color.FromArgb(111, 227, 255);
    private static readonly Color Ok = Color.FromArgb(90, 240, 120);
    private static readonly Color Amber = Color.FromArgb(255, 186, 40);
    private static readonly Color Danger = Color.FromArgb(255, 64, 72);
    private static readonly Color HudInk = Color.FromArgb(6, 8, 16);
    private static readonly Color Empty = Color.FromArgb(34, 38, 56);
    private static readonly Color P1Color = Color.FromArgb(63, 169, 255);
    private static readonly Color P2Color = Color.FromArgb(255, 77, 125);

    /// <summary>The lander, 9×9 units, its centre at the middle; feet at the bottom corners.</summary>
    private static readonly string[] Sprite =
    {
        "...sss...",
        "..swwss..",
        "..sssss..",
        ".gGGGGGg.",
        ".gGGGGGg.",
        "..l.n.l..",
        ".l..n..l.",
        "l.......l",
        "f.......f",
    };

    // The camera: the world point at the screen's centre, and pixels per world unit.
    private float cx, cy, scale = 0.5f;
    private int shake, flash, flagPlantedAt = -1;
    private Pad? landedPad;
    private readonly Color[] frame = new Color[64 * 64];
    private (int X, int Y, int B, int Seed)[]? stars;

    private float FlagX => Moon.Wrap(craft.X + WalkSide * 7.5f);
    private int WalkSide => landedPad == null ? 1 : Moon.Delta(landedPad.Center, craft.X) > 0 ? -1 : 1;

    // ---------- Camera ----------

    private float AltitudeBelow()
    {
        var gb = MathF.Min(moon.GroundAt(craft.X), MathF.Min(moon.GroundAt(craft.X - 6), moon.GroundAt(craft.X + 6)));
        return MathF.Max(0, gb - (craft.Y + Craft.FootY));
    }

    private (float X, float Y, float S) CameraTarget()
    {
        var alt = AltitudeBelow();
        var s = Phase switch
        {
            LanderPhase.Intro => 0.5f,
            LanderPhase.Landed => 2.2f,
            LanderPhase.Crashed => 1.3f,
            _ => Math.Clamp(30 / (alt + 6), 0.5f, 1.9f),
        };
        var sy = Phase is LanderPhase.Landed or LanderPhase.Crashed ? 46 : Math.Clamp(54 - (alt + 4) * s, 13, 44);
        var x = craft.X + (craft.Flying ? craft.Vx * 0.3f : 0);
        return (x, craft.Y - (sy - 32) / s, s);
    }

    private void SnapCamera()
    {
        (cx, cy, scale) = CameraTarget();
        flagPlantedAt = -1;
        landedPad = null;
    }

    private void UpdateCamera()
    {
        var (tx, ty, ts) = CameraTarget();
        scale += (ts - scale) * (Phase == LanderPhase.Landed ? 0.035f : 0.05f);
        // Recompute the height for the new zoom, so the lander and the ground stay framed while zooming.
        var alt = AltitudeBelow();
        var sy = Phase is LanderPhase.Landed or LanderPhase.Crashed ? 46 : Math.Clamp(54 - (alt + 4) * scale, 13, 44);
        ty = craft.Y - (sy - 32) / scale;
        cx = Moon.Wrap(cx + Moon.Delta(cx, tx) * 0.18f);
        cy += (ty - cy) * 0.2f;
    }

    private (float X, float Y) ToScreen(float wx, float wy, float ox = 0, float oy = 0) =>
        (32 + Moon.Delta(cx, wx) * scale + ox, 32 + (wy - cy) * scale + oy);

    // ---------- Frame ----------

    public void Draw(IDisplay display)
    {
        Array.Clear(frame);
        var ox = shake > 0 ? random.Next(-2, 3) * Math.Min(1, shake / 6f) : 0;
        var oy = shake > 0 ? random.Next(-2, 3) * Math.Min(1, shake / 6f) : 0;
        DrawSky();
        DrawTerrain(ox, oy);
        DrawVents(ox, oy);
        DrawPads(ox, oy);
        if (craft.Flying || Phase == LanderPhase.Landed || Phase == LanderPhase.Intro) DrawCraft(ox, oy);
        DrawParticles(ox, oy);
        if (Phase == LanderPhase.Landed) DrawAstronaut(ox, oy);
        DrawRingsAndWords(ox, oy);
        if (flash > 0)
        {
            var f = Color.FromArgb(flash * 6, flash * 5, flash * 4);
            for (var i = 0; i < frame.Length; i++) frame[i] = AddC(frame[i], f);
        }
        var hud = new FrameDisplay(frame);
        DrawHud(hud);

        IDisplay target = Versus && active == 1 ? new RotatedDisplay(display) : display;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
            target.SetPixel(x, y, frame[y * 64 + x]);
    }

    private static Color AddC(Color a, Color b) =>
        Color.FromArgb(Math.Min(255, a.R + b.R), Math.Min(255, a.G + b.G), Math.Min(255, a.B + b.B));

    private static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    private void Set(int x, int y, Color c)
    {
        if ((uint)x < 64 && (uint)y < 64) frame[y * 64 + x] = c;
    }

    private void Add(int x, int y, Color c, float amount = 1)
    {
        if ((uint)x >= 64 || (uint)y >= 64) return;
        var i = y * 64 + x;
        frame[i] = AddC(frame[i], amount >= 1 ? c : ColorFx.Dim(c, amount));
    }

    private Color Get(int x, int y) => (uint)x < 64 && (uint)y < 64 ? frame[y * 64 + x] : Color.Black;

    private static uint Hash(int a, int b)
    {
        var h = (uint)(a * 73856093 ^ b * 19349663);
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    // ---------- Sky ----------

    private void DrawSky()
    {
        if (stars == null)
        {
            var r = new Random(7);
            stars = new (int, int, int, int)[90];
            for (var i = 0; i < stars.Length; i++) stars[i] = (r.Next(256), r.Next(80), 40 + r.Next(120), r.Next(1000));
        }
        // Stars drift slowly as the camera pans: far, far away.
        var px = cx * 0.12f;
        var py = cy * 0.04f;
        foreach (var (sx, sy, b, seed) in stars)
        {
            var x = (int)(((sx - px) % 64 + 64) % 64);
            var y = (int)(((sy - py) % 80 + 80) % 80);
            if (y >= 64) continue;
            var bright = ColorFx.Twinkle(tick, seed, 90, 6) ? Math.Min(255, b + 90) : b;
            Set(x, y, Color.FromArgb(bright, bright, Math.Min(255, bright + 25)));
        }
        // Now and then a shooting star.
        var cycle = tick % 500;
        if (cycle < 18)
        {
            var seed = tick / 500;
            var x0 = (int)(Hash(seed, 3) % 50) + 7;
            var y0 = (int)(Hash(seed, 5) % 16) + 3;
            for (var k = 0; k < 5; k++)
                Add(x0 - (cycle - k) * 2, y0 + (cycle - k), Color.FromArgb(200, 210, 255), 1 - k * 0.2f);
        }

        var bx = 46 - (int)(cx * 0.03f % 8);
        var by = 13 + (int)Math.Clamp((cy - 120) * 0.02f, -6, 4);
        switch (moon.Kind)
        {
            case MoonKind.Frost: DrawRingedGiant(bx - 4, by + 2); break;
            case MoonKind.Ember: DrawRedSun(bx, by - 2); break;
            default: DrawEarth(bx, by, moon.Kind == MoonKind.Canyon ? 0.55f : 0); break;
        }

        if (moon.Kind == MoonKind.Frost) DrawSnow();
    }

    /// <summary>A small blue planet hanging in the black, lit from the left, its clouds turning slowly.</summary>
    private void DrawEarth(int ex, int ey, float crescent)
    {
        const int r = 6;
        for (var dy = -r; dy <= r; dy++)
        for (var dx = -r; dx <= r; dx++)
        {
            var d2 = dx * dx + dy * dy;
            if (d2 > r * r + 2) continue;
            var nx = dx / (float)r;
            var nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - dy * dy / (float)(r * r)));
            var lon = (int)MathF.Floor((MathF.Asin(Math.Clamp(nx, -1, 1)) * 4 + tick * 0.004f) * 2);
            var land = Hash(lon, dy / 2 + 50) % 5 < 2;
            var cloud = Hash(lon + 7, dy + 90) % 7 == 0;
            var c = cloud ? Color.FromArgb(220, 225, 235) : land ? Color.FromArgb(70, 140, 70) : Color.FromArgb(30, 80, 180);
            var light = Math.Clamp(-nx * 0.75f + nz * 0.55f + 0.15f - crescent, 0.05f, 1);
            Set(ex + dx, ey + dy, ColorFx.Dim(c, light * 0.75f));
        }
        for (var a = 0; a < 40; a++)
        {
            var t = a * MathF.Tau / 40;
            var x = ex + (int)MathF.Round(MathF.Cos(t) * (r + 1));
            var y = ey + (int)MathF.Round(MathF.Sin(t) * (r + 1));
            if (MathF.Cos(t) < 0.2f) Add(x, y, Color.FromArgb(20, 40, 90));
        }
    }

    private void DrawRingedGiant(int gx, int gy)
    {
        const int r = 8;
        for (var dy = -r; dy <= r; dy++)
        for (var dx = -r; dx <= r; dx++)
        {
            if (dx * dx + dy * dy > r * r) continue;
            var band = (dy + 20) / 2 % 3;
            var c = band == 0 ? Color.FromArgb(150, 170, 190) : band == 1 ? Color.FromArgb(110, 130, 160) : Color.FromArgb(170, 190, 200);
            var light = Math.Clamp(0.75f - dx / (float)r * 0.55f, 0.1f, 1);
            Set(gx + dx, gy + dy, ColorFx.Dim(c, light * 0.6f));
        }
        for (var a = 0; a < 90; a++)
        {
            var t = a * MathF.Tau / 90;
            var x = gx + MathF.Cos(t) * 14;
            var y = gy + MathF.Sin(t) * 3 - MathF.Cos(t) * 2;
            var front = MathF.Sin(t) > 0;
            var ix = (int)MathF.Round(x);
            var iy = (int)MathF.Round(y);
            if (!front && (ix - gx) * (ix - gx) + (iy - gy) * (iy - gy) <= r * r) continue;
            Set(ix, iy, Color.FromArgb(120, 140, 160));
        }
    }

    private void DrawRedSun(int sx, int sy)
    {
        const int r = 9;
        for (var dy = -r - 3; dy <= r + 3; dy++)
        for (var dx = -r - 3; dx <= r + 3; dx++)
        {
            var d = MathF.Sqrt(dx * dx + dy * dy);
            if (d <= r)
            {
                var spot = Hash(dx + tick / 40, dy) % 13 == 0;
                Set(sx + dx, sy + dy, spot ? Color.FromArgb(150, 40, 20) : Mix(Color.FromArgb(200, 70, 30), Color.FromArgb(120, 30, 20), d / r));
            }
            else if (d <= r + 3)
            {
                var flicker = (Hash((int)(MathF.Atan2(dy, dx) * 6), tick / 5) % 3) * 0.12f;
                Add(sx + dx, sy + dy, Color.FromArgb(90, 24, 10), 1 - (d - r) / 3.2f + flicker);
            }
        }
    }

    private void DrawSnow()
    {
        var wind = moon.WindAt(tick);
        for (var i = 0; i < 26; i++)
        {
            var speed = 0.4f + (i % 5) * 0.15f;
            var x = (int)(((Hash(i, 1) % 64) + tick * wind * speed * 0.35f) % 64 + 64) % 64;
            var y = (int)(((Hash(i, 2) % 64) + tick * speed * 0.3f + cy * 0.2f) % 64 + 64) % 64;
            Add(x, y, Color.FromArgb(70, 80, 95));
            if (MathF.Abs(wind) > 1.5f) Add(x - Math.Sign(wind), y, Color.FromArgb(30, 35, 45));
        }
    }

    // ---------- Ground ----------

    private void DrawTerrain(float ox, float oy)
    {
        var (surface, rock, speck) = moon.Kind switch
        {
            MoonKind.Basin => (Color.FromArgb(196, 196, 206), Color.FromArgb(84, 84, 96), Color.FromArgb(120, 120, 132)),
            MoonKind.Ridge => (Color.FromArgb(214, 196, 166), Color.FromArgb(92, 80, 66), Color.FromArgb(128, 112, 90)),
            MoonKind.Frost => (Color.FromArgb(225, 242, 255), Color.FromArgb(70, 104, 140), Color.FromArgb(150, 196, 236)),
            MoonKind.Ember => (Color.FromArgb(130, 104, 100), Color.FromArgb(44, 34, 40), Color.FromArgb(70, 56, 60)),
            _ => (Color.FromArgb(236, 156, 104), Color.FromArgb(124, 62, 40), Color.FromArgb(160, 86, 56)),
        };
        for (var sx = 0; sx < 64; sx++)
        {
            var wx = cx + (sx + 0.5f - 32 - ox) / scale;
            var g = moon.GroundAt(wx);
            var slope = (moon.GroundAt(wx + 1) - moon.GroundAt(wx - 1)) / 2;
            var dot = (-0.6f * slope + 0.8f) / MathF.Sqrt(1 + slope * slope);
            var light = Math.Clamp(0.3f + dot * 0.75f, 0.15f, 1.05f);
            var top = 32 + (g - cy) * scale + oy;
            var first = (int)MathF.Floor(top);
            for (var sy = Math.Max(0, first); sy < 64; sy++)
            {
                var wy = cy + (sy + 0.5f - 32 - oy) / scale;
                var depth = wy - g;
                Color c;
                if (depth < 2.2f / MathF.Max(scale, 0.6f) || sy == first)
                    c = ColorFx.Dim(surface, light);
                else
                {
                    var bx = (int)MathF.Floor(Moon.Wrap(wx) / 1.5f);
                    var by = (int)MathF.Floor(wy / 1.5f);
                    var h = Hash(bx, by);
                    c = h % (moon.Kind == MoonKind.Frost ? 13u : 7u) == 0 ? speck : h % 11 == 0 ? ColorFx.Dim(rock, 0.7f) : rock;
                    if (moon.Kind == MoonKind.Canyon && ((int)MathF.Floor(wy / 5) & 1) == 0) c = ColorFx.Dim(c, 0.8f); // strata
                    if (moon.Kind == MoonKind.Frost && depth < 8 && h % 29 == 0) c = Color.FromArgb(170, 205, 240);
                    if (moon.Kind == MoonKind.Ember && depth > 3 && h % 23 < 2)
                    {
                        var pulse = 0.55f + 0.45f * MathF.Sin(tick * 0.08f + h % 10);
                        c = ColorFx.Dim(LavaHot, pulse);
                    }
                    c = ColorFx.Dim(c, Math.Clamp(0.55f + light * 0.5f - depth * 0.006f, 0.35f, 1));
                }
                if (sy == first)
                {
                    // Smooth the skyline: the top pixel shows only as much as the ground covers it.
                    var cover = 1 - (top - first);
                    c = Mix(Get(sx, sy), c, cover);
                }
                Set(sx, sy, c);
            }
        }
    }

    private void DrawVents(float ox, float oy)
    {
        foreach (var v in moon.Vents)
        {
            var (sx, sy) = ToScreen(v.X, v.Y, ox, oy);
            if (sx < -6 || sx > 70) continue;
            var x = (int)MathF.Round(sx);
            var y = (int)MathF.Round(sy);
            var heat = v.Warning ? 1 - v.Timer / (float)LunarRules.VentWarnTicks : 0.15f;
            var glow = heat * (0.7f + 0.3f * MathF.Sin(tick * 0.5f));
            var radius = Math.Max(2, (int)(3 * scale)) + (v.Warning ? 1 : 0);
            for (var dy = -radius; dy <= radius; dy++)
            for (var dx = -radius; dx <= radius; dx++)
            {
                var d = MathF.Sqrt(dx * dx + dy * dy) / (radius + 0.5f);
                if (d < 1) Add(x + dx, y + dy, LavaHot, (1 - d) * glow * 0.9f);
            }
            Set(x, y, Mix(Color.FromArgb(120, 40, 20), Color.FromArgb(255, 220, 120), heat));
        }
    }

    private void DrawPads(float ox, float oy)
    {
        var (fa, fb) = (craft.ToWorld(-Craft.FootX, Craft.FootY).X, craft.ToWorld(Craft.FootX, Craft.FootY).X);
        var over = craft.Flying ? moon.PadUnder(fa, fb) : null;
        foreach (var p in moon.Pads)
        {
            var (x0, y) = ToScreen(p.X, p.Y, ox, oy);
            var x1 = x0 + p.W * scale;
            if (x1 < -4 || x0 > 68) continue;
            var iy = (int)MathF.Round(y) - 1;
            var ix0 = (int)MathF.Floor(x0);
            var ix1 = (int)MathF.Ceiling(x1) - 1;
            var landedHere = p == landedPad;
            for (var x = ix0; x <= ix1; x++)
            {
                var chase = landedHere && ((x - ix0) - tick / 3) % 4 == 0;
                Set(x, iy, chase ? Ok : Color.FromArgb(210, 216, 226));
                if (scale >= 1) Set(x, iy + 1, (x - ix0) % 3 == 0 ? Color.FromArgb(90, 96, 110) : Color.FromArgb(50, 54, 66));
            }
            // Beacons: amber by default; over the pad they turn green when it's safe to come down, and flash red when not.
            Color beacon;
            var near = over == p && AltitudeBelow() < 40;
            if (landedHere) beacon = Ok;
            else if (near) beacon = craft.SafeNow ? Ok : tick % 8 < 4 ? Danger : Color.FromArgb(80, 10, 10);
            else beacon = tick % 50 < 30 ? Amber : Color.FromArgb(70, 44, 10);
            foreach (var bx in new[] { ix0, ix1 })
            {
                Set(bx, iy - 1, beacon);
                Add(bx, iy - 2, beacon, 0.35f);
                Add(bx - 1, iy - 1, beacon, 0.25f);
                Add(bx + 1, iy - 1, beacon, 0.25f);
            }
            // The multiplier, above the pad, out of the lander's way.
            if (scale < 0.55f && p.Mult == 1) continue;
            var label = "X" + p.Mult;
            var lx = (int)MathF.Round((x0 + x1) / 2);
            var ly = iy - 9;
            var (csx, csy) = ToScreen(craft.X, craft.Y);
            if (MathF.Abs(csx - lx) < 9 && MathF.Abs(csy - ly - 2) < 9) continue;
            if (landedHere) continue;
            TinyFont.DrawCentered(new FrameDisplay(frame), lx, ly, MultColor(p.Mult), label);
        }
    }

    private static Color MultColor(int mult) => mult switch
    {
        1 => Color.FromArgb(170, 176, 190),
        2 => Cyan,
        3 => Ok,
        _ => Gold,
    };

    // ---------- The lander ----------

    private void DrawCraft(float ox, float oy)
    {
        var ds = MathF.Max(scale, 0.9f);
        var (sx, sy) = ToScreen(craft.X, craft.Y, ox, oy);
        var c = MathF.Cos(craft.Angle);
        var s = MathF.Sin(craft.Angle);
        var reach = (int)MathF.Ceiling(6.6f * ds);
        var lit = craft.Flying && tick % 40 < 20;
        for (var py = (int)sy - reach; py <= (int)sy + reach; py++)
        for (var px = (int)sx - reach; px <= (int)sx + reach; px++)
        {
            var dx = (px + 0.5f - sx) / ds;
            var dy = (py + 0.5f - sy) / ds;
            var lx = dx * c + dy * s;
            var ly = -dx * s + dy * c;
            var gx = (int)MathF.Floor(lx + 4.5f);
            var gy = (int)MathF.Floor(ly + 4.5f);
            if ((uint)gx > 8 || (uint)gy > 8) continue;
            var color = Sprite[gy][gx] switch
            {
                's' => Silver,
                'w' => lit && gx == 3 ? Color.White : Window,
                'G' => Gold,
                'g' => GoldDark,
                'l' => Leg,
                'n' => Nozzle,
                'f' => Color.FromArgb(214, 218, 228),
                _ => Color.Empty,
            };
            if (color != Color.Empty) Set(px, py, color);
        }

        // The flame itself, flickering out of the nozzle, and the glow it throws round the lander.
        if (!craft.Thrusting && !craft.Aborting) return;
        var (ux, uy) = craft.Up;
        var (nx, ny) = craft.ToWorld(0, 4.3f);
        var length = (craft.Aborting ? 6.5f : 3.5f) + fx.Rand(0, 2.5f);
        for (var d = 0f; d < length; d += 0.5f / ds)
        {
            var (fx0, fy0) = ToScreen(nx - ux * d, ny - uy * d, ox, oy);
            var t = d / length;
            var color = t < 0.25f ? Color.White : t < 0.6f ? Flame1 : Flame2;
            Add((int)fx0, (int)fy0, color, 1 - t * 0.5f);
            if (ds > 1.3f && t < 0.6f)
            {
                Add((int)fx0 + 1, (int)fy0, Flame2, 0.5f);
                Add((int)fx0 - 1, (int)fy0, Flame2, 0.5f);
            }
        }
        var (gx0, gy0) = ToScreen(nx - ux * 2, ny - uy * 2, ox, oy);
        var glowR = (int)(5 * ds);
        for (var dy = -glowR; dy <= glowR; dy++)
        for (var dx = -glowR; dx <= glowR; dx++)
        {
            var d = MathF.Sqrt(dx * dx + dy * dy) / glowR;
            if (d < 1) Add((int)gx0 + dx, (int)gy0 + dy, Color.FromArgb(70, 36, 8), (1 - d) * (craft.Aborting ? 1 : 0.6f));
        }
    }

    private void DrawParticles(float ox, float oy)
    {
        foreach (var p in fx.Particles)
        {
            var (sx, sy) = ToScreen(p.X, p.Y, ox, oy);
            if (sx < -8 || sx > 72 || sy < -8 || sy > 72) continue;
            var fade = Math.Clamp(p.Life / (float)Math.Max(1, p.Max) * 1.6f, 0, 1);
            var x = (int)MathF.Floor(sx);
            var y = (int)MathF.Floor(sy);
            switch (p.Kind)
            {
                case Bit.Flame:
                    Add(x, y, p.Color, 0.4f + fade * 0.6f);
                    break;
                case Bit.Dust:
                    Add(x, y, p.Color, fade * 0.7f);
                    break;
                case Bit.Spark:
                    Set(x, y, ColorFx.Dim(p.Color, 0.35f + fade * 0.65f));
                    break;
                case Bit.Debris:
                {
                    var size = Math.Max(1, (int)MathF.Round(p.Size * scale));
                    var color = p.Life < 40 ? ColorFx.Dim(p.Color, p.Life / 40f) : p.Color;
                    for (var j = 0; j < size; j++)
                    for (var i = 0; i < size; i++)
                        Set(x + i, y + j - size + 1, color);
                    if (p.Life > p.Max - 70 && tick % 6 < 3) Add(x, y - size, Flame1, 0.5f); // still burning
                    break;
                }
                case Bit.Lava:
                    Set(x, y, p.Color);
                    Add(x + 1, y, LavaHot, 0.4f);
                    Add(x - 1, y, LavaHot, 0.4f);
                    Add(x, y - 1, LavaHot, 0.4f);
                    Add(x, y + 1, Flame2, 0.5f);
                    break;
                case Bit.Glow:
                {
                    var r = Math.Max(1, (int)(p.Size * MathF.Max(scale, 0.6f) * (0.5f + fade * 0.5f)));
                    for (var dy = -r; dy <= r; dy++)
                    for (var dx = -r; dx <= r; dx++)
                    {
                        var d = MathF.Sqrt(dx * dx + dy * dy) / (r + 0.5f);
                        if (d < 1) Add(x + dx, y + dy, p.Color, (1 - d) * fade * 0.7f);
                    }
                    break;
                }
            }
        }
    }

    /// <summary>After a landing, a little astronaut climbs down, walks out and plants a flag.</summary>
    private void DrawAstronaut(float ox, float oy)
    {
        if (landedPad == null || phaseTicks < 25) return;
        var walk = Math.Clamp((phaseTicks - 25) / 35f, 0, 1);
        var wx = craft.X + WalkSide * (3 + walk * 4f);
        var (sx, sy) = ToScreen(wx, landedPad.Y, ox, oy);
        var x = (int)MathF.Round(sx) - 1;
        var y = (int)MathF.Round(sy) - 2; // the pad's top row is just above its surface
        var suit = Color.FromArgb(235, 238, 245);
        var pack = Color.FromArgb(150, 154, 168);
        var stride = walk < 1 && tick / 6 % 2 == 0;
        // A 3x5 spacesuit: helmet with a gold visor facing the way they walk, a backpack, striding legs.
        var front = WalkSide > 0 ? 2 : 0;
        var back = 2 - front;
        Set(x + 1, y - 4, suit);
        Set(x + front, y - 3, Gold);
        Set(x + 1, y - 3, suit);
        Set(x + back, y - 3, suit);
        Set(x + back, y - 2, pack);
        Set(x + 1, y - 2, suit);
        Set(x + front, y - 2, suit);
        Set(x + 1, y - 1, suit);
        if (stride)
        {
            Set(x, y, suit);
            Set(x + 2, y, suit);
        }
        else Set(x + 1, y, suit);

        if (walk < 1 || flagPlantedAt < 0) return;
        var pole = x + (WalkSide > 0 ? 4 : -2);
        var rise = Math.Min(1, (tick - flagPlantedAt) / 12f);
        var height = (int)(8 * rise);
        for (var i = 0; i <= height; i++) Set(pole, y - i, Color.FromArgb(200, 200, 210));
        if (rise < 1) return;
        var wave = tick / 8 % 2;
        var color = Versus ? Current.Color : Color.FromArgb(230, 60, 70);
        for (var j = 0; j < 3; j++)
        for (var i = 1; i <= 4; i++)
        {
            var stripe = !Versus && j == 1;
            Set(pole + WalkSide * i, y - height + j + (i > 2 ? wave : 0), stripe ? Color.White : color);
        }
    }

    private void Block(int x, int y, int size, Color c)
    {
        for (var j = 0; j < size; j++)
        for (var i = 0; i < size; i++)
            Set(x + i, y + j, c);
    }

    private void DrawRingsAndWords(float ox, float oy)
    {
        foreach (var r in fx.Rings)
        {
            var (sx, sy) = ToScreen(r.X, r.Y, ox, oy);
            var rr = r.R * scale;
            var fade = 1 - r.R / r.Max;
            var points = Math.Max(16, (int)(rr * 6.3f));
            for (var i = 0; i < points; i++)
            {
                var a = i * MathF.Tau / points;
                Add((int)MathF.Round(sx + MathF.Cos(a) * rr), (int)MathF.Round(sy + MathF.Sin(a) * rr), r.Color, 0.3f + fade * 0.7f);
            }
        }
        var hud = new FrameDisplay(frame);
        foreach (var w in fx.Words)
        {
            var (sx, sy) = ToScreen(w.X, w.Y, ox, oy);
            var width = TinyFont.Width(w.Text);
            var x = Math.Clamp((int)MathF.Round(sx - width / 2f), 1, 63 - width);
            var y = Math.Clamp((int)MathF.Round(sy), 9, 56);
            var color = w.Life < 14 && tick % 4 < 2 ? ColorFx.Dim(w.Color, 0.4f) : w.Color;
            Outlined(hud, x, y, w.Text, color);
        }
    }

    // ---------- HUD ----------

    private void DrawHud(IDisplay hud)
    {
        var p = Current;
        Outlined(hud, 1, 1, (Versus ? "P" + (p.Id + 1) + " " : "") + p.Shown, Versus ? p.Color : Color.White);

        if (!Versus)
            for (var i = 0; i < Math.Min(p.Ships, 6); i++)
            {
                var x = 60 - i * 5;
                hud.SetPixel(x + 1, 1, Silver);
                hud.SetPixel(x, 2, Gold);
                hud.SetPixel(x + 1, 2, Gold);
                hud.SetPixel(x + 2, 2, Gold);
                hud.SetPixel(x, 3, Leg);
                hud.SetPixel(x + 2, 3, Leg);
            }
        else Outlined(hud, 63 - TinyFont.Width($"{p.MoonIndex + 1}/{VersusMoons}"), 1, $"{p.MoonIndex + 1}/{VersusMoons}", Color.FromArgb(170, 176, 190));

        // Fuel.
        const int barX = 1, barY = 8, barW = 20;
        var fuel = craft.Fuel / 100f;
        var filled = (int)MathF.Ceiling(fuel * barW);
        var fuelColor = craft.Fuel >= 40 ? Ok : craft.Fuel >= 20 ? Amber : tick % 16 < 8 ? Danger : Color.FromArgb(90, 10, 14);
        var cap = (int)MathF.Round(moon.FuelMax / 100f * barW);
        for (var i = 0; i < barW; i++)
        {
            var color = i < filled ? fuelColor : i < cap ? Empty : Color.FromArgb(14, 16, 24);
            hud.SetPixel(barX + i, barY, color);
            hud.SetPixel(barX + i, barY + 1, ColorFx.Dim(color, 0.7f));
        }

        if (moon.Kind == MoonKind.Frost && Phase != LanderPhase.Landed)
        {
            var wind = moon.WindAt(tick);
            var len = (int)MathF.Round(MathF.Abs(wind) * 2.2f);
            var dir = Math.Sign(wind);
            for (var i = 0; i <= len; i++) hud.SetPixel(32 + dir * i, 3, Color.FromArgb(150, 200, 240));
            if (len > 0)
            {
                hud.SetPixel(32 + dir * (len - 1), 2, Color.FromArgb(150, 200, 240));
                hud.SetPixel(32 + dir * (len - 1), 4, Color.FromArgb(150, 200, 240));
            }
        }

        if (Phase == LanderPhase.Flying && craft.Flying)
        {
            DrawGauges(hud);
            DrawPadArrows(hud);
            if (craft.Fuel <= 0 && tick % 30 < 18) Band(hud, 50, "NO FUEL", Danger);
        }

        var blink = tick % 24 < 15;
        switch (Phase)
        {
            case LanderPhase.Intro:
            {
                var y = 18;
                if (roundBanner && phaseTicks < 70)
                {
                    Band(hud, y, extraShip ? "ROUND " + (moon.Round + 1) + " +1" : "ROUND " + (moon.Round + 1), Gold);
                    break;
                }
                if (Versus) Band(hud, y, "PLAYER " + (active + 1), p.Color);
                Band(hud, y + 10, "MOON " + (Versus ? p.MoonIndex + 1 + "/" + VersusMoons : (p.MoonIndex + 1).ToString()), Color.White);
                Band(hud, y + 20, moon.Name, MoonTint());
                if (phaseTicks > IntroTicks - 30) Band(hud, y + 32, "GO!", blink ? Gold : Color.White);
                else if (moon.Kind == MoonKind.Frost) Band(hud, y + 32, "WINDY", Cyan);
                else if (moon.Kind == MoonKind.Ember) Band(hud, y + 32, "LAVA!", LavaHot);
                else if (moon.Kind == MoonKind.Canyon) Band(hud, y + 32, "X5 IN THE CANYON", Gold);
                break;
            }
            case LanderPhase.Landed when phaseTicks > 50:
            {
                var title = craft.Grade switch { Grade.Perfect => "PERFECT!", Grade.Good => "LANDED", _ => "HARD LANDING" };
                Band(hud, 11, title, craft.Grade == Grade.Perfect ? (blink ? Gold : Color.White) : craft.Grade == Grade.Good ? Ok : Amber);
                if (phaseTicks > 85) Band(hud, 19, "X" + landedPad!.Mult + " PAD +" + award, MultColor(landedPad.Mult));
                if (phaseTicks > 115) Band(hud, 27, "FUEL +" + fuelBonus, Color.White);
                break;
            }
            case LanderPhase.Crashed when phaseTicks > 40:
            {
                Band(hud, 14, "CRASHED", blink ? Danger : Color.White);
                Band(hud, 23, craft.Cause, Amber);
                if (phaseTicks > 90)
                {
                    var left = Versus ? "" : gameOverPending ? "GAME OVER" : p.Ships == 1 ? "LAST LANDER" : p.Ships + " LANDERS LEFT";
                    if (left.Length > 0) Band(hud, 34, left, gameOverPending ? Danger : Color.White);
                }
                break;
            }
        }
    }

    private Color MoonTint() => moon.Kind switch
    {
        MoonKind.Basin => Color.FromArgb(200, 204, 216),
        MoonKind.Ridge => Color.FromArgb(226, 200, 160),
        MoonKind.Frost => Cyan,
        MoonKind.Ember => LavaHot,
        _ => Color.FromArgb(240, 150, 100),
    };

    /// <summary>
    /// Sink rate down the right edge and drift along the bottom: green is a soft landing, amber still
    /// safe, red breaks the lander.
    /// </summary>
    private void DrawGauges(IDisplay hud)
    {
        const int top = 12, rows = 30;
        var vy = craft.Vy;
        var fill = (int)MathF.Round(Math.Clamp(vy, 0, 15) * rows / 15f);
        var vyColor = vy <= Craft.GoodVy ? Ok : vy <= Craft.SafeVy ? Amber : Danger;
        var safeRow = top + (int)MathF.Round(Craft.SafeVy * rows / 15f);
        for (var i = 0; i < rows; i++)
        {
            var color = i < fill ? vyColor : Color.FromArgb(18, 22, 32);
            hud.SetPixel(62, top + i, color);
        }
        hud.SetPixel(61, safeRow, Color.FromArgb(120, 120, 130));
        if (vy < -0.5f) hud.SetPixel(62, top - 2, Cyan); // climbing

        var vx = craft.Vx;
        var vxColor = MathF.Abs(vx) <= Craft.GoodVx ? Ok : MathF.Abs(vx) <= Craft.SafeVx ? Amber : Danger;
        var reach = (int)MathF.Round(Math.Clamp(vx, -12, 12) * 1.5f);
        for (var i = 0; i <= Math.Abs(reach); i++) hud.SetPixel(32 + Math.Sign(reach) * i, 63, vxColor);
        var safe = (int)MathF.Round(Craft.SafeVx * 1.5f);
        hud.SetPixel(32 - safe - 1, 63, Color.FromArgb(120, 120, 130));
        hud.SetPixel(32 + safe + 1, 63, Color.FromArgb(120, 120, 130));

        // Tilt: a tick that turns green when the lander is upright enough to land.
        var tiltOk = MathF.Abs(craft.Angle) <= Craft.SafeAngle;
        hud.SetPixel(62, top + rows + 2, tiltOk ? Ok : Danger);
    }

    /// <summary>Pads off the screen show as a coloured arrow at the edge with their multiplier.</summary>
    private void DrawPadArrows(IDisplay hud)
    {
        foreach (var p in moon.Pads)
        {
            var (sx, sy) = ToScreen(p.Center, p.Y);
            if (sx >= 0 && sx < 64 && sy >= 0 && sy < 64) continue;
            var color = MultColor(p.Mult);
            var y = (int)Math.Clamp(sy, 14, 50);
            if (sx < 0 || (sx < 64 && sy >= 64 && sx < 32))
            {
                hud.SetPixel(0, y, color);
                hud.SetPixel(1, y - 1, color);
                hud.SetPixel(1, y + 1, color);
                TinyFont.Draw(hud, 3, y - 2, ColorFx.Dim(color, 0.8f), p.Mult.ToString());
            }
            else
            {
                hud.SetPixel(59, y, color);
                hud.SetPixel(58, y - 1, color);
                hud.SetPixel(58, y + 1, color);
                TinyFont.Draw(hud, 54, y - 2, ColorFx.Dim(color, 0.8f), p.Mult.ToString());
            }
        }
    }

    private static void Outlined(IDisplay hud, int x, int y, string text, Color color)
    {
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) TinyFont.Draw(hud, x + dx, y + dy, HudInk, text);
        TinyFont.Draw(hud, x, y, color, text);
    }

    /// <summary>A dark band across the screen with centred text.</summary>
    private static void Band(IDisplay hud, int y, string text, Color color)
    {
        var w = TinyFont.Width(text) + 4;
        hud.DrawRectangle(32 - w / 2, y - 2, w, 9, HudInk, HudInk);
        TinyFont.DrawCentered(hud, 32, y, color, text);
    }

    /// <summary>Lets the font and band helpers draw straight into the frame being composed.</summary>
    private sealed class FrameDisplay : IDisplay
    {
        private readonly Color[] frame;

        public FrameDisplay(Color[] frame)
        {
            this.frame = frame;
        }

        public int Width => 64;
        public int Height => 64;
        public void Clear() => Array.Clear(frame);
        public void Update(int? frameIntervalMs) { }

        public void SetPixel(int x, int y, Color color)
        {
            if ((uint)x < 64 && (uint)y < 64) frame[y * 64 + x] = color;
        }

        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }

        public void DrawLine(int x0, int y0, int x1, int y1, Color color)
        {
            var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
            for (var i = 0; i <= steps; i++)
                SetPixel(x0 + (steps == 0 ? 0 : (x1 - x0) * i / steps), y0 + (steps == 0 ? 0 : (y1 - y0) * i / steps), color);
        }

        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
        {
            for (var j = 0; j < height; j++)
            for (var i = 0; i < width; i++)
            {
                var edge = i == 0 || j == 0 || i == width - 1 || j == height - 1;
                if (edge || fillColor != null) SetPixel(x + i, y + j, edge ? color : fillColor!.Value);
            }
        }
    }
}
