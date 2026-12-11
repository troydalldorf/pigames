using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Sounds;
using Slingwake.Bits;

namespace Slingwake;

public partial class SlingwakeGame
{
    public static Color KindColor(Kind k) => k switch
    {
        Kind.Drone => Color.FromArgb(255, 80, 170),
        Kind.Lancer => Color.FromArgb(255, 150, 40),
        Kind.Bulwark => Color.FromArgb(90, 230, 200),
        Kind.Mine => Color.FromArgb(255, 55, 55),
        Kind.Junk => Color.FromArgb(150, 150, 170),
        Kind.Reeler => Color.FromArgb(180, 120, 255),
        Kind.Post => Color.FromArgb(200, 220, 255),
        Kind.Core => Color.FromArgb(255, 210, 90),
        _ => Color.FromArgb(255, 90, 60),
    };

    private static readonly Color[] Players = { Color.FromArgb(90, 220, 255), Color.FromArgb(160, 255, 90) };
    private static readonly Color Gold = Color.FromArgb(255, 205, 80);
    private static readonly Color HotRope = Color.FromArgb(255, 70, 200);
    private static readonly Color LashRope = Color.FromArgb(255, 190, 80);
    private static readonly Color ReelRope = Color.FromArgb(170, 110, 255);
    private static readonly Color Wall = Color.FromArgb(80, 110, 255);
    private static readonly Color Ion = Color.FromArgb(150, 225, 255);
    private static readonly Color GasColor = Color.FromArgb(120, 60, 200);
    private static readonly Color Hud = Color.FromArgb(110, 115, 150);
    private static readonly Color ShieldColor = Color.FromArgb(170, 225, 255);
    private static readonly Color Overload = Color.FromArgb(255, 90, 200);
    private static readonly Color Beam = Color.FromArgb(255, 60, 50);

    private readonly Fireworks fireworks;
    private readonly List<Spark> sparks = new();
    private readonly List<Ring> rings = new();
    private readonly List<Word> words = new();
    private readonly List<Flare> flares = new();
    private readonly List<Lightning> bolts = new();
    private readonly Dictionary<Sound, int> lastSound = new();
    private readonly (int X, int Y, float B)[] stars = new (int, int, float)[34];
    private readonly float[] emit = new float[64 * 64 * 3];
    private readonly int[] swingSoundAt = new int[2];
    private int shake;

    private sealed class Spark { public float X, Y, Vx, Vy; public int Life, Max; public Color Color; }
    private sealed class Ring { public float X, Y, R, Grow; public int Life, Max; public Color Color; }
    private sealed class Word { public string Text = ""; public float X, Y; public int Life, Owner; public Color Color; }
    private sealed class Flare { public float X, Y, K; public int Life; }

    private Color ShipColor(int id) => Players[Math.Clamp(id, 0, 1)];

    // ---------- Events: effects and sound ----------

