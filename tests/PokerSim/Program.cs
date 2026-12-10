// Headless checks for Poker (Hold'em and Video), runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/PokerSim
// Checks the hand evaluator, the Hold'em table's betting rules, the computer's sense of hand
// strength, then plays whole Hold'em matches and Video sessions through the controller with an
// autopilot. Chips must never appear or vanish. POKER_SNAP=<folder> saves frames.
using System.Drawing;
using Core;
using Core.Cards;
using Core.Display;
using Poker;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

List<PlayingCard> C(string cards) => cards.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(PlayingCard.Parse).ToList();
PokerValue V(string cards) => PokerHand.Best(C(cards));

// ---------- Evaluator ----------
{
    Check(V("AS KS QS JS 10S").Category == PokerCategory.RoyalFlush, "royal flush");
    Check(V("9S KS QS JS 10S").Category == PokerCategory.StraightFlush, "straight flush");
    Check(V("AS 2S 3S 4S 5S").Category == PokerCategory.StraightFlush && V("AS 2S 3S 4S 5S").Score < V("2S 3S 4S 5S 6S").Score,
        "the steel wheel is the lowest straight flush");
    Check(V("9S 9H 9D 9C 2S").Category == PokerCategory.Quads, "four of a kind");
    Check(V("9S 9H 9D 2C 2S").Category == PokerCategory.FullHouse, "full house");
    Check(V("2H 7H 9H JH KH").Category == PokerCategory.Flush, "flush");
    Check(V("AS 2H 3D 4C 5S").Category == PokerCategory.Straight, "the wheel is a straight");
    Check(V("10S JH QD KC AS").Score > V("9S 10H JD QC KS").Score, "ace-high straight beats king-high");
    Check(V("AS 2H 3D 4C 5S").Score < V("2S 3H 4D 5C 6S").Score, "the wheel loses to six-high");
    Check(V("QS QH QD 4C 5S").Category == PokerCategory.Trips, "three of a kind");
    Check(V("QS QH 4D 4C 5S").Category == PokerCategory.TwoPair, "two pair");
    Check(V("QS QH 4D 3C 5S").Category == PokerCategory.Pair, "pair");
    Check(V("QS QH 4D 3C 5S").Score > V("JS JH AD KC 5S").Score, "queens beat jacks whatever the kickers");
    Check(V("QS QH AD 3C 5S").Score > V("QD QC KD JC 10S").Score, "an ace kicker beats a king kicker");
    Check(V("QS QH 4D 4C AS").Score > V("QD QC 4H 4S KS").Score, "two pair: the fifth card decides");
    Check(V("AS KD 9C 7H 3S").Score == V("AD KH 9S 7C 3D").Score, "identical ranks tie");
    var seven = V("2S 2H 9H JH KH 4H AC");
    Check(seven.Category == PokerCategory.Flush && seven.Cards.Length == 5, "best of seven finds the flush, five cards");
    var two = V("AS AH KS KH QS QH 2C");
    Check(two.Category == PokerCategory.TwoPair && (two.Score >> 8 & 0xF) == 12, "best of seven: three pairs play the top two, queen kicker");
    Check(V("7S 7H 7D 2C 2S 2H KD").Category == PokerCategory.FullHouse && (V("7S 7H 7D 2C 2S 2H KD").Score >> 16 & 0xF) == 7,
        "two sets make sevens full");
    var rng = new Random(5);
    var aa = PokerHand.Equity(C("AS AH"), new List<PlayingCard>(), 3000, rng);
    var junk = PokerHand.Equity(C("7S 2H"), new List<PlayingCard>(), 3000, rng);
    Check(aa is > 0.8 and < 0.9, $"aces win about 85% against a random hand ({aa:P0})");
    Check(junk is > 0.28 and < 0.4, $"seven-deuce wins about a third ({junk:P0})");
    var nuts = PokerHand.Equity(C("AS KS"), C("QS JS 10S"), 500, rng);
    Check(nuts == 1.0, "a made royal flush always wins");
}

