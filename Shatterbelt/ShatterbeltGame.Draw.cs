using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Sounds;
using Shatterbelt.Bits;

namespace Shatterbelt;

public partial class ShatterbeltGame
{
    public static Color MatColor(Mat m) => m switch
    {
        Mat.Ice => Color.FromArgb(110, 225, 255),
        Mat.Iron => Color.FromArgb(215, 95, 60),
        Mat.Volt => Color.FromArgb(255, 150, 30),
        Mat.Gem => Color.FromArgb(235, 90, 255),
        _ => Color.FromArgb(175, 145, 112),
    };

    private static readonly Color Solo = Color.FromArgb(220, 235, 255);
    private static readonly Color[] Players = { Color.FromArgb(255, 95, 80), Color.FromArgb(80, 165, 255) };
    private static readonly Color Gold = Color.FromArgb(255, 205, 90);
    private static readonly Color Breaker = Color.FromArgb(255, 215, 110);
    private static readonly Color Blast = Color.FromArgb(255, 170, 60);
    private static readonly Color Hud = Color.FromArgb(120, 110, 100);
    private static readonly Color Swirl = Color.FromArgb(90, 200, 255);
    private static readonly Color ShieldColor = Color.FromArgb(120, 240, 255);

    private readonly Fireworks fireworks;
    private readonly List<Spark> sparks = new();
    private readonly List<Ring> rings = new();
    private readonly List<Lamp> lamps = new();
    private readonly List<Word> words = new();
    private readonly List<Lightning> bolts = new();
    private readonly Dictionary<Sound, int> lastSound = new();
    private readonly (int X, int Y, float B)[] stars = new (int, int, float)[36];
    private readonly float[] emit = new float[64 * 64 * 3], lit = new float[64 * 64 * 3], total = new float[64 * 64 * 3], light = new float[64 * 64];
    private int shake;

    private sealed class Spark { public float X, Y, Vx, Vy; public int Life, Max; public Color Color; public bool Lit; }
    private sealed class Ring { public float X, Y, R, Grow; public int Life, Max; public Color Color; }
    private sealed class Lamp { public float X, Y, R, I; public int Life, Max; }
    private sealed class Word { public string Text = ""; public float X, Y; public int Life, Owner; public Color Color; }

    private Color ShipColor(int id) => mode == ShatterbeltMode.Solo ? Solo : Players[id];

    // ---------- Events: effects and sound ----------

