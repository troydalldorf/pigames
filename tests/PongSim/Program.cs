// Headless checks for Pulse Pong and Rallyquake, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/PongSim [games]
// Plays whole games through the controllers with computer players at about the box's frame rate,
// failing loudly if anything throws, draws off the screen, stalls or never ends.
// RALLYQUAKE_SNAP=<dir> saves Rallyquake frames as PPM images; PONGSIM_WHERE=1 says where any off-screen pixel was drawn.
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using Pong;
using Rallyquake;
using Rallyquake.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 6;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- Pulse Pong ----------
Console.WriteLine("Pulse Pong");
{
    double clock = 0;
    var game = new PongPlayableGame(() => clock);
    for (var i = 0; i < 30; i++) { clock += 47.5; game.Update(); }
    var at47 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 95; game.Update(); }
    Check(Math.Abs(game.Ticks - at47 * 2) <= 2, $"ticks follow the clock ({at47}, then {game.Ticks - at47})");

    // At the 21 frames a second it measured on the box, the old per-frame speeds were these.
    var same = Enumerable.Range(0, 11).All(r => Math.Abs(PongPlayableGame.SpeedAfter(r, false) * 42 - Math.Min(2.9f, 1.7f + 0.12f * r) * 21) < 0.01f);
    Check(same, "speeds up to the 10th return match the old per-frame speeds at 21 frames a second");
    Check(PongPlayableGame.SpeedAfter(25, false) > PongPlayableGame.SpeedAfter(10, false) + 0.25f, "the ball keeps speeding up after the 10th return");
}
foreach (var predicting in new[] { false, true })
{
    var ended = 0; var longest = 0; var off = 0; var bottomWins = 0; var topWins = 0; var narrowest = 99;
    for (var seed = 0; seed < games; seed++)
    {
        double clock = 0;
        var game = new PongPlayableGame(() => clock, new Random(seed));
        var pads = new[] { new PongPad(game, 0, predicting), new PongPad(game, 1, predicting) };
        var display = new CheckingDisplay();
        var frames = 0;
        while (game.State == GameOverState.None && frames < 21 * 60 * 20)
        {
            clock += 47.5;
            game.HandleInput(pads[0]);
            game.Handle2PInput(pads[1]);
            game.Update();
            game.Draw(display);
            frames++;
            longest = Math.Max(longest, game.Rally);
            narrowest = Math.Min(narrowest, game.PaddleWidth);
        }
        if (game.State != GameOverState.None) ended++;
        if (game.State == GameOverState.Player1Wins) bottomWins++;
        if (game.State == GameOverState.Player2Wins) topWins++;
        off += display.OffScreen;
    }
    var who = predicting ? "flawless predicting players aiming off-centre" : "players chasing the ball";
    Console.WriteLine($"     {who}: {ended}/{games} games ended within 20 min, longest rally {longest}, paddles down to {narrowest}, wins {bottomWins}-{topWins}");
    Check(ended == games, $"{who}: every game ends");
    Check(off == 0, $"{who}: nothing drawn off screen ({off})");
    if (!predicting) Check(bottomWins > 0 && topWins > 0, "both ends win: the top player's stick works the right way round");
}

// ---------- Rallyquake ----------
Console.WriteLine("\nRallyquake");
{
    double clock = 0;
    var game = new RallyquakeGame(RallyquakeMode.Versus, () => clock);
    for (var i = 0; i < 30; i++) { clock += 50; game.Update(); }
    var at50 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 100; game.Update(); }
    Check(Math.Abs(game.Ticks - at50 * 2) <= 2, $"ticks follow the clock ({at50}, then {game.Ticks - at50})");
    Check(Court.SpeedAt(8) <= Court.SpeedAt(9) && Court.SpeedAt(20) == 1.5f, "heat speeds rise and cap at 1.5 px/tick");
}

