// Checks the pause screen: buttons held from pausing don't count, Green or Yellow plays on after a
// 3-2-1, Red only quits when held, either player can choose, lights are written only on change,
// and it draws inside the panel. Renders a contact sheet to PNG for a look by eye.
//
//   dotnet run --project tests/PauseSim [output-folder]

using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Display;
using Core.Fonts;
using Core.Runner.RunnerElements;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var output = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "out");
Directory.CreateDirectory(output);

double now = 0;
const double Frame = 33;
var one = new FakeConsole();
var two = new FakeConsole();
var screen = new PauseElement(null, () => now);

// Runs frames at ~30 fps until the screen is done or the time runs out; returns the ms it took.
double Run(double ms)
{
    var start = now;
    while (now - start < ms && screen.PauseAction == GamePauseAction.Paused)
    {
        screen.HandleInput(one);
        screen.Handle2PInput(two);
        now += Frame;
        screen.Update();
        screen.Draw(new CheckingDisplay());
    }
    return now - start;
}

void Pause(Buttons held = Buttons.None, IPlayableGameElement? game = null)
{
    one.Held = held;
    two.Held = Buttons.None;
    screen.Begin(game ?? new Scene(), "Root Beer Tapper");
}

Console.WriteLine("-- Playing on");
{
    Pause(Buttons.Yellow);
    Run(1500);
    Check(screen.PauseAction == GamePauseAction.Paused && !screen.CountingDown, "the Yellow that paused, still held, doesn't resume");
    one.Held = Buttons.None;
    Run(100);
    one.Held = Buttons.Yellow;
    Run(70);
    Check(screen.CountingDown, "Yellow pressed again starts the 3-2-1");
    one.Held = Buttons.None;
    var took = Run(3000);
    Check(screen.PauseAction == GamePauseAction.Resume, "the countdown ends in Resume");
    Check(took is > 1000 and < 1300, $"the countdown takes a little over a second ({took + 70:0} ms)");
    Check(screen.State == GameOverState.EndOfGame, "the screen reports done");

    Pause();
    Run(100);
    one.Held = Buttons.Green;
    Run(70);
    Check(!screen.CountingDown, "nothing counts in the first quarter second");
    Run(300);
    Check(!screen.CountingDown, "a press held from before the screen armed has to be let go");
    one.Held = Buttons.None;
    Run(70);
    one.Held = Buttons.Green;
    Run(70);
    Check(screen.CountingDown, "Green plays on");
    one.Held = Buttons.Red;
    Run(1500);
    Check(screen.PauseAction == GamePauseAction.Resume, "Red during the countdown doesn't quit");

    Pause();
    Run(400);
    two.Held = Buttons.Green;
    Run(3000);
    Check(screen.PauseAction == GamePauseAction.Resume, "player two can play on");
}

Console.WriteLine("-- Quitting");
{
    Pause(game: new BlankScene());
    Run(400);
    one.Held = Buttons.Red;
    Run(300);
    Check(screen.HoldProgress is > 0.2f and < 0.5f, $"holding Red fills the menu chip ({screen.HoldProgress:0.00})");
    one.Held = Buttons.None;
    Run(400);
    Check(screen.PauseAction == GamePauseAction.Paused && screen.HoldProgress == 0, "a short hold drains away and doesn't quit");
    var reader = new PixelDisplay();
    screen.Draw(reader);
    var hint = new PixelDisplay();
    TinyFont.DrawCentered(hint, 32, 45, Color.White, "HOLD RED TO QUIT");
    Check(reader.SameShapeInRows(hint, 45, 50), "after a tap it says HOLD RED TO QUIT");

    one.Held = Buttons.Red;
    var took = Run(3000);
    Check(screen.PauseAction == GamePauseAction.Exit, "holding Red goes to the menu");
    Check(took is > 850 and < 1300, $"after about a second ({took:0} ms)");

    Pause();
    Run(400);
    two.Held = Buttons.Red;
    Run(3000);
    Check(screen.PauseAction == GamePauseAction.Exit, "player two can quit too");
}

