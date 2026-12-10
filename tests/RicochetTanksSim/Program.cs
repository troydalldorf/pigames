using Core;
using Core.Display;
using RicochetTanks;
using System.Drawing;

var sim = new Match();
sim.Frame();
Check(sim.One.Ready && sim.Two.Ready, "Both fire buttons light at spawn");
sim.One.Stick = sim.Two.Stick = JoystickDirection.Right | JoystickDirection.Up;
sim.Frame(30);
Check(sim.Pixel(26, 44) == Color.White && sim.Pixel(37, 19) == Color.White,
    "Opposite-seat diagonal controls and bright barrel tips");
sim.One.Stick = sim.Two.Stick = JoystickDirection.None;
sim.Frame(10);
Check(sim.Pixel(26, 44) == Color.White, "Neutral holds position and aim");

sim = new Match();
sim.One.Buttons = Buttons.Red;
sim.Frame(8);
Check(!sim.One.Ready && sim.Two.Ready, "Live shell locks only its owner's cannon");
sim.Frame(24);
Check(sim.One.Ready && sim.Pixel(18, 31) == Color.Empty, "Shell opens brick gate and reloads");
sim.Frame(70);
Check(sim.One.Ready && sim.Pixel(18, 31) == Color.Empty, "Holding Red does not refire");
sim.One.Buttons = Buttons.None;
sim.One.Stick = JoystickDirection.Right;
sim.Frame(4); // Center the tank inside the six-pixel opening.
sim.One.Stick = JoystickDirection.Up;
sim.Frame(64);
Check(sim.Pixel(19, 31) == Color.White, "Tank fits through destroyed gate");

sim = new Match();
sim.One.Stick = JoystickDirection.Down;
sim.One.Buttons = Buttons.Red;
sim.Frame();
sim.One.Stick = JoystickDirection.Left;
sim.One.Buttons = Buttons.None;
sim.Frame(10);
Check(sim.Pixel(18, 58) == Color.Gold, "Shell flashes gold after its first steel impact");
sim.Frame(24);
sim.One.Stick = JoystickDirection.None;
sim.Frame(8);
Check(sim.One.Ready && sim.Pixel(18, 31) == Color.Empty, "Banked shell destroys brick");

sim = new Match();
sim.One.Stick = JoystickDirection.Left;
sim.One.Buttons = Buttons.Red;
sim.Frame();
sim.One.Stick = JoystickDirection.Down;
sim.One.Buttons = Buttons.None;
sim.Frame(18);
sim.One.Stick = JoystickDirection.None;
sim.Frame(55);
Check(!sim.One.Ready, "Banked shell crosses the arena");
sim.Frame(28);
Check(sim.One.Ready, "Second steel impact retires the shell");

sim = new Match();
sim.One.Stick = sim.Two.Stick = JoystickDirection.Down;
sim.One.Buttons = sim.Two.Buttons = Buttons.Red;
sim.Frame();
sim.One.Buttons = sim.Two.Buttons = Buttons.None;
sim.One.Stick = sim.Two.Stick = JoystickDirection.None;
sim.Frame(100);
Check(sim.One.Ready && sim.Two.Ready && sim.Pixel(20, 62) == sim.Pixel(41, 0),
    "Simultaneous own-shell hits replay the round without a point");

// Player two takes the perimeter lane into player one's backfield. Player one
// fires away from the target and clears the return path before the shell banks.
sim = new Match();
sim.Two.Stick = JoystickDirection.Left;
sim.Frame(44);
sim.Two.Stick = JoystickDirection.Up;
sim.Frame(137);
sim.Two.Stick = JoystickDirection.None;
sim.One.Stick = JoystickDirection.Left;
sim.One.Buttons = Buttons.Red;
sim.Frame();
sim.One.Stick = JoystickDirection.Up;
sim.One.Buttons = Buttons.None;
sim.Frame(20);
sim.One.Stick = JoystickDirection.None;
sim.Frame(75);
Check(sim.Pixel(20, 62) != sim.Pixel(41, 0) && !sim.Two.Ready, "A bank shot scores on the opponent");

foreach (bool firstWins in new[] { true, false })
{
    sim = new Match();
    Pad attacker = firstWins ? sim.One : sim.Two;
    for (int round = 1; round <= 5; round++)
    {
        var gateX = firstWins ? 18 : 45;
        Check(sim.Pixel(gateX, 31) != Color.Empty || round == 1, "Bricks reset between rounds");
        attacker.Buttons = Buttons.Red;
        sim.Frame();
        attacker.Buttons = Buttons.None;
        sim.Frame(32);
        Check(attacker.Ready && sim.Pixel(gateX, 31) == Color.Empty, "Opening shot breaks the gate");
        attacker.Stick = JoystickDirection.Right;
        sim.Frame(134); // Follow the outer lane to the opposing backfield.
        attacker.Stick = JoystickDirection.Up;
        sim.Frame(137);
        attacker.Stick = JoystickDirection.Left;
        attacker.Buttons = Buttons.Red;
        sim.Frame();
        attacker.Buttons = Buttons.None;
        attacker.Stick = JoystickDirection.None;
        sim.Frame(135);
        var expected = round < 5 ? GameOverState.None :
            firstWins ? GameOverState.Player1Wins : GameOverState.Player2Wins;
        Check(sim.Game.State == expected, $"Round {round} winner state");
        Check(sim.Pixel(20 + (round - 1) * 5, 62) != sim.Pixel(41 - (round - 1) * 5, 0),
            $"Round {round} awarded a score lamp");
    }
}
Console.WriteLine("PASS: controls, aim, lamps, gate traversal, ricochets, draws and both five-point matches.");

static void Check(bool value, string label)
{
    if (!value) throw new InvalidOperationException(label);
}

sealed class Match
{
    private double now;
    internal readonly RicochetTanksGame Game;
    internal readonly Pad One = new(), Two = new();
    private readonly Screen screen = new();
    internal Match() => Game = new RicochetTanksGame(() => now);
    internal Color Pixel(int x, int y) => screen.Pixels[x, y];

    internal void Frame(int count = 1)
    {
        for (int frame = 0; frame < count; frame++)
        {
            Game.HandleInput(One);
            Game.Handle2PInput(Two);
            now += 1000.0 / 60;
            Game.Update();
            screen.Clear();
            Game.Draw(screen);
        }
    }
}

sealed class Pad : IPlayerConsole
{
    internal Buttons Buttons;
    internal JoystickDirection Stick;
    internal bool Ready;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Ready = red;
}

sealed class Screen : IDisplay
{
    internal readonly Color[,] Pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Clear(Pixels);
    public void SetPixel(int x, int y, Color color) => Pixels[x, y] = color;
    public void DrawRectangle(int x, int y, int w, int h, Color edge, Color? fill = null)
    {
        for (int row = 0; row < h; row++)
            for (int col = 0; col < w; col++)
            {
                bool border = row == 0 || col == 0 || row == h - 1 || col == w - 1;
                if (border || fill.HasValue) SetPixel(x + col, y + row, border ? edge : fill!.Value);
            }
    }
    public void DrawLine(int x, int y, int endX, int endY, Color color)
    {
        if (y != endY) throw new NotSupportedException();
        for (int col = x; col <= endX; col++) SetPixel(col, y, color);
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fill = null) =>
        throw new NotSupportedException();
    public void Update(int? frameIntervalMs) { }
}
