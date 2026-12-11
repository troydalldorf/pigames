using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Sounds;
using Tetris.Bits;

namespace Tetris;

/// <summary>
/// One player's side of the screen: their board, their controller, and the effects on their board.
/// It draws in its own coordinates, with the board's left border at x=0, so player 2's field can be
/// drawn through a <see cref="RotatedDisplay"/> and read correctly from the far seat.
///
/// Controls: stick left/right move (hold to slide), down soft-drops, up rotates clockwise;
/// Blue rotates anticlockwise, Green hard-drops, Red holds.
/// </summary>
public sealed class TetrisField
{
    public const int Cell = 3;
    public const int BoardLeft = 1;     // Cells start at x=1, inside a 1-pixel border.
    public const int Width = 32;        // Border to border.
    public const int CrumbleAt = 26;    // Steps after topping out when the greyed stack crumbles.

    private static readonly Color[] LevelColors =
    {
        Color.FromArgb(61, 123, 255), Color.FromArgb(47, 224, 106), Color.FromArgb(255, 196, 0),
        Color.FromArgb(255, 138, 31), Color.FromArgb(255, 79, 166), Color.FromArgb(180, 107, 255),
        Color.FromArgb(40, 224, 224),
    };
    public static readonly Color Muted = Color.FromArgb(138, 138, 153);
    private static readonly Color Danger = Color.FromArgb(255, 59, 48);
    private static readonly Color FlashGrey = Color.FromArgb(43, 43, 51);

    // Input: held state from the latest read, and presses waiting for the next step.
    private bool left, right, down;
    private bool upWas, blueWas, greenWas, redWas;
    private bool pendingRotateCw, pendingRotateCcw, pendingHardDrop, pendingHold;

    private readonly List<(int X, int Y, int Steps)> lockFlash = new();
    private readonly Particles particles = new();
    private readonly FloatingText pops = new();
    private readonly Afterimage streaks = new(0.2f);
    private readonly GridDissolve dissolve = new();
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly Random fxRandom = new();
    private readonly List<Lightning> bolts = new();
    private int flashSteps;
    private string bannerText = "";
    private int bannerSteps;
    private int levelFlash;
    private int lastMoveSoundStep = int.MinValue;
    private bool crumbled;
    private bool stopped;
    private (bool Red, bool Green)? lightsShown;
    private int lightsWrittenAt = int.MinValue;

    /// <param name="board">The rules for this player.</param>
    /// <param name="boardTop">The y of the board's first row of cells; its top border is the row above.</param>
    public TetrisField(TetrisBoard board, int boardTop)
    {
        Board = board;
        BoardTop = boardTop;
    }

    public TetrisBoard Board { get; }

    /// <summary>Lightning on the board now (a quad sets some off): for tests and tools.</summary>
    public IReadOnlyList<Lightning> Bolts => bolts;
    public int BoardTop { get; }
    public int BoardBottom => BoardTop + Board.Rows * Cell;   // The bottom border's y.

    /// <summary>Steps this field has run, including frozen ones; blinking effects use it.</summary>
    public int Steps { get; private set; }

    /// <summary>The step this board topped out, or -1.</summary>
    public int ToppedOutAt { get; private set; } = -1;

    public bool IsToppedOut => ToppedOutAt >= 0;
    public int StepsSinceTopOut => IsToppedOut ? Steps - ToppedOutAt : 0;

    /// <summary>True when the stack is near the top: the border throbs and Green blinks.</summary>
    public bool InDanger => Board.StackTop < 5 && !IsToppedOut && !stopped;

    public Color LevelColor => LevelColors[(Board.Level - 1) % LevelColors.Length];

    /// <summary>Stops play on this board (the round is over, or time is up); effects carry on.</summary>
    public void Stop() => stopped = true;

    public void ShowBanner(string text, int steps = 40)
    {
        bannerText = text;
        bannerSteps = steps;
    }

