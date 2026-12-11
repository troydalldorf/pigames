// Headless checks for Patchbay, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/PatchbaySim
// Checks the board generator over thousands of boards and the wire rules directly, then plays
// whole games through the controller with a bot that steers the cursor and holds Green like a
// person: the full Ladder from 5x5 to 10x10 (picked on the opening screen), a Ladder run with
// hints, Surge until the clock runs out, a Race between a fast and a slow player, and Claim.
// Fails loudly if anything throws, stalls or ends wrongly. PATCHBAY_SNAP=<folder> saves frames.
using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;
using Patchbay;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var snapDir = Environment.GetEnvironmentVariable("PATCHBAY_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var dataDir = Path.Combine(Path.GetTempPath(), "patchbay-sim-" + Environment.ProcessId);
Environment.SetEnvironmentVariable("PIGAMES_DATA", dataDir);

// ---------- The generator ----------
{
    var bad = 0;
    var boards = 0;
    var watch = System.Diagnostics.Stopwatch.StartNew();
    foreach (var size in new[] { 5, 6, 7, 8, 9, 10 })
    foreach (var (dead, bridges) in new[] { (0, 0), (size - 3, 0), (0, 1), (0, 2) })
    for (var seed = 1; seed <= 300; seed++)
    {
        if (bridges > 0 && size < 6 || bridges > 1 && size < 8) continue;
        var wires = dead > 0 ? size - 1 : size;
        var b = PatchBoard.Generate(size, wires, dead, seed * 7919, bridges);
        boards++;
        var seen = new int[b.Cells];
        foreach (var w in b.Wires)
        {
            if (w.Route[0] != w.A || w.Route[^1] != w.B || w.Route.Length < 3) bad++;
            if (Math.Abs(b.X(w.A) - b.X(w.B)) + Math.Abs(b.Y(w.A) - b.Y(w.B)) < 2) bad++;
            for (var i = 0; i < w.Route.Length; i++)
            {
                seen[w.Route[i]]++;
                if (b.Dead[w.Route[i]]) bad++;
                if (i > 0 && !b.Adjacent(w.Route[i - 1], w.Route[i])) bad++;
            }
        }
        for (var c = 0; c < b.Cells; c++)
        {
            if (seen[c] != (b.Dead[c] ? 0 : b.Bridge[c] ? 2 : 1)) bad++;
            if (!b.Bridge[c]) continue;
            // Each bridge: one route straight across it, one straight up and down, never a jack.
            var ways = b.Wires.Select(w => Array.IndexOf(w.Route, c)).Zip(b.Wires).Where(t => t.First >= 0).ToList();
            if (ways.Any(t => t.First == 0 || t.First == t.Second.Route.Length - 1)) { bad++; continue; }
            var axes = ways.Select(t => (t.Second.Route[t.First - 1] + t.Second.Route[t.First + 1] == 2 * c, b.Across(t.Second.Route[t.First - 1], c))).ToList();
            if (axes.Count != 2 || axes.Any(a => !a.Item1) || axes[0].Item2 == axes[1].Item2) bad++;
            if (b.Neighbours(c).Any(n => b.Bridge[n])) bad++;
        }
        if (b.DeadCount != dead || b.Wires.Count != wires || b.BridgeCount != bridges) bad++;
        // The known routes solve it.
        var work = new Patchwork(b);
        for (var w = 0; w < b.Wires.Count; w++) work.LayRoute(w);
        if (!work.Solved) bad++;
    }
    Check(bad == 0, $"{boards} generated boards: every live cell on exactly one route (bridges on two, one each way, straight through), routes join their jacks, no jacks side by side, routes solve the board ({watch.ElapsedMilliseconds} ms)");
    var again = PatchBoard.Generate(7, 7, 0, 42);
    var same = PatchBoard.Generate(7, 7, 0, 42);
    Check(again.Wires.Select(w => w.A * 1000 + w.B).SequenceEqual(same.Wires.Select(w => w.A * 1000 + w.B)), "the same seed gives the same board");
}

// ---------- The wire rules ----------
{
    var b = PatchBoard.Generate(6, 6, 0, 5);
    var w = new Patchwork(b);
    var r = b.Wires[0].Route;
    Check(w.Begin(r[0]) == 0 && w.Path(0).Count == 1, "Green on a jack starts its wire");
    Check(w.Extend(0, r[1], out _) == StepResult.Moved && w.Extend(0, r[2], out _) == StepResult.Moved, "the wire grows into empty neighbours");
    Check(w.Extend(0, r[1], out _) == StepResult.Backed && w.Path(0).Count == 2, "going back over it shortens it");
    var far = Enumerable.Range(0, b.Cells).First(c => !b.Adjacent(r[1], c) && c != r[1]);
    Check(w.Extend(0, far, out _) == StepResult.Blocked, "a cell that isn't next to the head is refused");
    w.LayRoute(0);
    Check(w.Closed(0) && w.ClosedCount == 1, "a wire laid jack to jack is closed");
    Check(w.Extend(0, r[^2], out _) == StepResult.Backed && !w.Closed(0), "a closed wire can still be backed up");
    w.LayRoute(0);
    Check(w.Pull(0) && w.Path(0).Count == 0 && !w.Pull(0), "Red pulls a wire, and there's nothing to pull twice");

    // Cutting: lay every route, then run wire 0 from its jack into a neighbouring wire.
    var cutOk = false;
    var lockOk = false;
    for (var seed = 1; seed < 50 && !(cutOk && lockOk); seed++)
    {
        var cb = PatchBoard.Generate(6, 6, 0, seed);
        foreach (var locked in new[] { false, true })
        {
            var cw = new Patchwork(cb, locked);
            for (var i = 1; i < cb.Wires.Count; i++)
            {
                cw.LayRoute(i);
                cw.Claim(i, 2);
            }
            var a = cb.Wires[0].A;
            var n = cb.Neighbours(a).FirstOrDefault(c => cw.WireOn(c) > 0 && cb.JackAt(c) < 0, -1);
            if (n < 0) continue;
            var victim = cw.WireOn(n);
            cw.Begin(a);
            var res = cw.Extend(0, n, out var cut);
            if (!locked) cutOk = res == StepResult.Cut && cut == victim && !cw.Closed(victim) && cw.WireOn(n) == 0 && cw.Owner(victim) == 0;
            else lockOk = res == StepResult.Blocked && cw.Closed(victim) && cw.Begin(cb.Wires[victim].A) == -1 && !cw.Pull(victim);
        }
    }
    Check(cutOk, "running into another wire cuts it there, and it's no longer closed");
    Check(lockOk, "Claim: a closed wire can't be cut, picked up or pulled");

    // Bridges.
    {
        var bb = PatchBoard.Generate(7, 7, 0, 11, bridges: 1);
        var bridge = Enumerable.Range(0, bb.Cells).Single(c => bb.Bridge[c]);
        var users = Enumerable.Range(0, bb.Wires.Count).Where(i => bb.Wires[i].Route.Contains(bridge)).ToArray();
        int h = users.First(i => { var r = bb.Wires[i].Route; var k = Array.IndexOf(r, bridge); return bb.Across(r[k - 1], bridge); });
        int v = users.First(i => i != h);
        var bw = new Patchwork(bb);
        foreach (var i in Enumerable.Range(0, bb.Wires.Count)) bw.LayRoute(i);
        Check(bw.Solved && bw.Crossing(bridge) == (h, v), "a bridge carries one wire across and one up and down, and the board solves");
        bw.Pull(v);
        Check(!bw.Solved && bw.Filled == bb.LiveCells - (bb.Wires[v].Route.Length - 2), "a bridge with only one wire across it isn't filled");

        // Into the bridge up and down only cuts the up-and-down wire; out of it only straight.
        var vr = bb.Wires[v].Route;
        var k = Array.IndexOf(vr, bridge);
        bw.LayRoute(v);
        bw.Pull(v);
        bw.Begin(vr[0]);
        for (var j = 1; j <= k; j++) bw.Extend(v, vr[j], out _);
        Check(bw.Crossing(bridge) == (h, v) && bw.Closed(h), "a wire can cross a closed wire on a bridge without cutting it");
        var sideways = bb.Neighbours(bridge).Where(n => n != vr[k - 1] && n != vr[k + 1]).ToArray();
        Check(sideways.All(n => bw.Extend(v, n, out _) == StepResult.Blocked), "out of a bridge only straight ahead");
        Check(bw.Extend(v, vr[k + 1], out _) is StepResult.Moved or StepResult.Cut or StepResult.Closed, "and straight ahead it goes on");

        // The across wire can't turn round and cross itself on its own bridge.
        var hr = bb.Wires[h].Route;
        var hk = Array.IndexOf(hr, bridge);
        var self = new Patchwork(bb);
        self.Begin(hr[0]);
        for (var j = 1; j <= hk; j++) self.Extend(h, hr[j], out _);
        Check(self.Path(h).Count == hk + 1 && self.Crossing(bridge).Across == h, "a wire laid into a bridge sits on its across way");
        var cutTest = new Patchwork(bb);
        foreach (var i in Enumerable.Range(0, bb.Wires.Count)) cutTest.LayRoute(i);
        cutTest.Pull(h);
        cutTest.Begin(hr[0]);
        for (var j = 1; j <= hk; j++) cutTest.Extend(h, hr[j], out _);
        Check(cutTest.Crossing(bridge) == (h, v) && cutTest.Closed(v), "laying the across wire leaves the up-and-down wire whole");
        var claim = new Patchwork(bb, lockClosed: true);
        foreach (var i in Enumerable.Range(0, bb.Wires.Count)) if (i != h) { claim.LayRoute(i); claim.Claim(i, 1); }
        Check(claim.Routable(h), "Claim: a wire can still be routed through a bridge another locked wire crosses");
    }

    var s = new Patchwork(b);
    for (var i = 0; i < b.Wires.Count; i++) s.LayRoute(i);
    Check(s.Solved && s.FirstOffRoute() == -1 && s.Filled == b.Cells, "every route laid solves the board");
    s.Pull(3);
    Check(!s.Solved && s.FirstOffRoute() == 3, "the hint picks the first wire off its route");
    Check(s.Routable(3), "a wire with its route free can be closed");
}

// ---------- Whole games through the controller ----------

double avgSum = 0;
long avgFrames = 0;
double peak = 0;

{
    // The full ladder, picked on the opening screen.
    var clockless = new PatchbayGame(PatchbayMode.Solo, clockMs: () => 0, random: new Random(1));
    Check(clockless.Phase == PatchbayPhase.Pick && clockless.Unlocked == 0, "1P opens on the picker with only 5x5 unlocked");
    var t = 0.0;
    var game = new PatchbayGame(PatchbayMode.Solo, clockMs: () => t, random: new Random(1));
    var bot = new Bot(game, 1) { PickRow = 0 };
    var (g, frames) = PlayTimed(game, bot, null, "ladder", 30 * 60 * 40, () => t += 33);
    Check(g.State == GameOverState.Player1Wins && g.LadderDone, $"the full ladder, 5x5 to 10x10, ends in a win ({g.State}, {g.BoardsSolved} boards, {frames / 30} s)");
    Check(g.BoardsSolved == PatchbayGame.Rungs * PatchbayGame.BoardsPerRung && g.Score > 0, $"all 18 boards solved and scored ({g.Score})");
    Check(g.HighScoreKey == "patchbay-ladder" && g.FinalScore == g.Score, "the ladder keeps its own high-score table");
    var reopened = new PatchbayGame(PatchbayMode.Solo, clockMs: () => 0);
    Check(reopened.Unlocked == PatchbayGame.Rungs - 1 && reopened.PickRung == PatchbayGame.Rungs - 1, "every rung reached stays unlocked for next time");
}

(PatchbayGame, int) PlayTimed(PatchbayGame game, Bot b1, Bot? b2, string tag, int maxFrames, Action tick, Func<PatchbayGame, bool>? stopWhen = null)
{
    var display = new PixelDisplay();
    var frames = 0;
    var lastProgress = 0;
    var progressKey = "";
    var seenPhases = new HashSet<PatchbayPhase>();
    while (game.State == GameOverState.None && frames < maxFrames && !(stopWhen?.Invoke(game) ?? false))
    {
        tick();
        game.HandleInput(b1);
        if (b2 != null) game.Handle2PInput(b2);
        game.Update();
        display.Reset();
        game.Draw(display);
        frames++;
        seenPhases.Add(game.Phase);
        var b = display.Brightness;
        avgSum += b;
        avgFrames++;
        peak = Math.Max(peak, b);
        if (display.OffScreen > 0) Check(false, $"{tag}: drew off the screen");
        var key = game.Phase == PatchbayPhase.Pick ? $"pick{game.PickRow}{game.PickRung}" : $"{game.Phase}|{game.Work(1).Filled}|{(game.Mode == PatchbayMode.Race ? game.Work(2).Filled : 0)}|{game.BoardsSolved}|{game.Round}|{game.Cursor(1)}|{game.Cursor(2)}";
        if (key != progressKey) (progressKey, lastProgress) = (key, frames);
        if (frames - lastProgress > 30 * 20 && !(b1.Idle && (b2?.Idle ?? true)))
        {
            Check(false, $"{tag}: stalled in {game.Phase} at frame {frames}, cursor {game.Cursor(1)}, drawing {game.Drawing(1)}");
            break;
        }
        if (snapDir != null && (frames % 60 == 0 || game.Phase is PatchbayPhase.Solved or PatchbayPhase.Over or PatchbayPhase.Pick && frames % 10 == 0))
            display.Save(Path.Combine(snapDir, $"{tag}-{frames:000000}.ppm"));
    }
    return (game, frames);
}

{
    // A ladder run from 8x8 that leans on hints: fewer stars.
    var t = 0.0;
    var game = new PatchbayGame(PatchbayMode.Solo, PatchbayRun.Ladder, startRung: 3, clockMs: () => t, random: new Random(2));
    var bot = new Bot(game, 1) { HintsPerBoard = 2 };
    var (g, _) = PlayTimed(game, bot, null, "ladder-hints", 30 * 60 * 15, () => t += 33, gg => gg.BoardsSolved >= 2);
    Check(g.BoardsSolved >= 2 && g.Hints >= 0 && bot.HintsUsed >= 4, $"hints lay wires and the board still solves ({bot.HintsUsed} hints)");
    var noHint = 8 * 8 * 10 * 3;
    Check(g.Score < 2 * noHint, $"hints cost stars ({g.Score} < {2 * noHint})");
}

{
    // Surge: solve a few boards, then stop; the clock runs out.
    var t = 0.0;
    var game = new PatchbayGame(PatchbayMode.Solo, PatchbayRun.Surge, clockMs: () => t, random: new Random(3));
    var bot = new Bot(game, 1) { StopAfterBoards = 5 };
    var (g, frames) = PlayTimed(game, bot, null, "surge", 30 * 60 * 10, () => t += 33);
    Check(g.State == GameOverState.EndOfGame && g.BoardsSolved == 5, $"Surge ends when the clock runs out ({g.State}, {g.BoardsSolved} boards, {frames / 30} s)");
    Check(frames / 30 > PatchbayGame.SurgeStartSeconds, "solved boards add time to the clock");
    Check(g.HighScoreKey == "patchbay-surge" && g.FinalScore > 0, $"Surge scores to its own table ({g.FinalScore})");
}

{
    // Picker: Surge chosen with the stick.
    var t = 0.0;
    var game = new PatchbayGame(PatchbayMode.Solo, clockMs: () => t, random: new Random(4));
    var bot = new Bot(game, 1) { PickRow = 1, StopAfterBoards = 0 };
    PlayTimed(game, bot, null, "pick-surge", 200, () => t += 33, gg => gg.Phase == PatchbayPhase.Play);
    Check(game.Run == PatchbayRun.Surge && game.Phase == PatchbayPhase.Play, "Down then Green on the picker starts Surge");
}

{
    // Race: a quick player against a slow one.
    var t = 0.0;
    var game = new PatchbayGame(PatchbayMode.Race, clockMs: () => t, random: new Random(5));
    var fast = new Bot(game, 1);
    var slow = new Bot(game, 2) { Every = 4 };
    var (g, frames) = PlayTimed(game, fast, slow, "race", 30 * 60 * 10, () => t += 33);
    Check(g.State == GameOverState.Player1Wins && g.Wins(1) == PatchbayGame.RaceTarget, $"Race: first to {PatchbayGame.RaceTarget} wins ({g.Wins(1)}-{g.Wins(2)}, {frames / 30} s)");
    Check(g.Wins(2) < g.Wins(1) && g.Round >= PatchbayGame.RaceTarget, $"Race played {g.Round} rounds");
}

{
    // Race the other way round: player 2 sits opposite but steers their own half the right way up.
    var t = 0.0;
    var game = new PatchbayGame(PatchbayMode.Race, clockMs: () => t, random: new Random(6));
    var (g, _) = PlayTimed(game, new Bot(game, 1) { Every = 4 }, new Bot(game, 2), "race-p2", 30 * 60 * 10, () => t += 33);
    Check(g.State == GameOverState.Player2Wins, $"Race: player 2 can win ({g.Wins(1)}-{g.Wins(2)})");
}

{
    // Claim: both players on one board.
    var t = 0.0;
    var game = new PatchbayGame(PatchbayMode.Claim, clockMs: () => t, random: new Random(7));
    var b1 = new Bot(game, 1);
    var b2 = new Bot(game, 2) { Every = 3 };
    var (g, frames) = PlayTimed(game, b1, b2, "claim", 30 * 60 * 10, () => t += 33);
    var w = g.Work(1);
    Check(g.State is GameOverState.Player1Wins or GameOverState.Player2Wins or GameOverState.Draw && w.AllClosed,
        $"Claim ends once every wire is closed ({g.State}, {w.Claimed(1)}-{w.Claimed(2)}, {frames / 30} s)");
    Check(w.Claimed(1) + w.Claimed(2) == w.Board.Cells && w.Claimed(1) > 0 && w.Claimed(2) > 0, "both players own wires, and every cell is owned");
    var expect = w.Claimed(1) > w.Claimed(2) ? GameOverState.Player1Wins : w.Claimed(2) > w.Claimed(1) ? GameOverState.Player2Wins : GameOverState.Draw;
    Check(g.State == expect, "the player with more cells wins");
    Check(g.Inverted(2) && !g.Inverted(1), "player 2 steers the shared board from across the box");
}

{
    // Lights: on the picker only Green; on a jack Green; Blue offers a hint.
    var t = 0.0;
    var game = new PatchbayGame(PatchbayMode.Solo, PatchbayRun.Ladder, clockMs: () => t, random: new Random(8));
    var probe = new LightProbe();
    for (var i = 0; i < 40; i++)
    {
        t += 33;
        game.HandleInput(probe);
        game.Update();
    }
    Check(game.Phase == PatchbayPhase.Play && probe.Blue && !probe.Yellow, "in play Blue lights for a hint and Yellow stays dark for pause");
}

if (snapDir != null)
{
    // Stills: the picker, and a board with dead cells.
    var t = 0.0;
    var pick = new PatchbayGame(PatchbayMode.Solo, clockMs: () => t);
    var pixels = new PixelDisplay();
    for (var i = 0; i < 12; i++) { t += 33; pick.Update(); }
    pick.Draw(pixels);
    pixels.Save(Path.Combine(snapDir, "still-picker.ppm"));
    var g = new PatchbayGame(PatchbayMode.Solo, PatchbayRun.Ladder, startRung: 2, clockMs: () => t, random: new Random(9));
    var bot = new Bot(g, 1);
    PlayTimed(g, bot, null, "still-dead", 30 * 60 * 5, () => t += 33, gg => gg.BoardInRung == 2 && gg.Phase == PatchbayPhase.Play && gg.Work(1).Filled > 20);
    pixels.Reset();
    g.Draw(pixels);
    pixels.Save(Path.Combine(snapDir, "still-dead.ppm"));
    var gb = new PatchbayGame(PatchbayMode.Solo, PatchbayRun.Ladder, startRung: 3, clockMs: () => t, random: new Random(10));
    PlayTimed(gb, new Bot(gb, 1), null, "still-bridge", 30 * 60 * 5, () => t += 33, gg => gg.BoardInRung == 1 && gg.Phase == PatchbayPhase.Play && gg.Work(1).Filled > 40);
    pixels.Reset();
    gb.Draw(pixels);
    pixels.Save(Path.Combine(snapDir, "still-bridge.ppm"));
}

Console.WriteLine($"     light: average {avgSum / Math.Max(1, avgFrames):0.0}/255, brightest frame {peak:0.0}/255");
Check(avgSum / Math.Max(1, avgFrames) < 40, "the panel stays dim on average (power budget)");

try { Directory.Delete(dataDir, true); } catch (Exception) { }
// ---------- Sound ----------
Check(Audio.PlayCount("match") > 0 && Audio.PlayCount("level up") > 0 && Audio.PlayCount("tick") > 0,
    $"closing a wire matches, a solved board levels up, wires tick as they grow ({Audio.PlayCount("match")} matches, {Audio.PlayCount("level up")} solves)");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Reset()
    {
        Array.Clear(pixels);
        OffScreen = 0;
    }
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color;
        else OffScreen++;
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            SetPixel(x + i, y + j, fillColor ?? color);
    }

    public double Brightness
    {
        get
        {
            long sum = 0;
            foreach (var c in pixels) sum += Math.Max(c.R, Math.Max(c.G, c.B));
            return sum / 4096.0;
        }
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
    public JoystickDirection ReadJoystick() => JoystickDirection.None;
    public Buttons ReadButtons() => Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => (Red, Green, Blue, Yellow) = (red, green, blue, yellow);
}

