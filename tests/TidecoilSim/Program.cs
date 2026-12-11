// Headless checks for Tidecoil, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/TidecoilSim [games]
// Checks the channels, the match and combo rules on a hand-built chain, that a computer bell clears
// every stage, then plays whole games through the controllers, failing loudly if anything throws,
// draws off the screen, runs too bright, or never ends. TIDECOIL_SNAP=<dir> saves frames.
using System.Drawing;
using Core;
using Core.Display;
using Tidecoil;
using Tidecoil.Bits;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 3;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Channels: on the screen, ending on it, and never touching another part of themselves or each other.
{
    var bad = new List<string>();
    var sets = Enumerable.Range(0, Stages.Count).Select(i => (Name: $"stage {i + 1}", Tracks: Stages.Get(i).Tracks)).Append(("duel", Stages.Duel()));
    foreach (var (name, tracks) in sets)
    {
        foreach (var t in tracks)
        {
            var (ex, ey) = t.End;
            if (ex is < 2 or > 62 || ey is < 2 or > 54) bad.Add($"{name}: Maw at {ex:0},{ey:0}");
            if (t.Points.Any(p => p.X is < -7 or > 71 || p.Y is < -7 or > 57)) bad.Add($"{name}: channel runs off");
        }
        var closest = float.MaxValue;
        for (var a = 0; a < tracks.Length; a++)
        for (var b = a; b < tracks.Length; b++)
        {
            var pa = tracks[a].Points;
            var pb = tracks[b].Points;
            for (var i = 0; i < pa.Count; i += 2)
            for (var j = a == b ? i + 24 : 0; j < pb.Count; j += 2)
            {
                if (pa[i].Y < 0 || pb[j].Y < 0) continue;
                var d = MathF.Sqrt((pa[i].X - pb[j].X) * (pa[i].X - pb[j].X) + (pa[i].Y - pb[j].Y) * (pa[i].Y - pb[j].Y));
                if (a == b && d < 5 && Math.Abs(i - j) * Track.Step < 14) continue; // round a tight bend
                closest = Math.Min(closest, d);
            }
        }
        if (closest < 7) bad.Add($"{name}: channels {closest:0.0} px apart");
    }
    Check(bad.Count == 0, $"every channel stays on screen with its Maw in view, 7+ px from the next row{(bad.Count > 0 ? ": " + string.Join("; ", bad) : "")}");
}

