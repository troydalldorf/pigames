// Run with dotnet run --project tests/StormholdSim. An optional directory receives table snapshots (PPM).
using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Pinball;
using Core.Sounds;
using Stormhold;
using Phase = Stormhold.StormholdGame.Phase;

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

if (Environment.GetEnvironmentVariable("DRAINS") is { } drainRuns)
{
    // Where balls leave the table under a flipping bot: left outlane, centre, right outlane.
    var where = new Dictionary<string, int> { ["left outlane"] = 0, ["centre"] = 0, ["right outlane"] = 0 };
    var lives = new List<double>();
    for (var seed = 0; seed < int.Parse(drainRuns); seed++)
    {
        var r = new Rig(1, seed);
        var ticks = 0;
        var born = 0;
        var last = new Dictionary<PinBall, (float X, float Y)>();
        while (r.Game.State == GameOverState.None && ticks < 60 * 60 * 10)
        {
            var input = Input.None;
            if (r.Game.Stage == Phase.Plunge) { input = r.Game.Tick % 80 < 50 ? Input.Pull : Input.None; born = ticks; }
            else
                foreach (var b in r.Game.Balls)
                    if (b.Y > 735 && b.Y < 815 && b.Vy > -200 && (b.Speed > 60 || r.Game.Tick % 50 < 6)) input |= b.X < 239 ? Input.Left : Input.Right;
            foreach (var b in r.Game.Balls) last[b] = (b.X, b.Y);
            r.Step(input);
            foreach (var (b, p) in last.Where(kv => !r.Game.Balls.Contains(kv.Key)).ToList())
            {
                if (p.Y > 840) { where[p.X < 60 ? "left outlane" : p.X > 420 ? "right outlane" : "centre"]++; lives.Add((ticks - born) / 60.0); }
                last.Remove(b);
            }
            ticks++;
        }
    }
    Console.WriteLine($"drains: {string.Join(", ", where.Select(kv => $"{kv.Key} {kv.Value}"))}; ball life {lives.Average():0} s (median {lives.Order().ElementAt(lives.Count / 2):0} s)");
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
        var a = rng.NextDouble() * Math.PI * 2;
        var b = Drop(t, 40 + rng.Next(400), 200 + rng.Next(560), (float)Math.Cos(a) * 5000, (float)Math.Sin(a) * 5000);
        var flipToggle = rng.Next(200, 900);
        Run(t, 1.5f, i =>
        {
            if (i % flipToggle == 0) { t.Left.Held = !t.Left.Held; t.Right.Held = !t.Right.Held; }
            if (b.Rail != null || b.Y > Table.Length) return;
            if (b.X < 6 || b.X > 514 || b.Y < 0) { if (escaped++ == 0 || i == 0) Console.WriteLine($"    escape #{n} at {b.X:0},{b.Y:0} step {i}"); }
            foreach (var f in t.World.Flippers)
                if (f.Distance(b.X, b.Y, out _, out _, out _) < PinBall.Radius - 4) inside++;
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
    Check(g.Players[0].MysteryLit && g.Players[0].Wards == 1, "knocking down all three ward stones lights the mystery");
    for (var i = 0; i < 150; i++) r.Step();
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
    // Missions: a Gale loop lights one, the bell tower starts it, and it pays when its goal is met.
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
    void Tower()
    {
        if (g.Stage == Phase.Plunge) r.Launch();
        var b = g.Balls.First(x => !x.Frozen && x.Rail == null);
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.Saucer.X, Table.Saucer.Y - 2, 0, 100, 0, 100);
        for (var i = 0; i < 90; i++) r.Step(Input.Left | Input.Right);
    }
    g.Players[0].LockLit = false;
    Shoot(g.Table.Gale);
    Check(g.Players[0].MissionLit, "a Gale loop lights a mission");
    Tower();
    Check(g.Running == StormholdGame.Mission.RampRush, $"the bell tower starts the first mission ({g.Running})");
    var before = g.Players[0].Score;
    Shoot(g.Table.Skybridge);
    g.Players[0].LockLit = false;
    Shoot(g.Table.Skybridge);
    Check(g.Running == StormholdGame.Mission.None && g.Players[0].MissionsDone == 1 && g.Players[0].Score - before >= 30000,
        $"Ramp Rush pays when two Skybridges are made in time (+{g.Players[0].Score - before})");
    g.Players[0].LockLit = false;
    Shoot(g.Table.Gale);
    Tower();
    Check(g.Running == StormholdGame.Mission.CellSurge, "the next mission is the next in line");
    for (var i = 0; i < 21 * 60 && g.Running != StormholdGame.Mission.None; i++) r.Step(Input.Left | Input.Right);
    Check(g.Running == StormholdGame.Mission.None && g.Players[0].NextMission == 1, "a mission that runs out of time fails and waits to be tried again");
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
}

[Flags]
enum Input { None = 0, Left = 1, Right = 2, Green = 4, Pull = 8, Nudge = 16 }

/// <summary>A controller as the hardware reports it: the far console's stick in screen directions.</summary>
sealed class Pad : IPlayerConsole
{
    public JoystickDirection Stick;
    public bool Green, Lamp;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Lamp = green;
    public Buttons ReadButtons() => Green ? Buttons.Green : Buttons.None;
    public JoystickDirection ReadJoystick() => Stick;

    public void Set(Input input, bool farSeat)
    {
        Green = input.HasFlag(Input.Green);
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
