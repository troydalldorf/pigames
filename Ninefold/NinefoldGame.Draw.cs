using Core.Sounds;
using Core.Display;

namespace Ninefold;

public sealed partial class NinefoldGame
{
    // ---------- Colours ----------

    // Each digit owns a hue round the wheel, 1 red to 9 magenta. Givens show it dim, placed digits bright.
    private static readonly float[] Hues = { 0, 0, 28, 54, 98, 150, 186, 218, 268, 312 };
    private static readonly Rgb[] Bright = Hues.Select(h => Rgb.Hsv(h, 0.8f, 1)).ToArray();
    private static readonly Rgb[] Dim = Hues.Select(h => Rgb.Hsv(h, 0.5f, 0.55f)).ToArray();
    private static readonly Rgb P1 = new(25, 214, 255);
    private static readonly Rgb P2 = new(255, 140, 30);
    private static readonly Rgb HintColor = new(200, 110, 255);
    private static readonly Rgb Bad = new(255, 40, 50);
    private static readonly Rgb Lime = new(157, 255, 74);
    private static readonly Rgb StoneColor = new(96, 94, 104);
    private static readonly Rgb RingOff = new(22, 12, 34);
    private static readonly Rgb FuseColor = new(255, 170, 40);
    private static readonly Rgb Grey = new(70, 70, 80);
    private static readonly Rgb CardBack = new(8, 4, 16);
    private static readonly Rgb[] ComboColors = { Rgb.White, new(25, 214, 255), new(157, 255, 74), new(255, 230, 40), new(255, 60, 220) };

    private static Rgb DigitColor(int d) => Bright[d];
    private static Rgb PlayerColor(int p) => p == 2 ? P2 : P1;

    /// <summary>The colour a placed or given digit is drawn in.</summary>
    private Rgb CellColor(int cell)
    {
        var v = g[cell];
        if (mode == NinefoldMode.Drop) return seeded[cell] ? Dim[v] : Bright[v];
        if (given[cell]) return Dim[v];
        if (mode == NinefoldMode.Claim) return PlayerColor(owner[cell]);
        return owner[cell] == 3 ? HintColor : Bright[v];
    }

    // ---------- Layout ----------

    private static int CellX(int c) => 1 + 7 * c;
    private static (float X, float Y) Centre(int cell) => (CellX(Sudoku.Col(cell)) + 2.5f, CellX(Sudoku.Row(cell)) + 2.5f);

    // The outer ring of LEDs, clockwise from the top left.
    private static readonly (int X, int Y)[] RingPath = BuildRing();

    private static (int, int)[] BuildRing()
    {
        var p = new List<(int, int)>();
        for (var x = 0; x < 64; x++) p.Add((x, 0));
        for (var y = 1; y < 64; y++) p.Add((63, y));
        for (var x = 62; x >= 0; x--) p.Add((x, 63));
        for (var y = 62; y > 0; y--) p.Add((0, y));
        return p.ToArray();
    }

    // ---------- Effects ----------

    private enum FxKind { Pop, Bad, Clash, Thud, Sweep, Beam, DigitDone, Ripple, Twinkle, Text, Banner, Lead }

    private sealed class Fx
    {
        public FxKind Kind;
        public float T;
        public int Cell, Unit, Digit;
        public Rgb Color;
        public string Text = "";
        public int X, Y;
    }

    private sealed class Particle
    {
        public float X, Y, Vx, Vy, G, Life, Age;
        public Rgb Color;
    }

    private const int MaxParticles = 1800;
    private readonly Panel panel = new();
    private readonly Random fxRandom = new();
    private readonly List<Fx> fx = new();
    private readonly List<Particle> particles = new();
    private readonly List<(int X, int Y, float T, Rgb? Color)> trail = new();
    private float shake;

    private float R() => (float)fxRandom.NextDouble();

