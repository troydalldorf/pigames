// DOTNET_ROLL_FORWARD=Major dotnet run --project tests/ConnectFourSim
using ConnectFour;
using Core;

Play("vertical", "0101010", GameOverState.Player1Wins);
Play("horizontal", "626004233421", GameOverState.Player2Wins);
Play("rising diagonal", "0053301615016504350314421146435352666", GameOverState.Player1Wins);
Play("falling diagonal", "2306156316015355056246625433111340", GameOverState.Player2Wins);
Play("full board", "623543531404111350403450340502151626226266", GameOverState.Draw);
Play("two lines on the final drop", "551161426651500040534444052332320266361123", GameOverState.Player2Wins);

var held = new Match();
held.Red.Button = held.Blue.Button = Buttons.Green;
held.Tick(100);
Expect(held.Blue.Lit && !held.Red.Lit, "holding Green across the handoff waits for a fresh press");

var full = new Match();
for (int i = 0; i < 6; i++) full.Drop(3, i % 2 == 0);
full.Drop(3, true);
Expect(!full.Red.Lit && !full.Blue.Lit, "a full column rejects the drop");
full.Drop(4, true);
Expect(full.Blue.Lit, "the same player can move away from a full column and drop");

var solo = new Match(solo: true);
solo.Drop(3, true);
solo.Blue.Button = Buttons.Green;
solo.Blue.Stick = JoystickDirection.Left;
solo.Tick(75);
Expect(solo.Red.Lit && !solo.Blue.Lit, "the computer takes exactly one turn");

static void Play(string name, string columns, GameOverState expected)
{
    var match = new Match();
    for (int i = 0; i < columns.Length; i++)
    {
        match.Drop(columns[i] - '0', i % 2 == 0);
        if (match.Game.State != GameOverState.None)
            throw new Exception($"Premature result during {name}, move {i + 1}");
    }
    match.Tick(100);
    Expect(match.Game.State == expected, $"{name} ends with {expected}");
}

static void Expect(bool ok, string message)
{
    if (!ok) throw new Exception(message);
    Console.WriteLine(message);
}

sealed class Match
{
    public ConnectFourGame Game { get; }
    public Pad Red { get; } = new();
    public Pad Blue { get; } = new();
    private int column = 3;

    public Match(bool solo = false) => Game = new ConnectFourGame(solo);

    public void Tick(int count = 1)
    {
        for (int i = 0; i < count; i++)
        {
            Game.HandleInput(Red);
            Game.Handle2PInput(Blue);
            Game.Update();
        }
    }

    public void Drop(int target, bool red)
    {
        var pad = red ? Red : Blue;
        while (column != target)
        {
            int step = Math.Sign(target - column);
            pad.Stick = (step > 0) == red ? JoystickDirection.Right : JoystickDirection.Left;
            Tick();
            pad.Stick = JoystickDirection.None;
            Tick();
            column += step;
        }
        pad.Button = Buttons.Green;
        Tick();
        pad.Button = Buttons.None;
        Tick(15);
    }
}

sealed class Pad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Button;
    public bool Lit;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Button;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Lit = green;
}
