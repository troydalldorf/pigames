// Headless checks for Chess, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/ChessSim [games]
// Proves the move generator with perft counts, checks the rules and every Mate Rush puzzle, measures
// the computer, then plays whole games of every mode through the controllers (player 2's stick
// turned round, as on the box). Fails loudly if anything throws, draws off the screen, stalls or
// ends wrongly. CHESS_SNAP=<folder> saves frames as PPM images.
using System.Diagnostics;
using System.Drawing;
using Chess;
using Chess.Rules;
using Core;
using Core.Sounds;
using Core.Display;

var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 3;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- The move generator: perft counts from well-known test positions ----------
foreach (var (fen, depth, nodes) in new (string, int, long)[]
         {
             (Position.StartFen, 4, 197_281),
             ("r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1", 3, 97_862),
             ("8/2p5/3p4/KP5r/1R3p1k/8/4P1P1/8 w - - 0 1", 4, 43_238),
             ("r3k2r/Pppp1ppp/1b3nbN/nP6/BBP1P3/q4N2/Pp1P2PP/R2Q1RK1 w kq - 0 1", 3, 9_467),
             ("rnbq1k1r/pp1Pbppp/2p5/8/2B5/8/PPP1NnPP/RNBQK2R w KQ - 1 8", 3, 62_379),
         })
{
    var p = new Position(fen);
    var got = p.Perft(depth);
    Check(got == nodes && p.ToFen() == new Position(fen).ToFen() && p.Hash == p.ComputeHash(),
        $"perft {depth} = {got:N0} (want {nodes:N0}) and the position is restored: {fen.Split(' ')[0]}");
}

// ---------- Rules ----------
{
    var p = new Position();
    foreach (var m in "f2f3 e7e5 g2g4 d8h4".Split(' ')) p.Make(p.ParseUci(m)!.Value);
    Check(p.Status() == Outcome.Checkmate, "fool's mate is checkmate");

    p = new Position("7k/5Q2/6K1/8/8/8/8/8 b - - 0 1");
    Check(p.Status() == Outcome.Stalemate, "a king with no move and no check is stalemate");

    p = new Position("4k3/8/8/8/8/8/8/R3K2R w KQ - 99 80");
    p.Make(p.ParseUci("a1a2")!.Value);
    Check(p.Status() == Outcome.FiftyMoves, "the 50-move rule ends the game");

    p = new Position();
    foreach (var m in "g1f3 g8f6 f3g1 f6g8 g1f3 g8f6 f3g1 f6g8".Split(' ')) p.Make(p.ParseUci(m)!.Value);
    Check(p.Status() == Outcome.Repetition, "the same position three times is a draw");
    Check(new Position("8/8/4k3/8/8/2N5/8/4K3 w - - 0 1").Status() == Outcome.Material, "a king and knight can't mate: draw");

    p = new Position("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1");
    Check(p.ParseUci("e1g1") != null && p.ParseUci("e1c1") != null, "both castles are allowed when the way is clear");
    p = new Position("r3k2r/8/8/4r3/8/8/8/R3K2R w KQkq - 0 1");
    Check(p.ParseUci("e1g1") == null && p.ParseUci("e1c1") == null, "no castling out of check");
    p = new Position("r3k2r/8/8/8/8/8/6r1/R3K2R w KQkq - 0 1");
    Check(p.ParseUci("e1g1") == null && p.ParseUci("e1c1") != null, "no castling across an attacked square");
    p.Make(p.ParseUci("e1c1")!.Value);
    Check(p.Board[Sq.Parse("d1")] == P.Rook && p.Board[Sq.Parse("c1")] == P.King && (p.Castling & 3) == 0, "castling moves the rook and uses up the rights");

    p = new Position("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 2");
    var ep = p.ParseUci("e5d6");
    Check(ep != null, "en passant is offered right after the double step");
    p.Make(ep!.Value);
    Check(p.Board[Sq.Parse("d5")] == 0 && p.Board[Sq.Parse("d6")] == P.Pawn, "en passant removes the passed pawn");

    p = new Position("8/4P1k1/8/8/8/8/8/4K3 w - - 0 1");
    var promos = p.LegalMoves().Where(m => m.From == Sq.Parse("e7")).Select(m => m.Promo).OrderBy(x => x).ToList();
    Check(promos.SequenceEqual(new[] { P.Knight, P.Bishop, P.Rook, P.Queen }), "a pawn can promote to any of four pieces");

    p = new Position();
    foreach (var m in "e2e4 e7e5 g1f3".Split(' ')) p.Make(p.ParseUci(m)!.Value);
    var c = p.Clone();
    Check(c.Ply == 3 && c.Hash == p.Hash && c.ToFen() == p.ToFen(), "a copy for the computer keeps the game's history");
    Check(Puzzles.MirrorFen("4k3/8/8/8/8/8/4P3/4K3 w K - 0 1") == "4k3/4p3/8/8/8/8/8/4K3 b k - 0 1" && Puzzles.MirrorUci("e7e8q") == "e2e1q",
        "a puzzle for black turns into the same puzzle for white");
}

