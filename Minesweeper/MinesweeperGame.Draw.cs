using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Minesweeper;

public sealed partial class MinesweeperGame
{
    // Layout: a 7-row strip across the top, then the board in 6-pixel cells (a 5x5 tile and a gap).
    private const int Pitch = 6;
    private const int Tile = 5;
    private const int BoardTop = 8;
    private const int ViewHeight = Canvas.Size - BoardTop;
    private const int CameraMargin = 14;

    private static readonly Color TileBody = Color.FromArgb(56, 64, 92);
    private static readonly Color TileLight = Color.FromArgb(112, 124, 164);
    private static readonly Color TileShade = Color.FromArgb(26, 30, 46);
    private static readonly Color Floor = Color.FromArgb(14, 16, 26);
    private static readonly Color PopColor = Color.FromArgb(120, 150, 210);
    private static readonly Color FlagRed = Color.FromArgb(255, 50, 40);
    private static readonly Color Pole = Color.FromArgb(225, 225, 235);
    private static readonly Color Spike = Color.FromArgb(215, 215, 225);
    private static readonly Color MineBody = Color.FromArgb(20, 20, 26);
    private static readonly Color HudBack = Color.FromArgb(10, 10, 18);
    private static readonly Color Counter = Color.FromArgb(255, 72, 52);
    private static readonly Color Gold = Color.FromArgb(255, 196, 0);
    private static readonly Color Dull = Color.FromArgb(110, 110, 130);

    internal static readonly Color[] NumberColors =
    {
        Color.Empty,
        Color.FromArgb(70, 150, 255),    // 1 blue
        Color.FromArgb(60, 220, 90),     // 2 green
        Color.FromArgb(255, 70, 60),     // 3 red
        Color.FromArgb(190, 100, 255),   // 4 violet
        Color.FromArgb(255, 150, 30),    // 5 orange
        Color.FromArgb(40, 220, 220),    // 6 cyan
        Color.FromArgb(255, 255, 255),   // 7 white
        Color.FromArgb(160, 160, 180),   // 8 grey
    };

    private readonly Canvas canvas = new();
    private readonly OffsetDisplay shakeProbe = new(new Canvas());

    private int BoardWidth => field.Width * Pitch - 1;
    private int BoardHeight => field.Height * Pitch - 1;
    private bool FitsOnScreen => BoardWidth <= Canvas.Size && BoardHeight <= ViewHeight;
    private int ActiveSeat => mode == MinesweeperMode.Hunt ? turn : 1;

    // ---------- Camera ----------

    private void UpdateCamera()
    {
        var seat = seats[ActiveSeat];
        var tx = CameraTarget(camX, seat.X * Pitch, BoardWidth, Canvas.Size);
        var ty = CameraTarget(camY, seat.Y * Pitch, BoardHeight, ViewHeight);
        if (camSnap)
        {
            camX = tx;
            camY = ty;
            camSnap = false;
            return;
        }
        camX += (tx - camX) * 0.25f;
        camY += (ty - camY) * 0.25f;
        if (Math.Abs(tx - camX) < 0.2f) camX = tx;
        if (Math.Abs(ty - camY) < 0.2f) camY = ty;
    }

    private static float CameraTarget(float now, int cursor, int board, int view)
    {
        if (board <= view) return -((view - board) / 2);
        var target = now;
        if (cursor - target < CameraMargin) target = cursor - CameraMargin;
        if (cursor + Tile - target > view - CameraMargin) target = cursor + Tile - (view - CameraMargin);
        return Math.Clamp(target, -2, board - view + 2);
    }

    private int CamX => (int)MathF.Round(camX);
    private int CamY => (int)MathF.Round(camY);

    private (int X, int Y) CellCorner(int cell) => (cell % field.Width * Pitch - CamX, BoardTop + cell / field.Width * Pitch - CamY);