    private void UpdateEffects()
    {
        foreach (var f in fx) f.T += Dt;
        fx.RemoveAll(f => f.T > 1.4f);
        for (var i = 0; i < trail.Count; i++) trail[i] = trail[i] with { T = trail[i].T + Dt };
        trail.RemoveAll(p => p.T > 0.3f);
        foreach (var p in particles)
        {
            p.Age += Dt;
            p.Vy += p.G * Dt;
            p.X += p.Vx * Dt;
            p.Y += p.Vy * Dt;
            p.Vx *= 0.985f;
        }
        particles.RemoveAll(p => p.Age > p.Life || p.Y > 66 || p.X < -2 || p.X > 66);
        shake = Math.Max(0, shake - Dt);

        // Now and then a starting digit flares up and settles back.
        if (!blank && fxRandom.NextDouble() < Dt * 2.2)
        {
            var lit = Enumerable.Range(0, Sudoku.Cells).Where(c => g[c] != 0 && (mode == NinefoldMode.Drop ? seeded[c] : given[c])).ToArray();
            if (lit.Length > 0) fx.Add(new Fx { Kind = FxKind.Twinkle, Cell = lit[fxRandom.Next(lit.Length)] });
        }
    }

    private void Burst(float x, float y, Rgb c, int n, float speed, float gravity = 0, float life = 0.7f)
    {
        for (var k = 0; k < n && particles.Count < MaxParticles; k++)
        {
            var a = R() * MathF.Tau;
            var v = speed * (0.3f + R() * 0.7f);
            particles.Add(new Particle
            {
                X = x, Y = y, Vx = MathF.Cos(a) * v, Vy = MathF.Sin(a) * v - (gravity > 0 ? speed * 0.5f : 0),
                G = gravity, Life = life * (0.6f + R() * 0.6f), Color = c,
            });
        }
    }

    /// <summary>Breaks a cell's digit into its pixels, flung away from a point.</summary>
    private void Shatter(int cell, int from, float gravity)
    {
        var v = g[cell];
        if (v == 0) return;
        var c = CellColor(cell);
        var (fx0, fy0) = Centre(from);
        var glyph = DigitPixels[v];
        int x = CellX(Sudoku.Col(cell)) + 1, y = CellX(Sudoku.Row(cell)) + 1;
        foreach (var (gx, gy) in glyph)
        {
            if (particles.Count >= MaxParticles) return;
            float px = x + gx, py = y + gy, dx = px - fx0, dy = py - fy0;
            var d = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
            var speed = 10 + R() * 26;
            particles.Add(new Particle
            {
                X = px, Y = py, Vx = dx / d * speed + (R() - 0.5f) * 14, Vy = dy / d * speed - 12 * R(),
                G = gravity, Life = 0.9f + R() * 0.7f, Color = c,
            });
        }
    }

    private static readonly (int, int)[][] DigitPixels = Enumerable.Range(0, 10).Select(d =>
    {
        var pattern = d switch
        {
            1 => "010110010010111", 2 => "111001111100111", 3 => "111001111001111", 4 => "101101111001001",
            5 => "111100111001111", 6 => "111100111101111", 7 => "111001010010010", 8 => "111101111101111",
            9 => "111101111001111", _ => "000000000000000",
        };
        return Enumerable.Range(0, 15).Where(k => pattern[k] == '1').Select(k => (k % 3, k / 3)).ToArray();
    }).ToArray();

    private void MoveCursor(int p, int x, int y)
    {
        var s = seats[p];
        Sfx.Play(Sfx.Tick, 0.5f, p == 2 ? 0.85f : 1);
        trail.Add((s.X, s.Y, 0, mode == NinefoldMode.Claim ? PlayerColor(p) : null));
        (s.X, s.Y) = (x, y);
    }

    private void FloatText(string s, int cell, Rgb c)
    {
        var (x, y) = Centre(cell);
        fx.Add(new Fx
        {
            Kind = FxKind.Text, Text = s, Color = c,
            X = Math.Clamp((int)MathF.Round(x - s.Length * 2), 1, 63 - s.Length * 4),
            Y = Math.Clamp((int)MathF.Round(y - 8), 2, 52),
        });
    }

    private void Banner(string s) => fx.Add(new Fx { Kind = FxKind.Banner, Text = s });

    private void PlacedEffect(int cell, Rgb c, int n, float speed)
    {
        Sfx.PlayVaried(Sfx.Place);
        fx.Add(new Fx { Kind = FxKind.Pop, Cell = cell, Color = c });
        var (x, y) = Centre(cell);
        Burst(x, y, c, n, speed);
    }

