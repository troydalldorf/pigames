using System.Drawing;
using Chess.Bits;
using Chess.Rules;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Chess;

public partial class ChessGame
{
    // Squares stay dim (about 18% at their brightest), so the pieces are the only bright things on
    // the board, which keeps even busy frames well under the panel's power budget.
    private static readonly Color LightSquare = Color.FromArgb(46, 38, 28);
    private static readonly Color DarkSquare = Color.FromArgb(12, 10, 14);
    private const int Board = 56;

    public void Draw(IDisplay display)
    {
        flash.Draw(display);   // Only the margins show it: the board covers the rest.
        var d = new OffsetDisplay(display);
        shake.Apply(d);
        DrawSquares(d);
        trails.Draw(d);
        DrawPieces(d);
        DrawHints(d);
        DrawCursors(d);
        DrawSlides(d);
        particles.Draw(d);

        DrawFrame(display);
        DrawSides(display);
        var rotated = new RotatedDisplay(display);
        DrawStrip(display, 1);
        DrawStrip(rotated, 2);
        pops[1].Draw(display);
        pops[2].Draw(rotated);

        foreach (var seat in seats.Skip(1))
            if (seat.Promotion != null) DrawPromotion(seat.Player == 2 && FacesPlayer2 ? rotated : display, seat);
        if (phase == Phase.Picking) DrawPicker(display);
        if (phase == Phase.Intro && IsRush && step - phaseAt >= 8) DrawBanner(display, "READY", Gold, null, rotated);
        if (phase == Phase.Finale && step - phaseAt >= 24) DrawResults(display, rotated);
        else if (banner is { } b) DrawBanner(display, b.Text, b.Color, b.Sub, b.Both ? rotated : null);
    }

    // ---------- The board ----------

    private void DrawSquares(IDisplay d)
    {
        var threats = ThreatMapSide();
        var last = pos.LastMove;
        var pulse = 0.5f + 0.5f * MathF.Sin(step * 0.3f);
        var checkedKing = IsRush || phase == Phase.Finale && finaleWinner <= 0 ? -1 : pos.InCheck() ? pos.KingSq[pos.Side] : -1;
        for (var s = 0; s < 64; s++)
        {
            var color = (Sq.X(s) + Sq.Y(s)) % 2 == 0 ? LightSquare : DarkSquare;
            if (last is { } lm && (lm.From == s || lm.To == s) && !IsRush && phase != Phase.Picking)
                color = Mix(color, PieceColor(pos.Board[lm.To] != 0 ? pos.Board[lm.To] : 1), 0.14f);
            if (threats >= 0 && pos.IsAttacked(s, threats)) color = Mix(color, Red, 0.24f);
            foreach (var seat in seats.Skip(1))
                if (seat.Held == s) color = Mix(color, PlayerColors[seat.Player], 0.3f);
            if (cpuPlan is { } plan && plan.From == s && IsRush) color = Mix(color, Ice, 0.15f + 0.2f * pulse);
            if (s == checkedKing) color = Mix(color, Red, 0.25f + 0.3f * pulse);
            var (x, y) = TopLeft(s);
            d.DrawRectangle(x, y, Pitch, Pitch, color, color);
        }
    }

    /// <summary>Whose attacks the threat map shows (the opponent of whoever holds Blue), or -1 for none.</summary>
    private int ThreatMapSide()
    {
        if (!IsClassic || phase != Phase.Play) return -1;
        var seat = seats[pos.Side + 1];
        return seat.BlueDown && !IsComputer(seat.Player) ? pos.Side ^ 1 : -1;
    }

