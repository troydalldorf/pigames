// Headless checks for Boomtown, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/BoomtownSim
// Checks the rules directly (ring, rent, sets, levels, auctions, buyouts, debt, cards), the ring's
// geometry, then plays whole games through the controllers: two people, and one against the
// computer. Fails loudly if anything throws, draws off the screen, stalls or ends wrongly, and prints
// how the money went so the economy can be tuned. BT_SNAP=<folder> saves frames as images.
using System.Drawing;
using Boomtown;
using Core;
using Core.Sounds;
using Core.Display;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// The ring.
{
    var b = new BoomBoard(new Random(1));
    Check(b.All.Count == 28 && b.Lots.Count() == 24, "28 squares, 24 of them lots");
    Check(new[] { 0, 7, 14, 21 }.All(i => !b[i].IsLot), "corners at 0, 7, 14 and 21");
    Check(Enumerable.Range(0, 8).All(d => b.DistrictLots(d).Count() == 3), "8 districts of 3 lots");
    Check(b.Lots.All(s => s.Name.Length <= 11), "every lot name fits across a half (11 letters)");
    Check(b.Lots.Select(s => s.Value).SequenceEqual(b.Lots.Select(s => s.Value).OrderBy(v => v)), "lots get dearer round the ring");
    var cells = Enumerable.Range(0, 28).Select(BoomtownGame.Cell).ToList();
    Check(cells.Distinct().Count() == 28 && cells.All(c => c.X is >= 0 and <= 56 && c.Y is >= 0 and <= 56), "every square has its own cell on the panel");
    Check(Enumerable.Range(0, 28).All(i => Math.Abs(cells[i].X - cells[(i + 1) % 28].X) + Math.Abs(cells[i].Y - cells[(i + 1) % 28].Y) == 8),
        "each square sits next to the one before");
}

// Rent, sets, levels and the tide.
{
    var b = new BoomBoard(new Random(2));
    var lots = b.DistrictLots(3).Select(s => s.Index).ToArray();
    b.Give(lots[0], 1);
    var lone = b.Rent(lots[0]);
    Check(lone == BoomBoard.RoundTo5(b[lots[0]].Value / 4.0), $"a lone lot charges a quarter of its value (${lone})");
    b.Give(lots[1], 1); b.Give(lots[2], 1);
    Check(b.SetOwner(3) == 1 && b.Rent(lots[0]) == BoomBoard.RoundTo5(b[lots[0]].Value / 4.0 * 2), "a whole district doubles its rent");
    var paid = b.Payday(1);
    Check(paid.Count == 3 && b.Cash(1) == BoomBoard.StartCash + 200 && b[lots[0]].Level == 1, "payday pays $200 and builds a level on each lot of a whole district");
    var l1 = b.Rent(lots[0]);
    b.Tide = 2;
    Check(b.Rent(lots[0]) == BoomBoard.RoundTo5(b[lots[0]].Value / 4.0 * 5 * 1.5), $"level 1 charges 5x, and two tides add half again (${l1} -> ${b.Rent(lots[0])})");
    b.Payday(1); b.Payday(1); b.Payday(1);
    Check(b[lots[0]].Level == BoomBoard.MaxLevel, "levels stop at 3");
    var rent = b.PayRent(2, lots[2]);
    Check(b.Cash(2) == BoomBoard.StartCash - rent && b.Cash(1) == BoomBoard.StartCash + 800 + rent, $"rent moves from the visitor to the owner (${rent})");
    Check(b.PayRent(1, lots[2]) == 0, "no rent on your own lot");
}

// Moving round, auctions and buyouts.
{
    var b = new BoomBoard(new Random(3));
    b.SetPosition(1, 25);
    var passed = b.Move(1, 5);
    Check(passed && b.Position(1) == 2 && b.Laps(1) == 1 && b.Cash(1) == BoomBoard.StartCash + 200, "passing Payday pays and counts a lap");
    var i = 1;
    Check(b.AuctionPrice(i, 0) == b[i].Value * 2 && b.AuctionPrice(i, 1) == BoomBoard.RoundTo5(b[i].Value * 0.3), "auctions run from 2x the value down to 30%");
    var prices = Enumerable.Range(0, 21).Select(k => b.AuctionPrice(i, k / 20.0)).ToList();
    Check(prices.Zip(prices.Skip(1)).All(p => p.Second <= p.First), "the auction price only falls");
    b.Give(2, 1); b.Give(3, 1);
    var set = b.Buy(1, i, 50);
    Check(set && b[i].Owner == 1 && b.Cash(1) == BoomBoard.StartCash + 150, "buying the last lot of a district completes it");
    var price = b.BuyoutPrice(i);
    var cash2 = b.Cash(2);
    b.Buyout(2, i);
    Check(b[i].Owner == 2 && b.Cash(2) == cash2 - price && b.SetOwner(0) == 0, $"a buyout takes the lot for 2.5x (${price}) and breaks the set");
}