    private void WrongEffect(int cell, int digit)
    {
        Sfx.Play(Sfx.Error);
        shake = 0.25f;
        fx.Add(new Fx { Kind = FxKind.Bad, Cell = cell, Digit = digit });
        foreach (var p in Sudoku.Peers[cell])
            if (g[p] == digit) fx.Add(new Fx { Kind = FxKind.Clash, Cell = p });
        var (x, y) = Centre(cell);
        Burst(x, y, Bad, 8, 16);
    }

    private void UnitEffect(int unit, int from, Rgb c)
    {
        Sfx.Play(Sfx.Clear);
        var (x, y) = Centre(from);
        fx.Add(new Fx { Kind = unit < 18 ? FxKind.Beam : FxKind.Sweep, Unit = unit, Cell = from, Color = c });
        if (unit < 9)
        {
            Burst(1, y, c, 10, 30);
            Burst(62, y, c, 10, 30);
        }
        else if (unit < 18)
        {
            Burst(x, 1, c, 10, 30);
            Burst(x, 62, c, 10, 30);
        }
        else Burst(x, y, c, 16, 26);
    }

    private void HintEffect(int unit, int cell)
    {
        Sfx.Play(Sfx.Pickup);
        fx.Add(new Fx { Kind = FxKind.Sweep, Unit = unit, Cell = cell, Color = HintColor });
        var (x, y) = Centre(cell);
        Burst(x, y, HintColor, 14, 20);
    }

    private void DigitDoneEffect(int digit)
    {
        Sfx.Play(Sfx.Bonus);
        fx.Add(new Fx { Kind = FxKind.DigitDone, Digit = digit });
    }

    private void FeverEffect()
    {
        Sfx.Play(Sfx.PowerUp);
        Banner("FEVER");
        for (var k = 1; k <= 9; k++) Burst(32, 32, Bright[k], 10, 40);
    }

    private void SolvedEffect(int cell)
    {
        Sfx.Play(Sfx.LevelUp);
        fx.Add(new Fx { Kind = FxKind.Ripple, Cell = cell });
        shake = 0.3f;
        for (var c = 0; c < Sudoku.Cells; c++) Shatter(c, cell, 45);
    }

    private void InterludeFireworks()
    {
        if (fxRandom.NextDouble() < Dt * 3.5)
            Burst(8 + R() * 48, 6 + R() * 24, Bright[1 + fxRandom.Next(9)], 26, 26, 22, 1.1f);
    }

    private void ClaimOverEffect(int cell)
    {
        fx.Add(new Fx { Kind = FxKind.Ripple, Cell = cell });
        for (var c = 0; c < Sudoku.Cells; c++)
            if (owner[c] is 1 or 2)
            {
                var (x, y) = Centre(c);
                Burst(x, y, PlayerColor(owner[c]), 3, 24, 30, 1.2f);
            }
    }

    private void LeadEffect(int leader)
    {
        Sfx.Play(Sfx.Score);
        fx.Add(new Fx { Kind = FxKind.Lead, Color = PlayerColor(leader) });
    }

    private void StoneEffect(int cell)
    {
        Sfx.Play(Sfx.Thud);
        shake = 0.2f;
        fx.Add(new Fx { Kind = FxKind.Thud, Cell = cell });
        var (x, y) = Centre(cell);
        Burst(x, y + 2, StoneColor, 14, 18, 40, 0.6f);
    }

    private void StoneBreakEffect(int cell)
    {
        Sfx.PlayVaried(Sfx.Break, 0.6f);
        var (x, y) = Centre(cell);
        Burst(x, y, StoneColor, 18, 30, 60, 1);
        fx.Add(new Fx { Kind = FxKind.Pop, Cell = cell, Color = Rgb.White });
    }

