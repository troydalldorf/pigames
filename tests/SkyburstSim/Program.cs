// Headless checks for Skyburst, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/SkyburstSim
// Checks the charts, the clock, and the judging, then plays whole games through the controllers with
// computer hands of different skill, failing loudly if anything throws, draws off the screen, runs too
// bright for the box's supply, or never ends. SKYBURST_SNAP=<dir> saves frames.
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Sounds;
using Skyburst;
using Skyburst.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// Charts.
foreach (var spec in Chart.Shows)
{
    var crowded = 0;
    var holdClash = 0;
    var bangClash = 0;
    var notes = 0;
    var holds = 0;
    var bangs = 0;
    for (var seed = 0; seed < 40; seed++)
    {
        var chart = new Chart(spec, seed);
        notes += chart.Notes.Count;
        holds += chart.Notes.Count(n => n.Hold);
        bangs += chart.Notes.Count(n => n.Lane == Lane.Up);
        foreach (var lane in Enum.GetValues<Lane>())
        {
            var inLane = chart.Notes.Where(n => n.Lane == lane).ToList();
            for (var i = 1; i < inLane.Count; i++)
            {
                if (inLane[i].TimeMs - inLane[i - 1].TimeMs < chart.BeatMs * 0.49) crowded++;
                if (inLane[i - 1].Hold && inLane[i].TimeMs < inLane[i - 1].EndMs + chart.BeatMs * 0.49) holdClash++;
            }
        }
        foreach (var bang in chart.Notes.Where(n => n.Lane == Lane.Up))
            if (chart.Notes.Any(n => n != bang && (Math.Abs(n.TimeMs - bang.TimeMs) < 1 || (n.Hold && n.TimeMs < bang.TimeMs && n.EndMs > bang.TimeMs)))) bangClash++;
        if (chart.Notes.Any(n => n.EndMs > chart.EndMs || n.TimeMs < chart.StartMs - 1)) crowded++;
    }
    var perMinute = notes / 40.0 / ((new Chart(spec, 0).EndMs - new Chart(spec, 0).StartMs) / 60000);
    Console.WriteLine($"     {spec.Name}: {notes / 40.0:0} rockets a show ({perMinute:0}/min), {holds / 40.0:0.0} willows, {bangs / 40.0:0.0} bangs");
    Check(crowded == 0, $"{spec.Name}: no lane fires twice within half a beat, all inside the show ({crowded})");
    Check(holdClash == 0, $"{spec.Name}: nothing in a willow's lane while it's held ({holdClash})");
    Check(bangClash == 0, $"{spec.Name}: stick bangs always come alone ({bangClash})");
    Check(holds > 0 && bangs > 0 || spec.Level == 0 && holds > 0, $"{spec.Name}: willows and bangs both appear");
}
{
    var a = new Chart(Chart.Shows[1], 5);
    var b = new Chart(Chart.Shows[1], 5);
    Check(a.Notes.Select(n => (n.TimeMs, n.Lane, n.X)).SequenceEqual(b.Notes.Select(n => (n.TimeMs, n.Lane, n.X))), "both duel skies get the same rockets from the same seed");
}

