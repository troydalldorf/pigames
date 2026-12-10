using Core;
using Core.Display;
using PacMan;
using System.Drawing;

static void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
    Console.WriteLine("OK  " + description);
}

static void Advance(PacManGame game, int frames)
{
    for (var i = 0; i < frames; i++) game.Update();
}

var game = new PacManGame();
var distance = Maze.Distances(game.Players[0].Cell);
var dots = new List<Point>();
for (int y = 0; y < Maze.Height; y++)
for (int x = 0; x < Maze.Width; x++)
{
    if (game.Food[x, y] is '.' or 'o') dots.Add(new Point(x, y));
}
Check(dots.Count == game.Remaining && dots.All(p => distance[p.X, p.Y] > 0), "all pellets reachable from spawn");

var panel = new Panel();
game.Draw(panel);
var pad = new Pad(JoystickDirection.Right);
game.HandleInput(pad);
game.Handle2PInput(pad);
Advance(game, 47);
Check(game.Players[0].Cell == new Point(8, 9) && game.Players[1].Cell == new Point(6, 3),
    "two sticks move simultaneously in opposite seat coordinates");
Check(game.FinalScore == 20, "both seats collect pellets");

var mover = new Mover(new Point(1, 1)) { Wanted = new Size(1, 0) };
mover.Walk();
mover.Wanted = new Size(-1, 0);
mover.Walk();
Check(mover.Pixel == new Point(4, 4), "mid-corridor reversal returns along the same edge");
mover.Reset(new Point(1, 1));
mover.Wanted = new Size(1, 0);
mover.Walk();
mover.Wanted = new Size(0, 1);
for (int i = 0; i < 16; i++) mover.Walk();
Check(mover.Cell == new Point(5, 1) && mover.Progress == 1 && mover.Heading.Height == 1, "early turn survives blocked intersections");
mover.Reset(new Point(0, 6));
mover.Wanted = new Size(-1, 0);
for (int i = 0; i < 4; i++) mover.Walk();
Check(mover.Cell == new Point(14, 6), "outer tunnel wraps to the other entrance");

game = new PacManGame();
Advance(game, 42);
game.Players[0].Reset(new Point(1, 1));
game.Players[1].Reset(new Point(1, 1));
game.Ghosts[0].Reset(new Point(1, 1));
game.Update();
Check(game.Power > 0 && game.FinalScore == 250 && game.Lives == 3 && game.Ghosts[0].Rest > 0,
    "shared power pellet counts once and takes effect before ghost contact");
foreach (var ghost in game.Ghosts) ghost.Rest = 1000;
Advance(game, 210);
Check(game.Power == 0, "power wears off");
for (var life = 3; life > 0; life--)
{
    game.Ghosts[0].Reset(game.Players[0].Cell);
    game.Ghosts[1].Reset(game.Players[0].Cell);
    game.Update();
    Check(game.Lives == life - 1, "simultaneous ghost contact costs one life");
    Advance(game, 25 + 42);
}
Check(game.State == GameOverState.ScoreComplete && game.FinalScore == 250, "last life finishes the team score");

game = new PacManGame();
Advance(game, 42);
foreach (var ghost in game.Ghosts) ghost.Rest = 10000;
foreach (var dot in dots)
{
    game.Players[1].Reset(dot);
    game.Update();
}
Check(game.Round == 2 && game.Remaining == dots.Count && game.Lives == 3, "clearing the maze starts a full second round");
game.Ghosts[0].Reset(new Point(0, 6));
game.Ghosts[0].Wanted = new Size(-1, 0);
game.Ghosts[0].Walk();
game.Draw(panel);
Check(panel.Colors.Contains(Color.Gold) && panel.Colors.Contains(Color.SpringGreen), "both seat colors render and tunnel sprites stay on panel");

sealed class Pad : IPlayerConsole
{
    private readonly JoystickDirection direction;
    public Pad(JoystickDirection direction) => this.direction = direction;
    public JoystickDirection ReadJoystick() => direction;
    public Buttons ReadButtons() => Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

sealed class Panel : IDisplay
{
    public int Width => 64;
    public int Height => 64;
    public readonly HashSet<Color> Colors = new();
    public void Clear() => Colors.Clear();
    public void Update(int? interval) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x is < 0 or >= 64 || y is < 0 or >= 64) throw new ArgumentOutOfRangeException($"({x},{y})");
        Colors.Add(color);
    }
    public void DrawLine(int x, int y, int x2, int y2, Color c) { SetPixel(x,y,c); SetPixel(x2,y2,c); }
    public void DrawRectangle(int x, int y, int w, int h, Color c, Color? fill = null) =>
        DrawLine(x,y,x+w-1,y+h-1,c);
    public void DrawCircle(int x, int y, int r, Color c, Color? fill = null) => throw new NotSupportedException();
}
