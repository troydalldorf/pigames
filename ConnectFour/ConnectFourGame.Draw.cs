using System.Drawing;
using Core;
using Core.Display;
using Core.Fonts;

namespace ConnectFour;

public partial class ConnectFourGame
{
    private static readonly Color Rack = Color.FromArgb(39, 42, 90);
    private static readonly Color Rail = Color.FromArgb(96, 101, 168);
    private static readonly Color Well = Color.FromArgb(10, 11, 29);
    private static readonly Color Shadow = Color.FromArgb(22, 21, 53);
    private static readonly Color Red = Color.FromArgb(255, 83, 65);
    private static readonly Color Blue = Color.FromArgb(38, 181, 255);
    private static readonly Color RedEdge = Color.FromArgb(147, 45, 51);
    private static readonly Color BlueEdge = Color.FromArgb(20, 77, 145);
    private static readonly Color Gold = Color.FromArgb(255, 207, 89);
    private static readonly Color Pearl = Color.FromArgb(255, 244, 202);

    private static Color Ink(Disc disc) => disc == Disc.Red ? Red : Blue;
    private static int CellX(int col) => BoardLeft + col * CellSize;
    private static int CellY(int row) => BoardTop + row * CellSize;

    public void Draw(IDisplay display)
    {
        display.DrawRectangle(2, 8, 59, 50, Shadow, Rack);
        display.DrawLine(3, 8, 60, 8, Rail);
        display.DrawLine(2, 9, 2, 55, Rail);
        for (int x = 0; x < Board.Columns; x++)
        {
            for (int y = 0; y < Board.Rows; y++)
            {
                int px = CellX(x), py = CellY(y);
                var cell = new Point(x, y);
                var piece = board[cell];
                if (piece == Disc.Empty || (phase == Phase.Bounce && cell == lastDrop))
                    DrawWell(display, px, py);
                if (piece == Disc.Empty) continue;
                if (phase == Phase.Bounce && cell == lastDrop)
                    py -= phaseFrame switch { 1 => 2, 2 => 1, _ => 0 };
                DrawDisc(display, px, py, piece, phase == Phase.Result && winningLines.Count > 0);
            }
        }

        if (phase == Phase.Result) DrawResult(display);
        else if (phase == Phase.Aim) DrawAim(display);
        else if (phase == Phase.Drop)
        {
            int x = CellX(column);
            if (speed >= 4)
            {
                display.DrawLine(x + 2, discY - 4, x + 2, discY - 1, Shadow);
                display.DrawLine(x + 4, discY - 3, x + 4, discY - 1, Ink(turn));
            }
            DrawDisc(display, x, discY, turn);
        }
        sparks.Draw(display);
        DrawStatus(display);
    }

    private static void DrawWell(IDisplay d, int x, int y)
    {
        d.DrawLine(x + 2, y, x + 4, y, Shadow);
        d.DrawRectangle(x + 1, y + 1, 5, 5, Well, Well);
        d.DrawLine(x, y + 2, x, y + 4, Well);
        d.DrawLine(x + 6, y + 2, x + 6, y + 4, Well);
        d.DrawLine(x + 2, y + 6, x + 4, y + 6, Rail);
    }

    private static void DrawDisc(IDisplay d, int x, int y, Disc piece, bool dim = false)
    {
        Color face = Ink(piece);
        Color edge = piece == Disc.Red ? RedEdge : BlueEdge;
        Color glint = piece == Disc.Red ? Color.FromArgb(255, 193, 141) : Color.FromArgb(164, 244, 255);
        if (dim)
        {
            face = edge;
            edge = Shadow;
            glint = face;
        }
        d.DrawLine(x + 2, y, x + 4, y, glint);
        d.DrawLine(x + 1, y + 1, x + 5, y + 1, face);
        d.DrawRectangle(x, y + 2, 7, 3, face, face);
        d.DrawLine(x + 1, y + 5, x + 5, y + 5, edge);
        d.DrawLine(x + 2, y + 6, x + 4, y + 6, edge);
        // A bar and a pair of pips distinguish the two sets even without colour.
        d.SetPixel(x + 2, y + 3, edge);
        d.SetPixel(x + 4, y + 3, edge);
        if (piece == Disc.Red) d.SetPixel(x + 3, y + 3, edge);
    }

