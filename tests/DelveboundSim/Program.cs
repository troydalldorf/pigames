// Headless checks for Delvebound, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/DelveboundSim [games]
// Checks the room templates and the map stitcher, the gear and experience rules and the save
// file, then plays whole co-op and solo games (camp, delve, spoils) through the controllers
// with computer heroes, failing loudly if anything throws, draws off the screen, runs too
// bright, or never ends; then plays a run of sessions to watch heroes grow.
// DELVEBOUND_SNAP=<dir> saves frames as PPM.
using System.Drawing;
using Core;
using Core.Display;
using Delvebound;
using Delvebound.Bits;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
var failures = 0;
var games = args.Length > 0 ? int.Parse(args[0]) : 6;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

// ---------- Templates and maps ----------
{
    foreach (var (name, rows) in Map.Templates)
    {
        var w = rows[0].Length;
        Check(rows.All(r => r.Length == w), $"template {name} is a rectangle ({w}x{rows.Length})");
        Check(w <= Map.CellW - 2 && rows.Length <= Map.CellH - 2, $"template {name} fits its cell");
        Check(rows[0].All(c => c is '#' or 'T') && rows[^1].All(c => c == '#') && rows.All(r => r[0] == '#' && r[^1] == '#'), $"template {name} is walled in");
        Check(Enumerable.Range(0, w).All(i => rows[0][i] != 'T' || rows[1][i] != '#'), $"template {name}: every torch hangs over floor");
    }
    var bad = 0;
    var roomCounts = new List<int>();
    for (var seed = 0; seed < 60; seed++)
    {
        var m = Map.Build(new Random(seed));
        roomCounts.Add(m.Rooms.Count);
        var start = m.Rooms[0];
        var flow = m.Flow((int)(start.Cx / Map.T), (int)(start.Cy / Map.T));
        foreach (var r in m.Rooms)
            if (flow[(int)(r.Cy / Map.T) * m.W + (int)(r.Cx / Map.T)] == int.MaxValue) { bad++; Console.WriteLine($"     seed {seed}: room {r.Index} ({r.Template}) unreachable"); }
        for (var i = 0; i < m.Rooms.Count; i++)
        for (var j = i + 1; j < m.Rooms.Count; j++)
        {
            Room a = m.Rooms[i], b = m.Rooms[j];
            if (a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H) { bad++; Console.WriteLine($"     seed {seed}: rooms {i} and {j} overlap"); }
        }
        if (m.Rooms.Count(r => r.Kind == RoomKind.Boss) != 1 || m.Rooms.Count(r => r.Kind == RoomKind.Nest) != 1) bad++;
        foreach (var r in m.Rooms.Where(r => r.Kind != RoomKind.Start))
            if (r.Doors.Count == 0) { bad++; Console.WriteLine($"     seed {seed}: room {r.Index} has no doors"); }
        foreach (var (tx, ty) in m.Torches)
            if (m.At(tx, ty) != Tile.Wall || m.At(tx, ty + 1) != Tile.Floor) { bad++; Console.WriteLine($"     seed {seed}: torch at {tx},{ty} isn't on a wall face"); }
    }
    Check(bad == 0, $"60 stitched maps: every room reachable, none overlapping, one boss and one nest den, torches on faces ({bad} problems)");
    Check(roomCounts.Min() >= 8, $"each delve has at least 8 rooms ({roomCounts.Min()}-{roomCounts.Max()}, the hoard included)");
}