// ---------- Every puzzle replays legally, with the player as white, and mates end in mate ----------
{
    var all = Puzzles.All;
    var bad = new List<string>();
    foreach (var pz in all)
    {
        var p = new Position(pz.Setup);
        if (p.Side != P.Black) { bad.Add(pz.Id + " opponent isn't black"); continue; }
        var ok = true;
        foreach (var uci in pz.Moves)
        {
            var m = p.ParseUci(uci);
            if (m == null) { bad.Add($"{pz.Id} illegal {uci}"); ok = false; break; }
            p.Make(m.Value);
        }
        if (ok && pz.Tier <= 2 && p.Status() != Outcome.Checkmate) bad.Add(pz.Id + " doesn't end in mate");
    }
    Check(bad.Count == 0, $"all {all.Count} puzzles replay legally with the player as white ({string.Join(", ", bad.Take(5))})");
    var tiers = all.GroupBy(p => p.Tier).OrderBy(g => g.Key).Select(g => $"tier {g.Key}: {g.Count()}");
    Check(all.Count >= 600, $"at least 600 puzzles ({string.Join(", ", tiers)})");
}

// ---------- The computer ----------
{
    var ai = new ChessAi(Strength.Normal, new Random(1));
    var p = new Position("6k1/5ppp/8/8/8/8/8/R5K1 w - - 0 1");
    Check(ai.Choose(p)?.Uci == "a1a8", "the computer finds a back-rank mate");
    var hard = new ChessAi(Strength.Hard, new Random(1), budgetMs: 1500);
    p = new Position("r1bqkb1r/pppp1ppp/2n2n2/4p2Q/2B1P3/8/PPPP1PPP/RNB1K1NR w KQkq - 4 4");
    Check(hard.Choose(p)?.Uci == "h5f7", "the computer finds scholar's mate");
    p = new Position("r1b1kbnr/pppp1ppp/2n5/4p3/2B1P2q/5Q2/PPPP1PPP/RNB1K1NR w KQkq - 0 1");
    var defend = hard.Choose(p);
    p.Make(defend!.Value);
    Check(!p.LegalMoves().Any(m => { p.Make(m); var mate = p.Status() == Outcome.Checkmate; p.Unmake(); return mate; }), $"the computer defends against a mate threat ({defend})");

    // Speed: how deep Normal gets in its second (the Pi is slower than this Mac, perhaps 3x).
    var normal = new ChessAi(Strength.Normal, new Random(2));
    p = new Position("r2q1rk1/ppp2ppp/2np1n2/2b1p1B1/2B1P1b1/2NP1N2/PPP2PPP/R2Q1RK1 w - - 0 8");
    var sw = Stopwatch.StartNew();
    normal.Choose(p);
    Check(sw.ElapsedMilliseconds < 1400, $"Normal answers within its second ({sw.ElapsedMilliseconds} ms, depth {normal.LastDepth}, {normal.LastNodes:N0} nodes)");

    // Strength: each level against random moves, and Hard against Easy.
    int RandomGame(Strength s, int seed)
    {
        var rng = new Random(seed);
        var comp = new ChessAi(s, new Random(seed), budgetMs: 120);
        var g = new Position();
        while (g.Status() == Outcome.None && g.Ply < 240)
        {
            var moves = g.LegalMoves();
            g.Make(g.Side == P.Black ? comp.Choose(g)!.Value : moves[rng.Next(moves.Count)]);
        }
        return g.Status() == Outcome.Checkmate ? (g.Side == P.White ? 2 : 1) : 0;
    }
    foreach (var s in new[] { Strength.Easy, Strength.Normal })
    {
        var wins = Enumerable.Range(0, 4).Count(i => RandomGame(s, i) == 2);
        Check(wins >= 3, $"{s} beats random moves ({wins} of 4)");
    }
    int hardWins = 0, easyWins = 0;
    for (var i = 0; i < 2; i++)
    {
        var easy = new ChessAi(Strength.Easy, new Random(i), budgetMs: 60);
        var strong = new ChessAi(Strength.Hard, new Random(i), budgetMs: 150);
        var g = new Position();
        var hardIs = i % 2;
        while (g.Status() == Outcome.None && g.Ply < 240) g.Make((g.Side == hardIs ? strong : easy).Choose(g)!.Value);
        if (g.Status() == Outcome.Checkmate) { if (g.Side != hardIs) hardWins++; else easyWins++; }
    }
    Check(hardWins > easyWins, $"Hard beats Easy ({hardWins}-{easyWins})");
}