    private (int X, int Y) CellCentre(int cell)
    {
        var (x, y) = CellCorner(cell);
        return (x + 2, y + 2);
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        canvas.Clear();
        flash.Draw(canvas);
        if (Phase == MinesweeperPhase.Pick)
        {
            DrawPicker();
        }
        else
        {
            var seat = seats[ActiveSeat];
            var map = seat.Yellow && !FitsOnScreen && Phase is MinesweeperPhase.Ready or MinesweeperPhase.Play;
            if (map) DrawMap();
            else DrawBoard();
            DrawHud();
        }
        foreach (var r in rings) r.Draw(canvas);
        particles.Draw(canvas);
        pops.Draw(canvas);
        if (Phase == MinesweeperPhase.Intro) DrawIntro();
        if (Phase == MinesweeperPhase.Over) DrawCard();

        var fold = 1f;
        if (Phase == MinesweeperPhase.Flip)
        {
            var u = Math.Clamp((step - phaseAt) / (FlipSteps / 2f), 0, 2);
            fold = u < 1 ? MathF.Cos(u * MathF.PI / 2) : MathF.Sin((u - 1) * MathF.PI / 2);
        }
        shake.Apply(shakeProbe);
        canvas.Blit(display, viewer == 2, fold, shakeProbe.OffsetX, shakeProbe.OffsetY);
    }

    private void DrawBoard()
    {
        var (left, top) = CellCorner(0);
        canvas.DrawRectangle(left - 2, top - 2, BoardWidth + 4, BoardHeight + 4, Color.FromArgb(34, 38, 58));
        for (var y = 0; y < field.Height; y++)
        {
            var sy = top + y * Pitch;
            if (sy > Canvas.Size || sy + Tile < BoardTop) continue;
            for (var x = 0; x < field.Width; x++)
            {
                var sx = left + x * Pitch;
                if (sx > Canvas.Size || sx + Tile < 0) continue;
                DrawCell(y * field.Width + x, sx, sy);
            }
        }
        DrawMarkers();
        if (Phase is MinesweeperPhase.Ready or MinesweeperPhase.Play or MinesweeperPhase.Generating) DrawCursor();
    }

    private bool Pressing(int cell)
    {
        if (Phase != MinesweeperPhase.Play && Phase != MinesweeperPhase.Ready || !CanAct(ActiveSeat)) return false;
        var seat = seats[ActiveSeat];
        var at = CursorCell(ActiveSeat);
        if (field.State(cell) != CellState.Hidden) return false;
        if (seat.Green && (cell == at || mode == MinesweeperMode.Solo && field.State(at) == CellState.Revealed && field.Neighbours(at).Contains(cell)))
            return true;
        // A dig on a number that isn't ready shows the cells it's counting.
        return step - nudgeAt < 12 && nudgeCell >= 0 && step % 4 < 2 && field.Neighbours(nudgeCell).Contains(cell);
    }

    private void DrawCell(int cell, int sx, int sy)
    {
        var state = field.State(cell);
        var mine = field.Laid && field.IsMine(cell);
        var open = state == CellState.Revealed && step >= openAt[cell];

        if (mine && state != CellState.Flagged && owner[cell] == 0)
        {
            // A lost board's mines go off in a chain; a finished hunt shows its unclaimed mines.
            if (cell == struck)
            {
                var pulse = (step / 3) % 2 == 0;
                DrawMine(sx, sy, pulse ? Color.FromArgb(255, 40, 30) : Color.FromArgb(190, 20, 20));
                return;
            }
            if (step >= blowAt[cell])
            {
                var age = step - blowAt[cell];
                var floor = mode == MinesweeperMode.Hunt ? Color.FromArgb(46, 46, 58)
                    : age < 4 ? Color.FromArgb(255, 220, 120) : Color.FromArgb(110, 22, 14);
                DrawMine(sx, sy, floor);
                return;
            }
            open = false;
        }

        if (open && mine)
        {
            DrawClaimed(cell, sx, sy);
            return;
        }

        if (!open)
        {
            if (Pressing(cell))
            {
                canvas.DrawRectangle(sx, sy, Tile, Tile, Color.FromArgb(30, 34, 50), Color.FromArgb(30, 34, 50));
                return;
            }
            DrawTile(sx, sy, Shimmer(cell));
            if (state == CellState.Flagged && step >= flagAt[cell])
            {
                var lift = step - flagAt[cell] < 3 ? 1 : 0;
                DrawFlag(sx, sy - lift, FlagRed);
                if (Phase == MinesweeperPhase.Lost && !mine && step - phaseAt > 14)
                {
                    var x = Color.FromArgb(255, 230, 60);
                    canvas.DrawLine(sx, sy, sx + 4, sy + 4, x);
                    canvas.DrawLine(sx + 4, sy, sx, sy + 4, x);
                }
            }
            return;
        }

        var floorColor = Floor;
        var pop = step - openAt[cell];
        if (pop < 6) floorColor = Mix(PopColor, Floor, pop / 6f);
        floorColor = Glow(cell, floorColor);
        canvas.DrawRectangle(sx, sy, Tile, Tile, floorColor, floorColor);
        var n = field.Number(cell);
        if (n == 0) return;
        var color = NumberColors[n];
        if (mode == MinesweeperMode.Solo && field.FlagsAround(cell) >= n) color = ColorFx.Dim(color, 0.32f);
        TinyFont.Draw(canvas, sx + 1, sy, color, n.ToString());
    }