/// <summary>
/// Plays one seat through the stick and buttons. On the picker it steers to its row and presses
/// Green. In play it picks the next wire that isn't laid, walks the cursor to one of its jacks,
/// holds Green and steers along the wire's known route, then lets go. Each push of the stick is
/// held for one frame and let go for one, so every push is one move. <see cref="Every"/> slows it.
/// </summary>
class Bot : IPlayerConsole
{
    private readonly PatchbayGame game;
    private readonly int player;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    private int target = -1;
    private int[] route = Array.Empty<int>();
    private int hintsThisBoard;
    private int boardKey = -1;
    public int PickRow;
    public int Every = 1;
    public int HintsPerBoard;
    public int HintsUsed;
    public int StopAfterBoards = int.MaxValue;
    public bool Idle;

    public Bot(PatchbayGame game, int player)
    {
        this.game = game;
        this.player = player;
    }

    public JoystickDirection ReadJoystick()
    {
        frame++;
        if (frame % (2 * Every) == 0) Decide();
        else if (frame % (2 * Every) == 1)
        {
            stick = JoystickDirection.None;
            buttons &= Buttons.Green;
            if (buttons == Buttons.Green && game.Drawing(player) < 0 && game.Phase == PatchbayPhase.Play) buttons = Buttons.None;
        }
        return stick;
    }