    private void DrawPieces(IDisplay d)
    {
        var finale = phase == Phase.Finale ? step - phaseAt : -1;
        var loser = finaleWinner > 0 ? ColourOf(3 - finaleWinner) : -1;
        for (var s = 0; s < 64; s++)
        {
            var piece = pos.Board[s];
            if (piece == 0 || !IntroShows(s)) continue;
            if (slides.Any(sl => sl.To == s && sl.Piece == piece)) continue;   // Still on its way.
            var (x, y) = TopLeft(s);
            var color = PieceColor(piece);
            var colour = P.ColourOf(piece);
            if (finale >= 0 && colour == loser)
            {
                if (dissolve.IsGone(Sq.X(s), Sq.Y(s))) continue;
                if (P.Type(piece) == P.King && finale >= 8)
                {
                    Glyphs.DrawFallen(d, P.King, x + 1, y + 2, ColorFx.Dim(color, 0.8f));
                    continue;
                }
                color = ColorFx.Dim(color, Math.Max(0.35f, 1 - finale / 50f));
            }
            if (IsRush && !Ready(s) && phase == Phase.Play)
            {
                // Cooling down: the piece is dim and a bar along the top of its square refills.
                var left = readyAt[s] - step;
                var filled = (int)MathF.Round(Pitch * (1 - left / (float)(Cooldown + SlideSteps)));
                if (filled > 0) d.DrawRectangle(x, y, Math.Min(Pitch, filled), 1, ColorFx.Dim(color, 0.75f), ColorFx.Dim(color, 0.75f));
                color = ColorFx.Dim(color, 0.33f);
            }
            Glyphs.Draw(d, P.Type(piece), x + 1, y + 1, color, Flip(piece));
        }
        // Pieces about to be taken stay put until the taker lands on them.
        foreach (var sl in slides)
            if (sl.Captured != 0)
            {
                var (x, y) = TopLeft(sl.CapturedSq);
                Glyphs.Draw(d, P.Type(sl.Captured), x + 1, y + 1, PieceColor(sl.Captured), Flip(sl.Captured));
            }
    }

    private bool Flip(int piece) => FacesPlayer2 && P.ColourOf(piece) == P.Black;

    private void DrawSlides(IDisplay d)
    {
        foreach (var sl in slides)
        {
            var t = Math.Clamp((step - sl.Start) / (float)SlideSteps, 0, 1);
            t = 1 - (1 - t) * (1 - t);   // Ease out: quick start, gentle landing.
            var (fx, fy) = TopLeft(sl.From);
            var (tx, ty) = TopLeft(sl.To);
            var x = (int)MathF.Round(fx + (tx - fx) * t);
            var y = (int)MathF.Round(fy + (ty - fy) * t);
            Glyphs.Draw(d, P.Type(sl.Piece), x + 1, y + 1, Mix(PieceColor(sl.Piece), Color.White, 0.25f), Flip(sl.Piece));
        }
    }

    // Where the held piece can go: a dot on an empty square, red corners on a capture.
    private void DrawHints(IDisplay d)
    {
        if (phase != Phase.Play) return;
        foreach (var seat in seats.Skip(1))
        {
            if (seat.Held is not { } held || IsComputer(seat.Player)) continue;
            IEnumerable<Move> moves = IsRush ? RushMoves(ColourOf(seat.Player), held) : Legal().Where(m => m.From == held);
            var color = ColorFx.Dim(PlayerColors[seat.Player], 0.75f);
            foreach (var to in moves.Select(m => m.To).Distinct())
            {
                if (pos.Board[to] != 0 || (IsClassic || Mode == ChessMode.MateRush) && P.Type(pos.Board[held]) == P.Pawn && Sq.X(to) != Sq.X(held))
                    Corners(d, to, Red);
                else
                {
                    var (x, y) = TopLeft(to);
                    d.SetPixel(x + 3, y + 3, color);
                }
            }
        }
        if (IsRush && cpuPlan is { } plan) Corners(d, plan.To, Ice);
    }

    private static void Corners(IDisplay d, int square, Color color)
    {
        var (x, y) = TopLeft(square);
        d.SetPixel(x, y, color);
        d.SetPixel(x + 6, y, color);
        d.SetPixel(x, y + 6, color);
        d.SetPixel(x + 6, y + 6, color);
    }

    private void DrawCursors(IDisplay d)
    {
        if (phase != Phase.Play) return;
        var pulse = 0.55f + 0.45f * MathF.Abs(MathF.Sin(step * 0.18f));
        for (var player = 1; player <= 2; player++)
        {
            var seat = seats[player];
            var shown = IsRush ? !IsComputer(player) && (player == 1 || Mode == ChessMode.Rush2P)
                : Mode == ChessMode.MateRush ? player == 1
                : ColourOf(player) == pos.Side && step >= busyUntil || IsComputer(player) && aiMove != null && ColourOf(player) == pos.Side;
            if (!shown) continue;
            var color = step < seat.BumpUntil ? Red : ColorFx.Dim(PlayerColors[player], GreenWouldAct(seat) || IsComputer(player) ? pulse : pulse * 0.5f);
            var (x, y) = TopLeft(seat.Cursor);
            d.DrawRectangle(x, y, Pitch, Pitch, color);
        }
    }

    // ---------- Around the board ----------

