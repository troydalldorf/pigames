// Checks the game-over screen: what each ending says for who was playing, which modes count as
// solo, versus, co-op or against the computer, how the buttons arm and light, and that it draws
// on the panel. Renders a contact sheet of every kind of result to PNG for a look by eye.
//
//   dotnet run --project tests/GameOverSim [output-folder]

using System.Drawing;
using System.IO.Compression;
using All;
using Core;
using Core.Display;
using Core.Fonts;
using Core.Runner.RunnerElements;
using Core.Scores;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var output = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "out");
Directory.CreateDirectory(output);
// Keep the sim's high-score tables out of the real ones.
var data = Path.Combine(Path.GetTempPath(), "gameoversim-" + Guid.NewGuid().ToString("N")[..8]);
Environment.SetEnvironmentVariable("PIGAMES_DATA", data);

// The fireworks follow a clock; here it moves on 50 ms each time it's read (once per frame).
static Func<double> SimClock()
{
    var ms = 0.0;
    return () => ms += 50;
}

var allStates = Enum.GetValues<GameOverState>().Where(s => s != GameOverState.None).ToArray();

// ---- What an ending means

Console.WriteLine("-- Results");
foreach (var play in new[] { PlayStyle.Solo, PlayStyle.Coop })
    Check(allStates.All(s => GameResult.For(s, play).Kind != ResultKind.Lose && GameResult.For(s, play).Line2 != "LOSE"),
        $"{play}: no ending ever says lose");
Check(GameResult.For(GameOverState.EndOfGame, PlayStyle.Solo).Kind == ResultKind.Over, "solo end of game is game over");
Check(GameResult.For(GameOverState.ScoreComplete, PlayStyle.Solo).Kind == ResultKind.Over, "solo score complete is game over");
Check(GameResult.For(GameOverState.Player1Wins, PlayStyle.Solo).Kind == ResultKind.Win, "solo clear is a win");
Check(GameResult.For(GameOverState.TeamWins, PlayStyle.Coop).Kind == ResultKind.TeamWin, "co-op team win");
Check(GameResult.For(GameOverState.ScoreComplete, PlayStyle.Coop).Kind == ResultKind.Over, "co-op run that ends is game over");
Check(GameResult.For(GameOverState.Player1Wins, PlayStyle.VsComputer).Kind == ResultKind.Win, "beating the computer is a win");
Check(GameResult.For(GameOverState.Player2Wins, PlayStyle.VsComputer).Kind == ResultKind.Lose, "the computer winning is a loss");
Check(GameResult.For(GameOverState.EndOfGame, PlayStyle.VsComputer).Kind == ResultKind.Lose, "checkers' computer win (end of game) is a loss");
Check(GameResult.For(GameOverState.Draw, PlayStyle.VsComputer).Kind == ResultKind.Draw, "draw with the computer");
Check(GameResult.For(GameOverState.Player1Wins, PlayStyle.Versus) is { Kind: ResultKind.PlayerWins, Winner: 1 }, "versus: P1 wins");
Check(GameResult.For(GameOverState.Player2Wins, PlayStyle.Versus) is { Kind: ResultKind.PlayerWins, Winner: 2 }, "versus: P2 wins");
Check(GameResult.For(GameOverState.Draw, PlayStyle.Versus).Kind == ResultKind.Draw, "versus: draw");
Check(GameResult.For(GameOverState.ScoreComplete, PlayStyle.Versus).Kind == ResultKind.Over, "versus with no winner is game over");
foreach (var play in Enum.GetValues<PlayStyle>())
foreach (var s in allStates)
{
    var r = GameResult.For(s, play);
    var fits = TinyFont.Width(r.Line2, 3) <= 62 && (r.Line1 == null || TinyFont.Width(r.Line1, 3) <= 62) && TinyFont.Width(r.Caption) <= 64;
    if (!fits) Check(false, $"{play} {s}: '{r.Line1} {r.Line2}' / '{r.Caption}' fits the panel");
}
Check(true, "every headline and caption fits the panel");