    /// <summary>A light that sweeps across an untouched board while it waits for the first dig.</summary>
    private float Shimmer(int cell)
    {
        if (Phase != MinesweeperPhase.Ready) return 0;
        var d = cell % field.Width + cell / field.Width;
        var wave = (step - phaseAt) / 2 % (field.Width + field.Height + 24);
        var off = Math.Abs(d - wave);
        return off < 2 ? (2 - off) * 0.25f : 0;
    }

    /// <summary>A cleared board glows in waves of its colour.</summary>
    private Color Glow(int cell, Color floor)
    {
        if (mode != MinesweeperMode.Solo || Phase is not (MinesweeperPhase.Won or MinesweeperPhase.Over) || !won) return floor;
        var t = step - celebrateFrom;
        if (t < 0) return floor;
        var d = cell % field.Width + cell / field.Width;
        var wave = t * 0.8f % (field.Width + field.Height + 16);
        var off = MathF.Abs(d - wave);
        if (off >= 3) return floor;
        return Mix(ColorFx.Dim(Level.Color, 0.55f), floor, off / 3);
    }

    private void DrawTile(int sx, int sy, float bright)
    {
        var body = bright > 0 ? Mix(TileLight, TileBody, 1 - bright) : TileBody;
        canvas.DrawRectangle(sx, sy, Tile, Tile, body, body);
        var light = bright > 0 ? Mix(Color.White, TileLight, 1 - bright) : TileLight;
        canvas.DrawLine(sx, sy, sx + Tile - 2, sy, light);
        canvas.DrawLine(sx, sy, sx, sy + Tile - 2, light);
        canvas.DrawLine(sx + 1, sy + Tile - 1, sx + Tile - 1, sy + Tile - 1, TileShade);
        canvas.DrawLine(sx + Tile - 1, sy + 1, sx + Tile - 1, sy + Tile - 1, TileShade);
    }

    private void DrawFlag(int sx, int sy, Color pennant)
    {
        canvas.DrawLine(sx + 1, sy + 1, sx + 1, sy + 4, Pole);
        canvas.SetPixel(sx + 2, sy + 1, pennant);
        canvas.SetPixel(sx + 3, sy + 1, pennant);
        canvas.SetPixel(sx + 2, sy + 2, pennant);
        canvas.SetPixel(sx + 3, sy + 2, ColorFx.Dim(pennant, 0.6f));
    }

    private void DrawMine(int sx, int sy, Color floor)
    {
        canvas.DrawRectangle(sx, sy, Tile, Tile, floor, floor);
        canvas.DrawRectangle(sx + 1, sy + 1, 3, 3, MineBody, MineBody);
        canvas.SetPixel(sx + 2, sy, Spike);
        canvas.SetPixel(sx, sy + 2, Spike);
        canvas.SetPixel(sx + 4, sy + 2, Spike);
        canvas.SetPixel(sx + 2, sy + 4, Spike);
        canvas.SetPixel(sx + 1, sy + 1, Color.FromArgb(150, 150, 160));
    }

