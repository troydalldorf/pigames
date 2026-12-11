using System.Drawing;
using Checkers;
using Checkers.Bits;
using Core;
using Core.Sounds;
using Core.Display;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static CheckersBoard Position(int turn, params (int X, int Y, int Player, bool King)[] pieces)
{
    var cells = new CheckerPiece[8, 8];
    foreach (var (x, y, player, king) in pieces) cells[x, y] = new(player, king);
    return new(cells, turn);
}

static Move Step(int x, int y, int tx, int ty) => new(new(x, y), new(tx, ty));

var opening = new CheckersBoard();
Check(opening.Moves.Count == 7 && opening.Moves.All(m => !m.IsJump), "Opening moves");
var blockedLanding = Position(1, (2, 5, 1, false), (3, 4, 2, false), (4, 3, 2, false));
Check(blockedLanding.Moves.SequenceEqual(new[] { Step(2, 5, 1, 4) }), "Cannot land on a piece or jump air");

var chain = Position(1, (2, 5, 1, false), (6, 5, 1, false), (3, 4, 2, false), (5, 2, 2, false));
Check(chain.Moves.SequenceEqual(new[] { Step(2, 5, 4, 3) }), "Capture is compulsory across the board");
var continued = chain.After(chain.Moves[0]);
Check(continued.MustContinue == new Point(4, 3) && continued.Turn == 1 &&
      continued.Moves.SequenceEqual(new[] { Step(4, 3, 6, 1) }), "Same piece must finish the chain");
var won = continued.After(continued.Moves[0]);
Check(won.Turn == 2 && won.Moves.Count == 0 && won[new(3, 4)].Player == 0 && won[new(5, 2)].Player == 0,
    "Captures remove exactly the jumped pieces");
var crown = Position(1, (1, 2, 1, false), (2, 1, 2, false), (4, 1, 2, false));
var crowned = crown.After(crown.Moves.Single());
Check(crowned[new(3, 0)].IsKing && crowned.Turn == 2, "Crowning ends a jump turn");
var backward = Position(1, (3, 2, 1, true), (4, 3, 2, false));
Check(backward.Moves.SequenceEqual(new[] { Step(3, 2, 5, 4) }), "King can capture backward");
var king = Position(2, (3, 4, 2, true));
Check(king.Moves.Count == 4, "King can step in either direction");
var man = Position(1, (3, 2, 1, false), (4, 3, 2, false));
Check(man.Moves.All(m => !m.IsJump && m.To.Y == 1), "Men move and jump forward only");

// Only the right-hand jump wins two enemy men in one turn.
var tactic = Position(2, (3, 2, 2, false), (2, 3, 1, false), (4, 3, 1, false), (6, 5, 1, false));
Check(CheckersAi.Choose(tactic) == Step(3, 2, 5, 4), "Computer sees a multi-jump");

var display = new BoundsDisplay();
{
    var game = new CheckersGame(CheckersMode.Versus, tactic, () => 0);
    var far = new Pad { Button = Buttons.Green };
    game.Handle2PInput(far);
    game.Handle2PInput(far);
    Check(game.Board == tactic, "Holding Green selects just once");
    far.Button = Buttons.Blue;
    game.Handle2PInput(far);
    far.Button = Buttons.Green;
    game.Handle2PInput(far);
    Check(game.Board == tactic, "Blue cancels selection");
    far.Button = Buttons.None;
    far.Stick = JoystickDirection.Left;
    game.Handle2PInput(far);
    far.Button = Buttons.Green;
    game.Handle2PInput(far);
    Check(game.Board.MustContinue == new Point(5, 4), "Far seat can aim a jump with the inverted stick");
}

// Two kings retrace the same four plies twice, returning the move to the same player.
{
    long now = 0;
    var kings = Position(1, (0, 7, 1, true), (7, 0, 2, true));
    var game = new CheckersGame(CheckersMode.Versus, kings, () => now);
    var pad = new Pad();
    for (var ply = 0; ply < 8; ply++)
    {
        var player = game.Board.Turn;
        void Input(Buttons button, JoystickDirection stick = JoystickDirection.None)
        {
            pad.Button = button;
            pad.Stick = stick;
            if (player == 1) game.HandleInput(pad);
            else game.Handle2PInput(pad);
        }
        Input(Buttons.None);
        Input(Buttons.Green);
        Input(Buttons.None, ply % 4 < 2 ? JoystickDirection.UpAndRight : JoystickDirection.DownAndLeft);
        Input(Buttons.Green);
        now += 500;
        game.Update();
    }
    now += 2000;
    game.Update();
    Check(game.State == GameOverState.Draw, "Threefold repetition ends the match");
}

GameOverState Finish(CheckersMode mode, CheckersBoard start)
{
    long now = 0;
    var game = new CheckersGame(mode, start, () => now);
    var near = new Pad();
    var far = new Pad();
    var p2Moved = false;
    for (var frame = 0; frame < 30000 && game.State == GameOverState.None; frame++)
    {
        near.Button = far.Button = frame % 4 == 2 ? Buttons.Green : Buttons.None;
        var before = game.Board;
        game.HandleInput(near);
        game.Handle2PInput(far);
        game.Update();
        game.Draw(display);
        if (before != game.Board && before.Turn == 2) p2Moved = true;
        if (mode == CheckersMode.VsComputer && game.Board.Turn == 2) Thread.Sleep(1);
        now += 65;
    }
    Check(game.State != GameOverState.None, "Match reaches the replay screen");
    if (start == opening) Check(p2Moved, "Opponent takes a turn");
    if (mode == CheckersMode.VsComputer) Check(far.Reads == 0, "Solo does not read the second controller");
    Console.WriteLine($"{mode}: {game.State}");
    return game.State;
}

Check(Finish(CheckersMode.Versus, chain) == GameOverState.Player1Wins, "Final capture wins");
var blocked = Position(1, (0, 5, 1, false), (0, 7, 2, false));
Check(Finish(CheckersMode.Versus, blocked) == GameOverState.Player1Wins, "Blocked opponent loses");
var cpuWin = Position(2, (2, 3, 2, false), (3, 4, 1, false));
Check(Finish(CheckersMode.VsComputer, cpuWin) == GameOverState.EndOfGame, "Solo loss");
var quiet = new CheckerPiece[8, 8];
quiet[0, 7] = new(1, true);
quiet[7, 0] = new(2, true);
Check(Finish(CheckersMode.Versus, new(quiet, 1, quietTurns: 79)) == GameOverState.Draw, "Quiet king draw");
Finish(CheckersMode.Versus, opening);
Finish(CheckersMode.VsComputer, opening);
Check(Audio.PlayCount("place") > 0 && Audio.PlayCount("tick") > 0, "checkers plays piece and cursor sounds");
Console.WriteLine("All checkers checks passed.");

sealed class Pad : IPlayerConsole
{
    public Buttons Button;
    public JoystickDirection Stick;
    public int Reads;
    public Buttons ReadButtons() { Reads++; return Button; }
    public JoystickDirection ReadJoystick() { Reads++; return Stick; }
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

sealed class BoundsDisplay : IDisplay
{
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height) throw new Exception($"Outside panel at {x}, {y}");
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
        => DrawRectangle(x - radius, y - radius, radius * 2 + 1, radius * 2 + 1, color);
    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        SetPixel(x0, y0, color);
        SetPixel(x1, y1, color);
    }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
        => DrawLine(x, y, x + width - 1, y + height - 1, color);
}