    private void GameOverShake() => shake = 0.4f;

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        var t = Now;
        panel.Clear();
        DrawAurora(t);
        DrawLines(t);
        if (mode == NinefoldMode.Claim) DrawClaimed();
        DrawRing(t);
        DrawCells(t);
        DrawCursors(t);
        DrawEffects(t);
        foreach (var p in particles)
            panel.Add((int)MathF.Round(p.X), (int)MathF.Round(p.Y), p.Color, Math.Min(1, 1.3f * (1 - p.Age / p.Life)));
        DrawTexts(t);
        for (var p = 1; p <= 2; p++)
            if (seats[p].Keypad) DrawKeypad(p);
        DrawCards(t);
        int dx = 0, dy = 0;
        if (shake > 0)
        {
            dx = fxRandom.Next(2) == 0 ? -1 : 1;
            dy = fxRandom.Next(2) == 0 ? 0 : fxRandom.Next(2) == 0 ? -1 : 1;
        }
        panel.Blit(display, dx, dy);
    }

    /// <summary>A slow, dim wash of violets and blues through the empty cells.</summary>
    private void DrawAurora(float t)
    {
        var feverShift = mode == NinefoldMode.Rush && fever > 0 ? t * 200 : 0;
        for (var i = 0; i < Sudoku.Cells; i++)
        {
            if (g[i] != 0 && !blank || stone[i]) continue;
            int x0 = CellX(Sudoku.Col(i)), y0 = CellX(Sudoku.Row(i));
            for (var y = y0; y < y0 + 6; y++)
            for (var x = x0; x < x0 + 6; x++)
            {
                var a = (MathF.Sin(x * 0.19f + t * 0.7f) + MathF.Sin(y * 0.23f - t * 0.5f) + MathF.Sin((x - y) * 0.11f + t * 0.35f)) / 3;
                panel.Set(x, y, Rgb.Hsv(250 + 75 * a + feverShift, 0.8f, 0.045f + 0.04f * (a + 1)));
            }
        }
    }

    /// <summary>Grid lines like neon tubes: light flows along them, combo heats them, FEVER turns them rainbow.</summary>
    private Rgb LineColor(int x, int y, bool thick, float t)
    {
        Rgb c;
        if (mode == NinefoldMode.Rush && fever > 0) c = Rgb.Hsv(x * 6 + y * 6 + t * 260, 0.9f, thick ? 0.85f : 0.3f);
        else
        {
            var heat = mode == NinefoldMode.Rush ? (combo - 1) / 4f : 0;
            var flow = MathF.Pow(MathF.Max(0, MathF.Sin((x + y) * 0.16f - t * 2.4f)), 3);
            c = Rgb.Hsv(262 + heat * 50 + 20 * MathF.Sin((x - y) * 0.07f + t * 0.8f), 0.78f - heat * 0.25f,
                (thick ? 0.3f : 0.08f) + (thick ? 0.24f : 0.04f) * flow + heat * (thick ? 0.22f : 0.06f));
        }
        if (mode == NinefoldMode.Rush && clock < 15 && Phase == NinefoldPhase.Play)
        {
            var beat = MathF.Pow(MathF.Max(0, MathF.Sin(t * 7.5f)), 10);
            c = Rgb.Mix(c, Bad, beat * 0.8f);
        }
        return c;
    }

    private void DrawLines(float t)
    {
        for (var k = 1; k < 9; k++)
        {
            int p = 7 * k;
            var thick = k % 3 == 0;
            for (var q = 1; q < 63; q++)
            {
                panel.Set(p, q, LineColor(p, q, thick, t));
                panel.Set(q, p, LineColor(q, p, thick, t));
            }
        }
        for (var k = 3; k < 9; k += 3)
        for (var j = 3; j < 9; j += 3)
            panel.Set(7 * k, 7 * j, LineColor(7 * k, 7 * j, true, t));
    }

    private void DrawClaimed()
    {
        for (var i = 0; i < Sudoku.Cells; i++)
            if (owner[i] is 1 or 2) panel.AddRect(CellX(Sudoku.Col(i)), CellX(Sudoku.Row(i)), 6, 6, PlayerColor(owner[i]), 0.1f);
        for (var u = 0; u < 27; u++)
        {
            if (won[u] == 0) continue;
            var c = PlayerColor(won[u]);
            foreach (var i in Sudoku.Units[u])
            {
                int x = CellX(Sudoku.Col(i)), y = CellX(Sudoku.Row(i));
                for (var q = -1; q < 7; q++)
                {
                    panel.Add(x + q, y - 1, c, 0.22f);
                    panel.Add(x + q, y + 6, c, 0.22f);
                }
            }
        }
    }

    /// <summary>The outer ring: Rush's clock, Drop's fuse, Claim's score bar.</summary>
    private void DrawRing(float t)
    {
        var n = RingPath.Length;
        if (mode == NinefoldMode.Claim)
        {
            var total = claimScore[1] + claimScore[2];
            var a = total > 0 ? (int)MathF.Round(126f * claimScore[1] / total) : 63;
            var b = total > 0 ? (int)MathF.Round(126f * claimScore[2] / total) : 63;
            for (var k = 0; k < n; k++) panel.Set(RingPath[k].X, RingPath[k].Y, k < a ? P1 * 0.7f : k >= n - b ? P2 * 0.7f : RingOff);
        }
        else
        {
            var frac = mode == NinefoldMode.Rush ? Math.Min(1, clock / RushStartSeconds) : fuse / fuseMax;
            var lit = Math.Clamp((int)MathF.Round(frac * n), 0, n);
            var running = Phase == NinefoldPhase.Play;
            var baseColor = mode == NinefoldMode.Rush
                ? clock < 10 && t % 0.5f < 0.25f ? Bad : Rgb.Mix(Bad, P1, Math.Min(1, clock / 40))
                : Rgb.Mix(Bad, FuseColor, frac);
            for (var k = 0; k < n; k++)
            {
                Rgb c;
                if (k >= lit) c = RingOff;
                else
                {
                    c = mode == NinefoldMode.Rush && fever > 0
                        ? Rgb.Hsv(k * 4 - t * 400, 0.9f, 1)
                        : baseColor * (0.4f + 0.45f * MathF.Pow(MathF.Max(0, MathF.Sin(k * 0.25f - t * 6)), 2));
                    if (k >= lit - 6) c = Rgb.Mix(c, Rgb.White, 1 - (lit - 1 - k) / 6f);
                }
                panel.Set(RingPath[k].X, RingPath[k].Y, c);
            }
            // Sparks fly inward off the comet at the ring's leading end.
            if (lit > 0 && running && fxRandom.NextDouble() < (mode == NinefoldMode.Drop ? 0.6 : 0.25) && particles.Count < MaxParticles)
            {
                var (x, y) = RingPath[lit - 1];
                particles.Add(new Particle
                {
                    X = x, Y = y, Vx = (32 - x) * 0.6f + (R() - 0.5f) * 20, Vy = (32 - y) * 0.6f + (R() - 0.5f) * 20,
                    Life = 0.35f, Color = mode == NinefoldMode.Drop ? FuseColor : Rgb.White,
                });
            }
        }
        foreach (var f in fx)
            if (f.Kind == FxKind.Lead && f.T < 0.5f)
                foreach (var (x, y) in RingPath) panel.Add(x, y, f.Color, 1 - f.T / 0.5f);
    }

    private void DrawCells(float t)
    {
        var s1 = seats[1];
        var cur = s1.Y * 9 + s1.X;
        var curDigit = blank ? 0 : g[cur];
        var curUnits = Sudoku.CellUnits[cur];
        for (var i = 0; i < Sudoku.Cells; i++)
        {
            int x = CellX(Sudoku.Col(i)), y = CellX(Sudoku.Row(i));
            var v = g[i];
            if (Phase == NinefoldPhase.Play && Sudoku.CellUnits[i].Any(u => curUnits.Contains(u)))
                panel.AddRect(x, y, 6, 6, new Rgb(60, 40, 110), 0.18f);
            if (mode == NinefoldMode.Drop && Phase == NinefoldPhase.Play && clearing == null && Legal(i, hold))
                panel.AddRect(x, y, 6, 6, Bright[hold], 0.1f + 0.05f * MathF.Sin(t * 4));
            if (curDigit != 0 && v == curDigit && mode != NinefoldMode.Drop)
                panel.AddRect(x, y, 6, 6, Bright[v], 0.14f);
            if (stone[i])
            {
                panel.Fill(x, y, 6, 6, StoneColor);
                panel.Fill(x + 1, y + 1, 4, 4, new Rgb(62, 60, 70));
                panel.Set(x + 2, y + 2, new Rgb(120, 118, 128));
                continue;
            }
            if (blank) continue;
            if (v != 0)
            {
                if (appear[i] > t) continue;
                var c = CellColor(i);
                DrawDigit(i, v, c);
                if (t - appear[i] < 0.25f) panel.AddRect(x, y, 6, 6, c, 0.7f * (1 - (t - appear[i]) / 0.25f));
            }
            else if (notes[i] != 0)
            {
                for (var d = 1; d <= 9; d++)
                    if ((notes[i] & (1 << d)) != 0) panel.Set(x + (d - 1) % 3 * 2 + 1, y + (d - 1) / 3 * 2 + 1, Bright[d] * 0.5f);
            }
        }
    }

    /// <summary>
    /// A digit in its cell. In Claim the digits sit a pixel higher so 6 and 9 can be underlined:
    /// player 2 reads the board upside down.
    /// </summary>
    private void DrawDigit(int cell, int v, Rgb c)
    {
        int x = CellX(Sudoku.Col(cell)), y = CellX(Sudoku.Row(cell));
        var claim = mode == NinefoldMode.Claim;
        panel.Glyph((char)('0' + v), x + 1, claim ? y : y + 1, c);
        if (claim && v is 6 or 9) panel.Set(x + 2, y + 5, c);
    }

    private void Box(int cx, int cy, Rgb c, float a)
    {
        int x = CellX(cx), y = CellX(cy);
        for (var q = -1; q < 7; q++)
        {
            panel.Add(x + q, y - 1, c, a);
            panel.Add(x + q, y + 6, c, a);
            panel.Add(x - 1, y + q, c, a);
            panel.Add(x + 6, y + q, c, a);
        }
    }

    private void Halo(int cx, int cy, Rgb c, float a)
    {
        int x0 = CellX(cx), y0 = CellX(cy);
        for (var y = y0 - 4; y < y0 + 10; y++)
        for (var x = x0 - 4; x < x0 + 10; x++)
        {
            var dx = Math.Max(Math.Max(x0 - 1 - x, 0), x - (x0 + 6));
            var dy = Math.Max(Math.Max(y0 - 1 - y, 0), y - (y0 + 6));
            var d = Math.Max(dx, dy);
            if (d > 0 && d <= 3) panel.Add(x, y, c, a * (1 - (d - 1) / 3f));
        }
    }

    private Rgb CursorColor(int p, float t)
    {
        if (mode == NinefoldMode.Claim) return locked[p] > 0 ? Grey : PlayerColor(p);
        if (mode == NinefoldMode.Drop) return Bright[hold];
        if (seats[1].Notes) return new Rgb(120, 220, 150);
        return fever > 0 ? Rgb.Hsv(t * 300, 0.8f, 1) : ComboColors[combo - 1];
    }

    private void DrawCursors(float t)
    {
        if (Phase != NinefoldPhase.Play) return;
        var pulse = 0.55f + 0.45f * MathF.Sin(t * 8);
        foreach (var (x, y, age, c) in trail) Box(x, y, c ?? CursorColor(1, t), 0.45f * (1 - age / 0.3f));
        for (var p = mode == NinefoldMode.Claim ? 2 : 1; p >= 1; p--)
        {
            var s = seats[p];
            var c = CursorColor(p, t);
            Halo(s.X, s.Y, c, 0.16f + 0.1f * pulse);
            Box(s.X, s.Y, c, 0.5f + 0.5f * pulse);
            if (mode == NinefoldMode.Claim && locked[p] > 0)
                for (var k = 0; k < 6; k++) panel.Set(CellX(s.X) + fxRandom.Next(6), CellX(s.Y) + fxRandom.Next(6), new Rgb(160, 160, 180));
        }
        var s1 = seats[1];
        var cell = s1.Y * 9 + s1.X;
        if (mode == NinefoldMode.Drop && g[cell] == 0 && !stone[cell])
            panel.Glyph((char)('0' + hold), CellX(s1.X) + 1, CellX(s1.Y) + 1, Rgb.Mix(Bright[hold], Rgb.White, 0.4f * pulse));
    }

    private void DrawEffects(float t)
    {
        foreach (var f in fx)
        {
            int x = CellX(Sudoku.Col(f.Cell)), y = CellX(Sudoku.Row(f.Cell));
            switch (f.Kind)
            {
                case FxKind.Twinkle when f.T < 0.7f && g[f.Cell] != 0 && !blank && appear[f.Cell] <= t:
                {
                    var a = MathF.Sin(f.T / 0.7f * MathF.PI);
                    DrawDigit(f.Cell, g[f.Cell], Rgb.Mix(CellColor(f.Cell), Bright[g[f.Cell]], a * 0.9f));
                    break;
                }
                case FxKind.Pop when f.T < 0.3f:
                    panel.AddRect(x, y, 6, 6, f.Color, 0.8f * (1 - f.T / 0.3f));
                    break;
                case FxKind.Bad when f.T < 0.5f:
                {
                    var a = 1 - f.T / 0.5f;
                    panel.Fill(x, y, 6, 6, Bad * (0.55f * a));
                    if (f.Digit > 0) panel.Glyph((char)('0' + f.Digit), x + 1 + (int)(f.T * 40) % 2, y + 1, Rgb.White * a);
                    break;
                }
                case FxKind.Clash when f.T < 0.6f:
                    Box(Sudoku.Col(f.Cell), Sudoku.Row(f.Cell), Bad, (int)(f.T * 10) % 2 == 1 ? 0.2f : 1);
                    break;
                case FxKind.Thud when f.T < 0.3f:
                    panel.AddRect(x - 1, y - 1, 8, 8, Rgb.White, 0.5f * (1 - f.T / 0.3f));
                    break;
                case FxKind.Sweep when f.T < 0.6f:
                {
                    var cells = Sudoku.Units[f.Unit];
                    var o = Array.IndexOf(cells, f.Cell);
                    for (var k = 0; k < 9; k++)
                    {
                        var dd = Math.Abs(k - o) / 8f;
                        var a = Math.Max(0, 1 - Math.Abs(f.T * 1.6f - dd) * 4);
                        if (a > 0) panel.AddRect(CellX(Sudoku.Col(cells[k])), CellX(Sudoku.Row(cells[k])), 6, 6, f.Color, 0.6f * a);
                    }
                    break;
                }
                case FxKind.Beam when f.T < 0.55f:
                    DrawBeam(f);
                    break;
                case FxKind.DigitDone when f.T < 0.9f:
                {
                    var r = f.T * 16;
                    var a = 1 - f.T / 0.9f;
                    for (var i = 0; i < Sudoku.Cells; i++)
                    {
                        if (g[i] != f.Digit) continue;
                        var (x0, y0) = Centre(i);
                        for (var yy = (int)(y0 - r - 1); yy <= y0 + r + 1; yy++)
                        for (var xx = (int)(x0 - r - 1); xx <= x0 + r + 1; xx++)
                        {
                            var d = MathF.Abs(MathF.Sqrt((xx - x0) * (xx - x0) + (yy - y0) * (yy - y0)) - r);
                            if (d < 0.8f) panel.Add(xx, yy, Bright[f.Digit], a * (1 - d / 0.8f));
                        }
                    }
                    break;
                }
                case FxKind.Ripple when f.T < 1.3f:
                {
                    var (ox, oy) = Centre(f.Cell);
                    var rr = f.T * 75;
                    for (var yy = 1; yy < 63; yy++)
                    for (var xx = 1; xx < 63; xx++)
                    {
                        var d = MathF.Sqrt((xx - ox) * (xx - ox) + (yy - oy) * (yy - oy));
                        var a = Math.Max(0, 1 - Math.Abs(d - rr) / 3);
                        if (a > 0) panel.Add(xx, yy, Rgb.Hsv(d * 5 + t * 200, 0.7f, 1), 0.75f * a * (1 - f.T / 1.3f));
                    }
                    break;
                }
            }
        }
    }

    /// <summary>A laser fired along a finished row or column, from the cell that finished it to both edges.</summary>
    private void DrawBeam(Fx f)
    {
        var (fx0, fy0) = Centre(f.Cell);
        var reach = f.T * 190;
        var a = 1 - f.T / 0.55f;
        var row = f.Unit < 9;
        int lo = (int)MathF.Floor(row ? fy0 : fx0), hi = (int)MathF.Ceiling(row ? fy0 : fx0);
        for (var q = 1; q < 63; q++)
        {
            var d = Math.Abs(q - (row ? fx0 : fy0));
            if (d > reach) continue;
            var core = Rgb.Mix(f.Color, Rgb.White, 0.6f * Math.Max(0, 1 - d / 6));
            foreach (var (p, c, k) in new[] { (lo, core, a), (hi, core, a), (lo - 1, f.Color, 0.3f * a), (hi + 1, f.Color, 0.3f * a) })
            {
                if (row) panel.Add(q, p, c, k);
                else panel.Add(p, q, c, k);
            }
        }
        foreach (var i in Sudoku.Units[f.Unit]) panel.AddRect(CellX(Sudoku.Col(i)), CellX(Sudoku.Row(i)), 6, 6, f.Color, 0.18f * a);
    }

    private void DrawTexts(float t)
    {
        foreach (var f in fx)
        {
            if (f.Kind == FxKind.Text && f.T < 0.9f)
            {
                var a = f.T < 0.6f ? 1 : 1 - (f.T - 0.6f) / 0.3f;
                panel.Text(f.Text, f.X, f.Y - (int)MathF.Round(f.T * 9), f.Color * a);
            }
            if (f.Kind == FxKind.Banner && f.T < 1.3f)
            {
                var a = f.T < 1 ? 1 : 1 - (f.T - 1) / 0.3f;
                var w = Panel.TextWidth(f.Text) + 4;
                panel.Fill((64 - w) / 2, 26, w, 9, CardBack);
                var x0 = (64 - Panel.TextWidth(f.Text)) / 2;
                for (var k = 0; k < f.Text.Length; k++) panel.Glyph(f.Text[k], x0 + k * 4, 28, Rgb.Hsv(k * 40 + t * 300, 0.75f, 1) * a);
            }
        }
    }

    /// <summary>
    /// The keypad over the cursor, laid out like a phone's. Player 2's is turned half round,
    /// digits and all, so it reads the right way up from across the box.
    /// </summary>
    private void DrawKeypad(int p)
    {
        var s = seats[p];
        var flipped = Inverted(p);
        int px = Math.Clamp(CellX(s.X) - 5, 1, 46), py = Math.Clamp(CellX(s.Y) - 8, 1, 40);
        if (flipped) py = Math.Clamp(CellX(s.Y) - 8, 1, 40);
        var edge = mode == NinefoldMode.Claim ? PlayerColor(p) * 0.8f : new Rgb(120, 80, 200);
        panel.Fill(px, py, 17, 23, new Rgb(10, 6, 20));
        for (var q = 0; q < 17; q++)
        {
            panel.Set(px + q, py, edge);
            panel.Set(px + q, py + 22, edge);
        }
        for (var q = 0; q < 23; q++)
        {
            panel.Set(px, py + q, edge);
            panel.Set(px + 16, py + q, edge);
        }
        for (var d = 1; d <= 9; d++)
        {
            int col = (d - 1) % 3, row = (d - 1) / 3;
            if (flipped) (col, row) = (2 - col, 2 - row);
            int gx = px + 1 + col * 5, gy = py + 1 + row * 7;
            var full = g.Count(v => v == d) == 9;
            var dc = Bright[d];
            if (d == s.Sel) panel.Fill(gx, gy, 5, 7, dc * 0.35f);
            var c = full ? new Rgb(45, 40, 60) : d == s.Sel ? Rgb.White : dc * 0.8f;
            panel.Glyph((char)('0' + d), gx + 1, gy + 1, c, flipped);
        }
    }

    private void DrawCards(float t)
    {
        if (mode == NinefoldMode.Rush && Phase == NinefoldPhase.Interlude)
        {
            panel.Fill(8, 20, 48, 24, CardBack);
            var title = "BOARD " + (board + 1);
            var x0 = (64 - Panel.TextWidth(title)) / 2;
            for (var k = 0; k < title.Length; k++) panel.Glyph(title[k], x0 + k * 4, 24, Rgb.Hsv(k * 36 + t * 200, 0.7f, 1));
            panel.CentredText(score.ToString(), 34, Rgb.White);
        }
        if (Phase != NinefoldPhase.Over || step - phaseAt < 8) return;
        panel.Dim(0.3f);
        panel.Fill(6, 18, 52, 28, CardBack);
        if (mode == NinefoldMode.Claim)
        {
            var (text, c) = result switch
            {
                Core.GameOverState.Player1Wins => ("P1 WINS", P1),
                Core.GameOverState.Player2Wins => ("P2 WINS", P2),
                _ => ("DRAW", Rgb.White),
            };
            panel.CentredText(text, 22, c);
            panel.CentredText($"{claimScore[1]}-{claimScore[2]}", 32, Rgb.White);
        }
        else
        {
            panel.CentredText(mode == NinefoldMode.Drop ? "BOARD FULL" : "TIME UP", 22, Bad);
            panel.CentredText(score.ToString(), 32, Rgb.White);
        }
    }
}
