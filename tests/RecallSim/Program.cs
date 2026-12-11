// Headless checks for the Recall games (Pairs, Echo, Glimpse), runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/RecallSim
// Plays whole games through fake controllers (player 2's stick turned round, as on the box) with
// bots that remember perfectly, forget everything, or slip on purpose, and checks the rules, the
// scoring, the endings and the button lights. Fails loudly if anything throws, draws off the
// screen or stalls. RECALL_SNAP=<folder> saves frames as images.
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using Recall;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var snapDir = Environment.GetEnvironmentVariable("RECALL_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);

// Runs a game until it ends (or maxFrames), 33 ms a frame. Returns frames played.
int Play(IDuoPlayableGameElement game, Pad p1, Pad p2, int maxFrames, string tag, CheckingDisplay display, Func<bool>? stop = null)
{
    double now = 0;
    var clockField = 0;
    _ = clockField;
    var frames = 0;
    while (game.State == GameOverState.None && frames < maxFrames && (stop == null || !stop()))
    {
        game.HandleInput(p1);
        game.Handle2PInput(p2);
        Clock.Now = now += 33;
        game.Update();
        game.Draw(display);
        frames++;
        if (snapDir != null && frames % 45 == 0)
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{tag}-{frames:00000}.ppm"));
        }
    }
    return frames;
}

// ---------- Pairs ----------

// A bot that walks to a card and presses Green. "Perfect" knows every picture; "forgetful" turns
// random face-down cards, never using what it saw.
Pad PairsBot(PairsGame g, int player, bool perfect, Random r)
{
    int? target = null;
    return new Pad(() =>
    {
        if (!g.CanAct(player)) { target = null; return (JoystickDirection.None, Buttons.None); }
        if (g.MissShowing) return (JoystickDirection.None, r.Next(3) == 0 ? Buttons.Green : Buttons.None);
        var up = Enumerable.Range(0, g.CardCount).FirstOrDefault(i => g.IsUp(i) && !g.IsGone(i), -1);
        if (target == null || !g.Flippable(target.Value))
        {
            var down = Enumerable.Range(0, g.CardCount).Where(g.Flippable).ToList();
            if (down.Count == 0) return (JoystickDirection.None, Buttons.None);
            if (perfect)
            {
                target = up >= 0
                    ? down.First(i => g.PictureAt(i) == g.PictureAt(up))
                    : down.First();
            }
            else target = down[r.Next(down.Count)];
        }
        var move = Nav.Toward(g.Cursor(player), target.Value, g.Cols, player == 2);
        if (move != JoystickDirection.None) return (move, Buttons.None);
        target = null;
        return (JoystickDirection.None, Buttons.Green);
    });
}

{
    // The decks: every picture twice, near pairs from level 2.
    var g = new PairsGame(PairsMode.Solo, () => Clock.Now, new Random(1));
    var counts = Enumerable.Range(0, g.CardCount).GroupBy(g.PictureAt).Select(x => x.Count()).ToList();
    Check(g.CardCount == 16 && counts.All(c => c == 2), "pairs: level 1 deals 16 cards, every picture twice");
}

{
    var display = new CheckingDisplay();
    var g = new PairsGame(PairsMode.Solo, () => Clock.Now, new Random(2));
    var sawNear = false;
    var levels = new HashSet<int>();
    var p1 = PairsBot(g, 1, perfect: true, new Random(3));
    var frames = Play(g, p1, Pad.Idle, 30 * 60 * 10, "pairs-perfect", display, () =>
    {
        levels.Add(g.LevelNumber);
        if (g.CardCount > 0)
        {
            var pics = Enumerable.Range(0, g.CardCount).Select(g.PictureAt).Distinct().ToList();
            if (pics.GroupBy(PairsArt.ShapeOf).Any(x => x.Count() > 1)) sawNear = true;
        }
        return false;
    });
    Check(g.State == GameOverState.EndOfGame && levels.SetEquals(new[] { 1, 2, 3, 4 }), $"pairs solo: a perfect player clears all four boards ({frames / 30}s)");
    Check(g.Misses == 0 && g.Swaps == 0 && g.FinalScore == g.Score && g.Score > 1000, $"pairs solo: no misses means no drift, and a big score ({g.Score})");
    Check(sawNear, "pairs solo: later boards have near pairs (one shape in two colours)");
    Check(display.OffScreen == 0, $"pairs solo: nothing drawn off screen ({display.OffScreen})");
    Check(p1.Lights.Any(l => l.Green), "pairs solo: Green lights when it would turn a card");
}

