// Headless checks for Hot Pass, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/HotPassSim [shifts]
// Checks the kitchens (shape, who can reach what, The Pass really needing both cooks, Stall War
// mirrored), the rules for throwing, burning and fire, then plays whole shifts with computer
// cooks in every kitchen and mode through the game itself: it must end, never draw off the
// screen, stay inside the panel's power budget, and land the star lines where they're meant to be.
// HOTPASS_SNAP=<dir> saves frames as PPM.
using System.Drawing;
using Core;
using Core.Display;
using HotPass;
using HotPass.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var shifts = args.Length > 0 ? int.Parse(args[0]) : 12;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- Kitchens ----------
static HashSet<(int, int)> Region(Kitchen k, (int X, int Y) from)
{
    var seen = new HashSet<(int, int)> { from };
    var q = new Queue<(int, int)>();
    q.Enqueue(from);
    while (q.Count > 0)
    {
        var (x, y) = q.Dequeue();
        foreach (var (dx, dy) in Kitchen.Dirs)
            if (k.Floor(x + dx, y + dy) && seen.Add((x + dx, y + dy))) q.Enqueue((x + dx, y + dy));
    }
    return seen;
}
static bool Reaches(Kitchen k, HashSet<(int, int)> region, char ch) =>
    k.Stations.Any(t => t.Ch == ch && Kitchen.Dirs.Any(d => region.Contains((t.X + d.Item1, t.Y + d.Item2))));

foreach (var plan in Layouts.Shifts.Append(Layouts.War))
{
    Check(plan.Rows.Length == 13 && plan.Rows.All(r => r.Length == 13), $"{plan.Name} is 13x13 tiles");
    var k = new Kitchen(plan, 2, plan == Layouts.War, 1);
    for (var s = 0; s < 2; s++)
    {
        var (sx, sy) = plan.Starts[s];
        Check(k.Floor(sx, sy), $"{plan.Name}: seat {s + 1} starts on the floor");
    }
    var parts = plan.Recipes.SelectMany(r => new[] { r.A, r.B }).Distinct().ToArray();
    if (plan == Layouts.Pass)
    {
        var p1 = Region(k, plan.Starts[0]);
        var p2 = Region(k, plan.Starts[1]);
        Check(!p1.Overlaps(p2), "THE PASS: the two sides don't meet");
        Check("TGNMB".All(c => Reaches(k, p1, c)) && !"TGNMB".Any(c => Reaches(k, p2, c)), "THE PASS: crates and boards only on P1's side");
        Check("PRSHXE".All(c => Reaches(k, p2, c)) && !"PRSHX".Any(c => Reaches(k, p1, c)), "THE PASS: stove, racks, hatch and bin only on P2's side");
        Check(Reaches(k, p1, '=') && Reaches(k, p2, '='), "THE PASS: both sides reach the pass counter");
    }
    else if (plan == Layouts.War)
    {
        var sym = Enumerable.Range(0, 13).All(y => Enumerable.Range(0, 13).All(x => plan.Rows[y][x] == plan.Rows[12 - y][12 - x]));
        Check(sym, "STALL WAR is point-symmetric, so neither seat has the better half");
        for (var s = 0; s < 2; s++)
        {
            var r = Region(k, plan.Starts[s]);
            Check(r.All(c => k.Side(c.Item1) == s) && "TGNMBPRSHXE".All(c => Reaches(k, r, c)), $"STALL WAR: seat {s + 1} has a whole kitchen on its own side");
        }
    }
    else
    {
        var r = Region(k, plan.Starts[0]);
        Check(r.Contains(plan.Starts[1]), $"{plan.Name}: one open room");
        var need = parts.Select(p => "TGNM"[(int)p]).Append('S').Append('H').Append('X').ToList();
        if (parts.Contains(Part.Tomato) || parts.Contains(Part.Greens)) need.Add('B');
        if (parts.Contains(Part.Noodles)) need.Add('P');
        if (parts.Contains(Part.Meat)) need.AddRange(new[] { 'R', 'E' });
        Check(need.All(c => Reaches(k, r, c)), $"{plan.Name}: every station its dishes need is reachable");
    }
}

