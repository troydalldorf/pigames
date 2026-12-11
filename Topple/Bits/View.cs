using System.Drawing;
using Core.Display;
using Core.Fonts;
using Core.Sounds;

namespace Topple.Bits;

/// <summary>A 64×64 frame in floating-point colour that blends; also an <see cref="IDisplay"/> for text.</summary>
public sealed class Canvas : IDisplay
{
    public readonly float[] R = new float[4096], G = new float[4096], B = new float[4096];
    public int Width => 64;
    public int Height => 64;

    public void Clear() { Array.Clear(R); Array.Clear(G); Array.Clear(B); }
    public void Update(int? frameIntervalMs) { }

    public void Put(float fx, float fy, Color c, float a = 1)
    {
        int x = (int)MathF.Round(fx), y = (int)MathF.Round(fy);
        if ((uint)x >= 64 || (uint)y >= 64) return;
        var i = y * 64 + x;
        if (a >= 1) { R[i] = c.R; G[i] = c.G; B[i] = c.B; return; }
        R[i] += (c.R - R[i]) * a; G[i] += (c.G - G[i]) * a; B[i] += (c.B - B[i]) * a;
    }

    public void Add(float fx, float fy, Color c, float a)
    {
        int x = (int)MathF.Round(fx), y = (int)MathF.Round(fy);
        if ((uint)x >= 64 || (uint)y >= 64) return;
        var i = y * 64 + x;
        R[i] += c.R * a; G[i] += c.G * a; B[i] += c.B * a;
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

    public void SetPixel(int x, int y, Color color) => Put(x, y, color);
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { Put(x0, y0, color); Put(x1, y1, color); }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => Put(x, y, color);
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            Put(x + i, y + j, fillColor ?? color);
    }
}

/// <summary>
/// Ridgeback's poses, facing right, 10 wide (the punch 11). '#' fur, 'h' lit fur, 'S' the silver saddle
/// (its brightness is the glow), 'F' face, 'E' eye, 'T' mouth (bared when roaring).
/// </summary>
public static class Gorilla
{
    public static readonly string[] Stand = { "...hhhh...", ".h####hhh.", "h#SSS##hE.", "#SSSSS#FFF", "#SSSS###FT", "######hh..", "####.#hh..", ".##..#hh..", ".##..#hh..", "###.hhhh.." };
    public static readonly string[] Walk = { "...hhhh...", ".h####hhh.", "h#SSS##hE.", "#SSSSS#FFF", "#SSSS###FT", "######hh..", "####.hh...", "..##.hh...", "..##..hh..", ".###.hhhh." };
    public static readonly string[] Punch = { "...hhhh....", ".h####hhh..", "h#SSS##hE..", "#SSSSS#FFF.", "#SSSS###FT.", "######hhhhh", "#####...hhh", ".##.#......", ".##.#......", "###hh......" };
    public static readonly string[] Roar = { "hh.......h", ".h..hhh.hh", ".hh##hEhh.", "..h#S#FTT.", "...#SS##..", "...#SSS#..", "...#SS##..", "...##.##..", "...#...#..", "..##...##." };
    public static readonly string[] Jump = { "......hh..", "...hhhhh..", ".h####hhh.", "h#SSS##hE.", "#SSSSS#FFF", "#SSSS###FT", "#######...", ".##..##...", "##....##..", ".........." };
    public static readonly string[] Hug = { ".....hh...", "..hhh.hh..", ".#hhh#hh..", ".#SS#hE...", "#SSSS##h..", "#SSSS####.", "#SSS###hh.", ".###.#hh..", ".##..##...", "..##..hh.." };
    public static readonly string[] Climb = { "..........", "..hhh..hh.", ".#hhh#hhh.", ".#SS#hE...", "#SSSS##...", "#SSSS##...", "#SSS####h.", ".###.#hhh.", ".##.##....", "..##hh...." };