// Debt.
{
    var b = new BoomBoard(new Random(4));
    b.Give(1, 1); b.Give(2, 1, 2); b.Give(3, 1, 2);
    b.SetCash(1, -20);
    var sold = b.Liquidate(1);
    Check(sold.Count == 1 && sold[0] == 1 && b.Cash(1) >= 0 && !b.IsBankrupt(1), "debt sells the cheapest unbuilt lot first, at half");
    b.SetCash(1, -5000);
    b.Liquidate(1);
    Check(b.IsBankrupt(1) && b.LotsOwned(1) == 0, "with nothing left to sell, a player is bankrupt");
}

// Cards.
{
    var b = new BoomBoard(new Random(5));
    var titles = new HashSet<string>();
    for (var k = 0; k < 40; k++) titles.Add(b.DrawCard(1 + k % 2).Title);
    Check(titles.Count == 10, $"the deck holds 10 different cards and reshuffles ({string.Join(", ", titles)})");
}

// The computer's eye for a bargain.
{
    var b = new BoomBoard(new Random(6));
    var ai = new BoomAi(new Random(6));
    var plain = ai.Valuation(b, 2, 4);
    b.Give(5, 2); b.Give(6, 2);
    var completes = ai.Valuation(b, 2, 4);
    Check(completes > plain && completes > b[4].Value, $"the computer pays more for a lot that completes its district (${plain} -> ${completes})");
    b.SetCash(2, 100);
    Check(ai.Valuation(b, 2, 4) == 0, "and nothing when its cash is down to the reserve");
}

