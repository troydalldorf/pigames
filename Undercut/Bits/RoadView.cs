using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Undercut.Bits;

/// <summary>
/// A horizontal band of a display, drawn in its own coordinates and clipped to the band. Two-player
/// games draw each player's half through one of these (player 2's on top of a RotatedDisplay).
/// </summary>
public sealed class Viewport : IDisplay
{
    private readonly IDisplay inner;
    private readonly int top;

    public Viewport(IDisplay inner, int top, int height)
    {
        this.inner = inner;
        this.top = top;
        Height = height;
    }

    public int Width => inner.Width;
    public int Height { get; }
    public void Clear() { }
    public void Update(int? frameIntervalMs) => inner.Update(frameIntervalMs);

    public void SetPixel(int x, int y, Color color)
    {
        if (x >= 0 && x < Width && y >= 0 && y < Height) inner.SetPixel(x, y + top, color);
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var dy = -radius; dy <= radius; dy++)
        for (var dx = -radius; dx <= radius; dx++)
            if (dx * dx + dy * dy <= radius * radius) SetPixel(x + dx, y + dy, fillColor ?? color);
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        if (y0 == y1)
        {
            if (y0 < 0 || y0 >= Height) return;
            var a = Math.Max(0, Math.Min(x0, x1));
            var b = Math.Min(Width - 1, Math.Max(x0, x1));
            if (a <= b) inner.DrawLine(a, y0 + top, b, y0 + top, color);
            return;
        }
        if (x0 == x1)
        {
            if (x0 < 0 || x0 >= Width) return;
            var a = Math.Max(0, Math.Min(y0, y1));
            var b = Math.Min(Height - 1, Math.Max(y0, y1));
            if (a <= b) inner.DrawLine(x0, a + top, x0, b + top, color);
            return;
        }
        var n = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (var i = 0; i <= n; i++)
            SetPixel(x0 + (x1 - x0) * i / n, y0 + (y1 - y0) * i / n, color);
    }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var row = y; row < y + height; row++)
        {
            var edge = row == y || row == y + height - 1;
            if (fillColor != null && !edge) DrawLine(x, row, x + width - 1, row, fillColor.Value);
            if (edge) DrawLine(x, row, x + width - 1, row, color);
            else
            {
                SetPixel(x, row, color);
                SetPixel(x + width - 1, row, color);
            }
        }
    }
}

/// <summary>
/// The chase camera's geometry for a view of a given height. Screen rows below the horizon each show
/// the road at one distance (nearer rows lower down); the player's car sits on the row at
/// <see cref="CameraBack"/>. The full-screen view and a two-player half use the same physics, only
/// the numbers here change.
/// </summary>
public sealed class Projection
{
    public Projection(int viewHeight)
    {
        ViewHeight = viewHeight;
        Horizon = (int)MathF.Round(viewHeight * .36f);
        K = 1.69f * (viewHeight - 1 - Horizon + .5f);
        CarY = viewHeight - (int)MathF.Round(viewHeight * 6 / 56f);
        CameraBack = K / (CarY - Horizon + .5f);
        CarScale = Math.Max(.6f, viewHeight / 56f);
        F = 26 * CarScale * CameraBack;
    }

    public int ViewHeight { get; }
    public int Horizon { get; }
    public float K { get; }
    public int CarY { get; }
    public float CameraBack { get; }
    public float CarScale { get; }
    /// <summary>Screen pixels per unit of road width, times distance.</summary>
    public float F { get; }
    public float Far => K / 1.6f;
}

/// <summary>Something to draw on the road: another player or a rival.</summary>
public readonly record struct CarMark(float D, float X, Color Body, bool Brake, bool Spray);