    public static void Draw(Canvas f, string[] pose, float ox, float oy, int face, float glow, int tick, bool roaring)
    {
        for (var y = 0; y < pose.Length; y++)
        {
            var row = pose[y];
            for (var x = 0; x < row.Length; x++)
            {
                var ch = row[x];
                if (ch == '.') continue;
                var X = face > 0 ? x : 9 - x;
                Color c;
                switch (ch)
                {
                    case 'h': c = Color.FromArgb(146, 112, 100); break;
                    case 'S':
                        var k = (0.15f + 0.85f * glow) * ((x + y + (tick >> 3)) % 6 == 0 ? 1.12f : 1);
                        c = Color.FromArgb(C(40 + 170 * k), C(42 + 172 * k), C(50 + 190 * k));
                        break;
                    case 'F': c = Color.FromArgb(74, 74, 96); break;
                    case 'E': c = Color.FromArgb(255, C(60 + 90 * glow), 40); break;
                    case 'T': c = roaring ? Color.FromArgb(255, 250, 235) : Color.FromArgb(74, 74, 96); break;
                    default: c = Color.FromArgb(84, 62, 58); break;
                }
                f.Put(ox + X, oy + y, c);
            }
        }
    }

    private static int C(float v) => (int)Math.Clamp(v, 0, 255);
}

/// <summary>
/// Draws Topple: a night sky warming toward dawn, a far skyline, the towers block by block (lit windows,
/// cracks, transformers), falling tops at their angle, the street, tanks, searchlight helicopters, window
/// gunners, shots, dust and sparks, roar rings, Ridgeback, and the HUD (glow bar, score). Keeps the
/// purely visual effects itself and plays the sounds.
/// </summary>
public sealed class View
{
    private sealed class Part
    {
        public float X, Y, Vx, Vy, Gravity = 0.1f;
        public int Life, Max;
        public Color Color;
        public bool Glow;
    }

    private sealed class Pop
    {
        public string Text = "";
        public float X, Y;
        public int Life;
        public Color Color;
    }

    private static Color Rgb(int r, int g, int b) => Color.FromArgb(r, g, b);
    private static readonly Color[] Walls = { Rgb(92, 40, 34), Rgb(70, 58, 72), Rgb(96, 64, 40), Rgb(58, 52, 64) };
    private static readonly Color Window = Rgb(255, 205, 110), DarkWindow = Rgb(22, 18, 26), Gap = Rgb(60, 20, 16), CrackC = Rgb(255, 90, 30);
    private static readonly Color Cyan = Rgb(70, 230, 215), White = Rgb(236, 232, 224), Amber = Rgb(255, 180, 70), Red = Rgb(255, 70, 60);
    private static readonly Color Dust = Rgb(120, 100, 95), Ember = Rgb(255, 190, 90);

    private static readonly Sound ToppleSound = Sound.Tone(Wave.Saw, 150, 50, 0.7, 0.18f, 0.02, 0.9, 0.06, 11)
        .With(Sound.Noise(0.6, 900, 300, 0.12f, 0.05, 1)).Named("topple");
    private static readonly Sound RoarSound = Sound.Noise(0.55, 700, 180, 0.28f, 0.03, 1)
        .With(Sound.Tone(Wave.Saw, 120, 70, 0.55, 0.2f, 0.03, 1, 0.08, 16)).Named("roar");
    private static readonly Sound PunchSound = Sound.Noise(0.05, 3000, 900, 0.16f, 0.002, 2).Named("swing");

    private readonly Random random;
    private readonly List<Part> parts = new();
    private readonly List<Pop> pops = new();
    private readonly Dictionary<Sound, int> lastSound = new();
    private int tick, shake, banner, bannerMax, flash, clearAt = -1;
    private string top = "", bottom = "";
    private Color bannerColor = Amber;
    public readonly Canvas Frame = new();

    public View(Random random) => this.random = random;

    private float Rand(float a, float b) => a + (float)random.NextDouble() * (b - a);

    private void Banner(string a, string b, int ticks, Color color)
    {
        top = a;
        bottom = b;
        banner = bannerMax = ticks;
        bannerColor = color;
    }

    private void Play(Sound sound, float gain, float pitch = 1)
    {
        if (lastSound.TryGetValue(sound, out var at) && tick - at < 4) return;
        lastSound[sound] = tick;
        if (pitch == 1) Sfx.PlayVaried(sound, gain);
        else Sfx.Play(sound, gain, pitch);
    }

