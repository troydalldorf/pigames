// Headless checks for Tic Tac Toe, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/TicTacToeSim
// Checks the three rule sets directly and the computer's strength, then plays whole matches through
// the controllers (player 2's stick turned round, as on the box), in versus and against the computer,
// one of them chosen on the picker. Fails loudly if anything throws, draws off the screen, stalls or
// ends wrongly. TTT_SNAP=<folder> saves frames as images.
using System.Drawing;
using Core;
using Core.Display;
using TicTacToe;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

TttBoard PlayAll(TttRules rules, params int[] cells)
{
    var b = new TttBoard(rules);
    foreach (var c in cells) b.Play(c);
    return b;
}

// Classic.
{
    var b = PlayAll(TttRules.Classic, 0, 3, 1, 4, 2);
    Check(b.IsOver && b.Winner == 1 && b.WinLine!.SequenceEqual(new[] { 0, 1, 2 }), "classic: three across wins");
    Check(!b.IsLegal(5), "classic: nothing is legal once it's won");
    var draw = PlayAll(TttRules.Classic, 0, 1, 2, 4, 3, 5, 7, 6, 8);
    Check(draw.IsOver && draw.Winner == 0 && draw.WinLine == null, "classic: a full board with no line is a draw");
    var threats = PlayAll(TttRules.Classic, 0, 3, 4);
    Check(threats.WinningCells(1).SequenceEqual(new[] { 8 }), "classic: the threat to block is found");
    var fork = PlayAll(TttRules.Classic, 0, 1, 4, 8, 6);
    Check(fork.WinningCells(1).Count == 2, "classic: a fork is two threats at once");
    var copy = threats.Copy();
    copy.Play(8);
    Check(threats[8] == 0, "a copy plays without touching the original");
}

// Fade.
{
    var b = PlayAll(TttRules.Fade, 0, 4, 1, 8, 5);
    Check(b.Oldest(1) == 0 && b.Oldest(2) == -1, "fade: the oldest of three marks is marked to go");
    var move = b.Play(3);   // O's third.
    Check(move.Vanished == -1 && b.Oldest(2) == 4, "fade: the third mark stays");
    move = b.Play(6);       // X's fourth: 0 goes.
    Check(move.Vanished == 0 && b[0] == 0 && b.History(1).Count == 3, "fade: a fourth mark wipes out the oldest");
    var noStale = PlayAll(TttRules.Fade, 0, 3, 1, 4, 6, 8);
    var m2 = noStale.Play(2);   // 0,1,2 would win, but 0 goes as 2 lands.
    Check(m2.Vanished == 0 && !noStale.IsOver, "fade: a line that includes your vanishing mark doesn't win");
    Check(!noStale.WinningCells(1).Contains(2), "fade: threats account for the mark that will go");
}

// Ultimate.
{
    var b = new TttBoard(TttRules.Ultimate);
    Check(b.LegalMoves().Count == 81, "ultimate: the first move can go anywhere");
    b.Play(TttBoard.CellAt(4, 2));
    Check(b.Forced == 2 && b.LegalMoves().All(c => TttBoard.BoardOf(c) == 2) && b.LegalMoves().Count == 9,
        "ultimate: the slot you play sends your rival to that board");
    Check(TttBoard.BoardOf(TttBoard.CellAt(7, 5)) == 7 && TttBoard.SlotOf(TttBoard.CellAt(7, 5)) == 5, "ultimate: cell numbering round-trips");

    // O takes the 1-4-7 column of board 0 while X keeps being sent back there.
    var u = new TttBoard(TttRules.Ultimate);
    u.Play(TttBoard.CellAt(0, 0)); u.Play(TttBoard.CellAt(0, 1));    // X sends O to 0; O sends X to 1.
    u.Play(TttBoard.CellAt(1, 0)); u.Play(TttBoard.CellAt(0, 4));    // X sends O to 0; O sends X to 4.
    u.Play(TttBoard.CellAt(4, 0));                                   // X sends O to 0...
    var m = u.Play(TttBoard.CellAt(0, 7));                           // ...where O completes the column.
    Check(m.SmallWon == 0 && u.SmallOwner(0) == 2 && !u.IsLegal(TttBoard.CellAt(0, 2)), "ultimate: three in a row inside a small board wins and closes it");
    Check(u.Forced == 7, "ultimate: sent to an open board");
    u.Play(TttBoard.CellAt(7, 0));                                   // X sends O to board 0, which is won.
    Check(u.Forced == -1 && u.LegalMoves().All(c => TttBoard.BoardOf(c) != 0), "ultimate: sent to a won board means any open board");
}

