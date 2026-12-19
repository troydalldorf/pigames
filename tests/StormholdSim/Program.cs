// Run with dotnet run --project tests/StormholdSim. An optional directory receives table snapshots (PPM).
using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Pinball;
using Core.Sounds;
using Stormhold;
using Phase = Stormhold.StormholdGame.Phase;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("FAILED: " + name);
    Console.WriteLine($"ok  {name}");
}

const float Dt = 1f / 1200;
void Run(Table t, float seconds, Action<int>? each = null)
{
    var n = (int)(seconds * 1200);
    for (var i = 0; i < n; i++)
    {
        each?.Invoke(i);
        t.World.Step(Dt);
    }
}
PinBall Drop(Table t, float x, float y, float vx = 0, float vy = 0)
{
    t.World.Balls.Clear();
    var b = new PinBall(x, y) { Vx = vx, Vy = vy, RollX = vx, RollY = vy };
    t.World.Balls.Add(b);
    return b;
}

// High scores go to a scratch folder; Card Sharp's tables are copied into Stormhold's once.
var data = Path.Combine(Path.GetTempPath(), "stormhold-sim-" + Environment.ProcessId);
Environment.SetEnvironmentVariable("PIGAMES_DATA", data);
Directory.CreateDirectory(Path.Combine(data, "highscores"));
File.WriteAllText(Path.Combine(data, "highscores", "card-sharp-1p.json"), "[{\"Name\":\"TRY\",\"Score\":41230}]");
_ = new StormholdGame(1, () => 0);
Check(File.ReadAllText(Path.Combine(data, "highscores", "stormhold-1p.json")).Contains("41230"), "Card Sharp's high scores carry over to Stormhold");
File.WriteAllText(Path.Combine(data, "highscores", "card-sharp-1p.json"), "[{\"Name\":\"NEW\",\"Score\":5}]");
_ = new StormholdGame(1, () => 0);
Check(File.ReadAllText(Path.Combine(data, "highscores", "stormhold-1p.json")).Contains("41230"), "and only once: Stormhold's own table is never overwritten");

// ---------------- bots ----------------
// A blind bot flips whenever a ball is near a flipper. An aiming bot cradles the ball, reads the lit shot
// and uses a flip timing found on the bare table to make it. BOTS=n plays n games of each and prints where
// the points came from.
Dictionary<(int Side, string Out), int> FindShots()
{
    var outcomes = new string[2, 50];
    for (var side = 0; side < 2; side++)
    for (var release = 0; release < 50; release++)
    {
        var t = new Table();
        var f = side == 0 ? t.Left : t.Right;
        var other = side == 0 ? t.Right : t.Left;
        f.Held = true;
        Run(t, 0.2f);
        var b = Drop(t, side == 0 ? 200 : 278, 650);
        Run(t, 3);
        string? got = null;
        t.World.RailExit = (_, r, done) => { if (done) got ??= r.Tag == Table.GaleTag ? "gale" : "skybridge"; };
        t.World.PartHit = (_, c, speed) =>
        {
            if (c.Kind == PartKind.Target && c.Tag >= Table.DropTag) got ??= "wards";
            else if (c.Kind == PartKind.Target && speed > 150) got ??= "rune";
        };
        f.Held = false;
        Run(t, release / 60f);
        f.Held = true;
        Run(t, 2.5f, i =>
        {
            if (i == 40 * 20) f.Held = false;
            if (got == null && (b.X - Table.Saucer.X) * (b.X - Table.Saucer.X) + (b.Y - Table.Saucer.Y) * (b.Y - Table.Saucer.Y) < Table.SaucerRadius * Table.SaucerRadius && b.Speed < 1300) got = "tower";
            if (got == null && i > 600 && b.Y > 730 && b.Y < 820 && (side == 0 ? b.X > 255 : b.X < 223) && other.Distance(b.X, b.Y, out _, out _, out _) < PinBall.Radius + 2) got = "pass";
        });
        outcomes[side, release] = got ?? "-";
    }
    // For each shot, the timing in the middle of the longest run of timings that make it.
    var best = new Dictionary<(int, string), (int Release, int Run)>();
    for (var side = 0; side < 2; side++)
    for (var r0 = 0; r0 < 50; r0++)
    {
        var o = outcomes[side, r0];
        if (o == "-") continue;
        var r1 = r0;
        while (r1 + 1 < 50 && outcomes[side, r1 + 1] == o) r1++;
        var run = r1 - r0 + 1;
        if (!best.TryGetValue((side, o), out var cur) || run > cur.Run) best[(side, o)] = ((r0 + r1) / 2, run);
    }
    if (Environment.GetEnvironmentVariable("SHOTS") != null)
        for (var side = 0; side < 2; side++)
            Console.WriteLine($"    {(side == 0 ? "left " : "right")}: {string.Join(" ", Enumerable.Range(0, 50).Select(i => outcomes[side, i] == "-" ? "." : outcomes[side, i][..2]))}");
    return best.ToDictionary(kv => kv.Key, kv => kv.Value.Release);
}

Input Blind(StormholdGame g)
{
    var input = Input.None;
    if (g.Stage == Phase.Plunge) return g.Tick % 80 < 50 ? Input.Pull : Input.None;
    if (g.Choosing) return g.Tick % 2 == 0 ? Input.Action : Input.None;
    foreach (var b in g.Balls)
        if (b.Y > 735 && b.Y < 815 && b.Vy > -200 && (b.Speed > 60 || g.Tick % 50 < 6)) input |= b.X < 239 ? Input.Left : Input.Right;
    return input;
}