    private void OnEvent(Fx e)
    {
        switch (e.Kind)
        {
            case FxKind.Fire:
                Play(Sfx.Shoot, 0.25f);
                break;
            case FxKind.HookOut:
                Play(e.Owner < 0 ? Sfx.EnemyShot : Sfx.Swish, 0.35f, e.Value == 1 ? 1.4f : 1.1f);
                break;
            case FxKind.Latch:
                Burst(e.X, e.Y, e.Owner >= 0 ? ShipColor(e.Owner) : KindColor(Kind.Reeler), 4, 0.25f, 12);
                Play(Sfx.Place, 0.45f);
                if (e.Owner < 0) Say("HOOKED", e.X, e.Y - 5, KindColor(Kind.Reeler), e.Value);
                break;
            case FxKind.Hot:
                Play(Sfx.Pickup, 0.25f, 1.6f);
                break;
            case FxKind.Fling:
                if (e.Value < 0)
                {
                    Play(Sfx.Whoosh, 0.35f);
                    break;
                }
                Burst(e.X, e.Y, Color.White, 3, 0.2f, 10);
                Play(Sfx.Whoosh, 0.45f);
                Play(Sfx.Click, 0.6f, 0.7f);
                break;
            case FxKind.Lash:
                Burst(e.X2, e.Y2, LashRope, 6, 0.3f, 16);
                Say("LASH", e.X2, e.Y2 - 5, LashRope, e.Owner);
                Play(Sfx.Place, 0.5f, 1.3f);
                break;
            case FxKind.Cut:
                Burst(e.X, e.Y, e.Value == 1 ? Ion : Color.White, 8, 0.35f, 16);
                Play(Sfx.Break, 0.4f, 1.3f);
                break;
            case FxKind.Kill:
                if (e.Thing == Kind.Mine) break;
                var kc = KindColor(e.Thing);
                Burst(e.X, e.Y, kc, e.Thing is Kind.Bulwark or Kind.Hunter ? 26 : 12, 0.32f, 44);
                Burst(e.X, e.Y, Color.White, 4, 0.45f, 18);
                if (e.Thing is Kind.Bulwark or Kind.Hunter)
                {
                    shake = Math.Max(shake, 6);
                    freeze = Math.Max(freeze, 3);
                }
                Play(e.Thing is Kind.Bulwark or Kind.Hunter ? Sfx.Explosion : Sfx.SmallExplosion, 0.4f, e.Thing == Kind.Drone ? 1.3f : 1);
                if (e.Value == (int)How.Sling && e.Owner >= 0) Play(Sfx.Hit, 0.35f, 0.8f);
                break;
            case FxKind.Shred:
                flares.Add(new Flare { X = e.X, Y = e.Y, K = 1.6f, Life = 24 });
                Burst(e.X, e.Y, Color.FromArgb(200, 220, 255), 10, 0.4f, 24);
                shake = Math.Max(shake, 5);
                freeze = Math.Max(freeze, e.Thing == Kind.Bulwark ? 4 : 2);
                Play(Sfx.Crash, 0.5f);
                break;
            case FxKind.Blast:
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 1, Grow = 0.55f, Life = (int)(e.Value / 0.55f), Max = (int)(e.Value / 0.55f), Color = Color.FromArgb(255, 130, 70) });
                Burst(e.X, e.Y, Color.FromArgb(255, 200, 120), 16, 0.5f, 30);
                shake = Math.Max(shake, 7);
                Play(Sfx.Explosion, 0.5f);
                break;
            case FxKind.Overload:
                bolts.Add(new Lightning(e.X, e.Y, e.X2, e.Y2, random.Next())
                {
                    Life = 16, CoreColor = Color.FromArgb(255, 220, 250), GlowColor = Overload, Forks = 2, Clip = new Rectangle(0, 0, 64, 64),
                });
                rings.Add(new Ring { X = e.X2, Y = e.Y2, R = 2, Grow = 0.7f, Life = 20, Max = 20, Color = Overload });
                shake = Math.Max(shake, 9);
                freeze = Math.Max(freeze, 3);
                Play(Sfx.Zap, 0.5f);
                Play(Sfx.BigExplosion, 0.5f);
                break;
            case FxKind.ShipDown:
                var sc = ShipColor(e.Owner);
                Burst(e.X, e.Y, sc, 28, 0.42f, 56);
                Burst(e.X, e.Y, Color.White, 10, 0.55f, 26);
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 1, Grow = 0.5f, Life = 24, Max = 24, Color = sc });
                shake = Math.Max(shake, 10);
                freeze = Math.Max(freeze, 3);
                Play(Sfx.Die, 0.7f);
                break;
            case FxKind.ShipUp:
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 9, Grow = -0.4f, Life = 20, Max = 20, Color = ShipColor(e.Owner) });
                Play(Sfx.Spawn, 0.35f);
                break;
            case FxKind.ShieldPop:
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 2, Grow = 0.4f, Life = 16, Max = 16, Color = ShieldColor });
                Play(Sfx.Hurt, 0.45f);
                break;
            case FxKind.ShieldBack:
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 6, Grow = -0.25f, Life = 16, Max = 16, Color = ShieldColor });
                Play(Sfx.Pickup, 0.25f, 0.7f);
                break;
            case FxKind.ScrapPick:
                Play(Sfx.Pickup, 0.25f, 0.8f + e.Value * 0.05f);
                break;
            case FxKind.MeterFull:
                Say("OVERLOAD", e.X, e.Y - 6, Overload, e.Owner);
                Play(Sfx.PowerUp, 0.45f);
                break;
            case FxKind.Heat:
                Say($"X{e.Value}", e.X, e.Y - 5, HeatColor(e.Value), e.Owner);
                if (e.Value >= 4) Play(Sfx.Combo, 0.4f, 0.8f + e.Value * 0.05f);
                break;
            case FxKind.WallHit:
                flares.Add(new Flare { X = e.X, Y = e.Y, K = Math.Min(1.5f, e.Value / 100f), Life = 14 });
                if (e.Value > 30) Play(Sfx.Wall, 0.25f);
                break;
            case FxKind.Spawn:
                Play(Sfx.Pop, 0.2f, 0.7f);
                break;
            case FxKind.VentHit:
                Burst(e.X, e.Y, Color.FromArgb(255, 160, 70), 18, 0.4f, 30);
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 1, Grow = 0.4f, Life = 18, Max = 18, Color = Color.FromArgb(255, 160, 70) });
                shake = Math.Max(shake, 6);
                freeze = Math.Max(freeze, 3);
                Say(e.Value <= 0 ? "VENT OUT" : "+250", e.X, e.Y + 3, Gold, e.Owner);
                Play(Sfx.Clang, 0.5f);
                break;
            case FxKind.CoreHit:
                Burst(e.X, e.Y, Color.FromArgb(255, 90, 90), 5, 0.3f, 16);
                Play(Sfx.HeavyShot, 0.35f);
                break;
            case FxKind.BossDown:
                Burst(e.X, e.Y, Color.FromArgb(255, 140, 80), 70, 0.65f, 80);
                Burst(e.X, e.Y, Color.White, 30, 0.8f, 40);
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 2, Grow = 0.8f, Life = 40, Max = 40, Color = Color.FromArgb(255, 150, 90) });
                shake = Math.Max(shake, 18);
                freeze = Math.Max(freeze, 5);
                Say($"+{e.Value}", e.X, e.Y - 3, Gold, Math.Max(0, e.Owner));
                for (var i = 0; i < 3; i++) Celebrate();
                Play(Sfx.BigExplosion, 0.7f);
                Play(Sfx.Bonus, 0.5f);
                break;
            case FxKind.Orb:
                Play(Sfx.EnemyShot, 0.35f, 0.6f);
                break;
            case FxKind.BeamCut:
                Burst(e.X, e.Y, Beam, 20, 0.45f, 30);
                Say("BEAM DOWN", e.X, e.Y - 6, Beam, Math.Max(0, e.Owner));
                shake = Math.Max(shake, 6);
                Play(Sfx.Zap, 0.5f, 0.7f);
                break;
            case FxKind.Relink:
                Play(e.Value == 1 ? Sfx.Alarm : Sfx.Warning, 0.4f);
                break;
            case FxKind.Fed:
                Burst(e.X, e.Y, Color.FromArgb(255, 120, 60), 20, 0.4f, 30);
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 3, Grow = 0.5f, Life = 20, Max = 20, Color = Color.FromArgb(255, 120, 60) });
                shake = Math.Max(shake, 7);
                freeze = Math.Max(freeze, 3);
                Play(Sfx.Thud, 0.7f);
                Play(Sfx.Explosion, 0.4f, 0.7f);
                break;
            case FxKind.Eaten:
                Play(Sfx.Drain, 0.35f);
                break;
            case FxKind.Saved:
                rings.Add(new Ring { X = e.X, Y = e.Y, R = 1, Grow = 0.5f, Life = 22, Max = 22, Color = ShipColor(e.Owner) });
                Say("SAVED", e.X, e.Y - 6, ShipColor(e.Owner), 0);
                Play(Sfx.ExtraLife, 0.5f);
                break;
            case FxKind.ExtraLife:
                Say("1UP", e.X, e.Y - 6, Gold, e.Owner);
                Play(Sfx.ExtraLife, 0.6f);
                break;
            case FxKind.Goal:
                flares.Add(new Flare { X = e.X, Y = e.Y, K = 2, Life = 40 });
                Burst(e.X, e.Y, ShipColor(e.Owner), 40, 0.6f, 50);
                Celebrate(e.Owner == 0 ? 44 : 20);
                Play(Sfx.Score, 0.7f);
                break;
            case FxKind.Tagged:
                Say("IT!", e.X, e.Y - 6, ShipColor(e.Owner), e.Owner);
                Play(Sfx.Alarm, 0.45f);
                break;
            case FxKind.Fuse:
                Play(e.Value < 240 ? Sfx.Tock : Sfx.TickTock, 0.35f);
                break;
            case FxKind.Clothesline:
                Burst(e.X, e.Y, Color.White, 6, 0.4f, 14);
                Play(Sfx.Break, 0.35f, 1.5f);
                break;
            case FxKind.Swing:
                // The rope's whirr rises in pitch and quickens with speed.
                var v = e.Value / 100f;
                var id = Math.Clamp(e.Owner, 0, 1);
                var every = (int)Math.Clamp(28 - v * 24, 6, 28);
                if (v > 0.15f && tick - swingSoundAt[id] >= every)
                {
                    swingSoundAt[id] = tick;
                    Sfx.Play(Sfx.Swish, Math.Min(0.35f, 0.08f + v * 0.25f), 0.6f + v * 1.2f);
                }
                break;
            case FxKind.Deflect:
                Burst(e.X, e.Y, Color.FromArgb(200, 220, 255), 2, 0.25f, 8);
                if (e.Thing is Kind.Bulwark or Kind.Hunter or Kind.Junk) Play(Sfx.Clang, 0.2f, 1.4f);
                break;
            case FxKind.Miss:
                Play(Sfx.Back, 0.15f);
                break;
            case FxKind.Wave:
                banner = Math.Max(banner, 70);
                Play(Sfx.Warning, 0.3f);
                break;
        }
    }

    /// <summary>The same sound twice within a few ticks plays once: a chain of kills shouldn't roar.</summary>
    private void Play(Sound sound, float gain, float pitch = 1)
    {
        if (lastSound.TryGetValue(sound, out var at) && tick - at < 4) return;
        lastSound[sound] = tick;
        if (pitch == 1) Sfx.PlayVaried(sound, gain);
        else Sfx.Play(sound, gain, pitch);
    }

    private void Burst(float x, float y, Color color, int n, float speed, int life)
    {
        for (var i = 0; i < n; i++)
        {
            var a = random.NextDouble() * Math.PI * 2;
            var v = speed * (0.3f + (float)random.NextDouble());
            sparks.Add(new Spark
            {
                X = x, Y = y, Vx = (float)Math.Cos(a) * v, Vy = (float)Math.Sin(a) * v,
                Color = color, Life = (int)(life * (0.5 + random.NextDouble() * 0.5)), Max = life,
            });
        }
    }

    /// <summary>Floating words. In versus, player 2's face their seat.</summary>
    private void Say(string text, float x, float y, Color color, int owner) =>
        words.Add(new Word { Text = text, X = x, Y = y, Life = 50, Color = color, Owner = Versus ? owner : 0 });

    private void Celebrate(float? y = null)
    {
        var shells = new[] { FireworkShell.Peony, FireworkShell.Pistil, FireworkShell.Chrysanthemum, FireworkShell.Ring };
        Color[] cs = { Players[0], Overload, Gold, KindColor(Kind.Lancer) };
        fireworks.Burst(shells[random.Next(shells.Length)], random.Next(10, 54), y ?? random.Next(10, 40), cs[random.Next(cs.Length)], cs[random.Next(cs.Length)], 0.45f);
    }

    private static Color HeatColor(int heat)
    {
        var t = (heat - 1) / 7f;
        return Color.FromArgb(255, (int)(255 - t * 165), (int)(255 - t * 55));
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
            s.Vx *= 0.96f;
            s.Vy *= 0.96f;
            if (--s.Life <= 0) sparks.RemoveAt(i);
        }
        for (var i = rings.Count - 1; i >= 0; i--)
        {
            rings[i].R += rings[i].Grow;
            if (--rings[i].Life <= 0) rings.RemoveAt(i);
        }
        flares.RemoveAll(f => --f.Life <= 0);
        for (var i = words.Count - 1; i >= 0; i--)
        {
            words[i].Y += words[i].Owner == 1 ? 0.06f : -0.06f;
            if (--words[i].Life <= 0) words.RemoveAt(i);
        }
        if (shake > 0) shake--;
        foreach (var s in Arena.Ships)
        {
            if (!s.Alive || !s.Thrusting || tick % 3 != 0) continue;
            var a = s.Angle;
            sparks.Add(new Spark
            {
                X = s.X - MathF.Cos(a) * 2.2f, Y = s.Y - MathF.Sin(a) * 2.2f,
                Vx = -MathF.Cos(a) * 0.25f + ((float)random.NextDouble() - 0.5f) * 0.15f,
                Vy = -MathF.Sin(a) * 0.25f + ((float)random.NextDouble() - 0.5f) * 0.15f,
                Color = Color.FromArgb(255, 230, 190), Life = 14, Max = 14,
            });
        }
        foreach (var t in Arena.Things)
            if (t.Flung > 0 && tick % 2 == 0)
                sparks.Add(new Spark { X = t.X, Y = t.Y, Color = Color.White, Life = 10, Max = 18 });
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        Array.Clear(emit);
        var f = Arena;
        foreach (var (x, y, b) in stars) Add(x, (y + tick * 0.006f * b) % 62 + 1, Color.FromArgb(130, 140, 200), b * 0.4f);
        if (f.Gas) DrawGas();
        if (f.IonClouds) DrawIonClouds();
        DrawWalls();
        if (f.Maw != null) DrawMaw(f.Maw);
        if (f.Anchor != null) DrawAnchor(f.Anchor);
        if (f.Twins is { Linked: true } tw) DrawBeam(tw);
        foreach (var t in f.Things) DrawThing(t);
        foreach (var o in f.Orbs) Disc(o.X, o.Y, 0.8f, Color.FromArgb(255, 70, 70), 0.9f, 1);
        foreach (var o in f.Scraps) Add(o.X, o.Y, Gold, o.Life < 120 && tick / 4 % 2 == 0 ? 0.3f : 1);
        foreach (var s in sparks) Add(s.X, s.Y, s.Color, Math.Min(1, (float)s.Life / s.Max * 1.6f));
        foreach (var b in f.Shots)
        {
            Add(b.Px, b.Py, ShipColor(b.Owner), 0.5f);
            Add(b.X, b.Y, Color.White, 1);
        }
        foreach (var b in f.Blasts) Circle(b.X, b.Y, b.R, Color.FromArgb(255, 130, 70), 1.1f * (1 - b.R / b.Max));
        foreach (var r in rings) Circle(r.X, r.Y, r.R, r.Color, (float)r.Life / r.Max);
        foreach (var r in f.Ropes) DrawRope(r);
        foreach (var h in f.Hooks) DrawHook(h);
        foreach (var s in f.Ships) DrawShip(s);
        Compose(display);
        foreach (var b in bolts) b.Draw(display);
        fireworks.Draw(display);
        DrawHud(display);
    }

    private void DrawWalls()
    {
        var f = Arena;
        var live = f.WallsLive;
        var warn = f.WallsWarn && tick / 4 % 2 == 0;
        for (var i = 0; i < 64; i++)
        {
            var k = 0.16f + 0.05f * MathF.Sin(i * 0.4f + tick * 0.06f);
            Color c = Wall;
            if (live)
            {
                c = Ion;
                k = 0.55f + 0.2f * MathF.Sin(i * 0.9f + tick * 0.5f);
            }
            else if (warn)
            {
                c = Ion;
                k = 0.35f;
            }
            var top = c;
            var bottom = c;
            if (f.Mode == ArenaMode.Tug)
            {
                // Each player's goal is the far wall: tinted in their colour.
                (top, bottom) = (Players[0], Players[1]);
                k = Math.Max(k, 0.22f);
            }
            Add(i, 0, top, k);
            Add(i, 63, bottom, k);
            if (f.Mode == ArenaMode.Tug && i % 3 == (tick / 10) % 3)
            {
                // The goal lines: get the core over your rival's.
                Add(i, (int)Arena.GoalTop, Players[0], 0.1f);
                Add(i, (int)Arena.GoalBottom, Players[1], 0.1f);
            }
            if (i > 0 && i < 63)
            {
                Add(0, i, c, k);
                Add(63, i, c, k);
            }
        }
        foreach (var fl in flares)
        {
            var a = fl.K * fl.Life / 14f;
            var ex = fl.X < 5 ? 0 : fl.X > 58 ? 63 : -1;
            var ey = fl.Y < 5 ? 0 : fl.Y > 58 ? 63 : -1;
            for (var k = -5; k <= 5; k++)
            {
                var w = a * (1 - MathF.Abs(k) / 6f);
                if (ex >= 0) Add(ex, fl.Y + k, Color.FromArgb(190, 210, 255), w);
                if (ey >= 0) Add(fl.X + k, ey, Color.FromArgb(190, 210, 255), w);
            }
        }
    }

    private void DrawGas()
    {
        for (var y = 1; y < 63; y += 1)
        for (var x = 1; x < 63; x += 1)
        {
            var g = Arena.InGas(x, y);
            if (g <= 0) continue;
            var w = 0.75f + 0.25f * MathF.Sin(x * 0.5f + y * 0.3f + tick * 0.02f);
            Add(x, y, GasColor, Math.Min(0.4f, g * 0.3f * w));
        }
    }

    private void DrawIonClouds()
    {
        foreach (var c in Arena.Clouds)
        {
            var n = (int)(c.R * 6);
            for (var i = 0; i < n; i++)
            {
                var a = i * MathF.PI * 2 / n + tick * 0.01f;
                var r = c.R * (0.85f + 0.15f * MathF.Sin(i * 2.3f + tick * 0.3f));
                Add(c.X + MathF.Cos(a) * r, c.Y + MathF.Sin(a) * r, Ion, (i + tick / 3) % 5 == 0 ? 0.7f : 0.22f);
            }
            for (var i = 0; i < 3; i++)
            {
                var a = (tick * 0.37f + i * 2.1f) % (MathF.PI * 2);
                var r = c.R * 0.5f * ((tick / 5 + i) % 3) / 2f;
                Add(c.X + MathF.Cos(a) * r, c.Y + MathF.Sin(a) * r, Color.White, 0.4f);
            }
        }
    }

    private void DrawThing(Thing t)
    {
        var c = KindColor(t.Kind);
        if (t.Spawn > 0)
        {
            Circle(t.X, t.Y, 1.5f + t.Spawn / 7f, c, 0.6f * (1 - t.Spawn / (float)Arena.SpawnTicks) + 0.15f);
            return;
        }
        var a = 1f;
        var gas = Arena.InGas(t.X, t.Y);
        if (gas > 0.5f && !Arena.Held(t)) a = Math.Max(0.12f, 1 - (gas - 0.5f) * 1.6f);
        if (t.Flash > 0 && t.Flash % 2 == 0) c = Color.White;
        switch (t.Kind)
        {
            case Kind.Drone:
                Disc(t.X, t.Y, 1.2f, c, a, 1);
                Add(t.X, t.Y, Color.FromArgb(255, 220, 240), a * 0.6f);
                break;
            case Kind.Lancer:
            {
                var phase = t.T % 200;
                var tell = t.Dash == 0 && phase > 140;
                var cc = tell && tick / 3 % 2 == 0 ? Color.FromArgb(255, 255, 200) : c;
                var an = t.Dash > 0 || tell ? t.Aim : MathF.Atan2(t.Vy, t.Vx);
                Line(t.X - MathF.Cos(an) * 2, t.Y - MathF.Sin(an) * 2, t.X + MathF.Cos(an) * 2, t.Y + MathF.Sin(an) * 2, cc, 1.3f * a);
                Add(t.X + MathF.Cos(an) * 2, t.Y + MathF.Sin(an) * 2, Color.White, 0.7f * a);
                if (t.Dash > 0)
                    for (var k = 1; k < 5; k++)
                        Add(t.X - t.Vx * k * 2.6f, t.Y - t.Vy * k * 2.6f, c, 0.3f * a * (1 - k / 5f));
                break;
            }
            case Kind.Bulwark:
                Disc(t.X, t.Y, 2.6f, c, a * 0.9f, 0.22f);
                for (var k = -5; k <= 5; k++)
                {
                    var q = t.Angle + k * 0.2f;
                    Add(t.X + MathF.Cos(q) * 3.6f, t.Y + MathF.Sin(q) * 3.6f, Color.FromArgb(200, 255, 250), a);
                }
                break;
            case Kind.Mine:
            {
                if (t.Hot)
                {
                    var left = Arena.Fuse / (float)Arena.HotFuse;
                    var pulse = Arena.Fuse < 240 ? (tick / 3 % 2 == 0 ? 1.4f : 0.5f) : 0.9f;
                    Disc(t.X, t.Y, 1.4f, Color.FromArgb(255, 70, 40), pulse, 1);
                    for (var i = 0; i < 20 * left; i++)
                    {
                        var q = -MathF.PI / 2 + i * MathF.PI * 2 / 20;
                        Add(t.X + MathF.Cos(q) * 3.5f, t.Y + MathF.Sin(q) * 3.5f, Gold, 0.5f);
                    }
                    break;
                }
                var p = t.Arm > 0 ? (t.Arm % 6 < 3 ? 1.3f : 0.4f) : 0.6f + 0.3f * MathF.Sin(tick * 0.1f + t.X);
                Disc(t.X, t.Y, 1, c, a * p, 1);
                for (var k = 0; k < 4; k++)
                {
                    var q = k * MathF.PI / 2 + tick * 0.015f;
                    Add(t.X + MathF.Cos(q) * 2, t.Y + MathF.Sin(q) * 2, c, a * p * 0.7f);
                }
                break;
            }
            case Kind.Junk:
                for (var k = 0; k < 5; k++)
                {
                    var q = t.Angle + k * 1.26f;
                    var q2 = t.Angle + (k + 1) * 1.26f;
                    Line(t.X + MathF.Cos(q) * 2.4f, t.Y + MathF.Sin(q) * 2.4f, t.X + MathF.Cos(q2) * 2.4f, t.Y + MathF.Sin(q2) * 2.4f, c, a * 0.8f);
                }
                Disc(t.X, t.Y, 1.6f, c, a * 0.15f, 1);
                break;
            case Kind.Reeler:
                Disc(t.X, t.Y, 1.5f, c, a * 0.8f, 0.5f);
                Add(t.X, t.Y, Color.White, a * (t.Reload < 40 && tick / 3 % 2 == 0 ? 1 : 0.4f));
                break;
            case Kind.Post:
                Add(t.X, t.Y, Color.White, 0.9f);
                Add(t.X - 1, t.Y, c, 0.5f);
                Add(t.X + 1, t.Y, c, 0.5f);
                Add(t.X, t.Y - 1, c, 0.5f);
                Add(t.X, t.Y + 1, c, 0.5f);
                Circle(t.X, t.Y, 2.6f, c, 0.12f);
                break;
            case Kind.Core:
                Disc(t.X, t.Y, 2.6f, c, 1, 0.3f);
                Add(t.X, t.Y, Color.White, 0.8f);
                break;
            case Kind.Hunter:
            {
                var linked = Arena.Twins is { Linked: true };
                Disc(t.X, t.Y, 2.4f, linked ? Color.FromArgb(150, 60, 50) : c, 1, linked ? 0.3f : 0.5f);
                Add(t.X, t.Y, linked ? Beam : Color.White, 1);
                var hp = t.Hp / 14f;
                for (var i = 0; i < 12 * hp; i++)
                {
                    var q = -MathF.PI / 2 + i * MathF.PI * 2 / 12;
                    Add(t.X + MathF.Cos(q) * 4, t.Y + MathF.Sin(q) * 4, c, 0.25f);
                }
                break;
            }
        }
    }

    private void DrawRope(Rope r)
    {
        if (r.Gone) return;
        var (ax, ay, bx, by) = (r.A.X, r.A.Y, r.B.X, r.B.Y);
        var d = MathF.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
        var taut = Math.Min(1, d / MathF.Max(0.1f, r.Len));
        Color main, bead;
        switch (r.Kind)
        {
            case RopeKind.Lash:
                (main, bead) = (LashRope, Color.FromArgb(255, 240, 200));
                break;
            case RopeKind.Reeler:
                (main, bead) = (ReelRope, Color.FromArgb(230, 210, 255));
                break;
            default:
                var owner = r.Owner >= 0 ? Arena.Ships[r.Owner] : null;
                main = ShipColor(r.Owner);
                bead = owner is { Heat: > 1 } ? HeatColor(owner.Heat) : Color.FromArgb(235, 245, 255);
                // A throw from here would kill: the rope goes magenta and flickers.
                if (r.Hot) (main, bead) = (HotRope, tick / 3 % 2 == 0 ? Color.White : HotRope);
                break;
        }
        var n = Math.Max(2, (int)MathF.Ceiling(d * 1.3f));
        var sag = (1 - taut) * MathF.Min(4, r.Len * 0.3f);
        var nx = d > 0.01f ? -(by - ay) / d : 0;
        var ny = d > 0.01f ? (bx - ax) / d : 0;
        var hum = taut > 0.97f ? 1f : 0.55f;
        for (var i = 0; i <= n; i++)
        {
            var t = (float)i / n;
            var bow = MathF.Sin(t * MathF.PI) * sag;
            var x = ax + (bx - ax) * t + nx * bow;
            var y = ay + (by - ay) * t + ny * bow;
            var isBead = i % 3 == 0;
            var k = hum * (taut > 0.97f ? 0.75f + 0.25f * MathF.Sin(tick * 0.45f + i) : 1);
            Add(x, y, isBead ? bead : main, k * (isBead ? 0.9f : 0.5f));
        }
        if (r.Kind == RopeKind.Lash) Add(bx, by, Color.White, 0.6f);
    }

    private void DrawHook(Hook h)
    {
        if (h.Gone) return;
        var c = h.Kind switch { HookKind.Lash => LashRope, HookKind.Reeler => ReelRope, _ => ShipColor(h.Owner) };
        Line(h.From.X, h.From.Y, h.X, h.Y, c, 0.35f);
        Add(h.X, h.Y, Color.White, 1);
    }

    private void DrawBeam(Twins tw)
    {
        var flick = 0.8f + 0.2f * MathF.Sin(tick * 0.7f);
        Line(tw.A.X, tw.A.Y, tw.B.X, tw.B.Y, Beam, flick);
        Line(tw.A.X, tw.A.Y + 0.5f, tw.B.X, tw.B.Y + 0.5f, Color.FromArgb(255, 200, 180), 0.25f);
    }

    private void DrawAnchor(Anchor a)
    {
        for (var y = -6; y <= 6; y++)
        for (var x = -12; x <= 12; x++)
        {
            var e = x * x / 144f + y * y / 36f;
            if (e > 1) continue;
            Add(a.X + x, a.Y + y, Color.FromArgb(120, 120, 150), e > 0.72f ? 0.75f : 0.15f);
        }
        for (var v = 0; v < 3; v++)
        {
            var (vx, vy) = a.Vent(v);
            var hp = a.Vents[v];
            var c = a.Flash[v] > 0 && a.Flash[v] % 2 == 0 ? Color.White : hp > 0 ? Color.FromArgb(255, 140, 50) : Color.FromArgb(70, 50, 40);
            var p = hp > 0 ? 0.6f + 0.4f * MathF.Sin(tick * 0.12f + v) : 0.4f;
            Disc(vx, vy, 1.4f, c, p, 1);
        }
        var open = a.Open;
        var cc = a.Flash[3] > 0 && a.Flash[3] % 2 == 0 ? Color.White : open ? Color.FromArgb(255, 80, 80) : Color.FromArgb(120, 40, 40);
        Disc(a.X, a.Y, 2.2f, cc, open ? 0.8f + 0.2f * MathF.Sin(tick * 0.2f) : 0.4f, 1);
        if (open)
            for (var i = 0; i < 16 * a.Core / (float)a.CoreMax; i++)
                Add(a.X - 8 + i, a.Y - 4, Color.FromArgb(255, 80, 80), 0.35f);
    }

    private void DrawMaw(Maw m)
    {
        // A slow spiral of debris falling in, round a black mouth ringed with teeth.
        for (var i = 0; i < 36; i++)
        {
            var q = i / 36f * MathF.PI * 2 + tick * 0.02f;
            var rr = 6 + (i * 7 + tick * 0.1f) % 14;
            var a = q + rr * 0.35f;
            Add(m.X + MathF.Cos(a) * rr, m.Y + MathF.Sin(a) * rr, Color.FromArgb(255, 110, 60), (1 - rr / 20) * 0.55f);
        }
        var teeth = m.Flash > 0 && m.Flash % 2 == 0 ? Color.White : Color.FromArgb(255, 150, 80);
        for (var i = 0; i < 14; i++)
        {
            var q = i * MathF.PI * 2 / 14 - tick * 0.03f;
            Add(m.X + MathF.Cos(q) * Maw.MouthR, m.Y + MathF.Sin(q) * Maw.MouthR, teeth, 0.9f);
        }
        for (var i = 0; i < 24 * m.Hp / (float)m.HpMax; i++)
        {
            var q = -MathF.PI / 2 + i * MathF.PI * 2 / 24;
            Add(m.X + MathF.Cos(q) * 7, m.Y + MathF.Sin(q) * 7, Color.FromArgb(255, 80, 60), 0.3f);
        }
    }

    private void DrawShip(Ship s)
    {
        var c = ShipColor(s.Id);
        if (s.Pod > 0)
        {
            var p = s.Pod < 120 && tick / 6 % 2 == 0 ? 0.3f : 1;
            Disc(s.X, s.Y, 1, c, p, 1);
            Add(s.X, s.Y, Color.White, p * 0.6f);
            var left = s.Pod / (float)Arena.PodTicks;
            for (var i = 0; i < 16 * left; i++)
            {
                var q = -MathF.PI / 2 + i * MathF.PI * 2 / 16;
                Add(s.X + MathF.Cos(q) * 3.5f, s.Y + MathF.Sin(q) * 3.5f, c, 0.35f);
            }
            return;
        }
        if (!s.Alive) return;
        if (s.Inv > 0 && s.Inv < Arena.SpawnInv - 20 && tick / 4 % 2 == 0) return;
        var a = s.Angle;
        float ca = MathF.Cos(a), sa = MathF.Sin(a);
        (float, float) P(float fwd, float side) => (s.X + ca * fwd - sa * side, s.Y + sa * fwd + ca * side);
        var (nx, ny) = P(2.6f, 0);
        var (lx, ly) = P(-1.8f, -1.8f);
        var (rx, ry) = P(-1.8f, 1.8f);
        var (bx, by) = P(-0.8f, 0);
        Line(nx, ny, lx, ly, c, 1.2f);
        Line(nx, ny, rx, ry, c, 1.2f);
        Line(lx, ly, bx, by, c, 0.8f);
        Line(rx, ry, bx, by, c, 0.8f);
        Add(nx, ny, Color.White, 0.8f);
        for (var ring = 0; ring < s.Shield; ring++)
            for (var i = 0; i < 8; i++)
            {
                var q = i / 8f * MathF.PI * 2 + tick * 0.05f + ring * 0.4f;
                Add(s.X + MathF.Cos(q) * (3.6f + ring), s.Y + MathF.Sin(q) * (3.6f + ring), ShieldColor, 0.22f);
            }
        if (s.OverloadReady && tick / 10 % 2 == 0) Add(s.X, s.Y, Overload, 1);
        if (s.Cut > 0 && s.Cut % 6 < 3) Circle(s.X, s.Y, 3, Color.White, 0.4f);
        if (s.Flung > 0) Circle(s.X, s.Y, 3.2f, Color.White, 0.3f);
    }

    private void Compose(IDisplay display)
    {
        int sx = shake > 0 ? random.Next(-1, 2) : 0, sy = shake > 0 ? random.Next(-1, 2) : 0;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            int tx = x - sx, ty = y - sy;
            if (tx < 0 || ty < 0 || tx > 63 || ty > 63)
            {
                display.SetPixel(x, y, Color.Black);
                continue;
            }
            var i = (ty * 64 + tx) * 3;
            float r = emit[i], g = emit[i + 1], b = emit[i + 2];
            // A little bloom from the four neighbours.
            Bloom(tx - 1, ty, ref r, ref g, ref b);
            Bloom(tx + 1, ty, ref r, ref g, ref b);
            Bloom(tx, ty - 1, ref r, ref g, ref b);
            Bloom(tx, ty + 1, ref r, ref g, ref b);
            display.SetPixel(x, y, Color.FromArgb((int)Math.Min(255, r), (int)Math.Min(255, g), (int)Math.Min(255, b)));
        }
    }

    private void Bloom(int x, int y, ref float r, ref float g, ref float b)
    {
        if (x < 0 || y < 0 || x > 63 || y > 63) return;
        var j = (y * 64 + x) * 3;
        r += emit[j] * 0.08f;
        g += emit[j + 1] * 0.08f;
        b += emit[j + 2] * 0.08f;
    }

    // ---------- The HUD, pickers and banners ----------

    private void DrawHud(IDisplay display)
    {
        var p2 = new RotatedDisplay(display);
        foreach (var w in words)
        {
            var color = Dim(w.Color, Math.Min(1, w.Life / 20f));
            var width = TinyFont.Width(w.Text);
            var x = (int)Math.Clamp(w.X - width / 2f, 1, 63 - width);
            var y = (int)Math.Clamp(w.Y, 1, 57);
            if (w.Owner == 1) TinyFont.Draw(p2, 63 - x - width + 1, 63 - y - 4, color, w.Text);
            else TinyFont.Draw(display, x, y, color, w.Text);
        }

        if (phase == Phase.Pick)
        {
            DrawList(display, Variants.Select(v => v.Name).ToList(), pickCursor, 38, Players[0]);
            DrawList(p2, Variants.Select(v => v.Name).ToList(), pickCursor, 38, Players[1]);
            return;
        }
        if (phase == Phase.Upgrade)
        {
            DrawUpgrade(display, 0);
            if (Arena.Ships.Length > 1) DrawUpgrade(p2, 1);
            return;
        }

        if (Versus)
        {
            for (var i = 0; i < 2; i++)
            {
                var seat = i == 0 ? display : p2;
                for (var k = 0; k < Arena.Target; k++) seat.SetPixel(2 + k * 2, 63, k < Arena.Ships[i].Kills ? Players[i] : Color.FromArgb(30, 30, 45));
                if (Arena.Mode == ArenaMode.Duel) Meter(seat, Arena.Ships[i], false);
                // Tug's clock: shown for the last half minute, then SUDDEN GOAL on a tie.
                if (Arena.Mode == ArenaMode.Tug && phase == Phase.Play)
                {
                    var left = (Arena.TugLeft + 59) / 60;
                    if (Arena.SuddenGoal) TinyFont.Draw(seat, 40, 59, Dim(Gold, tick / 8 % 2 == 0 ? 0.9f : 0.5f), "GOAL!");
                    else if (left <= 30) TinyFont.Draw(seat, 52, 59, Dim(left <= 10 ? Color.FromArgb(255, 80, 60) : Gold, 0.8f), left.ToString());
                }
            }
            if (banner > 0)
            {
                var k = Math.Min(1, banner / 25f);
                var text = Arena.Mode switch { ArenaMode.Tug => "OVER THEIR LINE", ArenaMode.HotMine => "DON'T HOLD IT", _ => "FIRST TO 5" };
                var head = Arena.Mode switch { ArenaMode.Tug => "TUG", ArenaMode.HotMine => "HOT MINE", _ => "DUEL" };
                TinyFont.DrawCentered(display, 32, 40, Dim(Gold, k), head);
                TinyFont.DrawCentered(display, 32, 47, Dim(Gold, k * 0.7f), text);
                TinyFont.DrawCentered(p2, 32, 40, Dim(Gold, k), head);
                TinyFont.DrawCentered(p2, 32, 47, Dim(Gold, k * 0.7f), text);
            }
            if (phase == Phase.Ending)
            {
                var (a, b) = (Arena.Ships[0].Kills, Arena.Ships[1].Kills);
                if (a == b)
                {
                    TinyFont.DrawCentered(display, 32, 44, Gold, "DRAW");
                    TinyFont.DrawCentered(p2, 32, 44, Gold, "DRAW");
                }
                else TinyFont.DrawCentered(a > b ? display : p2, 32, 44, Gold, "WIN");
            }
            return;
        }

        if (mode == SlingwakeMode.Trials)
        {
            var t = Trial.All[trialIndex];
            var secs = Math.Max(0, phase == Phase.Play ? trialTicks / TicksPerSecond : 0);
            var timer = $"{secs}";
            var over = secs > t.ParSeconds;
            TinyFont.Draw(display, 62 - TinyFont.Width(timer), 1, over ? Color.FromArgb(150, 70, 70) : Hud, timer);
            TinyFont.Draw(display, 2, 1, Hud, $"{trialIndex + 1}/{Trial.All.Length}");
            Meter(display, Arena.Ships[0], false);
            if (banner > 0 && phase == Phase.Play)
            {
                var k = Math.Min(1, banner / 25f);
                TinyFont.DrawCentered(display, 32, 20, Dim(Color.FromArgb(220, 215, 240), k), t.Name);
                if (t.Rule.Length > 0) TinyFont.DrawCentered(display, 32, 27, Dim(Overload, k), t.Rule);
                TinyFont.DrawCentered(display, 32, 34, Dim(Gold, k * 0.8f), $"PAR {t.ParSeconds}S");
            }
            if (phase == Phase.Clear)
            {
                var k = Math.Min(1, (ClearTicks - phaseTicks) / 25f);
                var ok = clearBonus > 0;
                TinyFont.DrawCentered(display, 32, 24, Dim(ok ? Gold : Color.FromArgb(255, 90, 90), k), ok ? "CLEAR" : "FAILED");
                if (ok) TinyFont.DrawCentered(display, 32, 31, Dim(Gold, k * 0.7f), $"+{clearBonus}");
            }
            if (phase == Phase.Ending)
            {
                TinyFont.DrawCentered(display, 32, 22, Gold, "TOTAL");
                TinyFont.DrawCentered(display, 32, 29, Gold, $"{trialTotal}");
            }
            return;
        }

        var score = Arena.TeamScore.ToString();
        TinyFont.Draw(display, 62 - TinyFont.Width(score), 1, Hud, score);
        var lives = mode == SlingwakeMode.Coop ? Arena.TeamLives : Math.Max(0, Arena.Ships[0].Lives - 1);
        for (var i = 0; i < Math.Min(lives, 8); i++)
        {
            display.SetPixel(2 + i * 3, 3, Hud);
            display.SetPixel(3 + i * 3, 2, Hud);
            display.SetPixel(3 + i * 3, 3, Hud);
        }
        Meter(display, Arena.Ships[0], false);
        if (mode == SlingwakeMode.Coop) Meter(display, Arena.Ships[1], true);

        if (banner > 0 && phase == Phase.Play)
        {
            var k = Math.Min(1, banner / 25f);
            var sector = Arena.Sector;
            TinyFont.DrawCentered(display, 32, 22, Dim(Color.FromArgb(210, 210, 235), k), $"SECTOR {sector.Number}");
            var sub = sector.Boss != Boss.None ? sector.BossName : Arena.WaveNumber > 1 ? $"WAVE {Arena.WaveNumber}" : sector.NebulaName;
            TinyFont.DrawCentered(display, 32, 29, Dim(NebulaColor(sector), k), sub);
        }
        if (phase == Phase.Clear)
        {
            var k = Math.Min(1, (ClearTicks - phaseTicks) / 25f);
            TinyFont.DrawCentered(display, 32, 24, Dim(Gold, k), "CLEAR");
            TinyFont.DrawCentered(display, 32, 31, Dim(Gold, k * 0.7f), $"+{clearBonus}");
        }
    }

    private static Color NebulaColor(Sector s) => s.Boss != Boss.None ? Overload : s.Nebula switch
    {
        Nebula.Veil => Color.FromArgb(160, 110, 255),
        Nebula.Ion => Ion,
        _ => Color.FromArgb(255, 140, 60),
    };

    private void DrawList(IDisplay seat, List<string> items, int cursor, int y0, Color color)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var on = i == cursor;
            var c = on ? color : Color.FromArgb(70, 75, 100);
            TinyFont.DrawCentered(seat, 32, y0 + i * 7, c, items[i]);
            if (on && tick / 12 % 2 == 0)
            {
                var w = TinyFont.Width(items[i]);
                TinyFont.Draw(seat, 32 - w / 2 - 6, y0 + i * 7, color, ">");
            }
        }
    }

    private void DrawUpgrade(IDisplay seat, int id)
    {
        var s = Arena.Ships[id];
        if (s.Out || offers[id].Count == 0) return;
        TinyFont.DrawCentered(seat, 32, 34, Dim(Gold, 0.8f), picked[id] ? "READY" : "PICK ONE");
        if (picked[id]) return;
        DrawList(seat, offers[id].Select(UpgradeName).ToList(), upgradeCursor[id], 42, ShipColor(id));
    }

    /// <summary>The scrap meter, drawn in the bottom wall: ten pixels, pulsing magenta when the overload is ready.</summary>
    private void Meter(IDisplay seat, Ship s, bool fromRight)
    {
        for (var i = 0; i < Arena.ScrapFull; i++)
        {
            var on = i < s.Scrap;
            var c = s.OverloadReady ? Dim(Overload, tick / 10 % 2 == 0 ? 0.9f : 0.45f) : on ? Dim(Gold, 0.7f) : Color.FromArgb(25, 25, 40);
            var x = fromRight ? 61 - i * 2 : 2 + i * 2;
            if (Versus) x = 41 + i * 2;
            seat.SetPixel(x, 63, c);
        }
    }

    // ---------- The glow buffer ----------

    private void Add(float x, float y, Color c, float k)
    {
        var px = (int)MathF.Floor(x);
        var py = (int)MathF.Floor(y);
        if (px < 0 || py < 0 || px > 63 || py > 63 || k <= 0) return;
        var i = (py * 64 + px) * 3;
        emit[i] += c.R * k;
        emit[i + 1] += c.G * k;
        emit[i + 2] += c.B * k;
    }

    private void Line(float x1, float y1, float x2, float y2, Color c, float k)
    {
        var n = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1)) * 1.4f));
        for (var i = 0; i <= n; i++) Add(x1 + (x2 - x1) * i / n, y1 + (y2 - y1) * i / n, c, k / 1.3f);
    }

    private void Circle(float x, float y, float r, Color c, float k)
    {
        if (r <= 0 || k <= 0) return;
        var n = Math.Max(8, (int)MathF.Ceiling(r * 6.3f));
        for (var i = 0; i < n; i++)
        {
            var a = i * MathF.PI * 2 / n;
            Add(x + r * MathF.Cos(a), y + r * MathF.Sin(a), c, k);
        }
    }

    private void Disc(float x, float y, float r, Color c, float k, float fill)
    {
        var reach = (int)MathF.Ceiling(r + 1);
        for (var j = -reach; j <= reach; j++)
        for (var i = -reach; i <= reach; i++)
        {
            var px = MathF.Floor(x) + i + 0.5f;
            var py = MathF.Floor(y) + j + 0.5f;
            var d = MathF.Sqrt((px - x) * (px - x) + (py - y) * (py - y));
            if (d <= r) Add(px, py, c, (d > r - 1 ? 1 : fill) * k);
        }
    }

    private static Color Dim(Color c, float k)
    {
        k = Math.Clamp(k, 0, 1);
        return Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k));
    }
}
