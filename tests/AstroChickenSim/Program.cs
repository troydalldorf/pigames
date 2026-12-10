using System.Drawing;
using AstroChicken;
using Core;
using Core.Display;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Color = System.Drawing.Color;
using Game = AstroChicken.AstroChicken;
using Stick = Core.JoystickDirection;

void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    Console.WriteLine(message);
}

var screen = new Panel();
void Snapshot(string name)
{
    if (args.Length > 0) screen.Save(args[0], name);
}

var solo = new SoloAstroChicken();
var cabinet = new Cabinet(solo, screen);
cabinet.Step();
Snapshot("title");
cabinet.Step(green: true);
Snapshot("solo");

// Fly to the first egg, wait for a gap, and carry it back to the coop using only the stick.
cabinet.Travel(Stick.Left, 15);
cabinet.Travel(Stick.None, 2);
cabinet.Travel(Stick.Up, 52);
Check(solo.FinalScore == 0, "Picking up an egg leaves the score unchanged.");
Snapshot("pickup");
cabinet.Travel(Stick.Right, 15);
cabinet.Travel(Stick.None, 9);
cabinet.Travel(Stick.Down, 52);
Check(solo.FinalScore == 1, "The return flight banks one egg.");
cabinet.Travel(Stick.Up, 9);
cabinet.Travel(Stick.None, 250);
for (int i = 0; i < 1800 && solo.State == GameOverState.None; i++)
    cabinet.Step(i % 100 < 10 ? Stick.Up : Stick.None);
Check(solo.State == GameOverState.EndOfGame && solo.FinalScore == 1, "Three crashes end the solo run with the banked score.");

foreach (var (seat1, seat2, expected) in new[]
{
    (true, false, GameOverState.Player1Wins),
    (false, true, GameOverState.Player2Wins),
    (true, true, GameOverState.Draw)
})
{
    var duel = new Game();
    var race = new Cabinet(duel, screen, seat1, seat2);
    race.Step(green: true);
    // The same local stick route works from either end of the table.
    foreach (var (outward, horizontal, upWait, downWait) in new[]
    {
        (Stick.Left, 15, 0, 0), (Stick.Right, 17, 17, 22), (Stick.Left, 23, 0, 0)
    })
    {
        race.Travel(outward, horizontal);
        race.Travel(Stick.None, upWait);
        race.Travel(Stick.Up, 24);
        if (outward == Stick.Right && seat1 && seat2) Snapshot("race");
        race.Travel(outward == Stick.Left ? Stick.Right : Stick.Left, horizontal);
        race.Travel(Stick.None, downWait);
        race.Travel(Stick.Down, 24);
    }
    Check(duel.State == expected, $"Three deliveries resolve the race as {expected}.");
}

var boostGame = new SoloAstroChicken();
var boost = new Cabinet(boostGame, screen);
boost.Step(green: true);
boost.Step();
boost.Step(Stick.Left, green: true);
boost.Step(Stick.Left, green: true, elapsed: 30000);
Check(!boost.First.GreenLamp, "A pause preserves the boost cooldown.");
for (var i = 0; i < 100; i++) boost.Step(Stick.Left, green: true);
Check(boost.First.GreenLamp, "Holding Green does not retrigger the boost.");
boost.Step();
boost.Step(Stick.Up, green: true);
boost.Step();
Check(!boost.First.GreenLamp && !boost.Second.GreenLamp, "A fresh press boosts again and the solo second seat stays dark.");

sealed class Pad : IPlayerConsole
{
    public Stick Direction;
    public bool Pressed, GreenLamp;
    public Stick ReadJoystick() => Direction;
    public Buttons ReadButtons() => Pressed ? Buttons.Green : Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => GreenLamp = green;
}

sealed class Cabinet
{
    public readonly Pad First = new(), Second = new();
    private readonly Game game;
    private readonly Panel screen;
    private readonly bool seat1, seat2;

    public Cabinet(Game game, Panel screen, bool seat1 = true, bool seat2 = false) =>
        (this.game, this.screen, this.seat1, this.seat2) = (game, screen, seat1, seat2);

    public void Travel(Stick stick, int frames)
    {
        for (var i = 0; i < frames; i++) Step(stick);
    }

    public void Step(Stick stick = Stick.None, bool green = false, double elapsed = 1000.0 / 30)
    {
        First.Direction = seat1 ? stick : Stick.None;
        Second.Direction = seat2 ? stick : Stick.None;
        First.Pressed = seat1 && green;
        Second.Pressed = seat2 && green;
        game.HandleInput(First);
        game.Handle2PInput(Second);
        game.Advance(elapsed);
        screen.Clear();
        game.Draw(screen);
    }
}

sealed class Panel : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Clear(pixels);
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) => pixels[x, y] = color;
    public void DrawLine(int x, int y, int x2, int y2, Color color)
    {
        var steps = Math.Max(Math.Abs(x2 - x), Math.Abs(y2 - y));
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)Math.Max(1, steps);
            SetPixel((int)MathF.Round(x + t * (x2 - x)), (int)MathF.Round(y + t * (y2 - y)), color);
        }
    }
    public void DrawRectangle(int x, int y, int w, int h, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++)
        {
            if (i == 0 || j == 0 || i == w - 1 || j == h - 1) SetPixel(x + i, y + j, color);
            else if (fillColor.HasValue) SetPixel(x + i, y + j, fillColor.Value);
        }
    }
    public void DrawCircle(int x, int y, int r, Color color, Color? fillColor = null)
    {
        for (var j = -r; j <= r; j++)
        for (var i = -r; i <= r; i++)
        {
            var distance = MathF.Sqrt(i * i + j * j);
            if (Math.Abs(distance - r) < 0.5f) SetPixel(x + i, y + j, color);
            else if (distance < r && fillColor.HasValue) SetPixel(x + i, y + j, fillColor.Value);
        }
    }

    public void Save(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        using var image = new Image<Rgb24>(Width, Height);
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var c = pixels[x, y];
            image[x, y] = new Rgb24(c.R, c.G, c.B);
        }
        image.SaveAsPng(Path.Combine(directory, name + ".png"));
    }
}
