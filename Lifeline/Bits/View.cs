using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Lifeline.Bits;

/// <summary>
/// A 64×64 frame in floating-point colour with a light map. Pixels drawn with <c>lit</c> are scenery
/// that only shows where light falls (the searchlight, fires, the base lamps); everything else glows
/// by itself. Also an <see cref="IDisplay"/>, so text can be drawn into it.
/// </summary>
public sealed class Frame : IDisplay
{
    public readonly float[] R = new float[4096], G = new float[4096], B = new float[4096], Light = new float[4096];
    public readonly bool[] Lit = new bool[4096];
    public int Width => 64;
    public int Height => 64;

    public void Clear()
    {
        Array.Clear(R);
        Array.Clear(G);
        Array.Clear(B);
        Array.Clear(Lit);
        Array.Fill(Light, 0.18f);
    }

    public void Update(int? frameIntervalMs) { }

    public void Put(float fx, float fy, Color c, bool lit = false)
    {
        int x = (int)MathF.Round(fx), y = (int)MathF.Round(fy);
        if ((uint)x >= 64 || (uint)y >= 64) return;
        var i = y * 64 + x;
        R[i] = c.R; G[i] = c.G; B[i] = c.B;
        Lit[i] = lit;
    }

    public void Add(float fx, float fy, Color c, float a)
    {
        int x = (int)MathF.Round(fx), y = (int)MathF.Round(fy);
        if ((uint)x >= 64 || (uint)y >= 64) return;
        var i = y * 64 + x;
        R[i] += c.R * a; G[i] += c.G * a; B[i] += c.B * a;
    }

    public void Lamp(float cx, float cy, int r, float k)
    {
        for (var j = -r; j <= r; j++)
        for (var i = -r; i <= r; i++)
        {
            int x = (int)MathF.Round(cx + i), y = (int)MathF.Round(cy + j);
            if ((uint)x >= 64 || (uint)y >= 64) continue;
            var d = MathF.Sqrt(i * i + j * j) / r;
            if (d < 1) Light[y * 64 + x] += k * (1 - d) * (1 - d);
        }
    }

    public void SetPixel(int x, int y, Color color) => Put(x, y, color);
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { Put(x0, y0, color); Put(x1, y1, color); }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => Put(x, y, color);
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            Put(x + i, y + j, fillColor ?? color);
    }

    public void Dim(int y0, int y1, float k)
    {
        for (var y = Math.Max(0, y0); y < Math.Min(64, y1); y++)
        for (var x = 0; x < 64; x++)
        {
            var i = y * 64 + x;
            R[i] *= k; G[i] *= k; B[i] *= k;
        }
    }
}

/// <summary>
/// Draws a night of Lifeline: sky, moon and a far ridge; the ground, base, huts, prisoners and tanks,
/// lit only by the searchlight cone, the base lamps, burning huts and flashes; then everything that
/// glows (the helicopter, tracers, shells, jets, sparks, torches), the map strip along the top and the
/// HUD. Keeps the purely visual effects (particles, flashes, shake, banners) itself.
/// </summary>
public sealed class View
{
    private sealed class Part
    {
        public float X, Y, Vx, Vy, Gravity;
        public int Life, Max, LightRadius;
        public Color Color;
    }

    private static Color Rgb(int r, int g, int b) => Color.FromArgb(r, g, b);
    private static readonly Color White = Rgb(232, 236, 248), Beam = Rgb(255, 224, 138), Home = Rgb(92, 240, 138), Alarm = Rgb(255, 90, 80);
    private static readonly Color Fire1 = Rgb(255, 140, 40), Fire2 = Rgb(255, 210, 90), Spark = Rgb(255, 240, 180);
    private static readonly Color Body = Rgb(90, 190, 110), BodyDark = Rgb(50, 120, 70), Glass = Rgb(150, 220, 255), Rotor = Rgb(200, 205, 220), Skid = Rgb(130, 135, 150);

