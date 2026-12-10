using System.Drawing;
using Checkers.Bits;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Checkers;

public partial class CheckersGame
{
    private const int Origin = 8;
    private const int Cell = 6;
    private static readonly Color Coral = Color.FromArgb(255, 106, 70);
    private static readonly Color Aqua = Color.FromArgb(51, 210, 218);
    private static readonly Color Ivory = Color.FromArgb(243, 236, 203);
    private static readonly Color Gold = Color.FromArgb(255, 207, 69);
    private static readonly Color LightSquare = Color.FromArgb(57, 66, 76);
    private static readonly Color DarkSquare = Color.FromArgb(19, 27, 39);

    public void Draw(IDisplay display)
    {
        var now = clock();
        var progress = slide == null ? 1f : Math.Clamp((now - slide.Start) / (float)SlideMs, 0, 1);
        var moving = slide != null && progress < 1;
        var active = moving ? slide!.Piece.Player : board.Turn;
        var edge = ColorFx.Dim(SideColor(active), 0.58f);
        display.DrawRectangle(Origin - 1, Origin - 1, 50, 50, edge);
        var p1 = 0;
        var p2 = 0;
        for (var y = 0; y < CheckersBoard.Size; y++)
        for (var x = 0; x < CheckersBoard.Size; x++)
        {
            var p = new Point(x, y);
            var left = Origin + Cell * x;
            var top = Origin + Cell * y;
            var color = (x + y) % 2 == 0 ? LightSquare : DarkSquare;
            display.DrawRectangle(left, top, Cell, Cell, color, color);
            var piece = board[p];
            if (piece.Player == 1) p1++;
            if (piece.Player == 2) p2++;
            if (moving && p == slide!.Move.To) continue;
            if (piece.Player != 0) DrawPiece(display, left, top, piece);
        }

        if (moving)
            DrawSlide(display, slide!, progress);
        else if (outcome == GameOverState.None)
            DrawHints(display, now);

        DrawStrip(display, 1, p1, 58, active, moving);
        if (mode == CheckersMode.VsComputer)
            DrawStrip(display, 2, p2, 1, active, moving);
        else
            DrawStrip(new RotatedDisplay(display), 2, p2, 58, active, moving);
    }

    private static Color SideColor(int player) => player == 1 ? Coral : Aqua;

    private void DrawPiece(IDisplay d, int x, int y, CheckerPiece piece)
    {
        var face = SideColor(piece.Player);
        var baseColor = ColorFx.Dim(face, 0.5f);
        d.DrawLine(x + 1, y + 1, x + 3, y + 1, face);
        d.DrawRectangle(x, y + 2, 5, 2, face, face);
        d.DrawLine(x + 1, y + 4, x + 3, y + 4, baseColor);
        if (piece.IsKing)
        {
            var upsideDown = piece.Player == 2 && mode == CheckersMode.Versus;
            var tips = y + (upsideDown ? 3 : 1);
            d.SetPixel(x, tips, Gold);
            d.SetPixel(x + 2, tips, Gold);
            d.SetPixel(x + 4, tips, Gold);
            d.DrawLine(x + 1, y + 2, x + 3, y + 2, Gold);
        }
        else d.SetPixel(x + 1, y + 1, Ivory);
    }

    private void DrawSlide(IDisplay d, Slide motion, float t)
    {
        var move = motion.Move;
        if (move.IsJump)
        {
            var x = Origin + Cell * move.Middle.X;
            var y = Origin + Cell * move.Middle.Y;
            if (t < 0.5f) DrawPiece(d, x, y, motion.Captured);
            else
            {
                var spread = (int)((t - 0.5f) * 7);
                var glint = ColorFx.Dim(SideColor(motion.Captured.Player), 1 - spread * 0.2f);
                d.SetPixel(x - spread, y + 2, glint);
                d.SetPixel(x + 4 + spread, y + 2, glint);
                d.SetPixel(x + 2, y - spread, glint);
                d.SetPixel(x + 2, y + 4 + spread, glint);
            }
        }

        var left = Origin + Cell * (move.From.X + (move.To.X - move.From.X) * t);
        var top = Origin + Cell * (move.From.Y + (move.To.Y - move.From.Y) * t);
        if (move.IsJump) top -= 2 * MathF.Sin(MathF.PI * t);
        DrawPiece(d, (int)MathF.Round(left), (int)MathF.Round(top), motion.Piece);
    }

    private void DrawHints(IDisplay d, long now)
    {
        if (ComputerTurn && computerMove == null) return;
        foreach (var move in board.Moves)
        {
            if (selected == null)
                d.SetPixel(Origin + Cell * move.From.X + 2, Origin + Cell * move.From.Y + 5, Gold);
            else if (move.From == selected)
            {
                var x = Origin + Cell * move.To.X;
                var y = Origin + Cell * move.To.Y;
                d.DrawRectangle(x + 2, y + 2, 2, 2, Gold, Gold);
            }
        }
        if (selected is Point from)
            d.DrawRectangle(Origin + Cell * from.X, Origin + Cell * from.Y, Cell, Cell, Gold);
        var color = now < bumpUntil ? Color.Red : Ivory;
        d.DrawRectangle(Origin + Cell * cursor.X, Origin + Cell * cursor.Y, Cell, Cell, color);
    }

    private void DrawStrip(IDisplay d, int player, int count, int y, int active, bool moving)
    {
        var cpu = mode == CheckersMode.VsComputer && player == 2;
        var name = cpu ? "CPU" : player == 1 ? "P1" : "P2";
        var color = SideColor(player);
        TinyFont.Draw(d, 2, y, color, $"{name} {count}");
        string? status = null;
        if (!moving && outcome != GameOverState.None)
        {
            var winner = outcome == GameOverState.Player1Wins ? 1 : 2;
            status = outcome == GameOverState.Draw ? "DRAW" : winner == player ? "WIN" : "LOSE";
        }
        else if (active == player)
        {
            if (moving && !slide!.Piece.IsKing && board[slide.Move.To].IsKing) status = "KING!";
            else if (moving) status = slide!.Move.IsJump ? "JUMP!" : "MOVE";
            else if (cpu) status = "THINK";
            else if (board.MustContinue != null) status = "JUMP AGAIN";
            else if (selected != null) status = "LAND";
            else status = board.Moves[0].IsJump ? "MUST JUMP" : "PICK";
        }
        if (status != null) TinyFont.Draw(d, 62 - TinyFont.Width(status), y, Ivory, status);
    }
}
