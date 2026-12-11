// Headless checks for Morris, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/MorrisSim
// Checks the rules (lines, mills, taking, sliding, flying, losing), that the computer beats random
// play and thinks quickly, then plays whole matches through the controllers: two people, and one
// against the computer. Fails loudly if anything throws, draws off the screen, stalls or ends
// wrongly. MS_SNAP=<folder> saves frames as PPMs.
using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Sounds;
using Core.Display;
using Morris;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

MorrisBoard Setup(int hand1, int hand2, params (int Point, int Player)[] men)
{
    var b = new MorrisBoard();
    b.SetHand(1, hand1);
    b.SetHand(2, hand2);
    foreach (var (q, p) in men) b.Set(q, p);
    return b;
}

// The board.
{
    Check(MorrisBoard.Mills.Length == 16, "16 lines of three");
    Check(Enumerable.Range(0, 24).All(q => MorrisBoard.MillsAt[q].Length == 2), "every point lies on two lines");
    Check(MorrisBoard.Adjacent.Sum(a => a.Length) == 64, "32 links between points");
    Check(MorrisBoard.Adjacent[4].SequenceEqual(new[] { 1, 3, 5, 7 }) && MorrisBoard.Adjacent[0].SequenceEqual(new[] { 1, 9 }), "a middle point has four neighbours, a corner two");
    var b = new MorrisBoard();
    Check(b.Moves(1).Count == 24 && b.InHand(1) == 9 && b.Alive(2) == 9, "the opening: nine in hand, 24 places");
    var xy = Enumerable.Range(0, 24).Select(MorrisGame.PointXY).ToList();
    Check(xy.Distinct().Count() == 24 && xy.All(p => p.X is >= 6 and <= 57 && p.Y is >= 9 and <= 55), "points sit inside the board area, clear of the news lines and columns");
}

// Mills and taking.
{
    var b = Setup(7, 7, (0, 1), (1, 1), (9, 2), (21, 2), (4, 2), (7, 2));
    var mills = b.Step(1, MMove.Hand, 2);
    Check(mills == 1 && b.IsMill(0) && b.InMill(1), "three in a row is a mill");
    var r = b.Removable(1);
    Check(r.OrderBy(x => x).SequenceEqual(new[] { 4, 7, 9, 21 }), $"a mill may take any rival man ({string.Join(",", r)})");
    var c = Setup(0, 0, (0, 1), (1, 1), (5, 1), (9, 2), (21, 2), (3, 2), (6, 2), (22, 2));
    // Player 2's 3-10-18 is a mill; 9 is loose.
    c.Set(10, 2); c.Set(18, 2);
    Check(c.InMill(3) && !c.InMill(9), "men in a rival mill are recognised");
    var loose = c.Removable(1);
    Check(!loose.Contains(3) && !loose.Contains(10) && !loose.Contains(18) && loose.Contains(9), "men in a mill are safe while others are loose");
    var all = Setup(0, 0, (0, 1), (1, 1), (3, 2), (10, 2), (18, 2));
    Check(all.Removable(1).Count == 3, "when every rival man is in a mill, any may be taken");
    var dbl = Setup(1, 5, (0, 1), (1, 1), (9, 1), (21, 1), (4, 2));
    Check(dbl.MillsMadeAt(1, 2) == 1 && Setup(1, 5, (1, 1), (2, 1), (9, 1), (21, 1)).MillsMadeAt(1, 0) == 2, "one man can close two mills at once");
    var moves = Setup(1, 5, (0, 1), (1, 1), (4, 2), (7, 2)).Moves(1);
    Check(moves.Where(m => m.To == 2).All(m => m.Takes) && moves.Count(m => m.To == 2) == 2, "closing a mill comes with a capture for each rival man it may take");
}

// Sliding and flying.
{
    var b = Setup(0, 0, (4, 1), (3, 1), (5, 1), (21, 1), (1, 2), (20, 2), (22, 2));
    Check(b.Destinations(1, 4).SequenceEqual(new[] { 7 }), "a man slides only to an empty neighbour");
    Check(!b.Flying(1) && b.Destinations(1, 3).OrderBy(x => x).SequenceEqual(new[] { 10 }), "four men can't fly");
    Check(b.Flying(2) && b.Destinations(2, 1).Count == 24 - 7, "three men fly to any empty point");
    var blocked = Setup(0, 0, (0, 1), (2, 1), (21, 1), (23, 1), (1, 2), (9, 2), (14, 2), (22, 2), (4, 2), (10, 2), (13, 2), (19, 2));
    Check(!blocked.CanMove(1) && blocked.HasLost(1), "a side that can't move has lost");
    var two = Setup(0, 0, (0, 1), (1, 1), (5, 2), (6, 2), (7, 2));
    Check(two.HasLost(1) && !two.HasLost(2), "a side down to two men has lost");
    var placing = Setup(2, 2, (0, 1));
    Check(!placing.HasLost(1), "men still in hand count: placing never loses on numbers alone");
    Check(placing.Destinations(1, 0).Count == 0, "no sliding while there are men to place");
}

