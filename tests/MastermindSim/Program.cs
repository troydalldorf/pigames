// DOTNET_ROLL_FORWARD=Major dotnet run --project tests/MastermindSim
using System.Drawing;
using Core;
using Core.Display;
using Mastermind;
using MastermindGame.Bits;
using Solo = Mastermind.MastermindGame;

var key = new Code();
for (int i = 0; i < Code.Length; i++)
    key[i] = i < 2 ? CodeValue.White : CodeValue.Yellow;

var guess = new Guess { [0] = CodeValue.White, [1] = CodeValue.Yellow, [2] = CodeValue.White, [3] = CodeValue.White };
guess.CheckGuess(key);
Check(guess.CorrectColorAndPosition == 1 && guess.CorrectColorOnly == 2, "duplicate colors are counted only once");
guess[0] = null;
guess.PrevValue(0);
Check(guess[0] == CodeValue.Purple, "down from empty starts at the last color");
guess.NextValue(0);
Check(guess[0] == CodeValue.White, "colors wrap in both directions");

var solo = new Match(new Solo(key, false));
solo.Press(Buttons.Green);
Check(!solo.P1.GreenLit, "an incomplete guess cannot be sent");
solo.Press(Buttons.Blue);
solo.Fill();
solo.Press(Buttons.Blue);
Check(!solo.P1.GreenLit, "the help screen leaves the draft untouched");
solo.Fill(); // Four white rings
Check(solo.P1.GreenLit, "a full draft lights Green");
solo.Press(Buttons.Red);
Check(!solo.P1.GreenLit, "red erases just the selected peg");
solo.Nudge(JoystickDirection.Up);
Check(solo.P1.GreenLit, "the other three pegs survive erase");
solo.P1.Button = Buttons.Green;
solo.Tick(135);
solo.P1.Button = Buttons.None;
solo.Tick();
Check(solo.Game.State == GameOverState.None && solo.P1.GreenLit, "holding Send spends one attempt");
var clue = solo.Draw();
Check(clue[22, 9] == Color.White && clue[24, 9] == Color.White && clue[26, 9] != Color.White,
    "the submitted row shows two exact clues");
solo.SetLastPairYellow();
solo.Press(Buttons.Green);
solo.Finish(GameOverState.Player1Wins);

var loss = new Match(new Solo(key, false));
loss.Fill();
for (int i = 0; i < 10; i++) loss.Press(Buttons.Green);
loss.Finish(GameOverState.EndOfGame);

var lastChance = new Match(new Solo(key, false));
lastChance.Fill();
for (int i = 0; i < 9; i++) lastChance.Press(Buttons.Green);
lastChance.SetLastPairYellow();
lastChance.Press(Buttons.Green);
lastChance.Finish(GameOverState.Player1Wins);

foreach (var (solve1, solve2, outcome) in new[] {
    (true, false, GameOverState.Player1Wins),
    (false, true, GameOverState.Player2Wins),
    (true, true, GameOverState.Draw)
})
{
    var duel = new Match(new DuoMastermindGame(key));
    duel.Fill();
    duel.Fill(p2: true);
    if (solve1) duel.SetLastPairYellow();
    if (solve2) duel.SetLastPairYellow(p2: true);
    duel.P1.Button = duel.P2.Button = Buttons.Green;
    duel.Tick();
    duel.Finish(outcome);
}

foreach (bool solve in new[] { true, false })
{
    var duel = new Match(new DuoMastermindGame(key));
    duel.Fill();
    duel.Fill(p2: true);
    for (int i = 0; i < 10; i++) duel.Press(Buttons.Green);
    duel.Tick(160);
    Check(duel.Game.State == GameOverState.None && !duel.P1.GreenLit && duel.P2.GreenLit,
        "exhausting one board leaves the other seat playing");
    var board = duel.Draw();
    Check(board[2, 52] == Color.Empty && board[63 - 2, 63 - 52] == Color.White,
        "the waiting seat conceals the key and the far seat faces its player");
    if (solve) duel.SetLastPairYellow(p2: true);
    for (int i = 0; i < (solve ? 1 : 10); i++) duel.Press(Buttons.Green, p2: true);
    duel.Finish(solve ? GameOverState.Player2Wins : GameOverState.Draw);
}
Console.WriteLine("All Mastermind simulations passed.");

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

sealed class Match
{
    public IPlayableGameElement Game { get; }
    public Pad P1 { get; } = new();
    public Pad P2 { get; } = new();
    public Match(IPlayableGameElement game) => Game = game;

    public void Tick(int count = 1)
    {
        for (int i = 0; i < count; i++)
        {
            Game.HandleInput(P1);
            if (Game is IDuoPlayableGameElement duel) duel.Handle2PInput(P2);
            Game.Update();
        }
    }

    public void Press(Buttons button, bool p2 = false)
    {
        var pad = p2 ? P2 : P1;
        pad.Button = button;
        Tick();
        pad.Button = Buttons.None;
        Tick();
    }

    public void Nudge(JoystickDirection direction, bool p2 = false)
    {
        var pad = p2 ? P2 : P1;
        pad.Stick = direction;
        Tick();
        pad.Stick = JoystickDirection.None;
        Tick();
    }

    public void Fill(bool p2 = false)
    {
        for (int i = 0; i < Code.Length; i++)
        {
            Nudge(JoystickDirection.Up, p2);
            Nudge(JoystickDirection.Right, p2);
        }
    }

    public void SetLastPairYellow(bool p2 = false)
    {
        Nudge(JoystickDirection.Left, p2);
        Nudge(JoystickDirection.Up, p2);
        Nudge(JoystickDirection.Left, p2);
        Nudge(JoystickDirection.Up, p2);
    }

    public Panel Draw()
    {
        var panel = new Panel();
        Game.Draw(panel);
        return panel;
    }

    public void Finish(GameOverState expected)
    {
        var panel = Draw();
        if (Game.State != GameOverState.None || panel[2, 52] != Color.White || panel[18, 52] != Color.Yellow)
            throw new Exception("The final key must be visible before the runner takes over.");
        Tick(125);
        if (Game.State != expected) throw new Exception($"Expected {expected}, got {Game.State}");
    }
}

sealed class Pad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Button;
    public bool GreenLit;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Button;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => GreenLit = green;
}

// Indexing the framebuffer also checks every draw against the physical panel bounds.
sealed class Panel : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public Color this[int x, int y] => pixels[x, y];
    public int Width => 64;
    public int Height => 64;
    public void SetPixel(int x, int y, Color color) => pixels[x, y] = color;
    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        SetPixel(x0, y0, color);
        for (int i = 1; i <= steps; i++)
            SetPixel(x0 + (x1 - x0) * i / steps, y0 + (y1 - y0) * i / steps, color);
    }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (int row = 0; row < height; row++)
        for (int col = 0; col < width; col++)
        {
            bool edge = row == 0 || row == height - 1 || col == 0 || col == width - 1;
            if (edge || fillColor.HasValue) SetPixel(x + col, y + row, edge ? color : fillColor!.Value);
        }
    }
    public void Clear() => Array.Clear(pixels);
    public void Update(int? frameIntervalMs) { }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
}
