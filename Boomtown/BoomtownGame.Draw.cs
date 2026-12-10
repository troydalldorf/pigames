using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Boomtown;

public partial class BoomtownGame
{
    // Player 1 is cyan, at the near end; player 2 is pink, at the far end (or the computer).
    private static readonly Color[] PlayerColors = { Color.Empty, Color.FromArgb(40, 224, 224), Color.FromArgb(255, 79, 166) };
    private static readonly Color Gold = Color.FromArgb(255, 196, 0);
    private static readonly Color Red = Color.FromArgb(255, 48, 40);
    private static readonly Color Grey = Color.FromArgb(110, 108, 124);
    private static readonly Color Purple = Color.FromArgb(170, 100, 255);
    private static readonly Color Cyan = Color.FromArgb(60, 200, 255);

    private static readonly Color[] DistrictColors =
    {
        Color.FromArgb(170, 96, 40),    // Docks: brown
        Color.FromArgb(140, 110, 220),  // Mills: violet
        Color.FromArgb(255, 128, 16),   // Market: orange
        Color.FromArgb(40, 100, 255),   // Canal: blue
        Color.FromArgb(230, 36, 36),    // Old Town: red
        Color.FromArgb(255, 214, 40),   // Theatres: yellow
        Color.FromArgb(56, 200, 64),    // Parks: green
        Color.FromArgb(220, 222, 236),  // Heights: silver
    };

    // The skyline in the middle band: building heights and where each one's windows are.
    private static readonly int[] Skyline = { 4, 6, 3, 8, 5, 7, 4, 9, 6, 3, 5, 8, 4, 7, 5, 6, 3, 8, 6, 4, 7, 5 };

    /// <summary>For tests: lines drawn that were too long to fit a half.</summary>
    public int LongLines { get; private set; }

    private static Color PlayerColor(int p) => PlayerColors[p];
    private static Color DistrictColor(int d) => d < 0 ? Grey : DistrictColors[d];
    private static Color Dim(Color c, float f) => ColorFx.Dim(c, f);

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    // ---------- Geometry ----------

    /// <summary>Top-left of square <paramref name="i"/>'s 8x8 cell on the ring.</summary>
    public static (int X, int Y) Cell(int i)
    {
        i = BoomBoard.Mod(i);
        if (i <= 7) return (56 - i * 8, 56);
        if (i <= 14) return (0, 56 - (i - 7) * 8);
        if (i <= 21) return ((i - 14) * 8, 0);
        return (56, (i - 21) * 8);
    }

    /// <summary>Top-left of the 6x6 tile drawn in square <paramref name="i"/>'s cell.</summary>
    public static (int X, int Y) TileRect(int i)
    {
        var (x, y) = Cell(i);
        return (x + 1, y + 1);
    }

    public static (float X, float Y) Centre(int i)
    {
        var (x, y) = Cell(i);
        return (x + 3.5f, y + 3.5f);
    }

    // Which edge of the panel a square sits on: 0 bottom, 1 left, 2 top, 3 right; corners -1.
    private static int SideOf(int i) => i % 7 == 0 ? -1 : i / 7;

    /// <summary>The part of a lot's tile inside its district band: (x, y, w, h).</summary>
    private static (int X, int Y, int W, int H) Inner(int i)
    {
        var (tx, ty) = TileRect(i);
        return SideOf(i) switch
        {
            0 => (tx, ty, 6, 4),
            1 => (tx + 2, ty, 4, 6),
            2 => (tx, ty + 2, 6, 4),
            3 => (tx, ty, 4, 6),
            _ => (tx, ty, 6, 6),
        };
    }

    /// <summary>Where a player's cash sits on the real screen, for coins to fly to.</summary>
    private (float X, float Y) CashPoint(int p) =>
        p == 1 ? (16, 52) : mode == BoomtownMode.VsComputer ? (16, 23) : (47, 11);

