using System.Drawing;
using System.IO.Compression;
using Core;
using Core.Sounds;
using Core.Display;
using Emberhold;
using Emberhold.Bits;

// Emberhold sim: the bot plays all three stages in each mode on many seeds, then each stage on its own,
// then random input hammers every stage. Fails loudly if anything throws, a position goes NaN, or a stage
// can't be cleared. EMBERHOLD_SNAP=<dir> saves PNGs of the select screen, fights, spells, bosses, the dark
// of Fenmire, the co-op split and the end screens.

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = new List<string>();
void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
    if (!ok) failures.Add(what);
}
var snapDir = Environment.GetEnvironmentVariable("EMBERHOLD_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);
var display = new PixelDisplay();

(EmberholdGame G, float Avg, float Peak) Run(EmberholdMode mode, HeroKind hero, int seed, int stage, int maxTicks, Func<EmberholdGame, int, Pad>? ctl = null, Action<EmberholdGame>? each = null)
{
    var g = new EmberholdGame(mode, () => 0, seed, stage, hero);
    ctl ??= Bot.Think;
    double sum = 0;
    int n = 0;
    float peak = 0;
    for (var t = 0; t < maxTicks && g.State == GameOverState.None; t++)
    {
        for (var s = 0; s < g.Heroes.Count; s++) g.SetPad(s, ctl(g, s));
        g.Step();
        if (t % 4 == 0)
        {
            g.Draw(display);
            sum += g.LastBrightness;
            n++;
            peak = Math.Max(peak, g.LastBrightness);
        }
        foreach (var b in g.Heroes.Cast<Body>().Concat(g.Foes).Concat(g.Mounts))
            if (!float.IsFinite(b.X) || !float.IsFinite(b.Z) || !float.IsFinite(b.Y)) throw new Exception($"NaN at tick {t}: {b.GetType().Name}");
        each?.Invoke(g);
    }
    return (g, (float)(sum / Math.Max(1, n)), peak);
}

float Median(IEnumerable<float> xs)
{
    var a = xs.OrderBy(x => x).ToArray();
    return a.Length == 0 ? float.NaN : a[a.Length / 2];
}

// ---- Whole game, every mode.
var modes = new[] { (EmberholdMode.Solo, HeroKind.Hild, "Hild 1P"), (EmberholdMode.Solo, HeroKind.Corwen, "Corwen 1P"), (EmberholdMode.Coop, HeroKind.Hild, "Co-op") };
foreach (var (mode, hero, name) in modes)
{
    var runs = Enumerable.Range(1, 10).Select(s => Run(mode, hero, s * 7919, 1, 60 * 60 * 15)).ToList();
    var won = runs.Count(r => r.G.Phase == Phase.Won);
    var stagesOf = runs.Select(r => r.G.StageSeconds).ToList();
    Console.WriteLine($"{name}: won {won}/10; stage seconds (median) {string.Join(" / ", Enumerable.Range(0, 3).Select(i => Median(stagesOf.Where(s => s.Count > i).Select(s => s[i])).ToString("0")))}; " +
                      $"deaths {runs.Average(r => r.G.Count("DEATH")):0.0}; casts {runs.Average(r => r.G.Count("CAST1") + r.G.Count("CAST2") + r.G.Count("CAST3")):0.0}; " +
                      $"rides {runs.Average(r => r.G.Count("RIDE")):0.0}; gusts {runs.Average(r => r.G.Count("GUST")):0.0}; light {runs.Average(r => r.Avg):0.0} avg, {runs.Max(r => r.Peak):0} peak; " +
                      $"score {Median(runs.Select(r => (float)r.G.FinalScore)):0}");
    foreach (var r in runs.Where(r => r.G.Phase != Phase.Won))
        Console.WriteLine($"   lost: stage {r.G.StageNumber} wave {r.G.WaveIndex + 1}, phase {r.G.Phase}, foes {string.Join(",", r.G.Foes.Select(f => f.Kind + ":" + f.St))}");
    Check(won >= 8, $"{name}: the bot wins at least 8 of 10 games ({won})");
    Check(runs.All(r => r.Peak < 90), $"{name}: no frame brighter than 90/255 (peak {runs.Max(r => r.Peak):0})");
}

// ---- Each stage alone.
for (var st = 1; st <= 3; st++)
{
    var runs = Enumerable.Range(1, 12).Select(s => Run(EmberholdMode.Solo, s % 2 == 0 ? HeroKind.Hild : HeroKind.Corwen, s * 104729 + st, st, 60 * 60 * 6)).ToList();
    var cleared = runs.Count(r => r.G.Count("CLEAR" + st) > 0);
    var stuck = runs.Where(r => r.G.Count("CLEAR" + st) == 0 && r.G.Phase == Phase.Play).ToList();
    foreach (var r in stuck) Console.WriteLine($"   stuck: wave {r.G.WaveIndex + 1}, lock {r.G.Lock}, foes {string.Join(",", r.G.Foes.Select(f => $"{f.Kind}:{f.St}@{f.X - r.G.Cam:0}"))}");
    Check(cleared >= 10 && stuck.Count == 0, $"stage {st}: cleared {cleared}/12 alone, none stuck; median {Median(runs.Where(r => r.G.StageSeconds.Count > 0).Select(r => r.G.StageSeconds[0])):0} s, light {runs.Average(r => r.Avg):0.0}");
}

// ---- Rules spot checks.
{
    var g = new EmberholdGame(EmberholdMode.Solo, () => 0, 3);
    Check(g.Phase == Phase.Select, "1P opens on the hero select");
    g.SetPad(0, new Pad(false, true, false, false, false, false, false)); g.Step();
    g.SetPad(0, default); g.Step();
    g.SetPad(0, new Pad(false, false, false, false, true, false, false)); g.Step();
    Check(g.Phase == Phase.Play && g.Heroes[0].Kind == HeroKind.Corwen, "right then Blue picks Corwen and starts");
    var ms = 0.0;
    var clocked = new EmberholdGame(EmberholdMode.Solo, () => ms, 1, 1, HeroKind.Hild);
    clocked.Update();
    for (var i = 0; i < 60; i++) { ms += 1000.0 / 60; clocked.Update(); }
    Check(clocked.Ticks is >= 60 and <= 61, $"a second of clock runs 60 ticks ({clocked.Ticks})");
    Check(EmberholdGame.SpellLevel(2) == 1 && EmberholdGame.SpellLevel(3) == 2 && EmberholdGame.SpellLevel(8) == 3, "spell levels at 1-2, 3-5 and 6-8 embers");
    var coop = new EmberholdGame(EmberholdMode.Coop, () => 0, 5);
    Check(coop.Phase == Phase.Play && coop.Heroes.Count == 2 && coop.Zmax == 19, "co-op starts at once with Hild and Corwen on a shallower road");
}

// ---- Random input on every stage and mode.
var fuzz = 0;
for (var s = 1; s <= 30; s++)
{
    var rng = new Random(s);
    var held = new Pad[2];
    Pad Rand(EmberholdGame g, int seat)
    {
        if (rng.NextDouble() < .15)
        {
            var p = held[seat];
            held[seat] = rng.Next(7) switch
            {
                0 => p with { L = !p.L }, 1 => p with { R = !p.R }, 2 => p with { U = !p.U }, 3 => p with { D = !p.D },
                4 => p with { A = !p.A }, 5 => p with { J = !p.J }, _ => p with { M = !p.M }
            };
        }
        return held[seat];
    }
    Run(s % 3 == 0 ? EmberholdMode.Coop : EmberholdMode.Solo, s % 2 == 0 ? HeroKind.Hild : HeroKind.Corwen, s, 1 + s % 3, 60 * 60 * 2, Rand);
    fuzz++;
}
Check(Audio.PlayCount("emberhold swing") > 0 && Audio.PlayCount("emberhold slash") > 0, "swings and slashes make sounds");
Check(fuzz == 30, "30 random-input runs across all stages and modes without errors");

// ---- Snapshots.
if (snapDir != null)
{
    void Snap(EmberholdGame g, string name)
    {
        g.Draw(display);
        display.SavePng(Path.Combine(snapDir, name + ".png"));
    }
    var sel = new EmberholdGame(EmberholdMode.Solo, () => 0, 1);
    for (var i = 0; i < 20; i++) sel.Step();
    Snap(sel, "00-select");
    var shots = new HashSet<string>();
    foreach (var (mode, st, seed) in new[] { (EmberholdMode.Solo, 1, 11), (EmberholdMode.Solo, 2, 12), (EmberholdMode.Solo, 3, 13), (EmberholdMode.Coop, 1, 14), (EmberholdMode.Coop, 3, 15) })
    {
        var tag = $"{(mode == EmberholdMode.Coop ? "coop" : "solo")}-s{st}";
        Run(mode, seed % 2 == 0 ? HeroKind.Hild : HeroKind.Corwen, seed, st, 60 * 60 * 6, null, g =>
        {
            void Once(string what, bool when)
            {
                if (when && shots.Add(tag + "-" + what)) Snap(g, tag + "-" + what);
            }
            if (g.StageNumber != st) return;
            Once("1fight", g.Lock == 0 && g.Foes.Count(f => f.In) >= 3);
            Once("2ride", g.Heroes.Any(h => h.Ride != null) && g.Foes.Any(f => f.In && f.St != FoeAct.Die));
            Once("3spell", g.Casting is { T: 26 });
            Once("4gust", g.Gust.Phase == 2 && g.Foes.Any(f => f.In));
            Once("5boss", g.Foes.Any(f => f.Boss && f.In && f.St is FoeAct.Wind or FoeAct.Hover or FoeAct.Emerge or FoeAct.Fan));
            Once("6dive", g.Foes.Any(f => f.St == FoeAct.Dive && f.Y < 20));
            Once("7tally", g.Phase == Phase.Tally && g.Ticks % 4 == 0 && shots.Contains(tag + "-5boss"));
        });
    }
    var win = Run(EmberholdMode.Solo, HeroKind.Hild, 7919, 3, 60 * 60 * 6, null, g => { if (g.Phase == Phase.Won && !shots.Contains("won")) { shots.Add("won"); Snap(g, "99-won"); } });
    Console.WriteLine($"snapshots: {shots.Count + 1} in {snapDir}");
}

// ---- Music: each stage has its own march, and the first boss brings the boss tune.
for (var st = 1; st <= 3; st++)
{
    double ms = 0;
    var g = new EmberholdGame(EmberholdMode.Solo, () => ms, 7919, st, HeroKind.Hild);
    for (var i = 0; i < (st == 1 ? 60 * 60 * 8 : 120) && g.Count("BOSS1") == 0 && g.State == GameOverState.None; i++)
    {
        g.SetPad(0, Bot.Think(g, 0));
        ms += 1000.0 / 60;
        g.Update();
    }
    for (var i = 0; i < 120; i++) { g.SetPad(0, Bot.Think(g, 0)); ms += 1000.0 / 60; g.Update(); }
}
Check(Core.Sounds.Audio.PlayCount("emberhold stage 1") > 0, "music: emberhold stage 1 plays");
Check(Core.Sounds.Audio.PlayCount("emberhold stage 2") > 0, "music: emberhold stage 2 plays");
Check(Core.Sounds.Audio.PlayCount("emberhold stage 3") > 0, "music: emberhold stage 3 plays");
Check(Core.Sounds.Audio.PlayCount("emberhold boss") > 0, "music: emberhold boss plays");

Console.WriteLine(failures.Count == 0 ? "all checks passed" : $"{failures.Count} check(s) failed");
return failures.Count == 0 ? 0 : 1;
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
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }

    /// <summary>Saves as a PNG, each LED a 6x6 square with a dark gap, like the panel.</summary>
    public void SavePng(string path)
    {
        const int S = 6, N = 64 * S;
        var raw = new MemoryStream();
        for (var y = 0; y < N; y++)
        {
            raw.WriteByte(0);
            for (var x = 0; x < N; x++)
            {
                var gap = x % S == S - 1 || y % S == S - 1;
                var c = gap ? Color.FromArgb(8, 8, 10) : pixels[x / S, y / S];
                raw.WriteByte(c.R);
                raw.WriteByte(c.G);
                raw.WriteByte(c.B);
            }
        }
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, true)) raw.WriteTo(z);
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        WriteInt(header, 0, N);
        WriteInt(header, 4, N);
        header[8] = 8;
        header[9] = 2;
        Chunk(f, "IHDR", header);
        Chunk(f, "IDAT", packed.ToArray());
        Chunk(f, "IEND", Array.Empty<byte>());
    }

    private static void WriteInt(byte[] b, int at, int v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteInt(len, 0, data.Length);
        s.Write(len);
        var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(body);
        var crc = 0xffffffffu;
        foreach (var x in body)
        {
            crc ^= x;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xedb88320u ^ (crc >> 1) : crc >> 1;
        }
        var tail = new byte[4];
        WriteInt(tail, 0, (int)(crc ^ 0xffffffffu));
        s.Write(tail);
    }
}