// ---------- The clock ----------
{
    double clock = 0;
    var game = new ChessGame(ChessMode.Classic2P, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Steps;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Steps - at33 * 2) <= 2, $"steps follow the clock ({at33}, then {game.Steps - at33})");
}

// ---------- The strength chooser, through the controller ----------
{
    double clock = 0;
    var game = new ChessGame(ChessMode.Classic1P, () => clock);
    var pad = new Scripted();
    Check(game.Picking, "1P opens on the strength chooser");
    void Run(int frames) { for (var i = 0; i < frames; i++) { clock += 33; game.HandleInput(pad); game.Update(); game.Draw(new CheckingDisplay()); } }
    pad.Stick = JoystickDirection.Down; Run(3); pad.Stick = JoystickDirection.None; Run(3);
    Snap(game, "picker");
    pad.Buttons = Buttons.Green; Run(3); pad.Buttons = Buttons.None; Run(40);
    Check(game.Strength == Strength.Hard && game.Playing, $"down then Green picks Hard and starts ({game.Strength})");
}

// ---------- Promotion, through the controller ----------
{
    double clock = 0;
    var game = new ChessGame(ChessMode.Classic2P, () => clock, startFen: "8/4P1k1/8/8/8/8/8/4K3 w - - 0 1");
    var pad = new Scripted();
    void Run(int frames) { for (var i = 0; i < frames; i++) { clock += 33; game.HandleInput(pad); game.Update(); } }
    void Press(Buttons b) { pad.Buttons = b; Run(2); pad.Buttons = Buttons.None; Run(2); }
    void Push(JoystickDirection d) { pad.Stick = d; Run(2); pad.Stick = JoystickDirection.None; Run(2); }
    Run(40);
    // The cursor starts on e2; walk it up to e7 and pick up the pawn, then up to e8.
    for (var i = 0; i < 5; i++) Push(JoystickDirection.Up);
    Press(Buttons.Green);
    Push(JoystickDirection.Up);
    Press(Buttons.Green);
    Check(game.Choosing(1), "a pawn reaching the end opens the chooser");
    Snap(game, "promotion");
    Push(JoystickDirection.Right);
    Push(JoystickDirection.Right);
    Push(JoystickDirection.Right);
    Press(Buttons.Green);
    Run(10);
    Check(game.Position.Board[Sq.Parse("e8")] == P.Knight, $"right three times picks the knight ({game.Position.Board[Sq.Parse("e8")]})");
}

// ---------- Rush speeds up when nobody captures for 45 seconds ----------
{
    double clock = 0;
    var game = new ChessGame(ChessMode.Rush2P, () => clock);
    var idle = new Scripted();
    for (var i = 0; i < 30 * 44; i++) { clock += 33.3; game.HandleInput(idle); game.Handle2PInput(idle); game.Update(); }
    var before = game.SpeedUp;
    for (var i = 0; i < 30 * 3; i++) { clock += 33.3; game.HandleInput(idle); game.Handle2PInput(idle); game.Update(); }
    Check(!before && game.SpeedUp && game.Cooldown == ChessGame.CooldownSteps / 2, $"cooldowns halve after 45 s without a capture ({game.Cooldown} steps)");
}