    private void Burst(float x, float y, Color c, int n, float speed, int life, float up = 0, bool glow = false, float gravity = 0.1f)
    {
        for (var i = 0; i < n; i++)
        {
            var a = random.NextDouble() * Math.PI * 2;
            var v = speed * (0.3f + (float)random.NextDouble());
            parts.Add(new Part
            {
                X = x, Y = y, Vx = (float)Math.Cos(a) * v, Vy = (float)Math.Sin(a) * v - up, Gravity = gravity,
                Life = (int)(life * (0.5 + random.NextDouble() * 0.5)), Max = life, Color = c, Glow = glow,
            });
        }
    }

    private void Say(string text, float x, float y, Color c) =>
        pops.Add(new Pop { Text = text, X = Math.Clamp(x, 2 + TinyFont.Width(text) / 2f, 62 - TinyFont.Width(text) / 2f), Y = y, Life = 50, Color = c });

    // ---------- Effects ----------

    public void Tick(City n, List<CityEvent> events)
    {
        tick++;
        if (n.Tick == 1) Banner("BLOCK 1", "MIDTOWN", 120, Amber);
        if (n.Tick == 130) Banner("CUT A FLOOR", "TO TOPPLE", 90, Amber);
        if (n.Tick == 1500) Banner("CRACK A BASE", "DROP ONE ON IT", 110, Amber);
        if (!n.Over && !n.Clearing && n.NightLeft is > 0 and <= 15 * City.TicksPerSecond && n.NightLeft % City.TicksPerSecond == 0)
            Play(n.NightLeft / City.TicksPerSecond % 2 == 0 ? Sfx.TickTock : Sfx.Tock, 0.35f);
        foreach (var e in events) OnEvent(n, e);

        foreach (var p in parts)
        {
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vy += p.Gravity;
            if (p.Y > City.Ground + 3) { p.Y = City.Ground + 3; p.Vx *= 0.6f; p.Vy = 0; }
            p.Life--;
        }
        parts.RemoveAll(p => p.Life <= 0);
        if (parts.Count > 700) parts.RemoveRange(0, parts.Count - 700);
        foreach (var p in pops) { p.Life--; p.Y -= 0.12f; }
        pops.RemoveAll(p => p.Life <= 0);
        if (shake > 0) shake--;
        if (banner > 0) banner--;
        if (flash > 0) flash--;
    }

