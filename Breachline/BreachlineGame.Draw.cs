using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Sounds;
using Breachline.Bits;

namespace Breachline;

public partial class BreachlineGame
{
    private static readonly Color P1 = Color.FromArgb(56, 216, 255), P1Hi = Color.FromArgb(216, 250, 255);
    private static readonly Color P2 = Color.FromArgb(255, 176, 32), P2Hi = Color.FromArgb(255, 242, 192);
    private static readonly Color EnemyBody = Color.FromArgb(143, 138, 82), EnemyHelmet = Color.FromArgb(224, 68, 44);
    private static readonly Color Grass = Color.FromArgb(11, 38, 17), GrassDark = Color.FromArgb(7, 28, 11), GrassLight = Color.FromArgb(18, 58, 25);
    private static readonly Color Dirt = Color.FromArgb(58, 44, 22), DirtDark = Color.FromArgb(44, 34, 17);
    private static readonly Color Water = Color.FromArgb(12, 40, 108), WaterLight = Color.FromArgb(22, 70, 170), Foam = Color.FromArgb(90, 160, 230);
    private static readonly Color Plank = Color.FromArgb(110, 84, 46), PlankDark = Color.FromArgb(62, 46, 22);
    private static readonly Color Leaf = Color.FromArgb(35, 106, 40), LeafHi = Color.FromArgb(70, 166, 58), LeafLo = Color.FromArgb(16, 58, 21);
    private static readonly Color BagC = Color.FromArgb(150, 130, 78), BagLo = Color.FromArgb(92, 78, 42);
    private static readonly Color Concrete = Color.FromArgb(110, 116, 126), ConcreteLo = Color.FromArgb(50, 54, 60);
    private static readonly Color RockC = Color.FromArgb(78, 64, 52), RockHi = Color.FromArgb(120, 100, 80), RockLo = Color.FromArgb(40, 33, 27);
    private static readonly Color Floor = Color.FromArgb(40, 36, 30), Court = Color.FromArgb(42, 40, 36);
    private static readonly Color Gun = Color.FromArgb(200, 200, 200), Hull = Color.FromArgb(111, 122, 82), HullLo = Color.FromArgb(61, 69, 48), TrackC = Color.FromArgb(44, 48, 36);
    private static readonly Color Gold = Color.FromArgb(255, 210, 90), Hot = Color.FromArgb(255, 138, 30), Yellow = Color.FromArgb(255, 224, 74), RedC = Color.FromArgb(255, 59, 42);
    private static readonly Color FlareC = Color.FromArgb(255, 106, 138), Skin = Color.FromArgb(240, 176, 128), Laser = Color.FromArgb(255, 32, 32);
    private static readonly Color DrumC = Color.FromArgb(192, 40, 28);

    private readonly Fireworks fireworks;
    private readonly List<Spark> sparks = new();
    private readonly List<Ring> rings = new();
    private readonly List<Lamp> lamps = new();
    private readonly List<Word> words = new();
    private readonly Dictionary<Sound, int> lastSound = new();
    private readonly float[] floor = new float[64 * 64 * 3], emit = new float[64 * 64 * 3], light = new float[64 * 64];
    private int cam0;

    private sealed class Spark { public float X, Y, Vx, Vy; public int Life, Max; public Color Color; public bool Lit; }
    private sealed class Ring { public float X, Y, R, Grow; public int Life, Max; public Color Color; }
    private sealed class Lamp { public float X, Y, R, I; public int Life, Max; }
    private sealed class Word { public string Text = ""; public float X, Y; public int Life, Seat; public Color Color; }

    private static Color SeatColor(int id) => id == 1 ? P2 : P1;
    private static Color SeatHi(int id) => id == 1 ? P2Hi : P1Hi;

    // ---------- Events: effects and sound ----------

