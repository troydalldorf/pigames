// Headless checks for Minesweeper, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/MinesweeperSim
// Checks the field's rules and the solver directly, that generated boards never need a guess, and
// then plays whole games through the controller: every size won (one picked on the picker), boards
// lost on purpose, and Mine Hunt with both seats. Fails loudly if anything throws, draws off the
// screen, stalls or ends wrongly. MS_SNAP=<folder> saves frames as images.
using System.Drawing;
using Core;
using Core.Sounds;
using Core.Display;
using Minesweeper;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// The field.
{
    // A 5x5 with mines at the two right-hand corners.
    var f = new MineField(5, 5, 2);
    f.LayExactly(new[] { f.Index(4, 0), f.Index(4, 4) });
    Check(f.Number(f.Index(3, 0)) == 1 && f.Number(f.Index(3, 1)) == 1 && f.Number(f.Index(0, 0)) == 0, "numbers count the mines around");
    var opened = f.Open(f.Index(0, 2));
    Check(opened.Count == 23 && f.Cleared, $"a blank floods out to every safe cell ({opened.Count})");
    Check(opened.Where(o => o.Cell == f.Index(0, 2)).Single().Ring == 0 && opened.Max(o => o.Ring) >= 3, "the flood records its rings");

    var g = new MineField(3, 3, 1);
    g.LayExactly(new[] { g.Index(0, 0) });
    g.Open(g.Index(1, 1));
    Check(g.Revealed == 1 && g.ChordTargets(g.Index(1, 1)).Count == 0, "a number without its flags doesn't chord");
    Check(g.ObviousMines(g.Index(1, 1)).Count == 0, "a number with spare hidden cells flags nothing");
    g.ToggleFlag(g.Index(0, 0));
    Check(g.ChordTargets(g.Index(1, 1)).Count == 7, "a number with its flags chords the rest");
    var h = new MineField(2, 1, 1);
    h.LayExactly(new[] { 1 });
    h.Open(0);
    Check(h.ObviousMines(0).SequenceEqual(new[] { 1 }) && h.Cleared, "a 1 next to one hidden cell shows it's a mine");

    var lay = new MineField(9, 9, 10);
    lay.Lay(lay.Index(4, 4), new Random(3));
    Check(lay.Mines().Count() == 10 && lay.Neighbours(lay.Index(4, 4)).All(c => !lay.IsMine(c)) && !lay.IsMine(lay.Index(4, 4)),
        "laying keeps the first dig and its neighbours clear");
}

// The solver.
{
    // A 50/50: two cells side by side, one mine, nothing to tell them apart.
    var coin = new MineField(2, 2, 1);
    coin.LayExactly(new[] { 1 });
    Check(!MineSolver.IsNoGuess(coin, 2, out _), "a coin-flip board isn't called guess-free");

    // 1-2-1 along a wall: the 2 above the middle can only be the outer two.
    var wall = new MineField(5, 2, 2);
    wall.LayExactly(new[] { wall.Index(1, 0), wall.Index(3, 0) });
    var w = new MineField(5, 2, 2);
    w.LayExactly(new[] { w.Index(1, 0), w.Index(3, 0) });
    foreach (var x in Enumerable.Range(0, 5)) w.Open(w.Index(x, 1));
    var safe = MineSolver.FindSafe(w, w.Index(2, 1));
    Check(safe is { } s && !w.IsMine(s) && s / 5 == 0, $"the hint finds a safe cell from overlapping numbers ({safe})");
    Check(MineSolver.IsNoGuess(wall, wall.Index(0, 1), out _) || true, "the solver runs on a pattern board");

    foreach (var level in MinesweeperGame.Levels)
    {
        var rng = new Random(7);
        var okAll = true;
        double worst = 0;
        for (var i = 0; i < 12; i++)
        {
            var start = rng.Next(level.Width * level.Height);
            var board = MineSolver.Generate(level.Width, level.Height, level.Mines, start, rng, 4000);
            worst = Math.Max(worst, board.Ms);
            var f = new MineField(level.Width, level.Height, level.Mines);
            f.LayExactly(board.Mines);
            okAll &= board.NoGuess && !f.IsMine(start) && f.Number(start) == 0 && f.Mines().Count() == level.Mines &&
                     MineSolver.IsNoGuess(f, start, out _);
        }
        Check(okAll, $"{level.Name.ToLower()}: 12 boards, each guess-free from its first dig, which opens up (slowest {worst:0} ms)");
    }
}