public static class RoadView
{
    public static readonly Color Ink = Color.FromArgb(21, 22, 26);
    public static readonly Color White = Color.FromArgb(240, 240, 240);
    public static readonly Color Dash = Color.FromArgb(11, 11, 13);
    public static readonly Color Yellow = Color.FromArgb(244, 207, 58);
    public static readonly Color Gold = Color.FromArgb(255, 196, 0);
    public static readonly Color Mint = Color.FromArgb(60, 207, 110);
    public static readonly Color Scarlet = Color.FromArgb(255, 59, 48);
    public static readonly Color Grey = Color.FromArgb(150, 150, 156);
    public static readonly Color Dim = Color.FromArgb(42, 42, 46);
    public static readonly Color[] ButtonColors =
    {
        Color.FromArgb(60, 207, 110), Color.FromArgb(61, 139, 255), Color.FromArgb(255, 77, 61), Color.FromArgb(244, 207, 58),
    };

    private static readonly Color PitLane = Color.FromArgb(64, 65, 72);
    private static readonly Color Wall = Color.FromArgb(200, 200, 204);
    private static readonly Color WetRoad = Color.FromArgb(40, 46, 62);
    private static readonly Color RainGrey = Color.FromArgb(120, 128, 138);
    private static readonly Color Rain = Color.FromArgb(150, 180, 230);
    private static readonly Color BrakeOff = Color.FromArgb(107, 26, 23);
    private static readonly Color BrakeOn = Color.FromArgb(255, 59, 48);
    private static readonly Color Flame = Color.FromArgb(111, 200, 255);

    // Rear view of a car, 12 by 7: k dark, b bodywork, w white, l brake lights, t tires.
    private static readonly string[] Sprite =
    {
        ".kkkkkkkkkk.",
        ".kbbbbbbbbk.",
        "....bwwb....",
        "tt.bbbbbb.tt",
        "ttkbbllbbktt",
        "tt.kbbbbk.tt",
        "tt..kkkk..tt",
    };

    public static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static Color Scale(Color a, float k) => Color.FromArgb(
        Math.Clamp((int)(a.R * k), 0, 255), Math.Clamp((int)(a.G * k), 0, 255), Math.Clamp((int)(a.B * k), 0, 255));

    private static int Mod(int a, int n) => ((a % n) + n) % n;

    /// <summary>How far ahead (positive) or behind another car is, taking the shorter way round the lap.</summary>
    public static float Gap(float from, float to, float length) => (float)Math.IEEERemainder(to - from, length);

