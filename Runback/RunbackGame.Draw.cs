using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Runback;

public partial class RunbackGame
{
    private static readonly Color[] PlayerColors = { Color.Empty, Color.FromArgb(214, 200, 160), Color.FromArgb(225, 52, 40) };
    private static readonly Color[] PlayerAlt = { Color.Empty, Color.FromArgb(140, 128, 100), Color.FromArgb(140, 30, 24) };
    private static readonly Color Gold = Color.FromArgb(255, 190, 0);
    private static readonly Color Red = Color.FromArgb(255, 48, 40);
    private static readonly Color Grey = Color.FromArgb(110, 108, 124);
    private static readonly Color TriangleA = Color.FromArgb(26, 20, 44);
    private static readonly Color TriangleB = Color.FromArgb(44, 22, 14);
    private static readonly Color BarColor = Color.FromArgb(22, 14, 8);

    // Layout: a 6-pixel tray at each side (left: match points and re-rolls; right: borne off),
    // 12 points of 4 pixels in each row with a 4-pixel bar between the halves, and a 20-row
    // band across the middle for the dice, the shot clock and each player's news line.
    private const int BoardLeft = 6;
    private const int BarX = 30;
    private const int RowDepth = 20;       // Rows a stack may fill.
    private const int TextY = 36;          // Each player's news line, in their own coordinates.

    private static Color PlayerColor(int p) => PlayerColors[p];
    private static Color Dim(Color c, float f) => ColorFx.Dim(c, f);

    /// <summary>For tests: lines drawn that were too long for the middle band.</summary>
    public int LongLines { get; private set; }

    // ---------- Geometry ----------

    /// <summary>Left column of point <paramref name="sp"/> (player 1's numbering).</summary>
    public static int PointX(int sp) => sp switch
    {
        <= 6 => 58 - 4 * sp,
        <= 12 => 30 - 4 * (sp - 6),
        <= 18 => BoardLeft + 4 * (sp - 13),
        _ => 34 + 4 * (sp - 19),
    };

    private static bool IsTop(int sp) => sp >= 13;

    private static int Pitch(int count) => count <= 6 ? 3 : count <= 10 ? 2 : 1;

    /// <summary>Top-left of checker <paramref name="index"/> in a stack of <paramref name="count"/> on a player's own point.</summary>
    private static (int X, int Y) SlotTopLeft(int player, int point, int index, int count)
    {
        var pitch = Pitch(Math.Max(1, count));
        var h = pitch == 3 ? 2 : 1;
        if (point == BgMove.Bar)
            return player == 1 ? (BarX, 19 - index * pitch - (h - 1)) : (BarX, 44 + index * pitch);
        var sp = ScreenPoint(player, point);
        var x = PointX(sp);
        return IsTop(sp) ? (x, index * pitch) : (x, 63 - index * pitch - (h - 1));
    }

    private static (float X, float Y) SlotXY(int player, int point, int index, int count)
    {
        if (point == BgMove.Off) return TrayXY(player, index);
        var (x, y) = SlotTopLeft(player, point, index, count);
        var h = Pitch(Math.Max(1, count)) == 3 ? 2 : 1;
        return (x + 1, y + (h - 1) / 2f);
    }

    private static (float X, float Y) TrayXY(int player, int index) => (60.5f, player == 1 ? 63 - index : index);

    private int Drawn(int player, int point)
    {
        var n = Board[player, point] - Incoming((player, point));
        if (leaving.ContainsKey((player, point))) n += 1;
        return Math.Max(0, n);
    }

    private (float X, float Y) SourceXY(int player, BgMove m)
    {
        var n = Drawn(player, m.From);
        return SlotXY(player, m.From, Math.Max(0, n - 1), Math.Max(1, n));
    }

    private float SourceX(int player, BgMove m) => SourceXY(player, m).X;

    private (float X, float Y) DestXY(int player, BgMove m)
    {
        if (m.To == BgMove.Off) return TrayXY(player, Board.BorneOff(player));
        var n = Drawn(player, m.To);
        var hit = Board.RivalAt(player, m.To) == 1;
        var count = hit ? 1 : n + 1;
        return SlotXY(player, m.To, hit ? 0 : n, count);
    }