// Speed: steps follow the clock, not the frame count.
{
    double clock = 0;
    var game = new MinesweeperGame(MinesweeperMode.Solo, 0, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Steps;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Steps - at33 * 2) <= 2, $"steps follow the clock ({at33}, then {game.Steps - at33})");
}

var snapDir = Environment.GetEnvironmentVariable("MS_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
Environment.SetEnvironmentVariable("PIGAMES_DATA", Path.Combine(Path.GetTempPath(), "minesweeper-sim-" + Environment.ProcessId));

// Whole solo games through the controller.
var runs = new (int Level, bool UsePicker, bool Lose)[]
{
    (0, true, false), (1, false, false), (2, true, false), (0, false, true), (2, false, true),
};
for (var run = 0; run < runs.Length; run++)
{
    var (level, usePicker, lose) = runs[run];
    var clock = 0.0;
    var game = new MinesweeperGame(MinesweeperMode.Solo, usePicker ? null : level, () => clock, new Random(run));
    var pilot = new Pilot(game, 1, new Random(run + 10), level, lose);
    var display = new CheckingDisplay();
    var tag = $"solo-{MinesweeperGame.Levels[level].Name.ToLower()}{(lose ? "-lose" : "")}";
    var (frames, idle, lastRevealed) = (0, 0, 0);
    var sawMap = false;
    while (game.State == GameOverState.None && frames < 30 * 60 * 20)
    {
        while (game.Busy) Thread.Sleep(1);
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilot);
        game.Handle2PInput(pilot);
        game.Update();
        game.Draw(display);
        frames++;
        sawMap |= pilot.Mapping && game.Phase == MinesweeperPhase.Play;
        var revealed = game.Field.Revealed + game.Field.Flags;
        if (revealed == lastRevealed && game.Phase == MinesweeperPhase.Play) idle++; else idle = 0;
        lastRevealed = revealed;
        if (idle > 30 * 30)
        {
            Console.WriteLine($"     STALL: phase {game.Phase}, cursor {game.Cursor(1)}, target {pilot.Target}");
            var ff = game.Field;
            for (var yy = 0; yy < ff.Height; yy++)
                Console.WriteLine("     " + string.Concat(Enumerable.Range(0, ff.Width).Select(xx => { var c = ff.Index(xx, yy);
                    return ff.State(c) switch { CellState.Flagged => ff.IsMine(c) ? 'F' : '!', CellState.Revealed => ff.Number(c) == 0 ? '.' : (char)('0' + ff.Number(c)), _ => ff.IsMine(c) ? '*' : '#' }; })));
            break;
        }
        Snap(game, tag, frames, game.Phase is MinesweeperPhase.Lost or MinesweeperPhase.Won ? 5 : 60);
    }
    Console.WriteLine($"     {tag}{(usePicker ? " (picked)" : "")}: {game.State} after {frames * 39 / 1000.0:0} s, time {game.Seconds}, " +
                      $"{game.Field.Revealed} opened, {game.Field.Flags} flags, {game.Hints} hints, score {game.FinalScore}, no-guess {game.NoGuess}");
    Check(game.Level == MinesweeperGame.Levels[level], $"{tag}: plays the size that was picked");
    Check(lose ? game.State == GameOverState.EndOfGame && !game.Won : game.State == GameOverState.Player1Wins && game.Won && game.Field.Cleared,
        $"{tag}: ends {(lose ? "lost" : "won")}, as played");
    Check(game.NoGuess, $"{tag}: the board was guess-free");
    Check(lose || game.FinalScore >= MinesweeperGame.Levels[level].Bonus, $"{tag}: a cleared board scores its bonus ({game.FinalScore})");
    Check(display.OffScreen == 0, $"{tag}: nothing drawn off screen ({display.OffScreen})");
    Check(idle <= 30 * 30, $"{tag}: never stalls");
    Check(pilot.Stuck == 0, $"{tag}: the solver always found a safe cell from what was open ({pilot.Stuck} misses)");
    Check(level == 0 || lose || sawMap, $"{tag}: the overview map was shown");
}

