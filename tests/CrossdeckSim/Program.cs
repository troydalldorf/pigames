// Headless checks for Crossdeck, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/CrossdeckSim [runs]
// Checks that every card, charm and event fits the panel's 3x5 font, that the sprites are the right
// size, and each co-op rule directly on a fight (Mark, Crossfire, Cover, Taunt, Relay, Burn, Weak,
// Spikes, Anchor, Rally, the Forgeking's melt, summons). Then plays whole runs with two bots on both
// seats to report win rates, run length, how much each seat does and which cards win; plays a few
// through the real game (controllers, lights, drawing) in both modes; and checks a save round-trips.
// Fails loudly if anything throws, a run never ends, or frames get too bright for the cabinet's supply.
// CROSSDECK_SNAP=<dir> saves PNG frames.
using System.Drawing;
using System.IO.Compression;
using System.Text.Json;
using Core;
using Core.Display;
using Crossdeck;
using Crossdeck.Bits;

var failures = 0;
var runs = args.Length > 0 ? int.Parse(args[0]) : 300;
var snapDir = Environment.GetEnvironmentVariable("CROSSDECK_SNAP");
if (Environment.GetEnvironmentVariable("CROSSDECK_HP") is { } hps) Monsters.HpScale = float.Parse(hps);
if (Environment.GetEnvironmentVariable("CROSSDECK_DMG") is { } dms) Monsters.DmgScale = float.Parse(dms);
if (snapDir != null) Directory.CreateDirectory(snapDir);

void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- Fits the panel ----------

int W(string s) => s.Length == 0 ? 0 : s.Length * 4 - 1;
var badText = new List<string>();
foreach (var c in Cards.Every)
{
    if (c.Name.Length > 10) badText.Add(c.Id + " name");
    if (c.Text.Length > 4) badText.Add(c.Id + " lines");
    foreach (var up in new[] { false, true })
    {
        for (var i = 0; i < c.Text.Length; i++) if (c.Line(i, up).Length > 10) badText.Add($"{c.Id} line {i} '{c.Line(i, up)}'");
        if (W(c.Face(up, 12)) > 7) badText.Add($"{c.Id} face '{c.Face(up, 12)}'");
    }
    if (!Art.Icons.ContainsKey(c.Icon)) badText.Add(c.Id + " icon");
}
foreach (var ch in Charms.All)
{
    if (W(ch.Name) > 54) badText.Add(ch.Id + " name");
    if (ch.Text.Length > 3 || ch.Text.Any(l => W(l) > 61)) badText.Add(ch.Id + " text");
    if (!Art.Icons.ContainsKey(ch.Icon)) badText.Add(ch.Id + " icon");
}
foreach (var e in Run.Events)
{
    if (e.Text.Length > 3 || e.Text.Any(l => W(l) > 61) || W(e.Name) > 60) badText.Add(e.Id + " text");
    if (e.Options.Any(o => W(o) > 26)) badText.Add(e.Id + " options");
}
foreach (var f in Monsters.Floors) if (W(f.Name) > 62) badText.Add(f.Name);
Check(badText.Count == 0, "every card, charm and event fits the panel" + (badText.Count > 0 ? ": " + string.Join(", ", badText) : ""));

var badSprites = Monsters.Every.Where(m => m.Sprite.Length > 10 || m.Sprite.Any(r => r.Length != (m.Boss ? 16 : 10)) || m.Sprite.Any(r => r.Any(ch => ch != '.' && !m.Pal.ContainsKey(ch)))).Select(m => m.Id).ToList();
Check(badSprites.Count == 0, "monster sprites are 10 wide (16 for bosses), at most 10 tall, every colour known" + (badSprites.Count > 0 ? ": " + string.Join(", ", badSprites) : ""));
var ids = Cards.Every.Select(c => c.Id).ToHashSet();
Check(Cards.Starter.Concat(Cards.Pool).All(l => l.All(ids.Contains)), "every starter and pool card exists");
Check(Monsters.Floors.All(f => f.Easy.Concat(f.Hard).Concat(f.Elites).SelectMany(g => g).Append(f.Boss).All(id => Monsters.Every.Any(m => m.Id == id))), "every floor's monsters exist");

// ---------- Rules, one at a time ----------