// The computer: perfect at Classic when it isn't blundering, and it beats random players at all three.
{
    var losses = 0;
    for (var g = 0; g < 30; g++)
    {
        var rng = new Random(g);
        var ai = new TttAi(new Random(g + 100));
        var b = new TttBoard(TttRules.Classic, g % 2 + 1);
        while (!b.IsOver)
        {
            var moves = b.LegalMoves();
            b.Play(b.Turn == 2 ? ai.Choose(b) : moves[rng.Next(moves.Count)]);
        }
        if (b.Winner == 1) losses++;
    }
    Check(losses == 0, $"classic: the computer never loses to random play ({losses} of 30)");

    var draws = 0;
    for (var g = 0; g < 6; g++)
    {
        var a1 = new TttAi(new Random(g));
        var a2 = new TttAi(new Random(g + 7));
        var b = new TttBoard(TttRules.Classic);
        while (!b.IsOver) b.Play((b.Turn == 1 ? a1 : a2).Choose(b));
        if (b.Winner == 0) draws++;
    }
    Check(draws == 6, $"classic: the computer against itself always draws ({draws} of 6)");

    var casual = 0;
    for (var g = 0; g < 40; g++)
    {
        var rng = new Random(g);
        var ai = new TttAi(new Random(g + 300), blunder: 0.3);
        var strong = new TttAi(new Random(g + 600));
        var b = new TttBoard(TttRules.Classic, g % 2 + 1);
        while (!b.IsOver) b.Play(b.Turn == 2 ? ai.Choose(b) : strong.Choose(b));
        if (b.Winner == 1) casual++;
    }
    Check(casual is > 0 and < 30, $"classic: with blunders on, the computer can be beaten, but not easily ({casual} of 40)");

    foreach (var rules in new[] { TttRules.Fade, TttRules.Ultimate })
    {
        var wins = 0;
        const int games = 6;
        for (var g = 0; g < games; g++)
        {
            var rng = new Random(g);
            var ai = new TttAi(new Random(g + 200)) { TimeBudgetMs = 60 };
            var b = new TttBoard(rules, g % 2 + 1);
            while (!b.IsOver)
            {
                var moves = b.LegalMoves();
                b.Play(b.Turn == 2 ? ai.Choose(b) : moves[rng.Next(moves.Count)]);
            }
            if (b.Winner == 2) wins++;
        }
        Check(wins >= games - 1, $"{rules.ToString().ToLower()}: the computer beats random play ({wins} of {games})");
    }

    // Thinking time is bounded even on an open Ultimate board.
    var open = new TttBoard(TttRules.Ultimate);
    var watch = System.Diagnostics.Stopwatch.StartNew();
    new TttAi { TimeBudgetMs = 450 }.Choose(open);
    Check(watch.ElapsedMilliseconds < 700, $"ultimate: the computer answers within its time ({watch.ElapsedMilliseconds} ms)");
}

// Speed: steps follow the clock, not the frame count.
{
    double clock = 0;
    var game = new TicTacToeGame(TicTacToeMode.Versus, TttRules.Classic, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Steps;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Steps - at33 * 2) <= 2, $"steps follow the clock ({at33}, then {game.Steps - at33})");
}

