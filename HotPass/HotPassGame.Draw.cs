using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Sounds;
using HotPass.Bits;

namespace HotPass;

public partial class HotPassGame
{
    // ---------- Palette (0..1 floats) ----------
    private readonly record struct C3(float R, float G, float B)
    {
        public static C3 operator *(C3 c, float k) => new(c.R * k, c.G * k, c.B * k);
        public static C3 Mix(C3 a, C3 b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
        public static C3 Of(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f);
    }

    private static readonly C3 P1C = new(0.24f, 0.9f, 0.8f), P2C = new(1f, 0.55f, 0.36f), Gold = new(1f, 0.8f, 0.3f);
    private static readonly C3 White = new(1, 1, 0.95f), Black = new(0, 0, 0), RedC = new(1, 0.2f, 0.1f), GreenC = new(0.3f, 0.95f, 0.3f);
    private static C3 SeatC(int id) => id == 1 ? P2C : P1C;

    private static C3 PartC(Part p, Prep s) => (p, s) switch
    {
        (_, Prep.Burnt) => new(0.13f, 0.08f, 0.06f),
        (Part.Tomato, Prep.Raw) => new(1, 0.12f, 0.08f),
        (Part.Tomato, _) => new(1, 0.34f, 0.2f),
        (Part.Greens, Prep.Raw) => new(0.2f, 0.72f, 0.15f),
        (Part.Greens, _) => new(0.5f, 1, 0.35f),
        (Part.Noodles, Prep.Raw) => new(0.85f, 0.7f, 0.3f),
        (Part.Noodles, _) => new(1, 0.95f, 0.7f),
        (Part.Meat, Prep.Raw) => new(0.95f, 0.38f, 0.45f),
        _ => new(0.62f, 0.32f, 0.12f),
    };

    // ---------- Frame buffer ----------
    private const int N = 64, OX = 11, OY = 6;
    private readonly float[] fr = new float[N * N], fg = new float[N * N], fb = new float[N * N];
    private bool flip;
    private int shakeX, shakeY;

    /// <summary>The last frame's mean brightness, 0..255, for the sim's power check.</summary>
    public float FrameMean { get; private set; }

    private void Set(int x, int y, C3 c)
    {
        if (flip) { x = N - 1 - x; y = N - 1 - y; }
        if ((uint)x >= N || (uint)y >= N) return;
        var i = y * N + x;
        fr[i] = c.R;
        fg[i] = c.G;
        fb[i] = c.B;
    }

    private void Add(int x, int y, C3 c, float a)
    {
        if (flip) { x = N - 1 - x; y = N - 1 - y; }
        if ((uint)x >= N || (uint)y >= N) return;
        var i = y * N + x;
        fr[i] += c.R * a;
        fg[i] += c.G * a;
        fb[i] += c.B * a;
    }

    private void Rect(int x, int y, int w, int h, C3 c)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++) Set(x + i, y + j, c);
    }

    private void Glow(float cx, float cy, float r, C3 c, float k)
    {
        int x0 = (int)(cx - r), x1 = (int)(cx + r + 1), y0 = (int)(cy - r), y1 = (int)(cy + r + 1);
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            float dx = x - cx, dy = y - cy, d = MathF.Sqrt(dx * dx + dy * dy);
            if (d < r) Add(x, y, c, (1 - d / r) * (1 - d / r) * k);
        }
    }

    // 3x5 font, rows as octal digits.
    private static readonly Dictionary<char, string> Font = new()
    {
        ['A'] = "25755", ['B'] = "65656", ['C'] = "34443", ['D'] = "65556", ['E'] = "74647", ['F'] = "74644", ['G'] = "34553", ['H'] = "55755",
        ['I'] = "72227", ['J'] = "11152", ['K'] = "55655", ['L'] = "44447", ['M'] = "57755", ['N'] = "65555", ['O'] = "25552", ['P'] = "65644",
        ['Q'] = "25563", ['R'] = "65655", ['S'] = "34216", ['T'] = "72222", ['U'] = "55557", ['V'] = "55552", ['W'] = "55775", ['X'] = "55255",
        ['Y'] = "55222", ['Z'] = "71247", ['0'] = "75557", ['1'] = "26227", ['2'] = "61247", ['3'] = "61216", ['4'] = "55711", ['5'] = "74616",
        ['6'] = "34757", ['7'] = "71222", ['8'] = "75757", ['9'] = "75716", ['+'] = "02720", ['-'] = "00700", ['!'] = "22202", ['<'] = "12421",
        ['>'] = "42124", [':'] = "02020", ['.'] = "00002", [' '] = "00000",
    };

    private static int TextW(string s, int scale = 1) => s.Length == 0 ? 0 : (s.Length * 4 - 1) * scale;

    private void Text(string s, int x, int y, C3 c, int scale = 1)
    {
        foreach (var ch in s)
        {
            var g = Font.TryGetValue(ch, out var v) ? v : Font[' '];
            for (var r = 0; r < 5; r++)
            {
                var bits = g[r] - '0';
                for (var b = 0; b < 3; b++)
                    if ((bits & (4 >> b)) != 0)
                        for (var sy = 0; sy < scale; sy++)
                        for (var sx = 0; sx < scale; sx++) Set(x + b * scale + sx, y + r * scale + sy, c);
            }
            x += 4 * scale;
        }
    }

    private void CText(string s, int y, C3 c, int left = 0, int width = N, int scale = 1) => Text(s, left + (width - TextW(s, scale)) / 2, y, c, scale);

    // ---------- Effects ----------
    private struct Particle
    {
        public float X, Y, Vx, Vy, Grav;
        public int Life, Max;
        public C3 C;
        public bool Smoke;
    }

    private sealed class Floater
    {
        public required string Text;
        public float X, Y;
        public int T;
        public C3 C;
        public int Seat;
    }

    private sealed class Flyer
    {
        public float X, Y, Tx, Ty;
        public int T, Delay;
    }

    private readonly List<Particle> parts = new();
    private readonly List<Floater> floaters = new();
    private readonly List<Flyer> flyers = new();
    private readonly List<(int Slot, int T, bool Good)> slotFlash = new();
    private readonly Dictionary<Sound, int> lastSound = new();
    private string bannerText = "";
    private int bannerT, celebrate, shake, pickSlide;
    private readonly int[] coinBump = new int[2];
    private Fireworks fireworks = null!;

    private static readonly Sound Sizzle = Sound.Noise(0.22, 9000, 6000, 0.05f, 0.02, 0.6).Named("sizzle");
    private static readonly Sound Crackle = Sound.Noise(0.12, 3000, 900, 0.12f, 0.002, 2).Named("crackle");
    private static readonly Sound Chop = Sound.Noise(0.03, 7000, 2500, 0.16f, 0.001, 3).With(Sound.Tone(Wave.Triangle, 520, 300, 0.03, 0.12f)).Named("chop");
    private static readonly Sound Ding = Sound.Tone(Wave.Triangle, 1568, 1568, 0.35, 0.16f, 0.002, 1.5).With(Sound.Tone(Wave.Sine, 3136, 3136, 0.25, 0.05f)).Named("ding");
    private static readonly Sound Spray = Sound.Noise(0.12, 6000, 5000, 0.1f, 0.01, 0.4).Named("spray");

    private void InitFx() => fireworks = new Fireworks(random: new Random(random.Next()));

    private void ResetFx()
    {
        parts.Clear();
        floaters.Clear();
        flyers.Clear();
        slotFlash.Clear();
        bannerT = 0;
    }

    private void Banner(string text, int ticks)
    {
        bannerText = text;
        bannerT = ticks;
    }

    private void Play(Sound sound, float gain, float pitch = 1)
    {
        if (lastSound.TryGetValue(sound, out var at) && tick - at < 5) return;
        lastSound[sound] = tick;
        if (pitch == 1) Sfx.PlayVaried(sound, gain);
        else Sfx.Play(sound, gain, pitch);
    }

    private (float X, float Y) TilePx(float tx, float ty) => (OX + tx * 4 + 1.5f, OY + ty * 4 + 1.5f);

    private void Burst(float x, float y, C3 c, int n, float speed, int life, float grav = 0, bool smoke = false)
    {
        for (var i = 0; i < n; i++)
        {
            var a = random.NextDouble() * Math.PI * 2;
            var s = speed * (0.3f + (float)random.NextDouble() * 0.7f);
            parts.Add(new Particle
            {
                X = x, Y = y, Vx = (float)Math.Cos(a) * s, Vy = (float)Math.Sin(a) * s, Grav = grav,
                Life = life / 2 + random.Next(life / 2 + 1), Max = life, C = c, Smoke = smoke,
            });
        }
    }

    private void StepFx()
    {
        for (var i = parts.Count - 1; i >= 0; i--)
        {
            var p = parts[i];
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vy += p.Grav;
            p.Vx *= 0.93f;
            p.Vy *= p.Smoke ? 0.97f : 0.93f;
            if (--p.Life <= 0) parts.RemoveAt(i);
            else parts[i] = p;
        }
        for (var i = floaters.Count - 1; i >= 0; i--)
        {
            var f = floaters[i];
            f.Y -= f.Seat == 1 ? -0.08f : 0.08f;
            if (--f.T <= 0) floaters.RemoveAt(i);
        }
        for (var i = flyers.Count - 1; i >= 0; i--)
        {
            var f = flyers[i];
            if (f.Delay > 0) { f.Delay--; continue; }
            f.T++;
            f.X += (f.Tx - f.X) * 0.12f;
            f.Y += (f.Ty - f.Y) * 0.12f;
            if (MathF.Abs(f.X - f.Tx) + MathF.Abs(f.Y - f.Ty) < 1.5f || f.T > 60) flyers.RemoveAt(i);
        }
        for (var i = slotFlash.Count - 1; i >= 0; i--)
        {
            var s = slotFlash[i];
            if (--s.T <= 0) slotFlash.RemoveAt(i);
            else slotFlash[i] = s;
        }
        if (bannerT > 0) bannerT--;
        if (shake > 0) shake--;
        if (pickSlide != 0) pickSlide -= Math.Sign(pickSlide) * 2;
        for (var i = 0; i < 2; i++) if (coinBump[i] > 0) coinBump[i]--;
        if (celebrate > 0)
        {
            celebrate--;
            if (celebrate % 24 == 0)
            {
                var shells = new[] { FireworkShell.Peony, FireworkShell.Chrysanthemum, FireworkShell.Ring };
                var cs = new[] { Color.FromArgb(255, 204, 76), Color.FromArgb(62, 224, 200), Color.FromArgb(255, 140, 92) };
                fireworks.Burst(shells[random.Next(shells.Length)], random.Next(16, 58), random.Next(10, 54), cs[random.Next(3)], cs[random.Next(3)], 0.3f);
            }
        }
        fireworks.Update();
    }

    private void OnEvent(KitchenEvent e)
    {
        var (x, y) = TilePx(e.X, e.Y);
        var human = e.Seat >= 0 && Human(e.Seat);
        switch (e.Kind)
        {
            case Ev.Pick: Play(Sfx.Click, 0.22f); break;
            case Ev.Place: Play(Sfx.Place, 0.25f); Burst(x, y, new C3(0.5f, 0.4f, 0.3f), 3, 0.5f, 8); break;
            case Ev.Plated:
                Play(Sfx.Pickup, 0.22f, 1.2f);
                Burst(x, y, PartC((Part)e.Value, Prep.Done), 6, 0.7f, 12);
                break;
            case Ev.Serve:
            {
                Play(Ding, 0.5f);
                Play(Sfx.Coin, 0.35f);
                Burst(x, y, Gold, 18, 1.4f, 22, 0.02f);
                Burst(x, y, White, 6, 0.9f, 10);
                var seat = Kitchen!.Versus ? e.Seat : 0;
                floaters.Add(new Floater { Text = "+" + e.Value, X = x - 6, Y = y + 4, T = 50, C = Gold, Seat = e.Seat });
                for (var s = 0; s < 2; s++)
                {
                    if (Kitchen.Versus && s != seat) continue;
                    var (tx, ty) = s == 0 ? (3f, 60f) : (60f, 3f);
                    for (var k = 0; k < 3; k++) flyers.Add(new Flyer { X = x, Y = y, Tx = tx, Ty = ty, Delay = k * 5 });
                    coinBump[s] = 30;
                }
                break;
            }
            case Ev.Chop:
                Play(Chop, 0.35f);
                Burst(x, y - 1, PartC((Part)e.Value, Prep.Raw), 2, 0.8f, 10, 0.05f);
                break;
            case Ev.Chopped:
                Play(Sfx.Pickup, 0.22f, 1.4f);
                Burst(x, y, White, 5, 0.8f, 10);
                break;
            case Ev.Cooked:
                Play(Ding, 0.25f, 1.25f);
                Burst(x, y - 1, White, 4, 0.5f, 10);
                break;
            case Ev.Burnt:
                Play(Sfx.Miss, 0.3f);
                Burst(x, y - 1, new C3(0.25f, 0.24f, 0.24f), 10, 0.5f, 30, -0.01f, true);
                break;
            case Ev.Ignite:
                Play(Sfx.SmallExplosion, 0.45f);
                Burst(x, y, new C3(1, 0.6f, 0.1f), 18, 1.4f, 20, -0.02f);
                shake = 14;
                Banner("FIRE!", 80);
                break;
            case Ev.Spread:
                Play(Sfx.Hit, 0.3f);
                Burst(x, y, new C3(1, 0.5f, 0.1f), 10, 1, 16, -0.02f);
                shake = Math.Max(shake, 6);
                break;
            case Ev.Out:
                Play(Sfx.Splash, 0.4f);
                Burst(x, y, new C3(0.5f, 0.55f, 0.6f), 16, 0.8f, 30, -0.015f, true);
                break;
            case Ev.Spray:
            {
                Play(Spray, 0.3f);
                var c = Kitchen!.Chefs[e.Seat];
                var (hx, hy) = TilePx(c.X - 0.5f, c.Y - 0.5f);
                for (var k = 0; k < 4; k++)
                    parts.Add(new Particle
                    {
                        X = hx + c.Fx * 2, Y = hy + c.Fy * 2, Vx = c.Fx * 0.9f + ((float)random.NextDouble() - 0.5f) * 0.5f,
                        Vy = c.Fy * 0.9f + ((float)random.NextDouble() - 0.5f) * 0.5f, Life = 8 + k, Max = 12, C = new C3(0.75f, 0.9f, 1),
                    });
                break;
            }
            case Ev.Bin: Play(Sfx.Scrape, 0.35f); Burst(x, y, new C3(0.3f, 0.3f, 0.3f), 6, 0.6f, 12); break;
            case Ev.OrderIn: if (Now == Phase.Shift) Play(Sfx.Card, 0.35f); break;
            case Ev.OrderMissed:
                Play(Sfx.Miss, 0.45f);
                slotFlash.Add(((int)Math.Min(3, e.Y), 24, false));
                if (!Kitchen!.Versus) floaters.Add(new Floater { Text = "-" + Kitchen.MissPenalty, X = 12, Y = 56, T = 45, C = RedC, Seat = 0 });
                break;
            case Ev.Throw: Play(Sfx.Whoosh, 0.3f); break;
            case Ev.Catch: Play(Sfx.Click, 0.4f, 1.3f); Burst(x - 1.5f, y - 1.5f, White, 4, 0.6f, 8); break;
            case Ev.Spill: Play(Sfx.Splash, 0.25f, 1.4f); Burst(x - 1.5f, y - 1.5f, new C3(0.6f, 0.5f, 0.4f), 8, 0.9f, 14, 0.04f); break;
            case Ev.Dash:
            {
                Play(Sfx.Dash, 0.2f);
                var (dx, dy) = TilePx(e.X - 0.5f, e.Y - 0.5f);
                Burst(dx, dy + 1, new C3(0.3f, 0.26f, 0.22f), 5, 0.4f, 10);
                break;
            }
            case Ev.Wrong: if (human) Play(Sfx.Error, 0.12f); break;
            case Ev.Done: slotFlash.Add(((int)Math.Min(3, e.Y), 20, true)); break;
        }
    }

    private void Ambience()
    {
        var k = Kitchen!;
        var grilling = k.Stations.Any(t => t.Ch == 'R' && t.Item != null && t.Fire <= 0);
        if (grilling && tick % 14 == 0) Play(Sizzle, 0.5f);
        if (k.Fires > 0)
        {
            if (tick % 9 == 0) Play(Crackle, 0.4f);
            if (tick % 80 == 0) Play(Sfx.Alarm, 0.25f);
        }
        if (k.Clock <= 10 * Kitchen.Tps && k.Clock % Kitchen.Tps == 0) Play(k.Clock / Kitchen.Tps % 2 == 0 ? Sfx.TickTock : Sfx.Tock, 0.35f);
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        Array.Clear(fr);
        Array.Clear(fg);
        Array.Clear(fb);
        flip = false;
        if (Now == Phase.Pick) DrawPick();
        else
        {
            DrawKitchen(Now == Phase.Count ? 0.45f + 0.55f * Math.Min(1, phaseTicks / (float)CountTicks) : Now == Phase.End ? 0.35f : 1);
            if (Now == Phase.Count) DrawCount();
            if (Now == Phase.End) DrawEnd();
        }
        double sum = 0;
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
        {
            var i = y * N + x;
            int r = (int)Math.Clamp(fr[i] * 255, 0, 255), g = (int)Math.Clamp(fg[i] * 255, 0, 255), b = (int)Math.Clamp(fb[i] * 255, 0, 255);
            sum += (r + g + b) / 3.0;
            display.SetPixel(x, y, Color.FromArgb(r, g, b));
        }
        FrameMean = (float)(sum / (N * N));
        fireworks.Draw(display);
    }

    private void DrawKitchen(float dim)
    {
        var k = Kitchen!;
        shakeX = shake > 0 ? (tick % 2 == 0 ? 1 : -1) * Math.Min(1, shake / 4 + 1) : 0;
        shakeY = shake > 3 ? (tick / 2 % 2 == 0 ? 1 : -1) : 0;
        foreach (var t in k.Tiles) DrawTile(t);
        foreach (var t in k.Stations) if (t.Fire > 0) DrawFire(t);
        foreach (var th in k.Throws) DrawThrow(th);
        foreach (var c in k.Chefs) DrawChef(c);
        foreach (var p in parts)
        {
            var a = Math.Min(1f, p.Life / (float)Math.Max(1, p.Max) * 2);
            Add((int)MathF.Round(p.X), (int)MathF.Round(p.Y), p.C, p.Smoke ? a * 0.6f : a);
        }
        if (dim < 1)
            for (var i = 0; i < N * N; i++) { fr[i] *= dim; fg[i] *= dim; fb[i] *= dim; }
        DrawRail();
        DrawHud();
        foreach (var f in flyers)
            if (f.Delay == 0) { Set((int)f.X, (int)f.Y, Gold); Add((int)f.X + 1, (int)f.Y, Gold, 0.4f); }
        foreach (var f in floaters)
        {
            flip = f.Seat == 1;
            var (fx, fy) = f.Seat == 1 ? (N - 1 - f.X - TextW(f.Text) + 1, N - 1 - f.Y - 4) : (f.X, f.Y);
            Text(f.Text, (int)fx, (int)fy, f.C * Math.Min(1, f.T / 15f));
            flip = false;
        }
        if (bannerT > 0 && Now == Phase.Shift)
        {
            var w = Math.Min(1, bannerT / 12f);
            var c = bannerText == "FIRE!" ? (tick / 6 % 2 == 0 ? new C3(1, 0.4f, 0.1f) : new C3(1, 0.85f, 0.3f)) : Gold;
            for (var s = 0; s < 2; s++)
            {
                flip = s == 1;
                Rect(OX, 39, 52, 7, Black);
                CText(bannerText, 40, (bannerText == "FIRE!" ? c : SeatC(s)) * w, OX, 52);
            }
            flip = false;
        }
    }

    private void DrawTile(Tile t)
    {
        int X = OX + t.X * 4 + shakeX, Y = OY + t.Y * 4 + shakeY;
        switch (t.Ch)
        {
            case ' ': return;
            case '.':
            {
                var v = ((t.X + t.Y) & 1) == 0 ? 0.038f : 0.05f;
                Rect(X, Y, 4, 4, new C3(v, v * 0.85f, v * 0.72f));
                Set(X, Y, new C3(v * 0.6f, v * 0.5f, v * 0.45f));
                return;
            }
            case '=':
                Rect(X, Y, 4, 4, new C3(0.1f, 0.115f, 0.14f));
                Rect(X, Y, 4, 1, new C3(0.24f, 0.27f, 0.31f));
                break;
            default:
                Rect(X, Y, 4, 4, new C3(0.115f, 0.075f, 0.048f));
                Rect(X, Y + 3, 4, 1, new C3(0.08f, 0.05f, 0.035f));
                break;
        }
        switch (t.Ch)
        {
            case 'T' or 'G' or 'N' or 'M':
            {
                var p = t.Ch switch { 'T' => Part.Tomato, 'G' => Part.Greens, 'N' => Part.Noodles, _ => Part.Meat };
                Rect(X, Y, 4, 4, new C3(0.12f, 0.075f, 0.045f));
                Set(X, Y, new C3(0.2f, 0.13f, 0.08f));
                Set(X + 3, Y + 3, new C3(0.06f, 0.04f, 0.02f));
                var c = PartC(p, Prep.Raw) * 0.8f;
                Set(X + 1, Y + 1, c);
                Set(X + 2, Y + 1, c * 0.8f);
                Set(X + 1, Y + 2, c * 0.9f);
                Set(X + 2, Y + 2, c);
                break;
            }
            case 'B':
                Rect(X, Y + 1, 4, 2, new C3(0.4f, 0.31f, 0.2f));
                Set(X + 3, Y + 1, new C3(0.3f, 0.23f, 0.15f));
                break;
            case 'S':
                Rect(X, Y + 1, 4, 1, new C3(0.5f, 0.5f, 0.56f));
                Rect(X, Y + 2, 4, 1, new C3(0.36f, 0.36f, 0.4f));
                break;
            case 'X':
                Rect(X, Y, 4, 4, new C3(0.1f, 0.1f, 0.11f));
                Rect(X + 1, Y + 1, 2, 2, Black);
                break;
            case 'H':
            {
                var p = 0.5f + 0.18f * MathF.Sin(tick * 0.08f);
                Rect(X, Y, 4, 4, new C3(1, 0.78f, 0.3f) * p);
                Set(X + 1, Y + 1, new C3(0.25f, 0.12f, 0));
                Set(X + 2, Y + 1, new C3(0.25f, 0.12f, 0));
                Rect(X + 1, Y + 2, 2, 1, new C3(0.45f, 0.28f, 0.05f));
                Glow(X + 1.5f, Y + 1.5f, 7, new C3(1, 0.7f, 0.25f), 0.09f);
                break;
            }
            case 'P':
                Rect(X, Y, 4, 4, new C3(0.25f, 0.26f, 0.3f));
                Rect(X + 1, Y + 1, 2, 2, new C3(0.06f, 0.13f, 0.22f));
                break;
            case 'R':
            {
                Rect(X, Y, 4, 4, new C3(0.1f, 0.08f, 0.08f));
                var hot = t.Item != null ? 0.5f + 0.15f * MathF.Sin(tick * 0.2f + t.Y) : 0.22f;
                Rect(X, Y + 1, 4, 1, new C3(hot, 0.14f * hot, 0.03f));
                Rect(X, Y + 3, 4, 1, new C3(hot * 0.8f, 0.1f * hot, 0.02f));
                if (t.Item != null) Glow(X + 1.5f, Y + 1.5f, 5, new C3(1, 0.4f, 0.1f), 0.12f);
                break;
            }
        }
        var it = t.Item;
        if (it == null) return;
        DrawItem(it, X, Y);
        if (it.Kind != ItemKind.Food || it.Prep == Prep.Burnt) return;
        var heat = t.Ch is 'P' or 'R';
        if (it.Prep == Prep.Raw && it.Progress > 0)
        {
            var w = (int)MathF.Round(Math.Min(1, it.Progress) * 4);
            Rect(X, Y, 4, 1, new C3(0.05f, 0.05f, 0.05f));
            Rect(X, Y, w, 1, GreenC);
        }
        else if (heat && it.Prep == Prep.Done)
        {
            var burnAt = t.Ch == 'P' ? Kitchen.PotBurn : Kitchen.GrillBurn;
            if (it.Progress > burnAt - 0.45f && tick / 6 % 2 == 0) Rect(X, Y, 4, 1, RedC);
            else if (it.Progress < 1.2f) Rect(X, Y, 4, 1, GreenC * 0.7f);
        }
        if (heat && t.Ch == 'P' && tick % 14 == 0)
            parts.Add(new Particle { X = X + 1 + random.Next(2), Y = Y, Vx = 0, Vy = -0.18f, Life = 18, Max = 18, C = new C3(0.22f, 0.22f, 0.25f), Smoke = true });
        if (heat && t.Ch == 'R' && tick % 9 == 0)
            parts.Add(new Particle { X = X + random.Next(4), Y = Y + 1, Vx = ((float)random.NextDouble() - 0.5f) * 0.2f, Vy = -0.25f, Life = 10, Max = 10, C = new C3(0.9f, 0.35f, 0.05f) });
    }

    private void DrawItem(Item it, int X, int Y)
    {
        switch (it.Kind)
        {
            case ItemKind.Plate:
                Rect(X, Y, 4, 4, new C3(0.42f, 0.42f, 0.47f));
                Set(X, Y, new C3(0.2f, 0.2f, 0.22f));
                Set(X + 3, Y, new C3(0.2f, 0.2f, 0.22f));
                Set(X, Y + 3, new C3(0.2f, 0.2f, 0.22f));
                Set(X + 3, Y + 3, new C3(0.2f, 0.2f, 0.22f));
                Rect(X + 1, Y + 1, 2, 2, new C3(0.72f, 0.72f, 0.78f));
                if (it.Parts.Count == 1) Comp(it.Parts[0], Prep.Done, X + 1, Y + 1);
                if (it.Parts.Count == 2)
                {
                    var a = PartC(it.Parts[0], Prep.Done);
                    var b = PartC(it.Parts[1], Prep.Done);
                    Set(X + 1, Y + 1, a);
                    Set(X + 2, Y + 2, a);
                    Set(X + 2, Y + 1, b);
                    Set(X + 1, Y + 2, b);
                    if (Kitchen?.Matching(it.Parts) >= 0 && tick / 10 % 3 == 0) Add(X + 1, Y, White, 0.5f);
                }
                break;
            case ItemKind.Extinguisher:
                Set(X + 1, Y, new C3(0.6f, 0.6f, 0.65f));
                Set(X + 2, Y, new C3(0.3f, 0.3f, 0.32f));
                Rect(X + 1, Y + 1, 2, 3, new C3(0.85f, 0.12f, 0.1f));
                Set(X + 2, Y + 1, new C3(1, 0.4f, 0.35f));
                break;
            default:
                Comp(it.Part, it.Prep, X + 1, Y + 1);
                break;
        }
    }

    /// <summary>A 2x2 ingredient: chopped parts are speckled, raw ones solid.</summary>
    private void Comp(Part p, Prep s, int x, int y, int size = 2)
    {
        var c = PartC(p, s);
        var speck = s == Prep.Done && p is Part.Tomato or Part.Greens;
        for (var j = 0; j < size; j++)
        for (var i = 0; i < size; i++)
            Set(x + i, y + j, speck && ((i + j) & 1) == 1 ? c * 0.5f : c);
    }

    private void DrawFire(Tile t)
    {
        int X = OX + t.X * 4 + shakeX, Y = OY + t.Y * 4 + shakeY;
        Glow(X + 1.5f, Y + 1, 9, new C3(1, 0.35f, 0.05f), 0.3f * t.Fire + 0.05f);
        for (var i = 0; i < 4; i++)
        {
            var h = 2 + (int)((MathF.Sin(tick * 0.25f + i * 2.1f + t.X) + 1) * 1.6f) + random.Next(2);
            for (var k = 0; k < h; k++)
            {
                var c = k < 1 ? new C3(1, 0.95f, 0.5f) : k < 3 ? new C3(1, 0.6f, 0.1f) : new C3(0.9f, 0.2f, 0.03f);
                Set(X + i, Y + 3 - k, c * (0.5f + 0.5f * t.Fire));
            }
        }
        if (tick % 5 == 0) parts.Add(new Particle { X = X + random.Next(4), Y = Y - 2, Vx = ((float)random.NextDouble() - 0.5f) * 0.3f, Vy = -0.35f, Life = 12, Max = 12, C = new C3(1, 0.5f, 0.1f) });
    }

    private void DrawThrow(Throw th)
    {
        var (x, y) = TilePx(th.X - 0.5f, th.Y - 0.5f);
        var lift = MathF.Sin(Math.Min(1, th.Travel / Kitchen.ThrowRange) * MathF.PI) * 3;
        Set((int)x, (int)y + 1, new C3(0.02f, 0.02f, 0.02f));
        Comp(th.Item.Part, th.Item.Prep, (int)x - 1 + shakeX, (int)(y - lift) - 1 + shakeY);
    }

    private void DrawChef(Chef c)
    {
        var col = SeatC(c.Seat);
        int x = (int)MathF.Round(OX + c.X * 4 - 2) + shakeX, y = (int)MathF.Round(OY + c.Y * 4 - 2) + shakeY;
        var bob = c.Walked / 8 % 2;
        Rect(x - 1, y - 1, 4, 4, col * 0.5f);
        Rect(x, y - 1, 2, 4, col);
        Rect(x - 1, y, 4, 2, col);
        // The chef's hat, seen from above, nudging as they walk.
        Rect(x, y, 2, 2, White * 0.95f);
        if (bob == 1) Set(x + (c.Fx < 0 ? 1 : 0), y + (c.Fy < 0 ? 1 : 0), White * 0.7f);
        if (c.Dash > 0) Glow(x + 0.5f, y + 0.5f, 4, col, 0.25f);
        int hx = x + c.Fx * 3, hy = y + c.Fy * 3;
        if (c.Hold != null)
        {
            if (c.Hold.Kind == ItemKind.Plate) DrawItem(c.Hold, hx - 1, hy - 1);
            else if (c.Hold.Kind == ItemKind.Extinguisher) DrawItem(c.Hold, hx - 1, hy - 2);
            else Comp(c.Hold.Part, c.Hold.Prep, hx, hy);
        }
        else
        {
            Set(hx + (c.Fy != 0 ? 0 : 0), hy, col * 0.8f);
            Set(hx + (c.Fy != 0 ? 1 : 0), hy + (c.Fx != 0 ? 1 : 0), col * 0.8f);
        }
        if (c.Working && c.Hold == null && tick % 8 < 4) Set(hx + c.Fx, hy + c.Fy, White);
    }

    private void DrawRail()
    {
        var k = Kitchen!;
        for (var i = 0; i < 4; i++)
        {
            var y0 = OY + i * 13;
            Rect(0, y0, 10, 12, new C3(0.03f, 0.025f, 0.02f));
            if (i >= k.Orders.Count) continue;
            var o = k.Orders[i];
            var slide = (int)(Math.Max(0, 1 - o.Age / 18f) * -14);
            var y = y0 + slide;
            var f = (float)o.Left / o.Total;
            var urgent = f < 0.2f && tick / 8 % 2 == 0;
            Rect(0, y, 10, 12, urgent ? new C3(0.32f, 0.06f, 0.04f) : new C3(0.12f, 0.095f, 0.06f));
            Rect(0, y, 10, 1, new C3(0.36f, 0.29f, 0.17f));
            CompBig(o.Recipe.A, 1, y + 3);
            CompBig(o.Recipe.B, 5, y + 3);
            var w = Math.Max(1, (int)MathF.Round(f * 8));
            Rect(1, y + 9, 8, 1, new C3(0.05f, 0.05f, 0.05f));
            Rect(1, y + 9, w, 1, f > 0.5f ? GreenC : f > 0.25f ? new C3(1, 0.8f, 0.2f) : RedC);
        }
        foreach (var (slot, t, good) in slotFlash)
        {
            var y0 = OY + slot * 13;
            for (var j = 0; j < 12; j++)
            for (var i = 0; i < 10; i++) Add(i, y0 + j, good ? GreenC : RedC, t / 24f * 0.6f);
        }
        // The rail's edge.
        for (var y = OY; y < OY + 52; y++) Set(10, y, new C3(0.07f, 0.06f, 0.05f));
    }

    private void CompBig(Part p, int x, int y)
    {
        var c = PartC(p, Prep.Done);
        var speck = p is Part.Tomato or Part.Greens;
        for (var j = 0; j < 4; j++)
        for (var i = 0; i < 4; i++)
        {
            if ((i == 0 || i == 3) && (j == 0 || j == 3)) continue;
            Set(x + i, y + j, speck && ((i + j) & 1) == 1 ? c * 0.55f : c);
        }
        // How it's prepared: a white tick for chopped, a blue dot for boiled, an orange one for grilled.
        var mark = p switch { Part.Noodles => new C3(0.3f, 0.55f, 1), Part.Meat => new C3(1, 0.45f, 0.1f), _ => new C3(0.6f, 0.6f, 0.6f) };
        Set(x + 1, y + 5, mark);
        Set(x + 2, y + 5, mark);
    }

    private void DrawHud()
    {
        var k = Kitchen!;
        for (var s = 0; s < 2; s++)
        {
            flip = s == 1;
            Rect(0, 58, N, 6, Black);
            var col = k.Versus ? SeatC(s) : Gold;
            var bump = coinBump[s] > 20 ? 1 : 0;
            Set(2, 60 - bump, Gold);
            Set(3, 59 - bump, Gold);
            Set(3, 61 - bump, Gold);
            Set(4, 60 - bump, Gold);
            Set(3, 60 - bump, new C3(0.5f, 0.3f, 0));
            Text((k.Versus ? k.Coins[s] : k.Coins[0]).ToString(), 7, 59, coinBump[s] > 0 ? C3.Mix(col, White, coinBump[s] / 30f) : col);
            if (k.Versus)
            {
                // The rival's coins, small and dim, so you know where you stand.
                Text(k.Coins[1 - s].ToString(), 24, 59, SeatC(1 - s) * 0.45f);
            }
            else
            {
                var stars = Plan.Stars(mode == HotPassMode.Coop);
                for (var i = 0; i < 3; i++) Set(24 + i * 2, 61, k.Coins[0] >= stars[i] ? Gold : new C3(0.15f, 0.12f, 0.06f));
            }
            var f = Math.Max(0, (float)k.Clock / Kitchen.ShiftTicks);
            Rect(33, 60, 20, 2, new C3(0.08f, 0.06f, 0.04f));
            Rect(33, 60, (int)MathF.Round(20 * f), 2, f < 0.1f && tick / 10 % 2 == 0 ? RedC : Gold * 0.75f);
            var secs = (k.Clock + Kitchen.Tps - 1) / Kitchen.Tps;
            Text(secs.ToString(), 63 - TextW(secs.ToString()), 59, secs <= 10 ? RedC : new C3(0.6f, 0.55f, 0.5f));
        }
        flip = false;
    }

    private void DrawCount()
    {
        var n = 3 - phaseTicks / 50;
        var label = n > 0 ? n.ToString() : "GO!";
        var pulse = 1 - (phaseTicks % 50) / 60f;
        for (var s = 0; s < 2; s++)
        {
            flip = s == 1;
            if (n > 0) CText(label, 36, SeatC(s) * pulse, OX, 52, 3);
            else CText(label, 40, Gold * pulse, OX, 52, 2);
            if (s == 0 || mode != HotPassMode.Solo) CText(Plan.Name, 54 - 3, SeatC(s) * 0.6f, OX, 52);
        }
        flip = false;
    }

    private void DrawEnd()
    {
        var k = Kitchen!;
        for (var s = 0; s < 2; s++)
        {
            if (s == 1 && mode == HotPassMode.Solo) continue;
            flip = s == 1;
            Rect(OX, 32, 52, 25, new C3(0.02f, 0.015f, 0.01f));
            if (k.Versus)
            {
                int me = k.Coins[s], them = k.Coins[1 - s];
                var t = me > them ? "YOU WIN" : me < them ? "YOU LOSE" : "DRAW";
                CText(t, 35, me >= them ? Gold : SeatC(s), OX, 52);
                CText(me.ToString(), 44, SeatC(s), OX, 26);
                CText(them.ToString(), 44, SeatC(1 - s) * 0.6f, OX + 26, 26);
            }
            else
            {
                CText("TIME!", 34, SeatC(s), OX, 52);
                var stars = Stars;
                for (var i = 0; i < 3; i++) Star(OX + 12 + i * 10, 41, i < stars && phaseTicks > 30 * (i + 1));
                CText(k.Coins[0].ToString(), 49, Gold, OX, 52);
            }
        }
        flip = false;
        if (mode == HotPassMode.Solo)
        {
            flip = true;
            CText(Kitchen!.Served + " SERVED", 30, P2C * 0.5f, OX, 52);
            flip = false;
        }
    }

    private void Star(int x, int y, bool on)
    {
        string[] s = { "0010000", "0010000", "1111111", "0111110", "0011100", "0110110", "0100010" };
        var c = on ? Gold : new C3(0.15f, 0.12f, 0.08f);
        for (var j = 0; j < 7; j++)
        for (var i = 0; i < 7; i++)
            if (s[j][i] == '1') Set(x + i, y + j, c);
        if (on) Glow(x + 3, y + 3, 6, Gold, 0.12f);
    }

    private void DrawPick()
    {
        var p = Layouts.Shifts[pick];
        // Title with a flicker of flame under it.
        CText("HOT PASS", 2, Gold);
        for (var i = 0; i < 30; i++)
        {
            var h = (int)((MathF.Sin(tick * 0.2f + i * 1.3f) + 1) * 1.2f + (i % 3 == 0 ? 1 : 0));
            for (var j = 0; j < h; j++) Add(17 + i, 9 - j, j == 0 ? new C3(1, 0.6f, 0.1f) : new C3(0.9f, 0.2f, 0.03f), 0.6f);
        }
        // The kitchen in miniature, 3 px a tile.
        var ox = 12 + pickSlide;
        const int oy = 11;
        for (var y = 0; y < p.Rows.Length; y++)
        for (var x = 0; x < p.Rows[y].Length; x++)
        {
            var ch = p.Rows[y][x];
            var c = ch switch
            {
                '.' => ((x + y) & 1) == 0 ? new C3(0.045f, 0.038f, 0.032f) : new C3(0.06f, 0.05f, 0.04f),
                ' ' => Black,
                '=' => new C3(0.25f, 0.28f, 0.32f),
                'H' => Gold * (0.6f + 0.2f * MathF.Sin(tick * 0.1f)),
                'T' => PartC(Part.Tomato, Prep.Raw) * 0.7f,
                'G' => PartC(Part.Greens, Prep.Raw) * 0.7f,
                'N' => PartC(Part.Noodles, Prep.Raw) * 0.7f,
                'M' => PartC(Part.Meat, Prep.Raw) * 0.7f,
                'B' => new C3(0.4f, 0.31f, 0.2f),
                'P' => new C3(0.25f, 0.3f, 0.4f),
                'R' => new C3(0.6f, 0.15f, 0.04f),
                'S' => new C3(0.5f, 0.5f, 0.56f),
                'E' => new C3(0.8f, 0.1f, 0.08f),
                'X' => new C3(0.08f, 0.08f, 0.09f),
                _ => new C3(0.16f, 0.11f, 0.07f),
            };
            for (var j = 0; j < 3; j++)
            for (var i = 0; i < 3; i++) Set(ox + x * 3 + i, oy + y * 3 + j, c);
        }
        // Two little cooks pacing in it.
        for (var s = 0; s < 2; s++)
        {
            var (sx, sy) = p.Starts[s];
            var wob = (int)(MathF.Sin(tick * 0.05f + s * 2) * 3);
            Set(ox + (sx + wob / 3) * 3 + 1, oy + sy * 3 + 1, SeatC(s));
        }
        if (Layouts.Shifts.Length > 1)
        {
            var a = tick / 15 % 2 == 0 ? Gold : Gold * 0.4f;
            Text("<", 2, 26, a);
            Text(">", 59, 26, a);
        }
        CText(p.Name, 51, White * 0.9f);
        var stars = p.Stars(mode == HotPassMode.Coop);
        var best = bestCoins[pick];
        for (var i = 0; i < 3; i++)
        {
            var on = best >= stars[i];
            var x = 25 + i * 5;
            Set(x + 1, 57, on ? Gold : new C3(0.15f, 0.12f, 0.08f));
            Rect(x, 58, 3, 1, on ? Gold : new C3(0.15f, 0.12f, 0.08f));
            Set(x, 59, on ? Gold : new C3(0.15f, 0.12f, 0.08f));
            Set(x + 2, 59, on ? Gold : new C3(0.15f, 0.12f, 0.08f));
        }
        if (best > 0) Text(best.ToString(), 42, 57, Gold * 0.6f);
        if (tick / 20 % 2 == 0) Set(32, 63, GreenC * 0.8f);
    }
}