// ---- Who plays each mode

Console.WriteLine("-- Catalog");
var catalog = Catalog.Build(new PanelFont());
var modes = catalog.SelectMany(g => g.Modes).ToList();
PlayStyle PlayOf(string game, string label) => catalog.Single(g => g.Name == game).Modes.Single(m => m.Label == label).Play;
Check(PlayOf("Othello", "1P") == PlayStyle.VsComputer, "Othello 1P is against the computer");
Check(PlayOf("Checkers", "1P") == PlayStyle.VsComputer, "Checkers 1P is against the computer");
Check(PlayOf("Bomber Man", "1P") == PlayStyle.VsComputer, "Bomber Man 1P is against the computer");
Check(PlayOf("Tetris", "1P") == PlayStyle.Solo && PlayOf("Tetris", "BLITZ") == PlayStyle.Solo, "Tetris 1P and Blitz are solo");
Check(PlayOf("Breakout", "CO-OP") == PlayStyle.Coop, "Breakout co-op is co-op");
Check(PlayOf("Brinepop", "CO-OP") == PlayStyle.Coop, "Brinepop co-op is co-op");
Check(PlayOf("Breakout", "2P") == PlayStyle.Versus, "Breakout 2P is versus");
Check(PlayOf("Lanternfall", "RELAY") == PlayStyle.Versus, "Lanternfall relay is versus");
Check(PlayOf("Loosestone", "RACE") == PlayStyle.Versus, "Loosestone race is versus");
Check(PlayOf("Pairs", "CPU") == PlayStyle.VsComputer, "Pairs CPU is against the computer");
Check(PlayOf("Chess", "1P") == PlayStyle.VsComputer && PlayOf("Chess", "MATE") == PlayStyle.Solo, "Chess 1P is against the computer; Mate Rush is solo");
Check(PlayOf("Blackjack", "1P") == PlayStyle.Solo, "Blackjack is a solo run (it always ends in a plain game over)");
Check(PlayOf("Poker", "TEXAS") == PlayStyle.Solo && PlayOf("Poker", "DRAW") == PlayStyle.Solo, "Poker runs are solo");
Check(PlayOf("Dead Man's Dice", "1P") == PlayStyle.VsComputer, "Dead Man's Dice is against the computer");
Check(modes.All(m => Enum.IsDefined(m.Play)), "every mode has a play style");
foreach (var group in modes.GroupBy(m => m.Play).OrderBy(g => g.Key))
    Console.WriteLine($"     {group.Key}: {group.Count()} modes");

// ---- Buttons and lights

Console.WriteLine("-- Buttons");
{
    var screen = new PlayableGameOverElement(null, SimClock());
    var one = new FakeConsole { Held = Buttons.Green | Buttons.Red };
    var two = new FakeConsole();
    screen.Begin(new Scene(), GameOverState.Player2Wins, PlayStyle.Versus, "Pulse Pong");
    var winnerChased = false;
    var loserLit = false;
    for (var f = 0; f < 31; f++)
    {
        screen.HandleInput(one);
        screen.Handle2PInput(two);
        screen.Update();
        winnerChased |= two.Blue || two.Yellow;
        loserLit |= one.Blue || one.Yellow;
    }
    Check(winnerChased && !loserLit, "the winner's buttons chase round while the result lands; the loser's stay dark");
    Check(screen.GameOverAction == GameOverAction.None, "buttons held through the ending do nothing at first");
    for (var f = 0; f < 20; f++) { screen.HandleInput(one); screen.Handle2PInput(two); screen.Update(); }
    Check(screen.GameOverAction == GameOverAction.None, "a button still held from the game doesn't choose once the choices are up");
    var writes = one.LightWrites;
    for (var f = 0; f < 40; f++) { screen.HandleInput(one); screen.Handle2PInput(two); screen.Update(); }
    Check(one.LightWrites - writes <= 6, $"lights are only written when they change ({one.LightWrites - writes} writes in 40 frames)");
    Check(one.Green != one.Red, "green and red take turns once the choices are up");
    two.Held = Buttons.Red;
    for (var f = 0; f < 10 && screen.GameOverAction == GameOverAction.None; f++) { screen.HandleInput(one); screen.Handle2PInput(two); screen.Update(); }
    Check(screen.GameOverAction == GameOverAction.Exit, "player two can pick the menu");

    screen.Begin(new Scene(), GameOverState.EndOfGame, PlayStyle.Solo, "Tetris");
    one.Held = Buttons.None;
    for (var f = 0; f < 40; f++) { screen.HandleInput(one); screen.Update(); }
    one.Held = Buttons.Green;
    for (var f = 0; f < 10 && screen.GameOverAction == GameOverAction.None; f++) { screen.HandleInput(one); screen.Update(); }
    Check(screen.GameOverAction == GameOverAction.PlayAgain, "green plays again");
    Check(screen.State == GameOverState.EndOfGame, "the screen reports done once a choice is made");
}