{
    var display = new CheckingDisplay();
    var g = new PairsGame(PairsMode.Solo, () => Clock.Now, new Random(4));
    var p1 = PairsBot(g, 1, perfect: false, new Random(5));
    var frames = Play(g, p1, Pad.Idle, 30 * 60 * 60, "pairs-random", display);
    Check(g.State == GameOverState.EndOfGame, $"pairs solo: a player who remembers nothing still finishes ({frames / 30}s)");
    Check(g.Swaps > 0, $"pairs solo: misses on the last board make cards drift ({g.Swaps} swaps)");
    Check(display.OffScreen == 0, "pairs solo (random): nothing drawn off screen");
}

{
    // Green turns a miss back at once.
    var g = new PairsGame(PairsMode.Solo, () => Clock.Now, new Random(6));
    var display = new CheckingDisplay();
    var a = 0;
    var b = Enumerable.Range(1, g.CardCount - 1).First(i => g.PictureAt(i) != g.PictureAt(0));
    var script = new Queue<(JoystickDirection, Buttons)>();
    var p1 = new Pad(() =>
    {
        if (!g.CanAct(1)) return (JoystickDirection.None, Buttons.None);
        if (g.MissShowing) return (JoystickDirection.None, Buttons.Green);
        var up = Enumerable.Range(0, g.CardCount).Count(g.IsUp);
        var t = up == 0 ? a : b;
        var m = Nav.Toward(g.Cursor(1), t, g.Cols, false);
        return m != JoystickDirection.None ? (m, Buttons.None) : (JoystickDirection.None, Buttons.Green);
    });
    var shownAt = -1;
    var clearedAt = -1;
    Play(g, p1, Pad.Idle, 30 * 30, "pairs-skip", display, () =>
    {
        if (g.MissShowing && shownAt < 0) shownAt = g.Steps;
        if (shownAt >= 0 && !g.MissShowing && clearedAt < 0) clearedAt = g.Steps;
        return clearedAt >= 0;
    });
    Check(shownAt >= 0 && clearedAt - shownAt < 20 && g.Misses == 1, $"pairs: Green turns a miss back sooner than 0.9 s ({clearedAt - shownAt} steps)");
}

{
    // The computer against a player who remembers nothing: it should win most games.
    var cpuWins = 0;
    var ok = true;
    for (var run = 0; run < 12; run++)
    {
        var display = new CheckingDisplay();
        var g = new PairsGame(PairsMode.VsComputer, () => Clock.Now, new Random(100 + run));
        var p1 = PairsBot(g, 1, perfect: false, new Random(200 + run));
        var p2 = new Pad(() => (JoystickDirection.Down, Buttons.Green));   // Nobody's there: its presses must be ignored.
        Play(g, p1, p2, 30 * 60 * 20, $"pairs-cpu{run}", display);
        var total = g.PairsFound(1) + g.PairsFound(2);
        var expected = g.PairsFound(1) > g.PairsFound(2) ? GameOverState.Player1Wins : g.PairsFound(2) > g.PairsFound(1) ? GameOverState.Player2Wins : GameOverState.Draw;
        ok &= total == 15 && g.State == expected && display.OffScreen == 0 && g.FinalScore == 0;
        if (g.State == GameOverState.Player2Wins) cpuWins++;
    }
    Check(ok, "pairs vs computer: every game finds all 15 pairs and ends with the right winner");
    Check(cpuWins >= 8, $"pairs vs computer: the computer beats a forgetful player most of the time ({cpuWins}/12)");
}

{
    // The computer against a perfect memory: it should lose, but not be shut out.
    var display = new CheckingDisplay();
    var g = new PairsGame(PairsMode.VsComputer, () => Clock.Now, new Random(7));
    Play(g, PairsBot(g, 1, perfect: true, new Random(8)), Pad.Idle, 30 * 60 * 20, "pairs-cpu-perfect", display);
    Check(g.State == GameOverState.Player1Wins, $"pairs vs computer: a perfect player beats it ({g.PairsFound(1)}-{g.PairsFound(2)})");
}

