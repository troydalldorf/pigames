// DOTNET_ROLL_FORWARD=Major dotnet run --project tests/MastermindSim
// Plays every mode headless with a fake clock: the rules, the solver, each mode start to finish,
// and every frame drawn checked against the panel's edges. MM_SNAP=<folder> saves frames as images.
using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using Mastermind;

Environment.SetEnvironmentVariable("PIGAMES_DATA", Path.Combine(Path.GetTempPath(), "mastermind-sim-" + Guid.NewGuid()));
var snapDir = Environment.GetEnvironmentVariable("MM_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var failures = 0;

void Check(bool ok, string message)
{
    Console.WriteLine((ok ? "  ok   " : "  FAIL ") + message);
    if (!ok) failures++;
}

// ---------- Rules ----------
Console.WriteLine("Rules");
Check(MmRules.Score(new[] { 0, 1, 0, 0 }, new[] { 0, 0, 1, 1 }) == new Clue(1, 2), "duplicates count once: 1 exact, 2 near");
Check(MmRules.Score(new[] { 2, 2, 2, 2 }, new[] { 2, 1, 1, 1 }) == new Clue(1, 0), "a colour the code has once scores once");
Check(MmRules.Score(new[] { 3, 4, 5, 0 }, new[] { 0, 3, 4, 5 }) == new Clue(0, 4), "all right colours, all wrong slots");
var marks = new int[4];
MmRules.Spot(new[] { 1, 1, 2, 1 }, new[] { 2, 1, 0, 0 }, marks);
Check(marks.SequenceEqual(new[] { 0, 2, 1, 0 }), "spot marks: exact first, then near left to right, once per copy");
var space = new Possibilities(Variant.Standard);
Check(space.Count == 1296, "4 pegs of 6 colours make 1296 codes");
var secret = new[] { 3, 1, 4, 1 };
space.Apply(new[] { 0, 0, 1, 1 }, MmRules.Score(new[] { 0, 0, 1, 1 }, secret), ReadOnlySpan<int>.Empty);
Check(space.Contains(secret) && space.Count < 1296, $"a guess narrows the codes and keeps the answer ({space.Count} left)");
{
    // The packed bit-twiddling filter must agree with marking every code the slow way.
    var agree = true;
    var r = new Random(42);
    foreach (var v in new[] { new Variant(4, 6, 10, ClueStyle.Classic), new Variant(5, 7, 10, ClueStyle.Classic), new Variant(4, 5, 8, ClueStyle.Spot) })
    {
        for (var trial = 0; trial < 6; trial++)
        {
            var s = MmRules.RandomCode(v, r);
            var fast = new Possibilities(v);
            var all = Enumerable.Range(0, v.Space).Select(i => fast.Code(i)).ToList();
            for (var g = 0; g < 3; g++)
            {
                var guess = MmRules.RandomCode(v, r);
                var clue = MmRules.Score(guess, s);
                var spot = new int[v.Pegs];
                MmRules.Spot(guess, s, spot);
                fast.Apply(guess, clue, spot);
                all = all.Where(c =>
                {
                    if (v.Clues == ClueStyle.Classic) return MmRules.Score(guess, c) == clue;
                    var m = new int[v.Pegs];
                    MmRules.Spot(guess, c, m);
                    return m.SequenceEqual(spot);
                }).ToList();
                agree &= fast.Count == all.Count && fast.Contains(s) && all.All(c => fast.Contains(c));
            }
        }
    }
    Check(agree, "the fast filter keeps exactly the codes a brute-force check keeps");
}
var big = new Variant(6, 8, 11, ClueStyle.Classic);
var watch = Stopwatch.StartNew();
var bigSpace = new Possibilities(big);
var bigSecret = new[] { 7, 6, 5, 4, 3, 2 };
bigSpace.Apply(new[] { 0, 1, 2, 3, 4, 5 }, MmRules.Score(new[] { 0, 1, 2, 3, 4, 5 }, bigSecret), ReadOnlySpan<int>.Empty);
Check(bigSpace.Contains(bigSecret), $"6 pegs of 8 colours: first filter in {watch.ElapsedMilliseconds} ms cold, {bigSpace.Count} left");
watch.Restart();
var warm = new Possibilities(big);
var built = watch.Elapsed.TotalMilliseconds;
warm.Apply(new[] { 0, 1, 2, 3, 4, 5 }, MmRules.Score(new[] { 0, 1, 2, 3, 4, 5 }, bigSecret), ReadOnlySpan<int>.Empty);
Console.WriteLine($"         warm: build {built:F1} ms, filter {watch.Elapsed.TotalMilliseconds - built:F1} ms (the Pi 4 is roughly 5-8x slower)");

// ---------- Classic ----------
Console.WriteLine("Classic");
{
    var sim = new Sim(1, secret: new[] { 0, 1, 2, 3 });
    Check(sim.Game.Phase == MastermindPhase.Pick && sim.P1.Green, "opens on the picker with Green lit");
    sim.Snap("pick-solo");
    sim.Nudge(1, JoystickDirection.Down);
    sim.Nudge(1, JoystickDirection.Up);
    sim.Press(1, Buttons.Green);
    Check(sim.Game.Mode == MastermindMode.Classic && sim.Game.Phase == MastermindPhase.Intro, "Green starts Classic");
    sim.Tick(10);
    sim.Snap("intro-classic");
    sim.Tick(40);
    Check(sim.Game.Phase == MastermindPhase.Play, "the intro hands over to play");
    sim.Snap("welcome-classic");
    Check(!sim.P1.Green, "Green is dark with an empty draft");
    sim.Press(1, Buttons.Green);
    Check(sim.Board(1).Rows.Count == 0, "an unfinished draft isn't sent");
    sim.SetDraft(1, new[] { 0, 0, 1, 1 });
    Check(sim.P1.Green && sim.P1.Red, "a full draft lights Green; a filled slot lights Red");
    sim.Press(1, Buttons.Red);
    Check(!sim.P1.Green && sim.Board(1).Draft[sim.Board(1).Cursor] == null, "Red clears the peg under the cursor");
    sim.SetDraft(1, new[] { 0, 0, 1, 1 });
    sim.Press(1, Buttons.Green);
    Check(sim.Board(1).Rows.Count == 1 && sim.Board(1).Last!.Clue == new Clue(1, 1), "sending marks the guess (1 exact, 1 near)");
    sim.Press(1, Buttons.Green);
    Check(sim.Board(1).Rows.Count == 1, "no second send while the clues are still landing");
    sim.Tick(4);
    sim.Snap("pegs-flying");
    sim.Tick(20);
    sim.Snap("clues-landed");
    Check(sim.P1.Blue && sim.Game.Charges == 1, "Blue is lit with one intel charge");
    sim.Press(1, Buttons.Blue);
    Check(sim.Board(1).Intel && sim.Game.Charges == 0 && !sim.P1.Blue, "Blue spends the charge and turns the heat map on");
    sim.Tick(30);
    sim.SetDraft(1, new[] { 5, 5, 5, 5 });
    sim.Tick(2);
    Check(!sim.Board(1).DraftLive, "a draft the clues rule out reads DEAD");
    sim.Snap("intel-dead");
    sim.Solve(1);
    sim.Snap("cracked");
    Check(sim.Game.Phase == MastermindPhase.Reveal && sim.Game.Score > 0, $"cracking it scores ({sim.Game.Score})");
    sim.Tick(100);
    sim.Snap("over-solo");
    sim.RunToEnd();
    Check(sim.Game.State == GameOverState.EndOfGame && sim.Game.FinalScore > 0, "then the game ends with the score for the table");
    Check(sim.Game.HighScoreKey == "mastermind-classic", "Classic has its own high-score table");
}
{
    var sim = new Sim(1, MastermindMode.Classic, secret: new[] { 0, 1, 2, 3 });
    sim.Tick(50);
    sim.SetDraft(1, new[] { 5, 5, 5, 5 });
    for (var i = 0; i < 10; i++)
    {
        sim.Press(1, Buttons.Green);
        sim.Tick(25);
        if (i == 9) sim.Snap("last-row");
    }
    Check(sim.Game.Phase == MastermindPhase.Reveal, "ten wrong rows lock you out");
    sim.Tick(20);
    sim.Snap("locked");
    sim.RunToEnd();
    Check(sim.Game.State == GameOverState.EndOfGame && sim.Game.FinalScore == 0, "a lockout scores nothing");
}

// ---------- Ladder ----------
Console.WriteLine("Ladder");
{
    var sim = new Sim(1, MastermindMode.Ladder, seed: 7);
    var floorsSeen = 0;
    var slowest = 0L;
    while (sim.Game.State == GameOverState.None && sim.Game.Phase != MastermindPhase.Over && sim.Ticks < 200000)
    {
        sim.Tick(1);
        if (sim.Game.Phase != MastermindPhase.Play) continue;
        if (sim.Game.Floor + 1 > floorsSeen)
        {
            floorsSeen = sim.Game.Floor + 1;
            sim.Tick(1);
            sim.Snap($"ladder-floor{floorsSeen}-welcome");
        }
        var t = Stopwatch.StartNew();
        sim.Solve(1, snapTag: sim.Game.Floor is 0 or 7 ? $"ladder-floor{floorsSeen}" : null);
        slowest = Math.Max(slowest, t.ElapsedMilliseconds);
        if (sim.Game.Floor == 7 && sim.Game.Phase == MastermindPhase.Reveal) sim.Snap("ladder-top");
    }
    Check(floorsSeen == 8, $"the autopilot climbs all 8 floors (reached {floorsSeen})");
    sim.Tick(60);
    sim.Snap("ladder-champion");
    sim.RunToEnd();
    Check(sim.Game.State == GameOverState.EndOfGame && sim.Game.Score > 3000, $"clearing the ladder scores big ({sim.Game.Score})");
}

// ---------- Fuse ----------
Console.WriteLine("Fuse");
{
    var sim = new Sim(1, MastermindMode.Fuse, seed: 3);
    sim.Tick(60);
    var before = sim.Game.FuseSteps;
    sim.Solve(1);
    sim.Snap("fuse-crack");
    Check(sim.Game.Cracks == 1, "a crack counts");
    sim.Tick(30);
    Check(sim.Game.FuseSteps > before, "a crack puts time back on the fuse");
    sim.Snap("fuse-regrow");
    sim.Tick(60);
    // Now stall until the fuse burns out.
    var guard = 0;
    while (sim.Game.Phase != MastermindPhase.Over && guard++ < 10000) sim.Tick(1);
    sim.Tick(5);
    sim.Snap("fuse-timeup");
    Check(sim.Game.Phase == MastermindPhase.Over, "the fuse running out ends the run");
    sim.RunToEnd();
    Check(sim.Game.State == GameOverState.EndOfGame && sim.Game.FinalScore > 0, $"and the codes cracked score ({sim.Game.Score})");
}

// ---------- Race ----------
Console.WriteLine("Race");
{
    var sim = new Sim(2, seed: 11);
    sim.Snap("pick-duo");
    sim.Press(2, Buttons.Green);
    Check(sim.Game.Mode == MastermindMode.Race, "either player can start; Race is first");
    sim.Tick(5);
    sim.Snap("race-intro");
    sim.Tick(40);
    sim.Snap("race-welcome");
    sim.SetDraft(2, new[] { 0, 1, 2, 3 });
    Check(sim.Board(2).Draft.SequenceEqual(new int?[] { 0, 1, 2, 3 }), "player 2's stick is turned round to match their view");
    sim.Press(2, Buttons.Green);
    sim.Tick(30);
    sim.SetDraft(1, new[] { 4, 4, 5, 5 });
    sim.Press(1, Buttons.Green);
    sim.Tick(30);
    sim.Snap("race-midgame");
    sim.Solve(1);
    Check(sim.Game.Phase == MastermindPhase.Reveal && sim.Game.Wins(1) == 1, "first to crack takes the round");
    sim.Tick(30);
    sim.Snap("race-round");
    sim.Tick(80);
    Check(sim.Game.Phase == MastermindPhase.Intro && sim.Game.Round == 2, "the next round starts on a new code");
    sim.Tick(45);
    // Both crack it on the same step: a drawn round.
    var code = sim.Board(1).Secret;
    sim.SetDraft(1, code);
    sim.SetDraft(2, code);
    sim.P1.Buttons = sim.P2.Buttons = Buttons.Green;
    sim.Tick(1);
    sim.P1.Buttons = sim.P2.Buttons = Buttons.None;
    sim.Tick(40);
    Check(sim.Game.Wins(1) == 1 && sim.Game.Wins(2) == 0 && sim.Game.Phase == MastermindPhase.Reveal, "cracking it on the same step draws the round");
    sim.Tick(150);
    sim.Solve(2);
    sim.Tick(110);
    sim.Tick(45);
    sim.Solve(2);
    sim.Tick(110);
    Check(sim.Game.Phase == MastermindPhase.Over, "first to two rounds wins the match");
    sim.Tick(30);
    sim.Snap("race-over");
    sim.RunToEnd();
    Check(sim.Game.State == GameOverState.Player2Wins, $"player 2 won 2-1 ({sim.Game.State})");
    Check(sim.Game.FinalScore == 0, "two-player games don't go on the high-score table");
}
{
    // A board that runs out sits out while the other plays on.
    var sim = new Sim(2, MastermindMode.Race, secret: new[] { 0, 1, 2, 3 });
    sim.Tick(45);
    sim.SetDraft(1, new[] { 5, 5, 5, 5 });
    for (var i = 0; i < 10; i++)
    {
        sim.Press(1, Buttons.Green);
        sim.Tick(25);
    }
    Check(sim.Board(1).Full && sim.Game.Phase == MastermindPhase.Play, "player 1 out, player 2 still playing");
    sim.Snap("race-out");
    sim.Solve(2);
    Check(sim.Game.Wins(2) == 1, "player 2 still takes the round");
}

// ---------- Duel ----------
Console.WriteLine("Duel");
{
    var sim = new Sim(2, seed: 5);
    sim.Nudge(1, JoystickDirection.Down);
    sim.Press(1, Buttons.Green);
    Check(sim.Game.Mode == MastermindMode.Duel && sim.Game.Phase == MastermindPhase.Set, "Duel opens on setting codes");
    sim.SetDraft(1, new[] { 5, 4, 3, 2 });
    sim.Tick(20);
    sim.Snap("duel-set-hidden");
    sim.P1.Buttons = Buttons.Blue;
    sim.Tick(2);
    sim.Snap("duel-set-peek");
    sim.P1.Buttons = Buttons.None;
    sim.Tick(2);
    sim.Press(1, Buttons.Green);
    Check(sim.Board(1).Locked && sim.Game.Phase == MastermindPhase.Set, "player 1 locks in and waits");
    sim.Press(2, Buttons.Red);
    var p2Code = sim.Board(2).Draft.Select(p => p!.Value).ToArray();
    sim.Press(2, Buttons.Green);
    Check(sim.Game.Phase == MastermindPhase.Intro, "both locked: the race begins");
    Check(sim.Board(1).Secret.SequenceEqual(p2Code) && sim.Board(2).Secret.SequenceEqual(new[] { 5, 4, 3, 2 }),
        "each player cracks the code the other set");
    sim.Tick(45);
    sim.Solve(1);
    sim.Tick(110);
    Check(sim.Game.Phase == MastermindPhase.Set && sim.Game.Wins(1) == 1, "round two goes back to setting codes");
}

Console.WriteLine($"\nFrames drawn: {Sim.FramesDrawn}, off-panel draws: {Sim.OffPanel}");
Check(Sim.OffPanel == 0, "nothing drawn off the panel");
// ---------- Sound ----------
Check(Audio.PlayCount("place") > 0 && Audio.PlayCount("level up") > 0 && Audio.PlayCount("tick") > 0,
    $"guesses place, clue pins tick, cracked codes level up ({Audio.PlayCount("place")} guesses, {Audio.PlayCount("level up")} cracks)");

Console.WriteLine(failures == 0 ? "\nAll Mastermind checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

sealed class Sim
{
    public static int FramesDrawn;
    public static int OffPanel;

    private double now;
    private readonly string? snapDir = Environment.GetEnvironmentVariable("MM_SNAP");
    private readonly Random solverRandom;

    public Sim(int players, MastermindMode? mode = null, int seed = 1, int[]? secret = null)
    {
        solverRandom = new Random(seed);
        Game = new MastermindGame(players, mode, () => now, new Random(seed), secret);
        // The runner waits for every button to be let go before a game starts; so does this.
        Tick(1);
    }

    public MastermindGame Game { get; }
    public Pad P1 { get; } = new();
    public Pad P2 { get; } = new();
    public int Ticks { get; private set; }
    internal Breaker Board(int p) => Game.Board(p);

    public void Tick(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            now += 1000.0 / MastermindGame.StepsPerSecond;
            Ticks++;
            Game.HandleInput(P1);
            Game.Handle2PInput(P2);
            Game.Update();
            var panel = new Panel();
            Game.Draw(panel);
            FramesDrawn++;
            OffPanel += panel.OffPanel;
        }
    }

    private Pad PadOf(int p) => p == 1 ? P1 : P2;

    public void Press(int p, Buttons button)
    {
        PadOf(p).Buttons = button;
        Tick(2);
        PadOf(p).Buttons = Buttons.None;
        Tick(2);
    }

    /// <summary>Pushes the stick as the player sees it; player 2's is turned round by the game.</summary>
    public void Nudge(int p, JoystickDirection dir)
    {
        if (p == 2)
        {
            dir = dir switch
            {
                JoystickDirection.Left => JoystickDirection.Right,
                JoystickDirection.Right => JoystickDirection.Left,
                JoystickDirection.Up => JoystickDirection.Down,
                JoystickDirection.Down => JoystickDirection.Up,
                _ => dir,
            };
        }
        PadOf(p).Stick = dir;
        Tick(2);
        PadOf(p).Stick = JoystickDirection.None;
        Tick(2);
    }

    public void SetDraft(int p, int[] code)
    {
        var b = Board(p);
        var guard = 0;
        for (var i = 0; i < code.Length; i++)
        {
            while (b.Cursor != i && guard++ < 200) Nudge(p, JoystickDirection.Right);
            while (b.Draft[i] != code[i] && guard++ < 200) Nudge(p, JoystickDirection.Up);
            if (guard++ > 200) throw new Exception($"P{p} can't set its draft in {Game.Phase}");
        }
    }

    /// <summary>Guesses a random code the clues still allow until it's cracked or out of rows.</summary>
    public void Solve(int p, string? snapTag = null)
    {
        var b = Board(p);
        while (Game.Phase == MastermindPhase.Play && !b.Done)
        {
            while (b.Busy(Game.Steps)) Tick(1);
            var guess = b.Space.Code(solverRandom.Next(b.Space.Count));
            SetDraft(p, guess);
            Press(p, Buttons.Green);
            if (snapTag != null && b.Rows.Count == 3)
            {
                Tick(30);
                Snap(snapTag + "-board");
            }
        }
        while (Game.Phase == MastermindPhase.Play) Tick(1);
    }

    public void RunToEnd()
    {
        var guard = 0;
        while (Game.State == GameOverState.None && guard++ < 2000) Tick(1);
    }

    public void Snap(string tag)
    {
        if (snapDir == null) return;
        var panel = new Panel();
        Game.Draw(panel);
        panel.Save(Path.Combine(snapDir, tag + ".ppm"));
    }
}

sealed class Pad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public bool Red, Green, Blue;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => (Red, Green, Blue) = (red, green, blue);
}

// Counts every draw that lands off the 64x64 panel.
sealed class Panel : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int OffPanel;
    public int Width => 64;
    public int Height => 64;
    public void SetPixel(int x, int y, Color color)
    {
        if (x is < 0 or > 63 || y is < 0 or > 63)
        {
            OffPanel++;
            if (Environment.GetEnvironmentVariable("MM_TRACE") != null && OffPanel < 3)
                Console.WriteLine($"off at {x},{y}\n" + new StackTrace(1, false).ToString().Split('\n').Take(5).Aggregate((a, b) => a + "\n" + b));
            return;
        }
        pixels[x, y] = color;
    }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        SetPixel(x0, y0, color);
        for (var i = 1; i <= steps; i++) SetPixel(x0 + (x1 - x0) * i / steps, y0 + (y1 - y0) * i / steps, color);
    }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var row = 0; row < height; row++)
        for (var col = 0; col < width; col++)
        {
            var edge = row == 0 || row == height - 1 || col == 0 || col == width - 1;
            if (edge || fillColor.HasValue) SetPixel(x + col, y + row, edge ? color : fillColor!.Value);
        }
    }
    public void Clear() => Array.Clear(pixels);
    public void Update(int? frameIntervalMs) { }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();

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
