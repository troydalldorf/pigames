// Headless checks for Runback, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/RunbackSim
// Checks the backgammon rules (entering, blocks, hits, doubles, the use-both-dice and larger-die
// rules, bearing off, scoring), that the computer beats random play, then plays whole matches
// through the controllers: two people, and one against the computer. Fails loudly if anything throws,
// loses a checker, draws off the screen, stalls or ends wrongly. RB_SNAP=<folder> saves frames.
using System.Drawing;
using Core;
using Core.Sounds;
using Core.Display;
using Runback;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

BgBoard Empty(params (int Player, int Point, int Count)[] stacks)
{
    var b = new BgBoard(empty: true);
    for (var p = 1; p <= 2; p++)
    {
        var placed = stacks.Where(s => s.Player == p).Sum(s => s.Count);
        b.Set(p, BgMove.Off, BgBoard.Checkers - placed);
    }
    foreach (var (pl, pt, n) in stacks) b.Set(pl, pt, n);
    return b;
}
string Show(IEnumerable<BgMove> ms) => string.Join(" ", ms.Select(m => $"{m}/{m.Die}"));

// The start.
{
    var b = new BgBoard();
    Check(b.Pips(1) == 167 && b.Pips(2) == 167, "each side starts with 167 pips");
    Check(Enumerable.Range(0, 26).Sum(i => b[1, i]) == 15 && Enumerable.Range(0, 26).Sum(i => b[2, i]) == 15, "15 checkers each");
    Check(b.RivalAt(1, 1) == 2 && b.RivalAt(1, 19) == 5, "point numbering mirrors: my 1 is their 24");
    var opening = b.LegalMoves(1, new List<int> { 3, 1 });
    Check(opening.Any(m => m.From == 8 && m.To == 5) && opening.Any(m => m.From == 6 && m.To == 5), $"3-1 can make the 5 point ({Show(opening)})");
    Check(b.Turns(1, new[] { 6, 6 }).All(t => t.Moves.Count == 4), "doubles play four moves");
    Check(b.Turns(1, new[] { 3, 1 }).Count > 5, "an opening roll has many distinct plays");
}

// The bar.
{
    var b = Empty((1, BgMove.Bar, 1), (1, 13, 2), (2, 1, 2), (2, 2, 2), (2, 3, 2), (2, 4, 2), (2, 5, 2));
    var moves = b.LegalMoves(1, new List<int> { 6, 5 });
    Check(moves.All(m => m.From == BgMove.Bar && m.To == 19 && m.Die == 6), $"a checker on the bar must enter first, and only on an open point ({Show(moves)})");
    var closed = Empty((1, BgMove.Bar, 1), (1, 13, 2), (2, 1, 2), (2, 2, 2), (2, 3, 2), (2, 4, 2), (2, 5, 2), (2, 6, 2));
    Check(closed.LegalMoves(1, new List<int> { 6, 5 }).Count == 0, "a closed board leaves no moves at all");
    var twoOnBar = Empty((1, BgMove.Bar, 2), (1, 13, 2), (2, 1, 2), (2, 2, 2), (2, 3, 2), (2, 4, 2), (2, 5, 2));
    var t = twoOnBar.Turns(1, new[] { 6, 5 });
    Check(t.All(x => x.Moves.Count == 1 && x.Moves[0].From == BgMove.Bar), "with two on the bar and one way in, only one enters and nothing else moves");
}

// Hits and blocks.
{
    var b = Empty((1, 13, 1), (2, 17, 1), (2, 18, 2));   // A rival blot on my 8, a block on my 7.
    var moves = b.SingleMoves(1, 5);
    Check(moves.Any(m => m.To == 8 && m.Hit), "landing on a lone rival checker hits it");
    Check(!b.SingleMoves(1, 6).Any(m => m.To == 7), "two rival checkers close a point");
    b.Apply(1, moves.First(m => m.To == 8));
    Check(b.OnBar(2) == 1 && b[2, 17] == 0 && b[1, 8] == 1, "the hit checker goes to the bar");
}