// ---------- Whole games through the controllers ----------
var snapDir = Environment.GetEnvironmentVariable("CHESS_SNAP");
var runs = new List<(ChessMode Mode, Strength Strength, int Seed)>();
for (var i = 0; i < games; i++)
{
    runs.Add((ChessMode.Classic2P, Strength.Normal, i));
    runs.Add((ChessMode.Rush2P, Strength.Normal, i));
    runs.Add((ChessMode.Rush1P, (Strength)(i % 3), i));
    runs.Add((ChessMode.MateRush, Strength.Normal, i));
}
runs.Add((ChessMode.Classic1P, Strength.Easy, 7));

var rushComputerWins = 0;
var rushComputerGames = 0;
foreach (var (mode, strength, seed) in runs)
{
    var clock = 0.0;
    var game = mode == ChessMode.MateRush ? new MateRushGame(() => clock, new Random(seed)) : new ChessGame(mode, () => clock, new Random(seed), strength);
    var pilots = new[] { null!, new Autopilot(game, 1, new Random(seed + 10)), new Autopilot(game, 2, new Random(seed + 20)) };
    var display = new CheckingDisplay();
    var pixels = new PixelDisplay();
    int frames = 0, idle = 0, lastMoves = 0, maxIdle = 0, brightest = 0;
    var cap = mode == ChessMode.Classic1P ? 30 * 60 * 6 : 30 * 60 * 30;
    var name = $"{mode} {(mode is ChessMode.Rush1P or ChessMode.Classic1P ? strength + " " : "")}#{seed}";
    while (game.State == GameOverState.None && frames < cap)
    {
        while (game.ComputerThinking) Thread.Sleep(1);
        clock += 33 + frames % 4 * 3;
        game.HandleInput(pilots[1]);
        game.Handle2PInput(pilots[2]);
        game.Update();
        game.Draw(display);
        frames++;
        if (game.MovesMade == lastMoves) idle++; else idle = 0;
        maxIdle = Math.Max(maxIdle, idle);
        lastMoves = game.MovesMade;
        if (frames % 150 == 0)
        {
            pixels.Clear();
            game.Draw(pixels);
            brightest = Math.Max(brightest, pixels.Brightness());
            if (snapDir != null && seed == 0 && frames % 600 == 0) pixels.Save(Path.Combine(snapDir, $"{mode}-{frames:00000}.ppm"));
        }
        if (mode == ChessMode.Classic1P && game.Position.Ply >= 60) break;
        if (idle > 30 * 90) break;
    }
    if (snapDir != null && seed == 0)
    {
        pixels.Clear();
        game.Draw(pixels);
        pixels.Save(Path.Combine(snapDir, $"{mode}-end.ppm"));
    }
    var minutes = frames * 37.5 / 1000 / 60;
    var detail = mode switch
    {
        ChessMode.MateRush => $"score {((MateRushGame)game).FinalScore}, solved {game.Solved}, missed {game.Missed}, skipped {game.Skipped}",
        ChessMode.Classic1P or ChessMode.Classic2P => $"{game.Position.Ply} plies, {game.FinaleTitle} {game.ClassicOutcome}",
        _ => $"{game.MovesMade} moves, {game.FinaleTitle}, winner {game.Winner}, speed-up {game.SpeedUp}",
    };
    Console.WriteLine($"     {name}: {game.State} after {minutes:0.0} min; {detail}");
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
    Check(idle <= 30 * 90, $"{name}: never stalls (longest wait {maxIdle / 30} s)");
    Check(brightest < 26, $"{name}: frames stay dim (brightest {brightest}% of full white)");
    switch (mode)
    {
        case ChessMode.Classic1P:
            Check(game.Position.Ply >= 60 || game.State != GameOverState.None, $"{name}: player and computer trade moves ({game.Position.Ply} plies)");
            break;
        case ChessMode.Classic2P:
            Check(game.State != GameOverState.None && game.ClassicOutcome != Outcome.None, $"{name}: ends by the rules");
            Check(pilots[1].Presses > 0 && pilots[2].Presses > 0, $"{name}: both seats played through their controllers");
            break;
        case ChessMode.Rush1P or ChessMode.Rush2P:
            Check(game.State != GameOverState.None, $"{name}: someone takes a king (or only kings are left)");
            if (mode == ChessMode.Rush1P) { rushComputerGames++; if (game.Winner == 2) rushComputerWins++; }
            break;
        case ChessMode.MateRush:
            Check(game.State == GameOverState.ScoreComplete && game.Solved > 0 && game.Missed > 0, $"{name}: the clock runs out after some solves and misses");
            break;
    }
}
Check(rushComputerWins * 3 >= rushComputerGames * 2, $"the Rush computer beats a random player ({rushComputerWins} of {rushComputerGames})");

