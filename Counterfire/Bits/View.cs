using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Counterfire.Bits;

/// <summary>A colour as three floats (0-255 each, may go over while light is being added up).</summary>
public readonly record struct Col(float R, float G, float B)
{
    public static Col Hex(string h) => new(Convert.ToInt32(h.Substring(1, 2), 16), Convert.ToInt32(h.Substring(3, 2), 16), Convert.ToInt32(h.Substring(5, 2), 16));
    public static readonly Col Black = new(0, 0, 0), White = new(255, 255, 255);

    public static Col Mix(Col a, Col b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return new Col(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
    }

    public static Col Of(Color c) => new(c.R, c.G, c.B);
    public Color ToColor() => Color.FromArgb(C(R), C(G), C(B));
    private static int C(float v) => v <= 0 ? 0 : v >= 255 ? 255 : (int)v;
}

/// <summary>
/// The frame as light: drawing either sets a pixel or adds light to it, so bursts, trails and glows
/// that overlap brighten each other the way real light does. Clamped only when it goes to the panel.
/// </summary>
public sealed class Light
{
    public readonly float[] Px = new float[64 * 64 * 3];
    private readonly HashSet<int> seen = new();

    public void Clear() => Array.Clear(Px);

    public void Set(float x, float y, Col c)
    {
        int ix = (int)MathF.Round(x), iy = (int)MathF.Round(y);
        if ((uint)ix >= 64 || (uint)iy >= 64) return;
        var k = (iy * 64 + ix) * 3;
        Px[k] = c.R; Px[k + 1] = c.G; Px[k + 2] = c.B;
    }

    public void Add(float x, float y, Col c, float a)
    {
        if (a <= 0) return;
        int ix = (int)MathF.Round(x), iy = (int)MathF.Round(y);
        if ((uint)ix >= 64 || (uint)iy >= 64) return;
        var k = (iy * 64 + ix) * 3;
        Px[k] += c.R * a; Px[k + 1] += c.G * a; Px[k + 2] += c.B * a;
    }

    /// <summary>Paints (a &lt; 0) or adds light to a filled disc; colour can depend on distance from the centre, 0-1.</summary>
    public void Disc(float cx, float cy, float r, Func<float, Col> col, float a = -1)
    {
        var rr = (int)MathF.Ceiling(r) + 1;
        int ix = (int)MathF.Round(cx), iy = (int)MathF.Round(cy);
        for (var y = -rr; y <= rr; y++)
        for (var x = -rr; x <= rr; x++)
        {
            float dx = ix + x - cx, dy = iy + y - cy, q = dx * dx + dy * dy;
            if (q > r * r + 0.3f) continue;
            var c = col(MathF.Sqrt(q) / MathF.Max(r, 0.01f));
            if (a < 0) Set(ix + x, iy + y, c); else Add(ix + x, iy + y, c, a);
        }
    }

    public void Disc(float cx, float cy, float r, Col col, float a = -1) => Disc(cx, cy, r, _ => col, a);

    public void Ring(float cx, float cy, float r, Col c, float a)
    {
        seen.Clear();
        var n = Math.Max(16, (int)MathF.Ceiling(r * 8));
        for (var i = 0; i < n; i++)
        {
            var t = i / (float)n * MathF.Tau;
            int x = (int)MathF.Round(cx + MathF.Cos(t) * r), y = (int)MathF.Round(cy + MathF.Sin(t) * r);
            if (!seen.Add(x * 1000 + y)) continue;
            Add(x, y, c, a);
        }
    }

    public void Rect(int x, int y, int w, int h, Col c)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++) Set(x + i, y + j, c);
    }
}

/// <summary>Lets the core font and fireworks draw into the light buffer: adds light, optionally turned 180° for the far seat.</summary>
public sealed class Pen : IDisplay
{
    private readonly Light light;
    public bool Flip;
    public float A = 1;

    public Pen(Light light) => this.light = light;

    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color)
    {
        if (Flip) { x = 63 - x; y = 63 - y; }
        light.Add(x, y, Col.Of(color), A);
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var j = -radius; j <= radius; j++)
        for (var i = -radius; i <= radius; i++)
            if (i * i + j * j <= radius * radius + radius) SetPixel(x + i, y + j, fillColor ?? color);
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        for (var n = 0; n < 200; n++)
        {
            SetPixel(x0, y0, color);
            if (x0 == x1 && y0 == y1) break;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++) SetPixel(x + i, y + j, color);
    }
}