    private void DrawClaimed(int cell, int sx, int sy)
    {
        var color = PlayerColor(owner[cell]);
        var age = step - flagAt[cell];
        var floor = age < 5 ? Mix(color, ColorFx.Dim(color, 0.22f), age / 5f) : ColorFx.Dim(color, 0.22f);
        canvas.DrawRectangle(sx, sy, Tile, Tile, floor, floor);
        DrawFlag(sx, sy - (age < 3 ? 1 : 0), color);
    }

    /// <summary>The hint's cell, and in Mine Hunt the rival's last dig.</summary>
    private void DrawMarkers()
    {
        if (hintCell >= 0 && step - hintAt < 90 && field.State(hintCell) != CellState.Revealed && step % 10 < 7)
        {
            var (sx, sy) = CellCorner(hintCell);
            canvas.DrawRectangle(sx - 1, sy - 1, Tile + 2, Tile + 2, Color.FromArgb(80, 255, 120));
        }
        if (mode == MinesweeperMode.Hunt && lastDig >= 0 && lastDigBy != turn && step - lastDigAt < 150)
        {
            var (sx, sy) = CellCorner(lastDig);
            var fade = 1 - (step - lastDigAt) / 150f;
            canvas.DrawRectangle(sx - 1, sy - 1, Tile + 2, Tile + 2, ColorFx.Dim(PlayerColor(lastDigBy), 0.3f + 0.6f * fade));
        }
    }

    private void DrawCursor()
    {
        var seat = seats[ActiveSeat];
        var x = (int)MathF.Round(seat.GlideX) - CamX - 1;
        var y = BoardTop + (int)MathF.Round(seat.GlideY) - CamY - 1;
        var baseColor = mode == MinesweeperMode.Hunt ? PlayerColor(turn) : Color.FromArgb(255, 230, 90);
        var color = step < seat.BumpUntil ? Color.FromArgb(255, 40, 40)
            : Mix(Color.White, baseColor, (MathF.Sin(step * 0.25f) + 1) / 2);
        const int s = Tile + 1;
        foreach (var (cx, cy, dx, dy) in new[] { (x, y, 1, 1), (x + s, y, -1, 1), (x, y + s, 1, -1), (x + s, y + s, -1, -1) })
        {
            canvas.SetPixel(cx, cy, color);
            canvas.SetPixel(cx + dx, cy, color);
            canvas.SetPixel(cx, cy + dy, color);
        }
    }

    // ---------- The whole board at once ----------

    private void DrawMap()
    {
        var s = Math.Max(1, Math.Min(Canvas.Size / field.Width, ViewHeight / field.Height));
        var block = s >= 3 ? s - 1 : s;
        var ox = (Canvas.Size - field.Width * s) / 2;
        var oy = BoardTop + (ViewHeight - field.Height * s) / 2;
        for (var c = 0; c < field.Cells; c++)
        {
            var color = MapColor(c);
            var x = ox + c % field.Width * s;
            var y = oy + c / field.Width * s;
            canvas.DrawRectangle(x, y, block, block, color, color);
        }
        // Where the normal view is looking.
        var vx = ox + (int)MathF.Floor(camX / Pitch * s);
        var vy = oy + (int)MathF.Floor(camY / Pitch * s);
        canvas.DrawRectangle(vx - 1, vy - 1, Canvas.Size / Pitch * s + 2, ViewHeight / Pitch * s + 2, Color.FromArgb(90, 90, 120));
        var seat = seats[ActiveSeat];
        if (step % 8 < 5)
            canvas.DrawRectangle(ox + seat.X * s, oy + seat.Y * s, block, block, Color.White, Color.White);
    }

    private Color MapColor(int cell)
    {
        var state = field.State(cell);
        if (state == CellState.Flagged) return FlagRed;
        if (state != CellState.Revealed) return Color.FromArgb(52, 58, 82);
        if (field.IsMine(cell)) return owner[cell] > 0 ? PlayerColor(owner[cell]) : Color.FromArgb(255, 120, 40);
        var n = field.Number(cell);
        return n == 0 ? Color.FromArgb(12, 12, 20) : ColorFx.Dim(NumberColors[n], 0.55f);
    }