    /// <summary>Player <paramref name="p"/>'s half of the middle, in their own coordinates (rows 37 to 55).</summary>
    private IDisplay Half(IDisplay screen, int p) =>
        p == 1 ? screen : mode == BoomtownMode.VsComputer ? new OffsetDisplay(screen, 0, -29) : new RotatedDisplay(screen);

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);

        DrawSkyline(d);
        DrawRing(d);
        DrawTokens(d);
        DrawMiddle(d);
        for (var p = 1; p <= 2; p++) DrawHalf(Half(display, p), p);
        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);
        pops[1].Draw(Half(display, 1));
        pops[2].Draw(Half(display, 2));
    }

    // The town in the middle band: dim buildings whose windows light up as the town booms, with
    // more lit for every level built and every rise of the tide.
    private void DrawSkyline(IDisplay d)
    {
        var built = Board.Lots.Sum(s => s.Level) + Board.Lots.Count(s => s.Owner != 0) / 3 + Board.Tide * 3;
        var x = 9;
        for (var b = 0; x < 55 && b < Skyline.Length; b++)
        {
            var w = 2 + b % 2;
            var h = Math.Min(10, Skyline[b] + Board.Tide);
            for (var j = 0; j < h; j++)
            for (var i = 0; i < w && x + i < 55; i++)
            {
                var y = 36 - j;
                var lit = (b * 7 + j * 3 + i * 5) % 23 < built && (j + i) % 2 == 0;
                var twinkle = lit && ColorFx.Twinkle(step, b * 31 + j * 7 + i, 90, 4);
                d.SetPixel(x + i, y, lit ? twinkle ? Color.FromArgb(80, 60, 10) : Color.FromArgb(56, 42, 8) : Color.FromArgb(10, 10, 20));
            }
            x += w + 1;
        }
    }

    private void DrawRing(IDisplay d)
    {
        var intro = Phase == BoomPhase.Intro ? step - phaseAt : int.MaxValue;
        for (var i = 0; i < BoomBoard.Squares; i++)
        {
            if (intro < i * 2) continue;
            var s = Board[i];
            if (s.IsLot) DrawLot(d, s);
            else DrawCorner(d, s);

            // Flashes: a pulse of colour over the tile.
            if (step >= lotFlashFrom[i] && step < lotFlashUntil[i])
            {
                var (tx, ty) = TileRect(i);
                var left = lotFlashUntil[i] - step;
                if (left % 4 < 2 || left < 4)
                    for (var y = 0; y < 6; y++)
                    for (var x = 0; x < 6; x++)
                        if (x == 0 || y == 0 || x == 5 || y == 5)
                            d.SetPixel(tx + x, ty + y, lotFlashColor[i]);
            }
            if (intro < i * 2 + 4)
            {
                var (tx, ty) = TileRect(i);
                d.DrawRectangle(tx, ty, 6, 6, Color.White, Color.White);
            }
        }
    }

    private void DrawLot(IDisplay d, Square s)
    {
        var i = s.Index;
        var (tx, ty) = TileRect(i);
        var c = DistrictColor(s.District);
        var auction = Phase == BoomPhase.Auction && i == auctionLot;
        var set = s.Owner != 0 && Board.SetOwner(s.District) == s.Owner;

        // The district band on the outer edge.
        var band = set ? (step / 8 + i) % 12 == 0 ? Color.White : c : Dim(c, 0.8f);
        for (var y = 0; y < 6; y++)
        for (var x = 0; x < 6; x++)
            d.SetPixel(tx + x, ty + y, band);

        // The inner part: dim if the bank has it, the owner's colour if not.
        var (ix, iy, iw, ih) = Inner(i);
        Color fill;
        if (auction) fill = (step - phaseAt) / 4 % 2 == 0 ? Dim(c, 0.55f) : Dim(c, 0.2f);
        else if (s.Owner != 0) fill = Dim(PlayerColor(s.Owner), set ? 0.55f : 0.38f);
        else fill = Color.FromArgb(14, 14, 22);
        for (var y = 0; y < ih; y++)
        for (var x = 0; x < iw; x++)
            d.SetPixel(ix + x, iy + y, fill);

        // Levels: gold pips along the edge nearest the middle.
        if (s.Level > 0)
        {
            var fresh = step - lotBuiltAt[i] < 12;
            var pip = fresh && step % 4 < 2 ? Color.White : Gold;
            for (var k = 0; k < s.Level; k++)
            {
                var along = 1 + k * 2;
                var (px, py) = SideOf(i) switch
                {
                    0 => (tx + along, ty),
                    1 => (tx + 5, ty + along),
                    2 => (tx + along, ty + 5),
                    _ => (tx, ty + along),
                };
                d.SetPixel(px, py, pip);
            }
        }
    }

    private void DrawCorner(IDisplay d, Square s)
    {
        var (tx, ty) = TileRect(s.Index);
        var (c, glyph) = s.Kind switch
        {
            SquareKind.Payday => (Gold, "$"),
            SquareKind.Audit => (Red, "!"),
            SquareKind.BoomBust => (Purple, "?"),
            _ => (Cyan, ""),
        };
        d.DrawRectangle(tx, ty, 6, 6, Dim(c, 0.22f), Dim(c, 0.22f));
        if (s.Kind == SquareKind.BoomBust && ColorFx.Twinkle(step, 14, 40, 6)) c = Color.White;
        if (glyph != "") TinyFont.Draw(d, tx + 1, ty, c, glyph);
        else
        {
            // A little bridge: an arch on two piers.
            d.SetPixel(tx, ty + 3, c); d.SetPixel(tx + 5, ty + 3, c);
            d.SetPixel(tx + 1, ty + 2, c); d.SetPixel(tx + 4, ty + 2, c);
            d.SetPixel(tx + 2, ty + 1, c); d.SetPixel(tx + 3, ty + 1, c);
            for (var x = 0; x < 6; x++) d.SetPixel(tx + x, ty + 4, c);
            d.SetPixel(tx + 1, ty + 5, Dim(c, 0.5f)); d.SetPixel(tx + 4, ty + 5, Dim(c, 0.5f));
        }
    }

    private void DrawTokens(IDisplay d)
    {
        if (Phase == BoomPhase.Intro && step - phaseAt < 60) return;
        var shared = Board.Position(1) == Board.Position(2);
        for (var p = 2; p >= 1; p--)
        {
            var i = Board.Position(p);
            var (ix, iy, iw, ih) = Inner(i);
            var horizontal = iw >= ih;
            int x, y;
            if (horizontal)
            {
                x = shared ? (p == 1 ? ix : ix + 3) : ix + 1 + (p == 1 ? 0 : 1);
                y = iy + Math.Max(0, (ih - 3 + 1) / 2);
            }
            else
            {
                y = shared ? (p == 1 ? iy : iy + 3) : iy + 1 + (p == 1 ? 0 : 1);
                x = ix + Math.Max(0, (iw - 3 + 1) / 2);
            }
            if (!shared) { x = Math.Min(x, ix + iw - 3); y = Math.Min(y, iy + ih - 3); }

            // A trail on the square just left.
            var since = step - hopAt[p];
            if (since < 4)
            {
                var (fx, fy) = Centre(hopFrom[p]);
                d.SetPixel((int)fx, (int)fy, Dim(PlayerColor(p), 0.5f - since * 0.1f));
            }
            var c = PlayerColor(p);
            var active = p == Active && Phase is BoomPhase.Roll or BoomPhase.Rolling or BoomPhase.Moving;
            var lift = since < 2 ? 1 : 0;
            for (var j = 0; j < 3; j++)
            for (var k = 0; k < 3; k++)
                d.SetPixel(x + k, y + j - lift, c);
            var core = active && step % 10 < 5 ? Color.White : Dim(c, 0.4f);
            d.SetPixel(x + 1, y + 1 - lift, core);
        }
    }

    // The band between the two halves: dice, the auction meter, the buyout fuse, the card, the tally.
    private void DrawMiddle(IDisplay d)
    {
        switch (Phase)
        {
            case BoomPhase.Intro:
            {
                var t = step - phaseAt;
                if (t < 56) break;
                const string title = "BOOMTOWN";
                var x0 = 32 - TinyFont.Width(title) / 2;
                for (var k = 0; k < title.Length; k++)
                {
                    var shine = (t - 56) / 2 % 14 == k;
                    TinyFont.Draw(d, x0 + k * TinyFont.Advance, 29, shine ? Color.White : Gold, title[k].ToString());
                }
                break;
            }
            case BoomPhase.Roll or BoomPhase.Rolling or BoomPhase.Moving:
            {
                var tumbling = Phase == BoomPhase.Rolling;
                var j1 = tumbling ? random.Next(3) - 1 : 0;
                var j2 = tumbling ? random.Next(3) - 1 : 0;
                var faded = Phase == BoomPhase.Roll;
                DrawDie(d, 24 + j1, 28 + j2, shownDice[0], faded);
                DrawDie(d, 33 - j2, 28 + j1, shownDice[1], faded);
                if (Phase == BoomPhase.Roll && !IsComputer(Active) && step % 20 < 10)
                {
                    // Green nudges at the active player's end.
                    var y = Active == 1 || mode == BoomtownMode.VsComputer ? 36 : 27;
                    for (var x = 26; x < 38; x += 2) d.SetPixel(x, y, Color.FromArgb(40, 200, 60));
                }
                break;
            }
            case BoomPhase.Auction:
            {
                var s = Board[auctionLot];
                var c = DistrictColor(s.District);
                var left = 1 - (step - phaseAt) / (double)AuctionSteps;
                var w = (int)Math.Round(44 * Math.Clamp(left, 0, 1));
                var bargain = auctionPrice <= s.Value;
                var bar = bargain ? (step % 6 < 3 ? Gold : Color.White) : c;
                for (var y = 30; y < 34; y++)
                {
                    for (var x = 10; x < 54; x++) d.SetPixel(x, y, Color.FromArgb(18, 18, 26));
                    for (var x = 10; x < 10 + w; x++) d.SetPixel(x, y, y == 30 ? Mix(bar, Color.White, 0.3f) : bar);
                }
                // Where the price meets the lot's value.
                var fair = 10 + (int)Math.Round(44 * (BoomBoard.AuctionHigh - 1.0) / (BoomBoard.AuctionHigh - BoomBoard.AuctionLow));
                fair = 10 + 44 - (fair - 10);
                d.SetPixel(fair, 29, Color.White);
                d.SetPixel(fair, 34, Color.White);
                break;
            }
            case BoomPhase.Buyout:
            {
                var left = 1 - (step - phaseAt) / (double)BuyoutSteps;
                var w = (int)Math.Round(40 * Math.Clamp(left, 0, 1));
                for (var x = 12; x < 12 + w; x++)
                {
                    d.SetPixel(x, 31, Gold);
                    d.SetPixel(x, 32, Dim(Gold, 0.5f));
                }
                if (w > 0) d.SetPixel(12 + w, 31 - step % 2, step % 4 < 2 ? Color.White : Red);   // the spark on the fuse
                break;
            }
            case BoomPhase.Card:
            {
                var t = step - phaseAt;
                var half = CardSteps / 2;
                var flip = Math.Clamp((t - (half - 8)) / 16.0, 0, 1);
                var w = Math.Max(1, (int)Math.Round(22 * Math.Abs(Math.Cos(flip * Math.PI))));
                if (t < half - 8) w = 22 - (t / 3 % 2);    // the card shivers before it turns
                var face = t >= half;
                var back = face ? Color.FromArgb(40, 30, 8) : Color.FromArgb(40, 20, 70);
                var edge = face ? Gold : Purple;
                d.DrawRectangle(32 - w / 2, 28, w, 8, edge, back);
                if (w >= 18)
                {
                    if (face && card != null) TinyFont.DrawCentered(d, 32, 30, Gold, card.CashChange < 0 || card.Title is "CRASH" or "TAX BILL" ? "BUST" : "BOOM");
                    else TinyFont.DrawCentered(d, 32, 30, Purple, "???");
                }
                break;
            }
            case BoomPhase.Tally or BoomPhase.Over:
            {
                var t = Math.Min(1.0, (step - phaseAt) / (double)TallySteps);
                var w1 = Board.NetWorth(1);
                var w2 = Board.NetWorth(2);
                var most = Math.Max(1, Math.Max(w1, w2));
                var l1 = (int)Math.Round(44 * t * Math.Max(0, w1) / most);
                var l2 = (int)Math.Round(44 * t * Math.Max(0, w2) / most);
                var top = mode == BoomtownMode.VsComputer ? 1 : 2;
                for (var x = 0; x < 44; x++)
                {
                    var a = x < l1 ? PlayerColor(1) : Color.FromArgb(16, 16, 22);
                    var b = x < l2 ? PlayerColor(2) : Color.FromArgb(16, 16, 22);
                    // Player 1's bar sits on their side; player 2's grows from their own left in versus.
                    d.SetPixel(10 + x, 33, a); d.SetPixel(10 + x, 34, a);
                    var bx = top == 2 ? 53 - x : 10 + x;
                    d.SetPixel(bx, 29, b); d.SetPixel(bx, 30, b);
                }
                break;
            }
        }
    }

    private static readonly (int X, int Y)[][] Pips =
    {
        Array.Empty<(int, int)>(),
        new[] { (3, 3) },
        new[] { (1, 1), (5, 5) },
        new[] { (1, 1), (3, 3), (5, 5) },
        new[] { (1, 1), (5, 1), (1, 5), (5, 5) },
        new[] { (1, 1), (5, 1), (3, 3), (1, 5), (5, 5) },
        new[] { (1, 1), (5, 1), (1, 3), (5, 3), (1, 5), (5, 5) },
    };

    private static void DrawDie(IDisplay d, int x, int y, int n, bool faded)
    {
        var body = faded ? Color.FromArgb(70, 70, 84) : Color.FromArgb(200, 200, 210);
        for (var j = 0; j < 7; j++)
        for (var i = 0; i < 7; i++)
        {
            var corner = (i == 0 || i == 6) && (j == 0 || j == 6);
            if (!corner) d.SetPixel(x + i, y + j, body);
        }
        foreach (var (px, py) in Pips[n]) d.SetPixel(x + px, y + py, faded ? Color.FromArgb(10, 10, 14) : Color.FromArgb(150, 10, 20));
    }

    // A player's half: two lines of news, then their cash and the clock.
    private void DrawHalf(IDisplay h, int p)
    {
        var seat = seats[p];
        string a = seat.LineA, b = seat.LineB;
        Color ca = seat.ColorA, cb = seat.ColorB;

        if (Phase == BoomPhase.Intro)
        {
            var t = step - phaseAt;
            a = t < 56 ? "" : IsComputer(p) ? "CPU" : p == 1 ? "PLAYER 1" : "PLAYER 2";
            b = t < 70 ? "" : "RICHEST WINS";
            ca = PlayerColor(p);
            cb = Grey;
        }
        else if (Phase == BoomPhase.Auction)
        {
            var s = Board[auctionLot];
            var waiting = p != Active && step - phaseAt < HeadStartSteps;
            var broke = !Board.CanBuy(p, auctionPrice);
            b = IsComputer(p) ? $"${auctionPrice}" : waiting ? "WAIT..." : broke ? "NO CASH" : $"RED ${auctionPrice}";
            cb = broke || waiting ? Grey : auctionPrice <= s.Value ? Gold : Color.White;
        }
        else if (Phase == BoomPhase.Tally || Phase == BoomPhase.Over)
        {
            if (step - phaseAt < TallySteps)
            {
                var t = (step - phaseAt) / (double)TallySteps;
                b = $"WORTH ${(int)(Board.NetWorth(p) * t)}";
                cb = PlayerColor(p);
            }
            else
            {
                b = $"WORTH ${Board.NetWorth(p)}";
                cb = winner == p ? Gold : Grey;
                if (winner == p && step % 16 < 8) ca = Color.White;
            }
        }

        // A half is 46 pixels across between the ring's columns: 12 letters at most.
        if (a.Length > 12 || b.Length > 12) LongLines++;

        // News arrives with a white flash.
        var fresh = step - seat.LineAt < 3;
        if (a != "") TinyFont.DrawCentered(h, 32, 38, fresh ? Color.White : ca, a);
        if (b != "") TinyFont.DrawCentered(h, 32, 44, cb, b);

        // Cash, counting toward its real value, tinted while it moves.
        var shown = (int)Math.Round(seat.ShownCash);
        var real = Board.Cash(p);
        var cc = shown < real ? Color.FromArgb(120, 255, 120) : shown > real ? Red : PlayerColor(p);
        TinyFont.Draw(h, 9, 50, cc, $"${shown}");

        // The clock, red in the last 30 seconds.
        var left = TimeLeftSteps / StepsPerSecond;
        var clock = $"{left / 60}:{left % 60:00}";
        var clockColor = left <= 30 && Phase is not (BoomPhase.Tally or BoomPhase.Over)
            ? step % 30 < 15 ? Red : Dim(Red, 0.5f)
            : Color.FromArgb(90, 90, 110);
        if (step - tideAt < 60 && step % 10 < 5) clockColor = Gold;
        TinyFont.Draw(h, 55 - TinyFont.Width(clock), 50, clockColor, clock);
    }
}
