using System.Drawing;
using Core.Display;
using static Fingerboard.Table;

namespace Fingerboard;

public readonly record struct Rgb(double R, double G, double B)
{
    public Rgb Scale(double k) => new(R * k, G * k, B * k);
}

public static class Palette
{
    public static readonly Rgb Cyan = new(0, 225, 255), Orange = new(255, 120, 0), Queen = new(255, 40, 200), Hot = new(150, 255, 40);
    public static readonly Rgb[] Striker = { new(150, 250, 255), new(255, 190, 80) };
    public static readonly Rgb Go = new(120, 255, 140), Bad = new(255, 70, 60), Title = new(255, 220, 120), White = new(255, 255, 255);

    public static Rgb Of(Kind k) => k switch { Kind.Cyan => Cyan, Kind.Orange => Orange, Kind.Queen => Queen, _ => White };
    public static Rgb Of(Disc b) => b.Kind == Kind.Striker ? Striker[Math.Max(0, b.Seat)] : Of(b.Kind);
}

internal enum FxKind { Ring, Ripple, Flash, Sweep, Spawn }

internal sealed class Fx
{
    public readonly FxKind Kind;
    public readonly double X, Y;
    public int T;
    public readonly Rgb C;
    public bool Out;
    /// <summary>Ripple: the pocket. Sweep: the seat it runs away from.</summary>
    public int From;

    public Fx(FxKind kind, double x, double y, int t, Rgb c)
    {
        Kind = kind;
        X = x;
        Y = y;
        T = t;
        C = c;
    }
}

internal sealed class Spark
{
    public double X, Y, Vx, Vy;
    public int T;
    public readonly Rgb C;

    public Spark(double x, double y, double vx, double vy, int t, Rgb c)
    {
        X = x; Y = y; Vx = vx; Vy = vy; T = t; C = c;
    }
}

internal sealed record FloatText(string Text, double X, double Y, int Start, Rgb C, bool Flip)
{
    public int T = Start;
}

internal sealed class Message
{
    public string Text = "";
    public Rgb C;
    public int Seat, N;
}

public partial class FingerboardGame
{
    private const int W = 64;
    private readonly List<Fx> fx = new();
    private readonly List<Spark> sparks = new();
    private readonly List<FloatText> texts = new();
    private Message? msg;
    private readonly double[] frame = new double[W * W * 3];
    private static double[]? boardLayer;

    private void Say(string text, Rgb c, int seat, int n) => msg = new Message { Text = text, C = c, Seat = seat, N = n };

    private void UpdateEffects()
    {
        foreach (var f in fx) f.T--;
        fx.RemoveAll(f => f.T <= 0);
        foreach (var f in texts) f.T--;
        texts.RemoveAll(f => f.T <= 0);
        foreach (var p in sparks)
        {
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vx *= 0.9;
            p.Vy *= 0.9;
            p.T--;
        }
        sparks.RemoveAll(p => p.T <= 0);
    }

    private void HitSparks(Hit h)
    {
        if (sparks.Count >= 60) return;
        for (var i = 0; i < Math.Min(6, h.Speed / 25); i++)
        {
            double a = random.NextDouble() * Math.PI * 2, v = 0.3 + random.NextDouble() * 0.5;
            var c = random.NextDouble() < 0.5 ? KindColour(h.A, h.SeatA) : KindColour(h.B, h.SeatB);
            sparks.Add(new Spark(h.X, h.Y, Math.Cos(a) * v, Math.Sin(a) * v, 8 + random.Next(6), c));
        }
    }

    private static Rgb KindColour(Kind k, int seat) => k == Kind.Striker ? Palette.White : Palette.Of(k);

    // ---------- Pixels ----------

    private static void Px(double[] d, double fx, double fy, Rgb c, double k = 1)
    {
        int x = (int)fx, y = (int)fy;
        if (fx < 0) x = (int)Math.Floor(fx);
        if (fy < 0) y = (int)Math.Floor(fy);
        if (x < 0 || y < 0 || x >= W || y >= W) return;
        var i = (y * W + x) * 3;
        d[i] = d[i] * (1 - k) + c.R * k;
        d[i + 1] = d[i + 1] * (1 - k) + c.G * k;
        d[i + 2] = d[i + 2] * (1 - k) + c.B * k;
    }