/// <summary>
/// One game by a bot. accuracy &lt; 0: the blind flipper. Otherwise the bot catches the ball on a flipper and,
/// that often, makes the shot the lights ask for (the ball is sent into that shot); the rest of the time it
/// flips at a random moment. Comparing accuracy 0.6 with 0 measures what aiming is worth under these rules.
/// </summary>
(int Score, double Seconds, int Modes, int Tempests) PlayBot(int seed, double accuracy)
{
    var r = new Rig(1, seed) { Drawing = false };
    var g = r.Game;
    var rng = new Random(seed * 7 + 1);
    int shootSide = -1, shootT = 0, shootRelease = 0, still = 0;
    var ticks = 0;
    string Want()
    {
        if (g.Running != StormholdGame.Mission.None)
            foreach (var s in Enum.GetValues<StormholdGame.Shot>())
                if (g.ModeLit(s)) return s.ToString();
        if (g.Tempest) return g.SuperLit ? "Tower" : g.JackpotShot.ToString();
        if (g.Eye) return "Skybridge";
        if (g.TowerLit) return "Tower";
        // Nothing urgent: switch to an aimed shot it didn't just make, the lowest on its ladder.
        var pick = new[] { 0, 1, 2 }.Where(i => i != g.LastLadder).MinBy(g.LadderLevel);
        return pick switch { 0 => "Skybridge", 1 => "Gale", _ => "Tower" };
    }
    void Make(PinBall b, string want)
    {
        switch (want)
        {
            case "Skybridge" or "Gale":
                var rail = want == "Gale" ? g.Table.Gale : g.Table.Skybridge;
                var (mx, my) = rail.At(0);
                var (tx, ty) = rail.Tangent(1);
                (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx, my + 6, tx * 2800, ty * 2800, tx * 2800, ty * 2800);
                break;
            case "Tower":
                (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
                break;
            case "Wards":
                var d = g.Table.Drops.FirstOrDefault(x => x.Active);
                if (d == null) { Make(b, "Skybridge"); return; }
                (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = ((d.X0 + d.X1) / 2, d.Y0 + 40, 0, -2000, 0, -2000);
                break;
            default:
                var c = g.Table.Runes[want.StartsWith("Rune") && want.Length == 5 ? want[4] - '0' : rng.Next(3)];
                (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (c.X0 - 30, (c.Y0 + c.Y1) / 2, 1500, 0, 1500, 0);
                break;
        }
    }
    while (g.State == GameOverState.None && ticks < 60 * 60 * 30)
    {
        Input input;
        if (accuracy < 0 || g.Stage == Phase.Plunge || g.Choosing) input = Blind(g);
        else
        {
            input = Input.None;
            var free = g.Balls.Where(b => !b.Frozen && b.Rail == null).ToList();
            var lead = free.Count == 0 ? null : free.MaxBy(b => b.Y);
            if (shootSide >= 0)
            {
                var t = shootT++;
                if (t >= shootRelease && t < shootRelease + 30) input |= shootSide == 0 ? Input.Left : Input.Right;
                if (t >= shootRelease + 30) shootSide = -1;
            }
            else if (lead != null && lead.Y > 690 && lead.Y < 815)
            {
                var side = lead.X < 239 ? 0 : 1;
                input |= side == 0 ? Input.Left : Input.Right;
                still = lead.Speed < 25 ? still + 1 : 0;
                if (still >= 20)
                {
                    still = 0;
                    if (rng.NextDouble() < accuracy) Make(lead, Want());
                    else
                    {
                        // A miss: let go and flip at a random moment.
                        shootSide = side;
                        shootT = 0;
                        shootRelease = 6 + rng.Next(40);
                        input &= ~(side == 0 ? Input.Left : Input.Right);
                    }
                }
            }
            foreach (var b in free)
                if (b != lead && b.Y > 735 && b.Y < 815 && b.Vy > -200 && b.Speed > 60)
                {
                    var bs = b.X < 239 ? 0 : 1;
                    if (bs != shootSide) input |= bs == 0 ? Input.Left : Input.Right;
                }
        }
        r.Step(input);
        ticks++;
    }
    return (g.FinalScore, ticks / 60.0, g.Players[0].MissionsDone, g.Players[0].Tempests);
}

(int Median, double Mean, double Seconds, Dictionary<string, long> Ledger, double Modes, double Tempests) Bots(int games, double accuracy)
{
    StormholdGame.Ledger = new();
    var scores = new List<int>();
    var secs = 0.0;
    double modes = 0, tempests = 0;
    for (var seed = 0; seed < games; seed++)
    {
        var (score, s, m, t) = PlayBot(seed, accuracy);
        scores.Add(score);
        secs += s;
        modes += m;
        tempests += t;
    }
    var ledger = StormholdGame.Ledger;
    StormholdGame.Ledger = null;
    foreach (var (k, v) in ledger.Where(kv => kv.Key.StartsWith('#')).ToList()) { Console.WriteLine($"    {k}: {v} ({(double)v / games:0.0} a game)"); ledger.Remove(k); }
    return (scores.Order().ElementAt(scores.Count / 2), scores.Average(), secs / games, ledger, modes / games, tempests / games);
}

if (Environment.GetEnvironmentVariable("PATHS") != null)
{
    // Where balls leaving the Gale loop go, and where balls coming down the left lane go.
    var t = new Table();
    var (gx, gy) = t.Gale.At(0);
    var (gtx, gty) = t.Gale.Tangent(1);
    foreach (var speed in new[] { 2400f, 2800f, 3400f })
    {
        var b = Drop(t, gx, gy + 6, gtx * speed, gty * speed);
        var path = new List<string>();
        Run(t, 3f, i => { if (i % 60 == 0) path.Add($"{b.X:0},{b.Y:0}{(b.Rail != null ? "r" : "")}"); });
        Console.WriteLine($"gale {speed}: {string.Join(" ", path)}");
    }
    return;
}

if (Environment.GetEnvironmentVariable("UPPER") is { } upperSpec)
{
    // Scan an upper flipper: a ball comes down the left lane; flip at each delay and record what it hits.
    var p = upperSpec.Split(',').Select(float.Parse).ToArray();
    var tally = new Dictionary<string, int>();
    foreach (var startX in (Environment.GetEnvironmentVariable("UPPERX") ?? "80,92").Split(',').Select(float.Parse))
    for (var delay = 0; delay < 60; delay++)
    {
        var t = new Table();
        var up = new Flipper(p[0], p[1], 1, p[2], 10, 6, p[3], p[4]);
        t.World.Flippers.Add(up);
        var b = Drop(t, startX, 300, 0, 300);
        string? got = null;
        t.World.RailExit = (_, r, done) => { if (done) got ??= r.Tag == Table.GaleTag ? "gale" : "skybridge"; };
        t.World.PartHit = (_, c, speed) => { if (c.Kind == PartKind.Target) got ??= c.Tag >= Table.DropTag ? "wards" : "rune"; };
        t.World.BumperHit = (_, _) => got ??= "bumper";
        var touched = false;
        Run(t, 3.5f, i =>
        {
            if (up.Distance(b.X, b.Y, out _, out _, out _) < PinBall.Radius + 2) touched = true;
            if (touched && i >= delay * 20 && !up.Held && got == null && i < delay * 20 + 600) up.Held = true;
            if (i == delay * 20 + 400) up.Held = false;
            if (got == null && (b.X - Table.Saucer.X) * (b.X - Table.Saucer.X) + (b.Y - Table.Saucer.Y) * (b.Y - Table.Saucer.Y) < 121 && b.Speed < 1300) got = "tower";
            if (got == null && b.Y < 160 && b.X > 150 && b.X < 330 && b.Rail == null) got = "toplanes";
            if (got == null && b.Y > 880) got = b.X < 60 ? "drain-left" : b.X > 420 ? "drain-right" : "drain";
        });
        var key = got ?? (touched ? "-" : "missed flipper");
        tally[key] = tally.GetValueOrDefault(key) + 1;
    }
    // Nobody flips: balls dropped down the lane must never come to rest on or beside the flipper.
    var stuck = 0;
    foreach (var sx in new[] { 40f, 60f, 80f, 92f, 105f })
    foreach (var vy in new[] { 0f, 600f, 1500f })
    {
        var t = new Table();
        t.World.Flippers.Add(new Flipper(p[0], p[1], 1, p[2], 10, 6, p[3], p[4]));
        var b = Drop(t, sx, 300, 0, vy);
        Run(t, 8);
        if (b.Y < 700) { stuck++; Console.WriteLine($"    stuck from x {sx} vy {vy} at {b.X:0},{b.Y:0}"); }
    }
    Console.WriteLine($"    {stuck} stuck");
    Console.WriteLine($"upper {upperSpec}: {string.Join(", ", tally.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}"))}");
    return;
}

if (Environment.GetEnvironmentVariable("BOTS") is { } botRuns)
{
    if (Environment.GetEnvironmentVariable("SHOTS") != null) FindShots();
    foreach (var (name, acc) in new[] { ("blind", -1.0), ("random", 0.0), ("aiming 60%", 0.6) })
    {
        var (median, mean, secs, ledger, modes, tempests) = Bots(int.Parse(botRuns), acc);
        var total = ledger.Values.Sum();
        Console.WriteLine($"{name} bot: median {median}, mean {mean:0}, game {secs:0} s, {modes:0.0} modes won, {tempests:0.0} Tempests a game");
        foreach (var kv in ledger.OrderByDescending(kv => kv.Value)) Console.WriteLine($"    {kv.Key,-16} {100.0 * kv.Value / total,5:0.0}%");
    }
    return;
}

if (Environment.GetEnvironmentVariable("DRAINS") is { } drainRuns)
{
    // Where balls leave the table under a flipping bot: left outlane, centre, right outlane.
    var where = new Dictionary<string, int> { ["left outlane"] = 0, ["centre"] = 0, ["right outlane"] = 0 };
    var lives = new List<double>();
    var played = 0.0;
    var upperDrains = new Dictionary<string, int>();
    for (var seed = 0; seed < int.Parse(drainRuns); seed++)
    {
        var r = new Rig(1, seed);
        var ticks = 0;
        var born = 0;
        var last = new Dictionary<PinBall, (float X, float Y)>();
        var touchedUpper = new Dictionary<PinBall, (int Tick, float Vx, float Vy)>();
        while (r.Game.State == GameOverState.None && ticks < 60 * 60 * 10)
        {
            var input = Input.None;
            if (r.Game.Stage == Phase.Plunge) { input = r.Game.Tick % 80 < 50 ? Input.Pull : Input.None; born = ticks; }
            else
                foreach (var b in r.Game.Balls)
                    if (b.Y > 735 && b.Y < 815 && b.Vy > -200 && (b.Speed > 60 || r.Game.Tick % 50 < 6)) input |= b.X < 239 ? Input.Left : Input.Right;
            foreach (var b in r.Game.Balls)
            {
                last[b] = (b.X, b.Y);
                if (r.Game.Table.Upper.Distance(b.X, b.Y, out _, out _, out _) < PinBall.Radius + 2) touchedUpper[b] = (ticks, b.Vx, b.Vy);
            }
            r.Step(input);
            foreach (var (b, p) in last.Where(kv => !r.Game.Balls.Contains(kv.Key)).ToList())
            {
                if (p.Y > 840) { where[p.X < 60 ? "left outlane" : p.X > 420 ? "right outlane" : "centre"]++; lives.Add((ticks - born) / 60.0); }
                if (p.Y > 840 && touchedUpper.TryGetValue(b, out var tu) && ticks - tu.Tick < 240)
                {
                    var k = $"#after upper ({(p.X < 60 ? "left" : p.X > 420 ? "right" : "centre")}) from {(tu.Vy < 0 ? "below" : "above")}";
                    upperDrains[k] = upperDrains.GetValueOrDefault(k) + 1;
                }
                last.Remove(b);
            }
            ticks++;
        }
        played += ticks / 60.0;
    }
    foreach (var (k, v) in upperDrains.OrderByDescending(kv => kv.Value)) Console.WriteLine($"    {k}: {v}");
    Console.WriteLine($"drains: {string.Join(", ", where.Select(kv => $"{kv.Key} {kv.Value}"))}; ball life {lives.Average():0} s (median {lives.Order().ElementAt(lives.Count / 2):0} s); {played / where.Values.Sum():0} s of play a drain");
    return;
}

// ---------------- physics ----------------
{
    // Nobody touches the flippers: a ball dropped on either one rolls off and drains; it never parks on a tip.
    foreach (var x in new float[] { 170, 200, 225, 255, 285, 310 })
    {
        var t = new Table();
        var b = Drop(t, x, 650);
        Run(t, 4);
        Check(b.Y > Table.DrainY, $"an untouched flipper lets the ball drain (dropped at x {x})");
    }
}
{
    // Cradle: a held flipper catches a dropped ball and holds it still in the crook.
    var t = new Table();
    t.Left.Held = true;
    Run(t, 0.2f);
    var b = Drop(t, 200, 650);
    Run(t, 3);
    Check(b.Speed < 20 && b.Y < 790, $"a held flipper cradles the ball (at {b.X:0},{b.Y:0}, {b.Speed:0} mm/s)");

    // Dead catch: a ball falling fast onto a raised flipper dips it, and soon sits still.
    t = new Table();
    t.Right.Held = true;
    Run(t, 0.2f);
    b = Drop(t, 300, 600, 0, 1500);
    var dipped = false;
    Run(t, 2.5f, _ => dipped |= t.Right.Angle > t.Right.UpAngle + 0.01f);
    Check(dipped, "a hard drop pushes a raised flipper down a little");
    Check(b.Speed < 20 && b.Y < 790, $"the ball dies on the raised flipper ({b.Speed:0} mm/s)");
}
{
    // Post pass: from a cradle on the left, a short tap bumps the ball across to the right flipper.
    var passed = new List<int>();
    for (var tap = 1; tap <= 40; tap++)
    {
        var t = new Table();
        t.Left.Held = true;
        Run(t, 0.2f);
        var b = Drop(t, 200, 650);
        Run(t, 2.5f);
        t.Left.Held = false;
        Run(t, 0.3f);
        t.Left.Held = true;
        Run(t, tap / 1200f * 12);
        t.Left.Held = false;
        var reachedRight = false;
        Run(t, 2.5f, step => reachedRight |= b.X > 255 && b.Y > 730 && b.Y < 820 && t.Right.Distance(b.X, b.Y, out _, out _, out _) < PinBall.Radius + 2);
        if (reachedRight) passed.Add(tap * 10);
    }
    Check(passed.Count > 0, $"a short tap passes a cradled ball to the other flipper (taps of {string.Join(", ", passed.Take(6))} ms)");
}
{
    // Where the ball is hit changes the shot: a scan of flip timings fans the shots across the table.
    var angles = new List<float>();
    var made = 0;
    var rolledBack = 0;
    for (var delay = 0; delay <= 600; delay += 10)
    for (var x = 160f; x <= 200; x += 20)
    {
        var t = new Table();
        var b = Drop(t, x, 690);
        var rampDone = false;
        t.World.RailExit = (_, _, done) => { if (done) made++; else rolledBack++; rampDone = true; };
        Run(t, delay / 1000f);
        t.Left.Held = true;
        float? angle = null;
        Run(t, 1.2f, _ =>
        {
            if (angle == null && b.Vy < -1200 && b.Y < 720) angle = MathF.Atan2(-b.Vy, b.Vx) * 180 / MathF.PI;
        });
        t.Left.Held = false;
        Run(t, 2f, _ => { if (rampDone) return; });
        if (angle is { } a) angles.Add(a);
    }
    Check(angles.Count > 10 && angles.Max() - angles.Min() > 30, $"flip timing aims the shot (left flipper fans {angles.Min():0}° to {angles.Max():0}°)");
    Check(made > 0, $"the left flipper can make the Skybridge ({made} of the scanned shots)");
}
{
    // The Gale loop is a right-flipper shot: scan the right flipper's timings for loops made.
    var made = 0;
    var angles = new List<float>();
    for (var delay = 0; delay <= 600; delay += 10)
    for (var x = 280f; x <= 320; x += 20)
    {
        var t = new Table();
        var b = Drop(t, x, 690);
        t.World.RailExit = (_, r, done) => { if (done && r.Tag == Table.GaleTag) made++; };
        Run(t, delay / 1000f);
        t.Right.Held = true;
        float? angle = null;
        Run(t, 1.2f, _ => { if (angle == null && b.Vy < -1200 && b.Y < 720) angle = MathF.Atan2(-b.Vy, b.Vx) * 180 / MathF.PI; });
        t.Right.Held = false;
        Run(t, 2f);
        if (angle is { } a) angles.Add(a);
    }
    Check(made > 0, $"the right flipper can make the Gale loop ({made} of the scanned shots; right flipper fans {angles.Min():0}° to {angles.Max():0}°)");
    var tl = new Table();
    var (gx, gy) = tl.Gale.At(0);
    var (gtx, gty) = tl.Gale.Tangent(1);
    bool? loopResult = null;
    tl.World.RailExit = (_, r, done) => { if (r.Tag == Table.GaleTag) loopResult = done; };
    Drop(tl, gx, gy + 6, gtx * 700, gty * 700);
    Run(tl, 3);
    Check(loopResult == false, "a weak Gale shot falls back out");
}
{
    // The Skybridge: a weak shot rolls back out of the mouth; a strong one makes it.
    var t = new Table();
    var (mx, my) = t.Skybridge.At(0);
    var (tx, ty) = t.Skybridge.Tangent(1);
    bool? result = null;
    t.World.RailExit = (_, _, done) => result = done;
    Drop(t, mx + 1, my + 10, tx * 1100, ty * 1100);
    Run(t, 4);
    Check(result == false, "a weak Skybridge shot rolls back down");
    result = null;
    Drop(t, mx + 1, my + 10, tx * 2600, ty * 2600);
    Run(t, 4);
    Check(result == true, "a strong Skybridge shot makes it round");
}
{
    // No tunnelling: hundreds of fast balls fired from everywhere stay inside the table and outside every flipper.
    var rng = new Random(3);
    var escaped = 0;
    var inside = 0;
    for (var n = 0; n < 300; n++)
    {
        var t = new Table();
        t.Left.Held = rng.Next(2) == 0;
        t.Right.Held = rng.Next(2) == 0;
        t.Upper.Held = t.Left.Held;
        var a = rng.NextDouble() * Math.PI * 2;
        float sx, sy;
        do (sx, sy) = (40 + rng.Next(400), 200 + rng.Next(560));
        while (t.World.Flippers.Any(f => f.Distance(sx, sy, out _, out _, out _) < PinBall.Radius + 2));
        var b = Drop(t, sx, sy, (float)Math.Cos(a) * 5000, (float)Math.Sin(a) * 5000);
        var flipToggle = rng.Next(200, 900);
        Run(t, 1.5f, i =>
        {
            if (i % flipToggle == 0) { t.Left.Held = !t.Left.Held; t.Right.Held = !t.Right.Held; t.Upper.Held = t.Left.Held; }
            if (b.Rail != null || b.Y > Table.Length) return;
            if (b.X < 6 || b.X > 514 || b.Y < 0) { if (escaped++ == 0 || i == 0) Console.WriteLine($"    escape #{n} at {b.X:0},{b.Y:0} step {i}"); }
            foreach (var f in t.World.Flippers)
                if (f.Distance(b.X, b.Y, out _, out _, out _) < PinBall.Radius - 4 && inside++ == 0) Console.WriteLine($"    overlap #{n} at {b.X:0},{b.Y:0} step {i}");
        });
    }
    Check(escaped == 0 && inside == 0, $"no ball escapes the table or sinks into a flipper at 5 m/s ({escaped} escapes, {inside} overlaps)");
}

// ---------------- rules ----------------
{
    var weak = new Rig(1);
    weak.Step(Input.Pull);
    weak.Step();
    for (var i = 0; i < 300; i++) weak.Step();
    Check(weak.Game.Stage == Phase.Plunge && weak.Game.Players[0].BallsLeft == 3, "a weak plunge rolls back onto the plunger without costing a ball");

    var lanes = new Dictionary<int, int>();
    for (var pull = 14; pull <= 50; pull++)
    {
        var r = new Rig(1);
        r.Step();
        for (var i = 0; i < pull; i++) r.Step(Input.Pull);
        r.Step();
        var before = r.Game.Players[0].Lanes.ToArray();
        var path = new List<string>();
        for (var i = 0; i < 240; i++) { r.Step(); if (i % 10 == 0 && r.Game.Balls.Count > 0) path.Add($"{r.Game.Balls[0].X:0},{r.Game.Balls[0].Y:0}"); }
        if (Environment.GetEnvironmentVariable("TRACE") != null) Console.WriteLine($"    pull {pull}: {string.Join(" ", path.Take(14))}");
        for (var lane = 0; lane < 3; lane++)
            if (r.Game.Players[0].Lanes[lane] && !before[lane]) lanes.TryAdd(lane, pull);
    }
    Check(lanes.Count >= 2, $"plunger strength picks the top lane ({string.Join(", ", lanes.Select(kv => $"lane {kv.Key + 1}: {kv.Value} ticks"))})");

    var (skillLane, skillPull) = lanes.First();
    var s = new Rig(1);
    while (s.Game.SkillLane != skillLane) s.Step();
    for (var i = 0; i < skillPull; i++) s.Step(Input.Pull);
    s.Step();
    for (var i = 0; i < 240; i++) s.Step();
    Check(s.Game.Players[0].Score >= 10000, $"the flashing lane pays a skill shot ({s.Game.Players[0].Score})");
}
{
    // Ball save: a ball that drains straight after launch comes back to the plunger.
    var r = Rig.InPlay(1);
    var b = r.Game.Balls[0];
    (b.X, b.Y, b.Vx, b.Vy) = (239, 860, 0, 800);
    for (var i = 0; i < 30; i++) r.Step();
    Check(r.Game.Stage == Phase.Plunge && r.Game.Players[0].BallsLeft == 3, "the lightning rod saves an early drain");
    r.Launch();
    b = r.Game.Balls[0];
    (b.X, b.Y, b.Vx, b.Vy) = (239, 860, 0, 800);
    for (var i = 0; i < 200; i++) r.Step();
    Check(r.Game.Players[0].BallsLeft == 2, "only one save per ball");
}
{
    // Locks: three bell-tower locks start Tempest with three balls; each Skybridge then pays a rising jackpot.
    var r = Rig.InPlay(1);
    var g = r.Game;
    void IntoSaucer()
    {
        var b = g.Balls[0];
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
        for (var i = 0; i < 120; i++) r.Step();
        // A lock offers the gamble: take it.
        if (g.Choosing) { r.Step(Input.Action); for (var i = 0; i < 60; i++) r.Step(); }
    }
    for (var n = 0; n < 3; n++)
    {
        g.Players[0].LockLit = true;
        IntoSaucer();
    }
    Check(g.Tempest, "the third lock starts Tempest");
    for (var i = 0; i < 120; i++) r.Step(Input.Left | Input.Right);
    Check(g.Balls.Count == 3, $"Tempest puts three balls in play ({g.Balls.Count})");
    var before = g.Players[0].Score;
    var (mx, my) = g.Table.Skybridge.At(0);
    var (tx, ty) = g.Table.Skybridge.Tangent(1);
    var ball = g.Balls.First(x => x.Rail == null && !x.Frozen);
    (ball.X, ball.Y, ball.Vx, ball.Vy, ball.RollX, ball.RollY) = (mx + 1, my + 10, tx * 2600, ty * 2600, tx * 2600, ty * 2600);
    for (var i = 0; i < 180; i++) r.Step(Input.Left | Input.Right);
    Check(g.Players[0].Score - before >= StormholdGame.JackpotStart && g.Jackpot > StormholdGame.JackpotStart, $"a Tempest Skybridge pays the jackpot (+{g.Players[0].Score - before})");
}
{
    // New ways to score: the spinner, the inlanes' bolt shot, the ward stones and combos.
    var r = Rig.InPlay(1);
    var g = r.Game;
    var b = g.Balls[0];
    var before = g.Players[0].Score;
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (55, Table.SpinnerY + 30, 0, -2400, 0, -2400);
    for (var i = 0; i < 6; i++) r.Step();
    Check(g.Players[0].Score - before >= 1000 && g.SpinTicks > 0, $"the spinner pays for every turn (+{g.Players[0].Score - before})");

    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (70, Table.InlaneY - 30, 0, 600, 0, 600);
    for (var i = 0; i < 10; i++) r.Step();
    Check(g.BoltLit, "an inlane lights the bolt shot");

    foreach (var d in g.Table.Drops)
    {
        b = g.Balls[0];
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = ((d.X0 + d.X1) / 2, d.Y0 + 40, 0, -2000, 0, -2000);
        for (var i = 0; i < 6; i++) r.Step();
    }
    Check(g.Players[0].MissionLit && g.Players[0].Wards == 1, "knocking down all three ward stones lights a mission");
    Check(g.VaultOpen, "and opens the Vault behind them");
    for (var i = 0; i < StormholdGame.VaultOpenTicks + 150 && (g.VaultOpen || i < 150); i++) r.Step();
    for (var i = 0; i < 90; i++) r.Step();
    Check(g.Table.Drops.All(d => d.Active), $"the ward stones stand back up ({g.Stage}, {string.Join("", g.Table.Drops.Select(d => d.Active ? "1" : "0"))}, {string.Join("", g.Players[0].Drops.Select(d => d ? "1" : "0"))})");

    if (g.Stage == Phase.Plunge) r.Launch();
    before = g.Players[0].Score;
    var (mx, my) = g.Table.Skybridge.At(0);
    var (tx, ty) = g.Table.Skybridge.Tangent(1);
    for (var shot = 0; shot < 2; shot++)
    {
        b = g.Balls[0];
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx + 1, my + 10, tx * 2600, ty * 2600, tx * 2600, ty * 2600);
        for (var i = 0; i < 100; i++) r.Step(Input.Right);
    }
    Check(g.Players[0].Score - before >= 2 * 5000 + 5000, $"two quick Skybridges make a combo (+{g.Players[0].Score - before})");
}
{
    // Missions are shot modes: a Gale loop lights one, the bell tower holds the ball while the player picks,
    // and the mode lights the shots that count.
    var r = Rig.InPlay(1);
    var g = r.Game;
    void Shoot(Rail rail)
    {
        if (g.Stage == Phase.Plunge) r.Launch();
        var b = g.Balls.First(x => !x.Frozen && x.Rail == null);
        var (mx, my) = rail.At(0);
        var (tx, ty) = rail.Tangent(1);
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx, my + 6, tx * 2800, ty * 2800, tx * 2800, ty * 2800);
        for (var i = 0; i < 90; i++) r.Step(Input.Left | Input.Right);
    }
    void Tower(int settle = 90)
    {
        if (g.Stage == Phase.Plunge) r.Launch();
        var b = g.Balls.First(x => !x.Frozen && x.Rail == null);
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
        for (var i = 0; i < settle; i++) r.Step();
    }
    void Rune(int i)
    {
        if (g.Stage == Phase.Plunge) r.Launch();
        var b = g.Balls.First(x => !x.Frozen && x.Rail == null);
        var c = g.Table.Runes[i];
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (c.X0 - 30, (c.Y0 + c.Y1) / 2, 1500, 0, 1500, 0);
        for (var k = 0; k < 30; k++) r.Step();
    }
    void Pick(int presses)
    {
        for (var k = 0; k < presses; k++) { r.Step(Input.Right); r.Step(); }
        r.Step(Input.Action);
        r.Step();
        for (var k = 0; k < 40; k++) r.Step();
    }
    g.Players[0].LockLit = false;
    Shoot(g.Table.Gale);
    Check(g.Players[0].MissionLit, "a Gale loop lights a mission");
    g.Players[0].LockLit = true;
    Tower();
    Check(g.Selecting == 0 && g.Balls.Any(b => b.Frozen), "the tower holds the ball and offers a mode, before the lit lock");
    Check(r.P1.ActionLamp, "the action buttons light while there's a choice");
    for (var k = 0; k < 200; k++) r.Step();
    Check(g.Selecting == 0 && g.Running == StormholdGame.Mission.None, "the choice waits for the player (and the mode clock stands still)");
    r.Step(Input.Right); r.Step();
    Check(g.Selecting == 1, "a flipper scrolls the modes");
    r.Step(Input.Left); r.Step();
    r.Step(Input.Action); r.Step();
    Check(g.Running == StormholdGame.Mission.RampRush && g.ModeLit(StormholdGame.Shot.Skybridge) && !g.ModeLit(StormholdGame.Shot.Gale),
        "a button starts Ramp Rush, which lights only the Skybridge");
    for (var k = 0; k < 60; k++) r.Step();
    Check(g.Players[0].LockLit, "the lock is still lit for later");
    var before = g.Players[0].Score;
    var hurry = g.Hurry;
    Shoot(g.Table.Skybridge);
    var won = g.Players[0].Score - before;
    Check(g.Running == StormholdGame.Mission.None && g.Players[0].ModesWon[0] && won >= hurry - 5000 && hurry < 50000,
        $"the Skybridge collects the falling hurry-up ({hurry} on show, +{won})");
    Check(g.Players[0].StormLevel == 2, "winning a mode raises the storm level");

    // Rune Hunt: the runes in order; a rune out of turn starts again; the Gale loop collects.
    g.Players[0].LockLit = false;
    Shoot(g.Table.Gale);
    Tower();
    Check(g.Selecting == 1, "the menu skips a mode already won");
    Pick(1);
    Check(g.Running == StormholdGame.Mission.RuneHunt && g.ModeLit(StormholdGame.Shot.Rune0), "Rune Hunt lights the first rune");
    Rune(0);
    Check(g.ModeStep == 1 && g.ModeLit(StormholdGame.Shot.Rune1), "the light moves to the next rune");
    Rune(2);
    Check(g.ModeStep == 0 && g.ModeLit(StormholdGame.Shot.Rune0), "a rune out of order starts the sequence again");
    Rune(0); Rune(1); Rune(2);
    Check(g.ModeLit(StormholdGame.Shot.Gale), "all three runes light the Gale loop to collect");
    Shoot(g.Table.Gale);
    Check(g.Players[0].ModesWon[2] && g.Running == StormholdGame.Mission.None, "the Gale loop wins Rune Hunt");

    // Gale Run: the lit shot roves between Skybridge, Gale and tower; a mode that runs out pays a little.
    g.Players[0].LockLit = false;
    Shoot(g.Table.Gale);
    Tower();
    Check(g.Selecting == 1, $"Gale Run is next on the menu ({g.Selecting})");
    Pick(0);
    var first = Enum.GetValues<StormholdGame.Shot>().First(g.ModeLit);
    // Park the ball so it can't drain while the clock runs.
    if (g.Stage == Phase.Plunge) r.Launch();
    var parked = g.Balls.First(x => !x.Frozen);
    parked.Frozen = true;
    for (var k = 0; k < StormholdGame.RoveTicks + 5; k++) r.Step();
    var second = Enum.GetValues<StormholdGame.Shot>().First(g.ModeLit);
    parked.Frozen = false;
    Check(first != second, $"the roving shot moves on ({first} then {second})");
    for (var k = 0; k < 31 * 60 && g.Running != StormholdGame.Mission.None; k++) r.Step(Input.Left | Input.Right);
    Check(g.Running == StormholdGame.Mission.None && !g.Players[0].ModesWon[1], "a mode that runs out of time ends and can be chosen again");
}
{
    // Cell Surge: a frenzy fills a pot from the cells, then the Skybridge collects it.
    var r = Rig.InPlay(1);
    var g = r.Game;
    g.Players[0].MissionLit = true;
    g.Players[0].LockLit = false;
    var b = g.Balls[0];
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
    for (var i = 0; i < 30; i++) r.Step();
    for (var k = 0; k < 4; k++) { r.Step(Input.Right); r.Step(); }
    r.Step(Input.Action);
    for (var i = 0; i < 40; i++) r.Step();
    Check(g.Running == StormholdGame.Mission.CellSurge && g.Frenzy, $"Cell Surge starts a frenzy ({g.Running})");
    var cell = g.Table.World.Bumpers[2];
    for (var hit = 0; hit < 5; hit++)
    {
        b = g.Balls.First(x => !x.Frozen);
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (cell.X, cell.Y + cell.Radius + 16, 0, -1500, 0, -1500);
        for (var i = 0; i < 8; i++) r.Step();
    }
    Check(g.FrenzyPot >= 5 * 1000, $"cell hits fill the frenzy pot ({g.FrenzyPot})");
    if (g.Stage == Phase.Plunge) r.Launch();
    var parked = g.Balls.First(x => !x.Frozen);
    parked.Frozen = true;
    for (var i = 0; i < 16 * 60 && g.Frenzy; i++) r.Step();
    parked.Frozen = false;
    Check(g.ModeLit(StormholdGame.Shot.Skybridge) && !g.Frenzy, "after the frenzy the Skybridge lights to collect");
    var pot = g.FrenzyPot;
    var before = g.Players[0].Score;
    b = g.Balls.First(x => !x.Frozen && x.Rail == null);
    var (mx, my) = g.Table.Skybridge.At(0);
    var (tx, ty) = g.Table.Skybridge.Tangent(1);
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx, my + 6, tx * 2800, ty * 2800, tx * 2800, ty * 2800);
    for (var i = 0; i < 90; i++) r.Step(Input.Left | Input.Right);
    Check(g.Players[0].Score - before >= pot + 20000, $"the Skybridge collects the pot (+{g.Players[0].Score - before} for a {pot} pot)");
}
{
    // Tempest: the jackpot sits on one shot and moves after each; three light the super at the tower.
    var r = Rig.InPlay(1);
    var g = r.Game;
    for (var n = 0; n < 3; n++)
    {
        g.Players[0].LockLit = true;
        var b = g.Balls[0];
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
        for (var i = 0; i < 120; i++) r.Step();
        // A lock offers the gamble: take it.
        if (g.Choosing) { r.Step(Input.Action); for (var i = 0; i < 60; i++) r.Step(); }
    }
    Check(g.Tempest && g.JackpotShot == StormholdGame.Shot.Skybridge, "Tempest starts with the jackpot on the Skybridge");
    void Make(StormholdGame.Shot s)
    {
        var b = g.Balls.First(x => !x.Frozen && x.Rail == null);
        switch (s)
        {
            case StormholdGame.Shot.Skybridge or StormholdGame.Shot.Gale:
                var rail = s == StormholdGame.Shot.Skybridge ? g.Table.Skybridge : g.Table.Gale;
                var (mx, my) = rail.At(0);
                var (tx, ty) = rail.Tangent(1);
                (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx, my + 6, tx * 2800, ty * 2800, tx * 2800, ty * 2800);
                for (var i = 0; i < 90; i++) r.Step(Input.Left | Input.Right);
                break;
            case StormholdGame.Shot.Tower:
                (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
                for (var i = 0; i < 60; i++) r.Step(Input.Left | Input.Right);
                break;
            case StormholdGame.Shot.Wards:
                var d = g.Table.Drops.First(x => x.Active);
                (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = ((d.X0 + d.X1) / 2, d.Y0 + 40, 0, -2000, 0, -2000);
                for (var i = 0; i < 6; i++) r.Step(Input.Left | Input.Right);
                break;
        }
    }
    var before = g.Players[0].Score;
    Make(StormholdGame.Shot.Skybridge);
    Check(g.Players[0].Score - before >= StormholdGame.JackpotStart && g.JackpotShot != StormholdGame.Shot.Skybridge,
        $"the jackpot pays and moves on (+{g.Players[0].Score - before}, now on {g.JackpotShot})");
    var jackpot = g.Jackpot;
    var lit = g.JackpotShot;
    if (g.JackpotShot != StormholdGame.Shot.Skybridge) Make(StormholdGame.Shot.Skybridge);
    Check(g.JackpotShot == lit && g.Jackpot == jackpot + 1000, $"an unlit shot doesn't collect the jackpot, it adds to it ({jackpot} -> {g.Jackpot})");
    for (var k = 0; k < 2; k++) Make(g.JackpotShot);
    Check(g.SuperLit, "three jackpots light the super jackpot at the tower");
    before = g.Players[0].Score;
    var super = g.Jackpot * StormholdGame.SuperTimes;
    Make(StormholdGame.Shot.Tower);
    Check(!g.SuperLit && g.Players[0].Score - before >= super, $"the tower pays the super jackpot (+{g.Players[0].Score - before})");
}
{
    // Shot ladders: a shot from the flippers pays its ladder value and climbs; the same shot again pays a
    // flat 1000 and doesn't; a shot fed by another (the Gale exit into the tower) doesn't climb either.
    var r = Rig.InPlay(1);
    var g = r.Game;
    void Shoot(Rail rail)
    {
        if (g.Stage == Phase.Plunge) r.Launch();
        var b = g.Balls.First(x => !x.Frozen && x.Rail == null);
        var (mx, my) = rail.At(0);
        var (tx, ty) = rail.Tangent(1);
        g.FromFlippers = true;
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx, my + 6, tx * 2800, ty * 2800, tx * 2800, ty * 2800);
        for (var i = 0; i < 90; i++) r.Step(Input.Left | Input.Right);
    }
    g.Players[0].LockLit = true;
    Shoot(g.Table.Skybridge);
    Check(g.LadderLevel(0) == 1, "a Skybridge climbs its ladder");
    Shoot(g.Table.Skybridge);
    Check(g.LadderLevel(0) == 1, "the same shot again doesn't climb");
    Shoot(g.Table.Gale);
    Shoot(g.Table.Skybridge);
    Check(g.LadderLevel(0) == 2 && g.LadderLevel(1) == 1, $"coming back from another shot climbs again ({g.LadderLevel(0)}, {g.LadderLevel(1)})");
    if (g.Stage == Phase.Plunge) r.Launch();
    var tb = g.Balls.First(x => !x.Frozen);
    g.FromFlippers = false;
    g.Players[0].LockLit = false;
    g.Players[0].MissionLit = false;
    (tb.X, tb.Y, tb.Vx, tb.Vy, tb.RollX, tb.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
    for (var i = 0; i < 20; i++) r.Step();
    Check(g.LadderLevel(2) == 0, "a ball fed into the tower doesn't climb its ladder");
    for (var i = 0; i < 60; i++) r.Step();

    // Storm Surge: every ladder at the top doubles scoring for 30 seconds.
    for (var i = 0; i < StormholdGame.Ladders; i++) g.LadderLevels[i] = StormholdGame.LadderTop;
    g.LadderLevels[4] = StormholdGame.LadderTop - 1;
    if (g.Stage == Phase.Plunge) r.Launch();
    var rb = g.Balls.First(x => !x.Frozen && x.Rail == null);
    var c = g.Table.Runes[1];
    (rb.X, rb.Y, rb.Vx, rb.Vy, rb.RollX, rb.RollY) = (c.X0 - 30, (c.Y0 + c.Y1) / 2, 1500, 0, 1500, 0);
    for (var i = 0; i < 20; i++) r.Step();
    Check(g.Surge && g.LadderLevels.All(l => l == 0), "the last ladder to the top starts Storm Surge and the ladders start again");
}
{
    // Steady hand: a ball held still on a raised flipper for a second, then shot, doubles the next shot.
    var r = Rig.InPlay(1);
    var g = r.Game;
    var b = g.Balls[0];
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (200, 700, 0, 0, 0, 0);
    for (var i = 0; i < 200; i++) r.Step(Input.Left);
    Check(g.SteadyArmed, "a cradled ball arms steady hand");
    var (mx, my) = g.Table.Skybridge.At(0);
    var (tx, ty) = g.Table.Skybridge.Tangent(1);
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx, my + 6, tx * 2800, ty * 2800, tx * 2800, ty * 2800);
    r.Step();
    Check(g.Steady, "shooting it opens the steady window");
    var before = g.Players[0].Score;
    for (var i = 0; i < 90; i++) r.Step(Input.Left | Input.Right);
    Check(g.Players[0].Score - before >= 2 * StormholdGame.LadderValues[0], $"the steady shot pays double (+{g.Players[0].Score - before})");
}
{
    // Super skill shot: hold the left flipper through the plunge, then make the Skybridge in six seconds.
    var r = new Rig(1);
    for (var i = 0; i < 65; i++) r.Step(Input.Pull | Input.Left);
    r.Step(Input.Left);
    var g = r.Game;
    Check(g.SuperSkill, "holding the left flipper through the plunge arms the super skill shot");
    for (var i = 0; i < 30; i++) r.Step();
    var b = g.Balls.First(x => !x.Frozen && x.Rail == null);
    var (mx, my) = g.Table.Skybridge.At(0);
    var (tx, ty) = g.Table.Skybridge.Tangent(1);
    var before = g.Players[0].Score;
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx, my + 6, tx * 2800, ty * 2800, tx * 2800, ty * 2800);
    for (var i = 0; i < 90; i++) r.Step(Input.Left | Input.Right);
    Check(!g.SuperSkill && g.Players[0].Score - before >= StormholdGame.SuperSkillAward, $"the Skybridge pays the super skill shot (+{g.Players[0].Score - before})");
}
{
    // The tower gamble: a lock's award can be taken, or risked on the Skybridge for double; missing it loses it.
    var r = Rig.InPlay(1);
    var g = r.Game;
    void Tower()
    {
        if (g.Stage == Phase.Plunge) r.Launch();
        var b = g.Balls.First(x => !x.Frozen && x.Rail == null);
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
        for (var i = 0; i < 30; i++) r.Step();
    }
    g.Players[0].LockLit = true;
    Tower();
    Check(g.GambleOffered && g.GambleOffer == 25000 && g.Balls.Any(b => b.Frozen), "a lock offers its award as a gamble and holds the ball");
    r.Step(Input.Right); r.Step();
    r.Step(Input.Action); r.Step();
    Check(g.Gambling && !g.GambleOffered, "a flipper switches to RISK and a button takes it");
    for (var i = 0; i < 40; i++) r.Step();
    var b = g.Balls.First(x => !x.Frozen && x.Rail == null);
    var (mx, my) = g.Table.Skybridge.At(0);
    var (tx, ty) = g.Table.Skybridge.Tangent(1);
    var before = g.Players[0].Score;
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx, my + 6, tx * 2800, ty * 2800, tx * 2800, ty * 2800);
    for (var i = 0; i < 90; i++) r.Step(Input.Left | Input.Right);
    Check(!g.Gambling && g.Players[0].Score - before >= 50000, $"the Skybridge doubles the risked award (+{g.Players[0].Score - before})");

    g.Players[0].LockLit = true;
    Tower();
    r.Step(Input.Right); r.Step();
    r.Step(Input.Action); r.Step();
    before = g.Players[0].Score;
    if (g.Stage == Phase.Plunge) r.Launch();
    for (var i = 0; i < 40; i++) r.Step();
    var parked = g.Balls.First(x => !x.Frozen);
    parked.Frozen = true;
    for (var i = 0; i < StormholdGame.GambleTicks + 10; i++) r.Step();
    Check(!g.Gambling && g.Players[0].Score - before < 25000, $"missing the Skybridge loses the risked award (+{g.Players[0].Score - before})");
}
{
    // After a mode is won, its last shot lights a short hurry-up.
    var r = Rig.InPlay(1);
    var g = r.Game;
    g.Players[0].MissionLit = true;
    g.Players[0].LockLit = false;
    var b = g.Balls[0];
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
    for (var i = 0; i < 30; i++) r.Step();
    r.Step(Input.Action);
    for (var i = 0; i < 40; i++) r.Step();
    b = g.Balls.First(x => !x.Frozen && x.Rail == null);
    var (mx, my) = g.Table.Skybridge.At(0);
    var (tx, ty) = g.Table.Skybridge.Tangent(1);
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx, my + 6, tx * 2800, ty * 2800, tx * 2800, ty * 2800);
    for (var i = 0; i < 60; i++) r.Step(Input.Left | Input.Right);
    Check(g.Players[0].ModesWon[0] && g.HurryOn && g.HurryShot == StormholdGame.Shot.Skybridge, "winning Ramp Rush lights a Skybridge hurry-up");
}
{
    // The Vault: a ward bank cleared in play opens it; a ball shot up through the sunk stones drops in, pays
    // and is kicked back out; the stones rise once it's taken.
    var r = Rig.InPlay(1);
    var g = r.Game;
    g.Players[0].LockLit = false;
    var b = g.Balls[0];
    foreach (var d in g.Table.Drops)
    {
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = ((d.X0 + d.X1) / 2, d.Y0 + 40, 0, -2000, 0, -2000);
        for (var i = 0; i < 6; i++) r.Step();
    }
    Check(g.VaultOpen && g.Table.Drops.All(d => !d.Active), "a cleared ward bank opens the Vault and its stones stay down");
    if (g.Stage == Phase.Plunge) r.Launch();
    b = g.Balls.First(x => !x.Frozen && x.Rail == null);
    var before = g.Players[0].Score;
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Vault.X, 640, 0, -1500, 0, -1500);
    var caught = false;
    for (var i = 0; i < 40; i++) { r.Step(); caught |= b.Frozen && !g.VaultOpen; }
    Check(caught && g.Players[0].Score - before >= 10000, $"a ball shot up through the stones drops into the Vault and it pays (+{g.Players[0].Score - before})");
    for (var i = 0; i < StormholdGame.VaultHoldTicks + 10; i++) r.Step();
    Check(!b.Frozen && b.Vy < 0, "the Vault kicks the ball back out up the table");
    for (var i = 0; i < 70; i++) r.Step();
    Check(g.Table.Drops.All(d => d.Active), "and the ward stones stand up again");

    // Shot straight up from either flipper, the ball reaches it (physics only, no game).
    var hits = 0;
    foreach (var (fx, fy, dir) in new[] { (190f, 760f, 1), (290f, 760f, -1) })
    foreach (var spread in new[] { -15, -8, 0, 8, 15 })
    {
        var t = new Table();
        foreach (var d in t.Drops) d.Active = false;
        var (vx, vy) = (Table.Vault.X - fx + spread, Table.Vault.Y - fy);
        var len = MathF.Sqrt(vx * vx + vy * vy);
        var pb = Drop(t, fx, fy, vx / len * 2600, vy / len * 2600);
        var closest = float.MaxValue;
        var path = new List<string>();
        Run(t, 1f, i =>
        {
            closest = MathF.Min(closest, MathF.Sqrt((pb.X - Table.Vault.X) * (pb.X - Table.Vault.X) + (pb.Y - Table.Vault.Y) * (pb.Y - Table.Vault.Y)));
            if (i % 40 == 0 && i < 600) path.Add($"{pb.X:0},{pb.Y:0}");
        });
        if (closest < Table.VaultRadius) hits++;
        if (Environment.GetEnvironmentVariable("VAULTDBG") != null) Console.WriteLine($"    vault line {fx}/{spread}: closest {closest:0}  {string.Join(" ", path)}");
    }
    Check(hits == 10, $"the Vault is a real shot from the flippers ({hits} of 10 aimed lines reach it)");
}
{
    // The upper flipper: a ball rolling down the left wall, flipped at the right moment, reaches the top lanes
    // for a sky shot.
    var made = 0;
    for (var delay = 0; delay < 40 && made == 0; delay += 2)
    {
        var r = Rig.InPlay(1);
        var g = r.Game;
        var b = g.Balls[0];
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (35, 360, 0, 300, 0, 300);
        var touched = -1;
        var minY = 9999f;
        var cross = "";
        for (var i = 0; i < 200 && g.Stage == Phase.Play; i++)
        {
            if (touched < 0 && g.Table.Upper.Distance(b.X, b.Y, out _, out _, out _) < PinBall.Radius + 2) touched = i;
            var py = b.Y;
            r.Step(touched >= 0 && i >= touched + delay / 2 && i < touched + delay / 2 + 20 ? Input.Left : Input.None);
            minY = MathF.Min(minY, b.Y);
            if (py < Table.RolloverY && b.Y >= Table.RolloverY && cross == "") cross = $"x {b.X:0} at {i - touched}";
            if (g.LadderLevel(5) > 0) { made++; break; }
        }
        if (Environment.GetEnvironmentVariable("SKYDBG") != null) Console.WriteLine($"    sky delay {delay}: touched {touched} top {minY:0} cross {cross}");
    }
    Check(made > 0, "the upper flipper can make the sky shot into the top lanes");
}
{
    // Stormbreak: lit after a Storm Master and an Eye; the tower starts it with four balls, every shot lit;
    // ten strikes break the storm.
    var r = Rig.InPlay(1);
    var g = r.Game;
    g.Players[0].StormMasters = 1;
    g.Players[0].EyesDone = 1;
    g.Players[0].LockLit = false;
    g.Players[0].MissionLit = false;
    Check(g.StormbreakLit && g.TowerLit, "a Storm Master and an Eye light Stormbreak at the tower");
    var b = g.Balls[0];
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
    for (var i = 0; i < 200; i++) r.Step(Input.Left | Input.Right);
    Check(g.Stormbreak && g.Balls.Count(x => !x.Frozen) >= 3, $"the tower starts Stormbreak with more balls ({g.Balls.Count})");
    var before = g.Players[0].Score;
    for (var n = 0; n < StormholdGame.StormbreakStrikes && g.Stormbreak; n++)
    {
        var ball = g.Balls.FirstOrDefault(x => !x.Frozen && x.Rail == null);
        if (ball == null) { r.Step(); n--; continue; }
        var rail = n % 2 == 0 ? g.Table.Skybridge : g.Table.Gale;
        var (mx, my) = rail.At(0);
        var (tx, ty) = rail.Tangent(1);
        (ball.X, ball.Y, ball.Vx, ball.Vy, ball.RollX, ball.RollY) = (mx, my + 6, tx * 2800, ty * 2800, tx * 2800, ty * 2800);
        for (var i = 0; i < 90; i++) r.Step(Input.Left | Input.Right);
        foreach (var x in g.Balls.Where(x => !x.Frozen && x.Rail == null && x.Y > 700)) (x.Vy, x.RollY) = (-2000, -2000);
    }
    Check(g.Strikes >= StormholdGame.StormbreakStrikes && g.Players[0].Score - before >= StormholdGame.StormbreakFinal,
        $"ten strikes break the storm ({g.Strikes} strikes, +{g.Players[0].Score - before})");
}
{
    // The Eye magnet: a ball crossing the eye during Eye of the Storm is held, then flung back up the table.
    var r = Rig.InPlay(1);
    var g = r.Game;
    g.StartEye();
    var b = g.Balls[0];
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.EyeCentre.X, Table.EyeCentre.Y - 15, 0, 400, 0, 400);
    for (var i = 0; i < 4; i++) r.Step();
    Check(g.Magnetised && b.Frozen, "the eye's magnet grabs a ball");
    for (var i = 0; i < StormholdGame.MagnetHoldTicks + 2; i++) r.Step();
    Check(!g.Magnetised && !b.Frozen && b.Vy < -1000, "and flings it back up the table");
}
{
    // Directional nudge: up-left or up-right shoves the ball that way and doesn't flip; straight up lifts it.
    var r = Rig.InPlay(1);
    var g = r.Game;
    var b = g.Balls[0];
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (200, 430, 0, 300, 0, 300);
    r.Step(Input.Nudge | Input.Right);
    Check(b.Vx > 250 && !g.Table.Right.Held, $"up-right shoves the ball right without flipping (vx {b.Vx:0})");
    r.Step();
    // Wait out the tilt window with the ball held still.
    b.Frozen = true;
    for (var i = 0; i < 240; i++) r.Step();
    b.Frozen = false;
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (300, 430, 0, 300, 0, 300);
    r.Step(Input.Nudge | Input.Left);
    Check(b.Vx < -250, $"up-left shoves it left (vx {b.Vx:0})");
}
{
    // The light show: a ball left on the plunger for ten seconds starts it; touching anything stops it.
    var r = new Rig(1);
    for (var i = 0; i < 11 * 60; i++) r.Step();
    Check(r.Game.Attract, "an idle table starts its light show");
    r.Step(Input.Left);
    Check(!r.Game.Attract, "a touch ends the light show");
}
{
    // Nudging: three bumps in quick succession tilt the ball.
    var r = Rig.InPlay(1);
    for (var n = 0; n < 3; n++) { r.Step(Input.Nudge); r.Step(); r.Step(); }
    Check(r.Game.Tilted, "three nudges tilt");
}
{
    // An unattended game ends; one with a flipping bot lasts longer.
    double Play(int players, bool bot, int seed, out int score)
    {
        var r = new Rig(players, seed);
        var ticks = 0;
        while (r.Game.State == GameOverState.None && ticks < 60 * 60 * 20)
        {
            var seat = r.Game.Current;
            var input = Input.None;
            if (r.Game.Stage == Phase.Plunge) input = r.Game.Tick % 80 < 50 ? Input.Pull : Input.None;
            else if (bot)
                foreach (var b in r.Game.Balls)
                    if (b.Y > 735 && b.Y < 815 && b.Vy > -200 && (b.Speed > 60 || r.Game.Tick % 50 < 6)) input |= b.X < 239 ? Input.Left : Input.Right;
            r.Step(seat == 0 ? input : Input.None, seat == 1 ? input : Input.None);
            ticks++;
            if (Environment.GetEnvironmentVariable("PLAYDBG") != null && players == 2 && ticks % 3600 == 0)
                Console.WriteLine($"    t {ticks / 60}s seat {r.Game.Current} {r.Game.Stage} choosing {r.Game.Choosing} vault {r.Game.VaultOpen} sb {r.Game.Stormbreak} tempest {r.Game.Tempest} eye {r.Game.Eye} balls {string.Join(" ", r.Game.Balls.Select(b => $"{b.X:0},{b.Y:0}{(b.Frozen ? "F" : "")}{(b.Rail != null ? "R" : "")}"))} score {string.Join("/", r.Game.Players.Select(p => p.Score))} balls {string.Join("/", r.Game.Players.Select(p => p.BallsLeft))}");
        }
        score = r.Game.FinalScore;
        return ticks / 60.0;
    }
    var idle = Enumerable.Range(0, 4).Select(i => Play(1, false, i, out _)).ToList();
    Check(idle.All(t => t < 60 * 20), $"an unattended game ends ({idle.Average():0} s on average)");
    var scores = new List<int>();
    var played = Enumerable.Range(0, 6).Select(i => { var t = Play(1, true, i, out var sc); scores.Add(sc); return t; }).ToList();
    Check(played.Average() > idle.Average() * 1.5, $"a flipping bot lasts longer ({played.Average():0} s, scores {string.Join(", ", scores)})");
    var duo = Play(2, true, 1, out _);
    Check(duo < 60 * 20, $"a two-player game takes turns and ends ({duo:0} s)");
}
{
    // The rules pay for aiming: a bot that makes the lit shot 60% of the time far outscores one that flips
    // blindly, and most of its points come from aimed shots and modes rather than from what comes anyway.
    var blind = Bots(10, -1);
    var aimed = Bots(10, 0.6);
    Check(aimed.Median >= 3 * blind.Median, $"aiming pays (median {aimed.Median} aiming 60% vs {blind.Median} blind)");
    var shotsAndModes = new[] { "OnRailExit", "Loop", "LadderShot", "Ladder SKYBRIDGE", "Ladder GALE", "Ladder TOWER", "Combo", "Hurry", "SuperSkill", "Stormrider", "Circuit", "Gamble", "TempestShot", "CatchSaucer", "WinMission", "ModeShot", "StepGambleChoice", "Stormbreak", "AwardLock", "Ladder SKY" }.Sum(k => aimed.Ledger.GetValueOrDefault(k));
    Check(shotsAndModes > 0.6 * aimed.Ledger.Values.Sum(), $"aimed shots and modes earn most of it ({100.0 * shotsAndModes / aimed.Ledger.Values.Sum():0}%)");
    Check(aimed.Modes >= 2 * Math.Max(0.5, blind.Modes), $"an aiming player wins more modes ({aimed.Modes:0.0} a game vs {blind.Modes:0.0})");
}
{
    // Drawing cost, for the Pi: a frame in play, with the ball on the ramp and in multiball.
    var r = Rig.InPlay(1);
    var sw = Stopwatch.StartNew();
    for (var i = 0; i < 300; i++) r.Step(Input.Left);
    Console.WriteLine($"    {sw.Elapsed.TotalMilliseconds / 300:0.00} ms per step + draw on this machine");
}
{
    // Sounds: the plunger, the flippers and a drain all play.
    var r = Rig.InPlay(1);
    r.Step(Input.Left);
    for (var i = 0; i < 60 * 30 && r.Game.Balls.Count > 0; i++) r.Step();
    Check(Audio.PlayCount("stormhold plunger") > 0 && Audio.PlayCount("flipper") > 0 && Audio.PlayCount("drain") > 0,
        $"plunger {Audio.PlayCount("stormhold plunger")}, flipper {Audio.PlayCount("flipper")} and drain {Audio.PlayCount("drain")} sound");
        Check(Audio.PlayCount("stormhold castle") > 0, "the music plays");
}