/// <summary>
/// Draws Counterfire as light. A night sky with each side's horizon haze and a few twinkling stars;
/// searchlights sweeping up from the outer cities; living skylines with flickering windows and
/// blinking antennas; strike trails that cool from white-hot to coloured smoke; bursts with a flash
/// frame, a hot core, a shockwave ring and light spilled onto the ground; burning, smoking ruins;
/// debris that lands; a one-pixel shake on hits; fireworks for a round won; and every word drawn the
/// right way up for the seat it's meant for.
/// </summary>
public sealed class View
{
    private sealed class Part
    {
        public float X, Y, Vx, Vy, G;
        public int Life, Max, Floor = -1;
        public Col C;
        public bool Smoke;
    }

    private sealed class TrailPt
    {
        public float X, Y;
        public int Age, Life, Side;
        public bool Strike;
    }

    private sealed class Word
    {
        public string Text = "";
        public float X, Y;
        public int Side, Age, Life;
        public Col C;
        public bool Rise;
    }

    public static readonly Col[] Team = { Col.Hex("#3dff6e"), Col.Hex("#ffb020") };
    private static readonly Col[] Hot = { Col.Hex("#c8ffd6"), Col.Hex("#fff0c0") };
    private static readonly Col[] Gnd = { Col.Hex("#0b3417"), Col.Hex("#3f2700") };
    private static readonly Col[] Sky = { Col.Hex("#0d2e26"), Col.Hex("#2e1a06") };
    private static readonly Col EnemySky = Col.Hex("#3a0a10");
    private static readonly Col Yel = Col.Hex("#ffe04a"), Red = Col.Hex("#ff3b2a"), Ora = Col.Hex("#ff8a1e"), Blu = Col.Hex("#58b8ff");
    private static readonly Col Gry = Col.Hex("#8a8f98"), Smk = new(70, 66, 72), Star = new(130, 140, 190), Beam = new(150, 175, 215);
    private static readonly Col Mid = new(44, 50, 38), Flush = new(110, 28, 8), Loser = new(46, 6, 4), Gold = Col.Hex("#ffd24a");
    private static readonly int[] Hts = { 3, 5, 4, 2, 4, 3 };

    private readonly Random rnd;
    private readonly Light L = new();
    private readonly Pen pen;
    private readonly Fireworks fireworks;
    private readonly List<Part> parts = new();
    private readonly List<TrailPt> trail = new();
    private readonly List<Word> words = new();
    private readonly (float X, float Y, float Ph)[] stars;
    private readonly float[] flash = new float[2];
    private int t, shake, showLeft, showSide;

    public View(Random rnd)
    {
        this.rnd = rnd;
        pen = new Pen(L);
        fireworks = new Fireworks(64, 64, new Random(rnd.Next())) { Brightness = 0.85f };
        var list = new List<(float, float, float)>();
        for (var i = 0; i < 70; i++)
        {
            float x = Hash(i, 1) * 64, y = Hash(i, 2) * 64;
            if (Math.Abs(y - 31.5f) is < 21 and > 2) list.Add(((int)x, (int)y, Hash(i, 3) * 6.28f));
        }
        stars = list.ToArray();
    }

    /// <summary>The last frame's mean brightness, 0-255, for the power budget.</summary>
    public float Mean { get; private set; }

    private static float Hash(int a, int b)
    {
        var n = unchecked(a * 374761393 + b * 668265263);
        n = unchecked((n ^ (int)((uint)n >> 13)) * 1274126177);
        return (uint)(n ^ (int)((uint)n >> 16)) / 4294967296f;
    }

    // ---------- Effects over time ----------

    private void Spark(float x, float y, Col c, int n, float pxPerSec, float grav = 0, int floor = -1)
    {
        for (var i = 0; i < n; i++)
        {
            var a = (float)rnd.NextDouble() * MathF.Tau;
            var v = pxPerSec / 60f * (0.35f + (float)rnd.NextDouble() * 0.85f);
            var life = 27 + rnd.Next(45);
            parts.Add(new Part { X = x, Y = y, Vx = MathF.Cos(a) * v, Vy = MathF.Sin(a) * v, G = grav / 3600f, Life = life, Max = life, C = c, Floor = floor });
        }
    }