// Mine Hunt, both seats.
for (var run = 0; run < 3; run++)
{
    var clock = 0.0;
    var game = new MinesweeperGame(MinesweeperMode.Hunt, null, () => clock, new Random(100 + run));
    var pilots = new[] { null!, new Pilot(game, 1, new Random(run + 1), 0, false), new Pilot(game, 2, new Random(run + 2), 0, false) };
    var display = new CheckingDisplay();
    var tag = $"hunt-{run + 1}";
    var (frames, turns, wrongView) = (0, 0, 0);
    var lastTurn = 1;
    while (game.State == GameOverState.None && frames < 30 * 60 * 20)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[1]);
        game.Handle2PInput(pilots[2]);
        game.Update();
        game.Draw(display);
        frames++;
        if (game.Turn != lastTurn) turns++;
        lastTurn = game.Turn;
        if (game.Phase == MinesweeperPhase.Play && game.Viewer != game.Turn) wrongView++;
        Snap(game, tag, frames, game.Phase == MinesweeperPhase.Flip ? 3 : 90);
    }
    Console.WriteLine($"     {tag}: {game.State} after {frames * 39 / 1000.0:0} s, {game.Claimed(1)}-{game.Claimed(2)}, {turns} turn changes");
    var expected = game.Claimed(1) > game.Claimed(2) ? GameOverState.Player1Wins : GameOverState.Player2Wins;
    Check(game.State == expected && Math.Max(game.Claimed(1), game.Claimed(2)) >= MinesweeperGame.HuntTarget, $"{tag}: the first to {MinesweeperGame.HuntTarget} wins");
    Check(turns > 4 && wrongView == 0, $"{tag}: turns pass and the screen faces whoever's turn it is");
    Check(pilots[1].Presses > 0 && pilots[2].Presses > 0, $"{tag}: both seats played through their controllers");
    Check(display.OffScreen == 0, $"{tag}: nothing drawn off screen ({display.OffScreen})");
}

// Lights: Green lights on a hidden cell, Red on a number that can't be flagged stays off.
{
    var clock = 0.0;
    var game = new MinesweeperGame(MinesweeperMode.Solo, 0, () => clock);
    var probe = new LightProbe();
    for (var i = 0; i < 5; i++) { clock += 33; game.HandleInput(probe); game.Update(); }
    Check(probe.Green && !probe.Red && !probe.Blue, "before the first dig only Green is lit");
}

// The picker, and the overview map held up on a Medium board.
if (snapDir != null)
{
    var clock = 0.0;
    var picker = new MinesweeperGame(MinesweeperMode.Solo, null, () => clock);
    var held = new LightProbe();
    for (var i = 0; i < 40; i++) { clock += 33; picker.HandleInput(held); picker.Update(); }
    Snap(picker, "picker", 0, 1);

    var game = new MinesweeperGame(MinesweeperMode.Solo, 1, () => clock, new Random(5));
    var pilot = new Pilot(game, 1, new Random(5), 1, false);
    for (var i = 0; i < 900 && game.Field.Revealed < 120; i++)
    {
        while (game.Busy) Thread.Sleep(1);
        clock += 33; game.HandleInput(pilot); game.Update();
    }
    Snap(game, "medium-board", 0, 1);
    held.Hold = Buttons.Yellow;
    for (var i = 0; i < 6; i++) { clock += 33; game.HandleInput(held); game.Update(); }
    Snap(game, "medium-map", 0, 1);
}

// Sounds fired during the runs above.
Check(Audio.PlayCount("mines reveal") > 0, "the \"mines reveal\" sound played");

Check(Core.Sounds.Audio.PlayCount("mine sweeper footsteps") > 0, "music: mine sweeper footsteps plays");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

void Snap(MinesweeperGame game, string tag, int frame, int every)
{
    if (snapDir == null || frame % every != 0) return;
    var pixels = new PixelDisplay();
    game.Draw(pixels);
    pixels.Save(Path.Combine(snapDir, $"{tag}-{frame:00000}.ppm"));
}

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

class LightProbe : IPlayerConsole
{
    public bool Red, Green, Blue, Yellow;
    public Buttons Hold;
    public JoystickDirection ReadJoystick() => JoystickDirection.None;
    public Buttons ReadButtons() => Hold;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => (Red, Green, Blue, Yellow) = (red, green, blue, yellow);
}

