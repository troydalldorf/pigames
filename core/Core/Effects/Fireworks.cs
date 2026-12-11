using System.Drawing;

using Core.Display;
using Core.Fonts;

namespace Core.Effects;

/// <summary>What a firework shell bursts into.</summary>
public enum FireworkShell
{
    /// <summary>A round burst of coloured stars.</summary>
    Peony,
    /// <summary>A round burst whose stars leave gold tails.</summary>
    Chrysanthemum,
    /// <summary>A flat ring, tilted in 3D, with a small core.</summary>
    Ring,
    /// <summary>A few comets that each split into four, crossing.</summary>
    Crossette,
    /// <summary>Thick gold arms with heavy tails, like a palm tree.</summary>
    Palm,
    /// <summary>Silver glitter that crackles and strobes.</summary>
    Strobe,
    /// <summary>A peony with a core of a second colour.</summary>
    Pistil,
    /// <summary>Long-lived gold that droops like a willow.</summary>
    Willow,
    /// <summary>A white bang: a sharp flash, short stars and hanging crackle.</summary>
    Salute,
}


/// <summary>
/// Fireworks for any game: shells, rockets that fly up and burst, shapes, glitter writing, smoke
/// and sky flashes. Sparks are splatted, smoothly between pixels, into a glow buffer that fades a
/// little every step, so everything that moves leaves a trail the way a hot spark does on the eye.
/// Sparks burn white-hot, cool to their colour, then fade and (some) twinkle out.
///
/// Quick use: <c>fireworks.Celebrate(8)</c> (or <c>Burst(x, y)</c>) when something good happens, call
/// <see cref="Update"/> every step and <see cref="Draw"/> after drawing your scene; it paints only where
/// there's light. A game that draws its own sky can instead ask <see cref="Light"/> for each pixel, which
/// adds the flash and the lit smoke too (Skyburst does this).
///
/// Tuned for 60 steps a second: a game stepping at 30 calls <see cref="Update"/> twice per step.
/// Coordinates are pixels of the area given to the constructor, offset by <see cref="OffsetX"/>/<see cref="OffsetY"/> when drawn.
/// </summary>
public class Fireworks : IGameElement
{
    private const float GlowDecay = 0.74f;
    private const int MaxSparks = 2400, MaxSmoke = 26;

    [Flags]
    private enum Fx { None = 0, Embers = 1, Twinkle = 2, Crackle = 4, Split = 8, Hot = 16, Heavy = 32, Glitter = 64 }

    private class Spark
    {
        public float X, Y, Vx, Vy, Drag, Gravity, Bright;
        public float R, G, B, R2, G2, B2;
        public int Life, Max, SplitAt;
        public Fx Fx;
    }

    private class Smoke
    {
        public float X, Y, Radius, Vx;
        public int Life, Max;
    }

    private readonly float[] glow;
    private readonly List<Spark> sparks = new();
    private readonly List<Spark> born = new();
    private readonly List<Smoke> smoke = new();
    private readonly Random random;
    private float wind;

    /// <param name="width">Width of the area, in pixels.</param>
    /// <param name="height">Height of the area, in pixels.</param>
    /// <param name="scale">Shell size: 1 suits a 64-pixel screen; use less on a smaller area.</param>
    public Fireworks(int width = 64, int height = 64, Random? random = null, float scale = 1)
    {
        Width = width;
        Height = height;
        Scale = scale;
        this.random = random ?? new Random();
        glow = new float[width * height * 3];
        wind = 0.012f + (float)this.random.NextDouble() * 0.01f;
    }