    private readonly Random random;
    private readonly List<Part> parts = new();
    private int tick, flash, shake, banner, bannerMax;
    private string top = "", bottom = "";
    private Color bannerColor = Beam;
    private float cam = 0;
    public readonly Frame Frame = new();

    public View(Random random) => this.random = random;

    private float Rand(float a, float b) => a + (float)random.NextDouble() * (b - a);

    private static uint Hash(int a, int b)
    {
        var h = (uint)(a * 73856093 ^ b * 19349663);
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    public void Banner(string a, string b, int ticks, Color color)
    {
        top = a;
        bottom = b;
        banner = bannerMax = ticks;
        bannerColor = color;
    }

    // ---------- Effects ----------

    public void Tick(Night n, List<NightEvent> events)
    {
        tick++;
        if (n.Tick == 1) Banner("NIGHT 1", "RIDGE CAMP", 120, Beam);
        if (n.Tick == 120) Banner("RED GUNS", "GREEN TURNS", 70, Beam);
        if (n.Tick == 190) Banner("HOLD BLUE", "FOR LADDER", 70, Beam);
        foreach (var e in events) OnEvent(n, e);

        foreach (var p in parts)
        {
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vy += p.Gravity;
            p.Life--;
        }
        parts.RemoveAll(p => p.Life <= 0);
        if (flash > 0) flash--;
        if (shake > 0) shake--;
        if (banner > 0) banner--;
        var target = Math.Clamp(n.X - 32 + n.Face * 8, 0, Night.World - 64);
        cam += (target - cam) * 0.08f;
    }

    private void Burst(float x, float y, int count, float speed, int lightRadius)
    {
        for (var i = 0; i < count; i++)
        {
            var a = Rand(0, MathF.PI * 2);
            var v = Rand(0, speed);
            parts.Add(new Part
            {
                X = x, Y = y, Vx = MathF.Cos(a) * v, Vy = MathF.Sin(a) * v - 0.4f, Gravity = 0.04f, Life = 20 + random.Next(25), Max = 45,
                Color = i % 3 == 0 ? Spark : Fire1, LightRadius = i < 2 ? lightRadius : 0,
            });
        }
    }

    private void OnEvent(Night n, NightEvent e)
    {
        switch (e.Kind)
        {
            case Ev.Boom: Burst(e.X, e.Y, 7, 0.8f, 8); break;
            case Ev.BigBoom: Burst(e.X, e.Y, 28, 1.4f, 14); shake = Math.Max(shake, 6); break;
            case Ev.Spark: parts.Add(new Part { X = e.X, Y = e.Y, Vy = -0.2f, Life = 6, Max = 6, Color = Fire2 }); break;
            case Ev.Muzzle: parts.Add(new Part { X = e.X, Y = e.Y, Life = 3, Max = 3, Color = Spark, LightRadius = 6 }); break;
            case Ev.TankFire: parts.Add(new Part { X = e.X, Y = e.Y, Life = 4, Max = 4, Color = Fire2, LightRadius = 9 }); break;
            case Ev.HutOpen:
                Burst(e.X, e.Y, 20, 1.4f, 14);
                flash = 3;
                if (n.Huts.Count(h => h.Open) == 1) Banner("ALARM!", "JETS COMING", 80, Alarm);
                break;
            case Ev.Rescued:
                parts.Add(new Part { X = e.X, Y = e.Y, Vy = -0.2f, Life = 30, Max = 30, Color = Home, LightRadius = 4 });
                break;
            case Ev.Boarded:
                parts.Add(new Part { X = e.X, Y = e.Y, Vy = -0.3f, Life = 12, Max = 12, Color = Home });
                break;
            case Ev.Lost:
                for (var i = 0; i < 4; i++) parts.Add(new Part { X = e.X, Y = e.Y, Vx = Rand(-0.3f, 0.3f), Vy = Rand(-0.6f, -0.1f), Gravity = 0.03f, Life = 24, Max = 24, Color = Alarm });
                break;
            case Ev.Hit:
                Burst(e.X, e.Y, 8, 0.8f, 8);
                flash = 6;
                shake = 10;
                break;
            case Ev.Crash:
                Burst(e.X, e.Y, 40, 1.4f, 14);
                flash = 10;
                shake = 20;
                Banner("GOING", "DOWN", 90, Alarm);
                break;
            case Ev.Repaired: parts.Add(new Part { X = e.X, Y = e.Y - 4, Vy = -0.2f, Life = 20, Max = 20, Color = Home }); break;
            case Ev.Respawn: Banner("READY", "", 60, Home); break;
            case Ev.JetIn: Banner("JET!", "", 40, Alarm); break;
            case Ev.MissileFired: parts.Add(new Part { X = e.X, Y = e.Y, Life = 4, Max = 4, Color = Spark, LightRadius = 8 }); break;
            case Ev.GameOver: Banner("NIGHT", "LOST", 200, Alarm); break;
        }
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display, Night n)
    {
        var f = Frame;
        f.Clear();
        var c = (int)MathF.Round(cam) + (shake > 0 ? random.Next(-1, 2) : 0);

        DrawSky(f, c);
        DrawGround(f, n, c);
        DrawLights(f, n, c);
        for (var i = 0; i < 4096; i++)
        {
            if (!f.Lit[i]) continue;
            var k = MathF.Min(1.3f, f.Light[i]);
            f.R[i] *= k; f.G[i] *= k; f.B[i] *= k;
        }
        DrawGlowing(f, n, c);
        DrawHud(f, n);

        if (flash > 0)
            for (var i = 0; i < 4096; i++)
            {
                var a = flash / 16f;
                f.R[i] += (255 - f.R[i]) * a; f.G[i] += (255 - f.G[i]) * a; f.B[i] += (255 - f.B[i]) * a;
            }
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var i = y * 64 + x;
            display.SetPixel(x, y, Color.FromArgb((int)MathF.Min(255, f.R[i]), (int)MathF.Min(255, f.G[i]), (int)MathF.Min(255, f.B[i])));
        }
    }

