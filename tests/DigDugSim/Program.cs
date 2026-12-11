using Core;
using Core.Sounds;
using Core.Display;
using System.Drawing;
using static Core.JoystickDirection;

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine(name);
}

// Drive the same input/update/draw loop as the cabinet, including the round banners.
var cab = new Cabinet();
cab.Frames(35);
cab.Frames(8, Down);
cab.Frames(270, pump: true);
Check(cab.Game.FinalScore == 350, "Two Pookas follow the dug shaft and award depth-based pump scores.");
Check(Audio.PlayCount("pop") > 0 && Audio.PlayCount("scrape") > 0, "Digging and popping an enemy make sounds");
cab.Frames(56, Down);
cab.Frames(11, Right);
cab.Frames(35, pump: true);
Check(cab.Game.FinalScore == 600, "A deep Fygar can be hooked during its fire warning.");
cab.Frames(83);
cab.Frames(8, Right);
cab.Frames(1, Down);
cab.Frames(360, pump: true);
Check(cab.Game.FinalScore == 1200, "The pump stays attached when enemies bunch together in round two.");
cab.Frames(16, Down);
cab.Frames(1, Left);
cab.Frames(220, pump: true);
cab.Frames(1, Down);
cab.Frames(370, pump: true);
cab.Frames(35, Right);
cab.Frames(20, Down);
cab.Frames(1, Right);
cab.Frames(140, pump: true);
Check(cab.Game.State == GameOverState.Player1Wins && cab.Game.FinalScore == 1750,
    "After a respawn, the remaining monsters can be cleared for a three-round win.");

var idle = new Cabinet();
idle.Frames(2000);
Check(idle.Game.State == GameOverState.EndOfGame && idle.Game.FinalScore == 0,
    "An idle miner loses all three lives and reaches the runner's game-over state.");

sealed class Cabinet : IPlayerConsole
{
    internal readonly DigDugGame Game = new();
    private readonly Panel panel = new();
    private JoystickDirection direction;
    private Buttons buttons;
    public void Frames(int count, JoystickDirection stick = None, bool pump = false)
    {
        direction = stick;
        buttons = pump ? Buttons.Green : Buttons.None;
        for (int i = 0; i < count; i++)
        {
            Game.HandleInput(this);
            Game.Update();
            Game.Draw(panel);
        }
    }
    public JoystickDirection ReadJoystick() => direction;
    public Buttons ReadButtons() => buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

// The LED panel has no off-screen margin, including during inflation and rock falls.
sealed class Panel : IDisplay
{
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color c)
    {
        if ((uint)x >= 64 || (uint)y >= 64) throw new ArgumentOutOfRangeException($"Pixel ({x}, {y})");
    }
    public void DrawLine(int x, int y, int x1, int y1, Color c) { SetPixel(x, y, c); SetPixel(x1, y1, c); }
    public void DrawRectangle(int x, int y, int w, int h, Color c, Color? fillColor = null) =>
        DrawLine(x, y, x + w - 1, y + h - 1, c);
    public void DrawCircle(int x, int y, int radius, Color c, Color? fillColor = null) =>
        DrawLine(x - radius, y - radius, x + radius, y + radius, c);
}