// ---- Drawing

Console.WriteLine("-- Drawing");
{
    var screen = new PlayableGameOverElement(null, SimClock());
    foreach (var play in Enum.GetValues<PlayStyle>())
    foreach (var s in allStates)
    {
        var panel = new CheckingDisplay();
        screen.Begin(new Scene(), s, play, "Root Beer Tapper");
        for (var f = 0; f < 240; f++) { screen.Update(); screen.Draw(panel); }
        if (panel.OffScreen > 0) Check(false, $"{play} {s} draws off the panel ({panel.OffScreen} pixels)");
    }
    Check(true, "every result draws inside the panel for eight seconds");

    var broken = new PixelDisplay();
    screen.Begin(new BrokenScene(), GameOverState.EndOfGame, PlayStyle.Solo, "Asteroid");
    for (var f = 0; f < 40; f++) { screen.Update(); screen.Draw(broken); }
    Check(broken.Lit > 50, "a game that can't be drawn again still gets its result, on black");

    var noGame = new PixelDisplay();
    screen.Apply(GameOverState.EndOfGame);
    for (var f = 0; f < 40; f++) { screen.Update(); screen.Draw(noGame); }
    Check(noGame.Lit > 50 && screen.Result.Kind == ResultKind.Over, "the old Apply() still works, and says game over");
}

// ---- Scores

Console.WriteLine("-- Scores");
{
    HighScoreTable.Load("sim-best").Add("TRD", 9000);
    var screen = new PlayableGameOverElement(null, SimClock());
    var low = new Scene { Score = 4200, Key = "sim-best" };
    screen.Begin(low, GameOverState.EndOfGame, PlayStyle.Solo, "Tetris");
    var text = RunAndRead(screen, 120);
    Check(text.Contains("SCORE 4200") && text.Contains("BEST 9000"), "a solo score counts up and shows the best under it");

    HighScoreTable.Load("sim-new").Add("TRD", 12500);
    screen.Begin(new Scene { Score = 12500, Key = "sim-new" }, GameOverState.EndOfGame, PlayStyle.Solo, "Tetris");
    Check(RunAndRead(screen, 120).Contains("NEW BEST!"), "a score that tops the table says NEW BEST!");

    screen.Begin(new Scene { Score = 3000, Key = "sim-coop" }, GameOverState.ScoreComplete, PlayStyle.Coop, "Breakout");
    Check(RunAndRead(screen, 60).Contains("TEAM 3000"), "a co-op score is the team's");

    screen.Begin(new Scene { Score = 3000, Key = "sim-vs" }, GameOverState.Player1Wins, PlayStyle.Versus, "Breakout");
    var vs = RunAndRead(screen, 60);
    Check(!vs.Contains("SCORE") && vs.Contains("P2 LOSES"), "a versus result is about who won, not the score");
}

// ---- Fireworks