// ---------- Hold'em table ----------
{
    var t = new HoldemTable(500);
    t.StartHand(new Shoe(1, new Random(1)), 5, 10);
    var sb = t.Button;
    var bb = HoldemTable.Rival(sb);
    Check(t.Bet[sb] == 5 && t.Bet[bb] == 10 && t.ToAct == sb, "blinds posted; the button acts first before the flop");
    Check(t.MinRaiseTo(sb) == 20, "min raise is to 20");
    t.Act(HoldemMove.Call);
    Check(t.ToAct == bb && !t.StreetDone, "after a limp the big blind still has the option");
    t.Act(HoldemMove.Check);
    Check(t.StreetDone, "big blind checks: preflop is done");
    var flop = t.NextStreet();
    Check(flop.Count == 3 && t.Pot == 20 && t.ToAct == bb, "the flop: three cards, pot 20, big blind first");
    t.Act(HoldemMove.Raise, 30);
    Check(t.ToAct == sb && t.ToCall(sb) == 30 && t.MinRaiseTo(sb) == 60, "a bet of 30; a raise must make it 60");
    t.Act(HoldemMove.Raise, 45);
    Check(t.Bet[sb] == 60, "an under-sized raise is bumped to the minimum");
    t.Act(HoldemMove.Fold);
    Check(t.HandOver && t.Winner == sb && t.Stack[sb] == 500 + 10 + 30 && t.Stack[bb] == 500 - 10 - 30, "a fold gives the pot to the raiser");
    Check(t.Stack[0] + t.Stack[1] == 1000, "chips are conserved after a fold");

    // All in for less: the extra is handed back.
    var u = new HoldemTable(500);
    u.Stack[0] = 100;
    u.StartHand(new Shoe(1, new Random(2)), 5, 10);
    while (!u.HandOver && u.ToAct >= 0)
    {
        if (u.ToAct == 1) u.Act(HoldemMove.Raise, 300);
        else u.Act(HoldemMove.Call);
    }
    while (!u.HandOver) u.NextStreet();
    Check(u.Stack[0] + u.Stack[1] == 600, "an all-in for less: the uncalled part goes back, nothing lost");
    Check(u.Board.Count == 5 && u.Street == Street.Showdown, "an all-in runs the board out to a showdown");

    // A split pot.
    var tie = 0;
    for (var seed = 0; seed < 400 && tie == 0; seed++)
    {
        var s = new HoldemTable(200);
        s.StartHand(new Shoe(1, new Random(seed)), 5, 10);
        while (!s.HandOver)
        {
            if (s.ToAct >= 0) s.Act(HoldemMove.Call);
            else s.NextStreet();
        }
        if (s.Winner == -1)
        {
            tie++;
            Check(s.Stack[0] + s.Stack[1] == 400 && Math.Abs(s.Stack[0] - s.Stack[1]) <= 1, "a tie splits the pot");
        }
    }
    Check(tie > 0, "found a split pot to check");
}

// ---------- The computer ----------
{
    var ai = new HoldemAi(new Random(3)) { Trials = 600 };
    HoldemSituation S(string hole, string board, int toCall, int pot) =>
        new(C(hole).ToArray(), C(board).ToArray(), toCall, pot, toCall, 500, toCall + 10, 500, 10, true);
    var folds = 0;
    var aces = 0;
    for (var i = 0; i < 40; i++)
    {
        if (ai.Decide(S("7S 2H", "KD QC 9H", 200, 240)).Move == HoldemMove.Fold) folds++;
        if (ai.Decide(S("AS AH", "AD 7C 2H", 100, 140)).Move != HoldemMove.Fold) aces++;
    }
    Check(folds >= 36, $"the computer folds rubbish to a big bet ({folds} of 40)");
    Check(aces == 40, "the computer never folds a set of aces");
}