    public Buttons ReadButtons() => buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private void Decide()
    {
        stick = JoystickDirection.None;
        Idle = false;
        if (game.Phase == PatchbayPhase.Pick)
        {
            buttons = Buttons.None;
            if (game.PickRow != PickRow) stick = PickRow > game.PickRow ? JoystickDirection.Down : JoystickDirection.Up;
            else buttons = Buttons.Green;
            return;
        }
        if (game.Phase != PatchbayPhase.Play)
        {
            buttons = Buttons.None;
            target = -1;
            return;
        }
        if (game.BoardsSolved >= StopAfterBoards)
        {
            buttons = Buttons.None;
            Idle = true;
            return;
        }
        var w = game.Work(player);
        var key = w.Board.Seed;
        if (key != boardKey)
        {
            boardKey = key;
            hintsThisBoard = 0;
            target = -1;
        }
        if (hintsThisBoard < HintsPerBoard && w.FirstOffRoute() >= 0)
        {
            hintsThisBoard++;
            HintsUsed++;
            buttons = Buttons.Blue;
            target = -1;
            return;
        }

        var drawing = game.Drawing(player);
        if (target >= 0 && (drawing < 0 && OnRoute(w, target) || game.Mode == PatchbayMode.Claim && w.Closed(target)))
            target = -1;
        if (target < 0)
        {
            buttons = Buttons.None;
            target = PickWire(w);
            if (target < 0)
            {
                Idle = true;
                return;
            }
            var r = w.Board.Wires[target].Route;
            var c = game.CursorCell(player);
            route = Dist(w.Board, c, r[0]) <= Dist(w.Board, c, r[^1]) ? r : r.Reverse().ToArray();
        }

        var cursor = game.CursorCell(player);
        if (drawing != target)
        {
            if (drawing >= 0 || buttons.HasFlag(Buttons.Green))
            {
                buttons = Buttons.None;  // Let go before walking to the next jack.
                return;
            }
            if (cursor != route[0])
            {
                Step(w.Board, cursor, route[0]);
                return;
            }
            buttons = Buttons.Green;
            return;
        }

        buttons = Buttons.Green;
        if (w.Closed(target) && OnRoute(w, target))
        {
            buttons = Buttons.None;
            target = -1;
            return;
        }
        var at = Array.IndexOf(route, cursor);
        if (at < 0 || at + 1 >= route.Length)
        {
            buttons = Buttons.None;
            target = -1;
            return;
        }
        Step(w.Board, cursor, route[at + 1]);
    }