// The whole-turn rules.
{
    // 6-3 from my 13 with my 7 closed: the 6 can't go first, so play the 3 then the 6.
    var b = Empty((1, 13, 1), (1, 1, 2), (2, 18, 2));
    var moves = b.LegalMoves(1, new List<int> { 6, 3 });
    Check(moves.Count == 1 && moves[0].From == 13 && moves[0].To == 10, $"you must play both dice when you can, so the order is forced ({Show(moves)})");
    // 6-3 from my 13 with my 4 closed: either die alone, never both, so the 6 it must be.
    var c = Empty((1, 13, 1), (1, 1, 2), (2, 21, 2));
    var only = c.LegalMoves(1, new List<int> { 6, 3 });
    Check(only.Count == 1 && only[0].Die == 6, $"when only one die can be used, it must be the larger ({Show(only)})");
    // 6-3 where the 6 is blocked outright and the 3 plays, but no 6 after it: the smaller die is fine then.
    var e = Empty((1, 13, 1), (1, 1, 2), (2, 18, 2), (2, 21, 2));
    var small = e.LegalMoves(1, new List<int> { 6, 3 });
    Check(small.Count == 1 && small[0].Die == 3, $"if the larger can't be played, the smaller is ({Show(small)})");
}

// Bearing off.
{
    var b = Empty((1, 5, 1), (1, 3, 2), (2, 20, 2));
    Check(b.SingleMoves(1, 6).Select(m => m.ToString()).SequenceEqual(new[] { "5>OFF" }), "a big die bears off from the highest point");
    var four = b.SingleMoves(1, 4).Select(m => m.ToString()).ToList();
    Check(four.Contains("5>1") && !four.Contains("3>OFF"), $"a die higher than a point can't bear it off while a checker sits higher ({string.Join(" ", four)})");
    var three = b.SingleMoves(1, 3).Select(m => m.ToString()).ToList();
    Check(three.Contains("3>OFF") && three.Contains("5>2"), "an exact die bears off");
    var notHome = Empty((1, 7, 1), (1, 3, 2), (2, 20, 2));
    Check(!notHome.SingleMoves(1, 3).Any(m => m.To == BgMove.Off), "no bearing off until every checker is home");
    var last = Empty((1, 2, 1), (2, 20, 2));
    last.Apply(1, last.SingleMoves(1, 5)[0]);
    Check(last.IsOver && last.Winner == 1, "the last checker off wins");
}

// Scoring.
{
    var single = Empty((2, 20, 2));
    single.Set(2, BgMove.Off, 13);
    Check(single.Winner == 1 && single.Score() == 1, "a plain win scores 1");
    var gammon = Empty((2, 10, 15));
    Check(gammon.Score() == 2, "a gammon (loser bore off none) scores 2");
    var bg = Empty((2, 10, 14), (2, 22, 1));
    Check(bg.Score() == 3, "a backgammon (a loser's checker still in the winner's home) scores 3");
}

// The computer against random play.
{
    var rnd = new Random(9);
    var ai = new BgAi(new Random(9)) { Noise = 0 };
    var wins = 0;
    const int games = 30;
    for (var g = 0; g < games; g++)
    {
        var b = new BgBoard();
        var p = 1 + g % 2;
        var guard = 0;
        while (!b.IsOver && guard++ < 2000)
        {
            var dice = new[] { 1 + rnd.Next(6), 1 + rnd.Next(6) };
            List<BgMove> turn;
            if (p == 1) turn = ai.BestTurn(b, 1, dice);
            else
            {
                var all = b.Turns(2, dice);
                turn = all.Count == 0 ? new List<BgMove>() : all[rnd.Next(all.Count)].Moves;
            }
            foreach (var m in turn) b.Apply(p, m);
            p = BgBoard.Rival(p);
        }
        if (b.Winner == 1) wins++;
    }
    Check(wins >= games * 0.8, $"the computer beats random play ({wins} of {games})");
}

