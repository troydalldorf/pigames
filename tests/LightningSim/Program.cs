using System.Drawing;
using System.IO.Compression;
using Core.Display;
using Core.Effects;

// Headless checks for Lightning, plus a contact sheet and per-frame PNGs to look at.
// Usage: dotnet run -- [outDir]
var outDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "lightning");
Directory.CreateDirectory(outDir);
var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// A strike ends on its target, fades out after Life steps, and only hits near its path.
{
    var bolt = Lightning.FromSky(32, 56, seed: 1);
    var screen = new Screen();
    bolt.Draw(screen);
    Check(screen.Lit(32, 56), "strike reaches its target");
    Check(bolt.Hits(32, 56), "strike hits its target");
    Check(!bolt.Hits(2, 60), "strike misses a far corner");
    var steps = 0;
    while (bolt.Active && steps < 100) { bolt.Update(); steps++; }
    Check(steps == bolt.Life, $"strike fades after {bolt.Life} steps (took {steps})");
    Check(!bolt.Hits(32, 56), "faded strike hits nothing");
}

// A sustained arc lasts until stopped and keeps both ends.
{
    var arc = new Lightning(8, 32, 56, 32, seed: 2) { Sustain = true };
    for (var i = 0; i < 200; i++) arc.Update();
    var screen = new Screen();
    arc.Draw(screen);
    Check(arc.Active, "sustained arc still on after 200 steps");
    Check(screen.Lit(8, 32) && screen.Lit(56, 32), "arc touches both posts");
    arc.Stop();
    Check(!arc.Active && !arc.Hits(32, 32, 10), "stopped arc is off");
}

// Chain lightning passes through every point; bolts near the edge never draw off screen.
{
    var pts = new[] { new PointF(6, 10), new PointF(22, 40), new PointF(40, 20), new PointF(58, 50) };
    var chain = new Lightning(pts, seed: 3);
    Check(pts.All(p => chain.Hits(p.X, p.Y, 0.5f)), "chain passes through every target");
    var random = new Random(4);
    for (var i = 0; i < 2000; i++)
    {
        var edge = new Lightning(random.Next(64), random.Next(64), random.Next(64), random.Next(64), seed: i) { Forks = 6, Roughness = 0.4f };
        var s = new Screen();
        while (edge.Active) { edge.Draw(s); edge.Update(); }
    }
    Check(true, "2000 random bolts stayed on screen");
}

// Contact sheet: each row is a scene, each column a step.
var showSteps = new[] { 0, 1, 2, 3, 4, 6, 8, 10 };
var scenes = new (string Name, Func<Lightning> Make, Action<Screen> Backdrop)[]
{
    ("strike", () => Lightning.FromSky(30, 54, seed: 11), s => { for (var x = 0; x < 64; x++) for (var y = 55; y < 64; y++) s.Pixels[x, y] = Color.FromArgb(20, 40, 15); }),
    ("arc", () => new Lightning(10, 34, 54, 34, seed: 12) { Sustain = true, Forks = 1, GlowColor = Color.FromArgb(170, 80, 255) },
        s => { for (var y = 34; y < 64; y++) { s.Pixels[9, y] = s.Pixels[10, y] = s.Pixels[54, y] = s.Pixels[55, y] = Color.FromArgb(60, 60, 70); } }),
    ("chain", () => new Lightning(new[] { new PointF(6, 8), new PointF(20, 38), new PointF(38, 18), new PointF(58, 52) }, seed: 13) { Forks = 4 },
        s => { foreach (var (x, y) in new[] { (20, 38), (38, 18), (58, 52) }) for (var dx = -2; dx <= 2; dx++) for (var dy = -2; dy <= 2; dy++) if (Math.Abs(dx) + Math.Abs(dy) < 4 && !(dx == 0 && dy == 0)) s.Pixels[x + dx, y + dy] = Color.FromArgb(200, 60, 40); }),
};
var sheet = new Color[64 * showSteps.Length + showSteps.Length - 1, 64 * scenes.Length + scenes.Length - 1];
for (var row = 0; row < scenes.Length; row++)
{
    var (name, make, backdrop) = scenes[row];
    var bolt = make();
    for (var step = 0; step <= 23; step++)
    {
        var s = new Screen();
        backdrop(s);
        bolt.Draw(s);
        Png.Save(Path.Combine(outDir, $"{name}-{step:D2}.png"), s.Pixels, 6);
        var col = Array.IndexOf(showSteps, step);
        if (col >= 0)
            for (var x = 0; x < 64; x++) for (var y = 0; y < 64; y++)
                sheet[col * 65 + x, row * 65 + y] = s.Pixels[x, y];
        bolt.Update();
        // Re-strike the sky so the animation loops.
        if (!bolt.Active) bolt = make();
    }
}
Png.Save(Path.Combine(outDir, "sheet.png"), sheet, 3);
Console.WriteLine($"Wrote {outDir}/sheet.png and per-frame PNGs");
return failures == 0 ? 0 : 1;

sealed class Screen : IDisplay
{
    internal readonly Color[,] Pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public bool Lit(int x, int y) => Pixels[x, y].R + Pixels[x, y].G + Pixels[x, y].B > 0;
    public void Clear() => Array.Clear(Pixels);
    public void SetPixel(int x, int y, Color color)
    {
        if (x < 0 || y < 0 || x >= 64 || y >= 64) throw new Exception($"Drew off screen at {x},{y}");
        Pixels[x, y] = color;
    }
    public void DrawRectangle(int x, int y, int w, int h, Color edge, Color? fill = null) => throw new NotSupportedException();
    public void DrawLine(int x, int y, int endX, int endY, Color color) => throw new NotSupportedException();
    public void DrawCircle(int x, int y, int radius, Color color, Color? fill = null) => throw new NotSupportedException();
    public void Update(int? frameIntervalMs) { }
}

static class Png
{
    // Each LED becomes a scale×scale square with a dark gap, like the panel.
    public static void Save(string path, Color[,] px, int scale)
    {
        int w = px.GetLength(0) * scale, h = px.GetLength(1) * scale;
        var raw = new byte[h * (w * 3 + 1)];
        for (int y = 0; y < h; y++)
        {
            int row = y * (w * 3 + 1);
            for (int x = 0; x < w; x++)
            {
                var c = px[x / scale, y / scale];
                bool gap = x % scale == 0 || y % scale == 0;
                raw[row + 1 + x * 3] = gap ? (byte)0 : c.R;
                raw[row + 2 + x * 3] = gap ? (byte)0 : c.G;
                raw[row + 3 + x * 3] = gap ? (byte)0 : c.B;
            }
        }
        using var file = File.Create(path);
        file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BigEndian(header, 0, w);
        BigEndian(header, 4, h);
        header[8] = 8;
        header[9] = 2;
        Chunk(file, "IHDR", header);
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, true)) z.Write(raw);
        Chunk(file, "IDAT", packed.ToArray());
        Chunk(file, "IEND", Array.Empty<byte>());
    }

    private static void BigEndian(byte[] b, int at, int v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        BigEndian(len, 0, data.Length);
        s.Write(len);
        var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(body);
        var crc = new byte[4];
        BigEndian(crc, 0, (int)Crc(body));
        s.Write(crc);
    }

    private static uint Crc(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in data)
        {
            c ^= b;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return ~c;
    }
}