// The Fireworks effect on its own, as another game would use it.
{
    var fw = new Fireworks(40, 30, new Random(4)) { OffsetX = 10, OffsetY = 20 };
    fw.Celebrate(6, overTicks: 60);
    var bursts = 0;
    var off = new CheckingDisplay();
    var lit = 0;
    var steps = 0;
    for (; steps < 60 * 20 && (fw.Active || steps < 5); steps++)
    {
        fw.Update();
        bursts = fw.BurstCount;
        var spy = new SpyDisplay();
        fw.Draw(spy);
        fw.Draw(off);
        lit = Math.Max(lit, spy.Count);
        if (spy.Outside(10, 20, 40, 30)) off.OffScreen++;
    }
    Check(bursts == 6, $"Celebrate(6) launches six rockets that each burst ({bursts})");
    Check(off.OffScreen == 0, $"Draw stays inside its area at its offset ({off.OffScreen})");
    Check(lit > 30 && !fw.Active && steps < 60 * 20, $"the show lights up and then goes out by itself ({lit} pixels at most, done after {steps / 60.0:0.0} s)");

    var blank = new SpyDisplay();
    var quiet = new Fireworks(64, 64, new Random(1));
    quiet.Update();
    quiet.Draw(blank);
    Check(blank.Count == 0, "with nothing going on, Draw paints nothing over the scene");

    var words = new Fireworks(64, 64, new Random(2));
    words.Write("GO", 32, 20, Fireworks.Gold, scale: 2, life: 120);
    for (var i = 0; i < 30; i++) words.Update();
    var shown = new SpyDisplay();
    words.Draw(shown);
    Check(shown.Count > 20 && shown.MinX >= 23 && shown.MaxX <= 40, $"Write hangs glitter text where it's put ({shown.Count} pixels, x {shown.MinX}-{shown.MaxX})");

    foreach (var shell in Enum.GetValues<FireworkShell>())
    {
        var one = new Fireworks(64, 64, new Random(3));
        one.Burst(shell, 32, 28, Color.Red, Color.White, 1);
        var peak = 0;
        for (var i = 0; i < 400 && one.Active; i++)
        {
            one.Update();
            var spy = new SpyDisplay();
            one.Draw(spy);
            peak = Math.Max(peak, spy.Count);
        }
        Check(peak > 15 && !one.Active, $"{shell}: bursts and burns out ({peak} pixels at most)");
    }
}

// Speed: ticks follow the clock, not the frame count.
{
    double clock = 0;
    var game = new SkyburstGame(SkyburstMode.Solo, () => clock);
    for (var i = 0; i < 30; i++) { clock += 33.3; game.Update(); }
    var at33 = game.Ticks;
    for (var i = 0; i < 15; i++) { clock += 66.6; game.Update(); }
    Check(Math.Abs(game.Ticks - at33 * 2) <= 2, $"ticks follow the clock ({at33}, then {game.Ticks - at33})");
}

var snapDir = Environment.GetEnvironmentVariable("SKYBURST_SNAP");
var brightest = 0.0;
var brightSum = 0.0;
var brightFrames = 0;

(SkyburstGame Game, int Minutes, int OffScreen) Play(SkyburstMode mode, int seed, Hands p1, Hands? p2, string? snapName = null)
{
    var clock = 0.0;
    var game = new SkyburstGame(mode, () => clock, new Random(seed));
    p1.Game = game;
    if (p2 != null) p2.Game = game;
    var display = new CheckingDisplay();
    var pixels = new PixelDisplay();
    var frames = 0;
    var peakSparks = 0;
    while (game.State == GameOverState.None && frames < 30 * 60 * 15)
    {
        clock += 30 + frames % 4 * 3;
        game.HandleInput(p1);
        if (p2 != null) game.Handle2PInput(p2);
        game.Update();
        game.Draw(display);
        frames++;
        peakSparks = Math.Max(peakSparks, game.Sparks(0));
        if (frames % 6 == 0)
        {
            game.Draw(pixels);
            var light = pixels.MeanLight();
            brightest = Math.Max(brightest, light);
            brightSum += light;
            brightFrames++;
        }
        var range = Environment.GetEnvironmentVariable("SKYBURST_FRAMES")?.Split('-').Select(int.Parse).ToArray();
        var inRange = range != null ? frames >= range[0] && frames <= range[1] && frames % 2 == 0 : frames % 90 == 0;
        if (snapName != null && snapDir != null && inRange)
        {
            game.Draw(pixels);
            pixels.Save(Path.Combine(snapDir, $"{snapName}-{frames:00000}.ppm"));
        }
    }
    if (peakSparks > 2300) Console.WriteLine($"     note: {peakSparks} sparks at the peak");
    return (game, frames * 34 / 1000 / 60, display.OffScreen);
}

// A perfect player: every rocket perfect, never booed, finishes all three shows.
{
    var (game, minutes, off) = Play(SkyburstMode.Solo, 1, new Hands(0, new Random(1), errorMs: 0, missRate: 0), null, "perfect");
    Console.WriteLine($"     perfect: {game.State} after {minutes} min, score {game.FinalScore}, best combo {game.BestCombo(0)}, " +
                      $"perfect/good/ok/miss {game.Count(0, Grade.Perfect)}/{game.Count(0, Grade.Good)}/{game.Count(0, Grade.Ok)}/{game.Count(0, Grade.Miss)}");
    Check(game.State == GameOverState.EndOfGame && game.ShowNumber == 2 && game.Booed(0) == 0, "a perfect player sees out all three shows");
    Check(game.Count(0, Grade.Miss) == 0 && game.Count(0, Grade.Ok) == 0, "spot-on timing is never judged a miss or an ok");
    Check(game.Count(0, Grade.Perfect) > 0 && game.Count(0, Grade.Good) <= game.Count(0, Grade.Perfect) / 20, "spot-on timing is judged perfect (allowing for frame steps)");
    Check(minutes is >= 3 and <= 6, $"a full game lasts 3 to 6 minutes ({minutes})");
    Check(off == 0, $"nothing drawn off screen ({off})");
}