// ---------- Gear, experience and the save ----------
{
    var r = new Random(5);
    var items = Enumerable.Range(0, 4000).Select(_ => Gear.Roll(r, 3, 1)).ToList();
    var epic = items.Count(i => i.Rarity == Rarity.Epic) / 40.0;
    var rare = items.Count(i => i.Rarity == Rarity.Rare) / 40.0;
    Check(epic is > 4 and < 11 && rare is > 22 && rare < 36, $"danger 1 drops: about 7% epic and 30% rare ({epic:0.0}% / {rare:0.0}%)");
    Check(items.All(i => i.Perks.Count == (i.Slot == Slot.Relic ? 0 : (int)i.Rarity) && i.Perks.Distinct().Count() == i.Perks.Count), "rare items have one perk, epics two, relics none, never doubled");
    Check(items.All(i => Gear.BySlot[(int)i.Slot].Contains(i.Type)), "every item's type belongs to its slot");
    Check(items.Where(i => i.Rarity != Rarity.Epic).All(i => i.Power is >= 2 and <= 4), "power rolls within one of the foe's level");

    var p = new Profile();
    var gained = p.AddXp(Profile.Need(1) + Profile.Need(2) + 5);
    Check(gained == 2 && p.Level == 3 && p.Xp == 5 && p.Sparks == 50, $"experience carries over two levels and pays sparks (lv {p.Level}, xp {p.Xp}, sparks {p.Sparks})");
    for (var i = 0; i < Profile.PackSize + 3; i++) p.Stow(new Item { Type = ItemType.Bow, Power = i + 1 });
    Check(p.Pack.Count == Profile.PackSize && p.Pack.Min(i => i.Power) == 4, "a full pack melts down its weakest items");

    var path = Path.Combine(Path.GetTempPath(), $"delvebound-test-{Environment.ProcessId}.json");
    var save = new SaveData();
    save.Seats[1].Level = 7;
    save.Seats[1].Melee = new Item { Type = ItemType.Maul, Rarity = Rarity.Epic, Power = 9, Perks = { Perk.Burn, Perk.Crit } };
    save.Save(path);
    var back = SaveData.Load(path);
    Check(back.Seats[1].Level == 7 && back.Seats[1].Melee.Type == ItemType.Maul && back.Seats[1].Melee.Perks.SequenceEqual(new[] { Perk.Burn, Perk.Crit }), "the save file keeps heroes and their gear");
    File.WriteAllText(path, "{ not json");
    Check(SaveData.Load(path).Seats[0].Level == 1, "a broken save starts fresh");
    File.Delete(path);
}

// ---------- Rules on a delve ----------
{
    var save = new SaveData();
    var f = new Field(FieldMode.Coop, save.Seats, 1, 3);
    var h = f.Heroes[0];
    var gnawer = f.AddFoe(FoeKind.Gnawer, h.X + 5, h.Y, null);
    gnawer.Spawn = 0;
    var input = new HeroInput[2];
    input[0].Dx = 1;
    f.Step(input);
    input[0] = new HeroInput { Red = true };
    for (var i = 0; i < 30 && !gnawer.Dead; i++) { f.Step(input); input[0].Red = !input[0].Red; }
    Check(gnawer.Dead, "a sword kills a gnawer in a few blows");
    Check(save.Seats[0].Xp > 0 && save.Seats[1].Xp == save.Seats[0].Xp, $"both heroes get the kill's experience ({save.Seats[0].Xp}/{save.Seats[1].Xp})");

    h.Hp = 1;
    h.Hurt = 0;
    f.Heroes[1].X = h.X - 30;
    var husk = f.AddFoe(FoeKind.Husk, h.X + 6, h.Y, null);
    husk.Spawn = 0;
    input[0] = default;
    for (var i = 0; i < 200 && !h.Down; i++) f.Step(input);
    Check(h.Down, "a husk's smash puts a hero at 1 HP down");
    f.Foes.Clear();
    var p2 = f.Heroes[1];
    p2.X = h.X + 3;
    p2.Y = h.Y;
    for (var i = 0; i < Field.ReviveTicks + 5; i++) f.Step(input);
    Check(!h.Down && h.Hp > 0, "a partner standing by brings a downed hero back");
}