Console.WriteLine("-- Lights");
{
    Pause();
    Run(400);
    var writes = one.LightWrites;
    Run(2000);
    Check(one.LightWrites - writes <= 6, $"lights are only written when they change ({one.LightWrites - writes} in 2 s)");
    var sawPlay = false;
    var sawMenu = false;
    for (var i = 0; i < 40; i++)
    {
        Run(Frame);
        sawPlay |= one.Green && one.Yellow && !one.Red;
        sawMenu |= one.Red && !one.Green;
    }
    Check(sawPlay && sawMenu, "Green+Yellow and Red take turns");
    one.Held = Buttons.Red;
    Run(200);
    Check(one.Red && !one.Green, "holding Red keeps only Red lit");
}

Console.WriteLine("-- Drawing");
{
    var panel = new CheckingDisplay();
    Pause();
    for (var f = 0; f < 200; f++) { now += Frame; screen.Update(); screen.Draw(panel); }
    one.Held = Buttons.None; Run(50); one.Held = Buttons.Green; Run(50); one.Held = Buttons.None;
    for (var f = 0; f < 40; f++) { now += Frame; screen.Update(); screen.Draw(panel); }
    Check(panel.OffScreen == 0, $"paused and counting down, it draws inside the panel ({panel.OffScreen} off)");

    var broken = new PixelDisplay();
    screen.Begin(new BrokenScene(), null);
    for (var f = 0; f < 20; f++) { now += Frame; screen.Update(); screen.Draw(broken); }
    Check(broken.Lit > 80, "a game that can't be drawn twice still pauses, on black");

    var none = new PixelDisplay();
    screen.Reset();
    for (var f = 0; f < 20; f++) { now += Frame; screen.Update(); screen.Draw(none); }
    Check(none.Lit > 80, "the old Reset() still works");

    var behind = new PixelDisplay();
    screen.Begin(new Scene(), "Tetris");
    now += 1000; screen.Update(); screen.Draw(behind);
    var c = behind.At(10, 9);
    Check(c.R is > 0 and < 100, $"the game shows through, dimmed ({c.R},{c.G},{c.B})");
}

// ---- Contact sheet: the pause landing, a Red hold, then the 3-2-1.

var shots = new List<(string Name, Action Setup)>();
const int led = 5;
var frames = new List<PixelDisplay>();
void Shot(string name)
{
    var panel = new PixelDisplay();
    screen.Draw(panel);
    frames.Add(panel);
    if (name.Length > 0)
    {
        var single = new Color[64 * 8, 64 * 8];
        panel.CopyTo(single, 0, 0, 8);
        Png.Save(Path.Combine(output, $"{name}.png"), single);
    }
}
void Step(double ms) { var end = now + ms; while (now < end) { screen.HandleInput(one); screen.Handle2PInput(two); now += Frame; screen.Update(); } }

Pause();
Step(66); Shot("");
Step(66); Shot("");
Step(132); Shot("");
Step(600); Shot("paused");
one.Held = Buttons.Red; Step(450); Shot("holding-red");
one.Held = Buttons.None; Step(300); Shot("hint");
Step(1500);
one.Held = Buttons.Green; Step(40); one.Held = Buttons.None;
Step(30); Shot("count-3");
Step(260); Shot("");
Step(140); Shot("count-2");
Step(380); Shot("count-1");
var sheet = new Color[5 * (64 * led + 8), 2 * (64 * led + 8)];
for (var i = 0; i < frames.Count && i < 10; i++)
    frames[i].CopyTo(sheet, i % 5 * (64 * led + 8), i / 5 * (64 * led + 8), led);
Png.Save(Path.Combine(output, "contact-sheet.png"), sheet);
Console.WriteLine($"     sheet: {Path.Combine(output, "contact-sheet.png")}");

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
return failures == 0 ? 0 : 1;

/// <summary>A stand-in for a paused game: a bright playfield to freeze behind the screen.</summary>
sealed class Scene : IPlayableGameElement
{
    public GameOverState State => GameOverState.None;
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

sealed class BlankScene : IPlayableGameElement
{
    public GameOverState State => GameOverState.None;
    public void HandleInput(IPlayerConsole player1Console) { }
    public void Update() { }
    public void Draw(IDisplay display) { }
}

sealed class BrokenScene : IPlayableGameElement
{
    public GameOverState State => GameOverState.None;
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
sealed class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public int Lit { get; private set; }
    public void Clear() { Array.Clear(pixels); Lit = 0; }
    public Color At(int x, int y) => pixels[x, y];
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