// Nobody playing: the crowd boos them off in the first show.
{
    var (game, minutes, _) = Play(SkyburstMode.Solo, 2, new Hands(0, new Random(2), errorMs: 0, missRate: 1), null);
    Check(game.State == GameOverState.EndOfGame && game.ShowNumber == 0 && game.Booed(0) == 1, $"an idle player is booed off the first show ({game.State}, show {game.ShowNumber + 1})");
}

// Mashing every button all the time doesn't work either.
{
    var (game, _, _) = Play(SkyburstMode.Solo, 3, new Hands(0, new Random(3), errorMs: 0, missRate: 0) { Masher = true }, null);
    Check(game.Booed(0) == 1 && game.ShowNumber == 0 && game.Count(0, Grade.Perfect) < 10,
        $"a masher gets booed off the first show ({game.Count(0, Grade.Perfect)} perfect, booed {game.Booed(0)}, show {game.ShowNumber + 1}, {game.State})");
}

// Newcomers: shaky timing and a quarter of the rockets missed. The first show is where they learn,
// so most should see it out; and nobody is booed in its first eight bars.
{
    var throughFirst = 0;
    var reached = new int[3];
    var earliestBoo = double.MaxValue;
    for (var seed = 30; seed < 40; seed++)
    {
        var hands = new Hands(0, new Random(seed), errorMs: 120, missRate: 0.25);
        var (game, _, _) = Play(SkyburstMode.Solo, seed, hands, null);
        if (game.ShowNumber > 0 || game.Booed(0) == 0) throughFirst++;
        reached[game.Booed(0) == 0 ? 2 : game.ShowNumber]++;
        if (game.ShowNumber == 0 && game.Booed(0) > 0) earliestBoo = Math.Min(earliestBoo, hands.BooedAtBeat);
    }
    Console.WriteLine($"     newcomers: booed in Harbour {10 - throughFirst}, booed in Carnival {reached[1]}, reached New Year {reached[2]} (of 10)");
    Check(throughFirst >= 8, $"most newcomers see out the first show ({throughFirst}/10)");
    Check(earliestBoo >= 32, $"nobody is booed in the first show's first eight bars (earliest beat {(earliestBoo == double.MaxValue ? "none" : earliestBoo.ToString("0"))})");
}
{
    // The crowd still has teeth: missing half the rockets gets you booed before the end.
    var booed = 0;
    for (var seed = 50; seed < 56; seed++)
    {
        var (game, _, _) = Play(SkyburstMode.Solo, seed, new Hands(0, new Random(seed), errorMs: 120, missRate: 0.5), null);
        if (game.Booed(0) > 0) booed++;
    }
    Check(booed >= 5, $"a player missing half the rockets is booed off before the end ({booed}/6)");
}
{
    // The worst case for the grace: nobody playing at all is still booed in the first show, just after it.
    var hands = new Hands(0, new Random(41), errorMs: 0, missRate: 1);
    var (game, _, _) = Play(SkyburstMode.Solo, 41, hands, null);
    Check(game.Booed(0) == 1 && hands.BooedAtBeat >= 32 && hands.BooedAtBeat < 64, $"an idle player is booed soon after the grace ends (beat {hands.BooedAtBeat:0})");
}