{
    var display = new CheckingDisplay();
    var g = new PairsGame(PairsMode.Versus, () => Clock.Now, new Random(9));
    var p1 = PairsBot(g, 1, perfect: false, new Random(10));
    var p2 = PairsBot(g, 2, perfect: true, new Random(11));
    var turns = new HashSet<int>();
    Play(g, p1, p2, 30 * 60 * 20, "pairs-2p", display, () => { turns.Add(g.Turn); return false; });
    Check(g.State == GameOverState.Player2Wins && g.PairsFound(1) + g.PairsFound(2) == 15, $"pairs 2P: both seats play through their controllers; the better memory wins ({g.PairsFound(1)}-{g.PairsFound(2)})");
    Check(turns.Count == 2 && display.OffScreen == 0, "pairs 2P: the turn passes on a miss, nothing off screen");
}

// ---------- Echo ----------

// Presses the expected button until the chain reaches `upTo`, then presses a wrong one.
Pad EchoBot(EchoGame g, int player, int upTo, Random r, bool forwardOnReverse = false)
{
    return new Pad(() =>
    {
        if (!g.Listening(player)) return (JoystickDirection.None, Buttons.None);
        if (g.Phase == EchoPhase.Ready) return (JoystickDirection.None, Buttons.Green);
        if (g.Phase == EchoPhase.Add) return (JoystickDirection.None, EchoGame.Colors[r.Next(4)]);
        var want = forwardOnReverse && g.Reverse ? g.Sequence[g.Pressed] : g.Expected;
        if (g.Sequence.Count >= upTo) want = EchoGame.Colors.First(c => c != g.Expected);
        return (JoystickDirection.None, want);
    });
}

{
    var display = new CheckingDisplay();
    var g = new EchoGame(EchoMode.Solo, () => Clock.Now, new Random(12));
    var sawReverse = false;
    var showLightsMatch = true;
    var sawSingle = false;
    var p1 = EchoBot(g, 1, 15, new Random(13));
    Play(g, p1, Pad.Idle, 30 * 60 * 10, "echo-solo", display, () =>
    {
        if (g.Reverse && g.Phase == EchoPhase.Input) sawReverse = true;
        if (g.Phase == EchoPhase.Show && p1.Lights.Count > 0)
        {
            var l = p1.Lights[^1].Lit;
            showLightsMatch &= l != (Buttons.Red | Buttons.Yellow | Buttons.Green | Buttons.Blue);
            if (l != Buttons.None && EchoGame.Colors.Contains(l)) sawSingle = true;
        }
        return false;
    });
    Check(g.State == GameOverState.EndOfGame && g.Score == 14 && g.FinalScore == 14, $"echo solo: a perfect run to 15 that slips scores 14 ({g.Score})");
    Check(sawReverse, "echo solo: reverse rounds come round");
    Check(showLightsMatch && sawSingle, "echo solo: while the chain plays, the console lights the step being shown");
    Check(display.OffScreen == 0, "echo solo: nothing drawn off screen");
}

{
    // Pressing a reverse round forwards fails (when the chain isn't a palindrome).
    var failedOnReverse = false;
    for (var seed = 0; seed < 40 && !failedOnReverse; seed++)
    {
        var g = new EchoGame(EchoMode.Solo, () => Clock.Now, new Random(seed));
        Play(g, EchoBot(g, 1, 99, new Random(seed), forwardOnReverse: true), Pad.Idle, 30 * 60 * 3, "echo-rev", new CheckingDisplay());
        if (g.State == GameOverState.EndOfGame && g.Score == 3) failedOnReverse = true;
    }
    Check(failedOnReverse, "echo solo: on a reverse round, pressing the chain forwards is wrong");
}

{
    // Doing nothing runs the clock out.
    var g = new EchoGame(EchoMode.Solo, () => Clock.Now, new Random(14));
    var started = false;
    var p1 = new Pad(() => !started && g.Phase == EchoPhase.Ready ? (JoystickDirection.None, Buttons.Red) : (JoystickDirection.None, Buttons.None));
    var frames = Play(g, p1, Pad.Idle, 30 * 60, "echo-timeout", new CheckingDisplay(), () => { if (g.Phase != EchoPhase.Ready) started = true; return false; });
    Check(g.State == GameOverState.EndOfGame && g.Score == 0 && frames > EchoGame.PressTimeout, $"echo solo: 8 s without a press ends it ({frames / 30.0:0.0}s)");
}

