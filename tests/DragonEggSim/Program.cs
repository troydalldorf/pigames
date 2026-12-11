// Run with dotnet run --project tests/DragonEggSim. An optional directory receives table snapshots.
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using DragonEgg;

void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"ok  {name}");
}

void Place(DragonEggGame.Ball b, float x, float y, float vx, float vy) => (b.X, b.Y, b.Vx, b.Vy) = (x, y, vx, vy);

// Serving: only the lit seat can serve, and the stick serves as well as green.
var rig = new Table(coop: true);
rig.Step(p2: Input.Green);
Check(rig.Game.Balls.Count == 0 && rig.P1.Lamp && !rig.P2.Lamp, "only the lit seat can serve");
rig.Step(p1: Input.Left);
rig.Step();
var ball = rig.Game.Balls.Single();
Check(ball.Vy < 0, "the stick serves the ball up the table");

for (var i = 0; i < 8; i++) rig.Step();
// Independent flippers. The far player's stick is turned so that left means their own left.
rig.Step(p1: Input.Left, p2: Input.Left);
rig.Step(p1: Input.Left, p2: Input.Left);
Check(rig.Game.FlipperAt(0, 0).Lift > 0.5f && rig.Game.FlipperAt(0, 1).Lift == 0, "stick left raises only the left flipper");
Check(rig.Game.FlipperAt(1, 0).Lift > 0.5f && rig.Game.FlipperAt(1, 1).Lift == 0, "the far player's left is their own left");
rig.Step(p1: Input.Green);
rig.Step(p1: Input.Green);
Check(rig.Game.FlipperAt(0, 0).Lift > 0.5f && rig.Game.FlipperAt(0, 1).Lift > 0.5f, "green raises both flippers");
for (var i = 0; i < 10; i++) rig.Step();

// Each end, in its own coordinates: a held flipper cradles, and a flip from the cradle sends the ball away.
foreach (var seat in new[] { 0, 1 })
{
    float Flip(float p) => seat == 0 ? p : 63 - p;
    var hold = Input.Left;
    Place(ball, Flip(18), Flip(40), 0, Flip(1) - Flip(0));
    for (var i = 0; i < 60; i++) rig.Step(seat == 0 ? hold : Input.None, seat == 1 ? hold : Input.None);
    var still = MathF.Abs(ball.Vx) + MathF.Abs(ball.Vy);
    Check(rig.Game.Balls.Count == 1 && Flip(ball.Y) > 44 && Flip(ball.X) < 20 && still < 0.4f, $"seat {seat + 1} cradles a ball on a held flipper");
    // Let go, let the ball roll to the middle of the blade, then flip.
    var flipped = false;
    for (var i = 0; i < 40 && !flipped; i++)
    {
        var press = Flip(ball.X) >= 18;
        rig.Step(seat == 0 && press ? hold : Input.None, seat == 1 && press ? hold : Input.None);
        flipped = press;
    }
    for (var i = 0; i < 4; i++) rig.Step();
    Check(rig.Game.Balls.Count == 1 && Flip(ball.Y) < 40 && (Flip(ball.Vy) - Flip(0)) < 0, $"seat {seat + 1} flips a rolling ball back up the table");
}

// The bug this rewrite fixes: a ball that rolls off a resting flipper used to park on the tip for ever.
var idle = new Table(false);
idle.Step(Input.Green);
Place(idle.Game.Balls.Single(), 16, 44, 0, 0.5f);
var drainedAt = -1;
for (var i = 0; i < 300 && drainedAt < 0; i++)
{
    idle.Step();
    if (idle.Game.Balls.Count == 0) drainedAt = i;
}
Check(drainedAt >= 0 && drainedAt < 120, $"an unflipped ball rolls off the tip and drains ({drainedAt} ticks)");