var snapDir = Environment.GetEnvironmentVariable("POKER_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);

// ---------- Whole Hold'em matches ----------
{
    var outcomes = new List<string>();
    for (var run = 0; run < 12; run++)
    {
        var clock = 0.0;
        var game = new HoldemGame(() => clock, new Random(500 + run)) { ComputerTrials = 120 };
        var display = new CheckingDisplay();
        var pixels = new PixelDisplay();
        var pilot = new HoldemPilot(game, new Random(run));
        var frames = 0;
        var leaks = 0;
        var snaps = 0;
        while (game.State == GameOverState.None && frames < 200_000)
        {
            game.HandleInput(pilot);
            clock += 34;
            game.Update();
            game.Draw(display);
            if (game.ComputerThinking) Thread.Sleep(1);
            frames++;
            if (game.Table.Stack[0] + game.Table.Stack[1] + game.Table.TotalPot != 2 * HoldemGame.StartStack) leaks++;
            if (snapDir != null && run == 0 && frames % 11 == 0 && snaps < 300)
            {
                pixels.Clear();
                game.Draw(pixels);
                pixels.Save(Path.Combine(snapDir, $"h{frames:D6}-{game.Phase}.ppm"));
                snaps++;
            }
        }
        var winner = game.Table.Stack[0] > 0 ? "you" : "cpu";
        outcomes.Add(winner);
        var ok = game.State == GameOverState.EndOfGame && display.OffScreen == 0 && leaks == 0;
        Console.WriteLine($"     match {run + 1}: {winner} won after {game.HandNumber} hands, {frames * 34 / 60000.0:0.0} min" +
                          (leaks > 0 ? $", {leaks} frames with chips missing" : "") + (display.OffScreen > 0 ? $", {display.OffScreen} off-screen" : "") +
                          (game.State == GameOverState.None ? $", STUCK in {game.Phase}" : ""));
        Check(ok, $"hold'em match {run + 1} plays to the end with every chip accounted for");
    }
    Check(outcomes.Count(o => o == "cpu") >= 7, $"the computer beats a random-ish player most of the time ({outcomes.Count(o => o == "cpu")} of 12)");
}

// ---------- Video poker ----------
{
    Shoe Stacked(string cards)
    {
        var shoe = new Shoe(1, new Random(9));
        shoe.Stack(C(cards).ToArray());
        return shoe;
    }
    Check(VideoPokerGame.Pays(C("JS JH 4D 3C 5S")).Pays == 1 && VideoPokerGame.Pays(C("10S 10H 4D 3C 5S")).Pays == 0,
        "jacks pay, tens don't");
    Check(VideoPokerGame.Pays(C("AS AH 4D 3C 5S")).Pays == 1, "aces count as better than jacks");
    Check(VideoPokerGame.Payout(250, 5) == 4000 && VideoPokerGame.Payout(250, 4) == 1000, "a royal at five credits pays 4000");

    int PlayVideo(string deck, int[] hold)
    {
        var clock = 0.0;
        var game = new VideoPokerGame(() => clock, new Random(1), () => Stacked(deck));
        var pad = new Pad();
        var display = new CheckingDisplay();
        var stage = 0;
        for (var f = 0; f < 2000 && stage < 3; f++)
        {
            if (stage == 0 && game.CanDeal) { game.Deal(); stage = 1; }
            else if (stage == 1 && game.CanHold) { foreach (var h in hold) game.ToggleHold(h); game.Draw(); stage = 2; }
            else if (stage == 2 && game.Phase == VideoPhase.Paid) stage = 3;
            game.HandleInput(pad);
            clock += 34;
            game.Update();
            game.Draw(display);
        }
        Check(display.OffScreen == 0, "video: nothing drawn off the screen");
        return game.Credits;
    }
    Check(PlayVideo("AS KS QS JS 10S", new[] { 0, 1, 2, 3, 4 }) == 100 - 5 + 4000, "video: a dealt royal, all held, pays 4000");
    Check(PlayVideo("2H 2D 9C 7S 4D 2C KD QH", new[] { 0, 1 }) == 100 - 5 + 15, "video: hold a pair, draw into trips, pays 15");
    Check(PlayVideo("2H 3D 9C 7S 4D 8C KD QH JC 10S", Array.Empty<int>()) == 95, "video: draw five, nothing pays");

    var results = new List<int>();
    for (var run = 0; run < 20; run++)
    {
        var clock = 0.0;
        var game = new VideoPokerGame(() => clock, new Random(800 + run));
        var display = new CheckingDisplay();
        var pixels = new PixelDisplay();
        var pilot = new VideoPilot(game, new Random(run));
        var frames = 0;
        var snaps = 0;
        while (game.State == GameOverState.None && frames < 100_000)
        {
            game.HandleInput(pilot);
            clock += 34;
            game.Update();
            game.Draw(display);
            frames++;
            if (snapDir != null && run == 0 && frames % 7 == 0 && snaps < 300)
            {
                pixels.Clear();
                game.Draw(pixels);
                pixels.Save(Path.Combine(snapDir, $"v{frames:D6}-{game.Phase}.ppm"));
                snaps++;
            }
        }
        results.Add(game.Credits);
        Check(game.State == GameOverState.EndOfGame && display.OffScreen == 0 && game.Credits >= 0 &&
              (game.HandsPlayed == VideoPokerGame.Hands || game.Credits == 0),
            $"video session {run + 1}: {game.HandsPlayed} hands, ${game.Credits}, {frames * 34 / 60000.0:0.0} min");
    }
    Console.WriteLine($"     video results: min ${results.Min()}, median ${results.OrderBy(x => x).ElementAt(10)}, max ${results.Max()}");
}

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

/// <summary>Plays Hold'em loosely through the buttons: mostly calls, sometimes raises (after nudging the size), folds, or shoves.</summary>
class HoldemPilot : IPlayerConsole
{
    private readonly HoldemGame game;
    private readonly Random random;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;

    public HoldemPilot(HoldemGame game, Random random) { this.game = game; this.random = random; }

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
        if (game.Phase == HoldemPhase.Over) { buttons = Buttons.Green; return; }
        if (!game.YourTurn) return;
        var r = random.NextDouble();
        if (r < 0.12) stick = random.Next(4) switch { 0 => JoystickDirection.Up, 1 => JoystickDirection.Down, 2 => JoystickDirection.Right, _ => JoystickDirection.Left };
        else if (r < 0.62) buttons = Buttons.Green;
        else if (r < 0.80) buttons = Buttons.Blue;
        else if (r < 0.95) buttons = Buttons.Red;
        else if (r < 0.97) buttons = Buttons.Yellow;
        else buttons = Buttons.Green;
    }
}