{
    var display = new CheckingDisplay();
    var g = new EchoGame(EchoMode.Chain, () => Clock.Now, new Random(15));
    var r = new Random(16);
    var longest = 0;
    var p1 = EchoBot(g, 1, 9, r);
    var p2 = EchoBot(g, 2, 6, r);
    Play(g, p1, p2, 30 * 60 * 10, "echo-chain", display, () => { longest = Math.Max(longest, g.Sequence.Count); return false; });
    Check(g.State == GameOverState.Player1Wins && g.Wins(1) == 2, $"echo chain: the player who slips later wins the match ({g.Wins(1)}-{g.Wins(2)}, longest chain {longest})");
    Check(p2.Lights.Any(l => l.Lit != Buttons.None && l.Lit != (Buttons.Red | Buttons.Yellow | Buttons.Green | Buttons.Blue)), "echo chain: the waiting player's console lights the other's presses");
    Check(display.OffScreen == 0, "echo chain: nothing drawn off screen");
}

// ---------- Glimpse ----------

// Paints the answer (or, if `wrong`, the first wrong cell it can), one cell at a time.
Pad GlimpseBot(GlimpseGame g, int player, Func<bool> wrong, bool unturned = false, Random? hesitate = null)
{
    return new Pad(() =>
    {
        if (!g.CanAct(player)) return (JoystickDirection.None, Buttons.None);
        if (hesitate != null && hesitate.Next(10) < 3) return (JoystickDirection.None, Buttons.None);
        var answer = unturned ? new Dictionary<int, Buttons>(g.Pattern) : g.Answer();
        var marks = g.Marks(player);
        int cell;
        Buttons paint;
        if (wrong())
        {
            cell = Enumerable.Range(0, g.GridSize * g.GridSize).First(c => !answer.ContainsKey(c) && !marks.ContainsKey(c));
            paint = Buttons.Green;
        }
        else
        {
            var next = answer.First(kv => !marks.TryGetValue(kv.Key, out var m) || m != kv.Value);
            cell = next.Key;
            paint = next.Value;
        }
        var move = Nav.Toward(g.Cursor(player), cell, g.GridSize, player == 2);
        return move != JoystickDirection.None ? (move, Buttons.None) : (JoystickDirection.None, paint);
    });
}

{
    var display = new CheckingDisplay();
    var g = new GlimpseGame(GlimpseMode.Solo, () => Clock.Now, new Random(17));
    var sawTurned = false;
    var sawTwo = false;
    var p1 = GlimpseBot(g, 1, () => g.Level >= 13);
    Play(g, p1, Pad.Idle, 30 * 60 * 15, "glimpse-solo", display, () =>
    {
        if (g.Phase == GlimpsePhase.Recall && g.Turned) sawTurned = true;
        if (g.Phase == GlimpsePhase.Recall && g.TwoColours && g.Pattern.Values.Distinct().Count() == 2) sawTwo = true;
        return false;
    });
    Check(g.State == GameOverState.EndOfGame && g.Level == 13 && g.LivesLeft == 0, $"glimpse solo: a perfect player reaches level 13, then three misses end it (level {g.Level})");
    Check(sawTwo && sawTurned, "glimpse solo: two-colour and turned rounds come up");
    Check(g.FinalScore == g.Score && g.Score == Enumerable.Range(1, 12).Sum(l => Math.Min(3 + l, 20) * l), $"glimpse solo: scores cells x level for each clear ({g.Score})");
    Check(display.OffScreen == 0, "glimpse solo: nothing drawn off screen");
    Check(p1.Lights.Any(l => l.Green && l.Blue) && p1.Lights.Any(l => l.Green && !l.Blue), "glimpse solo: Blue lights only once there are two colours");
}