    private void DrawSky(Frame f, int c)
    {
        for (var y = 0; y < 64; y++)
        {
            var t = y / 50f;
            var sky = Rgb((int)(6 + t * 10), (int)(8 + t * 12), (int)(26 + t * 26));
            for (var x = 0; x < 64; x++)
            {
                f.Put(x, y, sky);
                if (y is > 6 and < 32 && Hash(x + (int)(c * 0.1f), y) % 150 == 0) f.Put(x, y, Rgb(90, 95, 130));
            }
        }
        for (var j = -3; j <= 3; j++)
        for (var i = -3; i <= 3; i++)
            if (i * i + j * j <= 10) f.Put(54 + i, 15 + j, i + j < 1 ? Rgb(225, 228, 240) : Rgb(160, 165, 190));
        for (var x = 0; x < 64; x++)
        {
            var wx = x + c * 0.35f;
            var h = (int)MathF.Round(38 + 4 * MathF.Sin(wx / 31) + 3 * MathF.Sin(wx / 13));
            for (var y = h; y < 64; y++) f.Put(x, y, Rgb(16, 20, 44));
        }
    }

    private void DrawGround(Frame f, Night n, int c)
    {
        for (var x = 0; x < 64; x++)
        {
            var wx = x + c;
            var g = Night.Ground(wx);
            for (var y = g; y < 64; y++)
            {
                var k = (int)(Hash(wx, y) % 5);
                f.Put(x, y, y == g ? Rgb(46, 104, 58) : Rgb(70 + k * 4, 52 + k * 3, 40), lit: true);
            }
        }
        // The base: a pad with a marked middle, and the hangar.
        for (var wx = Night.PadLeft; wx < Night.PadRight; wx++)
            f.Put(wx - c, 50, wx is > 17 and < 23 ? Rgb(200, 200, 120) : Rgb(120, 122, 136), lit: true);
        for (var wx = 0; wx < 12; wx++)
        for (var y = 40; y < 50; y++)
            f.Put(wx - c, y, y == 40 ? Rgb(120, 126, 150) : Rgb(78, 84, 104), lit: true);
        for (var y = 44; y < 50; y++) f.Put(Night.HangarX - 1 - c, y, Rgb(30, 30, 40), lit: true);

        foreach (var h in n.Huts)
        {
            var g = Night.Ground(h.X);
            var x0 = h.X - c;
            if (!h.Open)
            {
                for (var i = -3; i <= 3; i++)
                for (var j = 1; j <= 5; j++)
                    f.Put(x0 + i, g - j, j == 5 || Math.Abs(i) == 3 && j == 4 ? Rgb(150, 64, 44) : Rgb(112, 82, 52), lit: true);
                f.Put(x0, g - 2, Rgb(20, 14, 10), lit: true);
            }
            else for (var i = -3; i <= 3; i++) f.Put(x0 + i, g - 1, Rgb(40, 30, 26), lit: true);
        }
        foreach (var p in n.Prisoners)
        {
            var g = Night.Ground(p.X);
            var x = p.X - c;
            f.Put(x, g - 1, Rgb(220, 224, 235), lit: true);
            f.Put(x, g - 2, Rgb(240, 190, 150), lit: true);
        }
        foreach (var t in n.Tanks)
        {
            var g = Night.Ground(t.X);
            var x = t.X - c;
            if (!t.Alive)
            {
                for (var i = -2; i <= 2; i++) f.Put(x + i, g - 1, Rgb(40, 40, 40), lit: true);
                continue;
            }
            for (var i = -3; i <= 3; i++)
            {
                f.Put(x + i, g - 1, Rgb(60, 66, 44), lit: true);
                if (Math.Abs(i) < 3) f.Put(x + i, g - 2, Rgb(100, 112, 70), lit: true);
            }
            var d = n.X > t.X ? 1 : -1;
            f.Put(x, g - 3, Rgb(100, 112, 70), lit: true);
            f.Put(x + d, g - 3, Rgb(140, 150, 100), lit: true);
            f.Put(x + d * 2, g - 4, Rgb(140, 150, 100), lit: true);
        }
    }