// ---------- Whole games through the controllers ----------
var snapDir = Environment.GetEnvironmentVariable("DELVEBOUND_SNAP");
var runs = new List<(DelveboundMode Mode, int Seed)>();
for (var i = 0; i < games; i++) runs.Add((DelveboundMode.Coop, i + (Environment.GetEnvironmentVariable("DELVEBOUND_SEED") is { } sd ? int.Parse(sd) : 0)));
for (var i = 0; i < games; i++) runs.Add((DelveboundMode.Solo, 100 + i + (Environment.GetEnvironmentVariable("DELVEBOUND_SEED") is { } sd2 ? int.Parse(sd2) : 0)));
int coopWins = 0, soloWins = 0;
var minutes = new List<double>();
var delveLevels = new List<double>();
var campLevels = new List<double>();
var worstSecond = 0.0;
foreach (var (mode, seed) in runs)
{
    var (game, clock, frames, display, light, level, camp, worst, levelsUp) = Play(mode, seed, new SaveData(), snapDir);
    var f = game.Field;
    var won = game.State is GameOverState.TeamWins or GameOverState.Player1Wins;
    var name = $"{mode} game {seed}";
    var room = f?.Map.Rooms.Count(r => r.Cleared) ?? 0;
    Console.WriteLine($"     {name}: boss left {(f?.Boss is { } bb ? $"{bb.Hp / bb.MaxHp:P0}" : "-")}");
    Console.WriteLine($"     {name}: {game.State} after {clock / 60000:0.0} min, rooms {room}, lanterns {f?.Lanterns}, score {game.FinalScore}, levels +{levelsUp}, found {string.Join("/", f?.Heroes.Select(h => h.Found) ?? Array.Empty<int>())}, light {level:0.0} (camp {camp:0.0}, worst second {worst:0.0})");
    Check(game.State != GameOverState.None, $"{name}: the game ends ({game.State})");
    Check(display.OffScreen == 0, $"{name}: nothing drawn off screen ({display.OffScreen})");
    Check(game.FinalScore > 0, $"{name}: a score for the table ({game.FinalScore})");
    if (mode == DelveboundMode.Coop) Check(game.State is GameOverState.TeamWins or GameOverState.EndOfGame, $"{name}: co-op ends as a team win or game over");
    else Check(game.State is GameOverState.Player1Wins or GameOverState.EndOfGame, $"{name}: solo ends as a win or game over");
    if (won) { if (mode == DelveboundMode.Coop) coopWins++; else soloWins++; minutes.Add(clock / 60000); }
    delveLevels.Add(level);
    campLevels.Add(camp);
    worstSecond = Math.Max(worstSecond, worst);
}
Check(delveLevels.Max() < 25, $"the delve averages under 25/255 on the panel (worst game {delveLevels.Max():0.0})");
Check(campLevels.Max() < 25, $"the camp averages under 25/255 (worst {campLevels.Max():0.0})");
Check(worstSecond < 70, $"no second is blinding ({worstSecond:0.0})");
Check(coopWins > 0, $"a pair of fresh computer heroes can ring out the bell ({coopWins} of {games})");
Check(soloWins > 0, $"a fresh computer hero can, alone ({soloWins} of {games})");
if (minutes.Count > 0) Console.WriteLine($"     a won game took {minutes.Average():0.0} min on average");