Fight Test(string[] mons, string[] hand0, string[] hand1, params string[] charms)
{
    var heroes = new[] { new Hero(0), new Hero(1) };
    var f = new Fight(heroes, mons, new Random(5), charms.ToHashSet(), false, mons.Length == 1 && Monsters.Get(mons[0]).Boss, new List<Ev>());
    for (var s = 0; s < 2; s++)
    {
        heroes[s].Hand.Clear();
        foreach (var id in s == 0 ? hand0 : hand1) heroes[s].Hand.Add(new CardRef(id));
        heroes[s].Energy = 3;
    }
    foreach (var m in f.Mons) { m.Hp = m.Max = 100; m.Burn = 0; }
    return f;
}
var ev = new List<Ev>();
void EndTurn(Fight f)
{
    f.SetReady(0, true, ev);
    f.SetReady(1, true, ev);
    for (var i = 0; i < 2000 && f.Phase != FPhase.Plan || i < 12; i++) f.Step(ev);
}

{
    var f = Test(new[] { "bramblet" }, new[] { "mark" }, new[] { "jab" });
    var m = f.Mons[0];
    f.Play(0, 0, m, ev);
    f.Play(1, 0, m, ev);
    Check(m.Hp == 100 - 12, $"Mark doubles the partner's next hit (hp {m.Hp}, want 88)");
}
{
    var f = Test(new[] { "bramblet" }, new[] { "jab", "jab" }, new[] { "jab", "jab" });
    var m = f.Mons[0];
    f.Play(0, 0, m, ev); f.Play(1, 0, m, ev); f.Play(1, 0, m, ev); f.Play(0, 0, m, ev);
    Check(m.Hp == 100 - 24 - 3, $"Crossfire counts once per monster per turn (hp {m.Hp}, want 73)");
}
{
    var f = Test(new[] { "bramblet" }, new[] { "jab" }, new[] { "cover" });
    f.Play(1, 0, null, ev);
    Check(f.H[0].Block == 7 && f.H[1].Block == 0, "Cover gives the partner 7 block");
}
{
    var f = Test(new[] { "thornhog", "thornhog" }, new string[0], new[] { "taunt" });
    foreach (var m in f.Mons) { m.Next = new Move(Act.Attack, 5); m.ChosenTarget = 0; }
    f.Play(1, 0, null, ev);
    Check(f.Mons.All(m => f.TargetOf(m) == 1), "Taunt turns every single-target attack onto the taunter");
}
{
    var f = Test(new[] { "bramblet" }, new string[0], new[] { "relay", "jab", "brace" });
    f.Play(1, 0, null, ev);
    Check(f.H[0].Hand.Count == 1 && f.H[0].Hand[0].Id == "jab" && f.H[1].Hand.Count == 2, "Relay passes the card next to it to the partner and draws one");
}
{
    var f = Test(new[] { "bramblet" }, new[] { "kindle" }, new string[0]);
    var m = f.Mons[0];
    f.Play(0, 0, m, ev);
    EndTurn(f);
    Check(m.Hp == 96 && m.Burn == 3, $"Burn hurts at the monsters' turn and fades by one (hp {m.Hp} burn {m.Burn})");
}
{
    var f = Test(new[] { "bramblet" }, new[] { "jab" }, new string[0]);
    f.H[0].Weak = 1;
    f.Play(0, 0, f.Mons[0], ev);
    Check(f.Mons[0].Hp == 100 - 4, "Weak cuts a hero's hits by a quarter");
}
{
    var f = Test(new[] { "thornhog" }, new string[0], new[] { "spikes", "anchor" });
    var m = f.Mons[0];
    m.Next = new Move(Act.Attack, 5);
    m.ChosenTarget = 1;
    f.Play(1, 0, null, ev);
    f.Play(1, 0, null, ev);
    EndTurn(f);
    Check(m.Hp == 97 && f.H[1].Block == 1, $"Spikes hurt an attacker and Anchor's block lasts into the next turn (hp {m.Hp}, block {f.H[1].Block})");
}
{
    var f = Test(new[] { "thornhog" }, new string[0], new[] { "rally" });
    f.H[0].Hp = 0;
    f.H[0].Down = true;
    f.Play(1, 0, null, ev);
    Check(!f.H[0].Down && f.H[0].Hp == 8 && f.H[0].Hand.Count > 0, "Rally brings a downed partner back up with cards to play");
}
{
    var f = Test(new[] { "forgeking" }, new[] { "inferno" }, new string[0]);
    var m = f.Mons[0];
    m.Hp = 52;
    f.H[0].Block = f.H[1].Block = 9;
    f.Play(0, 0, m, ev);
    Check(m.Second && m.Next?.Act == Act.Melt, "the Forgeking turns at half health and melts block first");
    ev.Clear();
    EndTurn(f);
    Check(ev.Any(e => e.Kind == EvKind.Melt), "the Forgeking's first move in its second phase is Melt");
}
{
    var f = Test(new[] { "thornmother" }, new string[0], new string[0]);
    var m = f.Mons[0];
    m.Next = new Move(Act.Summon, 1);
    EndTurn(f);
    Check(f.Living.Count() == 2, "the Thornmother grows a Bramblet");
}