// Crystals, hatch and multiball, then the multiball jackpot.
rig = new Table(coop: true);
rig.Step(Input.Green);
rig.Step();
ball = rig.Game.Balls.Single();
void Strike(int x, int y)
{
    Place(ball, x, y + 6, 0, -1.5f);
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
var beforeJackpot = rig.Game.FinalScore;
ball = rig.Game.Balls[0];
Strike(15, 30);
Strike(48, 33);
Place(rig.Game.Balls[1], 32, 12, 0, 0);
Strike(32, 21);
Check(rig.Game.Jackpots == 1 && rig.Game.FinalScore - beforeJackpot == 3 * 50 + 250, "three gems in multiball pay a jackpot");
if (args.Length > 0) rig.Screen.Save(args[0], "jackpot");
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
var previousLives = rig.Game.Lives;
rig.Step();
Check(rig.Game.Balls.Count == 0 && previousLives - rig.Game.Lives <= 1, "simultaneous drains consume at most one life");

// Lives and the ball saver.
var lifeTest = new Table(true);
for (var life = 3; life > 0; life--)
{
    lifeTest.Step(Input.Green, Input.Green);
    Place(lifeTest.Game.Balls.Single(), 32, 59, 0, 1);
    lifeTest.Step();
    Check(lifeTest.Game.Lives == life, "an early drain earns a free serve");
    lifeTest.Step(Input.Green, Input.Green);
    Place(lifeTest.Game.Balls.Single(), 32, 4, 0, -1);
    lifeTest.Step();
    Check(lifeTest.Game.Lives == life - 1, "a free serve cannot renew its own saver");
}
Check(lifeTest.Game.State == GameOverState.ScoreComplete, "third paid drain ends the shared score run");
Check(Audio.PlayCount("flipper") > 0 && Audio.PlayCount("drain") > 0 && Audio.PlayCount("bumper") > 0, $"flippers, bumpers and drains sound (flipper {Audio.PlayCount("flipper")}, bumper {Audio.PlayCount("bumper")}, drain {Audio.PlayCount("drain")})");

var solo = new Table(false);
solo.Step(Input.Green, Input.Green);
var bankBall = solo.Game.Balls.Single();
Place(bankBall, 38, 9, 0, -2);
solo.Step();
Check(bankBall.Vy > 0 && !solo.P2.Lamp, "solo bank returns the ball without a second controller");

var fastFrames = new Table(true);
var slowFrames = new Table(true);
fastFrames.Step(Input.Green);
slowFrames.Step(Input.Green);
for (var i = 0; i < 30; i++) fastFrames.Step();
for (var i = 0; i < 15; i++) slowFrames.Step(ms: 2000.0 / 30);
var fastBall = fastFrames.Game.Balls.Single();
var slowBall = slowFrames.Game.Balls.Single();
Check(Math.Abs(fastBall.X - slowBall.X) < 0.001f && Math.Abs(fastBall.Y - slowBall.Y) < 0.001f, "trajectory follows elapsed time across frame rates");

// Whole games. Nobody at the controls must lose quickly; mashing must not be a safe strategy;
// a player who flips the near flipper as the ball arrives must reach the hatch.
foreach (var coop in new[] { false, true })
{
    var name = coop ? "co-op" : "solo";
    double Play(Func<Table, int, int, Input> policy, out int hatches, out int jackpots, int runs = 12)
    {
        var frames = 0.0;
        hatches = jackpots = 0;
        for (var run = 0; run < runs; run++)
        {
            var play = new Table(coop);
            int t;
            for (t = 0; t < 30 * 600 && play.Game.State == GameOverState.None; t++)
                play.Step(policy(play, 0, t), coop ? policy(play, 1, t) : Input.None);
            frames += t;
            hatches += play.Game.Hatches;
            jackpots += play.Game.Jackpots;
        }
        return frames / runs / 30;
    }
    Input ServeOnly(Table p, int seat, int t) => p.Game.Balls.Count == 0 && t % 6 == 0 ? Input.Green : Input.None;
    var idleSeconds = Play(ServeOnly, out _, out _);
    Check(idleSeconds < 60, $"{name}: an unattended game ends ({idleSeconds:F0} s)");
    var mashSeconds = Play((p, s, t) => t % 9 < 2 ? Input.Green : Input.None, out _, out _);
    Check(mashSeconds < 300, $"{name}: mashing green is not unlosable ({mashSeconds:F0} s)");
    var random = new Random(7);
    var skillSeconds = Play((p, seat, t) =>
    {
        if (p.Game.Balls.Count == 0) return ServeOnly(p, seat, t);
        var input = Input.None;
        foreach (var b in p.Game.Balls)
        {
            var y = seat == 0 ? b.Y : 63 - b.Y;
            var x = seat == 0 ? b.X : 63 - b.X;
            var vy = seat == 0 ? b.Vy : -b.Vy;
            if (y < 41 || vy < -0.2f || random.Next(10) == 0) continue;
            input |= x < 31.5f ? Input.Left : Input.Right;
        }
        return input;
    }, out var naturalHatches, out var naturalJackpots);
    Check(skillSeconds > idleSeconds * 2 && naturalHatches > 0, $"{name}: a player who flips on time lasts {skillSeconds:F0} s and hatches {naturalHatches} eggs, {naturalJackpots} jackpots");
}
if (args.Length > 0)
{
    var shot = new Table(false);
    shot.Step(Input.Green);
    for (var i = 0; i < 40; i++) shot.Step(Input.Left);
    shot.Screen.Save(args[0], "solo");
}

[Flags]
enum Input { None = 0, Left = 1, Right = 2, Green = 4 }

sealed class Pad : IPlayerConsole
{
    public Input Input;
    public bool Lamp;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Lamp = green;
    public Buttons ReadButtons() => Input.HasFlag(Input.Green) ? Buttons.Green : Buttons.None;
    public JoystickDirection ReadJoystick() =>
        (Input.HasFlag(Input.Left) ? JoystickDirection.Left : 0) | (Input.HasFlag(Input.Right) ? JoystickDirection.Right : 0);
}

sealed class Table
{
    private double now;
    public readonly DragonEggGame Game;
    public readonly Pad P1 = new(), P2 = new();
    public readonly Panel Screen = new();
    public Table(bool coop) => Game = new DragonEggGame(coop, () => now);

    /// <summary>Inputs are given from each player's own seat: the far player's Left is their left.</summary>
    public void Step(Input p1 = Input.None, Input p2 = Input.None, double ms = 1000.0 / 30)
    {
        P1.Input = p1;
        // The real top console reports its stick in screen directions, so mirror it as the hardware would.
        P2.Input = (p2 & Input.Green) | (p2.HasFlag(Input.Left) ? Input.Right : 0) | (p2.HasFlag(Input.Right) ? Input.Left : 0);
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
    public void SetPixel(int x, int y, Color color)
    {
        if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color;
    }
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
