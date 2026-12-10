using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Morris;

public partial class MorrisGame
{
    private static readonly Color[] Body = { Color.Empty, Color.FromArgb(30, 200, 255), Color.FromArgb(255, 50, 160) };
    private static readonly Color[] Rim = { Color.Empty, Color.FromArgb(10, 84, 140), Color.FromArgb(124, 14, 76) };
    private static readonly Color[] Shine = { Color.Empty, Color.FromArgb(200, 250, 255), Color.FromArgb(255, 200, 235) };
    private static readonly Color Gold = Color.FromArgb(255, 190, 0);
    private static readonly Color Red = Color.FromArgb(255, 44, 36);
    private static readonly Color Grey = Color.FromArgb(110, 108, 130);
    private static readonly Color LineColor = Color.FromArgb(26, 32, 80);
    private static readonly Color NodeColor = Color.FromArgb(56, 70, 140);
    private static readonly Color Spark = Color.FromArgb(150, 190, 255);

    // Layout: the 7×7 grid of the three squares, 8 pixels apart across and 7 down, leaves a 5-row
    // news line at each end and a 3-pixel column at each side for that side's nine men.
    private const int TextY = 58;
    private const int FuseY = 57;

    private int igniteAt;
    private readonly List<(int Mill, int Start, bool Back)> packets = new();

    private static Color PlayerColor(int p) => Body[p];
    private static Color CursorColor(int p) => Shine[p];
    private static Color Dim(Color c, float f) => ColorFx.Dim(c, f);
    private static Color Brighten(Color c) => Mix(c, Color.White, 0.5f);

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>For tests: lines drawn that were too long for the news line.</summary>
    public int LongLines { get; private set; }

    // ---------- Geometry ----------

    public static (int X, int Y) PointXY(int point)
    {
        var (c, r) = MorrisBoard.Grid[point];
        return (8 + 8 * c, 11 + 7 * r);
    }

    /// <summary>Centre of slot <paramref name="k"/> (0 at the bottom) in a side's column, on the screen.</summary>
    private static (float X, float Y) SlotXY(int player, int k)
    {
        float x = 61, y = 52 - 4 * k;
        return player == 1 ? (x, y) : (63 - x, 63 - y);
    }

    /// <summary>Centre of a side's <paramref name="k"/>th game-win pip, on the screen.</summary>
    private (float X, float Y) PipXY(int player, int k)
    {
        float x = 2, y = 61.5f - 3 * k;
        if (player == 1) return (x, y);
        return mode == MorrisMode.VsComputer ? (x, y - 57) : (63 - x, 63 - y);
    }

    // A side's own view: the news line faces player 2 across the box, or sits at the top facing player 1 for the computer.
    private IDisplay Half(IDisplay screen, int p) =>
        p == 1 ? screen : mode == MorrisMode.VsComputer ? new OffsetDisplay(screen, 0, -57) : new RotatedDisplay(screen);

    private static IDisplay Turned(IDisplay screen, int p) => p == 1 ? screen : new RotatedDisplay(screen);

    // ---------- Ambient ----------

    // Sparks of current running along empty lines now and then, so the board hums.
    private void Ambient()
    {
        packets.RemoveAll(k => step - k.Start > PacketSteps(k.Mill));
        if (step % 37 == 0 && packets.Count < 3 && step - igniteAt > 40)
        {
            var m = random.Next(MorrisBoard.Mills.Length);
            if (!Board.IsMill(m)) packets.Add((m, step, random.Next(2) == 0));
        }
    }

    private static int PacketSteps(int mill)
    {
        var l = MorrisBoard.Mills[mill];
        var (ax, ay) = PointXY(l[0]);
        var (bx, by) = PointXY(l[2]);
        return (int)((Math.Abs(bx - ax) + Math.Abs(by - ay)) / 1.4f);
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);