// People: a decent player and a shaky one.
foreach (var (error, miss, label) in new[] { (45.0, 0.03, "decent"), (90.0, 0.08, "shaky") })
{
    var scores = new List<int>();
    var finished = 0;
    for (var seed = 10; seed < 13; seed++)
    {
        var (game, _, off) = Play(SkyburstMode.Solo, seed, new Hands(0, new Random(seed), error, miss), null, seed == 10 && label == "decent" ? "decent" : null);
        scores.Add(game.FinalScore);
        if (game.Booed(0) == 0) finished++;
        Check(game.State == GameOverState.EndOfGame && off == 0, $"{label} {seed}: ends properly, nothing off screen");
        Console.WriteLine($"     {label} {seed}: score {game.FinalScore}, show {game.ShowNumber + 1}, best combo {game.BestCombo(0)}, " +
                          $"p/g/o/m {game.Count(0, Grade.Perfect)}/{game.Count(0, Grade.Good)}/{game.Count(0, Grade.Ok)}/{game.Count(0, Grade.Miss)}");
    }
    Check(label == "shaky" || finished == 3, $"{label}: sees out all three shows ({finished}/3)");
}

// Duels: the better hand wins from either seat.
{
    var p1Wins = 0;
    var p2Wins = 0;
    for (var seed = 20; seed < 26; seed++)
    {
        var better = seed % 2;
        var hands = new[] { new Hands(0, new Random(seed), better == 0 ? 30 : 95, better == 0 ? 0.01 : 0.1), new Hands(1, new Random(seed + 1), better == 1 ? 30 : 95, better == 1 ? 0.01 : 0.1) };
        var (game, minutes, off) = Play(SkyburstMode.Duel, seed, hands[0], hands[1], seed == 20 ? "duel" : null);
        Console.WriteLine($"     duel {seed}: {game.State} after {minutes} min, {game.Score(0)} - {game.Score(1)}");
        Check(game.State == (better == 0 ? GameOverState.Player1Wins : GameOverState.Player2Wins), $"duel {seed}: the steadier hand wins ({game.State})");
        Check(game.FinalScore == 0 && off == 0, $"duel {seed}: no high-score entry, nothing off screen");
        if (game.State == GameOverState.Player1Wins) p1Wins++;
        if (game.State == GameOverState.Player2Wins) p2Wins++;
    }
    Check(p1Wins > 0 && p2Wins > 0, $"both seats win duels ({p1Wins}-{p2Wins})");
}

var mean = brightSum / Math.Max(1, brightFrames);
Console.WriteLine($"     light: mean {mean:0.0}/255 per channel, brightest frame {brightest:0.0}");
Check(mean < 30 && brightest < 80, "the screen stays dark enough for the box's supply (mean under 30, peak under 80)");

Check(Audio.PlayCount("skyburst burst") > 0, "bursts make sounds");

// The music: each show's track, rendered as the cabinet would. SKYBURST_WAV=<dir> saves them to listen to.
foreach (var spec in Chart.Shows)
{
    var chart = new Chart(spec, 7);
    var timer = System.Diagnostics.Stopwatch.StartNew();
    var track = SkyburstMusic.For(chart).Samples;
    var took = timer.ElapsedMilliseconds;
    var peak = track.Max(Math.Abs);
    var seconds = track.Length / (double)Sound.Rate;
    var showSeconds = chart.EndMs / 1000;
    Check(Audio.PlayCount($"skyburst {spec.Name.ToLowerInvariant()} music") > 0, $"{spec.Name}: its music plays");
    Check(peak is > 0.3f and < 1.1f, $"{spec.Name}: the music leaves room for the fireworks (peak {peak:0.00}, rendered in {took} ms)");
    Check(seconds > showSeconds + 4 && seconds < showSeconds + 9, $"{spec.Name}: it lasts through the closing barrage ({seconds - showSeconds:0.0} s past the last bar)");
    Check(chart.Notes.All(n => n.Pitch is > 400 and < 2000), $"{spec.Name}: every rocket has a lead note");
    // The sound gets louder right at the rockets' moments: energy just after against just before.
    double Energy(double ms, double length) { var a = (int)(ms / 1000 * Sound.Rate); return Enumerable.Range(a, (int)(length / 1000 * Sound.Rate)).Sum(i => (double)track[i] * track[i]); }
    var onBeat = chart.Notes.Count(n => Energy(n.TimeMs, 25) > Energy(n.TimeMs - 25, 25));
    Check(onBeat > chart.Notes.Count * 0.9, $"{spec.Name}: rockets land on the music's notes ({onBeat}/{chart.Notes.Count})");
    var wavDir = Environment.GetEnvironmentVariable("SKYBURST_WAV");
    if (wavDir == null) continue;
    using var wav = new BinaryWriter(File.Create(Path.Combine(wavDir, $"{spec.Name.ToLowerInvariant().Replace(' ', '-')}.wav")));
    wav.Write("RIFF"u8); wav.Write(36 + track.Length * 2); wav.Write("WAVEfmt "u8); wav.Write(16);
    wav.Write((short)1); wav.Write((short)1); wav.Write(Sound.Rate); wav.Write(Sound.Rate * 2); wav.Write((short)2); wav.Write((short)16);
    wav.Write("data"u8); wav.Write(track.Length * 2);
    foreach (var s in track) wav.Write((short)(Math.Clamp(s * 0.85f, -1, 1) * 32767));
}

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