    private void DrawLights(Frame f, Night n, int c)
    {
        if (n.Dead == 0)
        {
            // The searchlight: a cone from under the nose, forward and down; straight down when landed or on the ladder.
            float sx = n.X - c, sy = n.Y + 2;
            float dx = n.Landed ? n.Face : n.Ladder ? n.Face * 0.15f : n.Face * 0.55f, dy = n.Landed ? 0.3f : 1;
            var dl = MathF.Sqrt(dx * dx + dy * dy);
            float ux = dx / dl, uy = dy / dl, edge = MathF.Cos(0.5f);
            for (var y = 0; y < 64; y++)
            for (var x = 0; x < 64; x++)
            {
                float px = x - sx, py = y - sy;
                var d = MathF.Sqrt(px * px + py * py);
                if (d < 1 || d > 66) continue;
                var cos = (px * ux + py * uy) / d;
                if (cos < edge) continue;
                var k = MathF.Min(1, (cos - edge) / (1 - edge) * 2.5f) * (1 - d / 66) * 1.4f;
                var i = y * 64 + x;
                f.Light[i] += k;
                if (!f.Lit[i])
                {
                    f.R[i] += 90 * k * 0.55f; f.G[i] += 78 * k * 0.55f; f.B[i] += 40 * k * 0.55f;
                }
            }
        }
        f.Lamp(20 - c, 47, 16, 0.7f);
        foreach (var h in n.Huts)
            if (h.Burn > 0) f.Lamp(h.X - c, Night.Ground(h.X) - 3, 16, 0.6f + Rand(0, 0.15f));
        foreach (var p in parts)
            if (p.LightRadius > 0 && p.Life > p.Max - 6) f.Lamp(p.X - c, p.Y, p.LightRadius, 0.9f);
    }