        DrawLines(d);
        DrawHints(d);
        DrawMen(d);
        DrawFlights(d);
        foreach (var b in bolts) b.Draw(d);
        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);
        DrawCursor(d);
        DrawCore(d);
        for (var p = 1; p <= 2; p++)
        {
            DrawColumn(Turned(d, p), p);
            DrawFuse(Turned(d, p), p);
        }
        for (var p = 1; p <= 2; p++) DrawNews(Half(display, p), p);
    }

    private void DrawLines(IDisplay d)
    {
        var reveal = (step - igniteAt) * 1.3f;
        for (var m = 0; m < MorrisBoard.Mills.Length; m++)
        {
            var l = MorrisBoard.Mills[m];
            var (ax, ay) = PointXY(l[0]);
            var (bx, by) = PointXY(l[2]);
            var owner = Board.IsMill(m) ? Board[l[0]] : 0;
            var c = LineColor;
            var length = Math.Abs(bx - ax) + Math.Abs(by - ay);
            var sparkAt = -1;
            if (owner != 0)
            {
                var age = step - millLit[m];
                var glow = age < 24 ? 1f - 0.55f * age / 24f : 0.45f + 0.08f * MathF.Sin(step * 0.12f + m);
                c = Dim(PlayerColor(owner), glow);
                sparkAt = (int)(step * 0.7f + m * 7) % (length + 1);
            }
            for (var i = 0; i <= length; i++)
            {
                var x = ax + Math.Sign(bx - ax) * i;
                var y = ay + Math.Sign(by - ay) * i;
                var dist = Math.Abs(x - 32) + Math.Abs(y - 32);
                if (dist > reveal) continue;
                var pc = dist > reveal - 3 ? Spark : c;
                if (i == sparkAt || i == sparkAt - 1) pc = i == sparkAt ? Brighten(PlayerColor(owner)) : Dim(Brighten(PlayerColor(owner)), 0.7f);
                d.SetPixel(x, y, pc);
            }
        }
        foreach (var (mill, start, back) in packets)
        {
            var l = MorrisBoard.Mills[mill];
            var (ax, ay) = PointXY(back ? l[2] : l[0]);
            var (bx, by) = PointXY(back ? l[0] : l[2]);
            var n = PacketSteps(mill);
            for (var trail = 0; trail < 4; trail++)
            {
                var t = Math.Clamp((step - start - trail * 1.2f) / n, 0, 1);
                var x = (int)Math.Round(ax + (bx - ax) * t);
                var y = (int)Math.Round(ay + (by - ay) * t);
                d.SetPixel(x, y, Dim(Spark, 0.9f - trail * 0.22f));
            }
        }
        for (var q = 0; q < MorrisBoard.Points; q++)
        {
            var (x, y) = PointXY(q);
            if (Math.Abs(x - 32) + Math.Abs(y - 32) > reveal) continue;
            d.SetPixel(x, y, NodeColor);
        }
    }

    // Where the chosen man could go (or, before choosing, where the man under the cursor could): pulsing ghosts.
    private void DrawHints(IDisplay d)
    {
        if (Phase != MorrisPhase.Play || flights.Count > 0 || endTurnAt >= 0) return;
        var p = Active;
        var from = Turn == TurnStep.Target ? selected : Turn == TurnStep.Pick && !Board.Placing(p) && Board[cursor[p]] == p ? cursor[p] : -1;
        if (from < 0) return;
        var strong = Turn == TurnStep.Target;
        var pulse = 0.35f + 0.3f * MathF.Abs(MathF.Sin(step * 0.18f));
        var c = Dim(PlayerColor(p), strong ? pulse + 0.2f : pulse * 0.6f);
        foreach (var q in Board.Destinations(p, from))
        {
            var (x, y) = PointXY(q);
            d.SetPixel(x, y, c);
            d.SetPixel(x - 1, y, c);
            d.SetPixel(x + 1, y, c);
            d.SetPixel(x, y - 1, c);
            d.SetPixel(x, y + 1, c);
            if (strong && Board.MillsMadeAt(p, q, from) > 0 && step % 10 < 5)
            {
                // A move that would close a mill: a gold glint.
                d.SetPixel(x - 1, y - 1, Gold);
                d.SetPixel(x + 1, y + 1, Gold);
            }
        }
    }

    private void DrawMen(IDisplay d)
    {
        var hidden = new HashSet<int>(flights.Select(f => f.To));
        var taking = Phase == MorrisPhase.Play && Turn == TurnStep.Take && flights.Count == 0 && endTurnAt < 0;
        var removable = taking ? Board.Removable(Active) : null;
        var reveal = (step - igniteAt) * 1.3f;
        for (var q = 0; q < MorrisBoard.Points; q++)
        {
            var o = Board[q];
            if (o == 0 || hidden.Contains(q)) continue;
            var (x, y) = PointXY(q);
            if (Math.Abs(x - 32) + Math.Abs(y - 32) > reveal) continue;
            Color body = Body[o], rim = Rim[o], shine = Shine[o];
            if (q == selected && step % 10 < 6) rim = Color.White;
            if (removable != null && removable.Contains(q))
            {
                rim = step % 8 < 4 ? Red : Dim(Red, 0.4f);
                if (q == cursor[Active] && step % 6 < 3) body = Color.White;
            }
            if (Phase == MorrisPhase.GameEnd && winner != 0 && o == winner && (step + q * 3) % 24 < 3) body = shine;
            DrawMan(d, x, y, body, rim, shine);
        }
    }

    private static void DrawMan(IDisplay d, int x, int y, Color body, Color rim, Color shine)
    {
        for (var j = -2; j <= 2; j++)
        for (var i = -2; i <= 2; i++)
        {
            var edgeX = Math.Abs(i) == 2;
            var edgeY = Math.Abs(j) == 2;
            if (edgeX && edgeY) continue;
            d.SetPixel(x + i, y + j, edgeX || edgeY ? rim : body);
        }
        d.SetPixel(x - 1, y - 1, shine);
    }

    private void DrawFlights(IDisplay d)
    {
        foreach (var f in flights)
        {
            var t = Math.Clamp((step - f.Start) / (float)f.Length, 0, 1);
            for (var trail = 3; trail >= 0; trail--)
            {
                var tt = Math.Max(0, t - trail * 0.09f);
                var e = tt * tt * (3 - 2 * tt);
                var x = f.FromX + (f.ToX - f.FromX) * e;
                var y = f.FromY + (f.ToY - f.FromY) * e - f.Lift * MathF.Sin(e * MathF.PI);
                var xi = (int)MathF.Round(x);
                var yi = (int)MathF.Round(y);
                if (trail == 0) DrawMan(d, xi, yi, Body[f.Player], Rim[f.Player], Shine[f.Player]);
                else
                {
                    var c = Dim(f.Lift >= 10 ? Gold : Body[f.Player], 0.5f - trail * 0.12f);
                    d.SetPixel(xi, yi, c);
                    d.SetPixel(xi - 1, yi, c);
                    d.SetPixel(xi + 1, yi, c);
                }
            }
        }
    }

    // Corner brackets that glide between choices; red crosshairs when taking a man.
    private void DrawCursor(IDisplay d)
    {
        if (Phase != MorrisPhase.Play || flights.Count > 0 || endTurnAt >= 0) return;
        var p = Active;
        var (fx, fy) = cursorDraw[p];
        var x = (int)MathF.Round(fx);
        var y = (int)MathF.Round(fy);
        var taking = Turn == TurnStep.Take;
        var c = taking ? (step % 6 < 3 ? Red : Color.White) : step % 16 < 10 ? CursorColor(p) : Dim(CursorColor(p), 0.55f);
        var r = taking ? 3 + (step / 3 % 2) : 4;
        foreach (var sx in new[] { -1, 1 })
        foreach (var sy in new[] { -1, 1 })
        {
            d.SetPixel(x + sx * r, y + sy * r, c);
            d.SetPixel(x + sx * (r - 1), y + sy * r, c);
            d.SetPixel(x + sx * r, y + sy * (r - 1), c);
        }
    }

    // The core, in the middle of the inner square: whose turn it is, spinning while the computer thinks.
    private void DrawCore(IDisplay d)
    {
        Color c;
        float speed;
        switch (Phase)
        {
            case MorrisPhase.Play:
                c = Turn == TurnStep.Take ? (step % 6 < 3 ? Red : Color.White) : PlayerColor(Active);
                speed = IsComputer(Active) || autoPlay ? 0.35f : 0.1f;
                break;
            case MorrisPhase.Intro:
                c = Spark;
                speed = 0.3f;
                break;
            default:
                c = winner == 0 ? Grey : PlayerColor(winner);
                speed = 0.2f;
                break;
        }
        var pulse = 0.55f + 0.45f * MathF.Abs(MathF.Sin(step * 0.1f));
        d.SetPixel(32, 32, Brighten(c));
        d.SetPixel(31, 32, Dim(c, pulse));
        d.SetPixel(33, 32, Dim(c, pulse));
        d.SetPixel(32, 31, Dim(c, pulse));
        d.SetPixel(32, 33, Dim(c, pulse));
        for (var k = 0; k < 3; k++)
        {
            var a = step * speed + k * MathF.PI * 2 / 3;
            var ox = (int)MathF.Round(32 + 4 * MathF.Cos(a));
            var oy = (int)MathF.Round(32 + 4 * MathF.Sin(a));
            d.SetPixel(ox, oy, Dim(c, 0.8f));
        }
        if (Phase == MorrisPhase.Play && Board.Flying(Active) && step % 12 < 6)
        {
            d.SetPixel(29, 31, Gold);
            d.SetPixel(35, 31, Gold);
        }
    }

    // A side's nine men, bottom up at its right: bright in hand, dim on the board, a red speck once taken.
    private void DrawColumn(IDisplay d, int p)
    {
        var hand = Board.InHand(p);
        var alive = Board.Alive(p);
        for (var k = 0; k < MorrisBoard.Men; k++)
        {
            var y0 = 51 - 4 * k;
            if (k >= alive)
            {
                d.SetPixel(61, y0 + 1, Color.FromArgb(70, 10, 16));
                continue;
            }
            var c = k < hand ? Body[p] : Dim(Body[p], 0.25f);
            for (var j = 0; j < 3; j++)
            for (var i = 0; i < 3; i++)
                d.SetPixel(60 + i, y0 + j, (i == 1 && j == 1) || k >= hand ? c : Rim[p]);
        }
    }

    // The turn fuse: a line along the mover's end of the board, burning in from both sides.
    private void DrawFuse(IDisplay d, int p)
    {
        if (Phase != MorrisPhase.Play || Active != p || IsComputer(p) || autoPlay || endTurnAt >= 0) return;
        var frac = clockLeft / (float)ClockSteps;
        var half = (int)MathF.Round(24 * frac);
        var c = frac > 0.5f ? Color.FromArgb(40, 150, 60) : frac > 0.25f ? Gold : step % 6 < 3 ? Red : Dim(Red, 0.5f);
        for (var x = 32 - half; x < 32 + half; x++) d.SetPixel(x, FuseY, Dim(c, 0.6f));
        if (half <= 0) return;
        var spark = step % 4 < 2 ? Color.White : Gold;
        d.SetPixel(32 - half, FuseY, spark);
        d.SetPixel(32 + half - 1, FuseY, spark);
    }

    // Each side's news line, facing them, with their game wins as pips in the corner.
    private void DrawNews(IDisplay h, int p)
    {
        for (var k = 0; k < WinsNeeded; k++)
        {
            var c = wins[p] > k ? Body[p] : Color.FromArgb(24, 22, 34);
            var y = 61 - 3 * k;
            for (var x = 1; x < 4; x++) { h.SetPixel(x, y, c); h.SetPixel(x, y + 1, c); }
        }

        var seat = seats[p];
        var text = "";
        var color = seat.TextColor;
        if (step < seat.TextUntil) text = seat.Text;
        else if (Phase == MorrisPhase.Play && p == Active)
        {
            color = PlayerColor(p);
            if (IsComputer(p)) text = Turn == TurnStep.Take ? "CPU TAKES" : "CPU THINKING";
            else if (autoPlay) { text = "AUTO PLAY"; color = Red; }
            else text = Turn switch
            {
                TurnStep.Pick when Board.Placing(p) => $"PLACE: {Board.InHand(p)} LEFT",
                TurnStep.Pick => Board.Flying(p) ? "FLY A MAN" : "MOVE A MAN",
                TurnStep.Target => Board.Flying(p) ? "FLY WHERE?" : "MOVE WHERE?",
                _ => "TAKE ONE!",
            };
            if (Turn == TurnStep.Take && step % 10 < 5) color = Color.White;
        }
        else if (Phase == MorrisPhase.Play)
        {
            text = ScoreLine(p);
            color = Grey;
        }
        if (text.Length > 14) LongLines++;
        if (text != "") TinyFont.DrawCentered(h, 32, TextY, color, text);
    }
}