// ---------- Whole runs, rules only, two bots ----------

(Run Run, int Ticks, int[] Dealt, int Turns, int Fights) PlayRun(int seed, int skill0, int skill1, int pace)
{
    var run = new Run(seed);
    var bots = new[] { new Bot(0, skill0, seed * 3 + 1, pace), new Bot(1, skill1, seed * 3 + 2, pace) };
    var inp = new[] { new SeatInput(), new SeatInput() };
    var evs = new List<Ev>();
    var dealt = new int[2];
    var tick = 0;
    int turns = 0, fights = 0;
    for (; tick < 60 * 60 * 120 && run.Phase is not (RPhase.Won or RPhase.Lost); tick++)
    {
        bots[0].Think(run, inp[0]);
        bots[1].Think(run, inp[1]);
        evs.Clear();
        run.Step(inp, evs);
        inp[0].Clear();
        inp[1].Clear();
        foreach (var e in evs)
        {
            if (e.Kind == EvKind.HitMon && e.Seat >= 0) dealt[e.Seat] += e.V;
            if (e.Kind == EvKind.TurnStart) turns++;
            if (e.Kind == EvKind.Enter && (Room)e.V is Room.Fight or Room.Elite or Room.Boss) fights++;
        }
    }
    return (run, tick, dealt, turns, fights);
}

var wins = 0;
var floors = new int[4];
var lengths = new List<double>();
var dealtAll = new long[2];
var stuck = 0;
var cardRuns = new Dictionary<string, (int Runs, int Wins)>();
long allTurns = 0, allFights = 0, allRooms = 0, wonTurns = 0, wonRooms = 0;
for (var i = 0; i < runs; i++)
{
    var (run, ticks, dealt, turns, fights) = PlayRun(1000 + i, 1, 1, 1);
    if (run.Phase is not (RPhase.Won or RPhase.Lost)) stuck++;
    var won = run.Phase == RPhase.Won;
    if (won) wins++;
    allTurns += turns; allFights += fights; allRooms += run.Rooms;
    if (won) { wonTurns += turns; wonRooms += run.Rooms; }
    floors[won ? 3 : run.Floor]++;
    dealtAll[0] += dealt[0];
    dealtAll[1] += dealt[1];
    foreach (var id in run.Heroes.SelectMany(h => h.Deck).Select(c => c.Id).Distinct())
    {
        cardRuns.TryGetValue(id, out var cr);
        cardRuns[id] = (cr.Runs + 1, cr.Wins + (won ? 1 : 0));
    }
}
Console.WriteLine($"strong bots: won {wins}/{runs} ({100.0 * wins / runs:0}%); ended on floor 1/2/3: {floors[0]}/{floors[1]}/{floors[2]}");
var perFight = allTurns / (double)Math.Max(1, allFights);
var humanMin = wins == 0 ? 0 : (wonTurns * 20.0 + wonRooms * 15.0) / wins / 60;
Console.WriteLine($"turns per fight {perFight:0.0}; a won run has {wonRooms / Math.Max(1.0, wins):0} rooms and {wonTurns / Math.Max(1.0, wins):0} turns: about {humanMin:0} min for people at 20 s a turn and 15 s a room");
Check(perFight is > 2.8 and < 6.5, $"fights last 3-6 turns ({perFight:0.0})");
Check(humanMin is > 20 and < 45, $"a won run takes people about 25-35 minutes ({humanMin:0})");
Console.WriteLine($"damage dealt by seat: Ember {dealtAll[0] * 100 / Math.Max(1, dealtAll[0] + dealtAll[1])}%, Warden {dealtAll[1] * 100 / Math.Max(1, dealtAll[0] + dealtAll[1])}%");
Console.WriteLine("win rate in runs holding each card (runs): " + string.Join(", ", cardRuns.Where(kv => kv.Value.Runs >= runs / 20).OrderByDescending(kv => kv.Value.Wins / (double)kv.Value.Runs)
    .Select(kv => $"{kv.Key} {100 * kv.Value.Wins / kv.Value.Runs}% ({kv.Value.Runs})")));