    private void Say(string text, int side, float y, Col c, int life = 110, float x = 32, bool rise = false)
    {
        if (side < 0)
        {
            Say(text, 0, y, c, life, x, rise);
            Say(text, 1, y, c, life, x, rise);
            return;
        }
        words.Add(new Word { Text = text, X = x, Y = y, Side = side, Life = life, C = c, Rise = rise });
    }

    /// <summary>A side's own picture of a screen point: the far player sees the board turned round.</summary>
    private static (float X, float Y) Own(int side, float x, float y) => side == 1 ? (63 - x, 63 - y) : (x, y);

    public void Tick(Duel d, List<Ev> events)
    {
        t++;
        foreach (var p in parts)
        {
            p.Vy += p.G;
            p.X += p.Vx;
            p.Y += p.Vy;
            var drag = p.Smoke ? 0.995f : 0.95f;
            p.Vx *= drag;
            if (!p.Smoke) p.Vy *= drag;
            p.Life--;
            if (p.Floor == 0 && p.Y > 61) { p.Y = 61; p.Vy = 0; p.Vx *= 0.5f; }
            if (p.Floor == 1 && p.Y < 2) { p.Y = 2; p.Vy = 0; p.Vx *= 0.5f; }
        }
        parts.RemoveAll(p => p.Life <= 0);
        foreach (var q in trail) q.Age++;
        trail.RemoveAll(q => q.Age >= q.Life);
        foreach (var w in words) w.Age++;
        words.RemoveAll(w => w.Age >= w.Life);
        for (var s = 0; s < 2; s++) flash[s] = Math.Max(0, flash[s] - 1 / 40f);
        if (shake > 0) shake--;

        foreach (var m in d.Missiles)
        {
            float dx = m.X - m.Lx, dy = m.Y - m.Ly;
            if (dx * dx + dy * dy < 1) continue;
            trail.Add(new TrailPt { X = m.X, Y = m.Y, Life = m.Strike ? 114 : 27, Side = m.Side, Strike = m.Strike });
            m.Lx = m.X;
            m.Ly = m.Y;
        }

        for (var s = 0; s < 2; s++)
        {
            if (!d.Present(s)) continue;
            var sd = d.Sides[s];
            for (var c = 0; c < 4; c++)
            {
                if (sd.City[c] || rnd.NextDouble() > 7 / 60.0) continue;
                var life = 84 + rnd.Next(72);
                parts.Add(new Part
                {
                    X = Duel.CityX[c] + 0.5f + (float)rnd.NextDouble() * 5, Y = Duel.Yk(s, 1 + (float)rnd.NextDouble() * 2),
                    Vx = ((float)rnd.NextDouble() - 0.5f) * 2.5f / 60, Vy = Duel.Up(s) * (2.5f + (float)rnd.NextDouble() * 3) / 60,
                    Life = life, Max = life, C = Smk, Smoke = true,
                });
            }
        }

        if (showLeft > 0)
        {
            if (showLeft % 20 == 0)
            {
                var shells = new[] { FireworkShell.Peony, FireworkShell.Chrysanthemum, FireworkShell.Ring, FireworkShell.Crossette, FireworkShell.Palm, FireworkShell.Willow };
                float x = 10 + (float)rnd.NextDouble() * 44, y = showSide == 1 ? 9 + (float)rnd.NextDouble() * 15 : 38 + (float)rnd.NextDouble() * 15;
                var main = rnd.Next(3) == 0 ? Team[showSide].ToColor() : new[] { Color.FromArgb(255, 80, 60), Color.FromArgb(90, 170, 255), Color.FromArgb(255, 220, 90), Color.FromArgb(220, 120, 255) }[rnd.Next(4)];
                fireworks.Burst(shells[rnd.Next(shells.Length)], x, y, main, Color.White, 0.55f + (float)rnd.NextDouble() * 0.25f);
            }
            showLeft--;
        }
        fireworks.Update();

        foreach (var e in events) React(d, e);
    }