// ---------- Rules ----------
{
    // A tomato thrown at a free board lands on it.
    var k = new Kitchen(Layouts.Cart, 2, false, 3);
    var c = k.Chefs[0];
    c.X = 3.5f; c.Y = 1.5f; c.Fx = -1; c.Fy = 0;
    c.Hold = Item.Food(Part.Tomato);
    k.Chefs[1].X = 10.5f; k.Chefs[1].Y = 9.5f;
    var held = new[] { new ChefInput { Blue = true }, default };
    for (var i = 0; i < Kitchen.ThrowHold + 2; i++) k.Step(held);
    k.Step(new ChefInput[2]);
    for (var i = 0; i < 30; i++) k.Step(new ChefInput[2]);
    Check(c.Hold == null && k.At(0, 1)!.Item is { Part: Part.Tomato }, "a held Blue throws a raw tomato onto the board 3 tiles away");

    // A tap of Blue dashes instead.
    c.Hold = Item.Food(Part.Greens);
    c.Fx = 1;
    var x0 = c.X;
    k.Step(held);
    k.Step(new ChefInput[2]);
    for (var i = 0; i < 12; i++) k.Step(new ChefInput[2]);
    Check(c.Hold != null && c.X - x0 > 1, $"a tap of Blue with food in hand dashes and keeps the food ({c.X - x0:0.0} tiles)");

    // Chopping takes the tuned time.
    c.Hold = null;
    k.At(0, 3)!.Item = Item.Food(Part.Greens);
    c.X = 1.5f; c.Y = 3.5f; c.Fx = -1; c.Fy = 0;
    var green = new[] { new ChefInput { Green = true }, default };
    var ticks = 0;
    while (k.At(0, 3)!.Item!.Prep == Prep.Raw && ticks < 500) { k.Step(green); ticks++; }
    Check(Math.Abs(ticks - Kitchen.ChopTicks) <= 1, $"greens chop in {ticks} ticks ({Kitchen.ChopTicks} tuned)");

    // Plating needs a ticket that wants it.
    var plate = Item.Plate();
    k.At(4, 4)!.Item = plate;
    Check(k.CanAdd(plate.Parts, Part.Greens) && !k.CanAdd(new List<Part> { Part.Greens, Part.Greens }, Part.Tomato), "plates take only parts some ticket wants, at most two");
}
{
    // Burn and fire on The Pass: meat burns, the grill lights once, fire spreads, the extinguisher puts it out.
    var k = new Kitchen(Layouts.Pass, 2, false, 4);
    var grill = k.Stations.First(t => t.Ch == 'R');
    grill.Item = Item.Food(Part.Meat);
    var none = new ChefInput[2];
    var cookedAt = -1; var burntAt = -1; var fireAt = -1;
    for (var i = 0; i < 1000 && fireAt < 0; i++)
    {
        k.Step(none);
        if (cookedAt < 0 && grill.Item!.Prep == Prep.Done) cookedAt = i;
        if (burntAt < 0 && grill.Item!.Prep == Prep.Burnt) burntAt = i;
        if (grill.Fire > 0) fireAt = i;
    }
    Check(cookedAt is > 200 and < 260 && burntAt > cookedAt + 200 && fireAt > burntAt, $"meat grills at {cookedAt / 60.0:0.0}s, burns at {burntAt / 60.0:0.0}s, lights at {fireAt / 60.0:0.0}s");
    for (var i = 0; i < Kitchen.SpreadTicks + 2; i++) k.Step(none);
    Check(k.Fires == 2, $"fire spreads to a neighbour after {Kitchen.SpreadTicks / 60.0:0.0}s ({k.Fires} burning)");
    var c = k.Chefs[1];
    c.Hold = Item.Extinguisher();
    var sprayed = 0;
    foreach (var f in k.Stations.Where(t => t.Fire > 0).ToList())
    {
        var spot = Kitchen.Dirs.Select(d => (X: f.X + d.Item1, Y: f.Y + d.Item2, d)).FirstOrDefault(p => k.Floor(p.X, p.Y));
        if (spot.d == default) continue;
        c.X = spot.X + 0.5f; c.Y = spot.Y + 0.5f; c.Fx = -spot.d.Item1; c.Fy = -spot.d.Item2;
        var spray = new[] { default, new ChefInput { Green = true } };
        for (var i = 0; i < 200 && f.Fire > 0; i++) { k.Step(spray); sprayed++; }
    }
    Check(k.Fires == 0, $"the extinguisher puts both fires out ({sprayed / 60.0:0.0}s of spraying)");
    for (var i = 0; i < 300; i++) k.Step(none);
    Check(k.Fires == 0 && grill.Item?.Prep == Prep.Burnt, "a burnt skewer left on the grill doesn't light it again");
}

// ---------- Whole shifts ----------
var snap = Environment.GetEnvironmentVariable("HOTPASS_SNAP");
if (snap != null) Directory.CreateDirectory(snap);

(int Served, int Coins, int Stars, int Missed, int Fires, double Mean, double Peak, int Off, GameOverState State, int C1, int C2) Play(HotPassMode mode, int kitchen, bool[] bots, int seed, string? snapName = null)
{
    var t = 0.0;
    var game = new HotPassGame(mode, () => t, new Random(seed), bots, kitchen);
    var display = new CheckingDisplay();
    var pix = new PixelDisplay();
    double sum = 0, peak = 0;
    var frames = 0;
    var fires = 0;
    var lastFires = 0;
    for (var step = 0; step < 60 * 60 * 5 && game.State == GameOverState.None; step++)
    {
        t += 1000.0 / 60;
        game.Update();
        var k = game.Kitchen!;
        if (k.Fires > lastFires) fires += k.Fires - lastFires;
        lastFires = k.Fires;
        if (step % 30 == 0)
        {
            game.Draw(display);
            if (game.Now == HotPassGame.Phase.Shift)
            {
                sum += game.FrameMean;
                peak = Math.Max(peak, game.FrameMean);
                frames++;
            }
            if (snapName != null && step % 600 == 0)
            {
                game.Draw(pix);
                pix.Save(Path.Combine(snap!, $"{snapName}-{step / 60:000}.ppm"));
            }
        }
    }
    var kk = game.Kitchen!;
    return (kk.Served, kk.Coins[0], game.Stars, kk.Missed, fires, sum / Math.Max(1, frames), peak, display.OffScreen, game.State, kk.Coins[0], kk.Coins[1]);
}