// ---------- A run of sessions with one save ----------
if (Environment.GetEnvironmentVariable("DELVEBOUND_QUICK") == null)
{
    var save = new SaveData();
    var tiers = new List<int>();
    for (var s = 0; s < 8; s++)
    {
        var (game, _, _, _, _, _, _, _, _) = Play(DelveboundMode.Coop, 500 + s, save, null);
        tiers.Add(game.Field?.Danger ?? 0);
        var p = save.Seats[0];
        Console.WriteLine($"     session {s + 1}: danger {game.Field?.Danger} {game.State}, P1 lv {p.Level} gear {p.Melee.Name} {p.Melee.Power}/{p.Ranged.Name} {p.Ranged.Power}/{p.Armour.Name} {p.Armour.Power}/{p.Relic.Name} {p.Relic.Power}, pack {p.Pack.Count}, sparks {p.Sparks}; P2 lv {save.Seats[1].Level}");
    }
    Check(save.Seats[0].Level >= 5, $"heroes grow over a run of games (P1 level {save.Seats[0].Level})");
    Check(tiers.Max() >= 2, $"clearing a danger tier opens the next, and the bots take it (reached {tiers.Max()})");
    Check(save.Seats.All(p => new[] { p.Melee, p.Ranged, p.Armour, p.Relic }.Sum(i => i.Power) > 4), "the camp's enchanting and wearing raises gear power");
}

Check(Core.Sounds.Audio.PlayCount("delvebound camp") > 0, "music: delvebound camp plays");
Check(Core.Sounds.Audio.PlayCount("delvebound delve") > 0, "music: delvebound delve plays");
Check(Core.Sounds.Audio.PlayCount("delvebound bell") > 0, "music: delvebound bell plays");

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;