/// <summary>
/// Fires one seat's rockets like a person: each press lands off the moment by a random amount
/// (normally spread), some rockets are just missed, willows are held to the end, bangs get the stick,
/// and the grand finale is pulled as soon as it's ready.
/// </summary>
class Hands : IPlayerConsole
{
    private readonly int seat;
    private readonly Random random;
    private readonly double errorMs, missRate;
    private readonly Dictionary<Note, double> plan = new();
    private readonly bool[] down = new bool[4];
    private readonly Note?[] holding = new Note?[4];
    private bool grandDown;
    public SkyburstGame Game = null!;
    public bool Masher;

    public Hands(int seat, Random random, double errorMs, double missRate)
    {
        this.seat = seat;
        this.random = random;
        this.errorMs = errorMs;
        this.missRate = missRate;
    }

    public JoystickDirection ReadJoystick()
    {
        Decide();
        if (grandDown) return JoystickDirection.Down;
        return down[3] ? JoystickDirection.Up : JoystickDirection.None;
    }

    public Buttons ReadButtons()
    {
        var b = Buttons.None;
        if (down[0]) b |= Buttons.Red;
        if (down[1]) b |= Buttons.Green;
        if (down[2]) b |= Buttons.Blue;
        return b;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }

    private int frame;

    /// <summary>The show's beat when this seat was booed off, or infinity.</summary>
    public double BooedAtBeat = double.PositiveInfinity;

    private void Decide()
    {
        frame++;
        if (Game.Booed(seat) > 0 && double.IsPositiveInfinity(BooedAtBeat)) BooedAtBeat = Game.ChartOf(seat).BeatAt(Game.ShowMs);
        if (Masher)
        {
            for (var l = 0; l < 4; l++) down[l] = (frame + l) % 2 == 0;
            return;
        }
        var ms = Game.ShowMs + 17;
        var wasDown = (bool[])down.Clone();
        Array.Clear(down);
        grandDown = Game.GrandMeter(seat) >= 1 && Game.Firing && !grandDown;
        if (!Game.Firing) return;
        for (var l = 0; l < 4; l++)
        {
            var h = holding[l];
            if (h == null) continue;
            if (ms < h.EndMs + 20) down[l] = true;
            else holding[l] = null;
        }
        foreach (var n in Game.ChartOf(seat).Notes)
        {
            if (n.TimeMs - ms > 400) break;
            if (n.Judged) continue;
            if (!plan.TryGetValue(n, out var at))
            {
                at = random.NextDouble() < missRate ? double.MaxValue : n.TimeMs + Gaussian() * errorMs;
                plan[n] = at;
            }
            var l = (int)n.Lane;
            if (ms >= at && !wasDown[l] && !down[l])
            {
                down[l] = true;
                plan[n] = double.MaxValue;
                if (n.Hold) holding[l] = n;
            }
        }
    }

    private double Gaussian()
    {
        var u = 1 - random.NextDouble();
        var v = random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v);
    }
}

class SpyDisplay : IDisplay
{
    public int Count, MinX = int.MaxValue, MaxX = int.MinValue, MinY = int.MaxValue, MaxY = int.MinValue;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        Count++;
        (MinX, MaxX, MinY, MaxY) = (Math.Min(MinX, x), Math.Max(MaxX, x), Math.Min(MinY, y), Math.Max(MaxY, y));
    }
    public bool Outside(int x, int y, int w, int h) => Count > 0 && (MinX < x || MaxX >= x + w || MinY < y || MaxY >= y + h);
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }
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
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }

    public double MeanLight()
    {
        var sum = 0.0;
        foreach (var c in pixels) sum += c.R + c.G + c.B;
        return sum / (64 * 64 * 3);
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
