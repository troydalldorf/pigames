// Headless checks for Dead Man's Dice, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/DeadMansDiceSim
// Checks the rules and the odds, that no character can see another's dice, how the characters fare
// against each other, then plays whole games through the controller. DMD_SNAP=<folder> saves frames.
using System.Drawing;
using Core;
using Core.Display;
using Core.Fonts;
using DeadMansDice;

// Keep the Widow's memory out of the real data folder, and the sounds quiet.
var data = Path.Combine(Path.GetTempPath(), "dmd-sim-" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("PIGAMES_DATA", data);
Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off");

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- Rules ----------
{
    var t = new DiceTable(new Random(1));
    Check(t.InPlay == 20 && Enumerable.Range(0, 4).All(s => t.Dice(s).Count == 5), "four seats, five dice each");
    Check(t.Standing == null && t.IsLegal(1, 2) && !t.IsLegal(1, 1) && !t.IsLegal(0, 3) && !t.IsLegal(21, 3), "an opening bid is 1 to 20 dice of faces 2 to 6");
    t.Place(4, 4);
    Check(!t.IsLegal(4, 4) && !t.IsLegal(4, 3) && t.IsLegal(4, 5) && t.IsLegal(5, 2) && !t.IsLegal(3, 6), "a raise is more dice, or as many of a higher face");
    t.Place(20, 6);
    Check(!t.CanRaise, "twenty sixes can't be raised");
    var threw = false;
    try { t.Place(20, 5); } catch (InvalidOperationException) { threw = true; }
    Check(threw, "an illegal bid is refused");
    Check(DiceTable.Matches(1, 5) && DiceTable.Matches(5, 5) && !DiceTable.Matches(4, 5), "skulls count as every face");

    var wrong = 0;
    for (var seed = 0; seed < 500; seed++)
    {
        var u = new DiceTable(new Random(seed));
        var bidder = u.Turn;
        u.Place(7, 3);
        var caller = u.Turn;
        var real = Enumerable.Range(0, 4).SelectMany(s => u.Dice(s)).Count(d => d is 1 or 3);
        var v = u.Call();
        u.Settle(v);
        if (v.Found != real || v.Holds != real >= 7 || v.Loser != (real >= 7 ? caller : bidder) || u.Left(v.Loser) != 4 || u.InPlay != 19) wrong++;
        u.NewRound(v.Loser);
        if (u.Turn != v.Loser || u.Dice(v.Loser).Count != 4 || u.Standing != null) wrong++;
    }
    Check(wrong == 0, "500 calls: the right dice counted, the right seat loses one and opens next");
}

// ---------- Odds ----------
{
    double[] P(int n) => Enumerable.Repeat(1 / 3.0, n).ToArray();
    Check(Math.Abs(DiceAi.AtLeast(P(2), 1) - 5 / 9.0) < 1e-9 && Math.Abs(DiceAi.AtLeast(P(3), 3) - 1 / 27.0) < 1e-9, "the odds match by hand");
    Check(DiceAi.AtLeast(P(4), 0) == 1 && DiceAi.AtLeast(P(4), 5) == 0, "certain and impossible bids");

    // What the odds display promises is what happens.
    double said = 0, happened = 0;
    for (var seed = 0; seed < 20_000; seed++)
    {
        var t = new DiceTable(new Random(seed));
        said += DiceAi.Chance(t, 0, 7, 4);
        if (Enumerable.Range(0, 4).Sum(s => t.Matching(s, 4)) >= 7) happened++;
    }
    Check(Math.Abs(said - happened) / 20_000 < 0.01, $"shown odds match the dice ({said / 20_000:P1} said, {happened / 20_000:P1} happened)");
}

// ---------- The characters ----------
{
    // Same cup for the Widow, everyone else's dice different: she must choose the same.
    var cups = new Dictionary<string, HashSet<string>>();
    for (var seed = 0; seed < 4000; seed++)
    {
        var t = new DiceTable(new Random(seed));
        while (t.Turn != 3) t.Place(t.Standing == null ? 3 : t.MinCount(5), 5);
        var key = t.History.Count + ":" + string.Concat(t.Dice(3));
        var choice = new DiceAi(new Random(7)).Decide(t, 3, DiceLevel.Hard).ToString();
        (cups.TryGetValue(key, out var set) ? set : cups[key] = new()).Add(choice);
    }
    Check(cups.Values.All(s => s.Count == 1), $"nobody peeks: the same cup and bids always give the same choice ({cups.Count} hands)");

    const int games = 1500;
    (double[] Wins, double[] Bluffs, double TellTrue, double CallsRight, double Rounds) Play(DiceLevel you, DiceLevel them)
    {
        var random = new Random(11);
        var ai = new DiceAi(random);
        double[] wins = new double[4], bids = new double[4], bluffs = new double[4];
        double tells = 0, honest = 0, calls = 0, right = 0;
        for (var g = 0; g < games; g++)
        {
            var t = new DiceTable(random);
            while (t.Alive > 1)
            {
                var seat = t.Turn;
                var c = ai.Decide(t, seat, seat == 0 ? you : them);
                if (!c.Call)
                {
                    t.Place(c.Count, c.Face);
                    bids[seat]++;
                    if (c.Bluffing) bluffs[seat]++;
                    if (c.Tell) { tells++; if (c.Bluffing) honest++; }
                    continue;
                }
                var v = t.Call();
                calls++;
                if (!v.Holds) right++;
                t.Settle(v);
                if (t.Alive > 1) t.NewRound(v.Loser);
            }
            wins[Enumerable.Range(0, 4).Single(s => t.Left(s) > 0)]++;
        }
        return (wins.Select(w => w / games).ToArray(), bluffs.Zip(bids, (a, b) => a / b).ToArray(), honest / tells, right / calls, calls / games);
    }
    string Pct(double[] xs) => string.Join(" ", xs.Select(x => $"{x:P0}"));
    var matchups = new[] { (DiceLevel.Easy, DiceLevel.Easy), (DiceLevel.Hard, DiceLevel.Hard), (DiceLevel.Hard, DiceLevel.Easy), (DiceLevel.Easy, DiceLevel.Hard) }
        .Select(m => Task.Run(() => Play(m.Item1, m.Item2))).ToArray();   // Each has its own random source, so they can run side by side.
    Task.WaitAll(matchups);
    var (easy, hard, strong, weak) = (matchups[0].Result, matchups[1].Result, matchups[2].Result, matchups[3].Result);
    foreach (var (name, r) in new[] { ("all easy", easy), ("all hard", hard), ("hard v 3 easy", strong), ("easy v 3 hard", weak) })
        Console.WriteLine($"     {name}: wins {Pct(r.Wins)}, bluffs {Pct(r.Bluffs)}, a tell is a bluff {r.TellTrue:P0}, calls right {r.CallsRight:P0}, {r.Rounds:0.0} rounds");
    Check(easy.Wins.Concat(hard.Wins).All(w => w is > 0.16 and < 0.35), "no seat runs away with it when all play alike");
    Check(strong.Wins[0] > weak.Wins[0] + 0.08, "Hard is stronger than Easy");
    Check(easy.Bluffs[2] > easy.Bluffs[1] && hard.Bluffs[2] > hard.Bluffs[1], "the Sailor bluffs more than the Accountant");
    Check(easy.TellTrue > hard.TellTrue + 0.1, "tells are more honest on Easy");
}

Check(Lines.Everything.All(l => l.Length <= 16 && TinyFont.Width(l) <= 63), "every line fits the panel");

// ---------- Whole games through the controller ----------
var snapDir = Environment.GetEnvironmentVariable("DMD_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
{
    var minutes = new List<double>();
    var won = 0;
    double brightest = 0;
    var widowBefore = -1;
    for (var run = 0; run < 24; run++)
    {
        var clock = 0.0;
        var game = new DeadMansDiceGame(() => clock, new Random(300 + run));
        if (run == 0) Check(game.LiesKnown == 0, "the Widow starts with no grudge");
        else if (widowBefore >= 0 && game.LiesKnown != widowBefore) Check(false, "the Widow's memory carries over");
        var pilot = new Pilot(game, new Random(run), run % 2 == 1);
        var screen = new PixelDisplay();
        var frames = 0;
        var badLights = 0;
        var seen = new HashSet<string>();
        while (game.State == GameOverState.None && frames < 60_000)
        {
            game.HandleInput(pilot);
            clock += 34;
            game.Update();
            frames++;
            if (frames % 17 == 0 || run == 0 || snapDir != null && run == 1)
            {
                game.Draw(screen);
                brightest = Math.Max(brightest, game.MeanLevel);
            }
            if (pilot.Lit.Yellow || pilot.Lit.Red && game.Phase == DicePhase.Title) badLights++;
            var shot = game.Phase + (game.YourTurn ? "-you" : "") + (game.YourTurn && game.ShowOdds ? "-odds" : "") + (game.Phase is DicePhase.Settled or DicePhase.Ending && game.PhaseTime > 1.4f ? "-late" : "");
            if (snapDir != null && run is 0 or 1 && game.PhaseTime > 0.55f && (!game.YourTurn || game.Table.Standing != null) && seen.Add(shot))
                screen.Save(Path.Combine(snapDir!, $"{run}-{shot}.ppm"));
        }
        widowBefore = game.LiesKnown;
        if (game.Won) won++;
        minutes.Add(frames * 34 / 60000.0);
        var ended = game.State == (game.Won ? GameOverState.Player1Wins : GameOverState.Player2Wins);
        var right = game.Won ? game.Table.Left(0) > 0 && game.Table.Alive == 1 : game.Table.Left(0) == 0;
        if (!ended || !right || screen.OffScreen > 0 || badLights > 0 || pilot.Surprises > 0)
            Check(false, $"game {run + 1}: ended {game.State} in {game.Phase}, {screen.OffScreen} off screen, {badLights} wrong lights, {pilot.Surprises} bids placed wrong");
    }
    Check(minutes.Count == 24, $"24 games play to the end: {won} won, {minutes.Min():0.0} to {minutes.Max():0.0} min, average {minutes.Average():0.0}");
    Check(won is > 0 and < 24, "the player can win and lose");
    Check(brightest < 0.4, $"the panel stays gentle on the power supply (brightest frame averages {brightest:P0})");
}

// ---------- Holding Green to hurry never places a bid ----------
{
    var clock = 0.0;
    var game = new DeadMansDiceGame(() => clock, new Random(5));
    var pad = new Pad();
    void Run(int frames) { for (var i = 0; i < frames; i++) { game.HandleInput(pad); clock += 34; game.Update(); } }
    Run(15);
    pad.Buttons = Buttons.Green;
    Run(2);
    Check(game.Phase == DicePhase.Roll, "Green starts from the title");
    var guard = 0;
    while (!game.YourTurn && guard++ < 3000) Run(1);
    var bids = game.Table.History.Count;
    Run(90);
    Check(game.YourTurn && game.Table.History.Count == bids, "Green held through someone else's turn doesn't bid on yours");
    pad.Buttons = Buttons.None;
    Run(2);
    pad.Buttons = Buttons.Red;
    if (bids == 0) { Run(3); Check(game.YourTurn, "there's nothing to call before the first bid"); }
    pad.Buttons = Buttons.None;
    Run(2);
    pad.Buttons = Buttons.Green;
    Run(2);
    Check(game.Table.History.Count(b => b.Seat == 0) == 1, "a fresh press of Green bids");
}

// ---------- Drawing speed ----------
{
    var clock = 0.0;
    var game = new DeadMansDiceGame(() => clock, new Random(5));
    var pad = new Pad { Buttons = Buttons.None };
    var screen = new PixelDisplay();
    for (var i = 0; i < 100; i++) { pad.Buttons = i == 20 ? Buttons.Green : Buttons.None; game.HandleInput(pad); clock += 34; game.Update(); game.Draw(screen); }
    var watch = System.Diagnostics.Stopwatch.StartNew();
    for (var i = 0; i < 300; i++) game.Draw(screen);
    Console.WriteLine($"     a table frame draws in {watch.Elapsed.TotalMilliseconds / 300:0.00} ms on this machine");
}

try { Directory.Delete(data, true); } catch (DirectoryNotFoundException) { }
Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class Pad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

/// <summary>Plays through the stick and buttons: picks a bid with the same brain the characters use, then dials it in.</summary>
class Pilot : IPlayerConsole
{
    private readonly DeadMansDiceGame game;
    private readonly DiceAi ai;
    private readonly bool hard;
    private int frame, turnsSeen = -1;
    private Choice? want;
    private JoystickDirection stick;
    private Buttons buttons;
    public (bool Red, bool Green, bool Blue, bool Yellow) Lit;
    /// <summary>Times the table got a bid from this seat that wasn't the one dialled in.</summary>
    public int Surprises;
    private Choice? pressed;

    public Pilot(DeadMansDiceGame game, Random random, bool hard) { this.game = game; this.hard = hard; ai = new DiceAi(random); }

    public JoystickDirection ReadJoystick()
    {
        frame++;
        if (frame % 3 == 0) Decide();
        else if (frame % 3 == 2) { stick = JoystickDirection.None; buttons = Buttons.None; }
        return stick;
    }

    public Buttons ReadButtons() => buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Lit = (red, green, blue, yellow);

    private void Decide()
    {
        stick = JoystickDirection.None;
        buttons = Buttons.None;
        if (pressed != null && !game.YourTurn)
        {
            var mine = game.Table.History.LastOrDefault(b => b.Seat == 0);
            if (mine == null || mine.Count != pressed.Count || mine.Face != pressed.Face) Surprises++;
            pressed = null;
        }
        if (game.Phase == DicePhase.Title)
        {
            if (game.Level == DiceLevel.Hard != hard) stick = JoystickDirection.Right;
            else if (game.PhaseTime > 0.8f) buttons = Buttons.Green;
            return;
        }
        if (!game.YourTurn) { want = null; return; }
        var turn = game.Table.Round * 100 + game.Table.History.Count;
        if (turn != turnsSeen)
        {
            turnsSeen = turn;
            want = null;
            if (game.Table.Round % 2 == 0 != game.ShowOdds) { buttons = Buttons.Blue; return; }
        }
        if (game.PhaseTime < 1) return;
        want ??= ai.Decide(game.Table, 0, DiceLevel.Hard);
        if (want.Call) buttons = Buttons.Red;
        else if (game.SelFace != want.Face) stick = JoystickDirection.Right;
        else if (game.SelCount < want.Count) stick = JoystickDirection.Up;
        else if (game.SelCount > want.Count) stick = JoystickDirection.Down;
        else { buttons = Buttons.Green; pressed = want; }
    }
}

class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Clear(pixels);
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color;
        else OffScreen++;
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) => throw new NotSupportedException();
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => throw new NotSupportedException();

    public void Save(string path)
    {
        using var f = File.Create(path);
        f.Write(System.Text.Encoding.ASCII.GetBytes("P6 256 256 255\n"));
        for (var y = 0; y < 256; y++)
        for (var x = 0; x < 256; x++)
        {
            var c = pixels[x / 4, y / 4];
            f.WriteByte(c.R); f.WriteByte(c.G); f.WriteByte(c.B);
        }
    }
}