static (DelveboundGame, double, int, CheckingDisplay, PixelDisplay, double, double, double, int) Play(DelveboundMode mode, int seed, SaveData save, string? snapDir)
{
    var clock = 0.0;
    var game = new DelveboundGame(mode, () => clock, new Random(seed), save);
    var pilots = new[] { new Pilot(game, 0, new Random(seed + 100)), new Pilot(game, 1, new Random(seed + 200)) };
    var display = new CheckingDisplay();
    var light = new PixelDisplay();
    var frames = 0;
    double sum = 0, campSum = 0, worst = 0;
    int n = 0, campN = 0;
    var startLevels = save.Seats.Sum(p => p.Level);
    while (game.State == GameOverState.None && frames < 60 * 60 * 25)
    {
        clock += 16 + frames % 3 * 0.5;
        game.HandleInput(pilots[0]);
        game.Handle2PInput(pilots[1]);
        game.Update();
        if (frames % 2 == 0) game.Draw(display);
        frames++;
        if (frames > 60 * 60 * 25 - 60 && frames % 6 == 0 && game.Field is { } tf)
            Console.WriteLine($"       t{frames} p0 {pilots[0].plan.Dx},{pilots[0].plan.Dy} R{pilots[0].plan.Red} G{pilots[0].plan.Green} B{pilots[0].plan.Blue} at {tf.Heroes[0].X:0.0},{tf.Heroes[0].Y:0.0} swing {tf.Heroes[0].Swing} | p1 {pilots[1].plan.Dx},{pilots[1].plan.Dy} R{pilots[1].plan.Red} at {tf.Heroes[^1].X:0.0},{tf.Heroes[^1].Y:0.0} | g0 {tf.Foes.FirstOrDefault(e => e.Kind == FoeKind.Gnawer)?.X:0.0},{tf.Foes.FirstOrDefault(e => e.Kind == FoeKind.Gnawer)?.Y:0.0} act {tf.Foes.FirstOrDefault(e => e.Kind == FoeKind.Gnawer)?.Act}");
        if (frames % 60 == 0)
        {
            game.Draw(light);
            var l = light.Level();
            if (game.Now == DelveboundGame.Phase.Camp) { campSum += l; campN++; }
            else if (game.Now == DelveboundGame.Phase.Delve) { sum += l; n++; worst = Math.Max(worst, l); }
        }
        if (snapDir != null && (frames % 240 == 0 || frames == 12) && frames <= 60 * 60 * 10)
        {
            Directory.CreateDirectory(snapDir);
            game.Draw(light);
            light.Save(Path.Combine(snapDir, $"{mode}-{seed}-{frames:000000}.ppm"));
        }
    }
    if (game.State == GameOverState.None && game.Field is { } sf)
    {
        Console.WriteLine($"     STALL {mode} {seed}: phase {game.Now}, current room {sf.Current?.Index} ({sf.Current?.Template}) wave {sf.Current?.Wave}/{sf.Current?.Waves}, next {sf.NextRoom?.Index} ({sf.NextRoom?.Template})");
        var h0 = sf.Heroes[0];
        int cx = (int)(h0.X / 4), cy = (int)(h0.Y / 4);
        for (var y = cy - 4; y <= cy + 4; y++)
            Console.WriteLine("       " + string.Concat(Enumerable.Range(cx - 10, 21).Select(x => x == cx && y == cy ? '@' : sf.Map.At(x, y) switch { Tile.Wall => '#', Tile.Gate => 'G', _ => sf.Map.Props.Any(p => !p.Broken && (int)(p.X / 4) == x && (int)(p.Y / 4) == y) ? 'p' : '.' })));
        foreach (var h in sf.Heroes) Console.WriteLine($"       hero {h.Id} at {h.X:0.0},{h.Y:0.0} tile {(int)(h.X / 4)},{(int)(h.Y / 4)} down {h.Down} hp {h.Hp:0}");
        foreach (var d in sf.Drops) Console.WriteLine($"       drop {d.Kind} seat {d.Seat} at {d.X:0.0},{d.Y:0.0} tile {(int)(d.X / 4)},{(int)(d.Y / 4)}");
        foreach (var e in sf.Foes) Console.WriteLine($"       foe {e.Kind} room {e.Room} at {e.X:0.0},{e.Y:0.0} spawn {e.Spawn} hp {e.Hp:0}");
        foreach (var r in sf.Map.Rooms) Console.WriteLine($"       room {r.Index} {r.Kind} {r.Template} rect {r.X},{r.Y} {r.W}x{r.H} visited {r.Visited} cleared {r.Cleared}");
    }
    return (game, clock, frames, display, light, n > 0 ? sum / n : 0, campN > 0 ? campSum / campN : 0, worst, save.Seats.Sum(p => p.Level) - startLevels);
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
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
            SetPixel(x + i, y + j, fillColor ?? color);
    }

    public double Level()
    {
        double sum = 0;
        foreach (var c in pixels) sum += (c.R + c.G + c.B) / 3.0;
        return sum / 4096;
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

/// <summary>
/// Plays one seat through its controller: the bot decides, this holds the stick and buttons.
/// The far seat's stick is reported the way that player would push it; the game turns it round.
/// </summary>
class Pilot : IPlayerConsole
{
    private readonly DelveboundGame game;
    private readonly int id;
    private readonly Bot bot;
    public HeroInput plan;

    public Pilot(DelveboundGame game, int id, Random random)
    {
        this.game = game;
        this.id = id;
        bot = new Bot(random, 0.1f);
    }

    public JoystickDirection ReadJoystick()
    {
        plan = default;
        if (id < game.SeatCount)
        {
            if (game.Now == DelveboundGame.Phase.Camp) plan = bot.Camp(game.CampViewFor(id));
            else if (game.Now == DelveboundGame.Phase.Delve && game.Field != null) plan = bot.Decide(game.Field, id);
            else if (game.Now == DelveboundGame.Phase.Results) plan = new HeroInput { Green = game.Ticks % 20 < 2 };
        }
        int dx = plan.Dx, dy = plan.Dy;
        if (id == 1) (dx, dy) = (-dx, -dy);
        var dir = JoystickDirection.None;
        if (dx < 0) dir |= JoystickDirection.Left;
        if (dx > 0) dir |= JoystickDirection.Right;
        if (dy < 0) dir |= JoystickDirection.Up;
        if (dy > 0) dir |= JoystickDirection.Down;
        return dir;
    }

    public Buttons ReadButtons()
    {
        var b = Buttons.None;
        if (plan.Red) b |= Buttons.Red;
        if (plan.Green) b |= Buttons.Green;
        if (plan.Blue) b |= Buttons.Blue;
        return b;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