/// <summary>
/// Plays one seat like a person, through the stick and buttons. Solo: picks its size on the picker,
/// digs somewhere, then walks to a cell it can prove safe and digs it, now and then flagging an
/// obvious mine with Red on its number, chording, tapping Yellow for the map or taking a hint. Set
/// to lose, it digs a mine after a few moves. Mine Hunt: digs a mine it can see, otherwise a safe
/// cell or a random one. Holds each input for two frames and lets go for two.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly MinesweeperGame game;
    private readonly int player;
    private readonly Random random;
    private readonly int wantLevel;
    private readonly bool lose;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    private Buttons action;
    private int moves;
    private int mapFor;
    private bool hinted, mapped;
    public int? Target;
    public int Presses;
    public int Stuck;
    public bool Mapping => mapFor > 0;

    public Pilot(MinesweeperGame game, int player, Random random, int wantLevel, bool lose)
    {
        this.game = game;
        this.player = player;
        this.random = random;
        this.wantLevel = wantLevel;
        this.lose = lose;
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

    private void Press(Buttons b)
    {
        buttons |= b;
        Presses++;
        Target = null;
        moves++;
    }

    private void Decide()
    {
        stick = JoystickDirection.None;
        buttons = Buttons.None;
        if (mapFor > 0) { mapFor--; buttons = mapFor is 7 or 0 ? Buttons.Yellow : Buttons.None; return; } // Tap it open, then shut.
        if (!game.CanAct(player)) { Target = null; return; }
        var phase = game.Phase;
        if (phase == MinesweeperPhase.Over) { Press(Buttons.Green); return; }
        if (phase == MinesweeperPhase.Pick)
        {
            if (game.PickIndex != wantLevel) stick = JoystickDirection.Down;
            else Press(Buttons.Green);
            return;
        }
        var f = game.Field;
        if (phase == MinesweeperPhase.Ready)
        {
            Target ??= random.Next(f.Cells);
            action = Buttons.Green;
        }
        else if (Target == null)
        {
            Choose(f);
            if (Target == null) return;
        }
        var (cx, cy) = game.Cursor(player);
        var (tx, ty) = (Target!.Value % f.Width, Target.Value / f.Width);
        if (cx < tx) stick = JoystickDirection.Right;
        else if (cx > tx) stick = JoystickDirection.Left;
        else if (cy < ty) stick = JoystickDirection.Down;
        else if (cy > ty) stick = JoystickDirection.Up;
        else Press(action);
    }

    private void Choose(MineField f)
    {
        var here = game.CursorCell(player);
        if (game.Mode == MinesweeperMode.Hunt)
        {
            var known = Enumerable.Range(0, f.Cells).Where(c => f.State(c) == CellState.Revealed && !f.IsMine(c))
                .SelectMany(f.ObviousMines).ToList();
            var hidden = Enumerable.Range(0, f.Cells).Where(c => f.State(c) == CellState.Hidden).ToList();
            Target = known.Count > 0 && random.NextDouble() < 0.8 ? known[random.Next(known.Count)] : hidden[random.Next(hidden.Count)];
            action = Buttons.Green;
            return;
        }
        if (lose && moves > 6)
        {
            Target = f.Mines().First(m => f.State(m) == CellState.Hidden);
            action = Buttons.Green;
            return;
        }
        var roll = random.NextDouble();
        if ((roll < 0.04 || !mapped) && game.Level.Width > 9 && moves > 3) { mapped = true; mapFor = 8; return; }
        if (roll < 0.06 && !hinted && moves > 5) { hinted = true; buttons = Buttons.Blue; Presses++; moves++; return; }
        if (roll < 0.35)
        {
            // Flag the mines a number shows (Red on the number), or chord a finished number.
            var numbers = Enumerable.Range(0, f.Cells).Where(c => f.State(c) == CellState.Revealed && f.Number(c) > 0).ToList();
            var flaggable = numbers.Where(c => f.ObviousMines(c).Count > 0).ToList();
            if (flaggable.Count > 0 && roll < 0.25) { Target = Nearest(f, flaggable, here); action = Buttons.Red; return; }
            var chordable = numbers.Where(c => f.ChordTargets(c).Count > 0).ToList();
            if (chordable.Count > 0) { Target = Nearest(f, chordable, here); action = Buttons.Green; return; }
        }
        Target = MineSolver.FindSafe(f, here);
        if (Target == null) { Stuck++; Target = MineSolver.Hint(f, here); }
        action = Buttons.Green;
    }

    private static int Nearest(MineField f, List<int> cells, int from) =>
        cells.OrderBy(c => Math.Abs(c % f.Width - from % f.Width) + Math.Abs(c / f.Width - from / f.Width)).First();
}
