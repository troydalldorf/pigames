using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;
using Jaywalker.Bits;

namespace Jaywalker;

public enum JaywalkerMode
{
    /// <summary>One walker, an endless street, the Paver behind. Three lives.</summary>
    Solo,
    /// <summary>One screen of street, a walker from each kerb. First to three crossings.</summary>
    Crossfire,
}

/// <summary>
/// Jaywalker: hop Jay across an endless street of roads, rail lines, rivers and freeways while the Paver,
/// a molten road-roller, grinds up from behind. Vehicles that pass in the next lane while you stand in
/// traffic are skims, worth a growing combo. Land on a truck to ride its roof. Green leaps (hold to charge
/// for two or three lanes), Blue dashes sideways, Red stomps (freezes traffic, shoves the Paver back),
/// Yellow fires Overdrive once skims have filled the meter: slow motion, and you smash through cars.
/// Every 15 to 20 seconds a mutator takes over for ten: Rush, Reverse or Blackout.
///
/// Runs in fixed 30-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class JaywalkerGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed, IHoldYellowToPause
{
    public const int TicksPerSecond = 30;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int IntroTicks = 45, DeathTicks = 42, OverTicks = 150, RoundPauseTicks = 90, MatchEndTicks = 150;
    private const int CrossingsToWin = 3, OverdriveTicks = 150, FreezeTicks = 75, MutatorTicks = 300;
    private const int SuddenRushTicks = 45 * TicksPerSecond, RepeatTicks = 7, HopTicks = 4;

    public static readonly string[] Mutators = { "RUSH", "REVERSE", "BLACKOUT" };

    private readonly JaywalkerMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Jay[] jays;
    private Street street = null!;
    private readonly MusicLoop music = new();
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, introLeft;
    private float cam, wall;
    private string? mutator;
    private string lastMutator = "";
    private int mutatorLeft, mutatorNext;
    private float baseRush = 1;
    private int round, roundTicks, roundOverAt = -1, roundWinner = -1;
    private bool gameOver;
    private int overTicks;

    public JaywalkerGame(JaywalkerMode mode = JaywalkerMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        jays = Crossfire ? new[] { new Jay(0, 1), new Jay(1, -1) } : new[] { new Jay(0, 1) };
        NewStreet();
    }

    private bool Crossfire => mode == JaywalkerMode.Crossfire;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "jaywalker-1p";
    public string HighScoreTitle => "JAYWALKER";
    /// <summary>Crossfire has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Crossfire ? 0 : jays[0].Score;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public Street Street => street;
    public Jay JayOf(int player) => jays[player];
    /// <summary>The Paver's edge in rows; NaN in Crossfire, which has none.</summary>
    public float Wall => Crossfire ? float.NaN : wall;
    public string? Mutator => mutator;
    public int Round => round;
    public bool Running => introLeft == 0 && roundOverAt < 0 && !gameOver;
    /// <summary>How often something happened: a death cause (SPLAT, SPLASH...), SKIM, ROOF, SMASH, STOMP, OVERDRIVE, a mutator, BUMP, ROCKET, CROSSED.</summary>
    public int Count(string what) => events.GetValueOrDefault(what);

    private readonly Dictionary<string, int> events = new();
    private void Note(string what)
    {
        events[what] = Count(what) + 1;
        switch (what)
        {
            case "ROOF": Sfx.Play(Sfx.Thud, 0.8f); Sfx.Play(Sfx.Pickup, 0.7f); break;
            case "BUMP": Sfx.Play(Sfx.Bounce); break;
            case "SMASH": Sfx.Play(Sfx.Crash, 0.8f); break;
            case "SPLAT": case "FLATTENED": case "PAVED": Sfx.Play(JaywalkerSounds.Splat); break;
            case "SPLASH": Sfx.Play(Sfx.Splash); break;
            case "SWEPT": Sfx.Play(Sfx.Hurt); break;
            case "STOMP": Sfx.Play(Sfx.Freeze); break;
            case "OVERDRIVE": Sfx.Play(Sfx.PowerUp); break;
            case "RUSH": case "REVERSE": case "BLACKOUT": Sfx.Play(Sfx.Warning); break;
            case "CROSSED": Sfx.Play(Sfx.LevelUp); break;
            case "ROCKET": Sfx.Play(JaywalkerSounds.Rocket); break;
        }
    }

    private void NewStreet()
    {
        street = new Street(random.Next(), Crossfire, round);
        street.EnsureRows(40);
        cam = Crossfire ? 0 : -3;
        wall = -5;
        if (Crossfire)
        {
            jays[0].Place(0, 7);
            jays[1].Place(Street.CrossfireRows - 1, 8);
            jays[1].Face = -1;
        }
        else jays[0].Place(1, 7);
        foreach (var j in jays)
        {
            j.Stomps = Crossfire ? 1 : Math.Max(1, j.Stomps);
            j.OverdriveLeft = 0;
            j.Combo = 0;
            j.Invulnerable = 0;
        }
        mutator = null;
        baseRush = 1;
        street.Rush = 1;
        street.Reverse = 1;
        mutatorNext = tick + (Crossfire ? 360 : 540);
        introLeft = IntroTicks;
        roundTicks = 0;
        roundOverAt = -1;
        roundWinner = -1;
        for (var k = 0; k < 60; k++) street.Move(0, 40, 1);   // Scatter the traffic before the street appears.
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadPlayer(jays[0], console);

    // Player 2 sits at the top of the board, facing down it: turn their stick round to screen directions.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Crossfire) ReadPlayer(jays[1], new PlayerConsoleInversionDecorator(console));
    }

    private void ReadPlayer(Jay j, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var move = stick.IsUp() ? Move.Up : stick.IsDown() ? Move.Down : stick.IsLeft() ? Move.Left : stick.IsRight() ? Move.Right : Move.None;
        var green = buttons.IsGreenPushed();
        var blue = buttons.IsBluePushed();
        var red = buttons.IsRedPushed();
        var yellow = buttons.IsYellowPushed();
        var live = Running && !j.Down;
        if (live)
        {
            if (move != Move.None && move != j.StickWas) Enqueue(j, move);
            if (green && !j.GreenWas)
            {
                j.GreenHeld = true;
                j.Charge = 0;
            }
            if (!green && j.GreenWas && j.GreenHeld)
            {
                j.GreenHeld = false;
                j.LeapCharge = j.Charge;
                Enqueue(j, Move.Leap);
            }
            if (blue && !j.BlueWas) Enqueue(j, Move.Dash);
            if (red && !j.RedWas) j.PendingStomp = true;
            if (yellow && !j.YellowWas) j.PendingOverdrive = true;
        }
        else j.GreenHeld = false;
        j.Held = move;
        j.StickWas = move;
        j.GreenWas = green;
        j.BlueWas = blue;
        j.RedWas = red;
        j.YellowWas = yellow;

        // Green: always, flickering while it charges. Blue: dash ready. Red: a stomp left. Yellow: Overdrive
        // ready, pulsing. Written only when they change (each write is a slow I2C transfer), or every half second.
        var on = live;
        var lights = (Red: on && j.Stomps > 0,
            Green: on && !(j.GreenHeld && j.Charge >= 10 && tick / 4 % 2 == 0),
            Blue: on && j.DashCooldown == 0,
            Yellow: on && (j.OverdriveLeft > 0 || (j.Meter >= 1 && tick / 8 % 2 == 0)));
        if (lights == j.LightsShown && tick - j.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: lights.Yellow);
        j.LightsShown = lights;
        j.LightsWrittenAt = tick;
    }

    private static void Enqueue(Jay j, Move move)
    {
        if (j.Queue.Count < 2) j.Queue.Enqueue(move);
    }

    // ---------- Ticks ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 6); i++) Tick();
        // Crossfire has no distance to go by, so it's the round's clock: up at half time, and again in the sudden rush.
        if (!gameOver && roundOverAt < 0)
            music.Play(JaywalkerMusic.Rag, Crossfire ? roundTicks * 2 / SuddenRushTicks : JaywalkerMusic.Pace(jays[0].MaxRow, mutator == "RUSH"));
    }

    private void Tick()
    {
        tick++;
        UpdateEffects();
        if (hitStop > 0)
        {
            hitStop--;
            return;
        }
        var ts = !Crossfire && jays[0].OverdriveLeft > 0 ? 0.45f : 1f;
        var first = Crossfire ? 0 : (int)MathF.Floor(cam) - 3;
        street.Move(first, first + 22, ts);
        if (introLeft > 0)
        {
            introLeft--;
            return;
        }
        if (Crossfire) TickCrossfire();
        else TickSolo(ts);
    }

    private void TickSolo(float ts)
    {
        var j = jays[0];
        if (gameOver)
        {
            overTicks++;
            dissolve.Update();
            if (overTicks > OverTicks && State == GameOverState.None) State = GameOverState.EndOfGame;
            return;
        }
        TickJay(j, ts);
        if (gameOver) return;
        if (!j.Down) Paver(j, ts);
        Mutate(j.MaxRow);
        street.EnsureRows(Math.Max(j.R, j.ToR) + 24);
        cam += (Math.Max(j.VisualRow - 4, wall - 2) - cam) * 0.15f;
    }

    private void TickCrossfire()
    {
        if (roundOverAt >= 0)
        {
            var match = jays.Any(j => j.Crossings >= CrossingsToWin);
            if (tick - roundOverAt <= (match ? MatchEndTicks : RoundPauseTicks)) return;
            if (match)
            {
                if (State == GameOverState.None) State = jays[0].Crossings > jays[1].Crossings ? GameOverState.Player1Wins : GameOverState.Player2Wins;
                return;
            }
            round++;
            NewStreet();
            return;
        }
        roundTicks++;
        if (roundTicks == SuddenRushTicks)
        {
            baseRush = 1.3f;
            street.Rush = baseRush * (mutator == "RUSH" ? 1.6f : 1);
            Banner("SUDDEN RUSH", Red);
            Shake(6);
        }
        foreach (var j in jays)
        {
            TickJay(j, 1);
            if (roundOverAt >= 0) return;
        }
        Mutate(round * 30 + roundTicks / 30);
    }

    private void TickJay(Jay j, float ts)
    {
        if (j.ComboLeft > 0 && --j.ComboLeft == 0) j.Combo = 0;
        if (j.DashCooldown > 0) j.DashCooldown--;
        if (j.Invulnerable > 0) j.Invulnerable--;
        if (j.Squash > 0) j.Squash--;
        if (j.Down)
        {
            if (--j.DeadLeft <= 0) Respawn(j);
            return;
        }
        if (j.PendingStomp)
        {
            j.PendingStomp = false;
            Stomp(j);
        }
        if (j.PendingOverdrive)
        {
            j.PendingOverdrive = false;
            Overdrive(j);
        }
        if (j.GreenHeld)
        {
            j.Charge++;
            if (j.Charge >= 10 && tick % 2 == 0)
                sparks.Add(JayX(j) + Rand(-4, 4), JayY(j) + Rand(-4, 4), 0, 0, j.Charge >= 24 ? Cone : Color.White, 4);
        }
        if (j.OverdriveLeft > 0)
        {
            j.OverdriveLeft--;
            if (j.OverdriveLeft % 3 == 0) sparks.Add(JayX(j), JayY(j), Rand(-0.6f, 0.6f), Rand(-0.6f, 0.6f), Rainbow(tick), 8);
        }
        if (!j.Airborne) TakeMove(j);
        if (j.Airborne)
        {
            j.HopLeft--;
            if (j.Leap > 1 || j.Dashing)
                ghosts.Add(new Ghost((int)MathF.Round(j.VisualCol * 4), RowY(j.VisualRow) + 1 - j.Lift, j.Dashing ? DashBlue : Cone, 8));
            MidHop(j);
            if (j.Down) return;
            if (j.HopLeft == 0) Land(j);
            return;
        }
        Stand(j);
    }

    private void TakeMove(Jay j)
    {
        Move move;
        if (j.Queue.Count > 0) move = j.Queue.Dequeue();
        else if (j.Held != Move.None && tick - j.LastHopAt >= RepeatTicks) move = j.Held;
        else return;
        switch (move)
        {
            case Move.Up: Hop(j, 1, 0, HopTicks); break;
            case Move.Down: Hop(j, -1, 0, HopTicks); break;
            case Move.Left:
                j.Face = -1;
                Hop(j, 0, -1, HopTicks);
                break;
            case Move.Right:
                j.Face = 1;
                Hop(j, 0, 1, HopTicks);
                break;
            case Move.Leap:
                var n = j.LeapCharge >= 24 ? 3 : j.LeapCharge >= 10 ? 2 : 1;
                Hop(j, n * j.Forward, 0, HopTicks + 3 * (n - 1), n);
                break;
            case Move.Dash:
                if (j.DashCooldown > 0) break;
                if (Hop(j, 0, 2 * j.Face, 3, 0, true))
                {
                    j.DashCooldown = 24;
                    for (var k = 0; k < 5; k++) sparks.Add(JayX(j), JayY(j) + Rand(-1, 1), -j.Face * Rand(0.5f, 1.5f), 0, DashBlue, 6);
                }
                break;
        }
    }

    private bool Hop(Jay j, int dr, int dc, int duration, int leap = 0, bool dash = false)
    {
        var tr = j.R + dr;
        tr = Crossfire ? Math.Clamp(tr, 0, Street.CrossfireRows - 1) : Math.Max(0, tr);
        var row = street[tr];
        var tc = j.C + dc;
        if (row.Kind != RowKind.River) tc = MathF.Round(tc);
        tc = Math.Clamp(tc, 0, Street.Columns - 1);
        if (tr == j.R && Math.Abs(tc - j.C) < 0.01f) return false;
        j.FromR = j.R;
        j.FromC = j.C;
        j.ToR = tr;
        j.ToC = tc;
        j.HopLeft = j.HopLength = duration;
        if (!row.Safe) j.Invulnerable = 0;   // The respawn blink guards the kerb, not a free run through traffic.
        j.Leap = leap;
        j.Dashing = dash;
        j.Ride = null;
        j.LastHopAt = tick;
        Sfx.PlayVaried(JaywalkerSounds.Hop, 0.8f, 0.1f);
        return true;
    }

    /// <summary>A plain hop or dash is only a couple of pixels high, so traffic in the row ahead hits Jay
    /// for the second half of the hop: no hopping straight through a car. Leaving a row is forgiven, only
    /// a charged leap clears traffic, and a truck is a roof to hop onto, not a wall.</summary>
    private void MidHop(Jay j)
    {
        if (j.Leap > 1 || j.Invulnerable > 0 || j.Progress < 0.5f) return;
        var row = street[j.ToR];
        if (row.Safe || row.Kind == RowKind.River) return;
        if (Street.Under(row, j.VisualCol, 0.3f) is { Kind: not VehicleKind.Truck } v) Hit(j, row, v);
    }

    private void Land(Jay j)
    {
        j.R = j.FromR = j.ToR;
        j.C = j.FromC = j.ToC;
        j.Squash = 3;
        for (var k = 0; k < 4; k++) sparks.Add(JayX(j) + Rand(-2, 2), JayY(j) + 2, Rand(-0.5f, 0.5f), Rand(-0.4f, 0), Dust, 6 + random.Next(5));
        if (j.Leap > 1)
        {
            AddRing(JayX(j), JayY(j), Cone, Color.White, 10 + j.Leap * 3, 1.4f);
            Shake(4);
        }
        var row = street[j.R];
        if (!Crossfire)
        {
            if (j.R > j.MaxRow)
            {
                j.Score += 10 * (j.R - j.MaxRow);
                j.MaxRow = j.R;
            }
            if (row.Checkpoint && !row.Reached)
            {
                row.Reached = true;
                var lap = Street.StreetOf(j.R) / 4;
                Sfx.Play(Sfx.Bonus);
                Banner(Street.Names[Street.BiomeOf(j.R)] + (lap > 0 ? " " + (lap + 1) : ""), Paint);
                Flash(Paint, 4);
                AddRing(32, 30, Paint, Jay1, 46, 2);
                j.Stomps = Math.Min(3, j.Stomps + 1);
                j.Score += 200;
            }
        }
        if (row.Roadway && Street.Under(row, j.C, -0.15f) is { Kind: VehicleKind.Truck } truck)
        {
            j.Ride = truck;
            j.Score += 25;
            j.Meter = Math.Min(1, j.Meter + 0.08f);
            Pop(j, "ROOF", Cone);
            Note("ROOF");
        }
        if (Crossfire)
        {
            var other = jays[1 - j.Id];
            if (!other.Down && !other.Airborne && other.R == j.R && Math.Abs(other.C - j.C) < 1 && j.R != 0 && j.R != Street.CrossfireRows - 1)
            {
                Hop(other, -other.Forward, 0, HopTicks);
                AddRing(JayX(j), JayY(j), Color.White, JayColor(j), 10, 1.2f);
                Pop(j, "BUMP", Color.White);
                Note("BUMP");
                Shake(3);
            }
            if (j.R == (j.Forward > 0 ? Street.CrossfireRows - 1 : 0)) Crossed(j);
        }
        j.Leap = 0;
        j.Dashing = false;
    }

    private void Stand(Jay j)
    {
        var row = street[j.R];
        if (j.Ride != null)
        {
            j.C += j.Ride.Moved;
            if (j.C < -0.4f || j.C > Street.Columns - 0.6f)
            {
                Die(j, "SWEPT");
                return;
            }
        }
        if (row.Kind == RowKind.River)
        {
            var log = Street.Under(row, j.C, -0.15f);
            if (log == null)
            {
                Die(j, "SPLASH");
                return;
            }
            j.Ride = log;
        }
        else if (!row.Safe)
        {
            if (j.Ride != null && Street.Under(row, j.C, -0.15f) != j.Ride) j.Ride = null;
            if (j.Ride == null && Street.Under(row, j.C, 0.3f) is { } v)
            {
                Hit(j, row, v);
                if (j.Down) return;
            }
        }
        else j.Ride = null;
        Skim(j, row);
    }

    private void Skim(Jay j, Row row)
    {
        if (row.Safe || j.Invulnerable > 0) return;
        var pc = j.C + 0.5f;
        foreach (var d in new[] { -1, 1 })
        {
            var near = street[j.R + d];
            foreach (var v in near.Vehicles.ToArray())   // A copy: a skim can send a rocket into this row.
            {
                if (v.Kind == VehicleKind.Log || tick - v.SkimmedAt < 45) continue;
                var x = Street.ScreenX(v);
                if (pc <= x - 0.2f || pc >= x + v.Length + 0.2f) continue;
                v.SkimmedAt = tick;
                Note("SKIM");
                j.Combo++;
                Sfx.Play(JaywalkerSounds.Honk, 0.8f, 0.85f + Math.Min(j.Combo, 8) * 0.06f);
                j.ComboLeft = 75;
                var points = 10 * j.Combo;
                j.Score += points;
                j.Meter = Math.Min(1, j.Meter + 0.09f);
                var sx = JayX(j);
                var sy = JayY(j) + (d > 0 ? -2 : 2);
                for (var k = 0; k < 7; k++)
                    sparks.Add(sx, sy, Rand(-1.2f, 1.2f), Rand(-0.5f, 0.5f) + (d > 0 ? -0.3f : 0.3f), k % 2 == 0 ? Color.White : Gold, 8 + random.Next(6));
                Pop(j, "+" + points, Gold);
                if (j.Combo >= 4) Shake(2);
                if (Crossfire && j.Combo % 3 == 0) SendRocket(jays[1 - j.Id]);
            }
        }
    }

    private void Hit(Jay j, Row row, Vehicle v)
    {
        if (j.Invulnerable > 0) return;
        if (j.OverdriveLeft > 0)
        {
            Smash(j, row, v);
            return;
        }
        Die(j, v.Kind == VehicleKind.Train ? "FLATTENED" : "SPLAT");
    }

    private void Smash(Jay j, Row row, Vehicle v)
    {
        row.Vehicles.Remove(v);
        Note("SMASH");
        var x = (Street.ScreenX(v) + v.Length / 2f) * 4;
        var y = RowY(row.Index) + 2;
        for (var k = 0; k < 30; k++)
        {
            var a = Rand(0, MathF.Tau);
            var s = Rand(0.4f, 2.2f);
            debris.Add(x + Rand(-v.Length * 2, v.Length * 2), y, MathF.Cos(a) * s, MathF.Sin(a) * s, k % 4 == 1 ? Color.White : k % 4 == 3 ? Gold : v.Color, 15 + random.Next(16));
        }
        AddRing(x, y, v.Color, Color.White, 14, 1.4f);
        Shake(6);
        hitStop = 3;
        j.Score += 100;
        Pop(j, "SMASH", Color.White);
    }

    private void Die(Jay j, string why)
    {
        j.Down = true;
        j.DeadLeft = DeathTicks;
        j.Ride = null;
        j.Combo = 0;
        j.OverdriveLeft = 0;
        j.GreenHeld = false;
        j.Queue.Clear();
        if (!Crossfire) j.Lives--;
        Note(why);
        hitStop = 6;
        Shake(12);
        Flash(Red, 6);
        var colors = why == "SPLASH" ? new[] { River2, Ice, Color.White } : why == "PAVED" ? new[] { Cone, Gold, JayColor(j) } : new[] { JayColor(j), Color.White, Red };
        var x = JayX(j);
        var y = JayY(j);
        for (var k = 0; k < 44; k++)
        {
            var a = Rand(0, MathF.Tau);
            var s = Rand(0.4f, 2.2f);
            debris.Add(x, y, MathF.Cos(a) * s, MathF.Sin(a) * s, colors[k % colors.Length], 15 + random.Next(16));
        }
        AddRing(x, y, Red, Color.White, 20, 1.4f);
        if (Crossfire) BannerFor(j.Id, why, Color.White);
        else Banner(why, Color.White);
    }

    private void Respawn(Jay j)
    {
        if (Crossfire)
        {
            j.Place(j.Forward > 0 ? 0 : Street.CrossfireRows - 1, j.Id == 0 ? 7 : 8);
            j.Invulnerable = 60;
            return;
        }
        if (j.Lives <= 0)
        {
            GameOver();
            return;
        }
        // Back to the last safe row behind the splat, clear of the Paver: dying never moves Jay forward.
        var floor = Math.Max(0, (int)MathF.Ceiling(wall) + 5);
        var r = j.R;
        while (r > floor && !street[r].Safe) r--;
        if (!street[r].Safe || r < floor)
            for (r = Math.Max(j.R, floor);; r++)
            {
                street.EnsureRows(r + 30);
                if (street[r].Safe) break;
            }
        wall = Math.Min(wall, r - 6);
        j.Place(r, 7);
        j.Invulnerable = 60;
    }

    private void GameOver()
    {
        gameOver = true;
        overTicks = 0;
        var cells = new List<(int, int)>();
        for (var y = 0; y < 32; y++)
        for (var x = 0; x < 32; x++)
            cells.Add((x, y));
        dissolve.Start(cells, (x, y) => (x * 7 + y * 13) % 24);
    }

    private void Paver(Jay j, float ts)
    {
        var level = Street.StreetOf(j.MaxRow);
        wall += (0.02f + level * 0.004f) * ts * street.Rush;
        wall = Math.Max(wall, j.MaxRow - 14);
        if (!j.Airborne && wall > j.R + 0.5f)
        {
            Die(j, "PAVED");
            return;
        }
        var y = WallY();
        if (y < 66)
            for (var k = 0; k < 2; k++)
                debris.Add(Rand(0, 64), y, Rand(-0.3f, 0.3f), Rand(-1.2f, -0.4f), random.Next(2) == 0 ? Cone : Gold, 6 + random.Next(10));
    }

    private void Stomp(Jay j)
    {
        if (j.Stomps <= 0) return;
        j.Stomps--;
        Note("STOMP");
        for (var i = j.R - 5; i <= j.R + 5; i++)
            foreach (var v in street[i].Vehicles)
                v.Frozen = FreezeTicks;
        AddRing(JayX(j), JayY(j), Ice, Color.White, 42, 2.2f);
        AddRing(JayX(j), JayY(j), Color.White, Ice, 26, 1.4f);
        Shake(8);
        Flash(Ice, 3);
        if (!Crossfire) wall -= 3;
        Pop(j, "STOMP", Ice);
    }

    private void Overdrive(Jay j)
    {
        if (j.Meter < 1 || j.OverdriveLeft > 0) return;
        j.Meter = 0;
        j.OverdriveLeft = OverdriveTicks;
        Note("OVERDRIVE");
        if (Crossfire) BannerFor(j.Id, "OVERDRIVE", Gold);
        else Banner("OVERDRIVE", Gold);
        for (var k = 0; k < 30; k++)
        {
            var a = Rand(0, MathF.Tau);
            sparks.Add(JayX(j), JayY(j), MathF.Cos(a) * 1.5f, MathF.Sin(a) * 1.5f, Rainbow(k * 2), 16);
        }
    }

    private void Mutate(int progress)
    {
        if (mutator != null)
        {
            if (--mutatorLeft > 0) return;
            mutator = null;
            street.Reverse = 1;
            street.Rush = baseRush;
            mutatorNext = tick + Math.Max(240, 450 + random.Next(150) - progress * 2);
            return;
        }
        if (tick < mutatorNext) return;
        string next;
        do next = Mutators[random.Next(Mutators.Length)];
        while (next == lastMutator);
        lastMutator = mutator = next;
        mutatorLeft = MutatorTicks;
        Note(next);
        if (next == "RUSH") street.Rush = baseRush * 1.6f;
        if (next == "REVERSE") street.Reverse = -1;
        Banner(next, MutatorColor(next));
        Flash(MutatorColor(next), 4);
        Shake(5);
    }

    private void Crossed(Jay j)
    {
        if (roundOverAt >= 0) return;
        j.Crossings++;
        Note("CROSSED");
        roundOverAt = tick;
        roundWinner = j.Id;
        var champion = j.Crossings >= CrossingsToWin;
        BannerFor(j.Id, champion ? "CHAMPION" : "CROSSED!", Gold, 200);
        BannerFor(1 - j.Id, champion ? "BEATEN" : "TOO SLOW", Red, 200);
        Flash(JayColor(j), 5);
        for (var k = 0; k < 4; k++) AddRing(JayX(j), JayY(j), JayColor(j), Gold, 20 + k * 8, 1 + k * 0.4f);
        for (var k = 0; k < 40; k++) sparks.Add(Rand(0, 64), JayY(j), Rand(-0.5f, 0.5f), -j.Forward * Rand(0.3f, 1.6f), Rainbow(k), 30);
    }

    private void SendRocket(Jay rival)
    {
        if (rival.Down) return;
        for (var k = 1; k <= 4; k++)
        {
            var row = street[rival.R + rival.Forward * k];
            if (!row.Roadway || row.Index < 0) continue;
            var sign = rival.C < Street.Columns / 2f ? -1 : 1;
            street.SendRocket(row, sign, Red);
            Note("ROCKET");
            Pop(rival, "!", Red);
            BannerFor(rival.Id, "ROCKET!", Red, 30);
            return;
        }
    }

    private float Rand(float min, float max) => min + (float)random.NextDouble() * (max - min);
}