    private void OnEvent(Fx e)
    {
        switch (e.Kind)
        {
            case FxKind.Fire:
                LightAt(e.X, e.Y, 9, 0.9f, 6);
                Play(Sfx.Shoot, 0.3f);
                break;
            case FxKind.Hit:
                if (e.Tier == 0)
                {
                    Burst(e.X, e.Y, MatColor(Mat.Ice), 5, 0.12f, 24, true);
                    break;
                }
                Burst(e.X, e.Y, Color.FromArgb(255, 230, 200), 4, 0.3f, 14, false);
                Play(e.Mat == Mat.Iron ? Sfx.Clang : Sfx.Hit, 0.3f);
                break;
            case FxKind.Break:
                var c = MatColor(e.Mat);
                Burst(e.X, e.Y, c, 6 + e.Tier * 6, 0.25f + e.Tier * 0.08f, 44, true);
                Burst(e.X, e.Y, Color.White, 2 + e.Tier, 0.4f, 12, false);
                LightAt(e.X, e.Y, 6 + e.Tier * 4, 1, 24);
                if (e.Tier >= 3)
                {
                    shake = Math.Max(shake, 6);
                    freeze = Math.Max(freeze, 2);
                }
                Play(e.Tier switch { 3 => Sfx.Explosion, 2 => Sfx.SmallExplosion, _ => Sfx.Break }, e.Tier == 1 ? 0.4f : 0.5f, e.Mat == Mat.Ice ? 1.35f : 1);
                break;
            case FxKind.Chain:
                bolts.Add(new Lightning(e.X, e.Y, e.X2, e.Y2, random.Next())
                {
                    Life = 14, CoreColor = Color.FromArgb(255, 245, 200), GlowColor = Blast, Forks = 1, Clip = new Rectangle(0, 0, 64, 64),
                });
                Play(Sfx.Zap, 0.35f);
                break;
            case FxKind.Blast:
                LightAt(e.X, e.Y, 20, 1.4f, 30);
                shake = Math.Max(shake, 8);
                Play(Sfx.BigExplosion, 0.5f);
                break;
            case FxKind.ShipDown:
                var sc = ShipColor(e.Owner);
                Burst(e.X, e.Y, sc, 30, 0.45f, 60, false);
                Burst(e.X, e.Y, Color.White, 10, 0.6f, 26, false);
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 1, Grow = 0.5f, Life = 26, Max = 26, Color = sc });
                LightAt(e.X, e.Y, 22, 1.5f, 40);
                shake = Math.Max(shake, 12);
                freeze = Math.Max(freeze, 3);
                Play(Sfx.Die, 0.7f);
                break;
            case FxKind.ShipUp:
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 9, Grow = -0.4f, Life = 20, Max = 20, Color = ShipColor(e.Owner) });
                Play(Sfx.Spawn, 0.4f);
                break;
            case FxKind.Blink:
                var dx = Field.Delta(e.X2 - e.X);
                var dy = Field.Delta(e.Y2 - e.Y);
                for (var i = 0; i < 7; i++)
                    sparks.Add(new Spark { X = e.X + dx * i / 7, Y = e.Y + dy * i / 7, Color = ShipColor(e.Owner), Life = 12 + i * 3, Max = 30 });
                Play(Sfx.Teleport, 0.45f);
                break;
            case FxKind.Breaker:
                LightAt(e.X, e.Y, 40, 1.6f, 48);
                shake = Math.Max(shake, 10);
                freeze = Math.Max(freeze, 3);
                Play(Sfx.BigExplosion, 0.6f);
                Play(Sfx.Thud, 0.8f);
                break;
            case FxKind.OrePick:
                Play(Sfx.Pickup, 0.3f, 0.8f + e.Value * 0.05f);
                break;
            case FxKind.MeterFull:
                Say("BREAKER", e.X, e.Y - 6, Breaker, e.Owner);
                Play(Sfx.PowerUp, 0.5f);
                break;
            case FxKind.Power:
                Say(e.Value switch { 0 => "SPREAD", 1 => "PIERCE", _ => "SHIELD" }, e.X, e.Y - 6, MatColor(Mat.Gem), e.Owner);
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 1, Grow = 0.4f, Life = 18, Max = 18, Color = MatColor(Mat.Gem) });
                Play(Sfx.PowerUp, 0.5f);
                break;
            case FxKind.ShieldPop:
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 2, Grow = 0.4f, Life = 18, Max = 18, Color = ShieldColor });
                Play(Sfx.Hit, 0.5f);
                break;
            case FxKind.Heat:
                Say($"X{e.Value}", e.X, e.Y - 5, HeatColor(e.Value), e.Owner);
                if (e.Value >= 5) Play(Sfx.Combo, 0.4f, 0.8f + e.Value * 0.05f);
                break;
            case FxKind.Plate:
                Burst(e.X, e.Y, MatColor(Mat.Iron), 12, 0.3f, 36, true);
                shake = Math.Max(shake, 3);
                Play(Sfx.Clang, 0.45f);
                break;
            case FxKind.CoreHit:
                Burst(e.X, e.Y, MatColor(Mat.Gem), 6, 0.3f, 20, false);
                LightAt(e.X, e.Y, 14, 1, 16);
                Play(Sfx.HeavyShot, 0.45f);
                break;
            case FxKind.MotherDown:
                Burst(e.X, e.Y, MatColor(Mat.Gem), 60, 0.6f, 80, false);
                Burst(e.X, e.Y, Color.White, 30, 0.75f, 40, false);
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 2, Grow = 0.8f, Life = 40, Max = 40, Color = MatColor(Mat.Gem) });
                LightAt(e.X, e.Y, 50, 2, 60);
                shake = Math.Max(shake, 20);
                freeze = Math.Max(freeze, 5);
                Say("+2500", e.X, e.Y - 3, Gold, e.Owner);
                for (var i = 0; i < 3; i++) Celebrate();
                Play(Sfx.BigExplosion, 0.7f);
                break;
            case FxKind.Spit:
                Play(Sfx.Pop, 0.35f, 0.6f);
                break;
            case FxKind.Swallowed:
                Burst(e.X, e.Y, e.Owner >= 0 ? ShipColor(e.Owner) : MatColor(e.Mat), 10, 0.2f, 30, false);
                Play(Sfx.Drain, 0.35f);
                break;
            case FxKind.ExtraLife:
                Say("1UP", e.X, e.Y - 6, Gold, e.Owner);
                Play(Sfx.ExtraLife, 0.6f);
                break;
            case FxKind.Revive:
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 1, Grow = 0.5f, Life = 22, Max = 22, Color = ShipColor(e.Owner) });
                Say("BACK", e.X, e.Y - 6, ShipColor(e.Owner), 0);
                break;
        }
    }

    /// <summary>The same sound twice within a few ticks plays once: a chain of breaks shouldn't roar.</summary>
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
        if (Field.Dark) lamps.Add(new Lamp { X = x, Y = y, R = r, I = i, Life = life, Max = life });
    }

    /// <summary>Floating words. In the duel, player 2's face their seat.</summary>
    private void Say(string text, float x, float y, Color color, int owner) =>
        words.Add(new Word { Text = text, X = x, Y = y, Life = 50, Color = color, Owner = Duel ? owner : 0 });

    private void Celebrate(float? y = null)
    {
        var shells = new[] { FireworkShell.Peony, FireworkShell.Pistil, FireworkShell.Chrysanthemum, FireworkShell.Ring };
        Color[] cs = { MatColor(Mat.Ice), MatColor(Mat.Gem), Gold, MatColor(Mat.Volt) };
        fireworks.Burst(shells[random.Next(shells.Length)], random.Next(10, 54), y ?? random.Next(10, 40), cs[random.Next(cs.Length)], cs[random.Next(cs.Length)], 0.45f);
    }

    private static Color HeatColor(int heat)
    {
        var t = (heat - 1) / 7f;
        return Color.FromArgb(255, (int)(255 - t * 70), (int)(230 - t * 200));
    }

    private void StepFx()
    {
        fireworks.Update();
        foreach (var b in bolts) b.Update();
        bolts.RemoveAll(b => !b.Active);
        for (var i = sparks.Count - 1; i >= 0; i--)
        {
            var s = sparks[i];
            s.X += s.Vx;
            s.Y += s.Vy;
            s.Vx *= 0.965f;
            s.Vy *= 0.965f;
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
            words[i].Y += words[i].Owner == 1 ? 0.06f : -0.06f;
            if (--words[i].Life <= 0) words.RemoveAt(i);
        }
        if (shake > 0) shake--;
        // Thrust exhaust, warming from white to gold as the heat climbs.
        foreach (var s in Field.Ships)
        {
            if (!s.Alive || !s.Thrusting || tick % 3 != 0) continue;
            var a = s.Angle;
            sparks.Add(new Spark
            {
                X = s.X - MathF.Cos(a) * 2.5f, Y = s.Y - MathF.Sin(a) * 2.5f,
                Vx = -MathF.Cos(a) * 0.3f + ((float)random.NextDouble() - 0.5f) * 0.15f,
                Vy = -MathF.Sin(a) * 0.3f + ((float)random.NextDouble() - 0.5f) * 0.15f,
                Color = HeatColor(s.Heat), Life = 14, Max = 14,
            });
        }
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        Array.Clear(emit);
        Array.Clear(lit);
        if (!Field.Dark)
            foreach (var (x, y, b) in stars)
                Add(emit, x - tick * 0.004f * b, y, Color.FromArgb(140, 150, 190), b * 0.4f);
        if (Field.Well) DrawWell();
        foreach (var r in Field.Rocks) DrawRock(r);
        if (Field.Mother != null) DrawMother(Field.Mother);
        foreach (var b in Field.Beacons) DrawBeacon(b);
        foreach (var o in Field.Ores)
            Add(emit, o.X, o.Y, o.Gem ? MatColor(Mat.Gem) : Gold, o.Life < 120 && tick / 4 % 2 == 0 ? 0.3f : 1);
        foreach (var s in sparks) Add(s.Lit ? lit : emit, s.X, s.Y, s.Color, Math.Min(1, (float)s.Life / s.Max * 1.6f));
        foreach (var b in Field.Shots)
        {
            Add(emit, b.Px, b.Py, ShipColor(b.Owner), 0.5f);
            Add(emit, b.X, b.Y, Color.White, 1);
        }
        foreach (var w in Field.Waves) Circle(emit, w.X, w.Y, w.R, w.Breaker ? Breaker : Blast, 1.1f * (1 - w.R / w.Max));
        foreach (var r in rings) Circle(emit, r.X, r.Y, r.R, r.Color, (float)r.Life / r.Max);
        foreach (var s in Field.Ships) DrawShip(s);
        Compose(display);
        foreach (var b in bolts) b.Draw(display);
        fireworks.Draw(display);
        DrawWords(display);
    }

    private void DrawWell()
    {
        for (var i = 0; i < 30; i++)
        {
            var q = i / 30f * MathF.PI * 2 + tick * 0.025f;
            var rr = 3 + (i * 7 + tick * 0.12f) % 11;
            var a = q + rr * 0.4f;
            Add(emit, Field.WellX + MathF.Cos(a) * rr, Field.WellY + MathF.Sin(a) * rr, Swirl, (1 - rr / 14) * 0.7f);
        }
        Add(emit, Field.WellX, Field.WellY, Color.White, 0.35f);
    }

    private void DrawRock(Rock r)
    {
        var c = MatColor(r.Mat);
        if (r.Mat == Mat.Iron) c = Color.FromArgb(Math.Min(255, c.R + (int)(r.Heat * 40)), Math.Min(255, c.G + (int)(r.Heat * 110)), Math.Min(255, c.B + (int)(r.Heat * 50)));
        var k = 1f;
        if (r.Mat == Mat.Volt) k = 0.75f + 0.25f * MathF.Sin(tick * 0.15f + r.X);
        if (r.Melt is > 0 and < 80) k *= r.Melt / 80f;
        if (r.Flash > 0) c = Color.White;
        var n = r.Verts.Length;
        Span<float> px = stackalloc float[n];
        Span<float> py = stackalloc float[n];
        for (var i = 0; i < n; i++)
        {
            var a = r.Angle + i * MathF.PI * 2 / n;
            px[i] = r.X + MathF.Cos(a) * r.Verts[i];
            py[i] = r.Y + MathF.Sin(a) * r.Verts[i];
        }
        // A faint fill so the outline reads as a solid thing, then the outline.
        var reach = (int)MathF.Ceiling(r.R + 1);
        int cx = (int)MathF.Floor(r.X), cy = (int)MathF.Floor(r.Y);
        for (var y = -reach; y <= reach; y++)
        for (var x = -reach; x <= reach; x++)
            if (Inside(px, py, cx + x + 0.5f, cy + y + 0.5f))
                Add(lit, cx + x, cy + y, c, 0.16f * k);
        for (var i = 0; i < n; i++)
        {
            var j = (i + 1) % n;
            Line(lit, px[i], py[i], px[j], py[j], c, k);
        }
        if (r.Mat == Mat.Gem) Add(emit, r.X, r.Y, Color.FromArgb(255, 200, 255), 0.6f + 0.4f * MathF.Sin(tick * 0.2f));
    }

    private static bool Inside(Span<float> px, Span<float> py, float x, float y)
    {
        var inside = false;
        for (int i = 0, j = px.Length - 1; i < px.Length; j = i++)
            if (py[i] > y != py[j] > y && x < (px[j] - px[i]) * (y - py[i]) / (py[j] - py[i]) + px[i])
                inside = !inside;
        return inside;
    }

    private void DrawMother(Mother m)
    {
        var step = MathF.PI * 2 / Mother.Plates;
        for (var i = 0; i < Mother.Plates; i++)
        {
            if (m.Plate[i] <= 0) continue;
            var c = m.Plate[i] >= 2 ? MatColor(Mat.Iron) : Color.FromArgb(255, 150, 110);
            var a0 = m.Angle + i * step + 0.04f;
            var a1 = a0 + step - 0.08f;
            for (var rr = Mother.ShellIn + 1; rr <= Mother.ShellOut - 0.5f; rr += 1)
            {
                var edge = rr < Mother.ShellIn + 1.5f || rr > Mother.ShellOut - 1.5f;
                for (var k = 0; k <= 8; k++)
                {
                    var a = a0 + (a1 - a0) * k / 8;
                    Add(lit, m.X + MathF.Cos(a) * rr, m.Y + MathF.Sin(a) * rr, c, edge ? 0.9f : 0.25f);
                }
            }
        }
        var core = m.Flash > 0 ? Color.White : MatColor(Mat.Gem);
        var pulse = 0.7f + 0.3f * MathF.Sin(tick * 0.12f);
        for (var y = -4; y <= 4; y++)
        for (var x = -4; x <= 4; x++)
        {
            var d = MathF.Sqrt(x * x + y * y);
            if (d <= 4) Add(emit, m.X + x, m.Y + y, core, (d > 3 ? 1 : 0.3f) * pulse);
        }
        // Core health as a dim arc inside the shell.
        var health = (float)m.Core / m.CoreMax;
        for (var k = 0; k < 24 * health; k++)
        {
            var a = k * MathF.PI * 2 / 24 - MathF.PI / 2;
            Add(emit, m.X + MathF.Cos(a) * 6.5f, m.Y + MathF.Sin(a) * 6.5f, MatColor(Mat.Gem), 0.25f);
        }
        if (Field.Dark && tick % 2 == 0) lamps.Add(new Lamp { X = m.X, Y = m.Y, R = 12, I = 0.5f, Life = 2, Max = 2 });
    }

    private void DrawBeacon(Beacon b)
    {
        var c = ShipColor(b.Ship);
        var k = b.Ticks < 90 && tick / 4 % 2 == 0 ? 0.3f : 0.9f;
        var r = 2 + (tick % 30) / 10f;
        Circle(emit, b.X, b.Y, r, c, k * 0.7f);
        Add(emit, b.X, b.Y, c, k);
        // The time left as a shrinking arc.
        var left = (float)b.Ticks / Field.BeaconTicks;
        for (var i = 0; i < 16 * left; i++)
        {
            var a = i * MathF.PI * 2 / 16 - MathF.PI / 2;
            Add(emit, b.X + MathF.Cos(a) * 5, b.Y + MathF.Sin(a) * 5, c, 0.4f);
        }
    }

    private void DrawShip(Ship s)
    {
        if (!s.Alive) return;
        if (s.Inv > 0 && s.Inv < Field.SpawnInv - 20 && tick / 4 % 2 == 0) return;
        var c = ShipColor(s.Id);
        var a = s.Angle;
        float ca = MathF.Cos(a), sa = MathF.Sin(a);
        (float, float) P(float fwd, float side) => (s.X + ca * fwd - sa * side, s.Y + sa * fwd + ca * side);
        var (nx, ny) = P(3, 0);
        var (lx, ly) = P(-2, -2);
        var (rx, ry) = P(-2, 2);
        var (bx, by) = P(-1, 0);
        Line(emit, nx, ny, lx, ly, c, 1.2f);
        Line(emit, nx, ny, rx, ry, c, 1.2f);
        Line(emit, lx, ly, bx, by, c, 0.9f);
        Line(emit, rx, ry, bx, by, c, 0.9f);
        Add(emit, nx, ny, Color.White, 0.8f);
        if (s.Shield || s.Power != Power.None)
        {
            var rc = s.Shield ? ShieldColor : MatColor(Mat.Gem);
            for (var i = 0; i < 10; i++)
            {
                var q = i / 10f * MathF.PI * 2 + tick * 0.05f;
                Add(emit, s.X + MathF.Cos(q) * 4.5f, s.Y + MathF.Sin(q) * 4.5f, rc, 0.35f);
            }
        }
        if (s.BreakerReady && tick / 10 % 2 == 0) Add(emit, s.X, s.Y, Breaker, 1);
    }

    private void Compose(IDisplay display)
    {
        if (Field.Dark)
        {
            Array.Fill(light, 0.05f);
            foreach (var s in Field.Ships)
            {
                if (!s.Alive) continue;
                Lit(s.X, s.Y, 9, 1);
                for (var i = 1; i < 6; i++) Lit(s.X + MathF.Cos(s.Angle) * i * 4, s.Y + MathF.Sin(s.Angle) * i * 4, 3 + i * 1.2f, 0.45f);
            }
            foreach (var l in lamps) Lit(l.X, l.Y, l.R, l.I * l.Life / l.Max);
        }
        for (var i = 0; i < 64 * 64; i++)
        {
            var k = Field.Dark ? Math.Min(1.3f, light[i]) : 1;
            total[i * 3] = lit[i * 3] * k + emit[i * 3];
            total[i * 3 + 1] = lit[i * 3 + 1] * k + emit[i * 3 + 1];
            total[i * 3 + 2] = lit[i * 3 + 2] * k + emit[i * 3 + 2];
        }
        int sx = shake > 0 ? random.Next(-1, 2) : 0, sy = shake > 0 ? random.Next(-1, 2) : 0;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            int tx = (x - sx + 64) & 63, ty = (y - sy + 64) & 63;
            var i = (ty * 64 + tx) * 3;
            // A little bloom from the four neighbours: the glow of a vector screen.
            int l = (ty * 64 + ((tx + 63) & 63)) * 3, r = (ty * 64 + ((tx + 1) & 63)) * 3;
            int u = (((ty + 63) & 63) * 64 + tx) * 3, d = (((ty + 1) & 63) * 64 + tx) * 3;
            float R = total[i] + (total[l] + total[r] + total[u] + total[d]) * 0.09f;
            float G = total[i + 1] + (total[l + 1] + total[r + 1] + total[u + 1] + total[d + 1]) * 0.09f;
            float B = total[i + 2] + (total[l + 2] + total[r + 2] + total[u + 2] + total[d + 2]) * 0.09f;
            display.SetPixel(x, y, Color.FromArgb((int)Math.Min(255, R), (int)Math.Min(255, G), (int)Math.Min(255, B)));
        }
    }

    private void Lit(float lx, float ly, float r, float k)
    {
        var reach = (int)MathF.Ceiling(r);
        int cx = (int)MathF.Floor(lx), cy = (int)MathF.Floor(ly);
        for (var y = -reach; y <= reach; y++)
        for (var x = -reach; x <= reach; x++)
        {
            var d = MathF.Sqrt(x * x + y * y);
            if (d > r) continue;
            light[(((cy + y) & 63) * 64) + ((cx + x) & 63)] += k * (1 - d / r);
        }
    }

    private void DrawWords(IDisplay display)
    {
        var p2 = new RotatedDisplay(display);
        foreach (var f in words)
        {
            var color = Dim(f.Color, Math.Min(1, f.Life / 20f));
            var w = TinyFont.Width(f.Text);
            var x = (int)Math.Clamp(f.X - w / 2f, 0, 64 - w);
            var y = (int)Math.Clamp(f.Y, 0, 58);
            if (f.Owner == 1) TinyFont.Draw(p2, 63 - x - w + 1, 63 - y - 4, color, f.Text);
            else TinyFont.Draw(display, x, y, color, f.Text);
        }

        if (Duel)
        {
            // Kill pips along each player's own edge, the meter beside them, all facing their seat.
            for (var i = 0; i < 2; i++)
            {
                var seat = i == 0 ? display : p2;
                for (var k = 0; k < Field.DuelTarget; k++) seat.SetPixel(1 + k * 2, 63, k < Field.Ships[i].Kills ? Players[i] : Color.FromArgb(25, 20, 18));
                Meter(seat, Field.Ships[i], 51);
            }
            if (banner > 0)
            {
                var k = Math.Min(1, banner / 25f);
                TinyFont.DrawCentered(display, 32, 44, Dim(Gold, k), "FIRST TO 5");
                TinyFont.DrawCentered(p2, 32, 44, Dim(Gold, k), "FIRST TO 5");
            }
            if (phase == Phase.Ending)
            {
                var winner = Field.Ships[0].Kills >= Field.DuelTarget ? 0 : 1;
                TinyFont.DrawCentered(winner == 0 ? display : p2, 32, 44, Gold, "WIN");
            }
            return;
        }

        var score = Field.TeamScore.ToString();
        TinyFont.Draw(display, 64 - TinyFont.Width(score), 0, Hud, score);
        var lives = mode == ShatterbeltMode.Coop ? Field.TeamLives : Math.Max(0, Field.Ships[0].Lives - 1);
        for (var i = 0; i < Math.Min(lives, 8); i++)
        {
            display.SetPixel(1 + i * 3, 2, Hud);
            display.SetPixel(2 + i * 3, 1, Hud);
            display.SetPixel(2 + i * 3, 2, Hud);
        }
        Meter(display, Field.Ships[0], 1);
        if (mode == ShatterbeltMode.Coop) Meter(display, Field.Ships[1], 51);

        if (banner > 0 && phase == Phase.Play)
        {
            var k = Math.Min(1, banner / 25f);
            var title = Field.Sector.Name;
            TinyFont.DrawCentered(display, 32, 22, Dim(Color.FromArgb(200, 190, 175), k), $"SECTOR {Field.Sector.Number}");
            if (title.Length > 0) TinyFont.DrawCentered(display, 32, 29, Dim(SpecialColor(Field.Sector.Special), k), title);
        }
        if (phase == Phase.Clear)
        {
            var k = Math.Min(1, (ClearTicks - phaseTicks) / 25f);
            TinyFont.DrawCentered(display, 32, 24, Dim(Gold, k), "CLEAR");
            TinyFont.DrawCentered(display, 32, 31, Dim(Gold, k * 0.7f), $"+{clearBonus}");
        }
    }

    /// <summary>The ore meter: twelve pixels along the bottom edge, pulsing gold when the breaker is ready.</summary>
    private void Meter(IDisplay display, Ship s, int x0)
    {
        var full = s.BreakerReady;
        for (var i = 0; i < Field.OreFull; i++)
        {
            var on = i < s.Ore;
            var c = full ? Dim(Breaker, tick / 10 % 2 == 0 ? 0.9f : 0.4f) : on ? Dim(Gold, 0.55f) : Color.FromArgb(22, 16, 6);
            display.SetPixel(x0 + i, 63, c);
        }
    }

    private static Color SpecialColor(Special s) => s switch
    {
        Special.Volatile => MatColor(Mat.Volt),
        Special.Mother => MatColor(Mat.Gem),
        Special.Well => Swirl,
        _ => Color.FromArgb(150, 140, 200),
    };

    // ---------- The glow buffers, wrapping at the edges ----------

    private static void Add(float[] buf, float x, float y, Color c, float k)
    {
        var px = (int)MathF.Floor(x) & 63;
        var py = (int)MathF.Floor(y) & 63;
        var i = (py * 64 + px) * 3;
        buf[i] += c.R * k;
        buf[i + 1] += c.G * k;
        buf[i + 2] += c.B * k;
    }

    private static void Line(float[] buf, float x1, float y1, float x2, float y2, Color c, float k)
    {
        var n = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1)) * 1.4f));
        for (var i = 0; i <= n; i++) Add(buf, x1 + (x2 - x1) * i / n, y1 + (y2 - y1) * i / n, c, k / 1.3f);
    }

    private static void Circle(float[] buf, float x, float y, float r, Color c, float k)
    {
        if (r <= 0 || k <= 0) return;
        var n = Math.Max(8, (int)MathF.Ceiling(r * 6.3f));
        for (var i = 0; i < n; i++)
        {
            var a = i * MathF.PI * 2 / n;
            Add(buf, x + r * MathF.Cos(a), y + r * MathF.Sin(a), c, k);
        }
    }

    private static Color Dim(Color c, float k)
    {
        k = Math.Clamp(k, 0, 1);
        return Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k));
    }
}