// Whole matches through the controllers.
var snapDir = Environment.GetEnvironmentVariable("TTT_SNAP");
var runs = new (TicTacToeMode Mode, TttRules Rules, bool UsePicker)[]
{
    (TicTacToeMode.Versus, TttRules.Classic, true),
    (TicTacToeMode.VsComputer, TttRules.Classic, false),
    (TicTacToeMode.Versus, TttRules.Fade, false),
    (TicTacToeMode.VsComputer, TttRules.Fade, true),
    (TicTacToeMode.Versus, TttRules.Ultimate, true),
    (TicTacToeMode.VsComputer, TttRules.Ultimate, false),
};
for (var run = 0; run < runs.Length; run++)
{
    var (mode, rules, usePicker) = runs[run];
    var clock = 0.0;
    var game = new TicTacToeGame(mode, usePicker ? null : rules, () => clock, new Random(run));
    game.ComputerThinkMs = 80;
    var pilots = new[] { null!, new Autopilot(game, 1, new Random(run + 10), (int)rules), new Autopilot(game, 2, new Random(run + 20), (int)rules) };
    var display = new CheckingDisplay();
    int frames = 0, lastMoves = 0, idle = 0, roundsSeen = 0, illegalCursor = 0;
    var tag = $"{mode}-{rules}";
    while (game.State == GameOverState.None && frames < 30 * 60 * 30)
    {
        // The computer thinks in real time while this clock is fake: wait for it, as the box would.
        while (game.ComputerThinking) Thread.Sleep(1);
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[1]);
        game.Handle2PInput(pilots[2]);
        game.Update();
        game.Draw(display);
        frames++;
        roundsSeen = Math.Max(roundsSeen, game.Round);
        var (cx, cy) = game.Cursor(game.Board.Turn);
        if (cx < 0 || cy < 0 || cx >= game.Board.Size || cy >= game.Board.Size) illegalCursor++;
        if (game.Moves == lastMoves) idle++; else idle = 0;
        lastMoves = game.Moves;
        if (idle > 30 * 60)
        {
            Console.WriteLine($"     STALL: phase {game.Phase}, turn {game.Board.Turn}, canAct {game.CanAct(game.Board.Turn)}, cursor {game.Cursor(game.Board.Turn)}, forced {game.Board.Forced}");
            break;
        }
        if (snapDir != null && (frames % 90 == 0 || game.Phase == TicTacToePhase.Result && frames % 6 == 0))
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{tag}-{frames:00000}.ppm"));
        }
    }
    Console.WriteLine($"     match {run + 1} ({tag}{(usePicker ? ", picked" : "")}): {game.State} after {frames * 39 / 1000.0 / 60:0.0} min, " +
                      $"{roundsSeen} round(s), {game.Moves} moves, wins {game.Wins(1)}-{game.Wins(2)}");
    Check(game.Rules == rules, $"match {run + 1}: plays the rules that were picked");
    var expected = game.MatchWinner switch { 1 => GameOverState.Player1Wins, 2 => GameOverState.Player2Wins, _ => GameOverState.Draw };
    var decided = game.Wins(1) >= game.RoundsToWin || game.Wins(2) >= game.RoundsToWin || rules == TttRules.Ultimate || game.Round >= 9;
    Check(game.State == expected && decided, $"match {run + 1}: ends with the right winner once the match is decided");
    Check(display.OffScreen == 0, $"match {run + 1}: nothing drawn off screen ({display.OffScreen})");
    Check(idle <= 30 * 60 && illegalCursor == 0, $"match {run + 1}: never stalls, cursor stays on the board");
    Check(pilots[1].Presses > 0 && (mode == TicTacToeMode.VsComputer || pilots[2].Presses > 0), $"match {run + 1}: both seats played through their controllers");
}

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
/// Plays one seat like a person: on the picker, pushes the stick until its rules are chosen and
/// presses Green; in play, picks a random legal square (blocking a threat when it sees one, now and
/// then pressing on a taken square), walks the cursor there and presses Green. Holds each input for
/// two frames and lets go for two. Player 2's stick is turned round by the game, so this pushes the
/// opposite way to move on screen.
/// </summary>
class Autopilot : IPlayerConsole
{
    private readonly TicTacToeGame game;
    private readonly int player;
    private readonly Random random;
    private readonly int wantPick;
    private int? target;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    public int Presses;

    public Autopilot(TicTacToeGame game, int player, Random random, int wantPick)
    {
        this.game = game;
        this.player = player;
        this.random = random;
        this.wantPick = wantPick;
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
        if (game.CanPick(player))
        {
            if (player == 2) return;    // Leave the choosing to player 1.
            if (game.PickIndex != wantPick) stick = JoystickDirection.Right;
            else { buttons = Buttons.Green; Presses++; }
            return;
        }
        if (!game.CanAct(player)) { target = null; return; }
        var board = game.Board;
        if (target == null || !board.IsLegal(target.Value))
        {
            var moves = board.LegalMoves();
            if (random.NextDouble() < 0.05) { buttons = Buttons.Green; Presses++; return; }   // A wrong press now and then.
            var block = board.WinningCells(TttBoard.Rival(player)).Where(board.IsLegal).ToList();
            target = block.Count > 0 && random.NextDouble() < 0.7 ? block[0] : moves[random.Next(moves.Count)];
        }
        var (cx, cy) = game.Cursor(player);
        var (tx, ty) = (target.Value % board.Size, target.Value / board.Size);
        var flip = player == 2;
        if (cx < tx) stick = flip ? JoystickDirection.Left : JoystickDirection.Right;
        else if (cx > tx) stick = flip ? JoystickDirection.Right : JoystickDirection.Left;
        else if (cy < ty) stick = flip ? JoystickDirection.Up : JoystickDirection.Down;
        else if (cy > ty) stick = flip ? JoystickDirection.Down : JoystickDirection.Up;
        else { buttons = Buttons.Green; Presses++; target = null; }
    }
}