    private void OnEvent(City n, CityEvent e)
    {
        var wall = Walls[e.Hue % 4];
        switch (e.Kind)
        {
            case Ev.Crack:
                Burst(e.X, e.Y, Ember, 2, 0.8f, 25, 0.6f, true);
                Play(Sfx.Hit, 0.25f, 0.7f);
                break;
            case Ev.Break:
                Burst(e.X, e.Y, wall, 4, 0.9f, 40, 0.5f);
                Burst(e.X, e.Y, Dust, 2, 0.5f, 50, 0.2f, false, 0.03f);
                Play(Sfx.Break, 0.3f, 0.8f);
                break;
            case Ev.Smash:
                Burst(e.X, e.Y, wall, 4, 1.2f, 40, 0.6f);
                Burst(e.X, e.Y, Ember, 2, 1f, 25, 0.5f, true);
                Play(Sfx.Crash, 0.35f);
                break;
            case Ev.Topple:
                Play(ToppleSound, 0.6f);
                shake = Math.Max(shake, 4);
                if (e.Value > 1)
                {
                    Say($"CHAIN X{e.Value}", e.X, e.Y - 6, Amber);
                    Play(Sfx.Combo, 0.5f, 0.9f + e.Value * 0.12f);
                }
                break;
            case Ev.Slam:
                shake = Math.Max(shake, 12);
                flash = Math.Max(flash, 3);
                Burst(e.X, City.Base - 2, Dust, 24, 1.3f, 60, 0.8f, false, 0.04f);
                Play(Sfx.BigExplosion, 0.55f);
                Play(Sfx.Thud, 0.8f);
                break;
            case Ev.Shudder:
                shake = Math.Max(shake, 6);
                Burst(e.X, e.Y, Dust, 10, 0.7f, 45, 0.3f, false, 0.03f);
                Play(Sfx.Thud, 0.7f, 0.8f);
                break;
            case Ev.Crumble:
                shake = Math.Max(shake, 8);
                Burst(e.X, e.Y, Dust, 30, 0.8f, 70, 0.4f, false, 0.03f);
                Play(Sfx.Crash, 0.5f, 0.8f);
                break;
            case Ev.Kill:
                var kind = (UnitKind)e.Value;
                Burst(e.X, e.Y, Rgb(255, 160, 50), kind == UnitKind.Gunner ? 5 : 14, 1.4f, 30, 0.8f, true);
                Burst(e.X, e.Y, Rgb(255, 230, 140), kind == UnitKind.Gunner ? 2 : 6, 0.8f, 18, 0.4f, true);
                if (kind != UnitKind.Gunner) Say(kind == UnitKind.Heli ? "150" : "100", e.X, e.Y - 6, White);
                Play(kind == UnitKind.Gunner ? Sfx.Pop : Sfx.Explosion, 0.45f);
                break;
            case Ev.Stomp:
                shake = Math.Max(shake, 5);
                Play(Sfx.Crash, 0.5f, 1.2f);
                break;
            case Ev.Hurt:
                shake = Math.Max(shake, e.Value >= 20 ? 8 : 3);
                Burst(e.X, e.Y, Rgb(210, 214, 240), 4, 1f, 20, 0.4f, true);
                Play(Sfx.Hurt, 0.4f);
                break;
            case Ev.Blackout:
                Burst(e.X, e.Y, Cyan, 24, 1.5f, 40, 1f, true);
                flash = Math.Max(flash, 2);
                Say("+GLOW", e.X, e.Y - 6, Cyan);
                Play(Sfx.Zap, 0.5f);
                Play(Sfx.PowerUp, 0.45f);
                break;
            case Ev.Roar:
                shake = Math.Max(shake, 10);
                Play(RoarSound, 0.8f);
                break;
            case Ev.EnemyShot:
                var from = (UnitKind)e.Value;
                Burst(e.X, e.Y, Rgb(255, 230, 150), 2, 0.5f, 6, 0, true, 0);
                if (from == UnitKind.Tank) Play(Sfx.HeavyShot, 0.25f);
                else Play(Sfx.EnemyShot, 0.18f);
                break;
            case Ev.Swing:
                Play(PunchSound, 0.5f);
                break;
            case Ev.Jump:
                Play(Sfx.Jump, 0.3f, 0.7f);
                break;
            case Ev.Land:
                if (e.Value > 15) shake = Math.Max(shake, 3);
                Burst(e.X, e.Y, Dust, 4, 0.6f, 25, 0.3f, false, 0.03f);
                Play(Sfx.Land, 0.5f, 0.6f);
                break;
            case Ev.Grab:
                Play(Sfx.Thud, 0.3f, 1.4f);
                break;
            case Ev.Climb:
                Play(Sfx.Scrape, 0.25f);
                break;
            case Ev.Touchdown:
                Play(Sfx.Land, 0.35f, 0.8f);
                break;
            case Ev.Clear:
                clearAt = tick;
                Play(Sfx.LevelUp, 0.7f);
                break;
            case Ev.NextBlock:
                clearAt = -1;
                Banner($"BLOCK {e.Value}", e.Value % 2 == 0 ? "TALLER" : "MIDTOWN", 120, Amber);
                break;
            case Ev.Dawn:
                Banner("SUNRISE", "ARMY IN", 400, Amber);
                Play(Sfx.Warning, 0.6f);
                break;
            case Ev.Down:
                Banner("RIDGEBACK", "IS DOWN", 400, Red);
                Burst(e.X, e.Y, Rgb(210, 214, 240), 30, 1.2f, 60, 0.6f, true);
                shake = 14;
                Play(Sfx.Die, 0.7f);
                break;
        }
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display, City n)
    {
        var f = Frame;
        f.Clear();
        DrawSky(f, n);
        foreach (var t in n.Towers) DrawTower(f, n, t);
        foreach (var s in n.Slabs) DrawSlab(f, s);
        DrawStreet(f);
        DrawUnits(f, n);
        foreach (var s in n.Shots)
        {
            var c = s.From switch { UnitKind.Tank => Rgb(255, 130, 40), UnitKind.Heli => Rgb(255, 250, 190), _ => Rgb(255, 80, 80) };
            f.Put(s.X, s.Y, c);
            f.Put(s.X - s.Vx, s.Y - s.Vy, c, 0.4f);
        }
        foreach (var p in parts)
        {
            var a = MathF.Min(1, p.Life / (float)Math.Max(1, p.Max / 2));
            if (p.Glow) f.Add(p.X, p.Y, p.Color, a);
            else f.Put(p.X, p.Y, p.Color, a);
        }
        foreach (var g in n.Rings)
            for (var a = 0f; a < 6.28f; a += 0.15f)
                f.Put(g.X + MathF.Cos(a) * g.R, g.Y + MathF.Sin(a) * g.R, Rgb(225, 230, 255), 1 - g.R / 16);
        DrawApe(f, n);
        foreach (var p in pops) TinyFont.DrawCentered(f, (int)MathF.Round(p.X), (int)MathF.Round(p.Y), p.Life > 12 || p.Life % 4 < 2 ? p.Color : Rgb(60, 50, 40), p.Text);
        DrawHud(f, n);

        if (flash > 0)
            for (var i = 0; i < 4096; i++)
            {
                var a = flash / 14f;
                f.R[i] += (255 - f.R[i]) * a; f.G[i] += (230 - f.G[i]) * a; f.B[i] += (200 - f.B[i]) * a;
            }
        int sx = shake > 0 ? random.Next(-1, 2) : 0, sy = shake > 0 ? random.Next(-1, 2) : 0;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            int px = Math.Clamp(x - sx, 0, 63), py = Math.Clamp(y - sy, 0, 63);
            var i = py * 64 + px;
            display.SetPixel(x, y, Color.FromArgb((int)MathF.Min(255, f.R[i]), (int)MathF.Min(255, f.G[i]), (int)MathF.Min(255, f.B[i])));
        }
    }

    private static uint Hash(int a, int b)
    {
        var h = (uint)(a * 73856093 ^ b * 19349663);
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    private void DrawSky(Canvas f, City n)
    {
        var t = n.NightDone;
        var t2 = t * t;
        for (var y = 0; y < City.Base; y++)
        {
            var k = y / 64f;
            float r = 4 + t2 * 70 * (0.5f + k), g = 3 + t2 * 22 * (0.4f + k), b = 12 + t * 20 * (1 - k);
            var c = Rgb((int)r, (int)g, (int)b);
            for (var x = 0; x < 64; x++) f.Put(x, y, c);
        }
        for (var i = 0; i < 26; i++)
        {
            int x = (int)(Hash(i, 3) % 64), y = (int)(Hash(i, 7) % 34) + 5;
            if ((tick + i * 13) % 110 > 3) f.Put(x, y, Rgb(130, 120, 150), 0.6f * (1 - t));
        }
        if (t > 0.85f)
        {
            var sr = (t - 0.85f) / 0.15f;
            var cy = 50 - sr * 12;
            for (var y = (int)cy - 6; y <= cy + 6; y++)
            for (var x = 26; x <= 38; x++)
                if (MathF.Sqrt((x - 32) * (x - 32) + (y - cy) * (y - cy)) < 5.5f) f.Put(x, y, Rgb(255, 160, 60), 0.85f);
        }
        // A far skyline, dark against the sky.
        for (var x = 0; x < 64; x++)
        {
            var h = 9 + (int)(MathF.Sin(x * 0.7f) * 3 + MathF.Sin(x * 0.23f) * 4);
            for (var y = City.Base - h - 6; y < City.Base; y++) f.Put(x, y, Rgb((int)(20 + t * 22), (int)(12 + t * 8), 26));
            if (Hash(x, 11) % 9 == 0) f.Put(x, City.Base - h - 2 + (int)(Hash(x, 5) % 4), Rgb(90, 70, 40), 0.7f * (1 - t * 0.6f));
        }
    }

    private static void Cell(Canvas f, float x0, float y0, int hp, bool lit, Color wall)
    {
        for (var y = 0; y < 4; y++)
        for (var x = 0; x < 4; x++)
            f.Put(x0 + x, y0 + y, Block(x, y, hp, lit, wall));
    }

    private static Color Block(int x, int y, int hp, bool lit, Color wall)
    {
        if (x is >= 1 and <= 2 && y is >= 1 and <= 2)
        {
            if (hp == 1) return x == 2 && y == 1 ? CrackC : Gap;
            return lit ? Window : DarkWindow;
        }
        if (x == 0 || y == 0) return Rgb(Math.Min(255, wall.R * 5 / 4), Math.Min(255, wall.G * 5 / 4), Math.Min(255, wall.B * 5 / 4));
        return wall;
    }

    private void DrawTower(Canvas f, City n, Tower t)
    {
        var wall = Walls[t.Hue % 4];
        for (var r = 0; r < t.Rows; r++)
        for (var k = 0; k < t.Cols; k++)
            if (t.Cells[r][k] > 0) Cell(f, t.X + k * City.B, City.Base - (r + 1) * City.B, t.Cells[r][k], t.Powered, wall);
        if (t.HasTransformer && t.Top(t.Tr) is int top)
        {
            var x = t.X + t.Tr * City.B + 1;
            var blink = (tick >> 3) % 2 == 0;
            f.Put(x, top - 1, Rgb(40, 170, 160));
            f.Put(x + 1, top - 1, Rgb(40, 170, 160));
            f.Put(x, top - 2, blink ? Rgb(150, 255, 240) : Cyan);
            f.Put(x + 1, top - 2, Rgb(40, 200, 190));
        }
    }

    private static void DrawSlab(Canvas f, Slab s)
    {
        var wall = Walls[s.Hue % 4];
        var a = s.A * s.Dir;
        float c = MathF.Cos(a), sn = MathF.Sin(a);
        foreach (var cell in s.Cells)
        {
            if (cell.Gone) continue;
            for (var y = 0f; y < 4; y += 0.5f)
            for (var x = 0f; x < 4; x += 0.5f)
            {
                float lx = cell.Dx + x, ly = cell.Dy + y;
                f.Put(s.Px + lx * c - ly * sn, s.Py + lx * sn + ly * c, Block((int)x, (int)y, cell.Hp, cell.Window, wall));
            }
        }
    }

    private void DrawStreet(Canvas f)
    {
        for (var y = City.Base; y < 64; y++)
        for (var x = 0; x < 64; x++)
            f.Put(x, y, y == City.Base ? Rgb(52, 46, 48) : Rgb(26, 24, 30));
        for (var x = 0; x < 64; x++)
            if (x % 8 < 4) f.Put(x, 62, Rgb(80, 72, 50));
    }

    private void DrawUnits(Canvas f, City n)
    {
        foreach (var u in n.Units)
        {
            switch (u.Kind)
            {
                case UnitKind.Tank:
                    for (var x = -2; x <= 2; x++)
                    {
                        f.Put(u.X + x, u.Y, Rgb(60, 70, 40));
                        f.Put(u.X + x, u.Y - 1, Rgb(96, 110, 60));
                    }
                    f.Put(u.X, u.Y - 2, Rgb(120, 130, 76));
                    f.Put(u.X + u.D, u.Y - 2, Rgb(120, 130, 76));
                    f.Put(u.X + u.D * 2, u.Y - 3, Rgb(160, 160, 100));
                    if (u.Fire < 20 && u.Fire % 4 < 2) f.Put(u.X + u.D * 2, u.Y - 3, Rgb(255, 200, 90));
                    break;
                case UnitKind.Heli:
                    for (var y = u.Y + 2; y < City.Ground; y++)
                    {
                        var sp = (y - u.Y) * 0.28f;
                        for (var x = -sp; x <= sp; x++) f.Add(u.X + x, y, Rgb(255, 255, 220), u.Lit ? 0.16f : 0.07f);
                    }
                    for (var x = -2; x <= 2; x++) f.Put(u.X + x, u.Y, Rgb(120, 130, 150));
                    f.Put(u.X - 3 * u.D, u.Y - 1, Rgb(90, 100, 110));
                    f.Put(u.X - 4 * u.D, u.Y - 1, Rgb(90, 100, 110));
                    f.Put(u.X + u.D, u.Y + 1, Rgb(90, 100, 110));
                    f.Put(u.X + 2 * u.D, u.Y, Rgb(160, 210, 255));
                    var r = (tick >> 1) % 3;
                    for (var x = -3; x <= 3; x++) if ((x + 3 + r) % 3 != 0) f.Put(u.X + x, u.Y - 2, Rgb(200, 200, 220));
                    f.Put(u.X - 4 * u.D, u.Y - 2, (tick >> 4) % 2 == 0 ? Red : Rgb(80, 30, 30));
                    break;
                case UnitKind.Gunner:
                    if ((u.Fire >> 2) % 2 == 0)
                    {
                        f.Put(u.X - 0.5f, u.Y - 0.5f, Rgb(255, 40, 40));
                        f.Put(u.X + 0.5f, u.Y - 0.5f, Rgb(255, 40, 40));
                    }
                    break;
            }
        }
    }

    private void DrawApe(Canvas f, City n)
    {
        var a = n.Ape;
        if (n.Over && !n.Dawned)
        {
            // Down: slumped on its side, the saddle dark.
            Gorilla.Draw(f, Gorilla.Jump, a.Face > 0 ? a.X - 1 : a.X - 2, MathF.Min(a.Y + 4, City.Ground - 6), a.Face, 0, tick, false);
            return;
        }
        if (a.HurtT > 0 && (a.HurtT >> 2) % 2 == 1) return;
        string[] pose;
        if (a.State == ApeState.Climb) pose = (int)(a.ClimbF / 3) % 2 == 1 ? Gorilla.Climb : Gorilla.Hug;
        else if (a.State == ApeState.Air) pose = Gorilla.Jump;
        else if (a.PunchT is > 0 and < 10) pose = a.PunchAt.Y < a.Y || a.PunchAt.Y > a.Y + Ape.H ? Gorilla.Stand : Gorilla.Punch;
        else if (a.RoarT > 0) pose = Gorilla.Roar;
        else pose = (int)(a.WalkF / 3) % 2 == 1 ? Gorilla.Walk : Gorilla.Stand;
        Gorilla.Draw(f, pose, a.Face > 0 ? a.X - 1 : a.X - 2, a.Y, a.Face, a.Glow / City.MaxGlow, tick, a.RoarT > 0);
        if (a.PunchT is > 0 and < 9)
        {
            var (x, y) = a.PunchAt;
            f.Add(x, y, Rgb(255, 230, 170), 1);
            f.Add(x + 1, y, Rgb(255, 170, 80), 0.6f);
            f.Add(x - 1, y, Rgb(255, 170, 80), 0.6f);
            f.Add(x, y - 1, Rgb(255, 170, 80), 0.5f);
        }
    }

    private void DrawHud(Canvas f, City n)
    {
        var a = n.Ape;
        var low = a.Glow < 30 && tick % 30 < 15;
        for (var x = 0; x < 20; x++)
        {
            var on = x < a.Glow / 5;
            f.Put(x + 1, 1, on ? (low ? Red : Rgb(200, 205, 230)) : Rgb(30, 26, 34));
            f.Put(x + 1, 2, on ? (low ? Rgb(160, 40, 30) : Rgb(120, 125, 150)) : Rgb(20, 18, 24));
        }
        var score = n.Score.ToString();
        TinyFont.Draw(f, 63 - TinyFont.Width(score), 1, Rgb(230, 220, 200), score);

        if (clearAt >= 0 && n.Clearing) DrawTally(f, n);
        else if (banner > 0)
        {
            f.Dim(23, bottom == "" ? 31 : 38, 0.35f);
            TinyFont.DrawCentered(f, 32, 25, bannerColor, top);
            if (bottom != "") TinyFont.DrawCentered(f, 32, 32, White, bottom);
        }
    }

    private void DrawTally(Canvas f, City n)
    {
        var since = tick - clearAt;
        f.Dim(16, 46, 0.3f);
        TinyFont.DrawCentered(f, 32, 19, Amber, "FLATTENED");
        if (since > 30) TinyFont.DrawCentered(f, 32, 27, White, $"BLOCK {n.Block}");
        if (since > 70) TinyFont.DrawCentered(f, 32, 35, Cyan, $"DAWN +{n.NightLeft / City.TicksPerSecond * 20}");
    }
}
