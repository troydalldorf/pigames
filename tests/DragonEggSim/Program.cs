// Run with dotnet run --project tests/DragonEggSim. An optional directory receives table snapshots.
using System.Drawing;
using Core;
using Core.Display;
using DragonEgg;

void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"ok  {name}");
}

var rig = new Table(coop: true);
rig.Step(false, true);
Check(rig.Game.Balls.Count == 0 && rig.P1.Lamp && !rig.P2.Lamp, "only the lit seat can serve");
rig.Step(true, false);
rig.Step();
var ball = rig.Game.Balls.Single();
void Place(DragonEggGame.Ball b, float x, float y, float vx, float vy)
{
    b.Seat = -1;
    (b.X, b.Y, b.Vx, b.Vy) = (x, y, vx, vy);
}

// Catch at both ends, release and flip at a chosen position. Compare the two seat coordinates.
foreach (var seat in new[] { 0, 1 })
{
    float Flip(float p) => seat == 0 ? p : 63 - p;
    Place(ball, Flip(19), Flip(46), 0, seat == 0 ? 1.2f : -1.2f);
    for (var i = 0; i < 24; i++) rig.Step(seat == 0, seat == 1);
    Check(ball.Seat == seat && Math.Abs(ball.Travel - 0.12f) < 0.001f, $"seat {seat + 1} can hold a cradle");
    for (var i = 0; i < 17; i++) rig.Step();
    rig.Step(seat == 0, seat == 1);
    Check(ball.Seat < 0 && ball.Comet > 0, $"seat {seat + 1} can time a tip shot");
    for (var i = 0; i < 14; i++) rig.Step();
    Check(Flip(ball.Y) < 31.5f && (seat == 0 ? rig.P2 : rig.P1).Lamp, "shot crosses the table and lights the receiver");
}
rig.Step();
void Strike(int x, int y)
{
    Place(ball, x, y + 5, 0, -1.5f);
    rig.Step();
}
Strike(15, 30);
Strike(15, 30);
Strike(48, 33);
Check(rig.Game.Hatches == 0, "a repeat hit cannot replace the missing crystal");
Strike(32, 21);
Check(rig.Game.Hatches == 1 && rig.Game.Balls.Count == 0, "the third distinct hit holds play for the hatch");
for (var i = 0; i < 22; i++) rig.Step();
Check(rig.P1.Lamp && rig.P2.Lamp, "both controllers announce the hatch");
if (args.Length > 0) rig.Screen.Save(args[0], "hatch");
for (var i = 0; i < 11; i++) rig.Step();
Check(rig.Game.Balls.Count == 2 && rig.Game.Balls[0].Vy * rig.Game.Balls[1].Vy < 0, "sneeze launches exactly two balls toward opposite ends");
if (args.Length > 0) rig.Screen.Save(args[0], "multiball");
Place(rig.Game.Balls[1], 32, 4, 0, -1);
rig.Step();
Check(rig.Game.Balls.Count == 1 && rig.Game.Lives == 3, "losing one multiball keeps the other ball in play");
ball = rig.Game.Balls.Single();
var previousScore = rig.Game.FinalScore;
Strike(32, 21);
Strike(48, 33);
Strike(15, 30);
Check(rig.Game.Hatches == 2 && rig.Game.FinalScore - previousScore == 275, "second egg re-arms and pays a larger hatch bonus");
for (var i = 0; i < 33; i++) rig.Step();
foreach (var b in rig.Game.Balls) Place(b, 32, 59, 0, 1);
// The original saver may still be on. Whichever drain outcome applies, it is shared.
var previousLives = rig.Game.Lives;
rig.Step();
Check(rig.Game.Balls.Count == 0 && previousLives - rig.Game.Lives <= 1, "simultaneous drains consume at most one life");
var lifeTest = new Table(true);
for (var life = 3; life > 0; life--)
{
    lifeTest.Step(true, true);
    Place(lifeTest.Game.Balls.Single(), 32, 59, 0, 1);
    lifeTest.Step();
    Check(lifeTest.Game.Lives == life, "an early drain earns a free serve");
    lifeTest.Step(true, true);
    Place(lifeTest.Game.Balls.Single(), 32, 4, 0, -1);
    lifeTest.Step();
    Check(lifeTest.Game.Lives == life - 1, "a free serve cannot renew its own saver");
}
Check(lifeTest.Game.State == GameOverState.ScoreComplete, "third paid drain ends the shared score run");