    // Player 1 rolls in the right half of the middle band, player 2 in the left (their right).
    private static (float X, float Y) DieCentre(int player, int i) => (player == 1 ? 42 + 7 * i : 21 - 7 * i, 32);

    private static (float X, float Y) ScoreXY(int player, int k) => (2.5f, player == 1 ? 61.5f - k * 3 : 1.5f + k * 3);

    private IDisplay Half(IDisplay screen, int p) =>
        p == 1 ? screen : mode == RunbackMode.VsComputer ? new OffsetDisplay(screen, 0, -13) : new RotatedDisplay(screen);

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);

        DrawBoard(d);
        DrawCheckers(d);
        DrawHighlight(d);
        DrawFlights(d);
        DrawDice(d);
        DrawFuse(d);
        DrawEdges(d);
        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);
        for (var p = 1; p <= 2; p++) DrawNews(Half(display, p), p);
    }

    private void DrawBoard(IDisplay d)
    {
        var hotPulse = 0.45f + 0.35f * (float)Math.Abs(Math.Sin(step * 0.15));
        for (var sp = 1; sp <= 24; sp++)
        {
            var x = PointX(sp);
            var c = sp % 2 == 0 ? TriangleA : TriangleB;
            var hot = sp == HotPoint && Phase is RunbackPhase.Rolling or RunbackPhase.Move or RunbackPhase.NoMoves;
            if (hot) c = Dim(Gold, hotPulse);
            for (var r = 0; r < 22; r++)
            {
                var y = IsTop(sp) ? r : 63 - r;
                if (r < 14)
                {
                    for (var i = 0; i < 3; i++) d.SetPixel(x + i, y, c);
                }
                else d.SetPixel(x + 1, y, r < 18 || hot ? c : Dim(c, 0.6f));
            }
            if (hot && step % 20 == 0) particles.Add(x + 1, IsTop(sp) ? 22 : 41, 0, IsTop(sp) ? 0.25f : -0.25f, Gold, 10);
        }
        for (var y = 0; y < 64; y++)
        {
            if (y is >= 22 and <= 41) continue;
            for (var x = BarX; x < BarX + 4; x++) d.SetPixel(x, y, BarColor);
        }
    }

    private void DrawCheckers(IDisplay d)
    {
        var limit = Phase == RunbackPhase.Intro ? Math.Max(0, (step - phaseAt) / 4) : int.MaxValue;
        var sel = Selected;
        for (var p = 1; p <= 2; p++)
        {
            for (var point = 1; point <= 25; point++)
            {
                var n = Drawn(p, point);
                if (n == 0) continue;
                var pitch = Pitch(n);
                var h = pitch == 3 ? 2 : 1;
                for (var k = 0; k < n && k < limit; k++)
                {
                    var (x, y) = SlotTopLeft(p, point, k, n);
                    var top = k == n - 1;
                    var c = pitch == 3 ? (top ? PlayerColors[p] : Mix(PlayerColors[p], PlayerAlt[p], 0.3f)) : k % 2 == 0 ? PlayerColors[p] : PlayerAlt[p];
                    if (top && sel is { } s && p == Active && s.From == point && step % 8 < 4) c = Color.White;
                    for (var j = 0; j < h; j++)
                    for (var i = 0; i < 3; i++)
                        d.SetPixel(x + i, y + j, c);
                }
            }
            // Borne off, as slabs in the right-hand tray.
            var off = Board.BorneOff(p) - Incoming((p, BgMove.Off));
            for (var k = 0; k < off; k++)
            {
                var y = p == 1 ? 63 - k : k;
                var c = k % 2 == 0 ? PlayerColors[p] : PlayerAlt[p];
                for (var x = 59; x < 63; x++) d.SetPixel(x, y, c);
            }
        }
    }

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    // The move on offer: its source blinks (above), a ghost checker pulses where it would land, and a
    // spark runs between them.
    private void DrawHighlight(IDisplay d)
    {
        if (Selected is not { } m) return;
        var p = Active;
        var (fx, fy) = SourceXY(p, m);
        var (tx, ty) = DestXY(p, m);
        var ghost = step % 12 < 6 ? Dim(PlayerColor(p), 0.7f) : Dim(PlayerColor(p), 0.35f);
        if (m.Hit) ghost = step % 8 < 4 ? Red : Dim(Red, 0.5f);
        if (m.To == BgMove.Off)
            for (var x = 59; x < 63; x++) d.SetPixel(x, (int)ty, ghost);
        else
            for (var i = -1; i <= 1; i++) { d.SetPixel((int)tx + i, (int)ty, ghost); d.SetPixel((int)tx + i, (int)Math.Ceiling(ty), ghost); }
        var t = step % 16 / 16f;
        var lift = Math.Clamp(Math.Abs(tx - fx) / 4f, 2, 8) * (float)Math.Sin(t * Math.PI) * (((fy + ty) / 2 < 32) ? 1 : -1);
        d.SetPixel((int)Math.Round(fx + (tx - fx) * t), (int)Math.Round(fy + (ty - fy) * t + lift), Color.White);
    }

    private void DrawFlights(IDisplay d)
    {
        foreach (var f in flights)
        {
            var t = Math.Clamp((step - f.Start) / (float)f.Length, 0, 1);
            var e = t * t * (3 - 2 * t);
            for (var trail = 2; trail >= 0; trail--)
            {
                var tt = Math.Max(0, e - trail * 0.08f);
                var sign = (f.FromY + f.ToY) / 2 < 32 ? 1 : -1;
                var x = f.FromX + (f.ToX - f.FromX) * tt;
                var y = f.FromY + (f.ToY - f.FromY) * tt + sign * f.Lift * (float)Math.Sin(tt * Math.PI);
                var c = trail == 0 ? PlayerColors[f.Player] : Dim(PlayerColors[f.Player], 0.45f - trail * 0.12f);
                var xi = (int)Math.Round(x) - 1;
                var yi = (int)Math.Round(y);
                for (var i = 0; i < 3; i++)
                {
                    d.SetPixel(xi + i, yi, c);
                    if (trail == 0) d.SetPixel(xi + i, yi + 1, Dim(c, 0.7f));
                }
            }
        }
    }

    private static readonly (int X, int Y)[][] Pips =
    {
        Array.Empty<(int, int)>(),
        new[] { (2, 2) },
        new[] { (1, 1), (3, 3) },
        new[] { (1, 1), (2, 2), (3, 3) },
        new[] { (1, 1), (3, 1), (1, 3), (3, 3) },
        new[] { (1, 1), (3, 1), (2, 2), (1, 3), (3, 3) },
        new[] { (1, 1), (3, 1), (1, 2), (3, 2), (1, 3), (3, 3) },
    };

    private void DrawDice(IDisplay d)
    {
        if (Phase == RunbackPhase.Opening)
        {
            var t = step - phaseAt;
            var j = t < 24 ? random.Next(3) - 1 : 0;
            DrawDie(d, 1, 0, shownDice[0], false, j);
            DrawDie(d, 2, 0, shownDice[1], false, -j);
            return;
        }
        if (Phase is not (RunbackPhase.Rolling or RunbackPhase.Move or RunbackPhase.NoMoves)) return;
        var rolling = Phase == RunbackPhase.Rolling;
        var doubles = !rolling && dice[0] == dice[1];
        for (var i = 0; i < 2; i++)
        {
            var tumbling = rolling && (rerollDie < 0 || rerollDie == i);
            // Doubles: each die stands for two moves, the second one spent first.
            var used = !rolling && (doubles ? left.Count <= (i == 1 ? 2 : 0) : !left.Contains(dice[i]));
            DrawDie(d, Active, i, shownDice[i], used || Phase == RunbackPhase.NoMoves, tumbling ? random.Next(3) - 1 : 0);
        }
        if (doubles)
        {
            // Moves left from the doubles, as dots beside the dice.
            var x = Active == 1 ? 53 : 10;
            for (var k = 0; k < left.Count; k++) d.SetPixel(x, 30 + k, Gold);
        }
    }

    private void DrawDie(IDisplay d, int player, int i, int n, bool used, int jitter)
    {
        var (cx, cy) = DieCentre(player, i);
        var x0 = (int)cx - 2 + jitter;
        var y0 = (int)cy - 2 - jitter;
        var body = player == 1 ? Color.FromArgb(200, 190, 156) : Color.FromArgb(200, 44, 34);
        var pip = player == 1 ? Color.FromArgb(40, 20, 10) : Color.FromArgb(240, 230, 200);
        if (used) { body = Dim(body, 0.25f); pip = Dim(pip, 0.35f); }
        for (var y = 0; y < 5; y++)
        for (var x = 0; x < 5; x++)
        {
            var corner = (x == 0 || x == 4) && (y == 0 || y == 4);
            if (!corner) d.SetPixel(x0 + x, y0 + y, body);
        }
        foreach (var (px, py) in Pips[Math.Clamp(n, 1, 6)]) d.SetPixel(x0 + px, y0 + py, pip);
    }

    // The shot clock: a fuse across the mover's side of the band, burning in from both ends.
    private void DrawFuse(IDisplay d)
    {
        if (Phase != RunbackPhase.Move || IsComputer(Active) || autoPlay) return;
        var frac = clockLeft / (float)Math.Max(1, clockFull);
        var half = (int)Math.Round(26 * frac);
        var y = Active == 1 ? 35 : 28;
        var c = frac > 0.5f ? Color.FromArgb(50, 170, 60) : frac > 0.25f ? Gold : step % 6 < 3 ? Red : Dim(Red, 0.5f);
        for (var x = 32 - half; x < 32 + half; x++) d.SetPixel(x, y, Dim(c, 0.7f));
        if (half > 0)
        {
            var spark = step % 4 < 2 ? Color.White : Gold;
            d.SetPixel(32 - half, y, spark);
            d.SetPixel(32 + half - 1, y, spark);
        }
    }

    // The left tray: match points won, and a gold die for a banked re-roll.
    private void DrawEdges(IDisplay d)
    {
        for (var p = 1; p <= 2; p++)
        {
            for (var k = 0; k < MatchPoints; k++)
            {
                var (sx, sy) = ScoreXY(p, k);
                var c = score[p] > k ? PlayerColors[p] : Color.FromArgb(24, 22, 30);
                for (var x = 1; x < 5; x++)
                {
                    d.SetPixel(x, (int)sy, c);
                    d.SetPixel(x, (int)sy + (p == 1 ? -1 : 1), c);
                }
            }
            if (!banked[p]) continue;
            var ready = rerollReady && Active == p && movesThisTurn == 0 && Phase == RunbackPhase.Move;
            var gc = ready && step % 10 < 5 ? Color.White : Gold;
            var y0 = p == 1 ? 44 : 16;
            for (var y = 0; y < 4; y++)
            for (var x = 1; x < 5; x++)
                d.SetPixel(x, y0 + y, (x == 2 || x == 3) && (y == 1 || y == 2) && x == y + 1 ? Color.FromArgb(60, 30, 0) : gc);
        }
    }

    // Each player's news line, facing them: an event, the move on offer, or their pip count.
    private void DrawNews(IDisplay h, int p)
    {
        var seat = seats[p];
        string text;
        var color = seat.TextColor;
        if (step < seat.TextUntil) text = seat.Text;
        else if (Phase == RunbackPhase.Move && p == Active && autoPlay) { text = "AUTO PLAY"; color = Red; }
        else if (Selected is { } m && p == Active) { text = $"PLAY {m}"; color = PlayerColor(p); }
        else if (Phase is RunbackPhase.Move or RunbackPhase.Rolling or RunbackPhase.NoMoves)
        {
            text = (IsComputer(p) ? "CPU " : "") + $"PIPS {Board.Pips(p)}";
            color = p == Active ? Dim(PlayerColor(p), 0.8f) : Grey;
        }
        else text = "";
        if (text.Length > 13) LongLines++;
        if (text != "") TinyFont.DrawCentered(h, 32, TextY, color, text);
    }
}
