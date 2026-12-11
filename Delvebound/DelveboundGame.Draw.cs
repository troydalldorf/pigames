using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Sounds;
using Delvebound.Bits;

namespace Delvebound;

public partial class DelveboundGame
{
    // ---------- Palette ----------
    private static readonly Color P1 = Color.FromArgb(70, 235, 210), P2 = Color.FromArgb(255, 132, 84);
    private static readonly Color Gold = Color.FromArgb(255, 206, 84), Ember = Color.FromArgb(255, 150, 48);
    private static readonly Color HurtC = Color.FromArgb(255, 70, 60), HealC = Color.FromArgb(110, 255, 130);
    private static readonly Color CommonC = Color.FromArgb(210, 210, 200), RareC = Color.FromArgb(70, 150, 255), EpicC = Color.FromArgb(200, 100, 255);

    private static Color SeatColor(int id) => id == 1 ? P2 : P1;
    private static Color RarityColor(Rarity r) => r switch { Rarity.Epic => EpicC, Rarity.Rare => RareC, _ => CommonC };
    private static (float R, float G, float B) F(Color c, float k = 1) => (c.R / 255f * k, c.G / 255f * k, c.B / 255f * k);
    private static Color Dim(Color c, float k) => Color.FromArgb((int)Math.Clamp(c.R * k, 0, 255), (int)Math.Clamp(c.G * k, 0, 255), (int)Math.Clamp(c.B * k, 0, 255));
    private static Color Mix(Color a, Color b, float t) => MixC(a, b, Math.Clamp(t, 0, 1));
    private static Color MixC(Color a, Color b, float t) => Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    private static readonly (float, float, float)[][] HeroPal =
    {
        new[] { (0.55f, 1f, 0.92f), (0.16f, 0.62f, 0.58f), (0.12f, 0.55f, 0.52f), (0.06f, 0.3f, 0.3f) },
        new[] { (1f, 0.75f, 0.55f), (0.75f, 0.32f, 0.18f), (0.85f, 0.38f, 0.22f), (0.45f, 0.18f, 0.1f) },
    };

    // ---------- Buffers: albedo, light and glow for the 64×64 view; the world's baked layers ----------
    private const int N = 64;
    private readonly float[] alb = new float[N * N * 3], lit = new float[N * N * 3], emit = new float[N * N * 3];
    private static readonly float[] Vignette = MakeVignette();
    private float[] wAlb = Array.Empty<float>(), wLit = Array.Empty<float>();
    private byte[] wTorch = Array.Empty<byte>(), wWater = Array.Empty<byte>();
    private readonly List<(float X, float Y, float Phase)> caps = new();
    private int ww, wh, ox, oy;

    /// <summary>The last frame's mean brightness, 0..255, for the sim's power check.</summary>
    public float FrameMean { get; private set; }

    private static float[] MakeVignette()
    {
        var v = new float[N * N];
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
        {
            float dx = (x - 31.5f) / 32, dy = (y - 31.5f) / 32;
            v[y * N + x] = 1 - 0.3f * MathF.Pow(Math.Min(1, (dx * dx + dy * dy) / 2), 1.3f);
        }
        return v;
    }

    private static uint Hash(int x, int y)
    {
        var n = (uint)(x * 374761393 + y * 668265263);
        n = (n ^ (n >> 13)) * 1274126177;
        return n ^ (n >> 16);
    }

    private static float H(int x, int y) => Hash(x, y) / 4294967296f;

    /// <summary>Smooth value noise on a coarse grid.</summary>
    private static float VNoise(float x, float y)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        float a = H(ix, iy), b = H(ix + 1, iy), c = H(ix, iy + 1), d = H(ix + 1, iy + 1);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    // ---------- Baking the world ----------

    private bool IsWall(int tx, int ty) => Field!.Map.At(tx, ty) == Tile.Wall;

    private void BuildWorld()
    {
        var m = Field!.Map;
        ww = m.W * Map.T;
        wh = m.H * Map.T;
        wAlb = new float[ww * wh * 3];
        wLit = new float[ww * wh * 3];
        wTorch = new byte[ww * wh];
        wWater = new byte[ww * wh];
        caps.Clear();
        for (var y = 0; y < wh; y++)
        for (var x = 0; x < ww; x++)
        {
            var (r, g, b) = Material(m, x, y);
            var k = (y * ww + x) * 3;
            wAlb[k] = r;
            wAlb[k + 1] = g;
            wAlb[k + 2] = b;
            wLit[k] = 0.03f;
            wLit[k + 1] = 0.034f;
            wLit[k + 2] = 0.05f;
        }
        foreach (var (tx, ty) in m.Mushrooms)
        {
            caps.Add((tx * 4 + 1, ty * 4 + 2, H(tx, ty) * 6));
            caps.Add((tx * 4 + 3, ty * 4 + 3, H(ty, tx) * 6));
            Bake(tx * 4 + 2, ty * 4 + 2, 13, (0.22f, 0.8f, 0.75f), 0.5f, 0);
        }
        for (var i = 0; i < m.Torches.Count; i++)
        {
            var (tx, ty) = m.Torches[i];
            Bake(tx * 4 + 2, ty * 4 + 5, 28, (1f, 0.6f, 0.28f), 1.0f, (byte)(1 + i % 250));
        }
    }

    private (float, float, float) Material(Map m, int x, int y)
    {
        int tx = x >> 2, ty = y >> 2, lx = x & 3, ly = y & 3;
        var wall = IsWall(tx, ty);
        if (wall)
        {
            // A wall shows its face toward the viewer: the tile above floor, plus the lower half of the tile above that.
            var face = !IsWall(tx, ty + 1);
            var upper = !face && !IsWall(tx, ty + 2) && ly >= 2;
            if (face || upper)
            {
                var fr = face ? 2 + ly : ly - 2;
                return Brick(x, fr, face ? ty : ty + 1);
            }
            // Packed earth with roots: contour lines of a noise field make the tendrils.
            var n = VNoise(x * 0.33f, y * 0.33f);
            var root = MathF.Abs(n - 0.5f) < 0.035f;
            var c = root ? (0.17f, 0.11f, 0.065f) : (0.085f, 0.07f, 0.064f);
            if (!root && H(x, y) < 0.03f) c = (0.15f, 0.14f, 0.14f);
            var rim = !IsWall((x - 1) >> 2, ty) || !IsWall((x + 1) >> 2, ty) || !IsWall(tx, (y - 1) >> 2);
            if (rim && ((x & 3) == 0 && !IsWall(tx - 1, ty) || (x & 3) == 3 && !IsWall(tx + 1, ty) || ly == 0 && !IsWall(tx, ty - 1)))
                c = (0.21f, 0.17f, 0.14f);
            return c;
        }

        // Floor: flagstones in courses, bevelled, cracked, mossy in damp patches.
        var decor = m.DecorAt(tx, ty);
        var off = (int)(Hash(0, y >> 2) % 5);
        var sx = (x + off) / 5;
        var grout = (x + off) % 5 == 0 || ly == 0;
        var hs = H(sx, y >> 2);
        float r, g, b;
        if (grout)
        {
            r = 0.12f; g = 0.1f; b = 0.105f;
        }
        else
        {
            var tone = 0.76f + 0.42f * hs;
            r = 0.3f * tone; g = 0.27f * tone; b = 0.27f * tone;
            if (H(sx + 7, y >> 2) < 0.35f) r += 0.025f; else b += 0.02f;
            if (ly == 1) { r += 0.05f; g += 0.045f; b += 0.045f; }
            if (ly == 3) { r -= 0.04f; g -= 0.04f; b -= 0.04f; }
            var j = (H(x, y) - 0.5f) * 0.05f;
            r += j; g += j; b += j;
            if (hs < 0.13f && ((x + off) % 5 - ly) == 1) { r *= 0.55f; g *= 0.55f; b *= 0.55f; }
        }
        var moss = VNoise(x / 11f + 40, y / 11f) - 0.58f;
        if (moss > 0)
        {
            var t = Math.Min(0.75f, moss * (grout ? 5 : 3.2f));
            r += (0.13f - r) * t; g += (0.26f - g) * t; b += (0.09f - b) * t;
        }
        switch (decor)
        {
            case Decor.Puddle:
            {
                var edge = m.DecorAt(tx - 1, ty) != Decor.Puddle && lx == 0 || m.DecorAt(tx + 1, ty) != Decor.Puddle && lx == 3
                    || m.DecorAt(tx, ty - 1) != Decor.Puddle && ly == 0 || m.DecorAt(tx, ty + 1) != Decor.Puddle && ly == 3;
                if (!edge || H(x, y) < 0.4f)
                {
                    wWater[y * ww + x] = 1;
                    (r, g, b) = (0.035f, 0.06f, 0.1f);
                }
                break;
            }
            case Decor.Rubble:
            {
                var p = H(x * 3, y * 5);
                if (p < 0.2f) (r, g, b) = (0.36f, 0.33f, 0.31f);
                else if (p < 0.34f) (r, g, b) = (0.08f, 0.07f, 0.07f);
                break;
            }
            case Decor.Mushroom:
                if ((lx == 1 && ly is 3) || (lx == 3 && ly == 3 && y + 1 < wh)) (r, g, b) = (0.55f, 0.55f, 0.47f);
                break;
            default:
                // Now and then a bone or a scrap of root on the floor.
                var hb = H(tx * 13, ty * 7);
                if (hb < 0.03f && ly == 2 && lx > 0) (r, g, b) = (0.6f, 0.58f, 0.5f);
                break;
        }
        // Shade the floor where walls loom over it, the deepest right under a face.
        if (IsWall(tx, ty - 1) && ly < 2) { var k = ly == 0 ? 0.45f : 0.7f; r *= k; g *= k; b *= k; }
        if (IsWall(tx - 1, ty) && lx == 0) { r *= 0.72f; g *= 0.72f; b *= 0.72f; }
        if (IsWall(tx + 1, ty) && lx == 3) { r *= 0.8f; g *= 0.8f; b *= 0.8f; }
        return (Math.Max(0, r), Math.Max(0, g), Math.Max(0, b));
    }

    private static (float, float, float) Brick(int x, int fr, int ty)
    {
        // Rows of a wall face, top to bottom: cap, two courses of brick, mortar, brick, foot.
        var hr = H(x, ty * 31);
        var rootLen = hr < 0.16f ? 1 + (int)(H(x * 7, ty) * 4) : 0;
        if (rootLen > 0 && fr >= 1 && fr <= rootLen) return fr == rootLen ? (0.26f, 0.18f, 0.1f) : (0.15f, 0.1f, 0.06f);
        switch (fr)
        {
            case 0:
                return H(x, ty * 3) < 0.2f ? (0.22f, 0.32f, 0.14f) : (0.47f, 0.39f, 0.33f);
            case 3:
                return (0.15f, 0.11f, 0.09f);
            case 5:
                return (0.11f, 0.08f, 0.07f);
            default:
            {
                var course = fr == 4 ? 2 : 0;
                if ((x + course) % 4 == 0) return (0.15f, 0.11f, 0.09f);
                var id = (x + course) / 4 * 3 + (fr == 4 ? 1 : 0);
                var t = 0.78f + 0.45f * H(id, ty * 17);
                var top = fr == 1 ? 1.12f : 1;
                return (0.36f * t * top, 0.24f * t * top, 0.18f * t * top);
            }
        }
    }