var allMeans = new List<double>();
var off = 0;
var stuck = 0;
foreach (var (mode, label) in new[] { (HotPassMode.Coop, "CO-OP"), (HotPassMode.Solo, "1P") })
    for (var ki = 0; ki < Layouts.Shifts.Length; ki++)
    {
        var plan = Layouts.Shifts[ki];
        var runs = Enumerable.Range(0, shifts).Select(s => Play(mode, ki, new[] { true, mode == HotPassMode.Coop }, 100 + s, s == 0 && snap != null ? $"{plan.Key}-{label}" : null)).ToList();
        foreach (var r in runs) { allMeans.Add(r.Mean); off += r.Off; if (r.State == GameOverState.None) stuck++; }
        var two = runs.Count(r => r.Stars >= 2) * 100 / runs.Count;
        var three = runs.Count(r => r.Stars >= 3) * 100 / runs.Count;
        var one = runs.Count(r => r.Stars >= 1) * 100 / runs.Count;
        Console.WriteLine($"     {plan.Name} {label}: served {runs.Min(r => r.Served)}-{runs.Max(r => r.Served)} (avg {runs.Average(r => r.Served):0.0}), coins {runs.Min(r => r.Coins)}-{runs.Max(r => r.Coins)} avg {runs.Average(r => r.Coins):0}, missed avg {runs.Average(r => r.Missed):0.0}, fires avg {runs.Average(r => r.Fires):0.0}; stars 1+ {one}%, 2+ {two}%, 3 {three}%; light {runs.Average(r => r.Mean):0.0} peak {runs.Max(r => r.Peak):0.0}\n       coins sorted: {string.Join(" ", runs.Select(r => r.Coins).Order())}");
        if (mode == HotPassMode.Coop)
            Check(two is >= 55 and <= 85 && three is >= 15 and <= 40, $"{plan.Name} CO-OP: strong bots earn 2 stars in {two}% and 3 in {three}% of shifts (aim 60-75 and 20-35)");
        else
            Check(one >= 70 && three <= 40, $"{plan.Name} 1P: a strong cook with the sous-chef earns a star in {one}%, 3 stars in {three}%");
    }

{
    // The sous-chef on its own can't run The Pass: it never gets food from the other side.
    var r = Play(HotPassMode.Solo, 1, new[] { false, false }, 7);
    Check(r.Served == 0, $"THE PASS can't be cooked by one side alone ({r.Served} served by the sous-chef with nobody on the prep side)");
    var c = Play(HotPassMode.Solo, 0, new[] { false, false }, 7);
    Check(c.Served > 0, $"in CORNER CART the sous-chef cooks on its own ({c.Served} served)");
}
{
    var runs = Enumerable.Range(0, shifts).Select(s => Play(HotPassMode.Versus, 0, new[] { true, true }, 300 + s, s == 0 && snap != null ? "war" : null)).ToList();
    foreach (var r in runs) { allMeans.Add(r.Mean); off += r.Off; if (r.State == GameOverState.None) stuck++; }
    int w1 = runs.Count(r => r.State == GameOverState.Player1Wins), w2 = runs.Count(r => r.State == GameOverState.Player2Wins);
    Console.WriteLine($"     STALL WAR: P1 {w1}, P2 {w2}, draws {runs.Count - w1 - w2}; coins avg {runs.Average(r => r.C1):0} vs {runs.Average(r => r.C2):0}, served avg {runs.Average(r => r.Served):0.0}; light {runs.Average(r => r.Mean):0.0} peak {runs.Max(r => r.Peak):0.0}");
    Check(Math.Abs(w1 - w2) <= Math.Max(2, shifts / 3) && runs.All(r => r.Served >= 6), "STALL WAR is even between the seats and busy");
}
Check(stuck == 0, $"every shift ends ({stuck} never did)");
Check(off == 0, $"nothing is drawn off the screen ({off} pixels)");
Check(allMeans.Max() <= 25, $"the panel averages {allMeans.Average():0.0}/255 in shifts, at most {allMeans.Max():0.0} (limit 25)");

Check(Core.Sounds.Audio.PlayCount("hot pass polka") > 0, "music: hot pass polka plays");

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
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
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { SetPixel(x, y, color); }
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

    public void Save(string path)
    {
        using var f = File.Create(path);
        var head = System.Text.Encoding.ASCII.GetBytes("P6 64 64 255\n");
        f.Write(head);
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var c = pixels[x, y];
            f.WriteByte(c.R);
            f.WriteByte(c.G);
            f.WriteByte(c.B);
        }
    }
}