    // ---------- The strip ----------

    private void DrawHud()
    {
        canvas.DrawRectangle(0, 0, Canvas.Size, BoardTop - 1, HudBack, HudBack);
        if (mode == MinesweeperMode.Hunt)
        {
            var me = viewer;
            var rival = 3 - me;
            var mine = PlayerColor(me);
            DrawHudFlag(1, mine);
            TinyFont.Draw(canvas, 6, 1, mine, claimed[me].ToString());
            var rivalText = claimed[rival].ToString();
            TinyFont.Draw(canvas, 58 - TinyFont.Width(rivalText), 1, ColorFx.Dim(PlayerColor(rival), 0.8f), rivalText);
            DrawHudFlag(59, ColorFx.Dim(PlayerColor(rival), 0.8f));
            var left = (field.MineCount - claimed[1] - claimed[2]).ToString();
            TinyFont.DrawCentered(canvas, 32, 1, Dull, left);
            return;
        }
        var count = field.MineCount - field.Flags;
        var countText = count < 0 ? "-" + Math.Min(99, -count).ToString("00") : count.ToString("000");
        TinyFont.Draw(canvas, 2, 1, Counter, countText);
        var time = Seconds.ToString("000");
        var timeColor = step - hintAt < 36 && Hints > 0 && step % 6 < 3 ? Color.White : Counter;
        TinyFont.Draw(canvas, 62 - TinyFont.Width(time), 1, timeColor, time);
        DrawFace(29, 0);
    }

    private void DrawHudFlag(int x, Color color)
    {
        canvas.DrawLine(x, 1, x, 5, Pole);
        canvas.DrawRectangle(x + 1, 1, 2, 2, color, color);
    }

    private static readonly string[] FaceSmile = { ".YYYY.", "YEYYEY", "YYYYYY", "YMYYMY", "YYMMYY", ".YYYY." };
    private static readonly string[] FaceOh = { ".YYYY.", "YEYYEY", "YYYYYY", "YYMMYY", "YYMMYY", ".YYYY." };
    private static readonly string[] FaceDead = { ".YYYY.", "YXYYXY", "YYYYYY", "YYMMYY", "YMYYMY", ".YYYY." };
    private static readonly string[] FaceCool = { ".YYYY.", "GGGGGG", "YGYYGY", "YMYYMY", "YYMMYY", ".YYYY." };

    /// <summary>A small face that reacts: wide-eyed while you press, shades when you win, crosses when you lose.</summary>
    private void DrawFace(int x, int y)
    {
        var face = Phase switch
        {
            MinesweeperPhase.Lost => FaceDead,
            MinesweeperPhase.Over when !won => FaceDead,
            MinesweeperPhase.Won or MinesweeperPhase.Over => FaceCool,
            _ when seats[1].Green && CanAct(1) => FaceOh,
            MinesweeperPhase.Generating => FaceOh,
            _ => FaceSmile,
        };
        var yellow = Color.FromArgb(255, 205, 40);
        for (var j = 0; j < face.Length; j++)
        for (var i = 0; i < face[j].Length; i++)
        {
            var c = face[j][i] switch
            {
                'Y' => yellow,
                'E' or 'M' => Color.FromArgb(60, 36, 0),
                'X' => Color.FromArgb(200, 0, 0),
                'G' => Color.FromArgb(16, 16, 24),
                _ => Color.Empty,
            };
            if (!c.IsEmpty) canvas.SetPixel(x + i, y + j, c);
        }
    }

    // ---------- Cards ----------