var snapDir = Environment.GetEnvironmentVariable("RALLYQUAKE_SNAP");
var totals = new Dictionary<string, int>();
var seatWins = new int[2];
var soloWins = new int[2];
foreach (var mode in new[] { RallyquakeMode.Versus, RallyquakeMode.Solo })
for (var seed = 0; seed < games; seed++)
{
    double clock = 0;
    var game = new RallyquakeGame(mode, () => clock, new Random(seed));
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100)), new Pilot(game, 1, new Random(seed + 200)) };
    var display = new CheckingDisplay();
    var frames = 0;
    var mostBalls = 0;
    var stalled = 0;
    var stillTicks = 0;
    while (game.State == GameOverState.None && frames < 20 * 60 * 15)
    {
        clock += 45 + frames % 4 * 5;   // About 20 frames a second, a little uneven, like the box.
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        game.Draw(display);
        frames++;
        mostBalls = Math.Max(mostBalls, game.Balls.Count);
        // A ball creeping along the court for over 10 s, with nothing pushing it, has stalled.
        stillTicks = game.Balls.Any(b => Math.Abs(b.Vy) < 0.1f) && !game.Quaking && game.Event == CourtEvent.None ? stillTicks + 1 : 0;
        if (stillTicks > 200) stalled++;
        if (snapDir != null && frames % 200 == 0 && frames <= 2400 && seed == 0)
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{mode}-{frames:00000}.ppm"));
        }
    }
    foreach (var (k, v) in game.Counts) totals[k] = totals.GetValueOrDefault(k) + v;
    var minutes = frames * 50 / 1000.0 / 60;
    var name = $"{mode} game {seed}";
    Console.WriteLine($"     {name}: {game.State} {game.Score(0)}-{game.Score(1)} after {minutes:0.0} min, up to {mostBalls} balls");
    var expected = mode == RallyquakeMode.Solo ? game.State == GameOverState.EndOfGame
        : game.State is GameOverState.Player1Wins or GameOverState.Player2Wins;
    Check(expected && Math.Max(game.Score(0), game.Score(1)) == RallyquakeGame.WinningScore, $"{name}: the match ends with a winner on 7");
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
    Check(stalled == 0, $"{name}: no ball stalls");
    if (mode == RallyquakeMode.Versus && game.Winner >= 0) seatWins[game.Winner]++;
    if (mode == RallyquakeMode.Solo && game.Winner >= 0) soloWins[game.Winner]++;
}
Console.WriteLine("     happened: " + string.Join(", ", totals.OrderBy(t => t.Key).Select(t => $"{t.Key} {t.Value}")));
Check(seatWins[0] > 0 && seatWins[1] > 0, $"both seats win versus games ({seatWins[0]}-{seatWins[1]}): the top player's stick works the right way round");
Check(soloWins[0] > 0 && soloWins[1] > 0, $"the computer opponent can be beaten and can win ({soloWins[0]}-{soloWins[1]})");
foreach (var what in new[] { "smash", "dash", "quake", "ghost", "nova", "BlackHole", "Bumpers", "Wind", "Shrink", "Multiball" })
    Check(totals.GetValueOrDefault(what) > 0, $"{what} happens in play ({totals.GetValueOrDefault(what)})");

Check(Audio.PlayCount("paddle") > 0 && Audio.PlayCount("score") > 0 && Audio.PlayCount("wall") > 0, $"Pong and Rallyquake make sounds: paddle {Audio.PlayCount("paddle")}, wall {Audio.PlayCount("wall")}, score {Audio.PlayCount("score")}");
Check(Audio.PlayCount("pulse pong pulse") > 0 && Audio.PlayCount("bumper") > 0, $"pulse returns ({Audio.PlayCount("pulse pong pulse")}) and bumpers ({Audio.PlayCount("bumper")}) ring");

Check(Core.Sounds.Audio.PlayCount("pulse pong rally") > 0, "music: pulse pong rally plays");
Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