Check(Audio.PlayCount("place") > 0 && Audio.PlayCount("tick") > 0, "chess plays piece and cursor sounds");
Check(Audio.PlayCount("hit") > 0, "chess plays a capture sound");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

static void Snap(ChessGame game, string name)
{
    var dir = Environment.GetEnvironmentVariable("CHESS_SNAP");
    if (dir == null) return;
    var pixels = new PixelDisplay();
    game.Draw(pixels);
    pixels.Save(Path.Combine(dir, name + ".ppm"));
}

class Scripted : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Buttons;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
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

    /// <summary>The frame's total light as a percentage of every LED at full white.</summary>
    public int Brightness()
    {
        long sum = 0;
        foreach (var c in pixels) sum += c.R + c.G + c.B;
        return (int)(sum * 100 / (64L * 64 * 765));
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
/// Plays one seat like a person: picks a move (a random legal one; in Mate Rush usually the
/// solution, sometimes a wrong move or a skip), walks the cursor to the piece, presses Green,
/// walks to the target and presses Green again. Holds each input two frames and lets go for two.
/// Player 2's stick is turned round by the game, so this pushes the opposite way to move on screen.
/// </summary>
class Autopilot : IPlayerConsole
{
    private readonly ChessGame game;
    private readonly int player;
    private readonly Random random;
    private Move? plan;
    private int frame;
    private JoystickDirection stick;
    private Buttons buttons;
    public int Presses;

    public Autopilot(ChessGame game, int player, Random random)
    {
        this.game = game;
        this.player = player;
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
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private void Press(Buttons b)
    {
        buttons = b;
        Presses++;
    }

    private void Decide()
    {
        stick = JoystickDirection.None;
        buttons = Buttons.None;
        if (game.Choosing(player))
        {
            if (random.NextDouble() < 0.3) stick = JoystickDirection.Right;
            else Press(Buttons.Green);
            return;
        }
        if (!game.CanAct(player)) { plan = null; return; }
        var pos = game.Position;
        var colour = player - 1;
        if (plan is { } p && (pos.Board[p.From] == 0 || P.ColourOf(pos.Board[p.From]) != colour) && game.Held(player) != p.From) plan = null;
        if (plan == null)
        {
            if (game.Mode == ChessMode.MateRush)
            {
                var r = random.NextDouble();
                if (r < 0.04) { Press(Buttons.Blue); return; }
                var legal = pos.LegalMoves();
                plan = r < 0.75 ? pos.ParseUci(game.ExpectedMove!) : legal[random.Next(legal.Count)];
            }
            else if (game.Mode is ChessMode.Rush1P or ChessMode.Rush2P)
            {
                var moves = new List<Move>();
                pos.Generate(moves, colour, special: false);
                moves = moves.Where(m => game.Ready(m.From) && (m.Promo == 0 || m.Promo == P.Queen)).ToList();
                if (moves.Count == 0) return;
                // Take a king when one is there to take; otherwise anything.
                plan = moves.FirstOrDefault(m => P.Type(pos.Board[m.To]) == P.King, moves[random.Next(moves.Count)]);
            }
            else
            {
                var legal = pos.LegalMoves();
                if (legal.Count == 0) return;
                plan = legal[random.Next(legal.Count)];
            }
            if (random.NextDouble() < 0.05) { Press(Buttons.Green); return; } // A wrong press now and then.
        }
        var target = game.Held(player) == plan!.Value.From ? plan.Value.To : plan.Value.From;
        var cursor = game.Cursor(player);
        if (cursor == target)
        {
            Press(Buttons.Green);
            if (target == plan.Value.To) plan = null;
            return;
        }
        var dx = Math.Sign(Sq.X(target) - Sq.X(cursor));
        var dy = Math.Sign(Sq.Y(target) - Sq.Y(cursor));
        if (player == 2) { dx = -dx; dy = -dy; }
        stick = (dx > 0 ? JoystickDirection.Right : dx < 0 ? JoystickDirection.Left : 0)
                | (dy > 0 ? JoystickDirection.Down : dy < 0 ? JoystickDirection.Up : 0);
    }
}