// The computer.
{
    var rnd = new Random(5);
    var ai = new MorrisAi(new Random(5)) { Noise = 0 };
    int wins = 0, draws = 0;
    const int games = 20;
    var slowest = 0.0;
    var watch = new Stopwatch();
    for (var g = 0; g < games; g++)
    {
        var b = new MorrisBoard();
        var p = 1 + g % 2;
        var ply = 0;
        while (!b.HasLost(p) && ply++ < 200)
        {
            MMove m;
            if (p == 1)
            {
                watch.Restart();
                m = ai.Best(b, 1);
                slowest = Math.Max(slowest, watch.Elapsed.TotalMilliseconds);
            }
            else
            {
                var all = b.Moves(2);
                m = all[rnd.Next(all.Count)];
            }
            b.Apply(p, m);
            p = MorrisBoard.Rival(p);
        }
        if (b.HasLost(2)) wins++;
        else if (!b.HasLost(1)) draws++;
    }
    Check(wins >= games * 0.9, $"the computer beats random play ({wins} of {games}, {draws} unfinished)");
    Check(slowest < 400, $"the computer thinks quickly on the Mac (slowest {slowest:0} ms; the Pi is ~4x slower)");

    // Takes a free mill when one is there.
    var free = Setup(5, 5, (0, 1), (1, 1), (9, 2), (21, 2));
    var pick = ai.Best(free, 1);
    Check(pick.To == 2 && pick.Takes, $"the computer closes an open mill ({pick})");
    var block = Setup(5, 5, (0, 2), (1, 2), (9, 1), (22, 1));
    Check(ai.Best(block, 1).To == 2, "the computer blocks a mill about to close");
}

// Whole matches through the controllers.
var snapDir = Environment.GetEnvironmentVariable("MS_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var totals = (Mills: 0, Taken: 0, Auto: 0, Games: 0, Draws: 0);
const int runs = 4;
for (var run = 0; run < runs; run++)
{
    var vsComputer = run % 2 == 1;
    var seed = 70 + run;
    var clock = 0.0;
    var game = new MorrisGame(vsComputer ? MorrisMode.VsComputer : MorrisMode.Versus, () => clock, new Random(seed));
    var pilots = new[] { null!, new Autopilot(game, 1, new Random(seed * 7)), new Autopilot(game, 2, new Random(seed * 13)) };
    var display = new CheckingDisplay();
    var frames = 0;
    var idle = 0;
    var lastTurns = 0;
    var badMen = 0;
    var tag = vsComputer ? $"cpu{run}" : $"duo{run}";
    while (game.State == GameOverState.None && frames < 30 * 60 * 40)
    {
        clock += 40;
        game.HandleInput(pilots[1]);
        game.Handle2PInput(pilots[2]);
        game.Update();
        game.Draw(display);
        frames++;
        for (var p = 1; p <= 2; p++)
            if (game.Board.Alive(p) > 9 || game.Board.OnBoard(p) != Enumerable.Range(0, 24).Count(q => game.Board[q] == p)) badMen++;
        if (game.TurnsPlayed == lastTurns && game.Phase == MorrisPhase.Play) idle++; else idle = 0;
        lastTurns = game.TurnsPlayed;
        if (idle > 30 * 25)
        {
            Console.WriteLine($"     STALL: active {game.Active}, step {game.Turn}, cursor {game.Cursor(game.Active)}");
            break;
        }
        if (snapDir != null && (frames % 150 == 0 || game.Phase is MorrisPhase.Intro or MorrisPhase.GameEnd && frames % 6 == 0))
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{tag}-{frames:00000}-{game.Phase}-{game.Turn}.ppm"));
        }
    }
    totals.Mills += game.MillsMade;
    totals.Taken += game.MenTaken;
    totals.Auto += game.AutoTurns;
    totals.Games += game.Games;
    totals.Draws += game.Draws;
    Console.WriteLine($"     {tag}: {game.State} after {frames * 40 / 1000.0 / 60:0.0} min, {game.Games} games ({game.Draws} drawn), wins {game.Wins(1)}-{game.Wins(2)}, " +
                      $"{game.TurnsPlayed} turns, mills {game.MillsMade}, taken {game.MenTaken}, blockades {game.Blockades}, auto turns {game.AutoTurns}");
    var w1 = game.Wins(1);
    var w2 = game.Wins(2);
    var expect = w1 > w2 ? GameOverState.Player1Wins : w2 > w1 ? GameOverState.Player2Wins : GameOverState.Draw;
    Check(game.State == expect && (Math.Max(w1, w2) >= MorrisGame.WinsNeeded || game.Games >= MorrisGame.MaxGames),
        $"{tag}: ends at two game wins (or five games), the leader winning");
    Check(badMen == 0, $"{tag}: men are never lost or doubled");
    Check(display.OffScreen == 0, $"{tag}: nothing drawn off screen ({display.OffScreen})");
    Check(idle <= 30 * 25, $"{tag}: never stalls");
    Check(game.LongLines == 0, $"{tag}: every news line fits ({game.LongLines} too long)");
    Check(pilots[1].Presses > 0 && (vsComputer || pilots[2].Presses > 0), $"{tag}: both seats played through their controllers");
}
Check(totals.Mills > 0 && totals.Taken > 0, $"mills are made and men taken ({totals.Mills} mills, {totals.Taken} taken)");
Check(totals.Auto > 0, $"the fuse plays for a player who runs out of time ({totals.Auto} turns)");