/// <summary>
/// Moves a Pulse Pong paddle toward the ball: either chasing where it is now, or flawlessly
/// predicting where it will cross. The top player's stick is mirrored, as theirs is on the box.
/// </summary>
class PongPad : IPlayerConsole
{
    private readonly PongPlayableGame game;
    private readonly int id;
    private readonly bool predicting;
    private readonly Random random = new(7);
    private float aim;
    private int rallySeen = -1;

    public PongPad(PongPlayableGame game, int id, bool predicting)
    {
        this.game = game;
        this.id = id;
        this.predicting = predicting;
    }

    public JoystickDirection ReadJoystick()
    {
        var x = (id == 0 ? game.BottomX : game.TopX) + game.PaddleWidth / 2f;
        var target = game.BallX + 1;
        var coming = id == 0 ? game.BallVy > 0 : game.BallVy < 0;
        // A person aims off-centre to angle the ball away; a perfect centre hit only sends it straight back.
        if (game.Rally != rallySeen)
        {
            rallySeen = game.Rally;
            aim = (random.NextSingle() * 2 - 1) * (game.PaddleWidth / 2f - 1);
        }
        if (predicting && coming)
        {
            var face = id == 0 ? 57 : 5;
            var t = (face - game.BallY) / game.BallVy;
            const float w = 62;
            var px = game.BallX + game.BallVx * t;
            px = ((px % (2 * w)) + 2 * w) % (2 * w);
            target = (px > w ? 2 * w - px : px) + 1 + aim;
        }
        else if (predicting) target = 32;
        var move = target > x + 1 ? 1 : target < x - 1 ? -1 : 0;
        if (id == 1) move = -move;
        return move > 0 ? JoystickDirection.Right : move < 0 ? JoystickDirection.Left : JoystickDirection.None;
    }

    public Buttons ReadButtons() => Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

/// <summary>
/// Plays one Rallyquake seat through its controller with the computer player's judgement: it
/// decides once a frame, as a person would, and taps each button for one frame.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly RallyquakeGame game;
    private readonly int id;
    private readonly QuakeBot bot;
    private QuakeInput decision;
    private Buttons last;
    private int heatSeen;

    public Pilot(RallyquakeGame game, int id, Random random)
    {
        this.game = game;
        this.id = id;
        bot = new QuakeBot(random, smashChance: 0.15f);
    }

    public JoystickDirection ReadJoystick()
    {
        var heat = game.Balls.Sum(b => b.Heat);
        if (heat != heatSeen) bot.Rethink(game.Balls.Count > 0 ? game.Balls.Max(b => b.Heat) : 0);
        heatSeen = heat;
        decision = bot.Decide(game.PaddleOf(id), game.Balls);
        var move = id == 1 ? -decision.Move : decision.Move;
        return move > 0 ? JoystickDirection.Right : move < 0 ? JoystickDirection.Left : JoystickDirection.None;
    }

    public Buttons ReadButtons()
    {
        var want = Buttons.None;
        if (decision.Smash) want |= Buttons.Green;
        if (decision.Dash) want |= Buttons.Blue;
        if (decision.Quake) want |= Buttons.Red;
        if (decision.Ghost) want |= Buttons.Yellow;
        var press = want & ~last;
        last = press;
        return press;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

class CheckingDisplay : IDisplay
{
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x < 0 || y < 0 || x > 63 || y > 63) { OffScreen++; if (Environment.GetEnvironmentVariable("PONGSIM_WHERE") != null) Console.WriteLine($"off screen at {x},{y}: {Environment.StackTrace.Split('\n').Skip(3).First().Trim()}"); } }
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
    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (var i = 0; i <= steps; i++)
            SetPixel(x0 + (steps == 0 ? 0 : (x1 - x0) * i / steps), y0 + (steps == 0 ? 0 : (y1 - y0) * i / steps), color);
    }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            if (fillColor != null || i == 0 || j == 0 || i == width - 1 || j == height - 1)
                SetPixel(x + i, y + j, fillColor != null && i > 0 && j > 0 && i < width - 1 && j < height - 1 ? fillColor.Value : color);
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