{
    // On a turned round, painting the pattern as shown is wrong.
    var g = new GlimpseGame(GlimpseMode.Solo, () => Clock.Now, new Random(18));
    var lostAtTurned = false;
    var p1 = GlimpseBot(g, 1, () => false, unturned: true);
    Play(g, p1, Pad.Idle, 30 * 60 * 10, "glimpse-turn", new CheckingDisplay(), () =>
    {
        if (g.Phase == GlimpsePhase.Result && g.Turned && !g.LastPerfect) lostAtTurned = true;
        return lostAtTurned;
    });
    Check(lostAtTurned, "glimpse solo: a turned round wants the pattern turned, not as shown");
}

{
    var display = new CheckingDisplay();
    var g = new GlimpseGame(GlimpseMode.Race, () => Clock.Now, new Random(19));
    var r = new Random(20);
    var sawLock = false;
    var p1 = GlimpseBot(g, 1, () => false, hesitate: new Random(21));
    var p2Wrong = false;
    var p2 = GlimpseBot(g, 2, () => p2Wrong, hesitate: new Random(22));
    Play(g, p1, p2, 30 * 60 * 15, "glimpse-race", display, () =>
    {
        if (g.Phase == GlimpsePhase.Intro) p2Wrong = r.Next(3) == 0;
        if (g.Locked(2)) sawLock = true;
        return false;
    });
    var winner = Math.Max(g.Points(1), g.Points(2));
    Check(winner == GlimpseGame.PointsToWin && g.State == (g.Points(1) > g.Points(2) ? GameOverState.Player1Wins : GameOverState.Player2Wins),
        $"glimpse race: first to {GlimpseGame.PointsToWin} wins ({g.Points(1)}-{g.Points(2)})");
    Check(g.Points(2) > 0, "glimpse race: player 2 scores through a turned-round stick");
    Check(sawLock, "glimpse race: a wrong answer locks that player out of the round");
    Check(display.OffScreen == 0 && g.FinalScore == 0, "glimpse race: nothing drawn off screen, no high score");
}

// ---------- Sound ----------
Check(Enumerable.Range(1, 4).All(n => Audio.PlayCount($"echo tone {n}") > 0), "every Echo pad has its own tone, played as the sequence shows and as it is pressed");
Check(Audio.PlayCount("match") > 0 && Audio.PlayCount("miss") > 0, $"Pairs matches and misses sound ({Audio.PlayCount("match")} matches, {Audio.PlayCount("miss")} misses)");
Check(Audio.PlayCount("echo wrong") > 0, "a slip in Echo sounds");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

static class Clock
{
    public static double Now;
}

static class Nav
{
    // The stick push that moves a cursor one square toward the target; player 2's stick is turned round.
    public static JoystickDirection Toward(int from, int to, int cols, bool flip)
    {
        int fx = from % cols, fy = from / cols, tx = to % cols, ty = to / cols;
        if (fx < tx) return flip ? JoystickDirection.Left : JoystickDirection.Right;
        if (fx > tx) return flip ? JoystickDirection.Right : JoystickDirection.Left;
        if (fy < ty) return flip ? JoystickDirection.Up : JoystickDirection.Down;
        if (fy > ty) return flip ? JoystickDirection.Down : JoystickDirection.Up;
        return JoystickDirection.None;
    }
}

record LightState(bool Red, bool Yellow, bool Green, bool Blue)
{
    public Buttons Lit => (Red ? Buttons.Red : 0) | (Yellow ? Buttons.Yellow : 0) | (Green ? Buttons.Green : 0) | (Blue ? Buttons.Blue : 0);
}

/// <summary>A controller driven by a bot: decides every 4th read, holds for two, lets go for two.</summary>
class Pad : IPlayerConsole
{
    public static Pad Idle => new(() => (JoystickDirection.None, Buttons.None));
    private readonly Func<(JoystickDirection, Buttons)> decide;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    public readonly List<LightState> Lights = new();

    public Pad(Func<(JoystickDirection, Buttons)> decide) => this.decide = decide;

    public JoystickDirection ReadJoystick()
    {
        frame++;
        if (frame % 4 == 0) (stick, buttons) = decide();
        else if (frame % 4 == 2) (stick, buttons) = (JoystickDirection.None, Buttons.None);
        return stick;
    }

    public Buttons ReadButtons() => buttons;

    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Lights.Add(new LightState(red, yellow, green, blue));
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