// Whole games through the controllers.
var snapDir = Environment.GetEnvironmentVariable("BT_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var outcomes = new List<string>();
for (var run = 0; run < 8; run++)
{
    var vsComputer = run % 2 == 1;
    var minutes = run < 6 ? 8 : 3;
    var seed = 100 + run;
    var clock = 0.0;
    var game = new BoomtownGame(vsComputer ? BoomtownMode.VsComputer : BoomtownMode.Versus, () => clock, new Random(seed), minutes * 60);
    var pilots = new[] { null!, new Autopilot(game, 1, new Random(seed * 7)), new Autopilot(game, 2, new Random(seed * 13)) };
    var display = new CheckingDisplay();
    var frames = 0;
    var idle = 0;
    var lastTurn = 0;
    var tag = vsComputer ? $"cpu{run}" : $"duo{run}";
    var minCash = int.MaxValue;
    while (game.State == GameOverState.None && frames < 30 * 60 * 15)
    {
        clock += 40;
        game.HandleInput(pilots[1]);
        game.Handle2PInput(pilots[2]);
        game.Update();
        game.Draw(display);
        frames++;
        minCash = Math.Min(minCash, Math.Min(game.Board.Cash(1), game.Board.Cash(2)));
        if (game.Turns == lastTurn) idle++; else idle = 0;
        lastTurn = game.Turns;
        if (idle > 25 * 30 && game.Phase is not (BoomPhase.Tally or BoomPhase.Over))
        {
            Console.WriteLine($"     STALL: phase {game.Phase}, active {game.Active}");
            break;
        }
        if (snapDir != null && run < 2 && (frames % 150 == 0 || game.Phase == BoomPhase.Auction && frames % 10 == 0 && frames < 3000 || game.Phase is BoomPhase.Tally or BoomPhase.Over or BoomPhase.Card or BoomPhase.Buyout && frames % 12 == 0 || game.Phase == BoomPhase.Intro && frames % 15 == 0))
        {
            var pixels = new PixelDisplay();
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{tag}-{frames:00000}-{game.Phase}.ppm"));
        }
    }
    var w1 = game.Board.NetWorth(1);
    var w2 = game.Board.NetWorth(2);
    var line = $"{tag}: {game.State} after {frames * 40 / 1000.0 / 60:0.0} min, {game.Turns} turns, worth {w1} v {w2}, cash {game.Board.Cash(1)} v {game.Board.Cash(2)}, " +
               $"lots {game.Board.LotsOwned(1)} v {game.Board.LotsOwned(2)}, sets {Enumerable.Range(0, 8).Count(d => game.Board.SetOwner(d) == 1)} v {Enumerable.Range(0, 8).Count(d => game.Board.SetOwner(d) == 2)}, " +
               $"sales {game.Sales} (snipes {game.Snipes}), rents {game.RentsPaid}, buyouts {game.Buyouts}, laps {game.Board.Laps(1)}/{game.Board.Laps(2)}, tide {game.Board.Tide}";
    Console.WriteLine("     " + line);
    outcomes.Add(game.State.ToString());
    var expected = game.Winner switch { 1 => GameOverState.Player1Wins, 2 => GameOverState.Player2Wins, _ => GameOverState.Draw };
    Check(game.State == expected, $"{tag}: ends with the declared winner");
    var bankrupt = game.Board.IsBankrupt(1) || game.Board.IsBankrupt(2);
    Check(bankrupt || game.Winner == (w1 > w2 ? 1 : w2 > w1 ? 2 : 0), $"{tag}: without a bankruptcy, the richest wins");
    Check(display.OffScreen == 0, $"{tag}: nothing drawn off screen ({display.OffScreen})");
    Check(idle <= 25 * 30, $"{tag}: never stalls");
    Check(game.LongLines == 0, $"{tag}: every line of text fits its half ({game.LongLines} too long)");
    Check(frames * 40 / 1000.0 <= minutes * 60 + 60, $"{tag}: over within a minute of its {minutes}-minute clock");
    Check(game.Sales >= 8 && game.RentsPaid > 0, $"{tag}: lots sell at auction and rent gets paid");
    Check(pilots[1].Presses > 0 && (vsComputer || pilots[2].Presses > 0), $"{tag}: both seats played through their controllers");
}
Check(outcomes.Distinct().Count() > 1, $"games don't all end the same way ({string.Join(", ", outcomes)})");

Check(Audio.PlayCount("boomtown dice") > 0 && Audio.PlayCount("boomtown cash") > 0, "boomtown plays dice and sale sounds");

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
/// Plays one seat like a person: rolls after a moment, bids when the price falls to what it thinks a
/// lot is worth (a different hunch each time, sometimes greedy, sometimes rash), and takes a rival's
/// lot now and then. Holds each press for two frames and lets go for two.
/// </summary>
class Autopilot : IPlayerConsole
{
    private readonly BoomtownGame game;
    private readonly int player;
    private readonly Random random;
    private int frame;
    private Buttons buttons;
    private int lot = -2;
    private double hunch;
    private int rollAfter;
    public int Presses;

    public Autopilot(BoomtownGame game, int player, Random random)
    {
        this.game = game;
        this.player = player;
        this.random = random;
    }

    public JoystickDirection ReadJoystick() => JoystickDirection.None;

    public Buttons ReadButtons()
    {
        frame++;
        if (frame % 4 == 0) Decide();
        else if (frame % 4 == 2) buttons = Buttons.None;
        return buttons;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private void Decide()
    {
        buttons = Buttons.None;
        if (game.CanRoll(player))
        {
            if (rollAfter == 0) rollAfter = frame + random.Next(4, 40);
            if (frame >= rollAfter) { Press(Buttons.Green); rollAfter = 0; }
            return;
        }
        if (game.AuctionLot >= 0 && game.CanBid(player))
        {
            if (lot != game.AuctionLot) { lot = game.AuctionLot; hunch = 0.55 + random.NextDouble() * 0.85; }
            if (game.AuctionPrice <= game.Board[lot].Value * hunch) Press(Buttons.Red);
            return;
        }
        lot = -2;
        if (game.CanTake(player) && random.NextDouble() < 0.06) Press(Buttons.Yellow);
    }

    private void Press(Buttons b)
    {
        buttons = b;
        Presses++;
    }
}