Console.WriteLine("-- Fireworks");
{
    int BurstsFor(GameOverState state, PlayStyle play, Scene scene)
    {
        var screen = new PlayableGameOverElement(null, SimClock());
        screen.Begin(scene, state, play, "Sim");
        for (var f = 0; f < 150; f++) { screen.Update(); screen.Draw(new CheckingDisplay()); }
        return screen.Fireworks.BurstCount;
    }
    var win = BurstsFor(GameOverState.Player2Wins, PlayStyle.Versus, new Scene());
    var loss = BurstsFor(GameOverState.Player2Wins, PlayStyle.VsComputer, new Scene());
    HighScoreTable.Load("sim-low").Add("TRD", 5000);
    var over = BurstsFor(GameOverState.EndOfGame, PlayStyle.Solo, new Scene { Score = 10, Key = "sim-low" });
    HighScoreTable.Load("sim-top").Add("TRD", 100);
    var best = BurstsFor(GameOverState.EndOfGame, PlayStyle.Solo, new Scene { Score = 500, Key = "sim-top" });
    Check(win >= 8, $"a win gets a volley and more rockets after it ({win} bursts in 150 frames)");
    Check(loss == 0 && over == 0, $"a loss and a plain game over get no fireworks ({loss}, {over})");
    Check(best >= 5, $"a new best gets fireworks ({best})");

    var board = new Leaderboard();
    HighScoreTable.Load("sim-board").Add("TRD", 100);
    board.Begin(new Scene { Score = 900, Key = "sim-board" });
    var panel = new CheckingDisplay();
    for (var f = 0; f < 80; f++) { board.Update(); board.Draw(panel); Thread.Sleep(15); }
    Check(board.Fireworks.BurstCount >= 3 && panel.OffScreen == 0, $"the high-score screen sends fireworks up behind the initials ({board.Fireworks.BurstCount} bursts)");
}

// ---- Contact sheet

var scenarios = new (string Name, GameOverState State, PlayStyle Play, string Title, int Score)[]
{
    ("solo-over-new-best", GameOverState.EndOfGame, PlayStyle.Solo, "Tetris", 12500),
    ("solo-win", GameOverState.Player1Wins, PlayStyle.Solo, "Brinepop", 0),
    ("cpu-win", GameOverState.Player1Wins, PlayStyle.VsComputer, "Othello", 0),
    ("cpu-lose", GameOverState.Player2Wins, PlayStyle.VsComputer, "Checkers", 0),
    ("versus-p2", GameOverState.Player2Wins, PlayStyle.Versus, "Pulse Pong", 0),
    ("versus-draw", GameOverState.Draw, PlayStyle.Versus, "Connect Four", 0),
    ("coop-win", GameOverState.TeamWins, PlayStyle.Coop, "Brinepop", 0),
    ("coop-over", GameOverState.ScoreComplete, PlayStyle.Coop, "Breakout", 3150),
};
int[] frames = { 4, 13, 21, 30, 60, 118 };
const int led = 5;
var sheet = new Color[frames.Length * (64 * led + 8), scenarios.Length * (64 * led + 8)];
for (var row = 0; row < scenarios.Length; row++)
{
    var sc = scenarios[row];
    var screen = new PlayableGameOverElement(null, SimClock());
    screen.Begin(new Scene { Score = sc.Score, Key = "sim-new" }, sc.State, sc.Play, sc.Title);
    var shot = 0;
    for (var f = 1; f <= frames[^1]; f++)
    {
        screen.Update();
        if (f != frames[shot]) continue;
        var panel = new PixelDisplay();
        screen.Draw(panel);
        panel.CopyTo(sheet, shot * (64 * led + 8), row * (64 * led + 8), led);
        var single = new Color[64 * 8, 64 * 8];
        panel.CopyTo(single, 0, 0, 8);
        if (shot == 4) Png.Save(Path.Combine(output, $"{sc.Name}.png"), single);
        shot++;
    }
}
Png.Save(Path.Combine(output, "contact-sheet.png"), sheet);
Console.WriteLine($"     sheet: {Path.Combine(output, "contact-sheet.png")}");

try { Directory.Delete(data, recursive: true); } catch (IOException) { }
Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
return failures == 0 ? 0 : 1;