    private int PickWire(Patchwork w)
    {
        var rival = game.Mode == PatchbayMode.Claim ? game.Drawing(3 - player) : -1;
        var order = Enumerable.Range(0, w.Board.Wires.Count);
        if (game.Mode == PatchbayMode.Claim && player == 2) order = order.Reverse();
        foreach (var i in order)
        {
            if (i == rival) continue;
            if (game.Mode == PatchbayMode.Claim ? w.Closed(i) : OnRoute(w, i)) continue;
            return i;
        }
        return -1;
    }

    private static bool OnRoute(Patchwork w, int wire)
    {
        var r = w.Board.Wires[wire].Route;
        var p = w.Path(wire);
        return p.Count == r.Length && (p.SequenceEqual(r) || p.SequenceEqual(r.Reverse()));
    }

    private static int Dist(PatchBoard b, int a, int c) => Math.Abs(b.X(a) - b.X(c)) + Math.Abs(b.Y(a) - b.Y(c));

    private void Step(PatchBoard b, int from, int to)
    {
        int dx = Math.Sign(b.X(to) - b.X(from)), dy = Math.Sign(b.Y(to) - b.Y(from));
        if (dx != 0) dy = 0;
        if (game.Inverted(player)) (dx, dy) = (-dx, -dy);
        stick = dx < 0 ? JoystickDirection.Left : dx > 0 ? JoystickDirection.Right : dy < 0 ? JoystickDirection.Up : dy > 0 ? JoystickDirection.Down : JoystickDirection.None;
    }
}