/// <summary>Plays video poker through the stick and buttons: holds pairs and better, four to a flush, high cards.</summary>
class VideoPilot : IPlayerConsole
{
    private readonly VideoPokerGame game;
    private readonly Random random;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    private bool[]? want;

    public VideoPilot(VideoPokerGame game, Random random) { this.game = game; this.random = random; }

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
        switch (game.Phase)
        {
            case VideoPhase.Bet when game.CanDeal:
                want = null;
                if (random.NextDouble() < 0.2) stick = random.Next(2) == 0 ? JoystickDirection.Up : JoystickDirection.Down;
                else buttons = Buttons.Green;
                break;
            case VideoPhase.Hold when game.CanHold:
                want ??= Plan();
                var todo = Enumerable.Range(0, 5).FirstOrDefault(i => want[i] != game.Held(i), -1);
                if (todo < 0) { buttons = Buttons.Green; return; }
                if (game.Cursor < todo) stick = JoystickDirection.Right;
                else if (game.Cursor > todo) stick = JoystickDirection.Left;
                else if (random.NextDouble() < 0.5) stick = want[todo] ? JoystickDirection.Up : JoystickDirection.Down;
                else buttons = Buttons.Yellow;
                break;
            case VideoPhase.Paid:
            case VideoPhase.Over:
                buttons = Buttons.Green;
                break;
        }
    }

    private bool[] Plan()
    {
        var cards = Enumerable.Range(0, 5).Select(i => game.CardAt(i)!.Value).ToList();
        var keep = new bool[5];
        var (pays, _) = VideoPokerGame.Pays(cards);
        if (pays >= 4) return new[] { true, true, true, true, true };
        var byRank = cards.Select((c, i) => (c, i)).GroupBy(x => x.c.Rank).Where(g => g.Count() >= 2).SelectMany(g => g).ToList();
        if (byRank.Count > 0) { foreach (var x in byRank) keep[x.i] = true; return keep; }
        var suit = cards.GroupBy(c => c.Suit).OrderByDescending(g => g.Count()).First();
        if (suit.Count() >= 4) { for (var i = 0; i < 5; i++) keep[i] = cards[i].Suit == suit.Key; return keep; }
        for (var i = 0; i < 5; i++) keep[i] = cards[i].Rank is 1 or >= 11;
        return keep;
    }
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
    public void Clear() => Array.Clear(pixels);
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