// Runs the screen for some frames and returns every bit of text it drew along the way.
static string RunAndRead(PlayableGameOverElement screen, int frames)
{
    var reader = new TextCatcher();
    for (var f = 0; f < frames; f++)
    {
        screen.Update();
        reader.Clear();
        screen.Draw(reader);
        reader.Collect();
    }
    return string.Join("|", reader.Seen);
}

/// <summary>A stand-in for a finished game: a bright playfield to freeze behind the result.</summary>
sealed class Scene : IPlayableGameElement, IHighScoreGame
{
    public int Score { get; init; }
    public string Key { get; init; } = "sim";
    public string HighScoreKey => Key;
    public string HighScoreTitle => "SIM";
    public int FinalScore => Score;
    public GameOverState State => GameOverState.EndOfGame;
    public void HandleInput(IPlayerConsole player1Console) { }
    public void Update() { }

    public void Draw(IDisplay display)
    {
        Color[] colours = { Color.FromArgb(255, 77, 125), Color.FromArgb(63, 169, 255), Color.FromArgb(255, 210, 63), Color.FromArgb(34, 211, 166), Color.FromArgb(183, 123, 255) };
        for (var row = 0; row < 6; row++)
        for (var col = 0; col < 8; col++)
            if ((row * 3 + col * 5) % 7 != 0)
                display.DrawRectangle(col * 8 + 1, 8 + row * 4, 6, 3, colours[(row + col) % 5], colours[(row + col) % 5]);
        display.DrawRectangle(26, 58, 12, 2, Color.White, Color.White);
        display.DrawCircle(40, 44, 1, Color.White, Color.White);
        TinyFont.Draw(display, 1, 1, Color.White, "12500");
    }
}

sealed class BrokenScene : IPlayableGameElement
{
    public GameOverState State => GameOverState.EndOfGame;
    public void HandleInput(IPlayerConsole player1Console) { }
    public void Update() { }
    public void Draw(IDisplay display) => throw new InvalidCastException("needs the LED canvas");
}

sealed class FakeConsole : IPlayerConsole
{
    public Buttons Held;
    public bool Red, Green, Blue, Yellow;
    public int LightWrites;
    public JoystickDirection ReadJoystick() => JoystickDirection.None;
    public Buttons ReadButtons() => Held;
    public void LightButtons(bool red, bool green, bool blue, bool yellow)
    {
        (Red, Green, Blue, Yellow) = (red, green, blue, yellow);
        LightWrites++;
    }
}

sealed class PanelFont : IFontFactory, IFont
{
    public IFont GetFont(LedFontType fontType) => this;
    public void DrawText(IDisplay display, int x, int y, Color color, string text, int spacing = 0, bool vertical = false) =>
        TinyFont.Draw(display, x, y - TinyFont.CharHeight, color, text);
}

sealed class CheckingDisplay : IDisplay
{
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x < 0 || y < 0 || x > 63 || y > 63) OffScreen++; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { SetPixel(x - radius, y, color); SetPixel(x + radius, y, color); }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { SetPixel(x, y, color); SetPixel(x + width - 1, y + height - 1, color); }
}

/// <summary>Records text drawn with TinyFont by spotting it through a font that writes down what it draws.</summary>
sealed class TextCatcher : IDisplay
{
    public readonly HashSet<string> Seen = new();
    private readonly PixelDisplay pixels = new();
    public int Width => 64;
    public int Height => 64;
    public void Clear() => pixels.Clear();
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) => pixels.SetPixel(x, y, color);
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => pixels.DrawCircle(x, y, radius, color, fillColor);
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) => pixels.DrawLine(x0, y0, x1, y1, color);
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => pixels.DrawRectangle(x, y, width, height, color, fillColor);

    /// <summary>Reads the caption row (y 46) back by matching it against TinyFont renderings of candidate strings.</summary>
    public void Collect()
    {
        foreach (var candidate in Candidates())
        {
            var probe = new PixelDisplay();
            TinyFont.DrawCentered(probe, 32, 46, Color.White, candidate);
            if (pixels.SameShapeInRows(probe, 46, 51)) Seen.Add(candidate);
        }
    }

    private static IEnumerable<string> Candidates()
    {
        yield return "SCORE 4200";
        yield return "BEST 9000";
        yield return "NEW BEST!";
        yield return "TEAM 3000";
        yield return "SCORE 3000";
        yield return "P2 LOSES";
    }
}