    private void DrawAim(IDisplay d)
    {
        int x = CellX(column), row = board.LandingRow(column);
        bool blocked = blockedUntil > frame;
        DrawDisc(d, x + (blocked ? frame % 3 - 1 : 0), 0, turn);
        d.DrawLine(x, 8, x + 6, 8, Ink(turn));
        if (row < 0)
        {
            d.DrawLine(x + 2, 2, x + 4, 4, Pearl);
            d.DrawLine(x + 4, 2, x + 2, 4, Pearl);
            return;
        }

        var guide = turn == Disc.Red ? RedEdge : BlueEdge;
        for (int y = 0; y < row; y++) d.SetPixel(x + 3, CellY(y) + 3, guide);
        int floor = CellY(row) + 4;
        Color rim = frame % 32 < 16 ? Ink(turn) : guide;
        d.DrawLine(x + 1, floor - 1, x + 1, floor, rim);
        d.DrawLine(x + 2, floor + 1, x + 4, floor + 1, rim);
        d.DrawLine(x + 5, floor - 1, x + 5, floor, rim);
    }

    private void DrawResult(IDisplay d)
    {
        foreach (var line in winningLines)
        {
            for (int i = 0; i < line.Length; i++)
            {
                int x = CellX(line[i].X), y = CellY(line[i].Y);
                DrawDisc(d, x, y, turn);
                if (phaseFrame < i * 3) continue;
                d.DrawLine(x + 2, y, x + 4, y, Gold);
                d.DrawLine(x + 2, y + 6, x + 4, y + 6, Gold);
            }
        }
        foreach (var line in winningLines)
        {
            var start = line[0];
            var end = line[3];
            int progress = Math.Min(phaseFrame, 12);
            int x = CellX(start.X) + 3, y = CellY(start.Y) + 3;
            d.DrawLine(x, y, x + (end.X - start.X) * CellSize * progress / 12,
                y + (end.Y - start.Y) * CellSize * progress / 12, phaseFrame % 32 < 16 ? Gold : Pearl);
        }
        TinyFont.DrawCentered(d, 32, 1, Gold, result == GameOverState.Draw ? "DRAW" : "FOUR!");
    }

    private void DrawStatus(IDisplay d)
    {
        string seat = turn == Disc.Red ? "P1" : solo ? "CPU" : "P2";
        string action = phase switch
        {
            Phase.Result => result == GameOverState.Draw ? "RACK FULL" : "WINS!",
            Phase.Drop or Phase.Bounce => "DROP",
            _ when blockedUntil > frame || board.LandingRow(column) < 0 => "FULL",
            _ when threats >= 2 => "FORK!",
            _ when threats == 1 => "THREAT!",
            _ when solo && turn == Disc.Blue => "AIM",
            _ => "DROP"
        };
        // Keep the footer in its strip and turn the lettering toward the active seat.
        bool farSeat = !solo && turn == Disc.Blue;
        int y = farSeat ? 0 : 59;
        if (farSeat) d = new RotatedDisplay(d);
        if (result != GameOverState.Draw)
            TinyFont.Draw(d, 3, y, Ink(turn), seat);
        int actionX = 61 - TinyFont.Width(action);
        if (action == "DROP" && phase == Phase.Aim)
            d.DrawRectangle(actionX - 5, y + 1, 3, 3, Color.MediumSeaGreen, Color.PaleGreen);
        var color = phase == Phase.Result || action is "FORK!" or "THREAT!" or "FULL" ? Gold : Rail;
        TinyFont.Draw(d, actionX, y, color, action);
    }
}