Check(Audio.PlayCount("place") > 0 && Audio.PlayCount("morris mill") > 0, "morris plays placing and mill sounds");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class CheckingDisplay : IDisplay
{
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x < 0 || y < 0 || x > 63 || y > 63) OffScreen++; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        SetPixel(x, y, color);
        SetPixel(x + width - 1, y + height - 1, color);
    }
}

class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }

    /// <summary>Saves as a PPM, each LED an 8x8 square with a dark gap, like the panel.</summary>
    public void Save(string path)
    {
        using var f = File.Create(path);
        f.Write(System.Text.Encoding.ASCII.GetBytes("P6 512 512 255\n"));
        for (var y = 0; y < 512; y++)
        for (var x = 0; x < 512; x++)
        {
            var gap = x % 8 == 7 || y % 8 == 7;
            var c = gap ? Color.FromArgb(9, 9, 11) : pixels[x / 8, y / 8];
            if (!gap && c.R + c.G + c.B == 0) c = Color.FromArgb(20, 20, 25);
            f.WriteByte(c.R); f.WriteByte(c.G); f.WriteByte(c.B);
        }
    }
}

/// <summary>
/// Plays one seat like a person: on its turn, nudges the stick a few random ways and presses Green,
/// now and then backs out of a choice with Red, and every so often dithers until the fuse burns out.
/// Holds each input for two frames and lets go for two.
/// </summary>
class Autopilot : IPlayerConsole
{
    private static readonly JoystickDirection[] Ways =
        { JoystickDirection.Up, JoystickDirection.Down, JoystickDirection.Left, JoystickDirection.Right, JoystickDirection.UpAndLeft };
    private readonly MorrisGame game;
    private readonly int player;
    private readonly Random random;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    private int nudges = -1;
    private bool dither;
    private int lastTurn = -1;
    private TurnStep lastStep;
    public int Presses;

    public Autopilot(MorrisGame game, int player, Random random)
    {
        this.game = game;
        this.player = player;
        this.random = random;
    }

    public JoystickDirection ReadJoystick()
    {
        frame++;
        if (frame % 4 == 0) Decide();
        else if (frame % 4 == 2) { stick = JoystickDirection.None; buttons = Buttons.None; }
        return stick;
    }

    public Buttons ReadButtons() => buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private void Decide()
    {
        stick = JoystickDirection.None;
        buttons = Buttons.None;
        if (!game.CanAct(player)) { nudges = -1; return; }
        if (game.TurnsPlayed != lastTurn) dither = random.NextDouble() < 0.03;
        if (game.TurnsPlayed != lastTurn || game.Turn != lastStep || nudges < 0) nudges = random.Next(4);
        lastTurn = game.TurnsPlayed;
        lastStep = game.Turn;
        if (dither) { stick = Ways[random.Next(Ways.Length)]; return; }
        if (nudges > 0)
        {
            nudges--;
            stick = Ways[random.Next(Ways.Length)];
            return;
        }
        buttons = game.Turn == TurnStep.Target && random.NextDouble() < 0.1 ? Buttons.Red : Buttons.Green;
        Presses++;
        nudges = random.Next(3);
    }
}
