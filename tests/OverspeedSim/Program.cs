// Headless checks for Overspeed, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/OverspeedSim
// Checks the rules and the card art, drives one seat through its controller (move, slam, fumble,
// dump, lights), checks steps follow the clock, then plays many bot-vs-bot matches for balance and
// pacing, a Gauntlet and RUSH runs. Fails loudly if anything throws, draws off the screen or stalls.
// OVERSPEED_SNAP=<folder> saves frames as PPM images.
using System.Drawing;
using Core;
using Core.Cards;
using Core.Display;
using Overspeed;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}
var snapDir = Environment.GetEnvironmentVariable("OVERSPEED_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);

// ---------- Rules ----------
Check(OverspeedGame.Adjacent(1, 2) && OverspeedGame.Adjacent(1, 13) && OverspeedGame.Adjacent(13, 12) && OverspeedGame.Adjacent(7, 6),
    "one rank up or down fits, and ace wraps to king");
Check(!OverspeedGame.Adjacent(5, 5) && !OverspeedGame.Adjacent(3, 5) && !OverspeedGame.Adjacent(1, 12), "same rank, two apart and Q-A don't fit");
Check(OverspeedGame.GearOf(0) == 1 && OverspeedGame.GearOf(14) == 2 && OverspeedGame.GearOf(30) == 3 && OverspeedGame.GearOf(48) == 4 && OverspeedGame.GearOf(90) == 4,
    "gears at 14, 30 and 48 cards played");

// ---------- Card art: inside 9x13, and the same turned round ----------
{
    var bad = 0;
    var asym = 0;
    var cards = PlayingCard.Deck().Select(SpeedCard.Of).Append(SpeedCard.Junk)
        .Concat(new[] { ChaosKind.Bomb, ChaosKind.Freeze, ChaosKind.Wild, ChaosKind.Flip }.Select(SpeedCard.Of)).ToList();
    foreach (var c in cards)
    {
        var px = new PixelDisplay();
        SpeedArt.Draw(px, 10, 10, c);
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
            if (!px[x, y].IsEmpty && (x < 10 || x > 18 || y < 10 || y > 22)) bad++;
        if (c.IsPlain)
            for (var y = 0; y < 13; y++)
            for (var x = 0; x < 9; x++)
                if (px[10 + x, 10 + y] != px[18 - x, 22 - y]) asym++;
    }
    Check(bad == 0, $"all 57 cards draw inside 9x13 ({bad} stray pixels)");
    Check(asym == 0, $"every playing card reads the same from either end of the box ({asym} pixels differ)");
}

// ---------- Clock ----------
{
    var ms = 0.0;
    var g = new OverspeedGame(OverspeedMode.Versus, () => ms, new Random(1));
    g.Update();
    var start = g.Steps;
    for (var i = 0; i < 120; i++) { ms += 1000 / 120.0; g.Update(); }
    Check(Math.Abs(g.Steps - start - 60) <= 1, $"one second of clock is 60 steps, at 120 frames a second ({g.Steps - start})");
    for (var i = 0; i < 30; i++) { ms += 1000 / 30.0; g.Update(); }
    Check(Math.Abs(g.Steps - start - 120) <= 1, $"and at 30 frames a second ({g.Steps - start})");
}

// ---------- One seat through its controller ----------
{
    var ms = 0.0;
    var g = new OverspeedGame(OverspeedMode.Versus, () => ms, new Random(7));
    var p1 = new ScriptPad();
    var p2 = new ScriptPad();
    void Frame() { ms += 1000 / 60.0; g.HandleInput(p1); g.Handle2PInput(p2); g.Update(); }
    void Tap(Buttons b) { p1.Buttons = b; Frame(); p1.Buttons = Buttons.None; Frame(); }
    void Push(JoystickDirection d) { p1.Stick = d; Frame(); p1.Stick = JoystickDirection.None; Frame(); }
    Frame();
    // A held Green from the menu, and presses during the intro, do nothing.
    p1.Buttons = Buttons.Green; Frame(); p1.Buttons = Buttons.Red; Frame(); p1.Buttons = Buttons.None;
    while (g.Phase == OverspeedPhase.Intro) Frame();
    var s = g.SeatOf(1);
    Check(g.Plays == 0 && s.Cursor == 2, "nothing is played during the intro");
    Push(JoystickDirection.Left);
    Check(s.Cursor == 1, "stick left moves the cursor");
    Push(JoystickDirection.Right); Push(JoystickDirection.Right);
    Check(s.Cursor == 3, "stick right moves it back");
    p1.Stick = JoystickDirection.Left;
    for (var i = 0; i < 40; i++) Frame();
    p1.Stick = JoystickDirection.None; Frame();
    Check(s.Cursor == 0, "holding the stick repeats, stopping at the end of the hand");

    // Make sure there's a fitting card and an unfitting one: stack the hand.
    var top = g.Piles[0].Top.Rank;
    var other = g.Piles.Skip(1).Select(p => p.Top.Rank).ToList();
    int up = top % 13 + 1;
    s.Hand[0] = new SpeedCard(up, Suit.Hearts);
    var bad = Enumerable.Range(1, 13).First(r => !OverspeedGame.Adjacent(r, top) && other.All(o => !OverspeedGame.Adjacent(r, o)));
    s.Hand[1] = new SpeedCard(bad, Suit.Clubs);
    Frame();
    Check(p1.LastLights.Red && p1.LastLights.Green && !p1.LastLights.Blue, "Red and Green light when the chosen card fits");
    var stock = s.Stock.Count;
    Tap(Buttons.Red);
    Check(g.Plays == 1 && g.Piles.Any(p => p.Top.Rank == up && p.Top.Suit == Suit.Hearts) && s.Hand[0] == null, "Red slams the card onto the pile it fits");
    for (var i = 0; i < 12; i++) Frame();
    Check(s.Hand[0] != null && s.Stock.Count == stock - 1, "the empty slot refills from the stock");
    Push(JoystickDirection.Right);
    s.Hand[1] = new SpeedCard(bad, Suit.Clubs);
    foreach (var p in g.Piles) p.Top = p.Shown = new SpeedCard(top, Suit.Spades);
    Frame();
    Check(!p1.LastLights.Red, "no light when the chosen card fits nowhere");
    Tap(Buttons.Red);
    Check(g.Plays == 1 && s.Fumbles == 1 && s.Hand[1] != null, "a card that fits nowhere fumbles and stays in the hand");
    Tap(Buttons.Blue);
    Check(s.Hand[1] != null && s.Stock.Count == stock - 1, "buttons do nothing during the fumble lock");
    for (var i = 0; i < 30; i++) Frame();
    Tap(Buttons.Blue);
    Check(s.Hand[1] == null && s.Stock[^1] == new SpeedCard(bad, Suit.Clubs), "Blue dumps the card to the bottom of the stock");
    for (var i = 0; i < 25; i++) Frame();
    s.Hand[1] = SpeedCard.Junk;
    Frame();
    Check(p1.LastLights.Blue && !p1.LastLights.Red, "Blue lights on junk");
    var left = s.CardsLeft;
    Tap(Buttons.Blue);
    Check(s.CardsLeft == left - 1 && s.Hand[1] == null, "Blue destroys junk");
}

// ---------- Matches between bots ----------
var display = new CheckingDisplay();
var throws = 0;

(OverspeedGame Game, int Steps) Play(OverspeedMode mode, int seed, Dictionary<int, Rival>? bots, int rival = 0, Action<OverspeedGame>? watch = null, int maxSteps = 60 * 60 * 40)
{
    var ms = 0.0;
    var g = new OverspeedGame(mode, () => ms, new Random(seed), rival, bots);
    var pad = new ScriptPad();
    var n = 0;
    try
    {
        while (g.State == GameOverState.None && n < maxSteps)
        {
            ms += 1000 / 60.0;
            g.HandleInput(pad);
            g.Handle2PInput(pad);
            g.Update();
            n++;
            if (n % 5 == 0) g.Draw(display);
            watch?.Invoke(g);
        }
    }
    catch (Exception e)
    {
        throws++;
        Console.WriteLine($"  throw in {mode} seed {seed}: {e}");
    }
    return (g, n);
}

{
    var even = new Dictionary<int, Rival> { [1] = Rivals.Even, [2] = Rivals.Even };
    var lapSecs = new List<double>();
    var lapWins = new int[3];
    int laps = 0, overspeedLaps = 0, maxSpitRun = 0, stalls = 0, unfinished = 0, junk = 0, plays = 0, fumbles = 0;
    var chaosSeen = new HashSet<ChaosKind>();
    for (var seed = 0; seed < 200; seed++)
    {
        var lapStart = -1;
        var reached4 = false;
        var spitRun = 0;
        var lastSpits = 0;
        var lastPlays = 0;
        var lastPhase = OverspeedPhase.Intro;
        var (g, steps) = Play(OverspeedMode.Versus, seed, even, watch: g =>
        {
            if (g.Phase == OverspeedPhase.Play && lastPhase != OverspeedPhase.Play) { lapStart = g.Steps; reached4 = false; spitRun = 0; }
            if (g.Phase == OverspeedPhase.Play && g.Gear == 4) reached4 = true;
            if (g.Spits != lastSpits) { spitRun = g.Plays == lastPlays ? spitRun + 1 : 1; maxSpitRun = Math.Max(maxSpitRun, spitRun); lastSpits = g.Spits; lastPlays = g.Plays; }
            if (g.Phase == OverspeedPhase.LapOver && lastPhase == OverspeedPhase.Play)
            {
                laps++;
                lapWins[g.LapWinner]++;
                lapSecs.Add((g.Steps - lapStart) / 60.0);
                if (reached4) overspeedLaps++;
            }
            lastPhase = g.Phase;
        });
        if (g.State == GameOverState.None) unfinished++;
        else if (!(g.State == GameOverState.Player1Wins ? g.SeatOf(1).Laps == 2 : g.State == GameOverState.Player2Wins && g.SeatOf(2).Laps == 2)) stalls++;
        chaosSeen.UnionWith(g.ChaosPlayed.Keys);
        junk += g.SeatOf(1).JunkSent + g.SeatOf(2).JunkSent;
        plays += g.SeatOf(1).Plays + g.SeatOf(2).Plays;
        fumbles += g.SeatOf(1).Fumbles + g.SeatOf(2).Fumbles;
        if (snapDir != null && seed == 0) { }
    }
    lapSecs.Sort();
    var med = lapSecs[lapSecs.Count / 2];
    Console.WriteLine($"  200 even matches: {laps} laps, seat wins {lapWins[1]}-{lapWins[2]}, lap median {med:0.0}s (10%: {lapSecs[lapSecs.Count / 10]:0.0}s, 90%: {lapSecs[lapSecs.Count * 9 / 10]:0.0}s), " +
                      $"Overspeed in {100.0 * overspeedLaps / laps:0}% of laps, {junk / 200.0:0.0} junk and {plays / 200.0:0} plays a match, {fumbles} fumbles, longest spit run {maxSpitRun}");
    Check(throws == 0 && unfinished == 0 && stalls == 0, $"200 bot matches all finish, best of three ({throws} throws, {unfinished} unfinished, {stalls} wrong endings)");
    var share = lapWins[1] / (double)laps;
    Check(share is > 0.43 and < 0.57, $"even bots split the laps fairly between the seats ({100 * share:0}% to player 1)");
    Check(med is > 20 and < 90, $"a lap takes a sensible time ({med:0.0}s median)");
    Check(overspeedLaps >= laps * 0.8, $"Overspeed is reached in at least 80% of laps ({100.0 * overspeedLaps / laps:0}%)");
    Check(maxSpitRun <= 6, $"never more than 6 spits in a row without a play ({maxSpitRun})");
    Check(junk > 0 && chaosSeen.Count == 4, $"chains send junk and all four chaos cards get played ({string.Join(",", chaosSeen)})");
    Check(display.OffScreen == 0, $"nothing drawn off the screen ({display.OffScreen})");
}

// A small edge in reaction time should show: skill matters.
{
    var wins = 0;
    var quick = new Dictionary<int, Rival> { [1] = Rivals.Even with { ReactSteps = 30 }, [2] = Rivals.Even };
    for (var seed = 0; seed < 60; seed++)
        if (Play(OverspeedMode.Versus, 1000 + seed, quick).Game.State == GameOverState.Player1Wins) wins++;
    Check(wins >= 38, $"a bot 0.1 s quicker wins most matches ({wins}/60)");
}

// ---------- Gauntlet ----------
{
    var reached = new int[Rivals.All.Count + 1];
    var scores = new List<int>();
    foreach (var react in new[] { 48, 34, 24 })
    {
        var furthest = new List<int>();
        for (var seed = 0; seed < 20; seed++)
        {
            var (g, _) = Play(OverspeedMode.Gauntlet, 2000 + seed, new Dictionary<int, Rival> { [1] = Rivals.Even with { ReactSteps = react } }, maxSteps: 60 * 60 * 60);
            var beatAll = g.State == GameOverState.Player1Wins;
            furthest.Add(beatAll ? 6 : g.RivalIndex);
            if (react == 34) scores.Add(g.FinalScore);
            Check2(g.State != GameOverState.None, g);
        }
        Console.WriteLine($"  gauntlet, player reacting in {react / 60.0:0.00}s: rivals beaten {string.Join(" ", furthest.OrderBy(x => x))}");
        if (react == 48) Check(furthest.Count(f => f >= 1) >= 12, "a slowish player usually beats Tumble");
        if (react == 48) Check(furthest.Count(f => f >= 2) >= 10, "a slowish player usually gets past two rivals");
        if (react == 34) Check(furthest.Count(f => f >= 4) >= 10, "a quick player usually gets past four");
        if (react == 24) Check(furthest.Count(f => f == 6) <= 16, "even a very quick player doesn't always beat Redline");
    }
    Check(scores.All(s => s > 0), $"the gauntlet scores ({string.Join(" ", scores.OrderBy(x => x))})");
    void Check2(bool done, OverspeedGame g) { if (!done) Check(false, $"gauntlet run finishes (rival {g.RivalIndex}, phase {g.Phase})"); }
}

// ---------- RUSH ----------
{
    var secs = new List<double>();
    var scores = new List<int>();
    var cleared = 0;
    for (var seed = 0; seed < 30; seed++)
    {
        var (g, steps) = Play(OverspeedMode.Rush, 3000 + seed, new Dictionary<int, Rival> { [1] = Rivals.Even });
        Check2(g);
        if (g.SeatOf(1).CardsLeft == 0) { cleared++; secs.Add((OverspeedGame.RushSteps - g.RushStepsLeft) / 60.0); }
        scores.Add(g.FinalScore);
    }
    secs.Sort();
    Console.WriteLine($"  RUSH: {cleared}/30 cleared, median {(secs.Count > 0 ? secs[secs.Count / 2] : 0):0}s; scores {scores.Min()}-{scores.Max()}");
    Check(cleared >= 15, "an even bot usually clears RUSH inside 3 minutes");
    Check(scores.All(s => s > 0), "RUSH scores");
    void Check2(OverspeedGame g) { if (g.State != GameOverState.EndOfGame) Check(false, $"RUSH ends as end-of-game ({g.State})"); }
}
Check(throws == 0 && display.OffScreen == 0, $"no throws and nothing off the screen in any mode ({throws}, {display.OffScreen})");

// ---------- Snapshots ----------
if (snapDir != null)
{
    var shots = new (OverspeedMode Mode, int Seed, string Name, Func<OverspeedGame, bool> When)[]
    {
        (OverspeedMode.Versus, 5, "1-intro", g => g.Phase == OverspeedPhase.Intro && g.PhaseSteps == 60),
        (OverspeedMode.Versus, 5, "2-gear1", g => g.InPlay && g.Plays == 6),
        (OverspeedMode.Versus, 5, "3-gear3", g => g.InPlay && g.Plays == 34),
        (OverspeedMode.Versus, 5, "4-overspeed", g => g.InPlay && g.Gear == 4 && g.PhaseSteps % 7 == 0 && g.Plays >= 52),
        (OverspeedMode.Versus, 6, "5-frozen", g => g.InPlay && g.Steps < g.SeatOf(2).FrozenUntil - 60),
        (OverspeedMode.Versus, 5, "6-lap", g => g.Phase == OverspeedPhase.LapOver && g.PhaseSteps == 20),
        (OverspeedMode.Gauntlet, 5, "7-gauntlet", g => g.Phase == OverspeedPhase.Intro && g.PhaseSteps == 20),
        (OverspeedMode.Rush, 5, "8-rush", g => g.InPlay && g.Plays == 20),
    };
    foreach (var (mode, seed, name, when) in shots)
    {
        var ms = 0.0;
        var bots = new Dictionary<int, Rival> { [1] = Rivals.Even };
        if (mode == OverspeedMode.Versus) bots[2] = Rivals.Even;
        var g = new OverspeedGame(mode, () => ms, new Random(seed), 0, bots);
        var pad = new ScriptPad();
        for (var n = 0; n < 60 * 60 * 10 && g.State == GameOverState.None; n++)
        {
            ms += 1000 / 60.0;
            g.HandleInput(pad);
            g.Handle2PInput(pad);
            g.Update();
            if (!when(g)) continue;
            var px = new PixelDisplay();
            g.Draw(px);
            px.Save(Path.Combine(snapDir, name + ".ppm"));
            break;
        }
    }
    Console.WriteLine($"  snapshots in {snapDir}");
}

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class ScriptPad : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public (bool Red, bool Green, bool Blue, bool Yellow) LastLights;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => LastLights = (red, green, blue, yellow);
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
    public Color this[int x, int y] => pixels[x, y];
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Clear(pixels);
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var a = 0; a < 32; a++)
            SetPixel(x + (int)MathF.Round(radius * MathF.Cos(a * MathF.PI / 16)), y + (int)MathF.Round(radius * MathF.Sin(a * MathF.PI / 16)), color);
    }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            SetPixel(x0, y0, color);
            if (x0 == x1 && y0 == y1) break;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }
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