    private void DrawFrame(IDisplay d)
    {
        var pulse = 0.5f + 0.5f * MathF.Sin(step * 0.3f);
        Color color;
        if (phase == Phase.Finale) color = finaleWinner > 0 ? ColorFx.Dim(PlayerColors[finaleWinner], 0.5f) : Color.FromArgb(60, 60, 60);
        else if (IsRush) color = speedUp ? ColorFx.Dim(Red, 0.25f + 0.35f * pulse) : Color.FromArgb(52, 44, 34);
        else if (Mode == ChessMode.MateRush) color = timeLeft < 15 * StepsPerSecond ? ColorFx.Dim(Red, 0.3f + 0.4f * pulse) : ColorFx.Dim(Gold, 0.3f);
        else if (phase == Phase.Play && pos.InCheck()) color = ColorFx.Dim(Red, 0.35f + 0.45f * pulse);
        else color = ColorFx.Dim(PlayerColors[pos.Side + 1], 0.35f);
        d.DrawRectangle(Origin - 1, Origin - 1, Board + 2, Board + 2, color);
    }

    // Classic: a tug-of-war of material down both sides. Rush: the calm timer, draining toward a speed-up.
    private void DrawSides(IDisplay d)
    {
        if (IsClassic)
        {
            int m1 = 0, m2 = 0;
            foreach (var p in pos.Board)
                if (p > 0) m1 += Glyphs.Value(P.Type(p));
                else if (p < 0) m2 += Glyphs.Value(P.Type(p));
            var near = m1 + m2 == 0 ? Board / 2 : (int)MathF.Round(Board * m1 / (float)(m1 + m2));
            var c1 = ColorFx.Dim(Gold, 0.45f);
            var c2 = ColorFx.Dim(Ice, 0.45f);
            foreach (var x in new[] { 0, 62 })
            {
                if (Board - near > 0) d.DrawRectangle(x, Origin, 2, Board - near, c2, c2);
                if (near > 0) d.DrawRectangle(x, Origin + Board - near, 2, near, c1, c1);
            }
        }
        else if (IsRush && phase is Phase.Play or Phase.Intro)
        {
            var pulse = 0.5f + 0.5f * MathF.Sin(step * 0.3f);
            var frac = speedUp ? 1f : 1 - Math.Clamp((step - lastCaptureStep) / (float)CalmSteps, 0, 1);
            var h = (int)MathF.Round(Board * frac);
            var color = speedUp ? ColorFx.Dim(Red, 0.25f + 0.3f * pulse) : frac < 0.2f && step % 20 < 10 ? ColorFx.Dim(Red, 0.5f) : Color.FromArgb(70, 60, 44);
            foreach (var x in new[] { 0, 62 })
                if (h > 0) d.DrawRectangle(x, Origin + (Board - h) / 2, 2, h, color, color);
        }
    }

    // Each player's strip, in their own coordinates: what they've captured, and whose move it is.
    private void DrawStrip(IDisplay d, int player)
    {
        const int y = 61;
        if (Mode == ChessMode.MateRush)
        {
            if (player == 1)
            {
                // The clock, draining left to right; it turns red in the last 15 seconds.
                var w = (int)MathF.Round(Board * Math.Min(1f, timeLeft / (float)MateStartSteps));
                var low = timeLeft < 15 * StepsPerSecond;
                var color = low && step % 10 < 5 ? Red : low ? ColorFx.Dim(Red, 0.6f) : Gold;
                d.DrawRectangle(Origin, y, Board, 2, ColorFx.Dim(color, 0.12f), ColorFx.Dim(color, 0.12f));
                if (w > 0) d.DrawRectangle(Origin, y, w, 2, color, color);
            }
            else
            {
                // Solved puzzles as pips, seen from the near end (this strip is drawn turned round).
                for (var i = 0; i < Solved; i++)
                {
                    var color = i < 18 ? Lime : Gold;
                    var x = 59 - 2 - (i % 18) * 3;
                    d.DrawRectangle(x, y, 2, 2, color, color);
                }
            }
            return;
        }
        if (phase == Phase.Picking) return;

        var them = PlayerColors[3 - player];
        var px = Origin;
        foreach (var (_, type) in seats[player].Captured)
        {
            var (w, dim) = type switch { P.Pawn => (1, 0.45f), P.Queen => (3, 1f), P.Rook => (2, 0.85f), _ => (2, 0.7f) };
            var color = ColorFx.Dim(them, dim);
            d.DrawRectangle(px, y, w, 2, color, color);
            px += w + 1;
        }

        if (IsClassic && phase == Phase.Play && ColourOf(player) == pos.Side)
        {
            var mine = PlayerColors[player];
            if (IsComputer(player))
            {
                // Thinking: three dots taking turns.
                for (var i = 0; i < 3; i++)
                {
                    var c = (step / 6) % 3 == i ? mine : ColorFx.Dim(mine, 0.25f);
                    d.DrawRectangle(51 + i * 3, y, 2, 2, c, c);
                }
            }
            else
            {
                var c = step % 30 < 20 ? mine : ColorFx.Dim(mine, 0.4f);
                d.DrawRectangle(55, y, 5, 2, c, c);
            }
        }
    }

