// Headless checks for Blackjack, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/BlackjackSim
// Checks the rules, then deals stacked shoes through the controller to check payouts (blackjack,
// dealer blackjack, doubles, splits, busts), then plays whole shoes with an autopilot. Fails loudly
// if anything throws, draws off the screen, stalls or loses chips. BJ_SNAP=<folder> saves frames.
using System.Drawing;
using Blackjack;
using Core;
using Core.Cards;
using Core.Display;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

Hand H(params string[] cards)
{
    var h = new Hand();
    h.Cards.AddRange(cards.Select(PlayingCard.Parse));
    return h;
}

// ---------- Rules ----------
{
    Check(H("AS", "KD").Total == 21 && H("AS", "KD").IsBlackjack, "ace and king is blackjack");
    Check(H("AS", "6D").Total == 17 && H("AS", "6D").IsSoft, "ace six is soft 17");
    Check(H("AS", "6D", "9C").Total == 16 && !H("AS", "6D", "9C").IsSoft, "the ace drops to 1 rather than bust");
    Check(H("AS", "AD").Total == 12, "two aces are 12");
    Check(H("KS", "QD", "2C").IsBust, "22 is bust");
    Check(H("AS", "6D").Describe() == "7/17" && H("10S", "6D").Describe() == "16", "totals read 7/17 and 16");
    Check(!BlackjackRules.DealerDraws(H("AS", "6D").Cards) && BlackjackRules.DealerDraws(H("10S", "6D").Cards),
        "the dealer stands on soft 17 and draws to 16");
    var split = H("AS", "KD");
    split.FromSplit = true;
    Check(!split.IsBlackjack, "21 in two cards after a split isn't blackjack");
    Check(BlackjackRules.Payout(HandResult.Blackjack, 10) == 25 && BlackjackRules.Payout(HandResult.Win, 10) == 20 &&
          BlackjackRules.Payout(HandResult.Push, 10) == 10 && BlackjackRules.Payout(HandResult.Lose, 10) == 0, "payouts: 3 to 2, evens, push");
    Check(BlackjackRules.Settle(H("AS", "KD"), H("AH", "QC")) == HandResult.Push, "blackjack against blackjack pushes");
    Check(BlackjackRules.Settle(H("10S", "KD"), H("AH", "QC")) == HandResult.Lose, "20 loses to dealer blackjack");
    Check(BlackjackRules.Settle(H("10S", "2D"), H("10H", "6C", "9D")) == HandResult.Win, "anything standing wins when the dealer busts");
    Check(BlackjackRules.Settle(H("10S", "8D"), H("10H", "8C")) == HandResult.Push, "equal totals push");
    Check(BlackjackRules.CanSplit(H("KS", "QD"), 1, 100) && !BlackjackRules.CanSplit(H("KS", "QD"), 2, 100), "tens split, once");
    var eleven = H("5S", "6D");
    eleven.Bet = 10;
    Check(!BlackjackRules.CanDouble(eleven, 5) && BlackjackRules.CanDouble(eleven, 10), "can't double without the chips");
}

// ---------- Stacked shoes ----------
// Deal order is player, dealer up, player, dealer hole, then draws.
int Scenario(string name, string[] cards, Func<BlackjackGame, bool> act, int bet = 10, int expect = int.MinValue)
{
    var clock = 0.0;
    var shoe = new Shoe(2, new Random(1), 30);
    shoe.Stack(cards.Select(PlayingCard.Parse).ToArray());
    var game = new BlackjackGame(() => clock, new Random(2), shoe);
    var display = new CheckingDisplay();
    var pad = new Pad();
    var acted = false;
    for (var f = 0; f < 4000; f++)
    {
        pad.Buttons = Buttons.None;
        if (game.Phase == BlackjackPhase.Bet && game.Waiting)
        {
            if (game.HandsPlayed > 0) break;
            if (game.Bet < bet && f % 4 == 0) pad.Stick = JoystickDirection.Up;
            else if (game.Bet >= bet && f % 4 == 0) { pad.Stick = JoystickDirection.None; pad.Buttons = Buttons.Green; }
            else pad.Stick = JoystickDirection.None;
        }
        else if (game.Phase == BlackjackPhase.Play && game.Waiting && f % 3 == 0)
        {
            acted = true;
            if (!act(game)) game.Stand();
        }
        game.HandleInput(pad);
        clock += 34;
        game.Update();
        game.Draw(display);
    }
    Check(display.OffScreen == 0, $"{name}: nothing drawn off the screen");
    if (expect != int.MinValue) Check(game.Chips == expect, $"{name}: chips {game.Chips} (expected {expect}){(acted ? "" : ", no decision needed")}");
    return game.Chips;
}