    private void DrawPicker()
    {
        // A dim field of tiles behind, with a light running across it.
        for (var y = 0; y < 11; y++)
        for (var x = 0; x < 11; x++)
        {
            var d = x + y - step / 3 % 40;
            var lit = Math.Abs(d) < 2 ? 0.5f - Math.Abs(d) * 0.2f : 0;
            var body = Mix(Color.FromArgb(40, 46, 70), Color.FromArgb(14, 16, 26), 1 - lit);
            canvas.DrawRectangle(x * Pitch - 1, y * Pitch - 2, Tile, Tile, body, body);
        }
        canvas.DrawRectangle(0, 0, Canvas.Size, 10, Color.Black, Color.Black);
        TinyFont.DrawCentered(canvas, 32, 2, Gold, "MINESWEEPER");

        for (var i = 0; i < 3; i++)
        {
            var l = Levels[i];
            var top = CardTop(i);
            var chosen = i == pick;
            var frame = chosen ? Mix(l.Color, Color.White, (MathF.Sin(step * 0.15f) + 1) / 4) : Color.FromArgb(40, 42, 60);
            canvas.DrawRectangle(3, top, 58, 11, frame, Color.FromArgb(6, 6, 12));
            TinyFont.Draw(canvas, 6, top + 3, chosen ? l.Color : ColorFx.Dim(l.Color, 0.45f), l.Name);
            var size = $"{l.Width}X{l.Height}";
            TinyFont.Draw(canvas, 58 - TinyFont.Width(size), top + 3, chosen ? Color.White : Dull, size);
        }

        canvas.DrawRectangle(0, 49, Canvas.Size, 15, Color.Black, Color.Black);
        var level = Levels[pick];
        TinyFont.DrawCentered(canvas, 32, 51, Color.FromArgb(200, 200, 215), level.Mines + " MINES");
        var line = best[pick] > 0 && step / 60 % 2 == 0 ? "BEST " + best[pick] : "NO GUESSWORK";
        TinyFont.DrawCentered(canvas, 32, 58, line.StartsWith("BEST") ? Gold : Color.FromArgb(60, 200, 255), line);
    }

    private void DrawIntro()
    {
        // Each player reads their half the right way up.
        foreach (var view in new IDisplay[] { canvas, new RotatedDisplay(canvas) })
        {
            view.DrawRectangle(4, 36, 56, 22, Color.FromArgb(70, 70, 100), Color.FromArgb(8, 8, 16));
            TinyFont.DrawCentered(view, 32, 39, Gold, "MINE HUNT");
            TinyFont.DrawCentered(view, 32, 46, Color.White, "FIND " + HuntTarget + " MINES");
            TinyFont.DrawCentered(view, 32, 52, Dull, "TO WIN");
        }
    }

    private void DrawCard()
    {
        canvas.Dim(0.3f);
        var ready = step - cardAt >= CardDelay;
        if (mode == MinesweeperMode.Hunt)
        {
            var w = Winner;
            var c = PlayerColor(w);
            canvas.DrawRectangle(5, 18, 54, 28, c, Color.FromArgb(8, 8, 16));
            TinyFont.DrawCentered(canvas, 32, 22, c, $"P{w} WINS");
            var score = $"{claimed[w]} - {claimed[3 - w]}";
            TinyFont.DrawCentered(canvas, 32, 31, Color.White, score);
            if (ready && step % 30 < 20) TinyFont.DrawCentered(canvas, 32, 39, Dull, "GREEN");
            return;
        }
        var edge = won ? Level.Color : Color.FromArgb(255, 60, 40);
        canvas.DrawRectangle(4, 13, 56, 39, edge, Color.FromArgb(8, 8, 16));
        TinyFont.DrawCentered(canvas, 32, 17, edge, won ? "CLEARED!" : "BOOM");
        TinyFont.DrawCentered(canvas, 32, 25, Color.White, "TIME " + Seconds);
        TinyFont.DrawCentered(canvas, 32, 33, Color.White, "SCORE " + FinalScore);
        var newBest = FinalScore > best[levelIndex];
        if (newBest) { if (step % 20 < 14) TinyFont.DrawCentered(canvas, 32, 42, Gold, "NEW BEST"); }
        else TinyFont.DrawCentered(canvas, 32, 42, ColorFx.Dim(Gold, 0.6f), "BEST " + best[levelIndex]);
    }

    // ---------- Helpers ----------

    /// <summary>Blends from <paramref name="b"/> (at 1) to <paramref name="a"/> (at 0).</summary>
    private static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }
}