    private void React(Duel d, Ev e)
    {
        switch (e.Kind)
        {
            case EvKind.Launch:
                Spark(e.X, e.Y, Col.Mix(Team[e.Side], Col.White, 0.5f), 5, 10);
                break;
            case EvKind.Dry:
                Spark(e.X, e.Y, Red, 3, 6);
                break;
            case EvKind.Burst:
                Spark(e.X, e.Y, Col.White, 3, 10);
                break;
            case EvKind.Kill:
                Spark(e.X, e.Y, Col.White, 5, 16);
                break;
            case EvKind.CityHit:
            {
                shake = 27;
                flash[e.Side] = 1;
                var g = -Duel.Up(e.Side) * 40;
                var cx = Duel.CityX[e.N] + 2.5f;
                Spark(cx, e.Y, Col.Mix(Team[e.Side], Col.White, 0.3f), 16, 22, g, e.Side);
                Spark(cx, e.Y, Ora, 14, 26, g, e.Side);
                Spark(cx, e.Y, Yel, 8, 12);
                break;
            }
            case EvKind.SiloHit:
                shake = 20;
                flash[e.Side] = 0.6f;
                Spark(e.X, e.Y, Red, 12, 20, -Duel.Up(e.Side) * 40, e.Side);
                Spark(e.X, e.Y, Ora, 8, 14);
                break;
            case EvKind.Ground:
                shake = Math.Max(shake, 12);
                Spark(e.X, e.Y, Ora, 6, 14, -Duel.Up(e.Side) * 40, e.Side);
                break;
            case EvKind.Chain:
                words.RemoveAll(w => w.Rise && w.X == e.X && w.Y == e.Y && w.Text.StartsWith("X"));
                words.Add(new Word { Text = "X" + Math.Min(9, e.N), X = e.X, Y = e.Y, Side = e.Side < 0 ? 0 : e.Side, Life = 78, C = Col.Mix(Team[e.Side < 0 ? 0 : e.Side], Col.White, 0.55f), Rise = true });
                break;
            case EvKind.DroneDown:
                Spark(e.X, e.Y, Blu, 18, 18);
                Spark(e.X, e.Y, Col.White, 8, 10);
                break;
            case EvKind.PowerUp:
                Say(((Power)e.N).ToString().ToUpperInvariant(), e.Side, 40, Blu, 100);
                break;
            case EvKind.SplitFired:
                Spark(e.X, e.Y, Col.White, 8, 14);
                break;
            case EvKind.FlakFired:
                Say("FLAK", e.Side, 40, Blu, 70);
                break;
            case EvKind.RoundStart:
                Say("ROUND " + e.N, -1, 45, Col.Mix(Col.White, Gold, 0.3f), 100);
                break;
            case EvKind.SuddenDeath:
                Say("SUDDEN", -1, 42, Red, 150);
                Say("DEATH", -1, 49, Red, 150);
                break;
            case EvKind.RoundWon:
                Say("WIN", e.Side, 45, Col.Mix(Team[e.Side], Col.White, 0.45f), d.Phase == Phase.Over ? 400 : 210);
                showSide = e.Side;
                showLeft = d.Phase == Phase.Over ? 300 : 190;
                break;
            case EvKind.RoundDraw:
                Say("DRAW", -1, 45, Col.White, 200);
                break;
            case EvKind.WaveStart:
                Say("WAVE " + e.N, 0, 45, Col.Mix(Col.White, Gold, 0.3f), 100);
                break;
            case EvKind.WaveClear:
                Say("WAVE CLEAR", 0, 40, Team[0], 170);
                Say("+" + e.N, 0, 47, Col.Mix(Col.White, Gold, 0.4f), 170);
                break;
            case EvKind.BonusCity:
                Say("BONUS CITY", 0, 33, Gold, 170);
                Spark(e.X, e.Y, Gold, 20, 16);
                break;
            case EvKind.GameOver:
                shake = 30;
                flash[0] = 1;
                break;
            case EvKind.BomberDown:
                Spark(e.X, e.Y, Red, 18, 22, 30, 0);
                Spark(e.X, e.Y, Col.White, 8, 12);
                words.Add(new Word { Text = "150", X = e.X, Y = e.Y, Side = 0, Life = 70, C = Gold, Rise = true });
                break;
        }
    }

    // ---------- The frame ----------