if (args.Length > 0)
{
    var shot = new Rig(1);
    shot.Step();
    shot.Screen.Save(args[0], "1-plunger");
    for (var i = 0; i < 40; i++) shot.Step(Input.Pull);
    shot.Step();
    for (var i = 0; i < 40; i++) shot.Step();
    shot.Screen.Save(args[0], "2-top");
    for (var i = 0; i < 50; i++) shot.Step();
    shot.Screen.Save(args[0], "3-falling");
    var g = shot.Game;
    var b = g.Balls[0];
    var (mx, my) = g.Table.Skybridge.At(0);
    var (tx, ty) = g.Table.Skybridge.Tangent(1);
    (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (mx + 1, my + 10, tx * 2600, ty * 2600, tx * 2600, ty * 2600);
    for (var i = 0; i < 20; i++) shot.Step();
    shot.Screen.Save(args[0], "4-ramp");
    for (var i = 0; i < 70; i++) shot.Step(Input.Left);
    shot.Screen.Save(args[0], "5-ramp-done");
    for (var i = 0; i < 90; i++) shot.Step(Input.Left);
    shot.Screen.Save(args[0], "6-flippers");
    var show = new Rig(1);
    for (var i = 0; i < 13 * 60; i++) show.Step();
    show.Screen.Save(args[0], "7-show");
    for (var i = 0; i < 5 * 60; i++) show.Step();
    show.Screen.Save(args[0], "8-show");

    // A mode: the pick screen at the tower, then Ward Break running with the ball on a flipper.
    var mode = Rig.InPlay(1);
    var mg = mode.Game;
    mg.Players[0].MissionLit = true;
    var mb = mg.Balls[0];
    (mb.X, mb.Y, mb.Vx, mb.Vy, mb.RollX, mb.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
    for (var i = 0; i < 40; i++) mode.Step();
    for (var k = 0; k < 3; k++) { mode.Step(Input.Right); mode.Step(); }
    for (var i = 0; i < 20; i++) mode.Step();
    mode.Screen.Save(args[0], "9-pick");
    mode.Step(Input.Action);
    for (var i = 0; i < 60; i++) mode.Step();
    mb = mg.Balls.First(x => !x.Frozen);
    mb.Frozen = true;
    (mb.X, mb.Y) = (200, 765);
    for (var i = 0; i < 100; i++) mode.Step(Input.Left);
    mode.Screen.Save(args[0], "10-mode");
    for (var i = 0; i < 4; i++) mode.Step(Input.Left);
    mode.Screen.Save(args[0], "11-mode");
    // Normal play from the flippers: the arrows and the trail to a lit lock.
    var calm = Rig.InPlay(1);
    var cb = calm.Game.Balls[0];
    cb.Frozen = true;
    (cb.X, cb.Y) = (200, 765);
    for (var i = 0; i < 100; i++) calm.Step(Input.Left);
    calm.Screen.Save(args[0], "12-aiming");
    // Climbed ladders under the arrows, steady hand armed.
    calm.Game.LadderLevels[0] = 2;
    calm.Game.LadderLevels[1] = 4;
    calm.Game.LadderLevels[3] = 1;
    for (var i = 0; i < 6; i++) calm.Step(Input.Left);
    calm.Screen.Save(args[0], "13-ladders");

    // The Vault open behind the sunk ward stones.
    var vault = Rig.InPlay(1);
    var vg = vault.Game;
    var vb = vg.Balls[0];
    foreach (var d in vg.Table.Drops)
    {
        (vb.X, vb.Y, vb.Vx, vb.Vy, vb.RollX, vb.RollY) = ((d.X0 + d.X1) / 2, d.Y0 + 40, 0, -2000, 0, -2000);
        for (var i = 0; i < 6; i++) vault.Step();
    }
    vb = vg.Balls.First(x => !x.Frozen);
    vb.Frozen = true;
    (vb.X, vb.Y) = (200, 640);
    for (var i = 0; i < 30; i++) vault.Step();
    vault.Screen.Save(args[0], "14-vault");

    // The upper flipper on the left wall, raised.
    var upper = Rig.InPlay(1);
    var ub = upper.Game.Balls[0];
    ub.Frozen = true;
    (ub.X, ub.Y) = (70, 400);
    for (var i = 0; i < 30; i++) upper.Step();
    upper.Screen.Save(args[0], "15-upper-down");
    for (var i = 0; i < 6; i++) upper.Step(Input.Left);
    upper.Screen.Save(args[0], "16-upper-up");

    // Stormbreak: everything lit.
    var sb = Rig.InPlay(1);
    var sg = sb.Game;
    sg.Players[0].StormMasters = 1;
    sg.Players[0].EyesDone = 1;
    var sbb = sg.Balls[0];
    (sbb.X, sbb.Y, sbb.Vx, sbb.Vy, sbb.RollX, sbb.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
    for (var i = 0; i < 40; i++) sb.Step();
    sb.Screen.Save(args[0], "17-stormbreak");
    for (var i = 0; i < 200; i++) sb.Step(Input.Left | Input.Right);
    sb.Screen.Save(args[0], "18-stormbreak-play");

    // The magnet holding a ball in the eye.
    var mag = Rig.InPlay(1);
    mag.Game.StartEye();
    var gb = mag.Game.Balls[0];
    (gb.X, gb.Y, gb.Vx, gb.Vy, gb.RollX, gb.RollY) = (Table.EyeCentre.X, Table.EyeCentre.Y - 15, 0, 400, 0, 400);
    for (var i = 0; i < 150; i++) mag.Step();
    for (var i = 0; i < 20; i++) mag.Step();
    mag.Screen.Save(args[0], "19-magnet");
}

[Flags]
enum Input { None = 0, Left = 1, Right = 2, Green = 4, Pull = 8, Nudge = 16, Action = 32 }

/// <summary>A controller as the hardware reports it: the far console's stick in screen directions.</summary>
sealed class Pad : IPlayerConsole
{
    public JoystickDirection Stick;
    public bool Green, Action, Lamp, ActionLamp;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => (Lamp, ActionLamp) = (green, red);
    public Buttons ReadButtons() => (Green ? Buttons.Green : Buttons.None) | (Action ? Buttons.Red : Buttons.None);
    public JoystickDirection ReadJoystick() => Stick;

    public void Set(Input input, bool farSeat)
    {
        Green = input.HasFlag(Input.Green);
        Action = input.HasFlag(Input.Action);
        var left = input.HasFlag(Input.Left);
        var right = input.HasFlag(Input.Right);
        var down = input.HasFlag(Input.Pull);
        var up = input.HasFlag(Input.Nudge);
        if (farSeat) (left, right, down, up) = (right, left, up, down);
        Stick = (left ? JoystickDirection.Left : 0) | (right ? JoystickDirection.Right : 0) |
                (down ? JoystickDirection.Down : 0) | (up ? JoystickDirection.Up : 0);
    }
}

sealed class Rig
{
    private double now;
    public readonly StormholdGame Game;
    public readonly Pad P1 = new(), P2 = new();
    public readonly Panel Screen = new();
    /// <summary>Off for long bot games: the rules and physics run, nothing is drawn.</summary>
    public bool Drawing = true;
    public Rig(int players, int seed = 0)
    {
        Game = new StormholdGame(players, () => now, seed);
        for (var i = 0; i < seed * 11; i++) Step();
    }

    public static Rig InPlay(int players)
    {
        var r = new Rig(players);
        r.Launch();
        var b = r.Game.Balls[0];
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (240, 200, 0, 0, 0, 0);
        r.Step();
        return r;
    }

    /// <summary>A full-strength launch for whoever is up.</summary>
    public void Launch()
    {
        var seat = Game.Current;
        for (var i = 0; i < 65; i++) Step(seat == 0 ? Input.Pull : Input.None, seat == 1 ? Input.Pull : Input.None);
        Step();
    }

    /// <summary>Inputs are from each player's own seat: the far player's Left is their left.</summary>
    public void Step(Input p1 = Input.None, Input p2 = Input.None, double ms = 1000.0 / 60)
    {
        P1.Set(p1, farSeat: false);
        P2.Set(p2, farSeat: true);
        Game.HandleInput(P1);
        Game.Handle2PInput(P2);
        now += ms;
        Game.Update();
        if (!Drawing) return;
        Screen.Clear();
        Game.Draw(Screen);
    }
}

sealed class Panel : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Clear(pixels);
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color;
    }
    public void DrawLine(int x, int y, int x2, int y2, Color color)
    {
        var steps = Math.Max(Math.Abs(x2 - x), Math.Abs(y2 - y));
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)Math.Max(1, steps);
            SetPixel((int)MathF.Round(x + t * (x2 - x)), (int)MathF.Round(y + t * (y2 - y)), color);
        }
    }
    public void DrawRectangle(int x, int y, int w, int h, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++)
        {
            if (i == 0 || j == 0 || i == w - 1 || j == h - 1) SetPixel(x + i, y + j, color);
            else if (fillColor.HasValue) SetPixel(x + i, y + j, fillColor.Value);
        }
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var a = 0; a < 64; a++)
        {
            var t = a * Math.PI / 32;
            SetPixel(x + (int)Math.Round(Math.Cos(t) * radius), y + (int)Math.Round(Math.Sin(t) * radius), color);
        }
    }
    public void Save(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        using var file = File.Create(Path.Combine(directory, name + ".ppm"));
        file.Write(System.Text.Encoding.ASCII.GetBytes("P6\n64 64\n255\n"));
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var p = pixels[x, y];
            file.WriteByte(p.R);
            file.WriteByte(p.G);
            file.WriteByte(p.B);
        }
    }
}