    // ---------- Words and choosers ----------

    private static void DrawBanner(IDisplay d, string text, Color color, string? sub, IDisplay? alsoFor2)
    {
        Band(d, text, color, sub);
        if (alsoFor2 != null) Band(alsoFor2, text, color, sub);
    }

    // A black band across the half of the board nearest the player, with a line or two of text.
    private static void Band(IDisplay d, string text, Color color, string? sub, Color? subColor = null)
    {
        var top = sub == null ? 37 : 34;
        var height = sub == null ? 9 : 15;
        d.DrawRectangle(Origin, top, Board, height, Color.Black, Color.Black);
        var edge = ColorFx.Dim(color, 0.6f);
        d.DrawRectangle(Origin, top, Board, 1, edge, edge);
        d.DrawRectangle(Origin, top + height - 1, Board, 1, edge, edge);
        TinyFont.DrawCentered(d, 32, top + 2, color, text);
        if (sub != null) TinyFont.DrawCentered(d, 32, top + 8, subColor ?? Color.FromArgb(220, 210, 196), sub);
    }

    private void DrawResults(IDisplay display, IDisplay rotated)
    {
        if (finaleWinner == -1)
        {
            Band(display, finaleTitle, Color.FromArgb(220, 210, 196), $"SCORE {Score}", Gold);
            return;
        }
        for (var player = 1; player <= 2; player++)
        {
            if (player == 2 && !FacesPlayer2) continue;
            var d = player == 1 ? display : rotated;
            var (word, color) = finaleWinner == 0 ? ("DRAW", Color.White) : finaleWinner == player ? ("YOU WIN", Gold) : ("YOU LOSE", Red);
            if (step % 24 >= 16) color = ColorFx.Dim(color, 0.6f);
            Band(d, finaleTitle, Color.FromArgb(200, 190, 176), word, color);
        }
    }

    private void DrawPicker(IDisplay d)
    {
        d.DrawRectangle(10, 9, 44, 46, Color.Black, Color.Black);
        d.DrawRectangle(10, 9, 44, 46, ColorFx.Dim(Gold, 0.4f));
        TinyFont.DrawCentered(d, 32, 12, Gold, Mode == ChessMode.Rush1P ? "RUSH" : "CHESS");
        TinyFont.DrawCentered(d, 32, 20, ColorFx.Dim(Ice, 0.8f), "COMPUTER");
        var names = new[] { "EASY", "NORMAL", "HARD" };
        for (var i = 0; i < 3; i++)
        {
            var y = 29 + i * 8;
            var chosen = (int)Strength == i;
            var color = chosen ? Gold : ColorFx.Dim(Gold, 0.3f);
            TinyFont.DrawCentered(d, 32, y, color, names[i]);
            if (chosen && step % 30 < 22)
            {
                TinyFont.Draw(d, 14, y, color, ">");
                TinyFont.Draw(d, 47, y, color, "<");
            }
        }
    }

    // The four pieces a pawn can become, in a box facing the player choosing.
    private void DrawPromotion(IDisplay d, Seat seat)
    {
        const int left = 14, top = 36;
        d.DrawRectangle(left - 1, top - 1, 4 * 9 + 1, 11, Color.Black, Color.Black);
        var color = PlayerColors[seat.Player];
        for (var i = 0; i < 4; i++)
        {
            var x = left + i * 9;
            var chosen = i == seat.PromotionIndex;
            if (chosen) d.DrawRectangle(x, top, 8, 9, step % 16 < 11 ? color : ColorFx.Dim(color, 0.5f));
            Glyphs.Draw(d, seat.Promotion![i].Promo, x + 2, top + 2, chosen ? color : ColorFx.Dim(color, 0.4f));
        }
    }

    private static Color Mix(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}