    private void DrawGlowing(Frame f, Night n, int c)
    {
        // Pad lights, fires, prisoners' torches.
        if (tick / 16 % 2 == 1)
            foreach (var wx in new[] { Night.PadLeft, Night.PadRight - 1 })
                f.Put(wx - c, 49, Home);
        foreach (var h in n.Huts)
        {
            if (!h.Open || h.Burn <= 0) continue;
            var g = Night.Ground(h.X);
            for (var k = 0; k < 3; k++) f.Put(h.X - c + random.Next(-3, 4), g - 2 - random.Next(0, 4), random.Next(2) == 0 ? Fire1 : Fire2);
        }
        foreach (var p in n.Prisoners)
            if (p.State == PrisonerState.Wait && p.Age % 36 < 5)
                f.Put(p.X - c + (p.Age % 72 < 36 ? 1 : -1), Night.Ground(p.X) - 3, Rgb(255, 240, 140));

        foreach (var b in n.Bullets)
        {
            f.Put(b.X - c, b.Y, Rgb(255, 236, 150));
            f.Put(b.X - c - MathF.Sign(b.Vx), b.Y, Rgb(160, 120, 60));
        }
        foreach (var s in n.Shells)
        {
            if (s.Missile)
            {
                f.Put(s.X - c, s.Y, tick % 4 < 2 ? Rgb(255, 255, 255) : Alarm);
                if (tick % 2 == 0) parts.Add(new Part { X = s.X, Y = s.Y, Life = 14, Max = 14, Color = Rgb(110, 110, 130) });
            }
            else f.Put(s.X - c, s.Y, Rgb(255, 150, 60));
        }
        foreach (var j in n.Jets)
        {
            var x = j.X - c;
            var d = MathF.Sign(j.Vx);
            for (var i = -3; i <= 3; i++) f.Put(x + i, j.Y, Rgb(150, 156, 176));
            f.Put(x + d * 3, j.Y, Rgb(200, 205, 220));
            f.Put(x - d * 2, j.Y - 1, Rgb(150, 156, 176));
            f.Put(x - d * 3, j.Y - 1, Rgb(150, 156, 176));
            f.Put(x - d * 4, j.Y, tick % 4 < 2 ? Fire1 : Fire2);
        }
        if (n.Ladder)
            for (var y = (int)MathF.Round(n.Y) + 3; y < Night.Ground(n.X); y++)
                f.Put(n.X - c + (y % 2 == 0 ? 1 : 0), y, Rgb(200, 180, 120));
        if (n.Dead == 0 && !(n.Over && !n.Won)) DrawHelicopter(f, (int)MathF.Round(n.X - c), (int)MathF.Round(n.Y), n.Face, Math.Clamp(-n.Vx * n.Face, -1, 1));
        foreach (var p in parts) f.Add(p.X - c, p.Y, p.Color, 0.4f + 0.6f * p.Life / p.Max);
    }

    private void DrawHelicopter(Frame f, int x, int y, int face, float tilt)
    {
        int F(int v) => x + face * v;
        var spin = tick % 4 < 2;
        for (var i = -5; i <= 5; i++)
            if (spin ? i % 2 == 0 : i % 2 != 0) f.Put(F(i), y - 3, Rotor);
        f.Put(F(0), y - 2, Rgb(120, 125, 140));
        for (var i = -2; i <= 2; i++)
        {
            f.Put(F(i), y - 1, Body);
            f.Put(F(i), y, Rgb(70, 160, 90));
        }
        f.Put(F(2), y - 1, Glass);
        f.Put(F(3), y, Glass);
        for (var i = -1; i <= 1; i++) f.Put(F(i), y + 1, BodyDark);
        var ty = (int)MathF.Round(tilt);
        for (var i = 3; i <= 6; i++) f.Put(F(-i), y - 1 + (i == 6 ? -1 : 0) + (i > 4 ? ty : 0), Rgb(70, 160, 90));
        f.Put(F(-6), y - 2 + ty, tick % 30 < 15 ? Alarm : Rgb(120, 40, 36));
        for (var i = -2; i <= 3; i++) f.Put(F(i), y + 2, Skid);
    }