    public static void Draw(IDisplay d, Projection p, Circuit c, Racer viewer, IEnumerable<CarMark> cars, float wet, int step, bool boostFlame)
    {
        var h = p.Horizon;
        var sky1 = Mix(c.SkyTop, RainGrey, wet * .5f);
        var sky2 = Mix(c.SkyBottom, RainGrey, wet * .5f);
        for (var y = 0; y <= h; y++) d.DrawLine(0, y, 63, y, Mix(sky1, sky2, y / (float)h));

        // Sun or moon, hidden by heavy rain.
        if (wet < .6f)
        {
            var r = (c.Night ? 2.5f : 4.3f) * Math.Max(.6f, p.ViewHeight / 56f);
            var cy = c.Night ? Math.Max(3, h - 13) : h - 4;
            var cx = (float)(((44 - viewer.Background * .25f) % 96 + 96) % 96 - 16);
            var glow = Mix(c.Accent, sky2, wet);
            for (var y = (int)(cy - r); y <= cy + r; y++)
            for (var x = (int)(cx - r); x <= cx + r; x++)
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) < r * r) d.SetPixel(x, y, glow);
        }

        var far = c.FarLine;
        var near = c.NearLine;
        var farColor = Mix(c.Far, RainGrey, wet * .3f);
        var scale = p.ViewHeight / 56f;
        for (var x = 0; x < 64; x++)
        {
            var fh = (int)(far[Mod((int)MathF.Floor(x + viewer.Background * .5f), 128)] * Math.Max(.55f, scale));
            d.DrawLine(x, h - fh, x, h, farColor);
            if (c.Skyline == Skyline.Peaks && fh > 7) d.DrawLine(x, h - fh, x, h - fh + 1, c.Accent);
            if (c.Skyline == Skyline.City)
                for (var y = h - fh + 1; y < h - 1; y += 2)
                    if (Mod(x * 7 + y * 3 + (int)(viewer.Background * .5f) * 7, 5) == 0)
                        d.SetPixel(x, y, (x + y) % 3 == 0 ? Color.FromArgb(255, 70, 170) : c.Accent);
            var nh = (int)(near[Mod((int)MathF.Floor(x + viewer.Background), 128)] * Math.Max(.55f, scale));
            if (nh >= 1) d.DrawLine(x, h - nh, x, h, c.Near);
        }

        // The road, one row at a time from the bottom (nearest) up. Each row's distance comes from the
        // projection; the bends between the camera and that distance add up into a sideways offset.
        var camD = viewer.D - p.CameraBack;
        var rowOff = new float[p.ViewHeight];
        float slope = 0, off = 0, zPrev = 0;
        var row = new Color[64];
        var road1 = Mix(c.Road1, WetRoad, wet * .35f);
        var road2 = Mix(c.Road2, WetRoad, wet * .35f);
        for (var y = p.ViewHeight - 1; y > h; y--)
        {
            var z = p.K / (y - h + .5f);
            var dz = z - zPrev;
            zPrev = z;
            slope += c.CurveAt(camD + z) * dz;
            off += slope * dz;
            rowOff[y] = off;
            var s = camD + z;
            var sp = c.Mod(s);
            var stripe = ((int)MathF.Floor(s / 5) & 1) == 1;
            var fog = Math.Clamp((z - 6) / 30, 0, .8f);
            var pitZone = sp >= c.PitIn || sp < Circuit.PitOut;
            var start = sp < 1.6f;
            var box = sp >= c.Box - 1 && sp < c.Box + 3;
            for (var x = 0; x < 64; x++)
            {
                var wx = (x - 32) * z / p.F + viewer.X - off;
                var ax = Math.Abs(wx);
                Color col;
                if (ax < 1)
                {
                    col = stripe ? road1 : road2;
                    if (ax < .035f && (((int)MathF.Floor(s / 3)) & 1) == 1) col = White;
                    if (start) col = ((((int)MathF.Floor((wx + 1) * 6)) + (int)MathF.Floor(s * 2.5f)) & 1) == 1 ? White : Ink;
                }
                else if (ax < 1.12f) col = pitZone && wx > 0 ? (stripe ? Yellow : Ink) : (stripe ? c.KerbA : c.KerbB);
                else if (pitZone && wx > 0 && wx < 1.17f) col = White;
                else if (pitZone && wx > 0 && wx < 1.75f)
                    col = box && (wx < 1.22f || wx > 1.68f || sp < c.Box - .5f || sp >= c.Box + 2.5f) ? Yellow : PitLane;
                else if (pitZone && wx > 0 && wx < 1.9f) col = stripe ? Wall : c.KerbA;
                else col = stripe ? c.Grass1 : c.Grass2;
                row[x] = Mix(col, c.Haze, fog);
            }
            var runStart = 0;
            for (var x = 1; x <= 64; x++)
            {
                if (x < 64 && row[x].ToArgb() == row[runStart].ToArgb()) continue;
                d.DrawLine(runStart, y, x - 1, y, row[runStart]);
                runStart = x;
            }
        }

        // Cars, furthest first. Cars just behind the camera's target are drawn after the player's
        // own car, lower and bigger, so a car being passed stays in view for a moment.
        var zNear = p.K / (p.ViewHeight - 1 - h + .5f) + .03f;
        var marks = cars
            .Select(m => (m, z: Gap(viewer.D, m.D, c.Length) + p.CameraBack))
            .Where(t => t.z > zNear && t.z < p.Far)
            .OrderByDescending(t => t.z)
            .ToList();
        void DrawMark((CarMark m, float z) t)
        {
            var y = Math.Clamp((int)MathF.Round(h + p.K / t.z - .5f), h + 1, p.ViewHeight - 1);
            var cx = 32 + (t.m.X + rowOff[y] - viewer.X) * p.F / t.z;
            var fog = Math.Clamp((t.z - 6) / 30, 0, .8f);
            DrawCar(d, cx, h + p.K / t.z, p.CarScale * p.CameraBack / t.z, t.m.Body, Ink, t.m.Brake, c.Haze, fog, p.ViewHeight);
            if (t.m.Spray && wet > .3f && t.z < 9)
                for (var i = 0; i < 3; i++)
                    d.SetPixel((int)cx + Mod(step * 5 + i * 7, 9) - 4, (int)(h + p.K / t.z) - Mod(step + i, 3), Rain);
        }
        foreach (var t in marks.Where(t => t.z >= p.CameraBack)) DrawMark(t);
        DrawCar(d, 32, p.CarY, p.CarScale, viewer.Body, Tires.WearColor(viewer.Wear), viewer.Braking, c.Haze, 0, p.ViewHeight);
        if (boostFlame && step % 2 == 0)
        {
            d.SetPixel(31, p.CarY, Flame);
            d.SetPixel(32, p.CarY, Flame);
        }
        foreach (var t in marks.Where(t => t.z < p.CameraBack)) DrawMark(t);

        // Rain streaks.
        var drops = (int)(wet * 28 * p.ViewHeight / 56f);
        for (var i = 0; i < drops; i++)
        {
            var x = Mod(i * 37 + step * 11 + i * i * 3, 64);
            var y = Mod(i * 23 + step * 7, p.ViewHeight);
            d.SetPixel(x, y, Rain);
            d.SetPixel(x - 1, y - 1, Scale(Rain, .6f));
        }
    }

    public static void DrawCar(IDisplay d, float cx, float bottom, float scale, Color body, Color tire, bool brake,
        Color haze, float fog, int clipBottom)
    {
        if (scale < .3f)
        {
            var px = (int)MathF.Round(cx);
            var py = (int)MathF.Round(bottom) - 1;
            if (py < clipBottom)
            {
                d.SetPixel(px - 1, py, Mix(body, haze, fog));
                d.SetPixel(px, py, Mix(body, haze, fog));
            }
            return;
        }
        var w = 12 * scale;
        var hgt = 7 * scale;
        var left = cx - w / 2;
        var top = bottom - hgt;
        for (var x = Math.Max(0, (int)MathF.Floor(left)); x < Math.Min(64, left + w); x++)
        {
            var u = (int)MathF.Floor((x - left) / scale);
            if (u < 0 || u > 11) continue;
            for (var y = Math.Max(0, (int)MathF.Floor(top)); y < Math.Min(clipBottom, bottom); y++)
            {
                var v = (int)MathF.Floor((y - top) / scale);
                if (v < 0 || v > 6) continue;
                var ch = Sprite[v][u];
                if (ch == '.') continue;
                var col = ch switch
                {
                    'k' => Ink,
                    'b' => body,
                    'w' => White,
                    'l' => brake ? BrakeOn : BrakeOff,
                    _ => tire,
                };
                d.SetPixel(x, y, fog > 0 ? Mix(col, haze, fog) : col);
            }
        }
    }

    /// <summary>The pit box from above, 64 by 32: the car, its four wheels and their guns, the tire choice and the fuel.</summary>
    public static void DrawCrew(IDisplay d, Racer r, float fuelNeeded, int step)
    {
        var crew = r.Crew!;
        d.DrawRectangle(0, 0, 64, 32, Color.FromArgb(45, 46, 50), Color.FromArgb(45, 46, 50));
        for (var y = 7; y < 28; y += 2)
        {
            d.SetPixel(5, y, Yellow);
            d.SetPixel(58, y, Yellow);
        }
        void Box(int x, int y, int w, int h, Color col) => d.DrawRectangle(x, y, w, h, col, col);
        var shade = Scale(r.Body, .75f);
        Box(22, 7, 20, 2, r.Body);   // Front wing.
        Box(29, 9, 6, 2, r.Body);    // Nose.
        Box(28, 11, 8, 15, r.Body);  // Tub.
        Box(25, 15, 14, 8, shade);   // Sidepods.
        Box(30, 12, 4, 3, Ink);      // Cockpit.
        Box(24, 26, 16, 2, Ink);     // Rear wing.
        TinyFont.Draw(d, 31, 16, Tires.Colors[(int)crew.Pick], Tires.Letters[(int)crew.Pick]);

        var spots = new[] { (19, 9), (41, 9), (19, 19), (41, 19) };
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = spots[i];
            var w = crew.Wheels[i];
            var bc = ButtonColors[i];
            Box(x, y, 4, 6, Color.FromArgb(23, 23, 26));
            Box(x + 1, y + 1, 2, 4, w.Stage < 2 ? Scale(Tires.WearColor(r.Wear), .8f) : Tires.Colors[(int)crew.Pick]);
            switch (w.Stage)
            {
                case 0:
                    if (step / 4 % 2 == 0) d.DrawRectangle(x - 1, y - 1, 6, 8, bc);
                    break;
                case 1:
                    for (var yy = y; yy < y + 6; yy++)
                        if ((yy + step) % 3 == 0) d.DrawLine(x, yy, x + 3, yy, bc);
                    break;
                case 2:
                {
                    var mx = i % 2 == 0 ? 15 : 47;
                    var lo = (int)MathF.Round(w.Window * 5);
                    var hi = (int)MathF.Round((w.Window + PitCrew.WindowWidth) * 5);
                    for (var j = 0; j < 6; j++)
                    {
                        var col = w.Penalty > 0 ? Color.FromArgb(122, 26, 20) : j >= lo && j <= hi ? bc : Scale(bc, .3f);
                        d.DrawLine(mx, y + j, mx + 1, y + j, col);
                    }
                    if (w.Penalty <= 0) d.DrawLine(mx, y + (int)MathF.Round(w.Marker * 5), mx + 1, y + (int)MathF.Round(w.Marker * 5), White);
                    d.DrawRectangle(x - 1, y - 1, 6, 8, Scale(bc, .5f));
                    break;
                }
                case 3:
                    d.DrawLine(x, y - 2, x + 3, y - 2, Mint);
                    break;
            }
        }

        TinyFont.Draw(d, 1, 0, White, crew.Time.ToString("0.0"));
        if (crew.Ready && step / 4 % 2 == 0) TinyFont.Draw(d, 25, 0, Mint, "GO");
        // Tire choice: soft, medium, hard, wet as coloured swatches, the chosen one outlined.
        for (var i = 0; i < 4; i++)
        {
            var on = (int)crew.Pick == i;
            var x = 43 + i * 5;
            Box(x, 1, 3, 3, on ? Tires.Colors[i] : Scale(Tires.Colors[i], .35f));
            if (on) d.DrawRectangle(x - 1, 0, 5, 5, White);
        }

        TinyFont.Draw(d, 1, 27, Color.FromArgb(255, 159, 28), "F");
        Box(6, 28, 56, 3, Dim);
        var filled = (int)MathF.Round(Math.Clamp(r.Fuel, 0, 1) * 56);
        if (filled > 0) Box(6, 28, filled, 3, Color.FromArgb(255, 159, 28));
        var tick = 6 + (int)MathF.Round(Math.Clamp(fuelNeeded, 0, 1) * 55);
        d.DrawLine(tick, 27, tick, 31, White);
    }
}