Scenario("player blackjack", new[] { "AS", "9D", "KH", "7C" }, _ => false, 10, 115);
Scenario("dealer blackjack after a peek", new[] { "10S", "AD", "9H", "KC" }, _ => false, 10, 90);
Scenario("blackjack against blackjack", new[] { "AS", "AD", "KH", "KC" }, _ => false, 10, 100);
Scenario("dealer's ten, no blackjack, stand 20 v 17", new[] { "10S", "KD", "QH", "7C" }, _ => false, 10, 110);
Scenario("double 11 into 21", new[] { "5S", "6D", "6H", "10C", "KD", "KS" }, g => { g.DoubleDown(); return true; }, 20, 140);
Scenario("hit and bust", new[] { "10S", "6D", "6H", "10C", "KD" }, g => { if (g.CanHit) g.Hit(); return true; }, 10, 90);
Scenario("dealer busts", new[] { "10S", "6D", "8H", "10C", "KD" }, _ => false, 10, 110);
// Split 8s against a 6: first 8 gets a 3 and doubles (gets a 10: 21), second gets a 10 (18). Dealer 6+10+9 busts.
Scenario("split eights, double the first", new[] { "8S", "6D", "8H", "10C", "3D", "10H", "10S", "9C" }, g =>
{
    if (g.CanSplit) g.Split();
    else if (g.Active == 0 && g.CanDouble) g.DoubleDown();
    else g.Stand();
    return true;
}, 10, 130);
// Split aces: one card each, dealer stands on 19: 21 and 12 => one win, one loss.
Scenario("split aces take one card", new[] { "AS", "9D", "AH", "10C", "KD", "AC" }, g => { g.Split(); return true; }, 10, 100);

// ---------- Whole shoes, played by the autopilot ----------
var snapDir = Environment.GetEnvironmentVariable("BJ_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var outcomes = new List<int>();
for (var run = 0; run < 40; run++)
{
    var clock = 0.0;
    var game = new BlackjackGame(() => clock, new Random(100 + run));
    var display = new CheckingDisplay();
    var pixels = new PixelDisplay();
    var pilot = new Autopilot(game, new Random(run));
    var frames = 0;
    var lowest = int.MaxValue;
    var lastPhase = game.Phase;
    var phaseFrames = 0;
    var stalled = false;
    var snaps = 0;
    while (game.State == GameOverState.None && frames < 60_000)
    {
        game.HandleInput(pilot);
        clock += 34;
        game.Update();
        game.Draw(display);
        lowest = Math.Min(lowest, game.Chips);
        frames++;
        if (game.Phase != lastPhase) { lastPhase = game.Phase; phaseFrames = 0; }
        else if (++phaseFrames > 3000) { stalled = true; break; }
        if (snapDir != null && run == 0 && frames % 9 == 0 && snaps < 400)
        {
            pixels.Clear();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"f{frames:D5}-{game.Phase}.ppm"));
            snaps++;
        }
    }
    outcomes.Add(game.Chips);
    var ok = !stalled && game.State == GameOverState.EndOfGame && display.OffScreen == 0 && lowest >= 0;
    if (!ok || run < 3)
        Console.WriteLine($"     shoe {run + 1}: {game.State}, ${game.Chips} after {game.HandsPlayed} hands, {frames * 34 / 1000.0 / 60:0.0} min" +
                          (stalled ? $", STALLED in {game.Phase}" : "") + (display.OffScreen > 0 ? $", {display.OffScreen} off-screen" : ""));
    Check(ok, $"shoe {run + 1} plays to the end cleanly");
    Check(game.Chips >= BlackjackGame.MinBet || game.HandsPlayed > 0, $"shoe {run + 1}: ends broke or with the shoe done");
}
Check(Core.Sounds.Audio.PlayCount("card") > 0 && Core.Sounds.Audio.PlayCount("coin") > 0, "dealing plays card sounds and betting plays coins");
Console.WriteLine($"     autopilot results: min ${outcomes.Min()}, median ${outcomes.OrderBy(x => x).ElementAt(outcomes.Count / 2)}, max ${outcomes.Max()}");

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

/// <summary>
/// Plays like a person who knows a rough basic strategy, through the buttons: changes the bet now
/// and then, splits aces and eights, doubles 10 and 11, hits to 17 (soft 18), and presses a dead
/// button sometimes. Holds each input for two frames and lets go for two.
/// </summary>
class Autopilot : IPlayerConsole
{
    private readonly BlackjackGame game;
    private readonly Random random;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    public bool LitGreen, LitRed, LitBlue, LitYellow;

    public Autopilot(BlackjackGame game, Random random)
    {
        this.game = game;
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

    public void LightButtons(bool red, bool green, bool blue, bool yellow) =>
        (LitRed, LitGreen, LitBlue, LitYellow) = (red, green, blue, yellow);

    private void Decide()
    {
        stick = JoystickDirection.None;
        buttons = Buttons.None;
        switch (game.Phase)
        {
            case BlackjackPhase.Bet when game.Waiting:
                var r = random.NextDouble();
                if (r < 0.15) stick = JoystickDirection.Up;
                else if (r < 0.22) stick = JoystickDirection.Right;
                else if (r < 0.3) stick = JoystickDirection.Down;
                else if (r < 0.34) stick = JoystickDirection.Left;
                else buttons = Buttons.Green;
                break;
            case BlackjackPhase.Play when game.Waiting:
                var h = game.Hands[game.Active];
                var t = h.Total;
                var pair = h.Cards.Count == 2 && h.Cards[0].Rank == h.Cards[1].Rank && h.Cards[0].Rank is 1 or 8;
                if (random.NextDouble() < 0.04) buttons = Buttons.Yellow;           // A wrong press now and then.
                else if (pair && game.CanSplit) buttons = Buttons.Yellow;
                else if (t is 10 or 11 && game.CanDouble) buttons = Buttons.Blue;
                else if (game.CanHit && (t < 17 || h.IsSoft && t < 18)) buttons = Buttons.Green;
                else buttons = Buttons.Red;
                break;
            case BlackjackPhase.Over:
                buttons = Buttons.Green;
                break;
        }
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