    public int Width { get; }
    public int Height { get; }
    /// <summary>Where (0, 0) of this area lands on the display, for <see cref="Draw"/>.</summary>
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }
    /// <summary>How bright <see cref="Draw"/> paints, 0..1: turn it down behind text that must stay readable.</summary>
    public float Brightness { get; set; } = 1;
    /// <summary>True while anything is still in the air or glowing.</summary>
    public bool Active => sparks.Count + born.Count + rockets.Count + queued.Count > 0 || FlashR + FlashG + FlashB > 0.01f;
    /// <summary>Shell size: 1 on the full screen, less on a half.</summary>
    public float Scale { get; }
    public int SparkCount => sparks.Count;
    /// <summary>Shells burst so far, rockets included: a game can watch it to time a sound.</summary>
    public int BurstCount { get; private set; }
    /// <summary>The whole sky's flash, 0..1 per channel, fading every tick.</summary>
    public float FlashR, FlashG, FlashB;

    // ---------- Shells ----------

    /// <summary>Bursts a shell of the given kind at (x, y). Size 1 is a full shell; 0.5 a small one.</summary>
    public void Burst(FireworkShell kind, float x, float y, Color main, Color second, float size)
    {
        BurstCount++;
        size *= Scale;
        var radius = 19 * size;
        switch (kind)
        {
            case FireworkShell.Peony:
                Sphere(x, y, Count(70, size), radius, main, main, life: 50, drag: 0.95f, fx: Fx.Hot | Fx.Twinkle);
                break;
            case FireworkShell.Chrysanthemum:
                Sphere(x, y, Count(60, size), radius, main, Gold, life: 60, drag: 0.95f, fx: Fx.Hot | Fx.Embers);
                break;
            case FireworkShell.Pistil:
                Sphere(x, y, Count(60, size), radius, main, main, life: 52, drag: 0.95f, fx: Fx.Hot);
                Sphere(x, y, Count(26, size), radius * 0.42f, second, second, life: 44, drag: 0.94f, fx: Fx.Hot | Fx.Twinkle);
                break;
            case FireworkShell.Ring:
            {
                var tilt = (float)random.NextDouble() * 1.2f;
                var turn = (float)random.NextDouble() * MathF.PI;
                var n = Count(44, size);
                for (var i = 0; i < n; i++)
                {
                    var a = i * MathF.Tau / n;
                    var px = MathF.Cos(a);
                    var py = MathF.Sin(a) * MathF.Cos(tilt);
                    var (rx, ry) = (px * MathF.Cos(turn) - py * MathF.Sin(turn), px * MathF.Sin(turn) + py * MathF.Cos(turn));
                    Add(x, y, rx * radius * 0.05f, ry * radius * 0.05f, main, main, 55, 0.95f, 0.008f, Fx.Hot | Fx.Twinkle);
                }
                Sphere(x, y, Count(14, size), radius * 0.25f, second, second, life: 40, drag: 0.93f, fx: Fx.Hot);
                break;
            }
            case FireworkShell.Crossette:
            {
                var n = 7 + (int)(size * 3);
                var turn = (float)random.NextDouble() * MathF.Tau;
                for (var i = 0; i < n; i++)
                {
                    var a = turn + i * MathF.Tau / n;
                    var s = Add(x, y, MathF.Cos(a) * radius * 0.036f, MathF.Sin(a) * radius * 0.036f, main, main, 52, 0.965f, 0.008f, Fx.Hot | Fx.Embers | Fx.Split);
                    s.SplitAt = 30 + random.Next(4);
                    (s.R2, s.G2, s.B2) = (second.R / 255f, second.G / 255f, second.B / 255f);
                    s.Bright = 1.3f;
                }
                break;
            }
            case FireworkShell.Palm:
            {
                var n = 6 + (int)(size * 2);
                for (var i = 0; i < n; i++)
                {
                    var a = -MathF.PI / 2 + (i - (n - 1) / 2f) * 0.9f + ((float)random.NextDouble() - 0.5f) * 0.3f;
                    var s = Add(x, y, MathF.Cos(a) * radius * 0.05f, MathF.Sin(a) * radius * 0.05f, Gold, main, 80, 0.955f, 0.016f, Fx.Heavy | Fx.Embers);
                    s.Bright = 1.6f;
                }
                Sphere(x, y, Count(16, size), radius * 0.3f, main, main, life: 36, drag: 0.92f, fx: Fx.Hot);
                break;
            }
            case FireworkShell.Strobe:
                Sphere(x, y, Count(55, size), radius * 0.9f, Silver, main, life: 90, drag: 0.94f, fx: Fx.Crackle | Fx.Twinkle, gravity: 0.006f);
                break;
            case FireworkShell.Willow:
                Sphere(x, y, Count(70, size), radius * 1.05f, Gold, main, life: 140, drag: 0.93f, fx: Fx.Embers | Fx.Twinkle, gravity: 0.018f);
                Sphere(x, y, Count(14, size), radius * 0.35f, main, main, life: 40, drag: 0.92f, fx: Fx.Hot);
                break;
            case FireworkShell.Salute:
                Sphere(x, y, Count(40, size), radius * 0.9f, Color.White, Silver, life: 16, drag: 0.86f, fx: Fx.Hot);
                Sphere(x, y, Count(30, size), radius * 0.5f, Silver, Silver, life: 70, drag: 0.9f, fx: Fx.Crackle | Fx.Twinkle, gravity: 0.004f);
                Flash(Color.White, 0.42f);
                Puff(x, y, size * 1.2f);
                return;
        }
        Flash(main, kind == FireworkShell.Willow ? 0.1f : 0.16f * Math.Min(1.2f, size));
        Puff(x, y, size);
    }

    /// <summary>A shape shell: the sparks fly out keeping the outline. Points are on a unit-ish shape.</summary>
    public void Shape(IEnumerable<(float X, float Y)> outline, float x, float y, Color color, float size)
    {
        BurstCount++;
        size *= Scale;
        foreach (var (px, py) in outline)
            Add(x, y, px * size * 0.85f, py * size * 0.85f, color, color, 70, 0.95f, 0.004f, Fx.Hot | Fx.Twinkle);
        Sphere(x, y, Count(20, size), 5 * size, Color.White, color, life: 30, drag: 0.9f, fx: Fx.Hot);
        Flash(color, 0.2f);
        Puff(x, y, size);
    }

    /// <summary>Glitter that hangs where it's put (it barely drifts) and twinkles: for words and numbers in the sky.</summary>
    public void Glitter(float x, float y, Color color, int life)
    {
        var s = Add(x + ((float)random.NextDouble() - 0.5f) * 0.3f, y, ((float)random.NextDouble() - 0.5f) * 0.01f, 0.006f, color, color, life, 1f, 0, Fx.Twinkle | Fx.Glitter);
        s.Bright = 0.55f;
    }

    /// <summary>A willow still pouring while its hold is held: gold drips from under the burst.</summary>
    public void Cascade(float x, float y, float spread)
    {
        spread *= Scale;
        for (var i = 0; i < 2; i++)
        {
            var s = Add(x + ((float)random.NextDouble() - 0.5f) * spread, y + (float)random.NextDouble() * 4,
                ((float)random.NextDouble() - 0.5f) * 0.15f, 0.1f + (float)random.NextDouble() * 0.2f, Gold, Ember, 70, 0.97f, 0.012f, Fx.Twinkle);
            s.Bright = 0.8f;
        }
    }

    /// <summary>The sparks a rising rocket leaves behind it.</summary>
    public void Trail(float x, float y, Color color, bool thick)
    {
        var s = Add(x + ((float)random.NextDouble() - 0.5f) * 0.6f, y + 0.5f, ((float)random.NextDouble() - 0.5f) * 0.12f, 0.08f + (float)random.NextDouble() * 0.12f,
            color, Ember, thick ? 18 : 11, 0.94f, 0.01f, Fx.None);
        s.Bright = thick ? 0.7f : 0.45f;
    }

    /// <summary>A rocket that wasn't fired in time: it sputters out and drops a few dull embers.</summary>
    public void Dud(float x, float y)
    {
        for (var i = 0; i < 7; i++)
        {
            var s = Add(x, y, ((float)random.NextDouble() - 0.5f) * 0.5f, (float)random.NextDouble() * 0.3f - 0.15f, Ember, Ember, 30 + random.Next(20), 0.96f, 0.03f, Fx.None);
            s.Bright = 0.6f;
        }
        Puff(x, y, 0.4f);
    }

    /// <summary>A button pressed with nothing to fire: a little spit of sparks from the mortar.</summary>
    public void Fizzle(float x, float y, Color color)
    {
        for (var i = 0; i < 6; i++)
        {
            var s = Add(x, y, ((float)random.NextDouble() - 0.5f) * 0.6f, -0.3f - (float)random.NextDouble() * 0.5f, color, Ember, 16, 0.92f, 0.03f, Fx.None);
            s.Bright = 0.7f;
        }
    }

    public void Flash(Color color, float strength)
    {
        FlashR = Math.Min(0.45f, FlashR + color.R / 255f * strength);
        FlashG = Math.Min(0.45f, FlashG + color.G / 255f * strength);
        FlashB = Math.Min(0.45f, FlashB + color.B / 255f * strength);
    }

    private void Puff(float x, float y, float size)
    {
        for (var i = 0; i < 2; i++)
        {
            if (smoke.Count >= MaxSmoke) smoke.RemoveAt(0);
            var life = 300 + random.Next(200);
            smoke.Add(new Smoke
            {
                X = x + ((float)random.NextDouble() - 0.5f) * 8 * size, Y = y + ((float)random.NextDouble() - 0.3f) * 6 * size,
                Radius = (4 + (float)random.NextDouble() * 4) * Math.Max(0.5f, size), Vx = wind * (0.6f + (float)random.NextDouble()), Life = life, Max = life,
            });
        }
    }

    private int Count(int full, float size) => Math.Max(8, (int)(full * Math.Clamp(size * size * 1.1f, 0.3f, 1.4f)));

    private void Sphere(float x, float y, int count, float radius, Color main, Color second, int life, float drag, Fx fx, float gravity = 0.01f)
    {
        var speed = radius * (1 - drag);
        for (var i = 0; i < count; i++)
        {
            // A point on a sphere seen from the side: the shell is round, not a flat disc.
            var z = (float)random.NextDouble() * 2 - 1;
            var a = (float)random.NextDouble() * MathF.Tau;
            var r = MathF.Sqrt(1 - z * z);
            var jitter = 0.92f + (float)random.NextDouble() * 0.16f;
            Add(x, y, MathF.Cos(a) * r * speed * jitter, MathF.Sin(a) * r * speed * jitter, main, second, life - random.Next(life / 4 + 1), drag, gravity, fx);
        }
    }

    private Spark Add(float x, float y, float vx, float vy, Color main, Color second, int life, float drag, float gravity, Fx fx)
    {
        var s = new Spark
        {
            X = x, Y = y, Vx = vx, Vy = vy, Drag = drag, Gravity = gravity, Life = life, Max = life, Fx = fx, Bright = 1,
            R = main.R / 255f, G = main.G / 255f, B = main.B / 255f, R2 = second.R / 255f, G2 = second.G / 255f, B2 = second.B / 255f,
        };
        if (sparks.Count + born.Count < MaxSparks || (fx & Fx.Glitter) != 0) born.Add(s);
        return s;
    }

    // ---------- Rockets and quick shows ----------

    private class Rocket
    {
        public float X0, Y0, X1, Y1, Size;
        public int Age, Flight;
        public FireworkShell Shell;
        public Color Main, Second;
    }

    private readonly List<Rocket> rockets = new();
    private readonly List<(int Delay, Rocket Rocket)> queued = new();

    /// <summary>
    /// Fires a rocket from (fromX, fromY) that climbs, slowing, to (toX, toY) over <paramref name="flightTicks"/>
    /// steps, leaving sparks behind it, then bursts.
    /// </summary>
    public void Launch(float fromX, float fromY, float toX, float toY, FireworkShell shell, Color main, Color second, float size = 1, int flightTicks = 50) =>
        rockets.Add(new Rocket { X0 = fromX, Y0 = fromY, X1 = toX, Y1 = toY, Shell = shell, Main = main, Second = second, Size = size, Flight = Math.Max(1, flightTicks) });

    /// <summary>A rocket from the bottom edge to (toX, toY), with a random shell and colours.</summary>
    public void Launch(float toX, float toY, float size = 1, Color[]? colors = null)
    {
        var (shell, main, second) = RandomShell(colors);
        Launch(toX + ((float)random.NextDouble() - 0.5f) * Width * 0.2f, Height - 1, toX, toY, shell, main, second, size, 40 + random.Next(20));
    }

    /// <summary>A shell of a random kind and colour bursting at (x, y) right away.</summary>
    public void Burst(float x, float y, float size = 1)
    {
        var (shell, main, second) = RandomShell();
        Burst(shell, x, y, main, second, size);
    }

    /// <summary>
    /// A little show: <paramref name="count"/> rockets with random shells, launched over
    /// <paramref name="overTicks"/> steps to points across the upper part of the area. For wins, records, level ends.
    /// </summary>
    /// <param name="colors">Shell colours to pick from (a winner's colours, say); null for the full palette.</param>
    public void Celebrate(int count = 8, int overTicks = 120, float size = 0.8f, Color[]? colors = null)
    {
        for (var i = 0; i < count; i++)
        {
            var (shell, main, second) = RandomShell(colors);
            var toX = Width * (0.15f + (float)random.NextDouble() * 0.7f);
            var toY = Height * (0.15f + (float)random.NextDouble() * 0.35f);
            var r = new Rocket
            {
                X0 = toX + ((float)random.NextDouble() - 0.5f) * Width * 0.2f, Y0 = Height - 1, X1 = toX, Y1 = toY, Shell = shell, Main = main, Second = second,
                Size = size * (0.8f + (float)random.NextDouble() * 0.4f), Flight = 35 + random.Next(20),
            };
            queued.Add((count == 1 ? 0 : i * overTicks / count + random.Next(Math.Max(1, overTicks / count / 2)), r));
        }
    }

    /// <summary>Writes text in glitter that hangs and sparkles for <paramref name="life"/> steps, centred on x, top at y.</summary>
    public void Write(string text, float centerX, float y, Color color, int scale = 1, int life = 180)
    {
        var mask = new Mask();
        TinyFont.Draw(mask, 0, 0, color, text, scale);
        var left = centerX - TinyFont.Width(text, scale) / 2f;
        foreach (var (mx, my) in mask.Lit) Glitter(left + mx + 0.5f, y + my + 0.5f, color, life);
    }

    /// <summary>Random shell colours: a bright main colour and white, gold or a second colour.</summary>
    public (FireworkShell Shell, Color Main, Color Second) RandomShell(Color[]? colors = null)
    {
        var shells = new[] { FireworkShell.Peony, FireworkShell.Chrysanthemum, FireworkShell.Ring, FireworkShell.Crossette, FireworkShell.Palm, FireworkShell.Pistil, FireworkShell.Strobe, FireworkShell.Willow };
        var set = colors is { Length: > 0 } ? colors : Palette;
        var main = set[random.Next(set.Length)];
        var second = random.Next(3) switch { 0 => Color.White, 1 => Gold, _ => set[random.Next(set.Length)] };
        return (shells[random.Next(shells.Length)], main, second);
    }

    private void StepRockets()
    {
        for (var i = queued.Count - 1; i >= 0; i--)
        {
            var (delay, rocket) = queued[i];
            if (delay <= 0)
            {
                rockets.Add(rocket);
                queued.RemoveAt(i);
            }
            else queued[i] = (delay - 1, rocket);
        }
        foreach (var r in rockets)
        {
            r.Age++;
            var t = Math.Min(1, r.Age / (float)r.Flight);
            var ease = 1 - (1 - t) * (1 - t);
            var x = r.X0 + (r.X1 - r.X0) * t;
            var y = r.Y0 + (r.Y1 - r.Y0) * ease;
            Trail(x, y, r.Main, false);
            var head = Add(x, y, 0, 0, Color.White, r.Main, 2, 1, 0, Fx.None);
            head.Bright = 1.4f;
            if (r.Age >= r.Flight) Burst(r.Shell, r.X1, r.Y1, r.Main, r.Second, r.Size);
        }
        rockets.RemoveAll(r => r.Age >= r.Flight);
    }

    private double clockLast = double.NaN, clockCarry;

    /// <summary>
    /// For screens that aren't stepped at a fixed rate: give the time now, in milliseconds, and it
    /// runs as many 60-a-second steps as have passed (at most 15, after a stall), so the fireworks
    /// move at the same speed however fast the frames come.
    /// </summary>
    public void Advance(double nowMs)
    {
        if (double.IsNaN(clockLast)) clockLast = nowMs;
        clockCarry += Math.Clamp(nowMs - clockLast, 0, 250);
        clockLast = nowMs;
        var steps = (int)(clockCarry / (1000.0 / 60));
        clockCarry -= steps * (1000.0 / 60);
        for (var i = 0; i < Math.Min(steps, 15); i++) Update();
    }

    /// <summary>Clears the sky: every spark, rocket, puff of smoke and flash.</summary>
    public void Reset()
    {
        sparks.Clear();
        born.Clear();
        smoke.Clear();
        rockets.Clear();
        queued.Clear();
        Array.Clear(glow);
        FlashR = FlashG = FlashB = 0;
        clockLast = double.NaN;
        clockCarry = 0;
    }

    /// <summary>Points round a heart, about 1 across, for <see cref="Shape"/>.</summary>
    public static readonly (float X, float Y)[] HeartOutline = Enumerable.Range(0, 44).Select(i =>
    {
        var t = i * MathF.Tau / 44;
        var x = 16 * MathF.Pow(MathF.Sin(t), 3);
        var y = -(13 * MathF.Cos(t) - 5 * MathF.Cos(2 * t) - 2 * MathF.Cos(3 * t) - MathF.Cos(4 * t));
        return (x / 17f, y / 17f);
    }).ToArray();

    /// <summary>Points round a five-pointed star, about 1 across, for <see cref="Shape"/>.</summary>
    public static readonly (float X, float Y)[] StarOutline = Enumerable.Range(0, 10).SelectMany(i =>
    {
        float R(int k) => k % 2 == 0 ? 1f : 0.42f;
        float A(int k) => -MathF.PI / 2 + k * MathF.PI / 5;
        var (ax, ay) = (MathF.Cos(A(i)) * R(i), MathF.Sin(A(i)) * R(i));
        var (bx, by) = (MathF.Cos(A(i + 1)) * R(i + 1), MathF.Sin(A(i + 1)) * R(i + 1));
        return Enumerable.Range(0, 5).Select(s => (ax + (bx - ax) * s / 5f, ay + (by - ay) * s / 5f));
    }).ToArray();

    /// <summary>Points round a circle, for a smiley or a ring shape.</summary>
    public static readonly (float X, float Y)[] CircleOutline = Enumerable.Range(0, 36).Select(i => (MathF.Cos(i * MathF.Tau / 36), MathF.Sin(i * MathF.Tau / 36))).ToArray();

    // ---------- Stepping ----------

    public void Update()
    {
        StepRockets();
        for (var i = 0; i < glow.Length; i++) glow[i] *= GlowDecay;
        FlashR *= 0.86f;
        FlashG *= 0.86f;
        FlashB *= 0.86f;

        sparks.AddRange(born);
        born.Clear();
        foreach (var s in sparks)
        {
            s.Vx *= s.Drag;
            s.Vy = s.Vy * s.Drag + s.Gravity;
            s.X += s.Vx;
            s.Y += s.Vy;
            s.Life--;
            var age = 1 - s.Life / (float)s.Max;

            if ((s.Fx & Fx.Split) != 0 && s.Max - s.Life == s.SplitAt)
            {
                // A crossette comet breaks into four, crossing its own path.
                var heading = MathF.Atan2(s.Vy, s.Vx);
                for (var k = 0; k < 4; k++)
                {
                    var a = heading + MathF.PI / 4 + k * MathF.PI / 2;
                    var c = Add(s.X, s.Y, MathF.Cos(a) * 0.45f * Scale, MathF.Sin(a) * 0.45f * Scale, Color.FromArgb((int)(s.R2 * 255), (int)(s.G2 * 255), (int)(s.B2 * 255)), Color.White,
                        26, 0.94f, 0.01f, Fx.Hot | Fx.Twinkle);
                    c.Bright = 1.1f;
                }
                s.Life = 0;
                continue;
            }
            if ((s.Fx & Fx.Embers) != 0 && age < 0.8f && random.NextDouble() < ((s.Fx & Fx.Heavy) != 0 ? 0.9 : 0.45))
            {
                var e = Add(s.X, s.Y, 0, 0.02f, Color.FromArgb((int)(s.R2 * 255), (int)(s.G2 * 255), (int)(s.B2 * 255)), Ember, (s.Fx & Fx.Heavy) != 0 ? 26 : 18, 0.9f, 0.012f, Fx.None);
                e.Bright = 0.32f;
            }
            if ((s.Fx & Fx.Crackle) != 0 && s.Life == 0) Pop(s.X, s.Y);
            Splat(s, age);
        }
        sparks.RemoveAll(s => s.Life <= 0 || s.Y > Height + 2 || s.X < -4 || s.X > Width + 4);

        foreach (var p in smoke)
        {
            p.X += p.Vx;
            p.Y -= 0.004f;
            p.Radius += 0.006f;
            p.Life--;
        }
        smoke.RemoveAll(p => p.Life <= 0);
    }

    /// <summary>The end of a crackle star: a pinprick of white that's gone next tick.</summary>
    private void Pop(float x, float y)
    {
        var i = Index((int)MathF.Round(x), (int)MathF.Round(y));
        if (i < 0) return;
        glow[i] += 1.4f;
        glow[i + 1] += 1.4f;
        glow[i + 2] += 1.3f;
    }

    private void Splat(Spark s, float age)
    {
        // Colour: white-hot at first, then its own colour, fading over the last third; the second
        // colour shows through as it cools (a gold-tipped star goes gold, an ember goes red).
        float r, g, b;
        var hot = (s.Fx & Fx.Hot) != 0 ? Math.Clamp(1 - age * 6, 0, 1) : 0;
        var cool = Math.Clamp((age - 0.55f) / 0.45f, 0, 1);
        r = s.R + (s.R2 - s.R) * cool * 0.6f;
        g = s.G + (s.G2 - s.G) * cool * 0.6f;
        b = s.B + (s.B2 - s.B) * cool * 0.6f;
        r += (1 - r) * hot;
        g += (1 - g) * hot;
        b += (1 - b) * hot;
        var fade = age < 0.6f ? 1 : 1 - (age - 0.6f) / 0.4f * 0.9f;
        if ((s.Fx & Fx.Twinkle) != 0 && age > 0.5f && random.Next(3) == 0) fade *= 0.1f;
        // Glitter sparkles all its life: mostly gold, now and then a white glint.
        if ((s.Fx & Fx.Glitter) != 0)
        {
            var roll = random.Next(12);
            if (roll == 0) (r, g, b, fade) = (1, 1, 1, fade * 2.2f);
            else if (roll < 3) fade *= 0.2f;
        }
        var k = 0.29f * fade * s.Bright;

        var fx = s.X - 0.5f;
        var fy = s.Y - 0.5f;
        var x0 = (int)MathF.Floor(fx);
        var y0 = (int)MathF.Floor(fy);
        var tx = fx - x0;
        var ty = fy - y0;
        Add(x0, y0, (1 - tx) * (1 - ty) * k, r, g, b);
        Add(x0 + 1, y0, tx * (1 - ty) * k, r, g, b);
        Add(x0, y0 + 1, (1 - tx) * ty * k, r, g, b);
        Add(x0 + 1, y0 + 1, tx * ty * k, r, g, b);
    }

    private void Add(int x, int y, float w, float r, float g, float b)
    {
        var i = Index(x, y);
        if (i < 0) return;
        glow[i] += r * w;
        glow[i + 1] += g * w;
        glow[i + 2] += b * w;
    }

    private int Index(int x, int y) => x < 0 || y < 0 || x >= Width || y >= Height ? -1 : (y * Width + x) * 3;

    // ---------- Reading ----------

    /// <summary>
    /// The light at a pixel on top of the given sky colour: the sky's flash, any smoke (grey, lit by
    /// the flash), then the glow of the sparks themselves. Channels 0..255.
    /// </summary>
    public (float R, float G, float B) Light(int x, int y, float skyR, float skyG, float skyB)
    {
        var r = skyR + FlashR * 56;
        var g = skyG + FlashG * 56;
        var b = skyB + FlashB * 56;
        foreach (var p in smoke)
        {
            var dx = x - p.X;
            var dy = y - p.Y;
            var d2 = (dx * dx + dy * dy) / (p.Radius * p.Radius);
            if (d2 >= 1) continue;
            var a = (1 - d2) * (1 - d2) * 0.14f * Math.Min(1, p.Life / 80f) * Math.Min(1, (p.Max - p.Life) / 10f);
            r += (30 + FlashR * 120 - r) * a;
            g += (28 + FlashG * 120 - g) * a;
            b += (36 + FlashB * 120 - b) * a;
        }
        var i = Index(x, y);
        if (i >= 0)
        {
            r += glow[i] * 255;
            g += glow[i + 1] * 255;
            b += glow[i + 2] * 255;
        }
        return (Math.Min(255, r), Math.Min(255, g), Math.Min(255, b));
    }

    /// <summary>
    /// Paints the fireworks over whatever is already on the display: only pixels with real light
    /// are written (the display can't blend, so faint glow is left out rather than blacking out the
    /// scene behind it). Doesn't include the sky flash or smoke: see <see cref="Light"/>.
    /// </summary>
    public void Draw(IDisplay display)
    {
        var k = Brightness;
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var i = (y * Width + x) * 3;
            var r = glow[i];
            var g = glow[i + 1];
            var b = glow[i + 2];
            if (Math.Max(r, Math.Max(g, b)) < 0.07f) continue;
            display.SetPixel(x + OffsetX, y + OffsetY, Color.FromArgb((int)(Math.Min(1, r) * 255 * k), (int)(Math.Min(1, g) * 255 * k), (int)(Math.Min(1, b) * 255 * k)));
        }
    }

    /// <summary>Total glow on the screen, for tests: the sum of all channels of all pixels, 0..255 each.</summary>
    public float TotalGlow()
    {
        var sum = 0f;
        foreach (var v in glow) sum += Math.Min(1, v) * 255;
        return sum;
    }

    /// <summary>Bright shell colours: reds, greens, blues and the colours between.</summary>
    public static readonly Color[] Palette =
    {
        Color.FromArgb(255, 40, 56), Color.FromArgb(255, 50, 160), Color.FromArgb(255, 112, 24), Color.FromArgb(50, 255, 80), Color.FromArgb(170, 255, 30),
        Color.FromArgb(30, 240, 180), Color.FromArgb(50, 100, 255), Color.FromArgb(40, 210, 255), Color.FromArgb(150, 70, 255),
    };

    public static readonly Color Gold = Color.FromArgb(255, 176, 56);
    public static readonly Color Ember = Color.FromArgb(200, 60, 16);
    public static readonly Color Silver = Color.FromArgb(220, 228, 255);

    /// <summary>Records which pixels text covers, to turn it into glitter.</summary>
    private class Mask : IDisplay
    {
        public readonly List<(int X, int Y)> Lit = new();
        public int Width => 256;
        public int Height => 64;
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void SetPixel(int x, int y, Color color) => Lit.Add((x, y));
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
        {
            for (var j = 0; j < height; j++)
            for (var i = 0; i < width; i++)
                Lit.Add((x + i, y + j));
        }
    }
}