    public void Draw(IDisplay display, Duel d)
    {
        L.Clear();
        var secs = t / 60f;
        DrawSky(d, secs);
        for (var s = 0; s < 2; s++) if (d.Present(s)) DrawBeams(d.Sides[s], secs);
        DrawTrails();
        for (var s = 0; s < 2; s++) if (d.Present(s)) DrawEdge(d, d.Sides[s], secs);
        DrawFlyers(d, secs);
        DrawBlasts(d);
        foreach (var p in parts) L.Add(p.X, p.Y, p.C, p.Smoke ? 0.32f * p.Life / p.Max : Math.Min(1, p.Life / (float)p.Max * 1.7f));
        pen.Flip = false;
        pen.A = 1;
        fireworks.Draw(pen);
        DrawWords();
        DrawHud(d, secs);
        if (d.Phase is Phase.Intro or Phase.Play)
            for (var s = 0; s < 2; s++) if (d.Present(s)) DrawCursor(d, d.Sides[s], secs);

        int ox = 0, oy = 0;
        if (shake > 0)
        {
            ox = rnd.Next(2) * 2 - 1;
            oy = shake > 12 ? rnd.Next(2) * 2 - 1 : 0;
        }
        var sum = 0f;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            int sx = x - ox, sy = y - oy;
            if ((uint)sx >= 64 || (uint)sy >= 64) { display.SetPixel(x, y, Color.Black); continue; }
            var k = (sy * 64 + sx) * 3;
            var c = new Col(L.Px[k], L.Px[k + 1], L.Px[k + 2]);
            var col = c.ToColor();
            sum += col.R + col.G + col.B;
            display.SetPixel(x, y, col);
        }
        Mean = sum / (64 * 64 * 3);
    }

    private void DrawSky(Duel d, float secs)
    {
        var tint = (d.Phase is Phase.Between or Phase.Over) && d.Duelling && d.RoundWinner >= 0 ? 1 - d.RoundWinner : -1;
        for (var y = 0; y < 64; y++)
        {
            var s = y > 31 ? 0 : 1;
            var dist = s == 1 ? y : 63 - y;
            var k = Math.Min(1, dist / 20f);
            var c = Col.Mix(Sky[s], Col.Black, k);
            if (!d.Present(1) && s == 1) c = Col.Mix(EnemySky, Col.Black, Math.Min(1, y / 14f));
            if (flash[s] > 0) c = Col.Mix(c, Flush, flash[s] * (1 - k * 0.5f) * 0.75f);
            if (s == tint || (d.Mode == Mode.Waves && d.Over)) c = Col.Mix(c, Loser, 0.6f);
            for (var x = 0; x < 64; x++) L.Set(x, y, c);
        }
        foreach (var (x, y, ph) in stars) L.Add(x, y, Star, 0.13f + 0.12f * MathF.Sin(secs * 2.2f + ph));

        if (!d.Duelling) return;
        var frac = d.Sudden ? 1 : d.RoundLeft / (float)Duel.RoundTicks;
        var col = Mid;
        if (d.Sudden) col = Col.Mix(Mid, Red, 0.45f + 0.35f * MathF.Sin(secs * 6));
        else if (d.Phase == Phase.Play && d.RoundLeft < 10 * Duel.TicksPerSecond && d.RoundLeft / 30 % 2 == 0) col = Col.Mix(Mid, Col.White, 0.35f);
        for (var x = 0; x < 64; x++)
        {
            if (Math.Abs(x - 31.5f) > 32 * frac + 0.5f || x % 4 >= 2) continue;
            L.Set(x, x % 8 < 4 ? 31 : 32, col);
        }
    }

    private void DrawBeams(Side sd, float secs)
    {
        for (var j = 0; j < 2; j++)
        {
            var c = j == 0 ? 0 : 3;
            if (!sd.City[c]) continue;
            var a = MathF.Sin(secs * 0.55f + j * 2.1f + sd.S * 1.3f) * 0.5f + (j == 1 ? -0.3f : 0.3f);
            float bx = Duel.CityX[c] + (j == 1 ? 4 : 1), by = Duel.Yk(sd.S, 4), ux = MathF.Sin(a), uy = Duel.Up(sd.S) * MathF.Cos(a);
            var lit = new HashSet<int>();
            for (var l = 2; l < 27; l++)
            {
                var al = 0.17f * (1 - l / 27f);
                var w = l * 0.09f;
                for (var o = -w; o <= w + 0.01f; o += 0.7f)
                {
                    int x = (int)MathF.Round(bx + ux * l - uy * o), y = (int)MathF.Round(by + uy * l + ux * o);
                    if (lit.Add(x * 1000 + y)) L.Add(x, y, Beam, al);
                }
            }
        }
    }

    private void DrawTrails()
    {
        foreach (var q in trail)
        {
            var k = q.Age / (float)q.Life;
            if (q.Strike)
            {
                var c = k < 0.08f ? Col.Mix(Col.White, Yel, k / 0.08f)
                    : k < 0.3f ? Col.Mix(Yel, Ora, (k - 0.08f) / 0.22f)
                    : Col.Mix(Ora, Col.Mix(Team[q.Side], Smk, 0.45f), (k - 0.3f) / 0.4f);
                L.Add(q.X, q.Y, c, MathF.Pow(1 - k, 1.6f) * 0.95f);
            }
            else L.Add(q.X, q.Y, Col.Mix(Hot[q.Side], Team[q.Side], k * 2), (1 - k) * 0.55f);
        }
    }

    private void DrawEdge(Duel d, Side sd, float secs)
    {
        int s = sd.S;
        Col c = Team[s], g = Gnd[s];
        for (var k = 0; k < 3; k++) L.Rect(0, s == 1 ? k : 63 - k, 64, 1, Col.Mix(g, Col.Black, k * 0.25f));
        L.Rect(0, s == 1 ? 2 : 61, 64, 1, Col.Mix(g, c, 0.14f));
        var fr = t / 5;
        for (var i = 0; i < 4; i++)
        {
            var x = Duel.CityX[i];
            if (!sd.City[i])
            {
                var heat = Math.Max(0.35f, 1 - (d.Tick - sd.LostAt[i]) / 60f * 0.12f);
                for (var u = 0; u < 6; u++)
                {
                    var h = (u * 7 + i) % 3 == 0 ? 2 : 1;
                    for (var k = 0; k < h; k++) L.Set(x + u, Duel.Yk(s, k), Col.Mix(Gry, Col.Black, 0.62f + k * 0.12f));
                }
                for (var u = 0; u < 6; u++)
                {
                    var fh = Hash(u + i * 9 + s * 50, fr);
                    if (fh >= 0.6f) continue;
                    var k = (int)(Hash(u * 3 + s, fr + i) * 3 * heat);
                    L.Add(x + u, Duel.Yk(s, k), Col.Mix(Yel, Red, fh * 1.7f), 0.95f * heat);
                    L.Add(x + u, Duel.Yk(s, k + 1), Red, 0.4f * heat);
                }
                L.Disc(x + 2.5f, Duel.Yk(s, 1), 3, Ora, 0.09f * heat);
                continue;
            }
            for (var u = 0; u < 6; u++)
            for (var k = 0; k < Hts[u]; k++)
            {
                var top = k == Hts[u] - 1;
                var win = !top && k % 2 == 1 && (u + i) % 2 == 0;
                var col = Col.Mix(c, Col.Black, 0.42f);
                if (top) col = Col.Mix(c, Col.White, 0.35f);
                else if (win) col = Hash(u * 31 + i * 7 + k + s * 97, (int)(secs * 0.7f + u * 0.37f)) > 0.22f ? Col.Mix(Yel, Col.White, 0.2f) : Col.Mix(c, Col.Black, 0.78f);
                L.Set(x + u, Duel.Yk(s, k), col);
            }
            L.Set(x + 1, Duel.Yk(s, 5), Gry);
            if ((secs * 1.4f + i * 0.3f) % 1 < 0.25f)
            {
                L.Set(x + 1, Duel.Yk(s, 6), Red);
                L.Disc(x + 1, Duel.Yk(s, 6), 1, Red, 0.2f);
            }
        }
        for (var i = 0; i < 3; i++)
        {
            var q = sd.Silos[i];
            var x = Duel.SiloX[i];
            var down = q.Down > 0;
            var col = down ? Col.Mix(Red, Col.Black, 0.5f) : Col.Mix(c, Col.White, 0.1f);
            L.Rect(x - 3, (int)Duel.Yk(s, 0), 7, 1, Col.Mix(col, Col.Black, 0.45f));
            L.Rect(x - 2, (int)Duel.Yk(s, 1), 5, 1, Col.Mix(col, Col.Black, 0.15f));
            L.Rect(x - 1, (int)Duel.Yk(s, 2), 3, 1, col);
            var ready = q.Ammo > 0 && !down;
            L.Set(x, Duel.Yk(s, 3), ready ? Col.Mix(c, Col.White, 0.5f + 0.5f * MathF.Sin(secs * 5 + i)) : Col.Mix(Red, Col.Black, 0.5f));
            if (down && Hash(i + s * 3, fr) < 0.5f) L.Add(x + (Hash(i, fr) * 4 - 2), Duel.Yk(s, 4 + Hash(i + 5, fr) * 3), Ora, 0.6f);
            for (var a = 0; a < q.Ammo; a++)
            {
                int px, row;
                if (a < 8) { px = x - 3 + (a % 4) * 2; row = a < 4 ? 0 : 1; }
                else { px = x - 1 + (a - 8) * 2; row = 2; }
                L.Set(px, s == 1 ? row : 63 - row, Col.Mix(c, Col.White, 0.3f));
            }
            // The next missile reloading: a dim pip growing in.
            if (d.Duelling && !down && q.Ammo < Duel.AmmoDuel && q.Reload > 0)
            {
                var a = q.Ammo;
                int px = x - 3 + (a % 4) * 2, row = a < 4 ? 0 : 1;
                L.Set(px, s == 1 ? row : 63 - row, Col.Mix(Col.Black, c, 0.15f + 0.4f * q.Reload / (float)Duel.ReloadTicks));
            }
        }
    }

    private void DrawFlyers(Duel d, float secs)
    {
        if (d.Drone != null)
        {
            var x = d.Drone.X;
            var f = d.Drone.Vx > 0 ? 1 : -1;
            L.Disc(x, Duel.MidY, 2.5f, Blu, 0.12f);
            L.Rect((int)MathF.Round(x) - 2, 31, 5, 1, Blu);
            L.Set(x + 2 * f, 32, Col.White);
            L.Set(x, 30, Col.Mix(Blu, Col.White, 0.5f));
            L.Set(x - 2 * f, 30, Blu);
            L.Set(x - 3 * f, 31, (int)(secs * 6) % 2 == 0 ? Red : Col.White);
        }
        foreach (var b in d.Bombers)
        {
            int x = (int)MathF.Round(b.X), y = (int)MathF.Round(b.Y), f = b.Vx > 0 ? 1 : -1;
            var hull = new Col(140, 36, 44);
            L.Disc(x, y, 3, Red, 0.08f);
            L.Rect(x - 3, y, 7, 1, hull);
            L.Rect(x - 1, y - 1, 3, 1, Col.Mix(hull, Col.Black, 0.3f));
            L.Rect(x - 1, y + 1, 3, 1, Col.Mix(hull, Col.Black, 0.3f));
            L.Set(x + 3 * f, y, Col.Mix(Col.White, Yel, 0.3f));
            if ((int)(secs * 4) % 2 == 0) L.Set(x - 3 * f, y, Red);
        }
        foreach (var m in d.Missiles)
        {
            if (m.Strike)
            {
                L.Disc(m.X, m.Y, 1.3f, Team[m.Side], 0.2f);
                L.Add(m.X - m.Vx * 6, m.Y - m.Vy * 6, Hash((int)(m.X * 9), t) > 0.5f ? Yel : Ora, 0.9f);
                L.Set(m.X, m.Y, Col.White);
            }
            else
            {
                L.Disc(m.X, m.Y, 1, Team[m.Side], 0.3f);
                L.Set(m.X, m.Y, Hot[m.Side]);
            }
        }
    }

    private void DrawBlasts(Duel d)
    {
        foreach (var b in d.Blasts)
        {
            if (!b.Started) continue;
            var k = b.Age / 60f;
            var r = b.Radius;
            var fade = Math.Max(0, (k - 0.55f) / 0.6f);
            var live = 1 - k / 1.15f;
            L.Disc(b.X, b.Y, r + 3, Ora, 0.13f * live);
            if (k < 0.07f) L.Disc(b.X, b.Y, r + 1, Col.White);
            else
                L.Disc(b.X, b.Y, r, q =>
                {
                    var c = q < 0.4f ? Col.Mix(Col.White, Yel, q / 0.4f) : q < 0.8f ? Col.Mix(Yel, Ora, (q - 0.4f) / 0.4f) : Col.Mix(Ora, Red, (q - 0.8f) / 0.2f);
                    return Col.Mix(c, Col.Mix(Red, Col.Black, 0.5f), k * 1.1f);
                }, fade > 0 ? 1 - fade : -1);
            if (k < 0.8f) L.Ring(b.X, b.Y, r + k * 14, Col.Mix(Col.White, Team[Math.Max(0, b.Side)], 0.6f), 0.45f * (1 - k / 0.8f));
            for (var s = 0; s < 2; s++)
            {
                if (!d.Present(s)) continue;
                var dist = Math.Abs(b.Y - (s == 1 ? 1 : 62));
                if (dist >= 14) continue;
                for (var x = -10; x <= 10; x++)
                {
                    var a = 0.4f * live * (1 - Math.Abs(x) / 11f) * (1 - dist / 14);
                    for (var j = 0; j < 3; j++) L.Add(b.X + x, s == 1 ? j : 63 - j, Ora, a * (1 - j * 0.25f));
                }
            }
        }
    }

    private void Text(string text, int side, float ownX, float ownY, Col c, float a)
    {
        pen.Flip = side == 1;
        pen.A = a;
        TinyFont.DrawCentered(pen, (int)MathF.Round(ownX), (int)MathF.Round(ownY) - 2, c.ToColor(), text);
        pen.Flip = false;
        pen.A = 1;
    }

    private void DrawWords()
    {
        foreach (var w in words)
        {
            var a = Math.Min(1, Math.Min(w.Age / 6f, (w.Life - w.Age) / 30f));
            if (w.Rise)
            {
                var (ox, oy) = Own(w.Side, w.X, w.Y);
                oy -= 6 + w.Age / 60f * 5;
                Text(w.Text, w.Side, Math.Clamp(ox, 6, 57), oy, w.C, a);
            }
            else Text(w.Text, w.Side, w.X, w.Y, w.C, a);
        }
    }

    private void DrawHud(Duel d, float secs)
    {
        if (!d.Duelling)
        {
            pen.A = 0.75f;
            TinyFont.Draw(pen, 63 - TinyFont.Width(d.Score.ToString()), 0, Color.FromArgb(200, 200, 220), d.Score.ToString());
            TinyFont.Draw(pen, 0, 0, Color.FromArgb(150, 110, 110), "W" + d.Wave);
            pen.A = 1;
            return;
        }
        for (var s = 0; s < 2; s++)
        {
            var sd = d.Sides[s];
            for (var k = 0; k < 2; k++)
            {
                var (x, y) = Own(s, 1 + k * 2, 50);
                var won = sd.Wins > k;
                L.Set(x, y, won ? Gold : new Col(40, 40, 46));
                if (won) L.Disc(x, y, 1, Gold, 0.18f);
            }
            if (sd.Armed != Power.None && (int)(secs * 3) % 3 != 0)
                Text(sd.Armed == Power.Split ? "S" : "F", s, 61, 50, Blu, 0.9f);
        }
    }

    private void DrawCursor(Duel d, Side sd, float secs)
    {
        var pu = 0.7f + 0.3f * MathF.Sin(secs * 9 + sd.S * 2);
        float x = sd.Cx, y = sd.Cy;
        if (d.Duelling && !Duel.Mine(sd.S, y))
        {
            // Strike mode: corner brackets, and a blinking mark over what it would hit.
            var c = Col.Mix(Team[sd.S], Red, 0.55f);
            foreach (var (u, v) in new[] { (-2, -2), (-1, -2), (-2, -1), (2, -2), (1, -2), (2, -1), (-2, 2), (-1, 2), (-2, 1), (2, 2), (1, 2), (2, 1) })
                L.Add(x + u, y + v, c, pu);
            var tg = Duel.StrikeTarget(x);
            if ((int)(secs * 5) % 2 == 0)
            {
                var o = 1 - sd.S;
                L.Add(Duel.StructX[tg], Duel.Yk(o, 7), Red, 0.9f);
                L.Add(Duel.StructX[tg], Duel.Yk(o, 8), Red, 0.5f);
            }
            return;
        }
        var cc = Col.Mix(Team[sd.S], Col.White, 0.35f);
        foreach (var (u, v) in new[] { (-2, 0), (-3, 0), (2, 0), (3, 0), (0, -2), (0, -3), (0, 2), (0, 3) }) L.Add(x + u, y + v, cc, pu);
        L.Add(x, y, cc, 0.3f * pu);
    }
}