// The rules on a hand-built chain: R R G G R along a straight channel, then a G fired into the Gs.
{
    var line = new Track.Builder(-6, 20.5f).Line(70, 20.5f).Build();
    var board = new Board(false, new[] { line }, new[] { 0 }, 4, 0, new Random(1));
    var chain = board.Chains[0];
    chain.Intro = false;
    foreach (var (s, c) in new[] { (20f, 0), (24f, 0), (28f, 1), (32f, 1), (36f, 0) }) chain.Pearls.Add(new Pearl { S = s, Color = c });
    board.Bells[0].X = 22;
    board.Bells[0].Current = 1;
    board.Step(new[] { new BellInput { Fire = true } }, true);
    var none = new[] { new BellInput() };
    for (var i = 0; i < 60; i++) board.Step(none, true);
    Check(chain.Pearls.Count == 0 && board.Score[0] == 90 && board.BestCombo == 2,
        $"three greens burst, the gap's reds pull together and burst at x2 ({chain.Pearls.Count} left, {board.Score[0]} points, best combo x{board.BestCombo})");

    board = new Board(false, new[] { line }, new[] { 0 }, 4, 0, new Random(1));
    chain = board.Chains[0];
    chain.Intro = false;
    foreach (var (s, c) in new[] { (20f, 0), (24f, 1), (28f, 2) }) chain.Pearls.Add(new Pearl { S = s, Color = c });
    board.Bells[0].X = 18;
    board.Bells[0].Current = 3;
    board.Step(new[] { new BellInput { Fire = true } }, true);
    for (var i = 0; i < 30; i++) board.Step(none, true);
    Check(chain.Pearls.Count == 4 && chain.Pearls.Zip(chain.Pearls.Skip(1)).All(p => Math.Abs(p.Second.S - p.First.S - Board.Gap) < 0.01f),
        $"a wrong colour joins the chain and pushes the rest along, evenly spaced ({chain.Pearls.Count} pearls)");
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new TidecoilGame(TidecoilMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

// A computer bell clears every stage, most of the time, straight on the board.
{
    var report = new List<string>();
    var lost = 0;
    var threads = 0;
    const int seeds = 6;
    for (var st = 0; st < Stages.Count; st++)
    {
        var cleared = 0;
        var secs = 0.0;
        for (var seed = 0; seed < seeds; seed++)
        {
            var stage = Stages.Get(st);
            var board = new Board(false, stage.Tracks, stage.Pearls, stage.Colours, stage.Speed, new Random(seed));
            var bot = new Bot(new Random(seed));
            var t = 0;
            for (; t < 60 * 60 * 5 && board.Swallowed < 0 && !board.Cleared; t++)
            {
                var plan = bot.Decide(board, 0);
                var dx = Math.Clamp(plan.TargetX - board.Bells[0].X, -1.1f, 1.1f);
                board.Step(new[] { new BellInput { Dx = dx, Fire = plan.Fire, Swap = plan.Swap } }, true);
            }
            if (board.Cleared) { cleared++; secs += t / 60.0; }
            threads += board.Threads;
        }
        lost += seeds - cleared;
        report.Add($"{st + 1}:{cleared}/{seeds}" + (cleared > 0 ? $"@{secs / cleared:0}s" : ""));
    }
    Console.WriteLine($"     stages cleared by the bot (cleared/tries @ average time): {string.Join(" ", report)}; thread shots {threads}");
    Check(lost <= Stages.Count * seeds / 10, $"the computer bell clears at least 90% of stage runs ({lost} lost of {Stages.Count * seeds})");
    Check(threads > 0, $"thread shots happen ({threads})");
}

// Whole games through the controllers.
var snapDir = Environment.GetEnvironmentVariable("TIDECOIL_SNAP");
var runs = new List<(TidecoilMode Mode, int Seed)>();
for (var i = 0; i < games; i++) runs.Add((TidecoilMode.Solo, i));
// Duels are a coin toss between two equal bots, so balance needs a fair sample: four seeded duels all
// went to player 2 by chance (16 come out 7-9). Twelve keep a lopsided result meaningful.
var duels = Math.Max(12, games + 1);
for (var i = 0; i < duels; i++) runs.Add((TidecoilMode.Duel, 50 + i));
var p1Wins = 0;
var p2Wins = 0;
foreach (var (mode, seed) in runs)
{
    var clock = 0.0;
    var game = new TidecoilGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100)), new Pilot(game, 1, new Random(seed + 200)) };
    var display = new CheckingDisplay();
    var light = new PixelDisplay();
    var frames = 0;
    var level = 0.0;
    var samples = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 60)
    {
        clock += 33 + frames % 4 * 4;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        frames++;
        if (frames % 30 == 0)
        {
            game.Draw(light);
            level += light.Level();
            samples++;
        }
        if (snapDir != null && frames % 150 == 0 && frames <= 4500)
        {
            Directory.CreateDirectory(snapDir);
            light.Save(Path.Combine(snapDir, $"{mode}-{seed}-{frames:00000}.ppm"));
        }
    }
    var name = $"{mode} game {seed}";
    var minutes = frames * 39 / 1000.0 / 60;
    var mean = level / Math.Max(1, samples);
    if (mode == TidecoilMode.Solo)
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, stage {game.StageNumber}, cleared {game.StagesCleared}, score {game.Score}, mean level {mean:0.0}");
        Check(game.State == GameOverState.EndOfGame, $"{name}: the game ends properly ({game.State})");
        Check(game.FinalScore == game.Score && game.FinalScore > 0 && game.StagesCleared > 0, $"{name}: stages are cleared and the score goes to the table ({game.FinalScore})");
    }
    else
    {
        Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min, rounds {game.Wins(0)}-{game.Wins(1)}, mean level {mean:0.0}");
        Check(game.State is GameOverState.Player1Wins or GameOverState.Player2Wins, $"{name}: the match ends with a winner ({game.State})");
        Check(game.FinalScore == 0, $"{name}: nothing goes to the high-score table");
        Check(minutes < 12, $"{name}: a duel doesn't drag on ({minutes:0.0} min)");
        if (game.State == GameOverState.Player1Wins) p1Wins++;
        if (game.State == GameOverState.Player2Wins) p2Wins++;
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
    Check(mean < 30, $"{name}: the panel stays dim on average ({mean:0.0}/255)");
}
Check(Math.Min(p1Wins, p2Wins) >= duels / 4, $"both seats win a fair share of duels ({p1Wins}-{p2Wins} of {duels})");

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
            SetPixel(x + i, y + j, fillColor ?? color);
    }

    /// <summary>The mean of every channel of every pixel, 0..255.</summary>
    public double Level()
    {
        double sum = 0;
        foreach (var c in pixels) sum += (c.R + c.G + c.B) / 3.0;
        return sum / 4096;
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
            f.WriteByte(c.R); f.WriteByte(c.G); f.WriteByte(c.B);
        }
    }
}

/// <summary>
/// Plays one bell through its controller like a decent but fallible person: the computer bell picks
/// a column, and this holds the stick toward it (tapping for the last pixel or two) and presses the
/// buttons. Player 2's controller isn't turned round: they sit across the box, so their right is
/// the screen's left.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly TidecoilGame game;
    private readonly int id;
    private readonly Bot bot;
    private BotPlan plan;
    private bool green, blue, tapped;

    public Pilot(TidecoilGame game, int id, Random random)
    {
        this.game = game;
        this.id = id;
        bot = new Bot(random, blunderRate: 0.08f);
    }

    public JoystickDirection ReadJoystick()
    {
        if (!game.Running || id >= game.Board.Bells.Length)
        {
            plan = default;
            return JoystickDirection.None;
        }
        plan = bot.Decide(game.Board, id);
        var dx = plan.TargetX - game.Board.Bells[id].X;
        var dir = 0;
        if (Math.Abs(dx) > 3) dir = Math.Sign(dx);
        else if (Math.Abs(dx) >= 0.6f)
        {
            tapped = !tapped;
            dir = tapped ? Math.Sign(dx) : 0;
        }
        if (id == 1) dir = -dir;
        return dir < 0 ? JoystickDirection.Left : dir > 0 ? JoystickDirection.Right : JoystickDirection.None;
    }

    public Buttons ReadButtons()
    {
        green = plan.Fire && !green;
        blue = plan.Swap && !blue;
        var buttons = Buttons.None;
        if (green) buttons |= Buttons.Green;
        if (blue) buttons |= Buttons.Blue;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