    private static void Add(double[] d, double fx, double fy, Rgb c, double k)
    {
        int x = (int)fx, y = (int)fy;
        if (fx < 0) x = (int)Math.Floor(fx);
        if (fy < 0) y = (int)Math.Floor(fy);
        if (x < 0 || y < 0 || x >= W || y >= W) return;
        var i = (y * W + x) * 3;
        d[i] = Math.Min(255, d[i] + c.R * k);
        d[i + 1] = Math.Min(255, d[i + 1] + c.G * k);
        d[i + 2] = Math.Min(255, d[i + 2] + c.B * k);
    }

    private static readonly Dictionary<char, string> Font = new()
    {
        ['A'] = "010101111101101", ['B'] = "110101110101110", ['C'] = "011100100100011", ['D'] = "110101101101110", ['E'] = "111100110100111",
        ['F'] = "111100110100100", ['G'] = "011100101101011", ['H'] = "101101111101101", ['I'] = "111010010010111", ['J'] = "001001001101010",
        ['K'] = "101101110101101", ['L'] = "100100100100111", ['M'] = "101111111101101", ['N'] = "110101101101101", ['O'] = "010101101101010",
        ['P'] = "110101110100100", ['Q'] = "010101101110011", ['R'] = "110101110101101", ['S'] = "011100010001110", ['T'] = "111010010010010",
        ['U'] = "101101101101111", ['V'] = "101101101101010", ['W'] = "101101111111101", ['X'] = "101101010101101", ['Y'] = "101101010010010",
        ['Z'] = "111001010100111",
        ['0'] = "111101101101111", ['1'] = "010110010010111", ['2'] = "110001010100111", ['3'] = "111001011001111", ['4'] = "101101111001001",
        ['5'] = "111100110001110", ['6'] = "011100111101111", ['7'] = "111001010010010", ['8'] = "111101111101111", ['9'] = "111101111001110",
        ['+'] = "000010111010000", ['-'] = "000000111000000", ['!'] = "010010010000010", ['/'] = "001001010100100",
    };

    internal static int TextWidth(string s) => s.Length * 4 - 1;

    private static void Text(double[] d, string s, int x, double y, Rgb c, bool flip = false, double k = 1)
    {
        foreach (var ch in s)
        {
            if (Font.TryGetValue(ch, out var bits))
                for (var i = 0; i < 15; i++)
                {
                    if (bits[i] != '1') continue;
                    double tx = x + i % 3, ty = Math.Floor(y) + i / 3;
                    if (flip) Px(d, W - 1 - tx, W - 1 - ty, c, k);
                    else Px(d, tx, ty, c, k);
                }
            x += 4;
        }
    }

    private static void Banner(double[] d, string s, int y, Rgb c, bool flip)
    {
        int w = TextWidth(s), x = (W - w) >> 1;
        for (var yy = y - 2; yy < y + 7; yy++)
        for (var xx = x - 2; xx < x + w + 2; xx++)
            if (flip) Px(d, W - 1 - xx, W - 1 - yy, default, 0.82);
            else Px(d, xx, yy, default, 0.82);
        Text(d, s, x, y, c, flip);
    }

    private static void DiscAt(double[] d, double x, double y, double r, Rgb c, bool glow, double k = 1)
    {
        for (var yy = (int)Math.Floor(y - r - 1); yy <= y + r + 1; yy++)
        for (var xx = (int)Math.Floor(x - r - 1); xx <= x + r + 1; xx++)
        {
            double dist = Math.Sqrt((xx + 0.5 - x) * (xx + 0.5 - x) + (yy + 0.5 - y) * (yy + 0.5 - y)), a = Math.Clamp(r + 0.5 - dist, 0, 1);
            if (a <= 0) continue;
            var lit = glow ? 0.85 + 0.35 * (1 - dist / r) : 1;
            Px(d, xx, yy, c.Scale(lit), a * k);
        }
    }

    private static void RingAt(double[] d, double x, double y, double r, Rgb c, double k)
    {
        var n = Math.Max(12, (int)Math.Round(r * 7));
        for (var a = 0; a < n; a++)
            Add(d, x - 0.5 + Math.Cos(a / (double)n * 2 * Math.PI) * r, y - 0.5 + Math.Sin(a / (double)n * 2 * Math.PI) * r, c, k);
    }