var solo = new Table(false);
solo.Step(true, true);
var bankBall = solo.Game.Balls.Single();
Place(bankBall, 38, 8, 0, -2);
solo.Step();
Check(bankBall.Vy > 0 && !solo.P2.Lamp, "solo bank returns the ball without a second controller");

var fastFrames = new Table(true);
var slowFrames = new Table(true);
fastFrames.Step(true);
slowFrames.Step(true);
for (var i = 0; i < 30; i++) fastFrames.Step();
for (var i = 0; i < 15; i++) slowFrames.Step(ms: 2000.0 / 30);
var fastBall = fastFrames.Game.Balls.Single();
var slowBall = slowFrames.Game.Balls.Single();
Check(Math.Abs(fastBall.X - slowBall.X) < 0.001f && Math.Abs(fastBall.Y - slowBall.Y) < 0.001f, "trajectory follows elapsed time across frame rates");

foreach (var coop in new[] { false, true })
{
    // No ball placement here. Both controllers only tap green, at a variety of blade positions.
    var naturalHatches = 0;
    var tipShots = 0;
    for (var run = 0; run < 8; run++)
    {
        var play = new Table(coop);
        var random = new Random(run);
        if (run == 0 && args.Length > 0)
        {
            play.Step();
            play.Screen.Save(args[0], coop ? "coop" : "solo");
        }
        var maxFrames = 3600;
        var target = new[] { 0.35f, 0.35f };
        for (var t = 0; t < maxFrames && play.Game.State == GameOverState.None; t++)
        {
            bool Press(int seat)
            {
                if (play.Game.Balls.Count == 0) return t % 6 == 0;
                if (!play.Game.Balls.Any(b => b.Seat == seat && b.Travel >= target[seat])) return false;
                target[seat] = 0.2f + (float)random.NextDouble() * 0.76f;
                return true;
            }
            play.Step(Press(0), coop && Press(1));
            if (play.Game.Balls.Any(b => b.Comet == 18)) tipShots++;
        }
        naturalHatches += play.Game.Hatches;
    }
    Check(naturalHatches > 0 && tipShots > 0, $"{(coop ? "co-op" : "solo")} controller play reached {naturalHatches} hatches and {tipShots} tip shots");
}

sealed class Pad : IPlayerConsole
{
    public bool Green, Lamp;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Lamp = green;
    public Buttons ReadButtons() => Green ? Buttons.Green : Buttons.None;
    public JoystickDirection ReadJoystick() => throw new Exception("unexpected stick read");
}

sealed class Table
{
    private double now;
    public readonly DragonEggGame Game;
    public readonly Pad P1 = new(), P2 = new();
    public readonly Panel Screen = new();
    public Table(bool coop) => Game = new DragonEggGame(coop, () => now);
    public void Step(bool first = false, bool second = false, double ms = 1000.0 / 30)
    {
        P1.Green = first;
        P2.Green = second;
        Game.HandleInput(P1);
        Game.Handle2PInput(P2);
        now += ms;
        Game.Update();
        Screen.Clear();
        Game.Draw(Screen);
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
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
    public void Save(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        using var file = File.Create(Path.Combine(directory, name + ".ppm"));
        file.Write(System.Text.Encoding.ASCII.GetBytes("P6\n64 64\n255\n"));
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var p = pixels[x, y];
            file.WriteByte(p.R);
            file.WriteByte(p.G);
            file.WriteByte(p.B);
        }
    }
}
