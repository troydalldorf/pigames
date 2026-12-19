using System.Diagnostics;
using Core;
using Core.Display;
using Core.Fonts;
using PacificWings;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Color = System.Drawing.Color;

// Every run starts with no sectors unlocked, so the picker never shifts the classic game's timing.
var data = Path.Combine(Path.GetTempPath(), "pacific-wings-sim-" + Environment.ProcessId);
Environment.SetEnvironmentVariable("PIGAMES_DATA", data);
var snaps = Environment.GetEnvironmentVariable("PW_SNAP");
Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;

// ---- The classic game is unchanged: same scores as before the sectors were added.
Classic("Idle pilot loses the last life", _ => JoystickDirection.None, g => g.State == GameOverState.EndOfGame && g.FinalScore == 2000);
// Recorded joystick sweep that cleared all five sorties with automatic fire, for 24300 points.
Classic("Midway is secured as before", frame => (frame + 27) / 38 % 2 == 0 ? JoystickDirection.Left : JoystickDirection.Right,
    g => g.MidwayScore == 24300);

// ---- Each new sector can be cleared by the autopilot.
var only = Environment.GetEnvironmentVariable("PW_SECTOR");
for (int sector = only == "1" ? 1 : 2; sector <= 7; sector++)
{
    if (only != null && only != sector.ToString()) continue;
    int cleared = 0, clean = 0;
    double light = 0;
    long steps = 0;
    for (int seed = 0; seed < 3; seed++)
    {
        Fresh();
        var game = new PacificWingsGame(new PanelFont());
        game.StartAtSector(sector);
        var (ok, n, lvl) = Fly(game, new Random(seed * 31 + sector), g => g.SectorsCleared >= 1, 40000, seed == 0 ? $"s{sector}" : null);
        if (sector == 5) Console.WriteLine("   " + game.Status);
        if (ok) cleared++;
        else Console.WriteLine($"   stuck: {game.Status}");
        Console.WriteLine("   deaths: " + string.Join(" ", game.Deaths.Select(d => $"{d.Key}={d.Value}")) +
                          (sector == 5 ? $", convoy afloat {game.ConvoyAfloat}/3" : ""));
        if (ok && game.Continues == 0) clean++;
        light += lvl;
        steps += n;
    }
    var pass = cleared == 3;
    if (!pass) failures++;
    Console.WriteLine($"{(pass ? "ok  " : "FAIL")} sector {sector}: cleared {cleared}/3, {clean}/3 without a continue, " +
                      $"{steps / 3 / 20.2:0} s each, mean level {light / 3:P0}");
}

// ---- The whole campaign, start to finish.
if (only == null)
{
    Fresh();
    var game = new PacificWingsGame(new PanelFont());
    var watch = Stopwatch.StartNew();
    var (ok, n, lvl) = Fly(game, new Random(5), g => g.State == GameOverState.Player1Wins, 200000, null);
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} full campaign: {game.State}, {game.FinalScore} points, {game.Continues} continues, " +
                      $"{n / 20.2 / 60:0.0} min, mean level {lvl:P0}, {watch.Elapsed.TotalMilliseconds / Math.Max(1, n / 3):0.00} ms a drawn frame");
}

if (only == null && Core.Sounds.Audio.PlayCount("pacific wings sector 1") == 0) { failures++; Console.WriteLine("FAIL music: pacific wings sector 1 never played"); }
if (only == null && Core.Sounds.Audio.PlayCount("pacific wings sector 7") == 0) { failures++; Console.WriteLine("FAIL music: pacific wings sector 7 never played"); }
if (only == null && Core.Sounds.Audio.PlayCount("pacific wings boss") == 0) { failures++; Console.WriteLine("FAIL music: pacific wings boss never played"); }
if (only == null && Core.Sounds.Audio.PlayCount("pacific wings home") == 0) { failures++; Console.WriteLine("FAIL music: pacific wings home never played"); }
if (Directory.Exists(data)) Directory.Delete(data, true);
return failures == 0 ? 0 : 1;

void Fresh()
{
    if (Directory.Exists(data)) Directory.Delete(data, true);
}

void Classic(string name, Func<int, JoystickDirection> input, Func<PacificWingsGame, bool> pass)
{
    Fresh();
    var console = new FlightConsole();
    var game = new PacificWingsGame(new PanelFont());
    for (int frame = 0; frame < 9000 && game.State == GameOverState.None && game.MidwayScore < 0; frame++)
    {
        console.Direction = input(frame);
        game.HandleInput(console);
        game.Update();
    }
    var ok = pass(game);
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} ({game.State}, {game.FinalScore} points, Midway {game.MidwayScore})");
}

(bool Ok, long Steps, double Level) Fly(PacificWingsGame game, Random jitter, Func<PacificWingsGame, bool> done, int limit, string? snap)
{
    var console = new FlightConsole();
    var display = new Capture();
    double level = 0;
    int samples = 0, n = 0;
    for (; n < limit && !done(game) && game.State == GameOverState.None; n++)
    {
        (console.Direction, console.Pressed) = game.Autopilot(jitter);
        game.HandleInput(console);
        game.Update();
        if (n % 3 != 0) continue;
        game.Draw(display);
        level += game.MeanLevel;
        samples++;
        if (snap != null && snaps != null && n % 300 == 150) display.Save(Path.Combine(snaps, $"{snap}-{n:D5}.png"));
    }
    return (done(game), n, samples == 0 ? 0 : level / samples);
}

sealed class FlightConsole : IPlayerConsole
{
    public JoystickDirection Direction;
    public Buttons Pressed;
    public JoystickDirection ReadJoystick() => Direction;
    public Buttons ReadButtons() => Pressed;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}

sealed class Capture : IDisplay
{
    private readonly Color[] pixels = new Color[64 * 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Fill(pixels, Color.Black);
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if ((uint)x < 64 && (uint)y < 64) pixels[y * 64 + x] = color;
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (int a = 0; a < 32; a++)
            SetPixel(x + (int)Math.Round(radius * Math.Cos(a * Math.PI / 16)), y + (int)Math.Round(radius * Math.Sin(a * Math.PI / 16)), color);
    }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (int i = 0; i <= steps; i++)
            SetPixel(x0 + (steps == 0 ? 0 : (x1 - x0) * i / steps), y0 + (steps == 0 ? 0 : (y1 - y0) * i / steps), color);
    }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (int j = 0; j < height; j++)
        for (int i = 0; i < width; i++)
        {
            var edge = i == 0 || j == 0 || i == width - 1 || j == height - 1;
            if (edge) SetPixel(x + i, y + j, color);
            else if (fillColor != null) SetPixel(x + i, y + j, fillColor.Value);
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var image = new Image<Rgba32>(64 * 6, 64 * 6);
        for (int y = 0; y < 64 * 6; y++)
        for (int x = 0; x < 64 * 6; x++)
        {
            var c = pixels[y / 6 * 64 + x / 6];
            var gap = x % 6 == 5 || y % 6 == 5;
            image[x, y] = gap ? new Rgba32(4, 4, 6) : new Rgba32(c.R, c.G, c.B);
        }
        image.SaveAsPng(path);
    }
}

sealed class PanelFont : IFontFactory, IFont
{
    public IFont GetFont(LedFontType fontType) => this;
    public void DrawText(IDisplay display, int x, int y, Color color, string text, int spacing = 0, bool vertical = false) =>
        TinyFont.Draw(display, x, y - TinyFont.CharHeight, color, text);
}