    /// <summary>Bakes a fixed light into the world, with shadows from the walls.</summary>
    private void Bake(float lx, float ly, float rad, (float R, float G, float B) c, float k, byte id)
    {
        int x0 = (int)Math.Max(0, lx - rad), x1 = (int)Math.Min(ww - 1, lx + rad);
        int y0 = (int)Math.Max(0, ly - rad), y1 = (int)Math.Min(wh - 1, ly + rad);
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            float dx = x + 0.5f - lx, dy = y + 0.5f - ly, d = MathF.Sqrt(dx * dx + dy * dy);
            if (d >= rad || !Sees(lx, ly, x + 0.5f, y + 0.5f, false)) continue;
            var f = MathF.Pow(1 - d / rad, 1.5f) * k;
            var i = y * ww + x;
            wLit[i * 3] += c.R * f;
            wLit[i * 3 + 1] += c.G * f;
            wLit[i * 3 + 2] += c.B * f;
            if (id > 0 && f > 0.08f) wTorch[i] = id;
        }
    }

    /// <summary>True when light from (lx, ly) reaches (x, y): no wall between, except the tile it lands on.</summary>
    private bool Sees(float lx, float ly, float x, float y, bool gates)
    {
        var m = Field!.Map;
        int etx = (int)(x / 4), ety = (int)(y / 4);
        int stx = (int)(lx / 4), sty = (int)(ly / 4);
        float dx = x - lx, dy = y - ly;
        var n = (int)(MathF.Sqrt(dx * dx + dy * dy) / 1.5f) + 1;
        for (var i = 1; i < n; i++)
        {
            int tx = (int)((lx + dx * i / n) / 4), ty = (int)((ly + dy * i / n) / 4);
            if (tx == etx && ty == ety) return true;
            if (tx == stx && ty == sty) continue;
            var t = m.At(tx, ty);
            if (t == Tile.Wall || (gates && t == Tile.Gate)) return false;
        }
        return true;
    }

    // ---------- Effects ----------

    private enum PK : byte { Glow, Lit, Ember, Smoke, Mote }

    private sealed class Part
    {
        public float X, Y, Z, Vx, Vy, Vz, Drag = 0.94f, Grav;
        public int Life, Max;
        public (float R, float G, float B) C;
        public PK Kind;
    }

    private sealed class Ring2 { public float X, Y, R, Grow, W = 1; public int Life, Max; public (float R, float G, float B) C; }
    private sealed class Lamp { public float X, Y, R, I; public int Life, Max; public (float R, float G, float B) C; }
    private sealed class Bolt { public float X0, Y0, X1, Y1; public int Life; public (float R, float G, float B) C; public int Seed; }
    private sealed class Word { public string Text = ""; public float X, Y; public int Life, Max, Seat; public Color Color; }
    private sealed class Ghost { public float X, Y; public int Life, Seat; }

    private readonly List<Part> parts = new();
    private readonly List<Ring2> rings = new();
    private readonly List<Lamp> lamps = new();
    private readonly List<Bolt> bolts = new();
    private readonly List<Word> words = new();
    private readonly List<Ghost> ghosts = new();
    private readonly Dictionary<Sound, int> lastSound = new();
    private readonly Fireworks fireworks;
    private float flash;
    private (float R, float G, float B) flashC;
    private string bannerTitle = "", bannerSub = "";
    private Color bannerColor;
    private int bannerT, bannerMax;

    private float Rnd() => (float)random.NextDouble();

    private void Banner(string title, string sub, Color c, int ticks)
    {
        bannerTitle = title;
        bannerSub = sub;
        bannerColor = c;
        bannerT = bannerMax = ticks;
    }

    private void Play(Sound sound, float gain, float pitch = 1)
    {
        if (lastSound.TryGetValue(sound, out var at) && tick - at < 5) return;
        lastSound[sound] = tick;
        if (pitch == 1) Sfx.PlayVaried(sound, gain);
        else Sfx.Play(sound, gain, pitch);
    }

    private void Burst(float x, float y, Color c, int n, float speed, int life, PK kind = PK.Glow, float up = 0, float grav = 0)
    {
        for (var i = 0; i < n; i++)
        {
            var a = Rnd() * MathF.PI * 2;
            var v = speed * (0.3f + Rnd());
            parts.Add(new Part
            {
                X = x, Y = y, Vx = MathF.Cos(a) * v, Vy = MathF.Sin(a) * v * 0.8f, Vz = up * (0.5f + Rnd()), Grav = grav,
                C = F(c), Life = (int)(life * (0.5f + Rnd() * 0.5f)), Max = life, Kind = kind,
            });
        }
    }

    private void Ring(float x, float y, Color c, float r0, float grow, int life, float w = 1) =>
        rings.Add(new Ring2 { X = x, Y = y, R = r0, Grow = grow, Life = life, Max = life, C = F(c), W = w });

    private void Light(float x, float y, float r, Color c, float i, int life) =>
        lamps.Add(new Lamp { X = x, Y = y, R = r, I = i, Life = life, Max = life, C = F(c) });

    /// <summary>A floating word or number, turned to face the seat it's for.</summary>
    private void Float(string text, float x, float y, Color c, int seat, int life = 40) =>
        words.Add(new Word { Text = text, X = x, Y = y, Life = life, Max = life, Color = c, Seat = TwoSeats ? Math.Clamp(seat, 0, 1) : 0 });

    private void Celebrate()
    {
        var shells = new[] { FireworkShell.Peony, FireworkShell.Pistil, FireworkShell.Chrysanthemum, FireworkShell.Ring };
        Color[] cs = { P1, P2, Gold, EpicC, RareC };
        fireworks.Burst(shells[random.Next(shells.Length)], random.Next(10, 54), random.Next(12, 50), cs[random.Next(cs.Length)], cs[random.Next(cs.Length)], 0.35f);
    }

    private void StepFx()
    {
        fireworks.Update();
        if (flash > 0) flash = Math.Max(0, flash - 0.04f);
        if (bannerT > 0) bannerT--;
        for (var i = parts.Count - 1; i >= 0; i--)
        {
            var p = parts[i];
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vx *= p.Drag;
            p.Vy *= p.Drag;
            if (p.Grav != 0 || p.Z > 0 || p.Vz != 0)
            {
                p.Vz -= p.Grav;
                p.Z += p.Vz;
                if (p.Z < 0) { p.Z = 0; p.Vz = -p.Vz * 0.35f; p.Vx *= 0.6f; p.Vy *= 0.6f; }
            }
            if (p.Kind == PK.Ember) { p.Vy -= 0.004f; p.Vx += (Rnd() - 0.5f) * 0.02f; }
            if (--p.Life <= 0) parts.RemoveAt(i);
        }
        for (var i = rings.Count - 1; i >= 0; i--)
        {
            rings[i].R += rings[i].Grow;
            if (--rings[i].Life <= 0) rings.RemoveAt(i);
        }
        for (var i = lamps.Count - 1; i >= 0; i--)
            if (--lamps[i].Life <= 0) lamps.RemoveAt(i);
        for (var i = bolts.Count - 1; i >= 0; i--)
            if (--bolts[i].Life <= 0) bolts.RemoveAt(i);
        for (var i = ghosts.Count - 1; i >= 0; i--)
            if (--ghosts[i].Life <= 0) ghosts.RemoveAt(i);
        for (var i = words.Count - 1; i >= 0; i--)
        {
            words[i].Y -= 0.12f;
            if (--words[i].Life <= 0) words.RemoveAt(i);
        }
        if (parts.Count > 700) parts.RemoveRange(0, parts.Count - 700);
        if (Now == Phase.Camp) StepCampFx();
    }

    /// <summary>Torches shed embers, dust drifts through the light, the trail of motes leads on.</summary>
    private void Ambience()
    {
        var f = Field!;
        if (tick % 4 == 0)
            foreach (var (tx, ty) in f.Map.Torches)
            {
                float x = tx * 4 + 2, y = ty * 4 + 1;
                if (MathF.Abs(x - f.CamX) > 40 || MathF.Abs(y - f.CamY) > 40 || Rnd() > 0.35f) continue;
                parts.Add(new Part { X = x + (Rnd() - 0.5f) * 1.5f, Y = y, Vy = -0.08f - Rnd() * 0.08f, Life = 50, Max = 50, C = (1f, 0.55f, 0.18f), Kind = PK.Ember, Drag = 0.99f });
            }
        if (tick % 6 == 0)
            parts.Add(new Part { X = f.CamX + (Rnd() - 0.5f) * 64, Y = f.CamY + (Rnd() - 0.5f) * 64, Vx = (Rnd() - 0.3f) * 0.05f, Vy = (Rnd() - 0.5f) * 0.03f, Life = 220, Max = 220, C = (0.9f, 0.85f, 0.75f), Kind = PK.Mote, Drag = 1 });
        foreach (var c in f.Clouds)
            if (tick % 5 == 0 && c.Life > 30)
                parts.Add(new Part { X = c.X + (Rnd() - 0.5f) * c.R * 1.6f, Y = c.Y + (Rnd() - 0.5f) * c.R * 1.4f, Vy = -0.03f, Life = 60, Max = 60, C = (0.45f, 0.75f, 0.15f), Kind = PK.Glow, Drag = 0.98f });
        foreach (var h in f.Heroes)
        {
            if (h.Roll > 0 && tick % 2 == 0) ghosts.Add(new Ghost { X = h.X, Y = h.Y, Life = 10, Seat = h.Id });
            if (h.Charge > 8 && tick % 3 == 0)
            {
                var a = Rnd() * MathF.PI * 2;
                parts.Add(new Part { X = h.X + MathF.Cos(a) * 7, Y = h.Y - 2 + MathF.Sin(a) * 6, Vx = -MathF.Cos(a) * 0.35f, Vy = -MathF.Sin(a) * 0.3f, Life = 18, Max = 18, C = F(h.Charged ? Color.White : SeatColor(h.Id)), Kind = PK.Glow, Drag = 0.97f });
            }
            if (!h.Down && h.Hp < h.MaxHp * 0.25f && tick % 30 == 0) Play(Sfx.Beat, 0.25f, 0.8f);
        }
        if (f.Boss is { Phase: 2, Dead: false } bell && tick % 3 == 0)
            parts.Add(new Part { X = bell.X + (Rnd() - 0.5f) * 10, Y = bell.Y - bell.Lift - 2, Vy = -0.12f, Life = 40, Max = 40, C = (1f, 0.45f, 0.1f), Kind = PK.Ember, Drag = 0.99f });
    }

    // ---------- Events: effects and sound ----------

    private void OnEvent(Fx e)
    {
        var f = Field!;
        switch (e.Kind)
        {
            case FxKind.Swing:
                Play(Sfx.Swish, e.Value == 2 ? 0.4f : 0.28f, e.Value == 2 ? 0.8f : 1 + e.Value * 0.1f);
                break;
            case FxKind.Hit:
            {
                var big = e.Big;
                var c = e.Owner < 0 ? Color.FromArgb(200, 255, 140) : big ? Gold : Color.White;
                Burst(e.X, e.Y, c, big ? 10 : 5, big ? 0.6f : 0.4f, big ? 16 : 10);
                Burst(e.X, e.Y, Color.FromArgb(120, 40, 40), 2, 0.25f, 30, PK.Lit, 0.6f, 0.05f);
                var n = Math.Max(1, (int)MathF.Round(e.Value));
                Float(big ? $"{n}!" : $"{n}", e.X + (Rnd() - 0.5f) * 4, e.Y - 6, big ? Gold : e.Owner < 0 ? Color.FromArgb(170, 230, 120) : Color.FromArgb(235, 235, 235), Math.Max(0, e.Owner), big ? 50 : 32);
                Light(e.X, e.Y, big ? 9 : 6, c, big ? 0.9f : 0.5f, 6);
                if (big) { Ring(e.X, e.Y, Gold, 1, 0.6f, 10); Play(Sfx.Clang, 0.3f, 1.3f); }
                Play(Sfx.Hit, 0.26f, 0.9f + Rnd() * 0.3f);
                break;
            }
            case FxKind.Burn:
                Burst(e.X, e.Y - 2, Ember, 3, 0.2f, 18, PK.Ember);
                Float($"{Math.Max(1, (int)e.Value)}", e.X, e.Y - 6, Ember, Math.Max(0, e.Owner), 24);
                break;
            case FxKind.Kill:
            {
                var kind = (FoeKind)(int)e.Value;
                var c = kind switch { FoeKind.Husk => Color.FromArgb(110, 150, 70), FoeKind.Bone => Color.FromArgb(220, 215, 190), FoeKind.Spore => Color.FromArgb(200, 70, 190), FoeKind.Nest => Color.FromArgb(170, 60, 230), _ => Color.FromArgb(140, 100, 170) };
                Burst(e.X, e.Y, c, kind == FoeKind.Gnawer ? 8 : 16, 0.5f, 40, PK.Lit, 0.9f, 0.06f);
                Burst(e.X, e.Y, Color.FromArgb(255, 220, 140), 6, 0.25f, 50, PK.Ember);
                Light(e.X, e.Y, 12, Ember, 0.8f, 10);
                if (e.Big) { Ring(e.X, e.Y, Gold, 2, 0.8f, 16, 2); Shake(4); }
                Play(kind is FoeKind.Husk or FoeKind.Nest ? Sfx.Crash : Sfx.Pop, kind is FoeKind.Husk or FoeKind.Nest ? 0.35f : 0.28f);
                break;
            }
            case FxKind.Spark when !e.Big:
                // Experience: wisps of light that fly from the kill to each hero.
                foreach (var h in f.Heroes)
                    for (var k = 0; k < Math.Min(4, 1 + (int)e.Value / 12); k++)
                        parts.Add(new Part { X = e.X, Y = e.Y, Vx = (Rnd() - 0.5f) * 1.2f, Vy = (Rnd() - 0.5f) * 1.2f, Life = 40, Max = 40, C = (1f, 0.85f, 0.4f), Kind = PK.Glow, Drag = 0.9f, Z = -1 - h.Id });
                break;
            case FxKind.Spark:
                Play(Sfx.Coin, 0.16f, 1.2f + Rnd() * 0.3f);
                Burst(e.X, e.Y, Ember, 3, 0.3f, 10);
                break;
            case FxKind.Hurt:
                Burst(e.X, e.Y - 2, HurtC, e.Big ? 2 : 8, 0.4f, 16);
                Float($"-{Math.Max(1, (int)MathF.Round(e.Value))}", e.X, e.Y - 8, HurtC, e.Owner, 36);
                if (!e.Big) { Play(Sfx.Hurt, 0.35f); flash = Math.Max(flash, 0.18f); flashC = (0.9f, 0.05f, 0.03f); }
                break;
            case FxKind.Down:
                Burst(e.X, e.Y, SeatColor(e.Owner), 20, 0.5f, 40);
                Ring(e.X, e.Y, SeatColor(e.Owner), 1, 0.5f, 24, 2);
                Play(Sfx.Die, 0.5f);
                if (TwoSeats && f.Heroes.Any(h => !h.Down)) Float("HELP", e.X, e.Y - 9, SeatColor(e.Owner), 1 - e.Owner, 90);
                break;
            case FxKind.Revived:
                Ring(e.X, e.Y, SeatColor(e.Owner), 10, -0.4f, 22, 2);
                Burst(e.X, e.Y, Color.White, 14, 0.4f, 30);
                Light(e.X, e.Y, 20, SeatColor(e.Owner), 1.2f, 30);
                Float("UP", e.X, e.Y - 9, SeatColor(e.Owner), e.Owner, 60);
                Play(Sfx.Spawn, 0.5f);
                break;
            case FxKind.Lantern:
                Ring(e.X, e.Y, Gold, 2, 1.1f, 30, 2);
                Light(e.X, e.Y, 28, Gold, 0.9f, 40);
                Burst(e.X, e.Y, Gold, 24, 0.7f, 40);
                if (e.Owner == 0) Banner("LANTERN LIT", $"{(int)e.Value} LEFT", Gold, 150);
                Play(Sfx.Teleport, 0.5f);
                break;
            case FxKind.LevelUp:
            {
                var c = SeatColor(e.Owner);
                Ring(e.X, e.Y, Gold, 1, 0.9f, 26, 2);
                Ring(e.X, e.Y, c, 1, 0.6f, 30);
                Burst(e.X, e.Y, Gold, 26, 0.7f, 45, PK.Ember);
                Light(e.X, e.Y, 22, Gold, 0.9f, 36);
                for (var k = 0; k < 12; k++) parts.Add(new Part { X = e.X + (Rnd() - 0.5f) * 3, Y = e.Y, Vy = -0.4f - Rnd() * 0.5f, Life = 30, Max = 30, C = (1f, 0.9f, 0.5f), Kind = PK.Glow, Drag = 0.96f });
                Float($"LEVEL {(int)e.Value}", e.X, e.Y - 10, Gold, e.Owner, 110);
                Play(Sfx.LevelUp, 0.55f);
                break;
            }
            case FxKind.Loot:
            {
                var c = RarityColor((Rarity)(int)e.Value);
                Burst(e.X, e.Y, c, 8 + 6 * (int)e.Value, 0.4f, 24);
                if (e.Value >= 1) { Ring(e.X, e.Y, c, 1, 0.5f, 18); Play(Sfx.PowerUp, 0.35f, e.Value >= 2 ? 0.85f : 1.1f); }
                else Play(Sfx.Pickup, 0.25f);
                break;
            }
            case FxKind.Pickup:
            {
                var item = f.Heroes[e.Owner].Profile.Pack.LastOrDefault();
                var c = RarityColor((Rarity)(int)e.Value);
                if (item != null) Float(item.Name, e.X, e.Y - 9, c, e.Owner, 80);
                Ring(e.X, e.Y, c, 1, 0.5f, 14);
                Burst(e.X, e.Y, c, 10, 0.4f, 20);
                Play(Sfx.Coin, 0.4f);
                break;
            }
            case FxKind.Melt:
                Float($"+{(int)e.Value} SPARK", e.X, e.Y - 3, Ember, e.Owner, 70);
                break;
            case FxKind.Heal:
                Burst(e.X, e.Y, HealC, 12, 0.35f, 30);
                Ring(e.X, e.Y, HealC, 1, 0.45f, 18);
                Float($"+{(int)MathF.Round(e.Value)}", e.X, e.Y - 8, HealC, e.Owner, 40);
                Play(Sfx.PowerUp, 0.3f, 1.3f);
                break;
            case FxKind.Ammo:
                if (e.Value < 0) { Float("NO AMMO", e.X, e.Y - 8, Color.FromArgb(200, 200, 200), e.Owner, 40); Play(Sfx.Error, 0.25f); }
                else { Float($"+{(int)e.Value}", e.X, e.Y - 8, Color.White, e.Owner, 30); Play(Sfx.Pickup, 0.25f); }
                break;
            case FxKind.Shot:
            {
                var kind = (ShotKind)(int)e.Value;
                Light(e.X + e.X2 * 3, e.Y + e.Y2 * 3, 7, Color.White, 0.6f, 3);
                Play(kind == ShotKind.Quarrel ? Sfx.HeavyShot : Sfx.Shoot, kind == ShotKind.Quarrel ? 0.28f : 0.16f, kind == ShotKind.Stone ? 0.7f : 1.25f);
                break;
            }
            case FxKind.ShotHit:
                Burst(e.X, e.Y, e.Owner < 0 ? Color.FromArgb(220, 90, 255) : Color.FromArgb(255, 230, 170), 4, 0.35f, 10);
                if (e.Value > 0) Play(Sfx.Wall, 0.2f);
                break;
            case FxKind.Roll:
                Burst(e.X, e.Y + 2, Color.FromArgb(120, 110, 100), 5, 0.3f, 20, PK.Smoke);
                Play(Sfx.Dash, 0.25f);
                break;
            case FxKind.Relic:
            {
                var type = (ItemType)(int)e.Value;
                var c = SeatColor(e.Owner);
                switch (type)
                {
                    case ItemType.Mender:
                        Ring(e.X, e.Y, HealC, 1, 1.3f, 30, 2);
                        Light(e.X, e.Y, 26, HealC, 0.8f, 36);
                        Play(Sfx.LevelUp, 0.4f, 1.3f);
                        break;
                    case ItemType.Wisp:
                        Burst(e.X, e.Y, Color.FromArgb(150, 230, 255), 20, 0.6f, 30);
                        Play(Sfx.Teleport, 0.4f, 1.4f);
                        break;
                    case ItemType.Quake:
                        Ring(e.X, e.Y, Color.FromArgb(255, 200, 120), 2, 1.4f, 16, 3);
                        Ring(e.X, e.Y, c, 1, 0.9f, 22, 2);
                        Burst(e.X, e.Y, Color.FromArgb(120, 100, 80), 30, 0.9f, 50, PK.Lit, 1.2f, 0.06f);
                        Light(e.X, e.Y, 26, Ember, 0.9f, 14);
                        Play(Sfx.BigExplosion, 0.5f);
                        break;
                    default:
                        Ring(e.X, e.Y, Color.White, 1, 1.6f, 18, 2);
                        Ring(e.X, e.Y, c, 1, 1.1f, 24);
                        Light(e.X, e.Y, 34, Color.FromArgb(255, 240, 210), 0.9f, 50);
                        flash = 0.35f;
                        flashC = (1f, 0.95f, 0.8f);
                        Play(Sfx.Zap, 0.45f);
                        break;
                }
                break;
            }
            case FxKind.Spawn:
            {
                var kind = (FoeKind)(int)e.Value;
                if (kind == FoeKind.Bell)
                {
                    Banner("THE HOLLOW BELL", "", Color.FromArgb(255, 170, 70), 200);
                    Play(Sfx.Warning, 0.5f);
                }
                else if (Now == Phase.Delve) Play(Sfx.Spawn, 0.15f, 0.7f);
                break;
            }
            case FxKind.Seal:
                Play(Sfx.Clang, 0.45f, 0.7f);
                Shake(3);
                foreach (var (x, y) in f.Map.Rooms[(int)e.Value].Doors) Burst(x * 4 + 2, y * 4 + 2, Color.FromArgb(255, 120, 60), 3, 0.3f, 14);
                break;
            case FxKind.Unseal:
                foreach (var (x, y) in f.Map.Rooms[(int)e.Value].Doors) Burst(x * 4 + 2, y * 4 + 2, Gold, 4, 0.4f, 20);
                Play(Sfx.Clang, 0.35f, 1.2f);
                break;
            case FxKind.RoomClear:
                Ring(e.X, e.Y, Gold, 2, 1.6f, 30, 2);
                Banner("ROOM CLEAR", "", Gold, 90);
                Play(Sfx.BigClear, 0.45f);
                break;
            case FxKind.Enter:
                if ((RoomKind)(int)e.Value == RoomKind.Treasure) Banner("A HOARD", "", RareC, 90);
                else if ((RoomKind)(int)e.Value == RoomKind.Nest) Banner("BREAK THE NESTS", "", Color.FromArgb(190, 90, 255), 120);
                break;
            case FxKind.Chest:
                Burst(e.X, e.Y, Gold, 40, 0.8f, 50);
                Ring(e.X, e.Y, Gold, 1, 1.0f, 24, 2);
                Light(e.X, e.Y, 26, Gold, 0.9f, 50);
                Play(Sfx.Bonus, 0.5f);
                break;
            case FxKind.Break:
            {
                var c = (PropKind)(int)e.Value == PropKind.Barrel ? Color.FromArgb(140, 95, 50) : Color.FromArgb(150, 120, 70);
                Burst(e.X, e.Y, c, 12, 0.6f, 50, PK.Lit, 1.0f, 0.07f);
                Burst(e.X, e.Y, Color.FromArgb(90, 80, 70), 6, 0.2f, 40, PK.Smoke);
                Play(Sfx.Break, 0.35f);
                break;
            }
            case FxKind.Zap:
            case FxKind.Chain:
                bolts.Add(new Bolt { X0 = e.X, Y0 = e.Y, X1 = e.X2, Y1 = e.Y2, Life = 8, C = e.Kind == FxKind.Zap ? (0.8f, 1f, 0.7f) : (0.6f, 0.8f, 1f), Seed = random.Next() });
                Light(e.X2, e.Y2, 10, Color.FromArgb(200, 240, 255), 0.8f, 6);
                Play(Sfx.Zap, 0.18f, 1.5f);
                break;
            case FxKind.Telegraph:
                if (e.Big) Play(Sfx.Warning, 0.35f, 1.4f);
                break;
            case FxKind.Smash:
                Ring(e.X, e.Y, Color.FromArgb(160, 200, 90), 1, 0.9f, 12, 2);
                Burst(e.X, e.Y, Color.FromArgb(100, 90, 70), 12, 0.6f, 40, PK.Lit, 0.8f, 0.06f);
                Play(Sfx.Thud, 0.45f);
                break;
            case FxKind.Leap:
                Play(Sfx.Jump, 0.12f, 1.6f);
                break;
            case FxKind.Bolt:
                Light(e.X, e.Y, 8, Color.FromArgb(220, 90, 255), 0.6f, 6);
                Play(Sfx.EnemyShot, 0.2f, e.Value > 0 ? 0.6f : 1);
                break;
            case FxKind.Toll:
                Ring(e.X, e.Y + 3, Color.FromArgb(255, 200, 120), 6, 2.5f, 10, 2);
                Light(e.X, e.Y, 34, Ember, 0.8f, 20);
                Burst(e.X, e.Y + 4, Color.FromArgb(120, 100, 80), 20, 0.8f, 40, PK.Lit, 0.6f, 0.05f);
                for (var k = 0; k < 14; k++) parts.Add(new Part { X = f.CamX + (Rnd() - 0.5f) * 60, Y = f.CamY + (Rnd() - 0.5f) * 60, Z = 30 + Rnd() * 20, Grav = 0.06f, Life = 80, Max = 80, C = (0.5f, 0.45f, 0.4f), Kind = PK.Lit, Drag = 0.98f });
                Play(Sfx.Clang, 0.6f, 0.45f);
                Play(Sfx.Thud, 0.6f);
                break;
            case FxKind.Summon:
                Play(Sfx.Alarm, 0.25f, 0.6f);
                break;
            case FxKind.Rubble:
                if (e.Value > 0)
                {
                    Burst(e.X, e.Y, Color.FromArgb(130, 115, 95), 14, 0.6f, 40, PK.Lit, 1.0f, 0.07f);
                    Burst(e.X, e.Y, Color.FromArgb(80, 75, 70), 6, 0.3f, 50, PK.Smoke);
                    Play(Sfx.Crash, 0.3f);
                    Shake(2);
                }
                else Play(Sfx.Scrape, 0.4f);
                break;
            case FxKind.Crack:
                flash = 0.8f;
                flashC = (1f, 0.5f, 0.15f);
                Ring(e.X, e.Y, Ember, 4, 1.8f, 30, 3);
                Burst(e.X, e.Y, Ember, 50, 1.0f, 60, PK.Ember);
                Banner("THE BELL CRACKS", "", Ember, 160);
                Play(Sfx.BigExplosion, 0.55f);
                break;
            case FxKind.BossDown:
                flash = 1f;
                flashC = (1f, 0.85f, 0.5f);
                for (var k = 0; k < 4; k++) Ring(e.X, e.Y, k % 2 == 0 ? Gold : Ember, 2 + k * 3, 1.2f, 40, 2);
                Burst(e.X, e.Y, Gold, 80, 1.2f, 80, PK.Ember);
                Burst(e.X, e.Y, Color.FromArgb(160, 110, 60), 40, 1.0f, 70, PK.Lit, 1.5f, 0.06f);
                Light(e.X, e.Y, 40, Gold, 0.9f, 90);
                Play(Sfx.BigExplosion, 0.7f);
                Play(Sfx.Crash, 0.6f);
                break;
            case FxKind.Puff:
                Burst(e.X, e.Y, Color.FromArgb(140, 200, 60), 16, 0.5f, 50, PK.Glow);
                Play(Sfx.Whoosh, 0.25f, 0.7f);
                break;
            case FxKind.Blink:
                Ring(e.X, e.Y, SeatColor(e.Owner), e.Value > 0 ? 8 : 1, e.Value > 0 ? -0.5f : 0.6f, 14);
                Burst(e.X, e.Y, SeatColor(e.Owner), 10, 0.5f, 16);
                if (e.Value > 0) Play(Sfx.Teleport, 0.35f);
                break;
            case FxKind.Charged:
                Ring(e.X, e.Y, Color.White, 6, -0.4f, 10);
                Play(Sfx.Arcade.Arm, 0.35f);
                break;
            case FxKind.Spin:
                Ring(e.X, e.Y, Color.White, 2, 1.2f, 10, 2);
                Ring(e.X, e.Y, SeatColor(e.Owner), 2, 0.9f, 14);
                Light(e.X, e.Y, 20, Color.White, 1.0f, 8);
                Play(Sfx.Whoosh, 0.45f, 1.3f);
                break;
        }
    }

    private int shakeT;

    private void Shake(int t) => shakeT = Math.Max(shakeT, t);

    // ---------- Drawing the delve ----------

    public void Draw(IDisplay display)
    {
        switch (Now)
        {
            case Phase.Camp:
                DrawCamp(display);
                break;
            case Phase.Descend:
                if (Field == null) DrawCamp(display);
                else DrawDelve(display);
                Iris(display, phaseTicks < DescendTicks / 2 ? 1 - phaseTicks / (DescendTicks / 2f) : (phaseTicks - DescendTicks / 2f) / (DescendTicks / 2f));
                break;
            case Phase.Results:
                DrawDelve(display, 0.25f);
                DrawResults(display);
                break;
            default:
                DrawDelve(display);
                break;
        }
    }

    private static void Iris(IDisplay d, float k)
    {
        var r = 46 * Math.Clamp(k, 0, 1);
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
            if ((x - 31.5f) * (x - 31.5f) + (y - 31.5f) * (y - 31.5f) > r * r)
                d.SetPixel(x, y, Color.Black);
    }

    private void DrawDelve(IDisplay display, float dim = 1)
    {
        var f = Field!;
        var sh = Math.Max(f.Shake, shakeT);
        if (shakeT > 0) shakeT--;
        var sx = sh > 0 ? (tick % 2 == 0 ? 1 : -1) * Math.Min(2, 1 + sh / 8) : 0;
        var sy = sh > 0 ? ((tick / 2) % 2 == 0 ? 1 : -1) * Math.Min(1, sh / 4) : 0;
        ox = (int)MathF.Round(f.CamX - 32) + sx;
        oy = (int)MathF.Round(f.CamY - 32) + sy;

        // Base layers from the baked world, with each torch's own flicker.
        Array.Clear(emit);
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
        {
            int wx = x + ox, wy = y + oy, i = (y * N + x) * 3;
            if (wx < 0 || wy < 0 || wx >= ww || wy >= wh)
            {
                alb[i] = alb[i + 1] = alb[i + 2] = 0;
                lit[i] = lit[i + 1] = lit[i + 2] = 0;
                continue;
            }
            var wi = wy * ww + wx;
            alb[i] = wAlb[wi * 3];
            alb[i + 1] = wAlb[wi * 3 + 1];
            alb[i + 2] = wAlb[wi * 3 + 2];
            var t = wTorch[wi];
            var fl = t == 0 ? 1 : 0.9f + 0.07f * MathF.Sin(tick * 0.21f + t * 1.7f) + 0.05f * MathF.Sin(tick * 0.57f + t * 3.1f);
            lit[i] = wLit[wi * 3] * fl;
            lit[i + 1] = wLit[wi * 3 + 1] * fl;
            lit[i + 2] = wLit[wi * 3 + 2] * fl;
        }

        DrawGates(f);
        DrawFloorFx(f);
        DrawActors(f);
        DrawShotsAndParts(f);
        HeroLights(f);
        foreach (var l in lamps) AddLight(l.X, l.Y, l.R, l.C, l.I * l.Life / l.Max);

        // Torch flames and mushroom caps glow on their own.
        foreach (var (tx, ty) in f.Map.Torches)
        {
            int x = tx * 4 + 2 - ox, y = ty * 4 + 1 - oy;
            if (x < -2 || y < -3 || x > 65 || y > 65) continue;
            var ph = tick * 0.35f + tx * 1.3f;
            PutA(alb, x, y + 2, (0.12f, 0.1f, 0.1f));
            PutA(alb, x, y + 1, (0.2f, 0.17f, 0.15f));
            Glow(x, y, (1f, 0.5f + 0.15f * MathF.Sin(ph), 0.12f), 1);
            Glow(x + (MathF.Sin(ph * 1.6f) > 0.3f ? 1 : 0), y - 1, (1f, 0.85f, 0.35f), 0.8f);
            if (MathF.Sin(ph * 0.7f) > 0) Glow(x, y - 2, (1f, 0.6f, 0.2f), 0.4f);
        }
        foreach (var (cx, cy, p) in caps)
        {
            int x = (int)cx - ox, y = (int)cy - oy;
            if (x < -1 || y < -1 || x > 64 || y > 64) continue;
            var k = 0.55f + 0.25f * MathF.Sin(tick * 0.04f + p);
            Glow(x, y, (0.2f, 0.9f, 0.85f), k);
            Glow(x - 1, y, (0.1f, 0.6f, 0.6f), k * 0.6f);
            Glow(x + 1, y, (0.1f, 0.6f, 0.6f), k * 0.6f);
        }

        // Compose: albedo times light, plus glow, through the vignette.
        float sum = 0;
        var fl2 = flash * flash;
        for (var p = 0; p < N * N; p++)
        {
            int i = p * 3, x = p % N, y = p / N;
            var wx = x + ox;
            var wy = y + oy;
            var water = wx >= 0 && wy >= 0 && wx < ww && wy < wh && wWater[wy * ww + wx] == 1;
            float r = alb[i] * lit[i], g = alb[i + 1] * lit[i + 1], b = alb[i + 2] * lit[i + 2];
            if (water)
            {
                // Puddles throw back the light above them, rippling.
                var s = 0.18f + 0.14f * MathF.Sin(wx * 0.9f + wy * 1.7f + tick * 0.08f);
                r += lit[i] * s * 0.45f; g += lit[i + 1] * s * 0.5f; b += lit[i + 2] * s * 0.6f;
            }
            var v = Vignette[p] * dim;
            r = (r + emit[i]) * v + flashC.R * fl2 * 0.16f;
            g = (g + emit[i + 1]) * v + flashC.G * fl2 * 0.16f;
            b = (b + emit[i + 2]) * v + flashC.B * fl2 * 0.16f;
            var R = (int)Math.Min(255, r * 255);
            var G = (int)Math.Min(255, g * 255);
            var B = (int)Math.Min(255, b * 255);
            sum += (R + G + B) / 3f;
            display.SetPixel(x, y, Color.FromArgb(R, G, B));
        }
        FrameMean = sum / (N * N);
        if (dim < 1) return;
        fireworks.Draw(display);
        DrawWords(display);
        DrawHud(display, f);
        DrawBanner(display);
    }

    // ---------- Low-level pixels ----------

    private void PutA(float[] buf, int x, int y, (float R, float G, float B) c)
    {
        if ((uint)x >= N || (uint)y >= N) return;
        var i = (y * N + x) * 3;
        buf[i] = c.R;
        buf[i + 1] = c.G;
        buf[i + 2] = c.B;
    }

    private void MulA(int x, int y, float k)
    {
        if ((uint)x >= N || (uint)y >= N) return;
        var i = (y * N + x) * 3;
        alb[i] *= k;
        alb[i + 1] *= k;
        alb[i + 2] *= k;
    }

    private void Glow(int x, int y, (float R, float G, float B) c, float k)
    {
        if ((uint)x >= N || (uint)y >= N) return;
        var i = (y * N + x) * 3;
        emit[i] += c.R * k;
        emit[i + 1] += c.G * k;
        emit[i + 2] += c.B * k;
    }

    private void GlowW(float wx, float wy, (float R, float G, float B) c, float k) => Glow((int)MathF.Round(wx) - ox, (int)MathF.Round(wy) - oy, c, k);

    private void AddLight(float wx, float wy, float rad, (float R, float G, float B) c, float k)
    {
        float sx = wx - ox, sy = wy - oy;
        int x0 = Math.Max(0, (int)(sx - rad)), x1 = Math.Min(N - 1, (int)(sx + rad));
        int y0 = Math.Max(0, (int)(sy - rad)), y1 = Math.Min(N - 1, (int)(sy + rad));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            float dx = x + 0.5f - sx, dy = y + 0.5f - sy, d2 = dx * dx + dy * dy;
            if (d2 >= rad * rad) continue;
            var t = 1 - MathF.Sqrt(d2) / rad;
            var a = t * t * k;
            var i = (y * N + x) * 3;
            lit[i] += c.R * a;
            lit[i + 1] += c.G * a;
            lit[i + 2] += c.B * a;
        }
    }

    /// <summary>Each hero carries a lantern; walls throw its shadows.</summary>
    private void HeroLights(Field f)
    {
        foreach (var h in f.Heroes)
        {
            var rad = h.Down ? 10f : 25f;
            var k = h.Down ? 0.3f : (f.Heroes.Length == 2 ? 0.72f : 0.9f);
            var tint = F(SeatColor(h.Id));
            (float, float, float) c = (0.85f + tint.R * 0.15f, 0.8f + tint.G * 0.12f, 0.7f + tint.B * 0.15f);
            float lx = h.X, ly = h.Y - 2, sx = lx - ox, sy = ly - oy;
            int x0 = Math.Max(0, (int)(sx - rad)), x1 = Math.Min(N - 1, (int)(sx + rad));
            int y0 = Math.Max(0, (int)(sy - rad)), y1 = Math.Min(N - 1, (int)(sy + rad));
            for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                float dx = x + 0.5f - sx, dy = y + 0.5f - sy, d2 = dx * dx + dy * dy;
                if (d2 >= rad * rad) continue;
                if (!Sees(lx, ly, x + ox + 0.5f, y + oy + 0.5f, true)) continue;
                var t = 1 - MathF.Sqrt(d2) / rad;
                var a = MathF.Pow(t, 1.6f) * k;
                var i = (y * N + x) * 3;
                lit[i] += c.Item1 * a;
                lit[i + 1] += c.Item2 * a;
                lit[i + 2] += c.Item3 * a;
            }
        }
        if (f.KinOn)
        {
            Hero a = f.Heroes[0], b = f.Heroes[1];
            for (var k = 1; k < 4; k++) AddLight(a.X + (b.X - a.X) * k / 4, a.Y + (b.Y - a.Y) * k / 4 - 2, 9, (0.7f, 1f, 0.8f), 0.18f);
        }
    }

    /// <summary>Draws a sprite into the albedo layer (and its glowing letters into the glow layer).</summary>
    private void Sprite(string[] rows, int x0, int y0, bool flipX, Func<char, (float R, float G, float B)?> pal, Func<char, (float R, float G, float B)?>? glow = null, float flash = 0, float rim = 0, (float R, float G, float B) rimC = default)
    {
        var w = rows[0].Length;
        for (var j = 0; j < rows.Length; j++)
        for (var i = 0; i < w; i++)
        {
            var ch = rows[j][flipX ? w - 1 - i : i];
            if (ch == '.') continue;
            int x = x0 + i, y = y0 + j;
            var g = glow?.Invoke(ch);
            if (g != null)
            {
                PutA(alb, x, y, (0.05f, 0.05f, 0.05f));
                Glow(x, y, g.Value, 1);
                continue;
            }
            var c = pal(ch);
            if (c == null) continue;
            var v = c.Value;
            if (flash > 0) v = (v.R + (1 - v.R) * flash, v.G + (1 - v.G) * flash, v.B + (1 - v.B) * flash);
            PutA(alb, x, y, v);
            if (flash > 0) Glow(x, y, (1, 1, 1), flash * 0.5f);
            if (rim > 0) Glow(x, y, rimC, rim);
        }
    }

    private void Shadow(float wx, float wy, int w, float k = 0.45f)
    {
        int cx = (int)MathF.Round(wx) - ox, cy = (int)MathF.Round(wy) - oy;
        for (var i = -w; i <= w; i++)
        {
            MulA(cx + i, cy, k);
            if (Math.Abs(i) < w) MulA(cx + i, cy + 1, 0.5f + k * 0.5f);
        }
    }

    // ---------- Scene pieces ----------

    private void DrawGates(Field f)
    {
        var m = f.Map;
        for (var ty = (oy >> 2) - 1; ty <= ((oy + N) >> 2) + 1; ty++)
        for (var tx = (ox >> 2) - 1; tx <= ((ox + N) >> 2) + 1; tx++)
        {
            if (m.At(tx, ty) != Tile.Gate) continue;
            for (var ly = -3; ly < 4; ly++)
            for (var lx = 0; lx < 4; lx++)
            {
                int x = tx * 4 + lx - ox, y = ty * 4 + ly - oy;
                var bar = lx % 2 == 0;
                if (ly < 0 && !bar) continue;
                PutA(alb, x, y, bar ? (0.42f, 0.42f, 0.48f) : (0.05f, 0.04f, 0.05f));
                if (ly == -3 || ly == 1) PutA(alb, x, y, (0.3f, 0.3f, 0.34f));
            }
            var rune = 0.35f + 0.25f * MathF.Sin(tick * 0.15f + tx + ty);
            Glow(tx * 4 + 1 - ox, ty * 4 + 2 - oy, (1f, 0.35f, 0.15f), rune);
            AddLight(tx * 4 + 2, ty * 4 + 2, 6, (1f, 0.35f, 0.15f), 0.25f);
        }
    }

    private void DrawFloorFx(Field f)
    {
        // Poison clouds stain the floor and glow faintly.
        foreach (var c in f.Clouds)
        {
            var k = Math.Min(1, c.Life / 40f) * Math.Min(1, (c.Max - c.Life) / 15f);
            int cx = (int)c.X - ox, cy = (int)c.Y - oy, R = (int)c.R + 1;
            for (var y = cy - R; y <= cy + R; y++)
            for (var x = cx - R; x <= cx + R; x++)
            {
                float d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (d > c.R) continue;
                var n = VNoise(x * 0.4f + tick * 0.02f, y * 0.4f - tick * 0.015f);
                var a = (1 - d / c.R) * (0.4f + n) * k;
                Glow(x, y, (0.16f, 0.32f, 0.05f), a * 0.55f);
            }
        }
        // Falling rubble: a shadow that darkens, ringed in red, then the rock.
        foreach (var r in f.Rocks)
        {
            var t = 1 - (float)r.T / r.Max;
            var rad = 2 + t * 3;
            int cx = (int)r.X - ox, cy = (int)r.Y - oy;
            for (var y = cy - 5; y <= cy + 5; y++)
            for (var x = cx - 5; x <= cx + 5; x++)
            {
                var d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy) * 1.4f);
                if (d < rad) MulA(x, y, 1 - 0.6f * t);
            }
            for (var a = 0; a < 16; a++)
                if ((a + tick / 3) % 2 == 0)
                    Glow(cx + (int)MathF.Round(MathF.Cos(a / 16f * 6.283f) * 5), cy + (int)MathF.Round(MathF.Sin(a / 16f * 6.283f) * 3.5f), (1f, 0.15f, 0.1f), 0.25f + 0.5f * t);
            if (r.T < 24)
            {
                var z = r.T * 1.5f;
                for (var j = -1; j <= 1; j++)
                for (var i = -1; i <= 1; i++)
                    if (Math.Abs(i) + Math.Abs(j) < 2)
                        PutA(alb, cx + i, cy + j - (int)z, (0.42f, 0.38f, 0.33f));
            }
        }
        // The bell's shockwaves.
        foreach (var g in f.Rings)
        {
            var steps = (int)(g.R * 7);
            for (var a = 0; a < steps; a++)
            {
                var t = a * MathF.PI * 2 / steps;
                float cx = MathF.Cos(t), cy = MathF.Sin(t);
                GlowW(g.X + cx * g.R, g.Y + cy * g.R * 0.8f, (1f, 0.75f, 0.35f), 0.9f);
                GlowW(g.X + cx * (g.R - 1.2f), g.Y + cy * (g.R - 1.2f) * 0.8f, (1f, 0.35f, 0.1f), 0.5f);
            }
            AddLight(g.X, g.Y, g.R + 6, (1f, 0.6f, 0.3f), 0.25f);
        }
        // Spawn portals open where foes are about to climb out.
        foreach (var e in f.Foes)
        {
            if (e.Spawn <= 0) continue;
            var t = e.Spawn / 50f;
            var rad = 2 + t * 6;
            for (var a = 0; a < 12; a++)
            {
                var ang = a / 12f * 6.283f + tick * 0.12f;
                GlowW(e.X + MathF.Cos(ang) * rad, e.Y + MathF.Sin(ang) * rad * 0.6f, (0.6f, 0.2f, 1f), 0.6f);
            }
            GlowW(e.X, e.Y, (0.5f, 0.2f, 0.9f), 0.5f + 0.3f * MathF.Sin(tick * 0.4f));
            AddLight(e.X, e.Y, 8, (0.55f, 0.2f, 1f), 0.4f);
            if (tick % 3 == 0) parts.Add(new Part { X = e.X + (Rnd() - 0.5f) * rad * 2, Y = e.Y + (Rnd() - 0.5f) * rad, Vy = -0.15f, Life = 14, Max = 14, C = (0.6f, 0.3f, 1f), Kind = PK.Glow });
        }
        // The trail of motes on to the next room, when the way is open.
        var flow = f.Current == null ? f.Flow : null;
        if (flow != null && f.Heroes.Any(h => !h.Down))
        {
            var m = f.Map;
            int tx = (int)(f.CamX / 4), ty = (int)(f.CamY / 4);
            if (tx >= 0 && ty >= 0 && tx < m.W && ty < m.H && flow[ty * m.W + tx] != int.MaxValue)
                for (var s = 0; s < 26; s++)
                {
                    int bx = tx, by = ty, best = flow[ty * m.W + tx];
                    for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int nx = tx + dx, ny = ty + dy;
                        if (nx < 0 || ny < 0 || nx >= m.W || ny >= m.H) continue;
                        if (flow[ny * m.W + nx] < best) { best = flow[ny * m.W + nx]; bx = nx; by = ny; }
                    }
                    if (bx == tx && by == ty) break;
                    tx = bx;
                    ty = by;
                    if (s % 2 == 0 && s > 2)
                    {
                        var pulse = MathF.Max(0, MathF.Sin(tick * 0.12f - s * 0.45f));
                        GlowW(tx * 4 + 2, ty * 4 + 2 + MathF.Sin(tick * 0.05f + s) * 0.8f, (1f, 0.8f, 0.35f), 0.08f + 0.35f * pulse * pulse);
                    }
                }
        }
    }

    private readonly List<(float Y, int Kind, object O)> order = new();

    private void DrawActors(Field f)
    {
        order.Clear();
        foreach (var p in f.Map.Props) if (Near(p.X, p.Y)) order.Add((p.Y, 0, p));
        foreach (var d in f.Drops) if (Near(d.X, d.Y)) order.Add((d.Y - 0.5f, 1, d));
        foreach (var e in f.Foes) if (e.Spawn <= 0 && Near(e.X, e.Y, 14)) order.Add((e.Y, 2, e));
        foreach (var h in f.Heroes) order.Add((h.Y, 3, h));
        order.Sort((a, b) => a.Y.CompareTo(b.Y));
        foreach (var g in ghosts)
        {
            var c = F(SeatColor(g.Seat), 0.3f * g.Life / 10f);
            for (var j = -5; j <= 0; j++)
            for (var i = -1; i <= 1; i++)
                GlowW(g.X + i, g.Y + j, c, 1);
        }
        foreach (var (_, kind, o) in order)
        {
            switch (kind)
            {
                case 0: DrawProp((Prop)o); break;
                case 1: DrawDrop((Drop)o); break;
                case 2: DrawFoe(f, (Foe)o); break;
                default: DrawHero(f, (Hero)o); break;
            }
        }
        if (f.KinOn) DrawKin(f.Heroes[0], f.Heroes[1]);
    }

    private bool Near(float x, float y, float m = 8) => x > ox - m && x < ox + N + m && y > oy - m && y < oy + N + m;

    private void DrawProp(Prop p)
    {
        int x = (int)MathF.Round(p.X) - ox, y = (int)MathF.Round(p.Y) - oy;
        if (p.Broken && p.Kind != PropKind.Chest)
        {
            PutA(alb, x - 1, y + 1, (0.25f, 0.17f, 0.1f));
            PutA(alb, x + 1, y, (0.2f, 0.14f, 0.08f));
            return;
        }
        Shadow(p.X, p.Y + 2, 2);
        switch (p.Kind)
        {
            case PropKind.Barrel:
                Sprite(Art.Barrel, x - 2, y - 3, false, ch => ch switch { 'b' => (0.22f, 0.2f, 0.2f), 'W' => (0.55f, 0.36f, 0.18f), _ => (0.4f, 0.25f, 0.12f) });
                break;
            case PropKind.Crate:
                Sprite(Art.Crate, x - 2, y - 2, false, ch => ch == 'K' ? (0.3f, 0.2f, 0.1f) : (0.52f, 0.38f, 0.2f));
                break;
            default:
                Sprite(p.Broken ? Art.ChestOpen : Art.Chest, x - 2, y - 2, false, ch => ch switch { 'y' => (0.75f, 0.58f, 0.2f), 'w' => (0.42f, 0.26f, 0.12f), _ => null },
                    ch => ch == 'Y' ? (1f, 0.8f, 0.3f) : null);
                if (!p.Broken)
                {
                    AddLight(p.X, p.Y, 8, (1f, 0.8f, 0.4f), 0.3f + 0.15f * MathF.Sin(tick * 0.1f));
                    if (tick % 12 == 0) parts.Add(new Part { X = p.X + (Rnd() - 0.5f) * 5, Y = p.Y - 1, Vy = -0.1f, Life = 30, Max = 30, C = (1f, 0.85f, 0.4f), Kind = PK.Glow });
                }
                break;
        }
    }

    private void DrawDrop(Drop d)
    {
        float wx = d.X, wy = d.Y - d.Z;
        int x = (int)MathF.Round(wx) - ox, y = (int)MathF.Round(wy) - oy;
        var bob = MathF.Sin(d.Age * 0.12f);
        switch (d.Kind)
        {
            case DropKind.Item:
            {
                var c = F(RarityColor(d.Item!.Rarity));
                var seat = F(SeatColor(d.Seat));
                var tall = d.Item.Rarity switch { Rarity.Epic => 20, Rarity.Rare => 13, _ => 7 };
                var pulse = 0.75f + 0.25f * MathF.Sin(d.Age * 0.15f);
                // A beam of light rises from it in its rarity's colour.
                for (var j = 1; j < tall; j++)
                {
                    var k = MathF.Pow(1 - j / (float)tall, 1.4f) * 0.6f * pulse;
                    Glow(x, y - 2 - j, c, k);
                    if (d.Item.Rarity != Rarity.Common) { Glow(x - 1, y - 2 - j, c, k * 0.25f); Glow(x + 1, y - 2 - j, c, k * 0.25f); }
                }
                // Whose it is: a ring at its foot in the owner's colour.
                for (var a = 0; a < 10; a++)
                {
                    var t = a / 10f * 6.283f + d.Age * 0.05f;
                    Glow(x + (int)MathF.Round(MathF.Cos(t) * 3), y + 1 + (int)MathF.Round(MathF.Sin(t) * 1.5f), seat, 0.35f);
                }
                var yy = y - 1 - (int)MathF.Round(bob);
                Glow(x, yy - 1, c, 0.9f);
                Glow(x - 1, yy, c, 0.9f);
                Glow(x + 1, yy, c, 0.9f);
                Glow(x, yy + 1, c, 0.9f);
                Glow(x, yy, (1, 1, 1), 0.9f);
                AddLight(d.X, d.Y - 2, 9, c, 0.45f);
                break;
            }
            case DropKind.Spark:
            {
                var tw = 0.6f + 0.4f * MathF.Sin(d.Age * 0.4f + d.X);
                Glow(x, y - 1, (1f, 0.65f, 0.2f), tw);
                if (tw > 0.85f) { Glow(x - 1, y - 1, (1f, 0.5f, 0.1f), 0.3f); Glow(x + 1, y - 1, (1f, 0.5f, 0.1f), 0.3f); }
                break;
            }
            case DropKind.Heal:
            {
                var k = 0.7f + 0.3f * MathF.Sin(d.Age * 0.2f);
                var hy = y - 2 - (int)MathF.Round(bob);
                Glow(x - 1, hy, (1f, 0.2f, 0.25f), k);
                Glow(x + 1, hy, (1f, 0.2f, 0.25f), k);
                Glow(x - 1, hy + 1, (1f, 0.2f, 0.25f), k);
                Glow(x, hy + 1, (1f, 0.4f, 0.4f), k);
                Glow(x + 1, hy + 1, (1f, 0.2f, 0.25f), k);
                Glow(x, hy + 2, (1f, 0.2f, 0.25f), k);
                break;
            }
            default:
                for (var j = 0; j < 3; j++)
                {
                    PutA(alb, x - 1 + j, y - 2 + (j == 1 ? -1 : 0), (0.85f, 0.85f, 0.8f));
                    Glow(x - 1 + j, y - 2 + (j == 1 ? -1 : 0), (0.4f, 0.4f, 0.35f), 0.4f);
                }
                break;
        }
    }

    private void DrawFoe(Field f, Foe e)
    {
        int x = (int)MathF.Round(e.X) - ox, y = (int)MathF.Round(e.Y) - oy;
        var flip = e.Fx < 0;
        var fl = e.Flash > 0 ? e.Flash / 6f : 0;
        var stunned = e.Stun > 0 && tick / 6 % 2 == 0;
        (float, float, float) rimC = e.Elite ? (1f, 0.55f + 0.2f * MathF.Sin(tick * 0.2f), 0.15f) : default;
        var rim = e.Elite ? 0.22f : 0;
        switch (e.Kind)
        {
            case FoeKind.Gnawer:
            {
                Shadow(e.X, e.Y + 2, 2);
                var leap = e.Leap > 0;
                var crouch = e.Wind > 0 ? 1 : 0;
                var eye = e.Wind > 0 ? (1f, 0.5f, 0.3f) : (1f, 0.12f, 0.08f);
                Sprite(leap ? Art.GnawerLeap : Art.Gnawer, x - (leap ? 3 : 2), y - 3 + crouch - (leap ? 2 : 0), flip,
                    ch => ch switch { 'P' => (0.25f, 0.18f, 0.3f), _ => stunned ? (0.5f, 0.55f, 0.9f) : (0.45f, 0.34f, 0.54f) },
                    ch => ch == 'E' ? eye : null, fl, rim, rimC);
                break;
            }
            case FoeKind.Husk:
            {
                Shadow(e.X, e.Y + 2, 3);
                var wind = e.Wind > 0;
                var heat = wind ? 1 - e.Wind / 34f : 0;
                Sprite(wind ? Art.HuskWind : Art.Husk, x - 3, y - 6 - (wind && e.Wind < 10 ? 1 : 0), flip,
                    ch => ch switch { 'M' => (0.42f, 0.56f, 0.26f), 'd' => (0.14f, 0.13f, 0.1f), _ => stunned ? (0.4f, 0.45f, 0.8f) : (0.28f, 0.36f, 0.22f) },
                    ch => ch == 'E' ? (1f, 0.85f - 0.6f * heat, 0.25f - 0.2f * heat) : null, fl, rim, rimC);
                if (wind)
                {
                    // The blow it's winding up: where it will land, in red.
                    for (var a = -4; a <= 4; a++)
                    {
                        var t = MathF.Atan2(e.Fy, e.Fx) + a * 0.3f;
                        GlowW(e.X + MathF.Cos(t) * 10, e.Y + MathF.Sin(t) * 10 * 0.8f, (1f, 0.15f, 0.08f), 0.15f + 0.5f * heat * heat);
                    }
                    AddLight(e.X, e.Y - 4, 6, (1f, 0.4f, 0.1f), 0.3f * heat);
                }
                break;
            }
            case FoeKind.Bone:
            {
                Shadow(e.X, e.Y + 2, 2);
                Sprite(Art.Bone, x - 2, y - 5, flip, _ => stunned ? (0.5f, 0.55f, 0.9f) : (0.78f, 0.76f, 0.66f), ch => ch == 'E' ? (1f, 0.25f, 0.5f) : null, fl, rim, rimC);
                var bx = x + (flip ? -3 : 3);
                for (var j = -2; j <= 1; j++) PutA(alb, bx, y - 3 + j, (0.45f, 0.28f, 0.12f));
                if (e.Wind > 0)
                {
                    var k = 1 - e.Wind / 28f;
                    for (var j = -2; j <= 1; j++) Glow(bx + (flip ? 1 : -1), y - 3 + j, (1f, 0.3f, 0.7f), 0.3f + 0.6f * k);
                    AddLight(e.X, e.Y - 3, 6, (1f, 0.3f, 0.7f), 0.4f * k);
                }
                break;
            }
            case FoeKind.Spore:
            {
                Shadow(e.X, e.Y + 2, 3);
                var swell = e.Cd < 40 ? 1 - e.Cd / 40f : 0;
                Sprite(Art.Spore, x - 3, y - 5, false,
                    ch => ch switch { 'M' => (0.85f, 0.75f, 0.6f), 's' => (0.7f, 0.68f, 0.55f), _ => (0.55f + 0.3f * swell, 0.2f + 0.3f * swell, 0.5f) },
                    ch => ch == 'E' ? (0.7f, 1f, 0.3f) : null, fl, rim, rimC);
                if (swell > 0) AddLight(e.X, e.Y - 4, 7, (0.6f, 1f, 0.3f), 0.4f * swell);
                break;
            }
            case FoeKind.Nest:
            {
                var pulse = 0.5f + 0.5f * MathF.Sin(tick * 0.1f + e.Anim);
                Sprite(Art.Nest, x - 4, y - 4, false,
                    ch => ch == 'D' ? (0.13f, 0.09f, 0.06f) : (0.26f, 0.18f, 0.11f),
                    ch => ch switch { 'o' => (0.45f * pulse + 0.1f, 0.12f, 0.6f * pulse + 0.15f), 'O' => (0.9f, 0.5f, 1f), _ => null }, fl);
                AddLight(e.X, e.Y - 1, 12, (0.6f, 0.2f, 1f), 0.35f + 0.25f * pulse);
                HpPips(e, x, y - 6);
                break;
            }
            case FoeKind.Bell:
                DrawBell(e, x, y);
                break;
        }
        if (e.Kind is not (FoeKind.Bell or FoeKind.Nest) && e.Hp < e.MaxHp && e.MaxHp > 20) HpPips(e, x, y - (e.Kind == FoeKind.Husk ? 9 : 7));
        if (e.Burn > 0 && tick % 4 == 0) parts.Add(new Part { X = e.X + (Rnd() - 0.5f) * 3, Y = e.Y - 3, Vy = -0.2f, Life = 14, Max = 14, C = (1f, 0.5f, 0.1f), Kind = PK.Ember });
        if (e.Stun > 0)
            for (var k = 0; k < 3; k++)
            {
                var t = tick * 0.15f + k * 2.1f;
                Glow(x + (int)MathF.Round(MathF.Cos(t) * 3), y - 7 + (int)MathF.Round(MathF.Sin(t)), (0.9f, 0.95f, 1f), 0.6f);
            }
    }

    private void HpPips(Foe e, int x, int y)
    {
        var n = (int)MathF.Ceiling(e.Hp / e.MaxHp * 5);
        for (var k = 0; k < 5; k++) Glow(x - 2 + k, y, k < n ? (e.Elite ? (1f, 0.6f, 0.1f) : (0.9f, 0.15f, 0.1f)) : (0.1f, 0.02f, 0.02f), k < n ? 0.5f : 0.4f);
    }

    private void DrawBell(Foe e, int x, int y)
    {
        var lift = e.Lift;
        Shadow(e.X, e.Y + 4, 6, 0.4f);
        var top = y - 9 - lift;
        var crack = e.Phase == 2;
        var fl = e.Flash > 0 ? e.Flash / 6f * 0.7f : 0;
        var heat = (BellAct)e.Act == BellAct.Toll ? Math.Min(1, e.ActT / 50f) : 0;
        for (var j = 0; j < Art.Bell.Length; j++)
        for (var i = 0; i < 15; i++)
        {
            var ch = Art.Bell[j][i];
            if (ch == '.') continue;
            int px = x - 7 + i, py = top + j;
            (float, float, float) c = ch switch
            {
                'b' => (0.32f, 0.2f, 0.09f),
                'r' => (0.82f, 0.62f, 0.3f),
                'k' => (0.04f, 0.025f, 0.02f),
                'E' => (0.1f, 0.05f, 0.03f),
                _ => i is 4 or 5 ? (0.9f, 0.7f, 0.38f) : i > 10 ? (0.42f, 0.28f, 0.12f) : (0.64f, 0.45f, 0.2f),
            };
            if (fl > 0) c = (c.Item1 + (1 - c.Item1) * fl, c.Item2 + (1 - c.Item2) * fl, c.Item3 + (1 - c.Item3) * fl);
            PutA(alb, px, py, c);
            if (ch == 'E') Glow(px, py, crack ? (1f, 0.35f, 0.05f) : (1f, 0.75f, 0.3f), 1);
            // In its second phase the bell is cracked, and fire shows through.
            if (crack && ch == 'B' && Math.Abs((i - 7) * 2 + (j % 3) - (j - 6)) < 1) Glow(px, py, (1f, 0.4f + 0.2f * MathF.Sin(tick * 0.3f), 0.05f), 0.9f);
            if (heat > 0 && ch is 'B' or 'r') Glow(px, py, (1f, 0.35f, 0.1f), heat * heat * 0.35f);
        }
        // The clapper swings in the mouth.
        var sw = (int)MathF.Round(MathF.Sin(tick * 0.12f) * 3);
        PutA(alb, x + sw, top + 12, (0.2f, 0.15f, 0.12f));
        PutA(alb, x + sw - 1, top + 12, (0.2f, 0.15f, 0.12f));
        PutA(alb, x + sw, top + 13, (0.3f, 0.22f, 0.15f));
        AddLight(e.X, e.Y - 6 - lift, 22, crack ? (1f, 0.4f, 0.12f) : (1f, 0.65f, 0.3f), 0.45f + heat * 0.6f);
        if (heat > 0 && (BellAct)e.Act == BellAct.Toll)
        {
            // Where the toll's wave will start: a red ring closing in.
            var rr = 14 - heat * 8;
            for (var a = 0; a < 24; a++)
                if ((a + tick / 2) % 3 != 0)
                    GlowW(e.X + MathF.Cos(a / 24f * 6.283f) * rr, e.Y + 3 + MathF.Sin(a / 24f * 6.283f) * rr * 0.8f, (1f, 0.15f, 0.1f), 0.3f + heat * 0.5f);
        }
    }

    private enum BellAct { Idle, Toll, Summon, Peal, Rubble }

    private void DrawHero(Field f, Hero h)
    {
        int x = (int)MathF.Round(h.X) - ox, y = (int)MathF.Round(h.Y) - oy;
        var pal = HeroPal[h.Id];
        var seatC = F(SeatColor(h.Id));
        if (h.Down)
        {
            Shadow(h.X, h.Y + 1, 3);
            for (var i = -2; i <= 2; i++) PutA(alb, x + i, y, (pal[2].Item1 * 0.5f, pal[2].Item2 * 0.5f, pal[2].Item3 * 0.5f));
            PutA(alb, x - 3, y, (0.6f, 0.5f, 0.4f));
            var p = f.Partner(h);
            var n = (int)(h.Revive / (float)Field.ReviveTicks * 16);
            for (var k = 0; k < 16; k++)
            {
                var a = k / 16f * 6.283f - 1.57f;
                var on = k < n;
                Glow(x + (int)MathF.Round(MathF.Cos(a) * 5), y - 1 + (int)MathF.Round(MathF.Sin(a) * 4), on ? F(SeatColor(p?.Id ?? 0)) : (0.3f, 0.3f, 0.3f), on ? 0.9f : 0.25f + 0.15f * MathF.Sin(tick * 0.2f));
            }
            return;
        }
        if (h.Hurt > 0 && tick / 3 % 2 == 0 && h.Hurt < Field.HurtTicks - 4) return;
        Shadow(h.X, h.Y + 1, 2);
        var phase = h.Moving ? (int)(h.Walk / 2.2f) % 4 : 0;
        var bob = phase % 2 == 1 ? 1 : 0;
        var rows = MathF.Abs(h.Fy) > MathF.Abs(h.Fx) * 1.2f ? (h.Fy < 0 ? Art.HeroUp : Art.HeroDown) : Art.HeroSide;
        var flip = rows == Art.HeroSide && h.Fx < 0;
        var fl = h.Hurt > Field.HurtTicks - 6 ? 0.8f : 0;
        (float, float, float)? Pal(char ch) => ch switch
        {
            'H' => pal[0], 'h' => pal[1], 'c' => pal[2], 'C' => pal[3],
            's' => (0.9f, 0.66f, 0.5f), 'e' => (0.08f, 0.07f, 0.07f), 'b' => (0.24f, 0.17f, 0.13f), _ => null,
        };
        var behind = h.Fy < -0.3f;
        if (behind) DrawWeapon(h, x, y - bob);
        Sprite(rows, x - 2, y - 6 - bob, flip, Pal, null, fl, 0.1f, seatC);
        Sprite(new[] { Art.Legs[phase] }, x - 2, y - 1, flip, Pal, null, fl);
        if (!behind) DrawWeapon(h, x, y - bob);
        if (h.Charge > 6)
        {
            var k = h.Charged ? 0.6f + 0.4f * MathF.Sin(tick * 0.5f) : h.Charge / (float)Field.ChargeTicks * 0.5f;
            for (var a = 0; a < 14; a++)
            {
                var t = a / 14f * 6.283f + tick * 0.1f;
                Glow(x + (int)MathF.Round(MathF.Cos(t) * 5), y - 3 + (int)MathF.Round(MathF.Sin(t) * 4), h.Charged ? (1f, 1f, 0.9f) : seatC, k * 0.6f);
            }
        }
        if (h.RelicCd == 0 && tick / 30 % 4 == 0) Glow(x, y - 8, seatC, 0.5f);
    }

    private void DrawWeapon(Hero h, int x, int y)
    {
        var type = h.Profile.Melee.Type;
        var len = type switch { ItemType.Dirks => 3, ItemType.Maul => 5, _ => 5 };
        var baseA = MathF.Atan2(h.Fy, h.Fx);
        float a;
        var swinging = h.Swing > 0;
        var sweep = h.Combo == 2 ? 1.7f : 1.15f;
        var dir = h.Combo == 1 ? -1 : 1;
        if (swinging)
        {
            var p = 1 - h.Swing / (float)h.SwingLen;
            p = 1 - (1 - p) * (1 - p);
            a = baseA + dir * (-sweep + 2 * sweep * p);
            // The smear: the arc the blade has swept, bright at its leading edge.
            for (var k = 0; k < 10; k++)
            {
                var q = p - k * 0.06f;
                if (q < 0) break;
                var t = baseA + dir * (-sweep + 2 * sweep * q);
                var fade = 1 - k / 10f;
                var c = k == 0 ? (1f, 1f, 0.95f) : F(Mix(Color.White, SeatColor(h.Id), k / 6f));
                for (var r = len - 1; r <= len + (h.Combo == 2 ? 2 : 1); r++)
                    GlowW(h.X + MathF.Cos(t) * r, h.Y - 2 + MathF.Sin(t) * r * 0.85f, c, fade * (h.Combo == 2 ? 0.85f : 0.6f));
            }
        }
        else a = baseA + 1.1f;
        (float, float, float) metal = (0.75f, 0.78f, 0.85f), wood = (0.42f, 0.27f, 0.14f);
        if (type == ItemType.Dirks)
        {
            for (var s = -1; s <= 1; s += 2)
            {
                var t = a + s * 0.35f;
                for (var r = 1; r <= len; r++) PutA(alb, x + (int)MathF.Round(MathF.Cos(t) * r), y - 2 + (int)MathF.Round(MathF.Sin(t) * r * 0.85f), r == 1 ? wood : metal);
            }
            return;
        }
        for (var r = 1; r <= len; r++)
        {
            var c = type switch { ItemType.Sword => r <= 1 ? wood : metal, _ => r <= len - 2 ? wood : metal };
            PutA(alb, x + (int)MathF.Round(MathF.Cos(a) * r), y - 2 + (int)MathF.Round(MathF.Sin(a) * r * 0.85f), c);
        }
        int hx = x + (int)MathF.Round(MathF.Cos(a) * len), hy = y - 2 + (int)MathF.Round(MathF.Sin(a) * len * 0.85f);
        if (type == ItemType.Axe) { PutA(alb, hx + (int)MathF.Round(-MathF.Sin(a)), hy + (int)MathF.Round(MathF.Cos(a)), metal); }
        if (type == ItemType.Maul) { PutA(alb, hx + 1, hy, metal); PutA(alb, hx, hy + 1, metal); PutA(alb, hx + 1, hy + 1, (0.5f, 0.52f, 0.58f)); }
        if (swinging) Glow(hx, hy, (1, 1, 1), 0.5f);
        if (h.Profile.Melee.Has(Perk.Burn) && tick % 6 == 0) parts.Add(new Part { X = hx + ox, Y = hy + oy, Vy = -0.15f, Life = 12, Max = 12, C = (1f, 0.5f, 0.1f), Kind = PK.Ember });
        if (h.Profile.Melee.Has(Perk.Chain) && tick % 9 == 0) Glow(hx, hy, (0.6f, 0.8f, 1f), 0.8f);
    }

    /// <summary>The Kinlight: a braid of both seats' colours between the heroes, sparks running along it.</summary>
    private void DrawKin(Hero a, Hero b)
    {
        float x0 = a.X, y0 = a.Y - 3, x1 = b.X, y1 = b.Y - 3;
        var len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        var n = (int)len;
        if (n < 6) return;
        float nx = -(y1 - y0) / len, ny = (x1 - x0) / len;
        for (var k = 3; k < n - 3; k++)
        {
            var t = k / (float)n;
            float px = x0 + (x1 - x0) * t, py = y0 + (y1 - y0) * t;
            var w = MathF.Sin(k * 0.55f - tick * 0.25f);
            var fade = 0.25f + 0.1f * MathF.Sin(tick * 0.1f);
            GlowW(px + nx * w * 0.8f, py + ny * w * 0.8f, F(P1), fade * (1 - t * 0.6f));
            GlowW(px - nx * w * 0.8f, py - ny * w * 0.8f, F(P2), fade * (0.4f + t * 0.6f));
            var spark = (k + tick / 2) % 14 == 0;
            if (spark) GlowW(px, py, (1f, 1f, 0.9f), 0.7f);
        }
    }

    private void DrawShotsAndParts(Field f)
    {
        foreach (var s in f.Shots)
        {
            (float, float, float) head, tail;
            switch (s.Kind)
            {
                case ShotKind.Bolt: head = (1f, 0.35f, 0.8f); tail = (0.6f, 0.1f, 0.5f); break;
                case ShotKind.Peal: head = (1f, 0.75f, 0.3f); tail = (0.8f, 0.3f, 0.05f); break;
                case ShotKind.Wisp: head = (0.7f, 0.95f, 1f); tail = (0.3f, 0.6f, 1f); break;
                case ShotKind.Stone: head = (0.8f, 0.78f, 0.72f); tail = (0.3f, 0.3f, 0.28f); break;
                default: head = (1f, 1f, 0.9f); tail = F(SeatColor(Math.Max(0, s.Owner))); break;
            }
            var sp = MathF.Max(0.1f, MathF.Sqrt(s.Vx * s.Vx + s.Vy * s.Vy));
            float ux = s.Vx / sp, uy = s.Vy / sp;
            GlowW(s.X, s.Y - 2, head, 1);
            var trail = s.Kind == ShotKind.Quarrel ? 5 : s.Kind is ShotKind.Bolt or ShotKind.Peal ? 2 : 3;
            for (var k = 1; k <= trail; k++) GlowW(s.X - ux * k, s.Y - 2 - uy * k, tail, 0.6f * (1 - k / (trail + 1f)));
            if (s.Kind is ShotKind.Bolt or ShotKind.Peal or ShotKind.Wisp) AddLight(s.X, s.Y - 2, 6, (head.Item1, head.Item2, head.Item3), 0.5f);
            if (s.Burn && tick % 3 == 0) parts.Add(new Part { X = s.X, Y = s.Y - 2, Vy = -0.1f, Life = 10, Max = 10, C = (1f, 0.5f, 0.1f), Kind = PK.Ember });
        }
        foreach (var w in f.Wisps)
        {
            var k = Math.Min(1, w.Life / 60f);
            GlowW(w.X, w.Y - 4, (0.7f, 0.95f, 1f), k);
            GlowW(w.X - 1, w.Y - 4, (0.3f, 0.6f, 1f), 0.4f * k);
            GlowW(w.X + 1, w.Y - 4, (0.3f, 0.6f, 1f), 0.4f * k);
            AddLight(w.X, w.Y - 4, 8, (0.5f, 0.8f, 1f), 0.4f * k);
        }
        foreach (var b in bolts)
        {
            var rr = new Random(b.Seed + b.Life / 3);
            float x = b.X0, y = b.Y0 - 3;
            for (var k = 1; k <= 6; k++)
            {
                var t = k / 6f;
                float nx = b.X0 + (b.X1 - b.X0) * t + (k < 6 ? (float)(rr.NextDouble() - 0.5) * 4 : 0);
                float ny = b.Y0 - 3 + (b.Y1 - b.Y0) * t + (k < 6 ? (float)(rr.NextDouble() - 0.5) * 4 : 0);
                var steps = (int)MathF.Max(MathF.Abs(nx - x), MathF.Abs(ny - y)) + 1;
                for (var s = 0; s <= steps; s++) GlowW(x + (nx - x) * s / steps, y + (ny - y) * s / steps, b.C, b.Life / 8f);
                x = nx;
                y = ny;
            }
        }
        foreach (var g in rings)
        {
            var k = (float)g.Life / g.Max;
            if (g.R <= 0) continue;
            var steps = Math.Max(12, (int)(g.R * 6));
            for (var a = 0; a < steps; a++)
            {
                var t = a * MathF.PI * 2 / steps;
                for (var w = 0; w < g.W; w++)
                    GlowW(g.X + MathF.Cos(t) * (g.R - w), g.Y - 2 + MathF.Sin(t) * (g.R - w) * 0.8f, g.C, k * (w == 0 ? 0.8f : 0.4f));
            }
        }
        foreach (var p in parts)
        {
            var k = Math.Min(1, (float)p.Life / p.Max * 1.5f);
            if (p.Z < 0)
            {
                // Experience wisps home in on their hero.
                var h = f.Heroes[Math.Min(f.Heroes.Length - 1, (int)(-p.Z) - 1)];
                float dx = h.X - p.X, dy = h.Y - 3 - p.Y, d = MathF.Max(0.5f, MathF.Sqrt(dx * dx + dy * dy));
                var pull = (1 - (float)p.Life / p.Max) * 0.5f;
                p.Vx += dx / d * pull;
                p.Vy += dy / d * pull;
                if (d < 2) p.Life = 0;
                GlowW(p.X, p.Y, p.C, 0.8f);
                continue;
            }
            int x = (int)MathF.Round(p.X) - ox, y = (int)MathF.Round(p.Y - p.Z) - oy;
            switch (p.Kind)
            {
                case PK.Glow:
                case PK.Ember:
                    Glow(x, y, p.C, k * (p.Kind == PK.Ember ? (0.6f + 0.4f * MathF.Sin(p.Life * 0.7f)) : 1));
                    break;
                case PK.Lit:
                    PutA(alb, x, y, p.C);
                    break;
                case PK.Smoke:
                    if ((uint)x < N && (uint)y < N)
                    {
                        var i = (y * N + x) * 3;
                        var t = 0.5f * k;
                        alb[i] += (p.C.R - alb[i]) * t;
                        alb[i + 1] += (p.C.G - alb[i + 1]) * t;
                        alb[i + 2] += (p.C.B - alb[i + 2]) * t;
                    }
                    break;
                case PK.Mote:
                    if ((uint)x < N && (uint)y < N)
                    {
                        // Dust only shows where light falls on it.
                        var i = (y * N + x) * 3;
                        var a = MathF.Sin(MathF.PI * p.Life / p.Max) * 0.35f;
                        emit[i] += lit[i] * a * 0.3f;
                        emit[i + 1] += lit[i + 1] * a * 0.3f;
                        emit[i + 2] += lit[i + 2] * a * 0.3f;
                    }
                    break;
            }
        }
    }

    // ---------- Words, HUD and banners ----------

    private void DrawWords(IDisplay display)
    {
        var p2 = new RotatedDisplay(display);
        foreach (var w in words)
        {
            var k = Math.Min(1, w.Life / 14f);
            var color = Dim(w.Color, k);
            var width = TinyFont.Width(w.Text);
            var x = Math.Clamp((int)MathF.Round(w.X - ox - width / 2f), 1, 63 - width);
            var y = Math.Clamp((int)MathF.Round(w.Y - oy - 2), 4, 52);
            if (w.Seat == 1) TinyFont.Draw(p2, 63 - x - width + 1, 63 - y - 4, color, w.Text);
            else TinyFont.Draw(display, x, y, color, w.Text);
        }
    }

    private void DrawHud(IDisplay display, Field f)
    {
        var p2 = new RotatedDisplay(display);
        for (var id = 0; id < f.Heroes.Length; id++)
        {
            IDisplay d = id == 0 ? display : p2;
            var h = f.Heroes[id];
            var c = SeatColor(id);
            for (var x = 0; x < 64; x++)
            {
                d.SetPixel(x, 63, Color.Black);
                d.SetPixel(x, 62, Color.Black);
                d.SetPixel(x, 61, Color.FromArgb(4, 4, 6));
            }
            // Level, then health over a thin line of experience.
            var lvl = h.Profile.Level.ToString();
            TinyFont.Draw(d, 1, 58, Dim(c, 0.85f), lvl);
            var x0 = 2 + lvl.Length * 4;
            var hpW = 26;
            var hpN = (int)MathF.Ceiling(h.Hp / h.MaxHp * hpW);
            var low = h.Hp < h.MaxHp * 0.3f && tick / 8 % 2 == 0;
            for (var k = 0; k < hpW; k++)
            {
                var on = k < hpN;
                var hc = h.Down ? Color.FromArgb(50, 50, 50) : low ? Color.FromArgb(255, 120, 90) : Mix(Color.FromArgb(200, 30, 30), Color.FromArgb(255, 80, 60), k / (float)hpW);
                d.SetPixel(x0 + k, 62, on ? hc : Color.FromArgb(28, 6, 6));
                d.SetPixel(x0 + k, 63, on ? Dim(hc, 0.7f) : Color.FromArgb(20, 4, 4));
            }
            var xpN = (int)(h.Profile.Xp / (float)Profile.Need(h.Profile.Level) * hpW);
            for (var k = 0; k < hpW; k++) d.SetPixel(x0 + k, 60, k < xpN ? Color.FromArgb(150, 120, 40) : Color.FromArgb(14, 12, 4));
            // Ammo as a short bar, then the relic, which shines when ready.
            var ax = x0 + hpW + 2;
            var aN = (int)MathF.Ceiling(h.Ammo / (float)h.MaxAmmo * 6);
            for (var k = 0; k < 6; k++) d.SetPixel(ax + k, 63, k < aN ? Color.FromArgb(170, 170, 160) : Color.FromArgb(20, 20, 20));
            var rx = 50;
            var ready = h.RelicCd == 0;
            var rN = (int)((1 - h.RelicCd / (float)Math.Max(1, h.RelicMax)) * 12);
            for (var k = 0; k < 12; k++)
            {
                var col = ready ? Mix(c, Color.White, 0.5f + 0.5f * MathF.Sin(tick * 0.15f + k * 0.5f)) : k < rN ? Dim(c, 0.45f) : Color.FromArgb(14, 14, 16);
                d.SetPixel(rx + k, 62, col);
                d.SetPixel(rx + k, 63, ready ? Dim(col, 0.7f) : col);
            }
            // Lanterns, shared.
            for (var k = 0; k < 3; k++)
            {
                var on = k < f.Lanterns;
                d.SetPixel(ax + k * 2, 61, on ? Color.FromArgb(255, 180, 60) : Color.FromArgb(30, 20, 8));
            }
            if (f.Boss is { Dead: false } bell && bell.Spawn == 0)
            {
                var bw = 44;
                var bn = (int)MathF.Ceiling(bell.Hp / bell.MaxHp * bw);
                for (var k = 0; k < bw; k++) d.SetPixel(10 + k, 56, k < bn ? (bell.Phase == 2 ? Color.FromArgb(255, 110, 30) : Color.FromArgb(210, 150, 60)) : Color.FromArgb(30, 16, 6));
            }
            if (!TwoSeats) break;
        }
    }

    private void DrawBanner(IDisplay display)
    {
        if (bannerT <= 0) return;
        var k = Math.Min(1, Math.Min(bannerT / 25f, (bannerMax - bannerT) / 10f + 0.2f));
        var seats = TwoSeats ? new IDisplay[] { display, new RotatedDisplay(display) } : new IDisplay[] { display };
        foreach (var d in seats)
        {
            var y = TwoSeats ? 36 : 26;
            var rows = bannerSub.Length > 0 ? 13 : 7;
            for (var j = 0; j < rows; j++)
            for (var x = 0; x < 64; x++)
            {
                var edge = Math.Min(x, 63 - x) / 12f;
                if (edge < 1 && (x + j) % 2 == 0) continue;
                d.SetPixel(x, y - 1 + j, Color.Black);
            }
            TinyFont.DrawCentered(d, 32, y, Dim(bannerColor, k), bannerTitle);
            if (bannerSub.Length > 0) TinyFont.DrawCentered(d, 32, y + 6, Dim(Color.FromArgb(200, 190, 180), k * 0.8f), bannerSub);
        }
    }
}