// Whole matches through the controllers.
var snapDir = Environment.GetEnvironmentVariable("RB_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var totals = (Rerolls: 0, Auto: 0, Hot: 0);
var runs = Environment.GetEnvironmentVariable("RB_ONE") != null ? 2 : 4;
for (var run = 0; run < runs; run++)
{
    var vsComputer = run % 2 == 1;
    var seed = 40 + run;
    var clock = 0.0;
    var game = new RunbackGame(vsComputer ? RunbackMode.VsComputer : RunbackMode.Versus, () => clock, new Random(seed));
    var pilots = new[] { null!, new Autopilot(game, 1, new Random(seed * 7)), new Autopilot(game, 2, new Random(seed * 13)) };
    var display = new CheckingDisplay();
    var frames = 0;
    var idle = 0;
    var lastMoves = 0;
    var lost = 0;
    var tag = vsComputer ? $"cpu{run}" : $"duo{run}";
    while (game.State == GameOverState.None && frames < 30 * 60 * 30)
    {
        clock += 40;
        game.HandleInput(pilots[1]);
        game.Handle2PInput(pilots[2]);
        game.Update();
        game.Draw(display);
        frames++;
        for (var p = 1; p <= 2; p++)
            if (Enumerable.Range(0, 26).Sum(i => game.Board[p, i]) != 15) lost++;
        if (game.MovesPlayed == lastMoves && game.Phase is not (RunbackPhase.MatchOver or RunbackPhase.GameEnd or RunbackPhase.Intro)) idle++; else idle = 0;
        lastMoves = game.MovesPlayed;
        if (idle > 30 * 30)
        {
            Console.WriteLine($"     STALL: phase {game.Phase}, active {game.Active}, legal {game.Legal.Count}");
            break;
        }
        if (snapDir != null && run < 2 && (frames % 200 == 0 || game.Phase is RunbackPhase.Intro or RunbackPhase.Opening or RunbackPhase.GameEnd or RunbackPhase.MatchOver && frames % 15 == 0))
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{tag}-{frames:00000}-{game.Phase}.ppm"));
        }
    }
    totals.Rerolls += game.Rerolls;
    totals.Auto += game.AutoMoves;
    totals.Hot += game.HotLandings;
    Console.WriteLine($"     {tag}: {game.State} after {frames * 40 / 1000.0 / 60:0.0} min, {game.Games} games, score {game.Score(1)}-{game.Score(2)}, " +
                      $"{game.MovesPlayed} moves, hits {game.Hits}, hot landings {game.HotLandings}, re-rolls {game.Rerolls}, auto moves {game.AutoMoves}");
    var winner = game.Score(1) >= RunbackGame.MatchPoints ? 1 : game.Score(2) >= RunbackGame.MatchPoints ? 2 : 0;
    Check(winner != 0 && game.State == (winner == 1 ? GameOverState.Player1Wins : GameOverState.Player2Wins), $"{tag}: ends when someone reaches 3 points, with them the winner");
    Check(lost == 0, $"{tag}: never loses or gains a checker");
    Check(display.OffScreen == 0, $"{tag}: nothing drawn off screen ({display.OffScreen})");
    Check(idle <= 30 * 30, $"{tag}: never stalls");
    Check(game.LongLines == 0, $"{tag}: every news line fits the band ({game.LongLines} too long)");
    Check(pilots[1].Presses > 0 && (vsComputer || pilots[2].Presses > 0), $"{tag}: both seats played through their controllers");
}
Check(totals.Hot > 0 && totals.Rerolls > 0, $"hot points are landed on and re-rolls used ({totals.Hot} landings, {totals.Rerolls} re-rolls)");
Check(totals.Auto > 0, $"the shot clock plays for a player who runs out of time ({totals.Auto} moves)");

Check(Audio.PlayCount("runback dice") > 0 && Audio.PlayCount("place") > 0, "runback plays dice and checker sounds");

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
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            if (fillColor != null || i == 0 || j == 0 || i == width - 1 || j == height - 1)
                SetPixel(x + i, y + j, fillColor ?? color);
    }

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
/// Plays one seat like a person: on its turn, nudges the stick through the offered moves a random
/// number of times and presses Green, uses a banked re-roll now and then, and every so often dithers
/// until the shot clock runs out. Holds each input for two frames and lets go for two.
/// </summary>
class Autopilot : IPlayerConsole
{
    private readonly RunbackGame game;
    private readonly int player;
    private readonly Random random;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    private int nudges = -1;
    private bool dither;
    private int lastTurnMoves = -1;
    private int lastTurn = -1;
    public int Presses;

    public Autopilot(RunbackGame game, int player, Random random)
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
        if (game.Turns != lastTurn) dither = random.NextDouble() < 0.04;
        if (game.Turns != lastTurn || game.MovesPlayed != lastTurnMoves) nudges = random.Next(4);
        lastTurn = game.Turns;
        lastTurnMoves = game.MovesPlayed;
        if (dither) { stick = random.Next(2) == 0 ? JoystickDirection.Left : JoystickDirection.Right; return; }
        if (game.CanReroll(player) && random.NextDouble() < 0.5) { buttons = Buttons.Blue; Presses++; return; }
        if (nudges > 0)
        {
            nudges--;
            stick = random.Next(2) == 0 ? JoystickDirection.Left : JoystickDirection.Right;
            return;
        }
        buttons = random.Next(2) == 0 ? Buttons.Green : Buttons.Red;
        Presses++;
        nudges = -1;
    }
}