    private const float Scale = Night.World / 63f;

    private void DrawHud(Frame f, Night n)
    {
        // The map strip: base, camps (orange closed, blinking yellow while prisoners wait), tanks, jets, the helicopter.
        for (var x = 0; x < 64; x++)
        {
            f.Put(x, 0, Rgb(10, 14, 32));
            f.Put(x, 1, Rgb(10, 14, 32));
        }
        f.Put(2, 1, Home);
        f.Put(3, 1, Home);
        foreach (var h in n.Huts)
        {
            var mx = (int)MathF.Round(h.X / Scale);
            var waiting = n.Prisoners.Any(p => p.State != PrisonerState.Home && MathF.Abs(p.X - h.X) < 30);
            f.Put(mx, 1, !h.Open ? Rgb(200, 120, 50) : waiting ? (tick / 8 % 2 == 0 ? Rgb(255, 240, 140) : Rgb(120, 100, 40)) : Rgb(60, 50, 40));
        }
        foreach (var t in n.Tanks) if (t.Alive) f.Put(MathF.Round(t.X / Scale), 0, Rgb(150, 60, 50));
        foreach (var j in n.Jets) f.Put(Math.Clamp(MathF.Round(j.X / Scale), 0, 63), 0, Alarm);
        if (n.Dead == 0) f.Put(MathF.Round(n.X / Scale), 0, Rgb(255, 255, 255));

        // Seats, health, spare helicopters, home and lost counts.
        for (var i = 0; i < Night.Seats; i++) f.Put(1 + i * 2, 3, i < n.Carry ? Home : Rgb(30, 40, 60));
        for (var i = 0; i < n.Hp && n.Dead == 0; i++) f.Put(1 + i * 2, 5, Alarm);
        for (var i = 0; i < n.Lives - 1; i++)
        {
            f.Put(60 - i * 4, 4, Body);
            f.Put(61 - i * 4, 4, Body);
            f.Put(59 - i * 4, 4, Rotor);
        }
        var home = n.Rescued.ToString();
        TinyFont.Draw(f, 40 - TinyFont.Width(home) / 2, 3, Home, home);
        if (n.Lost > 0)
        {
            var lost = n.Lost.ToString();
            TinyFont.Draw(f, 50 - TinyFont.Width(lost) / 2, 3, Alarm, lost);
        }

        if (n.Won) DrawTally(f, n);
        else if (banner > 0)
        {
            f.Dim(23, bottom == "" ? 31 : 38, 0.4f);
            TinyFont.DrawCentered(f, 32, 25, bannerColor, top);
            if (bottom != "") TinyFont.DrawCentered(f, 32, 32, White, bottom);
        }
    }

    private void DrawTally(Frame f, Night n)
    {
        f.Dim(8, 60, 0.18f);
        TinyFont.DrawCentered(f, 32, 12, Beam, n.Lost == 0 ? "ALL HOME!" : "NIGHT DONE");
        var lines = new (string Label, string Value, Color Color)[]
        {
            ("HOME", $"{n.Rescued}/{Night.Total}", Home), ("LOST", $"{n.Lost}", n.Lost == 0 ? Home : Alarm),
            ("BONUS", $"{n.NoLossBonus}", White), ("CREW", $"{n.LivesBonus}", White),
        };
        var since = tick - wonAt(n);
        for (var i = 0; i < lines.Length; i++)
        {
            if (since < 20 + i * 25) break;
            var y = 21 + i * 7;
            TinyFont.Draw(f, 4, y, Rgb(170, 180, 210), lines[i].Label);
            TinyFont.Draw(f, 60 - TinyFont.Width(lines[i].Value), y, lines[i].Color, lines[i].Value);
        }
        if (since >= 130) TinyFont.DrawCentered(f, 32, 50, Beam, n.Score.ToString());
    }

    private int wonTick = -1;
    private int wonAt(Night n)
    {
        if (wonTick < 0) wonTick = tick;
        return wonTick;
    }
}