Check(stuck == 0, $"every run ends ({stuck} stuck)");
Check(wins * 100 >= runs * 35 && wins * 100 <= runs * 55, $"strong bots win a whole run 35-55% of the time ({100.0 * wins / runs:0}%)");
Check(floors[0] < runs * 0.45, $"most strong runs get past floor 1 ({floors[0]} ended there)");
var share = dealtAll[0] / (double)Math.Max(1, dealtAll[0] + dealtAll[1]);
Check(share is > 0.45 and < 0.78, $"neither hero is a passenger: Ember deals {share:P0} of the damage");

var weakWins = 0;
var weakFloor1 = 0;
for (var i = 0; i < runs / 3; i++)
{
    var (run, _, _, _, _) = PlayRun(5000 + i, 0, 0, 1);
    if (run.Phase == RPhase.Won) weakWins++;
    if (run.Floor == 0 && run.Phase == RPhase.Lost) weakFloor1++;
}
Console.WriteLine($"random bots: won {weakWins}/{runs / 3}, lost on floor 1 {weakFloor1}");
Check(weakWins == 0, "random play never wins a run");
Check(weakFloor1 * 10 >= runs / 3 * 6, "random play mostly dies on floor 1");

// ---------- Through the real game: controllers, lights and drawing ----------

var pd = new PixelDisplay();
foreach (var mode in new[] { CrossdeckMode.Coop, CrossdeckMode.Solo })
{
    for (var g = 0; g < 3; g++)
    {
        var clock = 0.0;
        var game = new CrossdeckGame(mode, () => clock, 77 + g, useSaves: false);
        var b0 = new BotConsole(game, 0, 31 + g);
        var b1 = new BotConsole(game, 1, 41 + g);
        var frames = 0;
        double peak = 0, sum = 0;
        var snaps = 0;
        for (; frames < 30 * 60 * 90 && game.State == GameOverState.None; frames++)
        {
            game.HandleInput(b0);
            game.Handle2PInput(b1);
            clock += 1000.0 / 30;
            game.Update();
            game.Draw(pd);
            var mean = pd.Mean();
            sum += mean;
            peak = Math.Max(peak, pd.MeanOver(30, mean));
            if (snapDir != null && g == 0 && frames % 450 == 0 && snaps < 60)
                pd.SavePng(Path.Combine(snapDir, $"{mode}-{snaps++:00}-{game.Run.Phase}.png"));
        }
        Console.WriteLine($"{mode} game {g}: {game.State} after {frames / 30 / 60} min, floor {game.Run.Floor + 1}, score {game.FinalScore}, mean {sum / frames:0.0}/255, worst second {peak:0.0}, lights written {b0.Lights + b1.Lights}");
        Check(game.State != GameOverState.None, $"{mode} game {g} ends");
        Check(pd.OffScreen == 0, "nothing is drawn off the panel");
        Check(peak < 45, $"no second averages over 45/255 ({peak:0.0})");
        Check(sum / frames < 28, $"the panel averages under 28/255 ({sum / frames:0.0})");
        if (mode == CrossdeckMode.Solo) Check(b1.Presses == 0, "in 1P the far controller isn't needed");
    }
}

// ---------- Saves ----------
{
    var run = new Run(4242);
    var bots = new[] { new Bot(0, 1, 1, 1), new Bot(1, 1, 2, 1) };
    var inp = new[] { new SeatInput(), new SeatInput() };
    var evs = new List<Ev>();
    var saves = 0;
    SaveData? last = null;
    for (var i = 0; i < 60 * 60 * 20 && saves < 6; i++)
    {
        bots[0].Think(run, inp[0]);
        bots[1].Think(run, inp[1]);
        run.Step(inp, evs);
        inp[0].Clear();
        inp[1].Clear();
        if (run.SaveDue)
        {
            run.SaveDue = false;
            saves++;
            last = run.ToSave();
        }
    }
    var json = JsonSerializer.Serialize(last);
    var back = JsonSerializer.Deserialize<SaveData>(json)!;
    Check(Run.Valid(back), "a saved run reads back as valid");
    var resumed = new Run(1, back);
    Check(resumed.Phase == RPhase.Title, "a saved run is offered on the title screen");
    var pick = new[] { new SeatInput { Green = true }, new SeatInput() };
    for (var i = 0; i < 12; i++) resumed.Step(i == 11 ? pick : new[] { new SeatInput(), new SeatInput() }, evs);
    Check(resumed.Phase == RPhase.Map && resumed.Floor == back.Floor && resumed.Col == back.Col && resumed.Gold == back.Gold
          && resumed.Heroes[0].Deck.Count == back.Decks[0].Count && resumed.Heroes[1].Hp == back.Hp[1], "Continue puts the party back where it was");
    back.Decks[0].Add("nonsense");
    Check(!Run.Valid(back), "a save with an unknown card is refused");
}