sealed class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public int Lit { get; private set; }
    public void Clear() { Array.Clear(pixels); Lit = 0; }
    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color)
    {
        if (x is < 0 or >= 64 || y is < 0 or >= 64) return;
        if (pixels[x, y].ToArgb() == 0 && (color.R | color.G | color.B) != 0) Lit++;
        pixels[x, y] = color;
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var j = -radius; j <= radius; j++)
        for (var i = -radius; i <= radius; i++)
        {
            var d = i * i + j * j;
            if (d <= radius * radius && (fillColor.HasValue || d >= (radius - 1) * (radius - 1)))
                SetPixel(x + i, y + j, d >= (radius - 1) * (radius - 1) ? color : fillColor!.Value);
        }
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (var s = 0; s <= steps; s++)
        {
            var t = steps == 0 ? 0f : s / (float)steps;
            SetPixel((int)MathF.Round(x0 + t * (x1 - x0)), (int)MathF.Round(y0 + t * (y1 - y0)), color);
        }
    }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
        {
            var edge = i == 0 || j == 0 || i == width - 1 || j == height - 1;
            if (edge) SetPixel(x + i, y + j, color);
            else if (fillColor.HasValue) SetPixel(x + i, y + j, fillColor.Value);
        }
    }

    /// <summary>True if every lit pixel of <paramref name="probe"/> in rows top..bottom is lit here too.</summary>
    public bool SameShapeInRows(PixelDisplay probe, int top, int bottom)
    {
        var any = false;
        for (var y = top; y < bottom; y++)
        for (var x = 0; x < 64; x++)
        {
            var want = (probe.pixels[x, y].R | probe.pixels[x, y].G | probe.pixels[x, y].B) != 0;
            var have = (pixels[x, y].R | pixels[x, y].G | pixels[x, y].B) != 0;
            if (want != have) return false;
            any |= want;
        }
        return any;
    }

    /// <summary>Copies the panel into an image, each LED a square with a dark gap, like the real thing.</summary>
    public void CopyTo(Color[,] image, int left, int top, int size)
    {
        for (var y = 0; y < 64 * size; y++)
        for (var x = 0; x < 64 * size; x++)
        {
            var gap = x % size == size - 1 || y % size == size - 1;
            image[left + x, top + y] = gap ? Color.FromArgb(9, 9, 11) : pixels[x / size, y / size];
        }
    }
}

static class Png
{
    public static void Save(string path, Color[,] image)
    {
        int w = image.GetLength(0), h = image.GetLength(1);
        var raw = new byte[h * (w * 3 + 1)];
        for (var y = 0; y < h; y++)
        {
            var row = y * (w * 3 + 1);
            for (var x = 0; x < w; x++)
            {
                var c = image[x, y];
                raw[row + 1 + x * 3] = c.R;
                raw[row + 2 + x * 3] = c.G;
                raw[row + 3 + x * 3] = c.B;
            }
        }
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw);

        using var file = File.Create(path);
        file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        WriteInt(header, 0, w);
        WriteInt(header, 4, h);
        header[8] = 8;  // bits per channel
        header[9] = 2;  // RGB
        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", compressed.ToArray());
        Chunk(file, "IEND", Array.Empty<byte>());
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteInt(len, 0, data.Length);
        s.Write(len);
        var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(body);
        var crc = new byte[4];
        WriteInt(crc, 0, (int)Crc(body));
        s.Write(crc);
    }

    private static void WriteInt(byte[] b, int at, int v)
    {
        b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v;
    }

    private static uint Crc(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return crc ^ 0xFFFFFFFFu;
    }
}