    private void OnEvent(Fx e)
    {
        switch (e.Kind)
        {
            case FxKind.Shot:
                LightAt(e.X, e.Y, 6, 0.9f, 3);
                Play(Sfx.Shoot, 0.16f, e.Owner == 1 ? 1.12f : 1);
                break;
            case FxKind.EnemyShot:
                LightAt(e.X, e.Y, 5, 0.8f, 3);
                Play(e.Value == 1 ? Sfx.HeavyShot : Sfx.EnemyShot, 0.22f);
                break;
            case FxKind.Throw:
                Play(e.Value == 2 ? Sfx.Thud : Sfx.Swish, e.Value == 2 ? 0.35f : 0.3f, e.Value == 1 ? 1.4f : 1);
                break;
            case FxKind.Boom:
            case FxKind.BigBoom:
                var big = e.Kind == FxKind.BigBoom;
                Burst(e.X, e.Y, Hot, big ? 26 : 12, big ? 0.5f : 0.35f, big ? 40 : 26, false);
                Burst(e.X, e.Y, Yellow, big ? 10 : 5, 0.3f, 18, false);
                Burst(e.X, e.Y, Color.FromArgb(70, 64, 56), big ? 10 : 5, 0.12f, 60, true);
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 1, Grow = e.Value / 14f + 0.15f, Life = 16, Max = 16, Color = Hot });
                LightAt(e.X, e.Y, big ? 24 : 15, 1.3f, big ? 30 : 18);
                Play(big ? Sfx.BigExplosion : e.Value < 6 ? Sfx.SmallExplosion : Sfx.Explosion, big ? 0.55f : 0.42f);
                break;
            case FxKind.Kill:
                Burst(e.X, e.Y, EnemyHelmet, 6, 0.2f, 18, true);
                if (e.Value >= 300) Say($"+{e.Value}", e.X, e.Y - 4, Gold, e.Owner);
                Play(Sfx.Hit, 0.22f);
                break;
            case FxKind.Down:
                Burst(e.X, e.Y, SeatColor(e.Owner), 14, 0.3f, 30, false);
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 1, Grow = 0.35f, Life = 20, Max = 20, Color = SeatColor(e.Owner) });
                Play(Sfx.Hurt, 0.5f);
                if (mode == BreachlineMode.Coop && Field.Soldiers[e.Owner].Down > 0) Say("HELP", e.X, e.Y - 5, SeatColor(e.Owner), 1 - e.Owner);
                break;
            case FxKind.Revived:
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 7, Grow = -0.3f, Life = 20, Max = 20, Color = SeatColor(e.Owner) });
                Say("UP", e.X, e.Y - 5, SeatColor(e.Owner), e.Owner);
                Play(Sfx.Spawn, 0.45f);
                break;
            case FxKind.LifeLost:
            case FxKind.Out:
                Burst(e.X, e.Y, SeatColor(e.Owner), 20, 0.4f, 40, false);
                Play(Sfx.Die, e.Kind == FxKind.Out ? 0.7f : 0.5f);
                break;
            case FxKind.ExtraLife:
                Say("1UP", e.X, e.Y - 5, Gold, e.Owner);
                Play(Sfx.ExtraLife, 0.5f);
                break;
            case FxKind.Freed:
                Burst(e.X, e.Y, Color.White, 10, 0.25f, 24, false);
                Say($"+{e.Value}", e.X, e.Y - 5, Gold, Math.Max(0, e.Owner));
                Play(Sfx.Coin, 0.45f);
                break;
            case FxKind.Pickup:
                Say(e.Value switch { 0 => "SPREAD", 1 => "ARMOUR", _ => "GRENADES" }, e.X, e.Y - 5, Yellow, e.Owner);
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 1, Grow = 0.4f, Life = 16, Max = 16, Color = Yellow });
                Play(Sfx.PowerUp, 0.45f);
                break;
            case FxKind.Armour:
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 2, Grow = 0.4f, Life = 16, Max = 16, Color = Color.White });
                Play(Sfx.Clang, 0.4f);
                break;
            case FxKind.Board:
                Say(e.Value == 0 ? "DRIVE" : "GUN", e.X, e.Y - 6, SeatColor(e.Owner), e.Owner);
                Play(Sfx.Rev, 0.5f);
                break;
            case FxKind.Bail:
                Play(Sfx.Swish, 0.3f, 0.8f);
                break;
            case FxKind.Shell:
                LightAt(e.X, e.Y, 8, 1, 4);
                Burst(e.X, e.Y, Yellow, 3, 0.3f, 8, false);
                Play(Sfx.HeavyShot, 0.35f);
                break;
            case FxKind.Crush:
                Burst(e.X, e.Y, BagC, 8, 0.3f, 24, true);
                Play(Sfx.Scrape, 0.3f);
                break;
            case FxKind.Flare:
                Play(Sfx.Pop, 0.3f, 0.7f);
                break;
            case FxKind.PortDown:
                Say($"+{e.Value}", e.X - 4, e.Y - 4, Gold, Math.Max(0, e.Owner));
                Burst(e.X, e.Y, Concrete, 16, 0.35f, 36, true);
                Play(Sfx.Explosion, 0.5f);
                break;
            case FxKind.GateOpen:
                Burst(e.X, e.Y, Concrete, 30, 0.45f, 50, true);
                for (var i = 0; i < 3; i++) rings.Add(new Ring { X = e.X, Y = e.Y, R = 1 + i * 3, Grow = 0.5f, Life = 22, Max = 22, Color = Hot });
                LightAt(e.X, e.Y, 30, 1.4f, 40);
                Play(Sfx.BigExplosion, 0.6f);
                Play(Sfx.Crash, 0.5f);
                break;
            case FxKind.GunHit:
                Burst(e.X, e.Y, Color.White, 2, 0.3f, 8, false);
                Play(Sfx.Clang, 0.22f);
                break;
            case FxKind.GunDown:
                Burst(e.X, e.Y, Hot, 50, 0.6f, 60, false);
                Burst(e.X, e.Y, Color.White, 20, 0.7f, 30, false);
                for (var i = 0; i < 4; i++) rings.Add(new Ring { X = e.X, Y = e.Y, R = 1 + i * 2, Grow = 0.6f, Life = 28, Max = 28, Color = i % 2 == 0 ? Hot : Yellow });
                Say($"+{e.Value}", e.X - 8, e.Y - 8, Gold, Math.Max(0, e.Owner));
                Play(Sfx.BigExplosion, 0.7f);
                break;
            case FxKind.Splash:
                Burst(e.X, e.Y, Foam, 10, 0.25f, 20, true);
                Play(Sfx.Splash, 0.35f);
                break;
            case FxKind.BunkerDown:
                Say($"+{e.Value}", e.X, e.Y - 4, Gold, Math.Max(0, e.Owner));
                Burst(e.X, e.Y, Concrete, 14, 0.3f, 36, true);
                Play(Sfx.Crash, 0.45f);
                break;
            case FxKind.Ricochet:
                Burst(e.X, e.Y, Yellow, 2, 0.25f, 6, false);
                break;
            case FxKind.VehicleHit:
                Burst(e.X, e.Y, Yellow, 2, 0.3f, 6, false);
                Play(Sfx.Clang, 0.18f, 0.8f);
                break;
            case FxKind.Burning:
                Play(Sfx.Beat, 0.35f, e.Value < 60 ? 1.5f : 1);
                if (e.Value == Bits.Field.BurnTicks) Say("BAIL OUT", e.X - 12, e.Y - 7, RedC, Field.Vehicle?.Driver ?? 0);
                break;
        }
    }

    /// <summary>Engine hum, smoke from a burning half-track, and the dust from a wreck.</summary>
    private void Ambience()
    {
        var v = Field.Vehicle;
        if (v == null) return;
        if (!v.Dead && v.Driver >= 0 && tick % 24 == 0) Play(Sfx.Rev, 0.12f, 0.7f);
        if ((v.Burn > 0 || v.Dead || (v.Fuel < 0.2f && v.Driver >= 0)) && tick % (v.Burn > 0 ? 3 : 9) == 0)
            sparks.Add(new Spark
            {
                X = v.X + (float)random.NextDouble() * 4 - 2, Y = v.Y - 1, Vx = ((float)random.NextDouble() - 0.5f) * 0.1f, Vy = -0.12f,
                Color = v.Burn > 0 && tick % 2 == 0 ? Hot : Color.FromArgb(60, 56, 50), Life = 40, Max = 40, Lit = v.Burn == 0,
            });
    }

    /// <summary>The same sound twice within a few ticks plays once.</summary>
    private void Play(Sound sound, float gain, float pitch = 1)
    {
        if (lastSound.TryGetValue(sound, out var at) && tick - at < 4) return;
        lastSound[sound] = tick;
        if (pitch == 1) Sfx.PlayVaried(sound, gain);
        else Sfx.Play(sound, gain, pitch);
    }

    private void Burst(float x, float y, Color color, int n, float speed, int life, bool isLit)
    {
        for (var i = 0; i < n; i++)
        {
            var a = random.NextDouble() * Math.PI * 2;
            var v = speed * (0.3f + (float)random.NextDouble());
            sparks.Add(new Spark
            {
                X = x, Y = y, Vx = (float)Math.Cos(a) * v, Vy = (float)Math.Sin(a) * v,
                Color = color, Life = (int)(life * (0.5 + random.NextDouble() * 0.5)), Max = life, Lit = isLit,
            });
        }
    }

    private void LightAt(float x, float y, float r, float i, int life)
    {
        if (Field.Night) lamps.Add(new Lamp { X = x, Y = y, R = r, I = i, Life = life, Max = life });
    }

    /// <summary>Floating words, turned to face the seat they're for.</summary>
    private void Say(string text, float x, float y, Color color, int seat) =>
        words.Add(new Word { Text = text, X = x, Y = y, Life = 60, Color = color, Seat = TwoSeats ? Math.Clamp(seat, 0, 1) : 0 });

    private void Celebrate(float? y = null)
    {
        var shells = new[] { FireworkShell.Peony, FireworkShell.Pistil, FireworkShell.Chrysanthemum, FireworkShell.Ring };
        Color[] cs = { P1, P2, Gold, Hot, Color.FromArgb(120, 255, 140) };
        fireworks.Burst(shells[random.Next(shells.Length)], random.Next(10, 54), y ?? random.Next(10, 50), cs[random.Next(cs.Length)], cs[random.Next(cs.Length)], 0.4f);
    }

    private void StepFx()
    {
        fireworks.Update();
        for (var i = sparks.Count - 1; i >= 0; i--)
        {
            var s = sparks[i];
            s.X += s.Vx;
            s.Y += s.Vy;
            s.Vx *= 0.94f;
            s.Vy *= 0.94f;
            if (--s.Life <= 0) sparks.RemoveAt(i);
        }
        for (var i = rings.Count - 1; i >= 0; i--)
        {
            rings[i].R += rings[i].Grow;
            if (--rings[i].Life <= 0) rings.RemoveAt(i);
        }
        for (var i = lamps.Count - 1; i >= 0; i--)
            if (--lamps[i].Life <= 0)
                lamps.RemoveAt(i);
        for (var i = words.Count - 1; i >= 0; i--)
        {
            words[i].Y += words[i].Seat == 1 ? 0.05f : -0.05f;
            if (--words[i].Life <= 0) words.RemoveAt(i);
        }
    }

    // ---------- Drawing ----------

    private static uint Hash(int x, int y)
    {
        var n = (uint)(x * 374761393 + y * 668265263);
        n = (n ^ (n >> 13)) * 1274126177;
        return n ^ (n >> 16);
    }

    private static float Noise(int x, int y) => Hash(x, y) / 4294967296f;

    private void Put(float[] buf, int x, int y, Color c)
    {
        if (x < 0 || y < 0 || x > 63 || y > 63) return;
        var i = (y * 64 + x) * 3;
        buf[i] = c.R;
        buf[i + 1] = c.G;
        buf[i + 2] = c.B;
    }

    private void PutW(int wx, int y, Color c) => Put(floor, wx - cam0, y, c);

    private static void Add(float[] buf, float x, float y, Color c, float k)
    {
        int ix = (int)MathF.Round(x), iy = (int)MathF.Round(y);
        if (ix < 0 || iy < 0 || ix > 63 || iy > 63) return;
        var i = (iy * 64 + ix) * 3;
        buf[i] += c.R * k;
        buf[i + 1] += c.G * k;
        buf[i + 2] += c.B * k;
    }

    private void Glow(float wx, float y, Color c, float k) => Add(emit, wx - cam0, y, c, k);

    private void Mul(int x, int y, float k)
    {
        if (x < 0 || y < 0 || x > 63 || y > 63) return;
        var i = (y * 64 + x) * 3;
        floor[i] *= k;
        floor[i + 1] *= k;
        floor[i + 2] *= k;
    }

    private static Color Dim(Color c, float k) => Color.FromArgb((int)Math.Clamp(c.R * k, 0, 255), (int)Math.Clamp(c.G * k, 0, 255), (int)Math.Clamp(c.B * k, 0, 255));

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public void Draw(IDisplay display)
    {
        cam0 = (int)MathF.Floor(Field.Cam);
        Array.Clear(emit);
        DrawGround();
        DrawProps();
        DrawUnits();
        if (Field.Night) LightPass();
        DrawEmissive();
        Compose(display);
        fireworks.Draw(display);
        DrawHud(display);
        DrawWords(display);
    }

    private void DrawGround()
    {
        var f = Field;
        var sector = f.Sector?.Index ?? -1;
        for (var sx = 0; sx < 64; sx++)
        {
            var wx = cam0 + sx;
            var path = f.PathY(wx);
            var lane = f.JeepLanes.Any(l => wx >= l - 3 && wx <= l + 3);
            var court = f.Gate != null && wx >= f.Gate.X + 6;
            for (var y = 0; y < 64; y++)
            {
                var n = Noise(wx, y);
                var cell = f.At(wx, y);
                Color c;
                switch (cell)
                {
                    case Cell.Water:
                    {
                        var shim = (wx * 3 + y * 5 + tick / 4) % 11 == 0;
                        c = shim ? Foam : (wx + y + tick / 16) % 4 == 0 ? WaterLight : Water;
                        if (f.At(wx - 1, y) != Cell.Water || f.At(wx + 1, y) != Cell.Water) c = Mix(c, DirtDark, 0.4f);
                        break;
                    }
                    case Cell.Bridge:
                        c = f.At(wx, y - 1) == Cell.Water || f.At(wx, y + 1) == Cell.Water ? PlankDark : wx % 2 == 0 ? Plank : PlankDark;
                        break;
                    case Cell.Rock:
                        if (sector == 2 || f.Night)
                        {
                            var edge = Bits.Field.Walkable(f.At(wx, y + 1)) || Bits.Field.Walkable(f.At(wx, y - 1));
                            c = edge ? RockHi : n < 0.3f ? RockLo : RockC;
                        }
                        else c = Concrete;
                        break;
                    case Cell.Bag:
                        c = (wx + y * 2) % 3 == 0 ? BagLo : BagC;
                        break;
                    case Cell.Gate:
                        c = (wx - (f.Gate?.X ?? 0)) is 0 or 5 ? ConcreteLo : y % 6 == 0 ? Dim(Concrete, 0.7f) : Concrete;
                        if (f.Gate != null && !f.Gate.Open && y is >= 27 and <= 36 && wx < f.Gate.X + 6) c = (y - 27) % 3 == 0 ? Color.FromArgb(70, 50, 30) : Color.FromArgb(110, 74, 40);
                        break;
                    case Cell.Tree:
                        c = LeafLo;
                        break;
                    default:
                        if (f.Arena >= 0)
                            c = MathF.Abs(sx - 31.5f) + MathF.Abs(y - 31.5f) < 5 ? (n < 0.4f ? DirtDark : Dirt) : n < 0.12f ? GrassDark : n > 0.92f ? GrassLight : Grass;
                        else if (court) c = n < 0.3f ? Dim(Court, 0.8f) : Court;
                        else if (f.Night) c = MathF.Abs(y - path) < 3 ? Mix(Floor, Dirt, 0.6f) : n < 0.2f ? Dim(Floor, 0.7f) : Floor;
                        else if (lane) c = (wx % 3 == 0 && y % 2 == 0) ? DirtDark : Dim(Dirt, 0.85f);
                        else
                        {
                            var d = MathF.Abs(y - path);
                            c = d < 2.6f ? (n < 0.3f ? DirtDark : Dirt) : d < 3.4f && n < 0.5f ? DirtDark : n < 0.12f ? GrassDark : n > 0.92f ? GrassLight : Grass;
                            if (sector == 1 && d >= 2.6f && n > 0.5f) c = Mix(c, DirtDark, 0.35f);
                            if (f.At(wx - 1, y) == Cell.Water || f.At(wx + 1, y) == Cell.Water) c = DirtDark;
                        }
                        break;
                }
                // Daylight ground is kept dark: it fills most of the panel, and the supply sags under bright frames.
                if (!f.Night) c = Dim(c, sector == 3 ? 0.7f : 0.78f);
                var sc = wx >= 0 && wx < f.Length ? f.Scorch[wx * 64 + y] : 0;
                if (sc > 0) c = Dim(c, 1 - sc / 255f * 0.75f);
                Put(floor, sx, y, c);
            }
        }
        // The last stretch of a sector: chevrons point on to the exit.
        if (f.Gate == null && f.Arena < 0 && cam0 + 64 > f.Length - 20)
            for (var y = 6; y < 58; y += 6)
            {
                var x = f.Length - 10 - cam0;
                var on = (tick / 15 + y / 6) % 3 == 0;
                Add(emit, x, y, Gold, on ? 0.6f : 0.15f);
                Add(emit, x + 1, y + 1, Gold, on ? 0.6f : 0.15f);
                Add(emit, x, y + 2, Gold, on ? 0.6f : 0.15f);
            }
    }

    private bool Visible(float wx, float margin = 8) => wx > cam0 - margin && wx < cam0 + 64 + margin;

    private void DrawProps()
    {
        var f = Field;
        foreach (var t in f.Trees)
        {
            if (!Visible(t.X)) continue;
            var r = Math.Abs(t.R);
            for (var j = -r; j <= r; j++)
            for (var i = -r; i <= r; i++)
                if (i * i + j * j <= r * r + 0.5f && f.At(t.X + i + 1, t.Y + j + 1) is Cell.Open or Cell.Bridge) Mul(t.X + i + 1 - cam0, t.Y + j + 1, 0.45f);
            for (var j = -r; j <= r; j++)
            for (var i = -r; i <= r; i++)
            {
                if (i * i + j * j > r * r + 0.5f) continue;
                var s = i + j;
                if (t.R < 0) PutW(t.X + i, t.Y + j, s <= -r ? RockHi : s >= r ? RockLo : RockC);
                else PutW(t.X + i, t.Y + j, s <= -r ? LeafHi : s >= r ? LeafLo : Noise(t.X + i, t.Y + j) < 0.25f ? LeafLo : Leaf);
            }
        }
        foreach (var b in f.Blocks)
        {
            if (!Visible(b.X)) continue;
            for (var i = 0; i < b.W; i++)
            for (var j = 0; j < b.H; j++)
                PutW(b.X + i, b.Y + j, i == 0 || j == 0 ? Concrete : i == b.W - 1 || j == b.H - 1 ? ConcreteLo : Dim(Concrete, 0.75f));
        }
        foreach (var b in f.Bunkers)
        {
            if (!Visible(b.X)) continue;
            if (!b.Alive)
            {
                for (var j = 0; j < 6; j++)
                for (var i = 0; i < 7; i++)
                    if (Noise(b.X + i, b.Y + j) < 0.5f) PutW(b.X + i, b.Y + j, Dim(ConcreteLo, 0.8f));
                continue;
            }
            for (var j = 0; j < 6; j++)
            for (var i = 0; i < 7; i++)
                PutW(b.X + i, b.Y + j, i == 0 || j == 0 || i == 6 || j == 5 ? Concrete : ConcreteLo);
            var sy = b.Top ? b.Y + 4 : b.Y + 1;
            var warn = b.Cool < 40 && tick / 4 % 2 == 0;
            for (var i = 1; i < 6; i++)
            {
                PutW(b.X + i, sy, Color.Black);
                if (warn) Glow(b.X + i, sy, RedC, 0.8f);
            }
        }
        foreach (var c in f.Cages)
        {
            if (!Visible(c.X)) continue;
            for (var j = 0; j < 5; j++)
            for (var i = 0; i < 5; i++)
                if (j == 0 || j == 4 || i % 2 == 0) PutW(c.X + i, c.Y + j, c.Open ? Dim(BagLo, 0.6f) : BagC);
            if (!c.Open)
            {
                PutW(c.X + 1, c.Y + 2, tick / 10 % 2 == 0 ? Color.White : Skin);
                PutW(c.X + 3, c.Y + 2, tick / 10 % 2 == 0 ? Skin : Color.White);
            }
        }
        foreach (var d in f.Drums)
        {
            if (!d.Alive || !Visible(d.X)) continue;
            PutW(d.X, d.Y, Color.FromArgb(240, 120, 100));
            PutW(d.X + 1, d.Y, DrumC);
            PutW(d.X, d.Y + 1, DrumC);
            PutW(d.X + 1, d.Y + 1, Dim(DrumC, 0.55f));
        }
        if (f.Crate is { Cool: 0 } crate)
        {
            var on = tick / 8 % 2 == 0;
            Glow(crate.X, crate.Y, on ? Yellow : Hot, 0.7f);
            Glow(crate.X + 1, crate.Y + 1, on ? Yellow : Hot, 0.7f);
            Glow(crate.X + 1, crate.Y, Hot, 0.5f);
            Glow(crate.X, crate.Y + 1, Hot, 0.5f);
        }
        if (f.Gate is { } g)
        {
            foreach (var p in g.Ports)
            {
                if (!Visible(p.X)) continue;
                if (!p.Alive)
                {
                    for (var j = -2; j <= 2; j++) PutW(p.X + 1, p.Y + j, Dim(ConcreteLo, 0.6f));
                    continue;
                }
                for (var j = -2; j <= 2; j++)
                for (var i = -1; i <= 1; i++)
                    PutW(p.X + i, p.Y + j, i == -1 || j is -2 or 2 ? Concrete : Color.FromArgb(14, 14, 16));
                var hot = p.Flash > 0 ? 1f : p.Cool < 40 ? 0.5f + 0.5f * (tick / 3 % 2) : 0.25f;
                Glow(p.X, p.Y, p.Flash > 0 && p.Flash > 3 ? Color.White : Hot, hot);
                Glow(p.X, p.Y - 1, RedC, hot * 0.5f);
                Glow(p.X, p.Y + 1, RedC, hot * 0.5f);
            }
            if (Visible(g.GunX))
            {
                var dead = g.GunDead;
                for (var j = -2; j <= 2; j++)
                for (var i = -2; i <= 2; i++)
                {
                    var rim = Math.Abs(i) == 2 || Math.Abs(j) == 2;
                    PutW(g.GunX + i, g.GunY + j, dead ? (Noise(i, j) < 0.5f ? ConcreteLo : Color.FromArgb(30, 26, 22)) : rim ? Color.FromArgb(70, 74, 84) : Color.FromArgb(36, 38, 44));
                }
                if (!dead)
                {
                    var a = AimAt(g.GunX, g.GunY);
                    for (var k = 1; k <= 4; k++) PutW((int)MathF.Round(g.GunX + MathF.Cos(a) * k), (int)MathF.Round(g.GunY + MathF.Sin(a) * k), Gun);
                    Glow(g.GunX, g.GunY, g.GunFlash > 0 ? Color.White : g.Open ? RedC : Dim(RedC, 0.4f), g.GunFlash > 0 ? 1 : 0.6f);
                    if (g.GunFlash > 2) Glow(g.GunX + MathF.Cos(a) * 5, g.GunY + MathF.Sin(a) * 5, Yellow, 1);
                }
            }
        }
    }

    private float AimAt(float x, float y)
    {
        var best = float.MaxValue;
        var a = MathF.PI;
        foreach (var s in Field.Soldiers)
        {
            if (!s.Standing) continue;
            var d = (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y);
            if (d < best) { best = d; a = MathF.Atan2(s.Y - y, s.X - x); }
        }
        return a;
    }

    private void Soldier(float wx, float y, Color body, Color hi, float fx, float fy)
    {
        int sx = (int)MathF.Round(wx) - cam0, sy = (int)MathF.Round(y);
        var lo = Dim(body, 0.7f);
        Put(floor, sx - 1, sy, lo);
        Put(floor, sx + 1, sy, lo);
        Put(floor, sx, sy - 1, lo);
        Put(floor, sx, sy + 1, lo);
        Put(floor, sx, sy, hi);
        Put(floor, sx + (int)MathF.Round(fx * 2), sy + (int)MathF.Round(fy * 2), Gun);
    }

    private void DrawUnits()
    {
        var f = Field;
        foreach (var e in f.Enemies)
        {
            if (!Visible(e.X, 4)) continue;
            var body = e.Flash > 0 && e.Kind == EnemyKind.Jeep ? Color.White : EnemyBody;
            switch (e.Kind)
            {
                case EnemyKind.Jeep:
                {
                    int sx = (int)MathF.Round(e.X), sy = (int)MathF.Round(e.Y);
                    for (var j = -3; j <= 3; j++)
                    for (var i = -2; i <= 2; i++)
                    {
                        var wheel = Math.Abs(i) == 2 && Math.Abs(j) == 2;
                        if (Math.Abs(i) == 2 && !wheel) continue;
                        PutW(sx + i, sy + j, wheel ? TrackC : Math.Abs(j) == 3 ? Dim(body, 0.7f) : body);
                    }
                    PutW(sx, sy + (e.Vy > 0 ? 1 : -1), EnemyHelmet);
                    PutW(sx, sy + (e.Vy > 0 ? -1 : 1), EnemyHelmet);
                    PutW(sx, sy + (e.Vy > 0 ? 3 : -3), Color.White);
                    break;
                }
                case EnemyKind.Sniper:
                    for (var i = -2; i <= 2; i++) PutW((int)MathF.Round(e.X) + i, (int)MathF.Round(e.Y) + (e.Fy > 0 ? -1 : 1) * 0, BagLo);
                    Soldier(e.X, e.Y, EnemyBody, EnemyHelmet, e.Fx, e.Fy);
                    break;
                case EnemyKind.Mortar:
                    Soldier(e.X, e.Y, EnemyBody, EnemyHelmet, 0, 0);
                    PutW((int)MathF.Round(e.X) + 1, (int)MathF.Round(e.Y) - 1, Gun);
                    break;
                default:
                    Soldier(e.X, e.Y, e.Flash > 0 && e.Kind == EnemyKind.Rifle && e.Hp > 1 ? Color.White : EnemyBody, e.Kind == EnemyKind.Grenadier ? Color.FromArgb(255, 120, 40) : EnemyHelmet, e.Fx, e.Fy);
                    break;
            }
        }
        foreach (var p in f.Pows)
        {
            PutW((int)MathF.Round(p.X), (int)MathF.Round(p.Y), Color.White);
            PutW((int)MathF.Round(p.X) - 1, (int)MathF.Round(p.Y), Skin);
        }
        if (f.Vehicle is { } v && Visible(v.X))
        {
            int sx = (int)MathF.Round(v.X), sy = (int)MathF.Round(v.Y);
            var hull = v.Dead ? Color.FromArgb(34, 32, 28) : v.Hit > 0 ? Color.White : v.Burn > 0 && tick / 4 % 2 == 0 ? Mix(Hull, Hot, 0.5f) : Hull;
            for (var i = -4; i <= 4; i++)
            {
                var k = (i + (int)MathF.Floor(v.Track)) % 2 == 0 ? TrackC : Dim(Gun, 0.45f);
                if (v.Dead) k = Color.FromArgb(24, 22, 20);
                PutW(sx + i, sy - 3, k);
                PutW(sx + i, sy + 3, k);
            }
            for (var j = -2; j <= 2; j++)
            for (var i = -4; i <= 4; i++)
                PutW(sx + i, sy + j, i == 4 || j == -2 ? Mix(hull, Color.White, 0.2f) : hull);
            if (!v.Dead)
            {
                for (var j = -1; j <= 1; j++)
                for (var i = -2; i <= 0; i++)
                    PutW(sx + i, sy + j, HullLo);
                for (var k = 1; k <= 5; k++) PutW((int)MathF.Round(sx - 1 + MathF.Cos(v.Turret) * k), (int)MathF.Round(sy + MathF.Sin(v.Turret) * k), Gun);
                if (v.Driver >= 0) PutW(sx + 3, sy, SeatHi(v.Driver));
                if (v.Gunner >= 0) PutW(sx - 1, sy, SeatHi(v.Gunner));
                else if (v.Driver < 0 && tick / 20 % 2 == 0) Glow(sx + 3, sy, Color.White, 0.5f);
            }
        }
        foreach (var s in f.Soldiers)
        {
            if (s.Out || s.Riding != null) continue;
            var body = SeatColor(s.Id);
            if (s.Down > 0)
            {
                if (Versus) continue;
                var c = tick / (s.Down < 90 ? 3 : 6) % 2 == 0 || s.Revive > 0 ? body : Dim(body, 0.35f);
                int sx = (int)MathF.Round(s.X), sy = (int)MathF.Round(s.Y);
                PutW(sx - 1, sy, c);
                PutW(sx, sy, c);
                PutW(sx + 1, sy, c);
                continue;
            }
            if (s.Inv > 0 && s.Inv < 100 && tick / 3 % 2 == 0) continue;
            Soldier(s.X, s.Y, body, SeatHi(s.Id), s.Fx, s.Fy);
        }
    }

    private void LightPass()
    {
        Array.Fill(light, 0.05f);
        var f = Field;
        foreach (var s in f.Soldiers)
        {
            if (s.Out) continue;
            var (fx, fy) = Bits.Field.Dir(s.Fx, s.Fy);
            float sx = s.X - cam0;
            if (s.Riding is { } v)
            {
                (fx, fy) = (1, 0);
                sx = v.X + 4 - cam0;
            }
            Light(sx, s.Y, 5, 0.8f);
            if (s.Down > 0) continue;
            var a0 = MathF.Atan2(fy, fx);
            for (var d = 2; d < 18; d++)
            for (var k = -4; k <= 4; k++)
            {
                var a = a0 + k * 0.1f;
                int x = (int)MathF.Round(sx + MathF.Cos(a) * d), y = (int)MathF.Round(s.Y + MathF.Sin(a) * d);
                if (x < 0 || y < 0 || x > 63 || y > 63) continue;
                var i = y * 64 + x;
                light[i] = MathF.Max(light[i], 0.95f * (1 - d / 19f));
            }
        }
        foreach (var fl in f.Flares)
        {
            var k = Math.Min(1, fl.Life / 60f) * (0.85f + 0.15f * MathF.Sin(fl.Life * 1.7f));
            Light(fl.X - cam0, fl.Y, 20, 1.3f * k);
        }
        foreach (var l in lamps) Light(l.X - cam0, l.Y, l.R, l.I * l.Life / l.Max);
        for (var i = 0; i < 4096; i++)
        {
            var k = MathF.Min(1.8f, light[i] * 1.6f);
            floor[i * 3] *= k * 0.85f;
            floor[i * 3 + 1] *= k * 0.95f;
            floor[i * 3 + 2] = floor[i * 3 + 2] * k + 4 * (1 - MathF.Min(1, k));
        }
        // Lit sparks (smoke, dust) only show in the light: they were added to the floor before this pass.
    }

    private void Light(float x, float y, float r, float k)
    {
        var R = (int)MathF.Ceiling(r);
        int cx = (int)MathF.Round(x), cy = (int)MathF.Round(y);
        for (var j = -R; j <= R; j++)
        for (var i = -R; i <= R; i++)
        {
            int px = cx + i, py = cy + j;
            if (px < 0 || py < 0 || px > 63 || py > 63) continue;
            var d = MathF.Sqrt(i * i + j * j);
            if (d < r) light[py * 64 + px] += k * (1 - d / r);
        }
    }

    private void DrawEmissive()
    {
        var f = Field;
        foreach (var s in sparks)
        {
            var k = Math.Min(1, (float)s.Life / s.Max * 1.6f);
            if (s.Lit) Add(f.Night ? emit : emit, s.X - cam0, s.Y, s.Color, k * (f.Night ? 0.3f : 0.8f));
            else Add(emit, s.X - cam0, s.Y, s.Color, k);
        }
        foreach (var b in f.Bullets)
        {
            if (b.Owner >= 0)
            {
                Glow(b.X - b.Vx * 0.6f, b.Y - b.Vy * 0.6f, Yellow, 0.35f);
                Glow(b.X, b.Y, Color.White, 1);
            }
            else
            {
                Glow(b.X - b.Vx * 1.4f, b.Y - b.Vy * 1.4f, Hot, 0.35f);
                Glow(b.X, b.Y, Hot, 1);
            }
        }
        foreach (var s in f.Shells)
        {
            Glow(s.X, s.Y, Color.White, 1);
            Glow(s.X - s.Vx, s.Y - s.Vy, Hot, 0.6f);
        }
        foreach (var l in f.Lobs)
        {
            var z = l.Z;
            var c = l.Kind switch { LobKind.Flare => FlareC, LobKind.Grenade => Yellow, _ => Hot };
            Mul((int)MathF.Round(l.X + z * 2) - cam0, (int)MathF.Round(l.Y + z * 2), 0.35f);
            Glow(l.X, l.Y, c, 0.9f);
            if (z > 0.6f) { Glow(l.X + 1, l.Y, c, 0.4f); Glow(l.X, l.Y + 1, c, 0.4f); }
            if (l.Kind is LobKind.EnemyGrenade or LobKind.Mortar)
            {
                // The landing spot is marked from the moment it's thrown: get out of the ring.
                var r = (l.Kind == LobKind.Mortar ? 5.5f : 4.5f) * (0.5f + 0.5f * (1 - l.K));
                for (var a = 0; a < 16; a++)
                    if ((a + tick / 3) % 2 == 0)
                        Glow(l.X1 + MathF.Cos(a / 16f * MathF.PI * 2) * r, l.Y1 + MathF.Sin(a / 16f * MathF.PI * 2) * r, RedC, 0.5f + 0.4f * l.K);
            }
        }
        foreach (var fl in f.Flares)
        {
            var on = fl.Life % 4 < 2;
            Glow(fl.X, fl.Y, on ? Color.White : FlareC, 1);
            Glow(fl.X + 1, fl.Y, FlareC, 0.5f);
            Glow(fl.X - 1, fl.Y, FlareC, 0.5f);
            Glow(fl.X, fl.Y - 1, FlareC, 0.5f);
            Glow(fl.X, fl.Y + 1, FlareC, 0.5f);
        }
        foreach (var e in f.Enemies)
        {
            if (e.Flash > 0 && e.Kind != EnemyKind.Jeep) Glow(e.X + e.Fx * 3, e.Y + e.Fy * 3, Yellow, 1);
            if (e.Kind == EnemyKind.Sniper && e.Aiming)
            {
                var fast = e.Cool < 60;
                for (var k = 2; k < 32; k++)
                    if ((k + tick / (fast ? 1 : 3)) % 2 == 0)
                        Glow(e.X + e.Fx * k, e.Y + e.Fy * k, Laser, f.Night ? 0.6f : 0.35f);
            }
        }
        foreach (var s in f.Soldiers)
        {
            if (!s.Standing) continue;
            if (s.Riding == null && f.Night)
            {
                Glow(s.X, s.Y, SeatHi(s.Id), 0.6f);
                Glow(s.X - 1, s.Y, SeatColor(s.Id), 0.5f);
                Glow(s.X + 1, s.Y, SeatColor(s.Id), 0.5f);
            }
            if (s.Riding == null && s.Cool > FireEvery() - 3)
            {
                var (fx, fy) = Bits.Field.Dir(s.Fx, s.Fy);
                Glow(s.X + fx * 3, s.Y + fy * 3, Color.White, 0.9f);
                Glow(s.X + fx * 4, s.Y + fy * 4, Yellow, 0.5f);
            }
            if (s.Spread > 0 && tick / 4 % 3 == 0) Glow(s.X, s.Y - 2, Yellow, 0.4f);
            if (s.Armour > 0 && tick / 6 % 4 == 0) Glow(s.X, s.Y + 2, Color.White, 0.4f);
        }
        if (f.Vehicle is { Dead: false } v && v.Flash > 0) Glow(v.X - 1 + MathF.Cos(v.Turret) * 6, v.Y + MathF.Sin(v.Turret) * 6, Color.White, 1);
        // A downed soldier's ring: it fills as the partner stands over them, in the partner's colour.
        foreach (var s in f.Soldiers)
        {
            if (s.Down <= 0 || Versus || s.Out) continue;
            var partner = f.Partner(s);
            var n = (int)(s.Revive / (float)Bits.Field.ReviveTicks * 16);
            for (var k = 0; k < 16; k++)
            {
                var a = k / 16f * MathF.PI * 2 - MathF.PI / 2;
                var filled = k < n;
                if (!filled && k >= s.Down * 16 / Bits.Field.DownTicks) continue;
                Glow(s.X + MathF.Cos(a) * 3.5f, s.Y + MathF.Sin(a) * 3.5f, filled ? SeatColor(partner?.Id ?? 0) : Dim(SeatColor(s.Id), 0.5f), filled ? 0.9f : 0.4f);
            }
        }
        foreach (var r in rings)
        {
            var k = (float)r.Life / r.Max;
            var steps = Math.Max(12, (int)(r.R * 6));
            for (var a = 0; a < steps; a++)
            {
                var t = a * MathF.PI * 2 / steps;
                Glow(r.X + MathF.Cos(t) * r.R, r.Y + MathF.Sin(t) * r.R, r.Color, k * 0.8f);
            }
        }
    }

    private static int FireEvery() => Bits.Field.FireEvery;

    private void Compose(IDisplay display)
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var i = (y * 64 + x) * 3;
            display.SetPixel(x, y, Color.FromArgb(
                (int)Math.Min(255, floor[i] + emit[i]),
                (int)Math.Min(255, floor[i + 1] + emit[i + 1]),
                (int)Math.Min(255, floor[i + 2] + emit[i + 2])));
        }
    }

    // ---------- HUD, words and banners ----------

    private void DrawHud(IDisplay display)
    {
        var f = Field;
        for (var x = 0; x < 64; x++)
        {
            display.SetPixel(x, 0, Color.Black);
            display.SetPixel(x, 63, Color.Black);
        }
        var p2 = new RotatedDisplay(display);
        for (var id = 0; id < f.Soldiers.Length; id++)
        {
            var seat = id == 0 ? display : p2;
            var s = f.Soldiers[id];
            var c = SeatColor(id);
            if (Versus)
            {
                for (var k = 0; k < Bits.Field.VersusTarget; k++)
                {
                    var on = k < s.Kills;
                    seat.SetPixel(1 + k * 3, 63, on ? c : Dim(c, 0.15f));
                    seat.SetPixel(2 + k * 3, 63, on ? c : Dim(c, 0.15f));
                }
                if (s.Spread > 0) seat.SetPixel(18, 63, Yellow);
                continue;
            }
            var blink = s.Down > 0 && tick / 6 % 2 == 0;
            for (var k = 0; k < Math.Min(s.Lives, 6); k++)
            {
                seat.SetPixel(1 + k * 3, 63, blink ? Dim(c, 0.3f) : c);
                seat.SetPixel(2 + k * 3, 63, blink ? Dim(c, 0.3f) : c);
            }
            for (var k = 0; k < s.Grenades; k++) seat.SetPixel(20 + k * 2, 63, Dim(Yellow, 0.6f));
            if (s.Armour > 0) seat.SetPixel(31, 63, Color.White);
            if (s.Spread > 0) seat.SetPixel(33, 63, s.Spread < 120 && tick / 4 % 2 == 0 ? Dim(Yellow, 0.3f) : Yellow);
            if (s.Riding is { } v && v.Driver == id)
            {
                var n = (int)MathF.Round(v.Fuel * 18);
                var low = v.Fuel < 0.2f && tick / 8 % 2 == 0;
                for (var k = 0; k < 18; k++) seat.SetPixel(44 + k, 63, k < n ? (low ? RedC : Mix(RedC, c, v.Fuel)) : Color.FromArgb(14, 14, 14));
            }
            else if (f.Sector != null)
            {
                // How far through the sector: a short line at your own edge.
                var len = f.Gate != null ? f.Gate.X - 44 : f.Length - 64;
                var done = (int)MathF.Round(Math.Clamp(f.Cam / Math.Max(1, len), 0, 1) * 16);
                for (var k = 0; k < 16; k++) seat.SetPixel(46 + k, 63, k < done ? Dim(Color.FromArgb(120, 200, 120), 0.5f) : Color.FromArgb(10, 16, 10));
            }
        }
    }

    private void DrawWords(IDisplay display)
    {
        var p2 = new RotatedDisplay(display);
        foreach (var w in words)
        {
            var k = Math.Min(1, w.Life / 20f);
            var color = Dim(w.Color, k);
            var width = TinyFont.Width(w.Text);
            var x = (int)MathF.Round(w.X - cam0 - width / 2f);
            var y = (int)MathF.Round(w.Y - 2);
            x = Math.Clamp(x, 1, 63 - width);
            y = Math.Clamp(y, 1, 58);
            if (w.Seat == 1) TinyFont.Draw(p2, 63 - x - width + 1, 63 - y - 4, color, w.Text);
            else TinyFont.Draw(display, x, y, color, w.Text);
        }

        var seats = TwoSeats ? new IDisplay[] { display, p2 } : new IDisplay[] { display };
        if (phase == Phase.Play && banner > 0)
        {
            var k = Math.Min(1, banner / 30f);
            foreach (var d in seats)
            {
                if (Versus)
                {
                    TinyFont.DrawCentered(d, 32, 40, Dim(Gold, k), "FIREFIGHT");
                    TinyFont.DrawCentered(d, 32, 47, Dim(Color.FromArgb(200, 190, 175), k), "FIRST TO 5");
                }
                else
                {
                    TinyFont.DrawCentered(d, 32, 38, Dim(Color.FromArgb(200, 190, 175), k), $"SECTOR {Field.Sector!.Index + 1}");
                    TinyFont.DrawCentered(d, 32, 45, Dim(Gold, k), Field.Sector.Name);
                }
            }
        }
        if (phase == Phase.Clear)
        {
            var k = Math.Min(1, phaseTicks / 20f);
            foreach (var d in seats)
            {
                TinyFont.DrawCentered(d, 32, 38, Dim(Gold, k), "CLEAR");
                TinyFont.DrawCentered(d, 32, 45, Dim(Gold, k * 0.7f), $"+{clearBonus}");
            }
        }
        if (phase == Phase.Ending)
        {
            var k = Math.Min(1, phaseTicks / 20f);
            if (Versus)
            {
                var winner = Field.Soldiers[0].Kills >= Bits.Field.VersusTarget ? 0 : 1;
                TinyFont.DrawCentered(winner == 0 ? display : p2, 32, 44, Dim(Gold, k), "WIN");
            }
            else if (Field.Won)
                foreach (var d in seats)
                {
                    TinyFont.DrawCentered(d, 32, 38, Dim(Gold, k), "GATE DOWN");
                    TinyFont.DrawCentered(d, 32, 45, Dim(Gold, k * 0.7f), $"+{clearBonus}");
                }
        }
    }
}
