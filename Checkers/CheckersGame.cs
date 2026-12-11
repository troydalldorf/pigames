using System.Drawing;
using Checkers.Bits;
using Core;
using Core.Fonts;
using Core.Inputs;
using Core.Sounds;

namespace Checkers;

public enum CheckersMode { Versus, VsComputer }

public partial class CheckersGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    private const int SlideMs = 250;
    private readonly CheckersMode mode;
    private readonly Func<long> clock;
    private readonly Dictionary<string, int> repetitions = new();
    private readonly Buttons?[] shownLights = new Buttons?[3];
    private readonly long[] refreshLightsAt = new long[3];
    private CheckersBoard board;
    private Point cursor;
    private Point? selected;
    private Buttons previousButtons;
    private JoystickDirection heldStick;
    private long repeatAt;
    private long bumpUntil;
    private long computerAt;
    private Task<Move>? thinking;
    private Move? computerMove;
    private Slide? slide;
    private GameOverState outcome;

    private sealed record Slide(Move Move, CheckerPiece Piece, CheckerPiece Captured, long Start);

    public CheckersGame(IFontFactory fontFactory) : this(CheckersMode.Versus) { }

    public CheckersGame(CheckersMode mode = CheckersMode.Versus)
        : this(mode, new CheckersBoard(), () => Environment.TickCount64) { }

    internal CheckersGame(CheckersMode mode, CheckersBoard board, Func<long> clock)
    {
        this.mode = mode;
        this.clock = clock;
        this.board = board;
        repetitions[board.RepetitionKey()] = 1;
        cursor = board.Moves[0].From;
    }

    internal CheckersBoard Board => board;
    public GameOverState State { get; private set; }
    private bool ComputerTurn => mode == CheckersMode.VsComputer && board.Turn == 2;
    private bool Ready => slide == null && outcome == GameOverState.None;

    public void HandleInput(IPlayerConsole console) => ReadSeat(1, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode == CheckersMode.Versus) ReadSeat(2, new PlayerConsoleInversionDecorator(console));
        else ShowLights(2, console, Buttons.None);
    }

    private void ReadSeat(int player, IPlayerConsole console)
    {
        if (player != board.Turn || outcome != GameOverState.None)
        {
            ShowLights(player, console, Buttons.None);
            return;
        }

        var buttons = console.ReadButtons();
        var pressed = buttons & ~previousButtons;
        previousButtons = buttons;
        if (Ready)
        {
            MoveCursor(console.ReadJoystick());
            if (pressed.IsBluePushed()) Blue();
            else if (pressed.IsGreenPushed()) Green();
        }

        var lights = Buttons.None;
        if (Ready && player == board.Turn)
        {
            lights = Buttons.Blue;
            if (CanPick(cursor) || board.Moves.Any(m => m.From == selected && m.To == cursor))
                lights |= Buttons.Green;
        }
        ShowLights(player, console, lights);
    }

    private void ShowLights(int player, IPlayerConsole console, Buttons lights)
    {
        var now = clock();
        if (shownLights[player] == lights && now < refreshLightsAt[player]) return;
        console.LightButtons(false, lights.IsGreenPushed(), lights.IsBluePushed(), false);
        shownLights[player] = lights;
        refreshLightsAt[player] = now + 600;
    }

    private void MoveCursor(JoystickDirection stick)
    {
        var now = clock();
        var changed = stick != heldStick;
        heldStick = stick;
        if (stick == JoystickDirection.None || (!changed && now < repeatAt)) return;
        repeatAt = now + (changed ? 320 : 130);
        var dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        var dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        var before = cursor;
        MoveCursor(dx, dy);
        if (cursor != before) Sfx.Play(Sfx.Tick, 0.6f);
    }

    private void MoveCursor(int dx, int dy)
    {
        if (selected is not Point from)
        {
            cursor = new(Math.Clamp(cursor.X + dx, 0, 7), Math.Clamp(cursor.Y + dy, 0, 7));
            return;
        }

        // Aim from the piece. A single push can switch landing squares even on a long jump.
        var destinations = board.Moves.Where(m => m.From == from &&
            (dx == 0 || Math.Sign(m.To.X - from.X) == dx) &&
            (dy == 0 || Math.Sign(m.To.Y - from.Y) == dy));
        cursor = destinations.OrderBy(m => Math.Abs(m.To.X - cursor.X) + Math.Abs(m.To.Y - cursor.Y))
            .Select(m => m.To).FirstOrDefault(cursor);
    }

    private bool ComputerTurnFor(int player) => mode == CheckersMode.VsComputer && player == 2;

    private bool CanPick(Point p) => board.MustContinue == null && board.Moves.Any(m => m.From == p);

    private void Green()
    {
        foreach (var move in board.Moves)
        {
            if (move.From != selected || move.To != cursor) continue;
            Play(move);
            return;
        }
        if (CanPick(cursor))
        {
            selected = cursor;
            cursor = board.Moves.First(m => m.From == selected).To;
            Sfx.Play(Sfx.Click);
        }
        else
        {
            bumpUntil = clock() + 200;
            Sfx.Play(Sfx.Error, 0.7f);
        }
    }

    private void Blue()
    {
        if (selected is Point from && board.MustContinue == null)
        {
            cursor = from;
            selected = null;
            Sfx.Play(Sfx.Back);
            return;
        }
        var targets = board.MustContinue != null
            ? board.Moves.Select(m => m.To).ToList()
            : board.Moves.Select(m => m.From).Distinct().ToList();
        cursor = targets[(targets.IndexOf(cursor) + 1) % targets.Count];
        Sfx.Play(Sfx.Tick, 0.6f);
    }

    private void Play(Move move)
    {
        var piece = board[move.From];
        var now = clock();
        slide = new(move, piece, move.IsJump ? board[move.Middle] : default, now);
        board = board.After(move);
        selected = board.MustContinue;
        Sfx.Play(Sfx.Place, pitch: ComputerTurnFor(piece.Player) ? 0.85f : 1);
        if (move.IsJump) Sfx.Play(Sfx.Hit, 0.8f);
        if (!piece.IsKing && board[move.To].IsKing) Sfx.Play(Sfx.PowerUp);
        heldStick = JoystickDirection.None;
        bumpUntil = 0;

        if (board.Moves.Count == 0)
            outcome = piece.Player == 1 ? GameOverState.Player1Wins :
                mode == CheckersMode.VsComputer ? GameOverState.EndOfGame : GameOverState.Player2Wins;
        else if (selected != null)
            cursor = board.Moves[0].To;
        else
        {
            // Captures and forward man moves can never revisit a previous position.
            if (move.IsJump || !piece.IsKing) repetitions.Clear();
            var key = board.RepetitionKey();
            repetitions[key] = repetitions.GetValueOrDefault(key) + 1;
            if (repetitions[key] >= 3 || board.QuietTurns >= 80) outcome = GameOverState.Draw;
            cursor = board.Moves.MinBy(m => Math.Abs(m.From.X - move.To.X) + Math.Abs(m.From.Y - move.To.Y)).From;
            previousButtons = Buttons.Green | Buttons.Blue;
        }

        computerAt = now + SlideMs + 300;
    }

    public void Update()
    {
        var now = clock();
        if (slide != null && now - slide.Start >= SlideMs)
        {
            if (outcome != GameOverState.None)
            {
                if (now - slide.Start >= SlideMs + 1300) State = outcome;
                return;
            }
            slide = null;
        }
        if (!Ready || !ComputerTurn) return;

        if (computerMove == null)
        {
            var position = board;
            thinking ??= Task.Run(() => CheckersAi.Choose(position));
            if (!thinking.IsCompleted || now < computerAt) return;
            computerMove = thinking.GetAwaiter().GetResult();
            thinking = null;
            selected = computerMove.Value.From;
            cursor = computerMove.Value.To;
            computerAt = now + 350;
        }
        else if (now >= computerAt)
        {
            Play(computerMove.Value);
            computerMove = null;
        }
    }
}