    private static void StrikerAt(double[] d, double x, double y, Rgb c, double k)
    {
        for (var yy = (int)Math.Floor(y - StrikerR - 1); yy <= y + StrikerR + 1; yy++)
        for (var xx = (int)Math.Floor(x - StrikerR - 1); xx <= x + StrikerR + 1; xx++)
        {
            var dist = Math.Sqrt((xx + 0.5 - x) * (xx + 0.5 - x) + (yy + 0.5 - y) * (yy + 0.5 - y));
            var a = Math.Clamp(StrikerR + 0.5 - dist, 0, 1) * (dist < 1.0 ? 0.25 : 1);
            if (a > 0) Px(d, xx, yy, c, a * k);
        }
    }

    private static void Line(double[] d, double x0, double y0, double x1, double y1, Rgb c, double k = 1, int dash = 0)
    {
        var n = (int)Math.Ceiling(Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)));
        for (var i = 0; i <= n; i++)
        {
            if (dash > 0 && i % dash != 0) continue;
            var f = i / (double)Math.Max(1, n);
            Px(d, x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, c, k);
        }
    }

    private static double Noise(int n)
    {
        unchecked
        {
            var h = (uint)n;
            h = (h ^ (h >> 16)) * 0x45d9f3b;
            h = (h ^ (h >> 16)) * 0x45d9f3b;
            h ^= h >> 16;
            return h / 4294967296.0;
        }
    }

    /// <summary>The empty board: indigo grid, violet frame, baselines, centre ring, pockets.</summary>
    private static double[] BoardLayer()
    {
        var d = new double[W * W * 3];
        for (var y = 0; y < W; y++)
        for (var x = 0; x < W; x++)
        {
            var edge = x < Lo || y < Lo || x >= Hi || y >= Hi;
            if (edge)
            {
                Px(d, x, y, x == Lo - 1 || y == Lo - 1 || x == Hi || y == Hi ? new Rgb(70, 30, 170) : new Rgb(8, 4, 22));
                continue;
            }
            var grid = (x - (int)Lo) % 6 == 0 || (y - (int)Lo) % 6 == 0 ? 1 : 0;
            var v = Noise(x * 31 + y * 17) * 3;
            Px(d, x, y, new Rgb(10 + v + grid * 6, 8 + v + grid * 4, 30 + v + grid * 14));
        }
        Rgb c0 = new(0, 75, 95), c1 = new(100, 45, 0), mag = new(95, 12, 80), vio = new(55, 30, 120);
        foreach (var (y, c) in new[] { (Baseline[0], c0), (Baseline[1], c1) })
        {
            Line(d, SlideMin, y - 2.9, SlideMax, y - 2.9, c);
            Line(d, SlideMin, y + 2.1, SlideMax, y + 2.1, c);
            DiscAt(d, SlideMin - 1.5, y - 0.4, 1.8, c, false);
            DiscAt(d, SlideMax + 2.5, y - 0.4, 1.8, c, false);
        }
        for (var a = 0; a < 70; a++)
            Px(d, Mid + Math.Cos(a / 70.0 * 2 * Math.PI) * 10.5 - 0.5, Mid + Math.Sin(a / 70.0 * 2 * Math.PI) * 10.5 - 0.5, mag, 0.9);
        foreach (var (cx, cy) in Pockets)
        {
            double sx = Math.Sign(Mid - cx), sy = Math.Sign(Mid - cy);
            Line(d, cx + sx * 7, cy + sy * 7, cx + sx * 13, cy + sy * 13, vio, 0.9);
            DiscAt(d, cx, cy, 3.4, new Rgb(90, 40, 200), false);
            DiscAt(d, cx, cy, 2.9, default, false);
        }
        return d;
    }

    // Frame cells clockwise from the top-left corner, for ripples and sweeps.
    private static readonly (int X, int Y)[] Perimeter = BuildPerimeter();
    // The perimeter index of each pocket's corner: top-left, top-right, bottom-left, bottom-right.
    private static readonly int[] CornerIndex = { 0, W - 1, 3 * W - 3, 2 * W - 2 };

    private static (int, int)[] BuildPerimeter()
    {
        var a = new List<(int, int)>();
        for (var x = 0; x < W; x++) a.Add((x, 0));
        for (var y = 1; y < W; y++) a.Add((W - 1, y));
        for (var x = W - 2; x >= 0; x--) a.Add((x, W - 1));
        for (var y = W - 2; y > 0; y--) a.Add((0, y));
        return a.ToArray();
    }

    /// <summary>Average brightness of the last frame drawn, 0-255 (the power brick sags on bright frames).</summary>
    public double LastBrightness { get; private set; }

    public void Draw(IDisplay display)
    {
        Render();
        var sum = 0.0;
        for (var y = 0; y < W; y++)
        for (var x = 0; x < W; x++)
        {
            var i = (y * W + x) * 3;
            int r = Math.Clamp((int)frame[i], 0, 255), g = Math.Clamp((int)frame[i + 1], 0, 255), b = Math.Clamp((int)frame[i + 2], 0, 255);
            sum += (r + g + b) / 3.0;
            display.SetPixel(x, y, Color.FromArgb(r, g, b));
        }
        LastBrightness = sum / (W * W);
    }

    private void Render()
    {
        var d = frame;
        boardLayer ??= BoardLayer();
        Array.Copy(boardLayer, d, d.Length);
        var blink = (tick >> 3) & 1;
        var duel = !Tricks;

        // Scores painted on the ply behind each baseline.
        if (duel && Phase != Phase.Pick)
        {
            Text(d, score[0].ToString(), (W - TextWidth(score[0].ToString())) >> 1, 57, Palette.Striker[0], false, 0.4);
            Text(d, score[1].ToString(), (W - TextWidth(score[1].ToString())) >> 1, 57, Palette.Striker[1], true, 0.45);
        }
        else
        {
            var pz = Puzzles.All[puzzle];
            Text(d, $"{puzzle + 1}/{Puzzles.All.Length}", 12, 57, new Rgb(170, 150, 255), false, 0.6);
            for (var i = 0; i < pz.Par; i++)
            {
                var c = i < left ? Palette.Go : new Rgb(40, 30, 80);
                Px(d, 50 - i * 3, 59, c, 0.9);
                Px(d, 51 - i * 3, 59, c, 0.9);
            }
        }

        // The hot pocket.
        if (duel && hot >= 0 && Phase != Phase.Pick)
        {
            var (qx, qy) = Pockets[hot];
            var pu = 0.5 + 0.5 * Math.Sin(tick / 7.0);
            RingAt(d, qx, qy, 3.7 + (hotFx > 0 ? hotFx / 6.0 : 0), Palette.Hot, 0.45 + 0.4 * pu);
            DiscAt(d, qx, qy, 1.2, Palette.Hot, false, 0.25 * pu);
        }

        // Frame: the clock down the sides, round pips in the corners.
        if (duel && Phase != Phase.Pick)
        {
            var left01 = ot ? 1 : Turns ? (flicked ? 0 : clock / (double)ShotSteps) : clock / (double)RoundSteps;
            var n = (int)Math.Round(left01 * 30);
            var warn = !ot && clock < (Turns ? 300 : 600);
            var cc = ot ? Palette.Hot : warn ? new Rgb(255, 50, 30) : Turns ? Palette.Striker[turn] : new Rgb(120, 90, 255);
            var ck = ot ? 0.4 + 0.4 * blink : warn ? (blink == 1 ? 0.9 : 0.4) : 0.45;
            for (var i = 0; i < n; i++)
            foreach (var x in new[] { 0, W - 1 })
            {
                Px(d, x, 31 - i, cc, ck);
                Px(d, x, 32 + i, cc, ck);
            }
            for (var s = 0; s < 2; s++)
            for (var i = 0; i < RoundsToWin; i++)
            {
                int xx = 2 + i * 3, y = s == 1 ? 0 : W - 1;
                var c = i < wins[s] ? Palette.Hot : new Rgb(40, 30, 80);
                for (var dd = 0; dd < 2; dd++) Px(d, s == 1 ? W - 1 - xx - dd : xx + dd, y, c, 0.9);
            }
        }

        // Each shooter's edge: power bar while charging, lock bar after a scratch, a breathing bar when ready.
        for (var s = 0; s < players.Length; s++)
        {
            var P = players[s];
            int y = s == 0 ? W - 2 : 1, len = 48;
            int X(int i) => s == 0 ? 8 + i : W - 9 - i;
            if (P.Charge >= 0)
                for (var i = 0; i < (int)Math.Round(P.Pow * len); i++)
                {
                    var f = i / (double)len;
                    Px(d, X(i), y, f < 0.5 ? new Rgb(60 + f * 380, 230, 60) : new Rgb(255, 230 - (f - 0.5) * 400, 40));
                }
            else if (P.St == StrikerState.Lock)
                for (var i = 0; i < (int)Math.Round((1 - P.T / (double)LockSteps) * len); i++)
                    Px(d, X(i), y, new Rgb(255, 40, 25), 0.55 + 0.3 * blink);
            else if (P.St == StrikerState.Home && P.Cool <= 0 && Live && (!Turns || turn == s && !flicked))
                for (var i = 0; i < len; i++)
                    Px(d, X(i), y, Palette.Striker[s], 0.18 + 0.12 * Math.Sin(tick / 9.0));
        }

        foreach (var f in fx)
        {
            if (f.Kind == FxKind.Ripple)
            {
                int c0 = CornerIndex[f.From], r = (26 - f.T) * 3, L = Perimeter.Length;
                foreach (var dir in new[] { -1, 1 })
                for (var w = -2; w <= 2; w++)
                {
                    var i = ((c0 + dir * (r + w)) % L + L) % L;
                    Add(d, Perimeter[i].X, Perimeter[i].Y, f.C, f.T / 26.0 * (1 - Math.Abs(w) / 3.0));
                }
            }
            if (f.Kind == FxKind.Flash)
                foreach (var (x, y) in Perimeter) Add(d, x, y, f.C, f.T / 22.0 * 0.8);
            if (f.Kind == FxKind.Sweep)
            {
                // Two heads run round the frame from the old shooter's edge to the new one's.
                int L = Perimeter.Length, a = f.From == 0 ? 157 : 32;
                var pr = 1 - f.T / 26.0;
                foreach (var dir in new[] { 1, -1 })
                for (var k = 0; k < 8; k++)
                {
                    var i = ((a + dir * (int)Math.Round(pr * L / 2) - dir * k) % L + L) % L;
                    Add(d, Perimeter[i].X, Perimeter[i].Y, f.C, (1 - k / 8.0) * 0.9);
                }
            }
        }

        // The hint in Trick Shots: where to stand and which way to aim.
        if (hint is { Want: false } h)
        {
            double hx = h.X, hy = Baseline[0];
            RingAt(d, hx, hy, StrikerR + 0.6, Palette.Go, 0.5 + 0.3 * blink);
            Line(d, hx - 0.5 + Math.Cos(h.Ang) * 4, hy - 0.5 + Math.Sin(h.Ang) * 4, hx - 0.5 + Math.Cos(h.Ang) * 18, hy - 0.5 + Math.Sin(h.Ang) * 18, Palette.Go, 0.5, 2);
        }

        // Pieces: falling, trails, coins, strikers.
        foreach (var b in discs)
        {
            if (b.In || b.Fall <= 0) continue;
            if (b.Kind == Kind.Striker) StrikerAt(d, b.FallX, b.FallY, Palette.Striker[b.Seat], b.Fall / 12.0);
            else DiscAt(d, b.FallX, b.FallY, b.R * b.Fall / 12.0, Palette.Of(b), false);
        }
        foreach (var b in discs)
        {
            if (!b.In) continue;
            for (var i = 0; i < b.Trail.Count; i++) Add(d, b.Trail[i].X - 0.5, b.Trail[i].Y - 0.5, Palette.Of(b), 0.35 * (1 - i / 6.0));
        }
        foreach (var b in discs)
        {
            if (!b.In || b.Kind == Kind.Striker) continue;
            var c = b.Kind == Kind.Queen ? Palette.Queen.Scale(0.75 + 0.25 * Math.Sin(tick / 6.0)) : Palette.Of(b);
            DiscAt(d, b.X, b.Y, b.R, c, true);
        }
        for (var s = 0; s < players.Length; s++) DrawStriker(d, s, blink);

        foreach (var f in fx)
        {
            if (f.Kind == FxKind.Ring) RingAt(d, f.X, f.Y, 3 + (18 - f.T) / 2.5, f.C, f.T / 18.0);
            if (f.Kind == FxKind.Spawn) RingAt(d, f.X, f.Y, f.Out ? 1 + (10 - f.T) / 2.5 : f.T / 2.5, f.C, f.Out ? 0.45 : 0.7);
        }
        foreach (var p in sparks) Add(d, p.X - 0.5, p.Y - 0.5, p.C, p.T / 12.0);
        foreach (var tx in texts) Text(d, tx.Text, (int)tx.X, tx.Y - (50 - tx.T) / 12.0, tx.C, tx.Flip, Math.Min(1, tx.T / 20.0));

        // Banners.
        if (Phase == Phase.Pick)
        {
            DrawPicker(d, blink);
            return;
        }
        if (Phase == Phase.Count && mode == FingerboardMode.Rush) Banner(d, ((t + 39) / 40).ToString(), 29, Palette.White, false);
        if (Phase is Phase.Round or Phase.Match && duel)
        {
            if (winner < 0) Banner(d, "DRAW", 22, Palette.Hot, false);
            else Banner(d, (Phase == Phase.Match ? "MATCH " : "ROUND ") + "P" + (winner + 1), 22, Palette.Striker[winner], winner == 1);
            Banner(d, $"{score[0]}-{score[1]}", 34, Palette.White, false);
            return;
        }
        if (msg != null) Banner(d, msg.Text, 29, msg.C, msg.Seat == 1);
    }

    private void DrawStriker(double[] d, int s, int blink)
    {
        var P = players[s];
        var S = discs[s];
        var c = Palette.Striker[s];
        if (P.St == StrikerState.Home && !S.In) return;
        if (P.St != StrikerState.Home)
        {
            if (S.In) StrikerAt(d, S.X, S.Y, c, 1);
            // Where it will come back.
            Px(d, P.X, Baseline[s] - 0.5, c, 0.35);
            Px(d, P.X - 1, Baseline[s] - 0.5, c, 0.2);
            Px(d, P.X + 1, Baseline[s] - 0.5, c, 0.2);
            return;
        }
        var ready = P.Cool <= 0 && Live;
        if (Phase is Phase.Play or Phase.Count)
        {
            var len = 26.0;
            double dx = Math.Cos(P.Ang), dy = Math.Sin(P.Ang);
            // The guide stops at the first piece in the way, with a ghost striker where they'd touch.
            Disc? hit = null;
            foreach (var b in discs)
            {
                if (!b.In || b.Id == s) continue;
                double rr = b.R + StrikerR, fx0 = b.X - S.X, fy0 = b.Y - S.Y, tt = fx0 * dx + fy0 * dy;
                if (tt <= 0) continue;
                var q = fx0 * fx0 + fy0 * fy0 - tt * tt;
                if (q > rr * rr) continue;
                var at = tt - Math.Sqrt(rr * rr - q);
                if (at >= len) continue;
                len = at;
                hit = b;
            }
            Line(d, S.X - 0.5 + dx * 3.5, S.Y - 0.5 + dy * 3.5, S.X - 0.5 + dx * len, S.Y - 0.5 + dy * len, c, P.Charge >= 0 ? 0.4 + 0.4 * P.Pow : 0.35, 2);
            if (hit != null)
            {
                RingAt(d, S.X + dx * len, S.Y + dy * len, StrikerR, c, 0.3);
                double nx = hit.X - (S.X + dx * len), ny = hit.Y - (S.Y + dy * len), nd = Math.Max(1e-6, Math.Sqrt(nx * nx + ny * ny));
                Line(d, hit.X - 0.5 + nx / nd * 3, hit.Y - 0.5 + ny / nd * 3, hit.X - 0.5 + nx / nd * 10, hit.Y - 0.5 + ny / nd * 10, Palette.Of(hit), 0.5, 2);
            }
        }
        StrikerAt(d, S.X, S.Y, c, ready ? 1 : 0.45);
        if (P.Charge < 0) return;
        RingAt(d, S.X, S.Y, StrikerR + 1, c, 0.2 + 0.6 * P.Pow);
        if (P.Pow > 0.95) DiscAt(d, S.X, S.Y, StrikerR + 0.4, Palette.White, false, 0.8);
    }

    private void DrawPicker(double[] d, int blink)
    {
        Banner(d, "VS COMPUTER", 14, Palette.Title, false);
        for (var i = 0; i < 3; i++)
        {
            var name = LevelNames[i + 1];
            var y = 26 + i * 9;
            var on = i == pick;
            Banner(d, name, y, on ? Palette.Striker[0] : new Rgb(90, 80, 150), false);
            if (on)
            {
                var x = (W - TextWidth(name)) / 2 - 5;
                Text(d, "+", x, y, Palette.Go.Scale(0.6 + 0.4 * blink));
            }
        }
    }
}