Console.WriteLine(failures == 0 ? "ALL OK" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;

/// <summary>A controller worked by a bot: each tap is a press for one read, then a release.</summary>
class BotConsole : IPlayerConsole
{
    private readonly CrossdeckGame game;
    private readonly Bot bot;
    private readonly SeatInput want = new();
    private bool release;
    private JoystickDirection stick;
    private Buttons buttons;
    public int Lights, Presses;

    public BotConsole(CrossdeckGame game, int seat, int seed)
    {
        this.game = game;
        bot = new Bot(seat, 1, seed, 9);
    }

    public JoystickDirection ReadJoystick()
    {
        if (release)
        {
            release = false;
            stick = JoystickDirection.None;
            buttons = Buttons.None;
            return stick;
        }
        want.Clear();
        bot.Think(game.Run, want);
        bot.Think(game.Run, want);
        stick = want.Left ? JoystickDirection.Left : want.Right ? JoystickDirection.Right : want.Up ? JoystickDirection.Up : want.Down ? JoystickDirection.Down : JoystickDirection.None;
        buttons = want.Green ? Buttons.Green : want.Blue ? Buttons.Blue : want.Red ? Buttons.Red : Buttons.None;
        if (stick != JoystickDirection.None || buttons != Buttons.None)
        {
            release = true;
            Presses++;
        }
        return stick;
    }

    public Buttons ReadButtons() => buttons;

    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Lights++;
}

class PixelDisplay : IDisplay
{
    private readonly Color[] pixels = new Color[64 * 64];
    private readonly Queue<double> recent = new();
    private double recentSum;
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color)
    {
        if (x is < 0 or > 63 || y is < 0 or > 63) { OffScreen++; return; }
        pixels[y * 64 + x] = color;
    }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => SetPixel(x, y, color);
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => SetPixel(x, y, color);

    public double Mean() => pixels.Average(p => (p.R + p.G + p.B) / 3.0);

    public double MeanOver(int frames, double latest)
    {
        recent.Enqueue(latest);
        recentSum += latest;
        if (recent.Count > frames) recentSum -= recent.Dequeue();
        return recentSum / recent.Count;
    }

    public void SavePng(string path)
    {
        // An 8x enlarged PNG, written by hand so the sim needs no imaging library.
        const int s = 6;
        var w = 64 * s;
        var raw = new byte[(w * 3 + 1) * w];
        for (var y = 0; y < w; y++)
        {
            raw[y * (w * 3 + 1)] = 0;
            for (var x = 0; x < w; x++)
            {
                var p = pixels[y / s * 64 + x / s];
                var lit = x % s != s - 1 && y % s != s - 1;
                var o = y * (w * 3 + 1) + 1 + x * 3;
                raw[o] = lit ? p.R : (byte)0; raw[o + 1] = lit ? p.G : (byte)0; raw[o + 2] = lit ? p.B : (byte)0;
            }
        }
        using var ms = new MemoryStream();
        void Chunk(string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); ms.Write(len);
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            ms.Write(td);
            var crc = BitConverter.GetBytes(Crc(td)); Array.Reverse(crc); ms.Write(crc);
        }
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var hdr = new byte[13];
        var wb = BitConverter.GetBytes(w); Array.Reverse(wb);
        wb.CopyTo(hdr, 0); wb.CopyTo(hdr, 4);
        hdr[8] = 8; hdr[9] = 2;
        Chunk("IHDR", hdr);
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Fastest, true)) zs.Write(raw);
            Chunk("IDAT", z.ToArray());
        }
        Chunk("IEND", Array.Empty<byte>());
        File.WriteAllBytes(path, ms.ToArray());
    }

    private static uint Crc(byte[] d)
    {
        uint c = 0xffffffff;
        foreach (var b in d)
        {
            c ^= b;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xffffffff;
    }
}