    /// <summary>A short sideways rock of this board.</summary>
    public void Thud(int steps = 4) => shake.Start(steps, 1, sidewaysOnly: true);

    public void ReadInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        left = stick.IsLeft();
        right = stick.IsRight();
        down = stick.IsDown();

        var up = stick.IsUp();
        var blue = buttons.IsBluePushed();
        var green = buttons.IsGreenPushed();
        var red = buttons.IsRedPushed();
        if (up && !upWas) pendingRotateCw = true;
        if (blue && !blueWas) pendingRotateCcw = true;
        if (green && !greenWas) pendingHardDrop = true;
        if (red && !redWas) pendingHold = true;
        upWas = up;
        blueWas = blue;
        greenWas = green;
        redWas = red;
    }

    /// <summary>
    /// Red is lit while Hold is available; Green blinks while <paramref name="warn"/> holds.
    /// Each light write is a slow I2C transfer, so the lights are only written when they change,
    /// and every half second in case something else (the pause screen) changed them.
    /// </summary>
    public void LightButtons(IPlayerConsole console, bool warn)
    {
        var playing = !IsToppedOut && !stopped;
        var lights = (Red: playing && Board.Current != null && Board.CanHold, Green: playing && warn && Steps % 10 < 6);
        if (lights == lightsShown && Steps - lightsWrittenAt < TetrisBoard.StepsPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: false, yellow: false);
        lightsShown = lights;
        lightsWrittenAt = Steps;
    }

    /// <summary>Runs one 1/30 s step. Returns what the board did, for the game to react to (rubble, top-out).</summary>
    public List<BoardEvent> Step()
    {
        Steps++;
        // Lightning keeps crackling through the freeze after a quad.
        foreach (var bolt in bolts) bolt.Update();
        bolts.RemoveAll(b => !b.Active);
        if (hitStop.Consume()) return new List<BoardEvent>();
        shake.Update();
        particles.Update();
        pops.Update();
        streaks.Update();
        if (flashSteps > 0) flashSteps--;
        if (bannerSteps > 0) bannerSteps--;
        if (levelFlash > 0) levelFlash--;
        for (var i = lockFlash.Count - 1; i >= 0; i--)
        {
            var f = lockFlash[i];
            if (f.Steps <= 1) lockFlash.RemoveAt(i);
            else lockFlash[i] = f with { Steps = f.Steps - 1 };
        }

        var input = new BoardInput
        {
            Left = left,
            Right = right,
            Down = down,
            RotateClockwise = pendingRotateCw,
            RotateAnticlockwise = pendingRotateCcw,
            HardDrop = pendingHardDrop,
            Hold = pendingHold,
        };
        pendingRotateCw = pendingRotateCcw = pendingHardDrop = pendingHold = false;

        if (IsToppedOut)
        {
            if (StepsSinceTopOut == CrumbleAt) Crumble();
            return new List<BoardEvent>();
        }
        if (stopped) return new List<BoardEvent>();

        var before = Board.Current;
        var (beforeX, beforeRotation, beforeHold) = (before?.X ?? 0, before?.Rotation ?? 0, Board.HoldPiece);
        Board.Step(input);
        if (Board.Current == before && before != null)
        {
            if (before.Rotation != beforeRotation) Sfx.PlayVaried(TetrisSounds.Rotate);
            else if (before.X != beforeX && Steps - lastMoveSoundStep >= 4)
            {
                lastMoveSoundStep = Steps;
                Sfx.PlayVaried(TetrisSounds.Move);
            }
        }
        if (Board.HoldPiece != beforeHold) Sfx.Play(TetrisSounds.Hold);
        if (Board.ClearingRows == null) dissolve.Clear();

        var events = Board.TakeEvents();
        foreach (var e in events)
        {
            switch (e)
            {
                case PieceLocked locked:
                    foreach (var (x, y) in locked.Cells) lockFlash.Add((x, y, 3));
                    if (!events.Any(ev => ev is HardDropped)) Sfx.Play(Sfx.Place);
                    break;
                case HardDropped dropped:
                    Streak(dropped);
                    Sfx.Play(Sfx.Thud, 0.6f);
                    break;
                case LinesCleared cleared:
                    OnLinesCleared(cleared);
                    break;
                case TSpinNoLines:
                    Pop("TSPIN", Pieces.ColorOf(Pieces.T), 0);
                    break;
                case LevelUp up:
                    ShowBanner("LEVEL " + up.Level);
                    levelFlash = 20;
                    Sfx.Play(Sfx.LevelUp);
                    break;
                case GarbageLanded:
                    Sfx.Play(TetrisSounds.Garbage);
                    Thud();
                    break;
                case ToppedOut:
                    ToppedOutAt = Steps;
                    break;
            }
        }
        dissolve.Update();
        return events;
    }

    // A fading line down the middle of each column the piece fell through.
    private void Streak(HardDropped drop)
    {
        if (drop.Rows <= 0) return;
        var color = Pieces.ColorOf(drop.Type);
        foreach (var column in drop.Cells.GroupBy(c => c.X))
        {
            var landedTop = column.Min(c => c.Y);
            var fromTop = Math.Max(0, landedTop - drop.Rows);
            if (landedTop <= fromTop) continue;
            streaks.Add(BoardLeft + column.Key * Cell + 1, BoardTop + fromTop * Cell, 1, (landedTop - fromTop) * Cell, color);
        }
    }

    private void OnLinesCleared(LinesCleared c)
    {
        // Rows flash for a few steps, then dissolve from the centre out, throwing their pixels.
        var cells = c.Rows.SelectMany(y => Enumerable.Range(0, TetrisBoard.Columns).Select(x => (x, y)));
        dissolve.Start(cells, GridDissolve.CentreOut(TetrisBoard.Columns), ThrowCell, delay: 3);

        if (c.Count == 4) Sfx.Play(TetrisSounds.Quad);
        else Sfx.Play(Sfx.Clear, pitch: 1 + 0.08f * (c.Count - 1));
        if (c.Combo >= 2) Sfx.Play(Sfx.Combo, pitch: 1 + 0.06f * Math.Min(c.Combo, 8));

        var line = 0;
        if (c.TSpin) Pop("TSPIN " + c.Count, Pieces.ColorOf(Pieces.T), line++);
        if (c.Count == 4) Pop("QUAD", Color.White, line++);
        if (c.BackToBack) Pop("B2B", Color.FromArgb(255, 79, 166), line++);
        if (c.Combo >= 2) Pop(c.Combo < 9 ? "COMBO " + (c.Combo + 1) : "COMBO" + (c.Combo + 1), Color.FromArgb(255, 196, 0), line++);
        if (c.Perfect) Pop("PERFECT", Color.FromArgb(47, 224, 106), line);

        if (c.Count == 4 || c.Perfect)
        {
            // Freeze, then a thud: a sideways rock of the board and a flash behind it.
            hitStop.Trigger(6);
            Thud(6);
            flashSteps = 3;
            if (c.Count == 4) Strike(c.Rows);
        }
        else if (c.TSpin)
        {
            hitStop.Trigger(3);
            Thud();
        }

        if (c.Perfect)
        {
            for (var i = 0; i < 60; i++)
                particles.Add(BoardLeft + Rand(0, 30), BoardTop + Rand(0, Board.Rows * Cell), Rand(-1, 1), Rand(-1.4f, 0.2f),
                    Pieces.ColorOf(i % Pieces.Count), (int)Rand(18, 32));
        }
    }

    // A quad: a bolt strikes down from the top of the board into the cleared rows, and lightning
    // crackles along each of them while they flash.
    private void Strike(int[] rows)
    {
        var clip = new Rectangle(BoardLeft, BoardTop, Width - 2, Board.Rows * Cell);
        var right = BoardLeft + TetrisBoard.Columns * Cell - 1;
        foreach (var row in rows)
        {
            var y = BoardTop + row * Cell + 1;
            bolts.Add(new Lightning(BoardLeft, y, right, y)
            {
                Roughness = 0.07f, Forks = 0, Glow = false, Life = 14, GlowColor = LevelColor, Clip = clip,
            });
        }
        var bottom = BoardTop + rows.Max() * Cell + 1;
        var landX = BoardLeft + (int)Rand(6, 24);
        bolts.Add(new Lightning(landX + Rand(-6, 6), BoardTop, landX, bottom) { Forks = 3, Life = 14, Clip = clip });
    }

    private void ThrowCell(int x, int y)
    {
        var cell = Board.Cells[y, x];
        if (cell == 0) return;
        var color = Pieces.ColorOfCell(cell);
        var (px, py) = CellCentre(x, y);
        var outward = x < TetrisBoard.Columns / 2 ? -1 : 1;
        for (var i = 0; i < 4; i++)
            particles.Add(px + Rand(-1, 1), py + Rand(-1, 1), outward * Rand(0.2f, 1f), Rand(-1.2f, 0.1f), color, (int)Rand(14, 24));
    }

    // The greyed stack falls apart into dust.
    private void Crumble()
    {
        crumbled = true;
        for (var y = 0; y < Board.Rows; y++)
        for (var x = 0; x < TetrisBoard.Columns; x++)
        {
            if (Board.Cells[y, x] == 0) continue;
            var (px, py) = CellCentre(x, y);
            for (var i = 0; i < 2; i++)
                particles.Add(px + Rand(-1, 1), py + Rand(-1, 1), Rand(-0.5f, 0.5f), Rand(-0.6f, 0.3f), Pieces.GarbageColor, (int)Rand(14, 26));
        }
    }

    /// <summary>Pop-up text over the middle of the board; <paramref name="line"/> stacks several.</summary>
    private void Pop(string text, Color color, int line) =>
        pops.Add(text, Width / 2, BoardTop + Board.Rows * Cell / 2 - 6 + line * 6, color, 34);

    /// <summary>The centre of a cell, in this field's coordinates.</summary>
    public (float X, float Y) CellCentre(float x, float y) => (BoardLeft + x * Cell + 1, BoardTop + y * Cell + 1);

    private float Rand(float min, float max) => min + (float)fxRandom.NextDouble() * (max - min);

    /// <summary>Draws the board, the piece and its effects, in this field's coordinates.</summary>
    public void Draw(IDisplay display)
    {
        var d = new OffsetDisplay(display);
        shake.Apply(d);
        if (flashSteps > 0) d.DrawRectangle(BoardLeft, BoardTop, Width - 2, Board.Rows * Cell, FlashGrey, FlashGrey);
        DrawBorder(d);
        streaks.Draw(d);
        DrawStack(d);
        DrawPiece(d);
        foreach (var bolt in bolts) bolt.Draw(d);
        particles.Draw(display);
        pops.Draw(d);
        DrawBanner(d);
    }

    private void DrawBorder(IDisplay d)
    {
        // White flashes on a level-up; a throbbing red when the stack nears the top.
        var color = levelFlash > 0 && levelFlash % 6 < 3 ? Color.White
            : InDanger ? (Steps % 12 < 6 ? Danger : ColorFx.Dim(Danger, 0.4f))
            : ColorFx.Dim(LevelColor, 0.55f);
        for (var y = BoardTop - 1; y <= BoardBottom; y++)
        {
            d.SetPixel(0, y, color);
            d.SetPixel(Width - 1, y, color);
        }
        for (var x = 0; x < Width; x++)
        {
            d.SetPixel(x, BoardTop - 1, color);
            d.SetPixel(x, BoardBottom, color);
        }
    }

    private void DrawStack(IDisplay d)
    {
        if (crumbled) return;
        // After a top-out the stack turns grey from the bottom up, one row a step.
        var greyFrom = IsToppedOut ? Board.Rows - StepsSinceTopOut : Board.Rows;
        var clearing = Board.ClearingRows;
        var flashOn = clearing != null && Board.ClearProgress < 4 && Board.ClearProgress % 2 == 0;

        for (var y = 0; y < Board.Rows; y++)
        {
            var clearingRow = clearing != null && clearing.Contains(y);
            for (var x = 0; x < TetrisBoard.Columns; x++)
            {
                var cell = Board.Cells[y, x];
                if (cell == 0 || (clearingRow && dissolve.IsGone(x, y))) continue;
                if (clearingRow && flashOn) DrawCell(d, x, y, Color.White, solid: true);
                else if (y >= greyFrom) DrawCell(d, x, y, Pieces.GarbageColor);
                else DrawCell(d, x, y, Pieces.ColorOfCell(cell));
            }
        }
        foreach (var (x, y, _) in lockFlash)
            if (y >= 0 && Board.Cells[y, x] != 0) DrawCell(d, x, y, Color.White, solid: true);
    }

    private void DrawPiece(IDisplay d)
    {
        var p = Board.Current;
        if (p == null || stopped) return;
        var cells = Pieces.Cells[p.Type][p.Rotation];
        var color = Pieces.ColorOf(p.Type);

        var ghostY = Board.GhostY();
        var ghost = ColorFx.Dim(color, 0.22f);
        foreach (var (cx, cy) in cells)
            if (ghostY + cy >= 0)
                d.DrawRectangle(BoardLeft + (p.X + cx) * Cell, BoardTop + (ghostY + cy) * Cell, Cell, Cell, ghost);

        foreach (var (cx, cy) in cells)
            if (p.Y + cy >= 0)
                DrawCell(d, p.X + cx, p.Y + cy, color);
    }

    /// <summary>A 3x3 cell: a bright ring around a darker centre, or solid.</summary>
    private void DrawCell(IDisplay d, int x, int y, Color color, bool solid = false)
    {
        var px = BoardLeft + x * Cell;
        var py = BoardTop + y * Cell;
        d.DrawRectangle(px, py, Cell, Cell, color);
        d.SetPixel(px + 1, py + 1, solid ? color : ColorFx.Dim(color, 0.45f));
    }

    private void DrawBanner(IDisplay d)
    {
        if (bannerSteps <= 0 || IsToppedOut) return;
        var y = BoardTop + Board.Rows * Cell * 2 / 3; // Below the pop-ups, which start mid-board.
        d.DrawRectangle(1, y - 2, Width - 2, TinyFont.CharHeight + 4, Color.Black, Color.Black);
        TinyFont.DrawCentered(d, Width / 2, y, Color.White, bannerText);
    }

    /// <summary>One or two blinking lines on a black strip across the middle of the board.</summary>
    public void DrawMessage(IDisplay d, Color color, string line1, string? line2 = null, Color? line2Color = null)
    {
        var y = BoardTop + Board.Rows * Cell / 2 - 6;
        var height = line2 == null ? 9 : 15;
        d.DrawRectangle(1, y - 2, Width - 2, height, Color.Black, Color.Black);
        var shown = Steps % 20 < 14 ? color : ColorFx.Dim(color, 0.5f);
        TinyFont.DrawCentered(d, Width / 2, y, shown, line1);
        if (line2 != null) TinyFont.DrawCentered(d, Width / 2, y + 6, line2Color ?? Color.White, line2);
    }

    /// <summary>A piece at <paramref name="size"/> pixels per cell, in its spawn rotation, top-left at (x, y).</summary>
    public static void DrawMini(IDisplay d, int type, int x, int y, Color color, int size = 2)
    {
        var cells = Pieces.Cells[type][0];
        var minX = cells.Min(c => c.X);
        var minY = cells.Min(c => c.Y);
        foreach (var (cx, cy) in cells)
            d.DrawRectangle(x + (cx - minX) * size, y + (cy - minY) * size, size, size, color, color);
    }
}
